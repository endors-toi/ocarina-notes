using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace OcarinaNotes;

public sealed record Outcome(bool Ok, string Message);

public sealed class Installer
{
    public const string ProxyName = "winhttp.dll";
    public const string SettingsName = "ocarina_notes.ini";
    public static readonly string SettingsEntry = Path.Combine(Installation.Folder, SettingsName);

    static readonly Lazy<byte[]> EmbeddedProxy = new(LoadProxy);
    static readonly Lazy<string> EmbeddedProxyHash = new(() => Convert.ToHexString(SHA256.HashData(EmbeddedProxy.Value)));

    readonly Config _config;
    readonly Logger _log;
    readonly object _lock = new();

    public Installer(Config config, Logger log)
    {
        _config = config;
        _log = log;
    }

    static Port PortAt(string folder) => Port.Detect(folder) ?? Port.All[0];

    public static string Bin(string folder) => PortAt(folder).Bin(folder);

    public static bool IsPort(string folder) => Port.Detect(folder) is not null;

    public const string OtherGameStatus = "Not the game version Ocarina Notes knows — see Settings";
    public const string NotInstalledStatus = "Not installed";
    public const string ProxyMissingStatus = "Bridge missing — reinstall";
    public const string ProxyStaleStatus = "Bridge out of date — reinstall";
    public const string WaitingStatus = "Waiting for the game";

    public static string NotAPort => "This folder isn't a Triforce install: Triforce.exe with triforce_vk.dll was not found.";

    static byte[] LoadProxy()
    {
        using var stream = typeof(Installer).Assembly.GetManifestResourceStream(ProxyName)
            ?? throw new InvalidOperationException("The bridge is missing from this build.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    static bool IsOurs(string name) =>
        string.Equals(name, ProxyName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, SettingsName, StringComparison.OrdinalIgnoreCase);

    public bool GameRunningAt(string folder) => StartedAt(folder) is not null;

    DateTime? StartedAt(string folder) => GameProcess(folder)?.Started;

    public (int Id, DateTime Started)? GameProcess(string folder)
    {
        if (folder == "")
            return null;
        var port = PortAt(folder);
        var exe = port.Exe(folder);
        (int Id, DateTime Started)? first = null;
        foreach (var p in Process.GetProcessesByName(port.ProcessName))
        {
            using (p)
            {
                try
                {
                    if (p.MainModule?.FileName is { } path && SamePath(path, exe))
                    {
                        var at = p.StartTime;
                        if (first is null || at < first.Value.Started)
                            first = (p.Id, at);
                    }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                }
            }
        }
        return first;
    }

    byte[] SettingsBytes()
    {
        var text = new StringBuilder()
            .Append("[proxy]\r\n")
            .Append($"enabled={(_config.Revival ? 1 : 0)}\r\n")
            .Append($"standin_port={_config.StandinPort}\r\n")
            .Append($"ca_der={(Installation.Installed ? Path.GetRelativePath(DataDir.Root, DataDir.CaDer) : DataDir.CaDer)}\r\n")
            .Append($"log={(Installation.Installed ? Path.GetRelativePath(DataDir.Root, DataDir.ProxyLog) : DataDir.ProxyLog)}\r\n")
            .Append($"test_controls={(_config.TestControls ? 1 : 0)}\r\n")
            .Append($"tab={(Features.PauseTab ? 1 : 0)}\r\n")
            .ToString();
        return Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();
    }

    public Outcome Install(string folder)
    {
        lock (_lock)
        {
            var outcome = InstallLocked(folder);
            _log.Write($"Install: {outcome.Message}");
            return outcome;
        }
    }

    Outcome InstallLocked(string folder)
    {
        if (!IsPort(folder))
            return new(false, NotAPort);
        var port = PortAt(folder);
        if (port.OtherGame(folder) is { } other)
            return new(false, other);
        if (GameRunningAt(folder))
            return new(false, $"{port.Name} is running. Close the game before installing.");

        var previous = Manifest.Latest(folder);
        var reinstalling = previous is { Installed: true };

        var bin = Bin(folder);
        var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { ProxyName, SettingsEntry })
        {
            var path = Path.Combine(bin, name);
            if (!File.Exists(path))
                continue;
            if (!reinstalling || previous!.AddedFile(name)?.Sha256 != Manifest.Hash(bin, path).Sha256)
                return new(false, $"{port.Relative(name)} already exists and wasn't added by Ocarina Notes. Nothing was changed.");
            ours.Add(name);
        }

        DataDir.Create();
        try
        {
            CertificateAuthority.Ensure(_log);
        }
        catch (Exception e)
        {
            return new(false, $"Could not create the local certificate authority: {e.Message}. Nothing was changed.");
        }
        var proxy = EmbeddedProxy.Value;
        var settings = SettingsBytes();
        var manifest = new Manifest
        {
            InstallPath = Manifest.PathOf(folder),
            InstalledAt = DateTime.Now,
            Files = Manifest.HashFolder(bin, ours.Contains, port.Recursive),
            Added = new() { Manifest.Hash(ProxyName, proxy), Manifest.Hash(SettingsEntry, settings) }
        };
        if (reinstalling)
            CarryFigures(previous!, manifest, bin);
        var home = Path.Combine(bin, Installation.Folder);
        var created = !Directory.Exists(home);
        if (created && !manifest.AddedFolders.Contains(Installation.Folder, StringComparer.OrdinalIgnoreCase))
            manifest.AddedFolders.Add(Installation.Folder);
        manifest.Save();

        var written = new List<string>();
        try
        {
            if (created)
                Directory.CreateDirectory(home);
            foreach (var (name, bytes) in new[] { (ProxyName, proxy), (SettingsEntry, settings) })
            {
                var path = Path.Combine(bin, name);
                File.WriteAllBytes(path, bytes);
                written.Add(path);
            }
        }
        catch (Exception e)
        {
            foreach (var path in written)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            if (created)
            {
                try
                {
                    if (Directory.Exists(home) && !Directory.EnumerateFileSystemEntries(home).Any())
                        Directory.Delete(home);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            manifest.UninstalledAt = DateTime.Now;
            manifest.Result = $"Install failed: {e.Message}";
            manifest.Save();
            return new(false, $"Install failed and was rolled back: {e.Message}");
        }

        if (reinstalling)
        {
            DropLeftovers(previous!, manifest, bin);
            previous!.UninstalledAt = manifest.InstalledAt;
            previous.Result = "Replaced by reinstall";
            previous.Save();
        }
        var tab = "";
        if (_config.PauseTab)
            tab = PlaceTab(folder, manifest, reinstalling ? previous : null) is { } problem ? $" The pause tab was not built: {problem}." : " The pause tab was built.";
        else if (reinstalling && previous is { } old && TabRecorded(old))
            tab = RemoveTabFiles(bin, old) is { } left ? $" The pause tab's mod could not be fully removed: {left}" : " The pause tab's mod was removed.";
        return new(true, $"{(reinstalling ? "Reinstalled" : "Installed")} into {bin}. {manifest.Files.Count} upstream files recorded.{tab}");
    }

    void DropLeftovers(Manifest previous, Manifest manifest, string bin)
    {
        foreach (var record in previous.Added.Where(r => manifest.AddedFile(r.Name) is null && !UnderTab(r.Name)
                     && !r.Name.StartsWith(FigureFile.Folder + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            var path = Path.Combine(bin, record.Name);
            try
            {
                if (File.Exists(path) && Manifest.Hash(bin, path).Sha256 == record.Sha256)
                {
                    File.Delete(path);
                    _log.Write($"Install: removed {record.Name}, which this install no longer adds");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Write($"Install: could not remove {record.Name}, which this install no longer adds: {e.Message}");
            }
        }
    }

    static void CarryFigures(Manifest previous, Manifest manifest, string bin)
    {
        foreach (var record in previous.Added.Where(r => r.Name.StartsWith(FigureFile.Folder + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            var path = Path.Combine(bin, record.Name);
            if (File.Exists(path) && Manifest.Hash(bin, path).Sha256 == record.Sha256)
                manifest.SetAdded(record);
        }
        foreach (var name in previous.AddedFolders.Where(n => !IsTabFolder(n) && !(Installation.Installed && string.Equals(n, Installation.Folder, StringComparison.OrdinalIgnoreCase))))
            if (Directory.Exists(Path.Combine(bin, name)) && !manifest.AddedFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
                manifest.AddedFolders.Add(name);
    }

    static bool UnderTab(string name) => name.StartsWith(TabMod.Folder + "\\", StringComparison.OrdinalIgnoreCase);

    static bool IsTabFolder(string name) =>
        string.Equals(name, TabMod.ModsFolder, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, TabMod.Folder, StringComparison.OrdinalIgnoreCase)
        || UnderTab(name);

    static bool TabRecorded(Manifest manifest) =>
        manifest.Added.Any(r => UnderTab(r.Name)) || manifest.AddedFolders.Any(f => string.Equals(f, TabMod.Folder, StringComparison.OrdinalIgnoreCase));

    static int Depth(string name) => name.Count(c => c == '\\');

    static void TabBack(string bin)
    {
        var on = Path.Combine(bin, TabMod.Folder);
        var off = Path.Combine(bin, TabMod.OffFolder);
        if (Directory.Exists(off) && !Directory.Exists(on))
            Directory.Move(off, on);
    }

    string? PlaceTab(string folder, Manifest manifest, Manifest? previous)
    {
        var bin = Bin(folder);
        var target = Path.Combine(bin, TabMod.Folder);
        try
        {
            if (previous is not null && TabRecorded(previous))
            {
                var left = RemoveTabFiles(bin, previous);
                manifest.Added.RemoveAll(r => UnderTab(r.Name));
                manifest.AddedFolders.RemoveAll(IsTabFolder);
                if (previous.AddedFolders.Contains(TabMod.ModsFolder, StringComparer.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(bin, TabMod.ModsFolder)))
                    manifest.AddedFolders.Add(TabMod.ModsFolder);
                if (left is not null)
                {
                    manifest.Save();
                    return left;
                }
            }
            else if (TabRecorded(manifest) && RemoveTabFiles(bin, manifest) is { } left)
                return left;
            if (Directory.Exists(target) || Directory.Exists(Path.Combine(bin, TabMod.OffFolder)))
                return $"{TabMod.Folder} already exists and wasn't added by Ocarina Notes";
            IReadOnlyList<TabModFile> files;
            try
            {
                files = TabMod.Build(folder, _log, _config.TestTabEnvSet, _config.TestControls ? WriteLayoutDocument : null);
            }
            catch (Exception e)
            {
                _log.Write($"Pause tab: refused to build the mod: {e.Message}");
                manifest.Save();
                return e.Message;
            }
            var mods = Path.Combine(bin, TabMod.ModsFolder);
            if (!Directory.Exists(mods))
            {
                Directory.CreateDirectory(mods);
                if (!manifest.AddedFolders.Contains(TabMod.ModsFolder, StringComparer.OrdinalIgnoreCase))
                    manifest.AddedFolders.Add(TabMod.ModsFolder);
            }
            var folders = new List<string> { TabMod.Folder };
            foreach (var file in files)
                for (var d = Path.GetDirectoryName(Path.Combine(TabMod.Folder, file.Relative))!; !string.Equals(d, TabMod.Folder, StringComparison.OrdinalIgnoreCase); d = Path.GetDirectoryName(d)!)
                    if (!folders.Contains(d, StringComparer.OrdinalIgnoreCase))
                        folders.Add(d);
            foreach (var name in folders.OrderBy(Depth))
            {
                Directory.CreateDirectory(Path.Combine(bin, name));
                if (!manifest.AddedFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
                    manifest.AddedFolders.Add(name);
            }
            foreach (var file in files)
            {
                var name = Path.Combine(TabMod.Folder, file.Relative);
                File.WriteAllBytes(Path.Combine(bin, name), file.Bytes);
                manifest.SetAdded(Manifest.Hash(name, file.Bytes));
            }
            manifest.Save();
            _log.Write($"Pause tab: built {target}: " + string.Join(", ", files.Select(f => $"{f.Relative} ({f.Bytes.Length} bytes)")));
            return null;
        }
        catch (Exception e)
        {
            _log.Write($"Pause tab: could not place the mod: {e.Message}");
            return e.Message;
        }
    }

    string? RemoveTabFiles(string bin, Manifest manifest)
    {
        TabBack(bin);
        var problems = new List<string>();
        foreach (var record in manifest.Added.Where(r => UnderTab(r.Name)).ToList())
        {
            var path = Path.Combine(bin, record.Name);
            if (File.Exists(path))
            {
                if (Manifest.Hash(bin, path).Sha256 != record.Sha256)
                {
                    problems.Add($"{record.Name} changed since it was built, so it was left in place");
                    continue;
                }
                File.Delete(path);
            }
            manifest.Added.Remove(record);
        }
        foreach (var name in manifest.AddedFolders.Where(IsTabFolder).OrderByDescending(Depth).ToList())
        {
            var path = Path.Combine(bin, name);
            if (Directory.Exists(path))
            {
                if (Directory.EnumerateFileSystemEntries(path).Any())
                {
                    if (!string.Equals(name, TabMod.ModsFolder, StringComparison.OrdinalIgnoreCase))
                        problems.Add($"{name} holds files that aren't Ocarina Notes', so it was left in place");
                    continue;
                }
                Directory.Delete(path);
            }
            manifest.AddedFolders.RemoveAll(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
        }
        manifest.Save();
        _log.Write(problems.Count == 0 ? $"Pause tab: removed {Path.Combine(bin, TabMod.Folder)}" : "Pause tab: removal left " + string.Join("; ", problems));
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    void WriteLayoutDocument(string json)
    {
        try
        {
            Directory.CreateDirectory(DataDir.Proxy);
            File.WriteAllText(DataDir.TabLayoutDocument, json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Write($"Pause tab: could not write the layout's document: {e.Message}");
        }
    }

    string? _tabTried;

    public void TabWanted()
    {
        lock (_lock)
            _tabTried = null;
    }

    void SyncTabLocked(Manifest manifest)
    {
        if (TabRecorded(manifest) == _config.PauseTab)
            return;
        var key = $"{manifest.FilePath}|{_config.PauseTab}";
        if (_tabTried == key || GameRunningAt(manifest.Folder))
            return;
        _tabTried = key;
        if (_config.PauseTab)
            PlaceTab(manifest.Folder, manifest, null);
        else
            RemoveTabFiles(Bin(manifest.Folder), manifest);
    }

    public Outcome PlaceFigure(int model, byte[] id)
    {
        lock (_lock)
        {
            var manifest = Installed();
            if (manifest is null)
                return new(false, "Ocarina Notes isn't installed in Triforce.");
            var bin = Bin(manifest.Folder);
            var folder = Path.Combine(bin, FigureFile.Folder);
            var name = FigureFile.Relative(model);
            var bytes = FigureFile.Image(id);
            var wanted = Manifest.Hash(name, bytes);
            try
            {
                var changed = false;
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                    if (!manifest.AddedFolders.Contains(FigureFile.Folder, StringComparer.OrdinalIgnoreCase))
                        manifest.AddedFolders.Add(FigureFile.Folder);
                    changed = true;
                    _log.Write($"Amiibo: created {folder}");
                }
                var path = Path.Combine(bin, name);
                if (!File.Exists(path) || Manifest.Hash(bin, path).Sha256 != wanted.Sha256)
                {
                    File.WriteAllBytes(path, bytes);
                    _log.Write($"Amiibo: wrote {path}");
                }
                if (manifest.AddedFile(name)?.Sha256 != wanted.Sha256)
                {
                    manifest.SetAdded(wanted);
                    changed = true;
                }
                if (changed)
                    manifest.Save();
                return new(true, FigureFile.Name(model));
            }
            catch (Exception e)
            {
                _log.Write($"Amiibo: could not write {name}: {e.Message}");
                return new(false, $"Could not write the card's file: {e.Message}");
            }
        }
    }

    public Outcome Uninstall()
    {
        lock (_lock)
        {
            var outcome = UninstallLocked();
            _log.Write($"Uninstall: {outcome.Message}");
            return outcome;
        }
    }

    Outcome UninstallLocked()
    {
        var manifest = Manifest.Latest(_config.GameFolder);
        if (manifest is not { Installed: true })
            return new(false, $"Ocarina Notes isn't installed in {_config.Selected.Name}.");
        var port = PortAt(manifest.Folder);
        if (GameRunningAt(manifest.Folder))
            return new(false, $"{port.Name} is running. Close the game before uninstalling.");

        var bin = port.Bin(manifest.Folder);
        var problems = new List<string>();
        foreach (var added in manifest.Added)
        {
            var path = Path.Combine(bin, added.Name);
            if (UnderTab(added.Name) && !Directory.Exists(Path.Combine(bin, TabMod.Folder)))
                path = Path.Combine(bin, TabMod.OffFolder, added.Name[(TabMod.Folder.Length + 1)..]);
            if (!File.Exists(path))
                continue;
            try
            {
                if (Manifest.Hash(bin, path).Sha256 != added.Sha256)
                    problems.Add($"{port.Relative(added.Name)} changed since install");
            }
            catch (Exception e)
            {
                problems.Add($"{port.Relative(added.Name)} could not be read: {e.Message}");
            }
        }
        if (problems.Count > 0)
            return new(false, "Not restored, and nothing was removed — " + string.Join("; ", problems) + ".");

        var tabLeft = TabRecorded(manifest) || Directory.Exists(Path.Combine(bin, TabMod.OffFolder)) ? RemoveTabFiles(bin, manifest) : null;
        foreach (var added in manifest.Added)
        {
            var path = Path.Combine(bin, added.Name);
            if (!File.Exists(path))
                continue;
            try
            {
                if (Manifest.Hash(bin, path).Sha256 != added.Sha256)
                {
                    problems.Add($"{port.Relative(added.Name)} changed since install, so it was left in place");
                    continue;
                }
                File.Delete(path);
            }
            catch (Exception e)
            {
                problems.Add($"{port.Relative(added.Name)} could not be removed: {e.Message}");
            }
        }
        if (problems.Count > 0)
            return new(false, "Not restored — " + string.Join("; ", problems) + ".");

        var kept = new List<string>();
        foreach (var name in manifest.AddedFolders.OrderByDescending(Depth))
        {
            var path = Path.Combine(bin, name);
            if (!Directory.Exists(path))
                continue;
            try
            {
                if (Directory.EnumerateFileSystemEntries(path).Any())
                    kept.Add(port.Relative(name));
                else
                    Directory.Delete(path);
            }
            catch (Exception e)
            {
                kept.Add($"{port.Relative(name)} ({e.Message})");
            }
        }

        var now = Manifest.HashFolder(bin, _ => false, port.Recursive);
        var before = manifest.Files.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var after = now.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var differences = new List<string>();
        foreach (var f in manifest.Files)
        {
            if (!after.TryGetValue(f.Name, out var current))
                differences.Add($"missing {f.Name}");
            else if (current.Sha256 != f.Sha256 || current.Size != f.Size)
                differences.Add($"changed {f.Name}");
        }
        foreach (var f in now.Where(f => !before.ContainsKey(f.Name)))
            differences.Add($"new {f.Name}");

        var message = differences.Count == 0
            ? $"Restored — the install matches the {manifest.Files.Count} files recorded at install."
            : "Restored, port changed since install — " + string.Join(", ", differences) + ".";
        if (kept.Count > 0)
            message += $" {string.Join(", ", kept)} still holds files that aren't Ocarina Notes', so it was left in place.";
        if (tabLeft is not null)
            message += $" The pause tab's removal left {tabLeft}.";
        manifest.UninstalledAt = DateTime.Now;
        manifest.Result = message;
        manifest.Save();
        return new(true, message);
    }

    public void SyncSettings()
    {
        lock (_lock)
        {
            foreach (var manifest in Manifest.Latest().Where(m => m.Installed))
                SyncSettings(manifest);
        }
    }

    void SyncSettings(Manifest manifest)
    {
        try
        {
            var bin = Bin(manifest.Folder);
            var path = Path.Combine(bin, SettingsEntry);
            var recorded = manifest.AddedFile(SettingsEntry);
            if (!File.Exists(path) || recorded is null)
                return;
            var settings = SettingsBytes();
            var wanted = Manifest.Hash(SettingsEntry, settings);
            if (wanted.Sha256 == recorded.Sha256)
                return;
            if (Manifest.Hash(bin, path).Sha256 != recorded.Sha256)
            {
                _log.Write($"{path} changed since install; settings not written");
                return;
            }
            File.WriteAllBytes(path, settings);
            manifest.SetAdded(wanted);
            manifest.Save();
            _log.Write($"{path} updated");
        }
        catch (Exception e)
        {
            _log.Write($"Could not update {SettingsName} in {manifest.Folder}: {e.Message}");
        }
    }

    public List<string> ReinstallOutOfDate()
    {
        var results = new List<string>();
        foreach (var manifest in Manifest.Latest().Where(m => m.Installed))
        {
            var folder = manifest.Folder;
            var proxy = Path.Combine(Bin(folder), ProxyName);
            try
            {
                if (!File.Exists(proxy) || Manifest.Hash(Bin(folder), proxy).Sha256 == EmbeddedProxyHash.Value)
                    continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                results.Add($"Updates: could not read the bridge in {folder}: {e.Message}");
                continue;
            }
            if (GameRunningAt(folder))
            {
                results.Add($"Updates: the game in {folder} is running, so its bridge waits for a reinstall from Settings");
                continue;
            }
            var outcome = Install(folder);
            results.Add(outcome.Ok ? $"Updates: reinstalled the bridge in {folder}" : $"Updates: could not reinstall the bridge in {folder}: {outcome.Message}");
        }
        return results;
    }

    public Manifest? Installed()
    {
        var manifest = Manifest.Latest(_config.GameFolder);
        return manifest is { Installed: true } ? manifest : null;
    }

    public string Status()
    {
        lock (_lock)
            return StatusLocked();
    }

    string StatusLocked()
    {
        var manifest = Installed();
        if (manifest is null)
            return NotInstalledStatus;
        SyncTabLocked(manifest);
        if (PortAt(manifest.Folder).OtherGame(manifest.Folder) is not null)
            return OtherGameStatus;
        var proxy = Path.Combine(Bin(manifest.Folder), ProxyName);
        if (!File.Exists(proxy))
            return ProxyMissingStatus;
        if (Manifest.Hash(Bin(manifest.Folder), proxy).Sha256 != EmbeddedProxyHash.Value)
            return ProxyStaleStatus;
        return GameRunningAt(manifest.Folder) ? StatusService.GameRunning : WaitingStatus;
    }
}
