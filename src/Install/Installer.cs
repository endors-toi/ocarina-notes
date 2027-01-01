using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace OcarinaNotes;

public sealed record Outcome(bool Ok, string Message);

public sealed class Installer
{
    public const string ProxyName = "winmm.dll";
    const string RetiredProxyName = "winhttp.dll";
    public const string SettingsName = "ocarina_notes.ini";
    public static readonly string SettingsEntry = Path.Combine(Installation.Folder, SettingsName);

    static readonly Lazy<byte[]> EmbeddedProxy = new(LoadProxy);
    static readonly Lazy<string> EmbeddedProxyHash = new(() => Convert.ToHexString(SHA256.HashData(EmbeddedProxy.Value)));

    readonly Config _config;
    readonly Logger _log;
    readonly object _lock = new();
    int _working;
    readonly HashSet<string> _waiting = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTime Built, DateTime At)> _tried = new(StringComparer.OrdinalIgnoreCase);
    static readonly TimeSpan Settled = TimeSpan.FromSeconds(10);
    static readonly TimeSpan Again = TimeSpan.FromMinutes(10);

    public Installer(Config config, Logger log)
    {
        _config = config;
        _log = log;
    }

    static Port PortAt(string folder) => Port.Detect(folder) ?? Port.Triforce;

    static Port PortOf(Manifest manifest) => Port.ByName(manifest.Port);

    static string BinOf(Manifest manifest) => PortOf(manifest).Bin(manifest.Folder);

    public static string Bin(string folder) => PortAt(folder).Bin(folder);

    public static bool IsPort(string folder) => Port.Detect(folder) is not null;

    public const string OtherGameStatus = "Not the game version Ocarina Notes knows — see Settings";
    public const string NotInstalledStatus = "Not installed";
    public const string ProxyMissingStatus = "Bridge missing — reinstall";
    public const string ProxyStaleStatus = "Bridge out of date — reinstall";
    public const string WaitingStatus = "Waiting for the game";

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

    static bool IsRetired(string name) => string.Equals(name, RetiredProxyName, StringComparison.OrdinalIgnoreCase);

    static bool HoldsRetired(Manifest manifest) => manifest.AddedFile(RetiredProxyName) is not null;

    public bool GameRunningAt(string folder) => StartedAt(folder) is not null;

    public bool AnyGameRunning() => (_config.GameFolder != "" && GameRunningAt(_config.GameFolder)) || Known().Any(m => GameRunningAt(m.Folder));

    public bool Busy => Volatile.Read(ref _working) > 0;

    Tuple<int, List<Manifest>>? _known;

    List<Manifest> Known()
    {
        var changes = Manifest.Changes;
        if (_known is { } known && known.Item1 == changes)
            return known.Item2;
        var installed = Manifest.Latest().Where(m => m.Installed).ToList();
        _known = Tuple.Create(changes, installed);
        return installed;
    }

    public IReadOnlyList<Manifest> Bridged() => Known();

    static bool LauncherOpen(Port port)
    {
        if (port.Launcher is null)
            return false;
        var open = Process.GetProcessesByName(port.Launcher);
        foreach (var process in open)
            process.Dispose();
        return open.Length > 0;
    }

    string? Blocked(Port port, string folder) =>
        GameRunningAt(folder) ? $"{port.Name} is running. Close the game first."
        : LauncherOpen(port) ? $"{port.Launcher}.exe is still open. Close it first."
        : null;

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

    byte[]? SettingsBytes(Port port, string folder)
    {
        var home = Installation.GameFolder is { } own && SamePath(own, folder);
        string? game = null;
        if (port.BuildFile is not null)
        {
            if (port.BuiltFrom(folder) is not { } module)
                return null;
            game = Convert.ToHexString(module).ToLowerInvariant();
        }
        var text = new StringBuilder()
            .Append("[proxy]\r\n")
            .Append($"enabled={(_config.Revival ? 1 : 0)}\r\n")
            .Append($"standin_port={_config.StandinPort}\r\n")
            .Append($"ca_der={(home ? Path.GetRelativePath(DataDir.Root, DataDir.CaDer) : DataDir.CaDer)}\r\n")
            .Append($"log={(home ? Path.GetRelativePath(DataDir.Root, DataDir.ProxyLog) : DataDir.ProxyLog)}\r\n")
            .Append($"test_controls={(_config.TestControls ? 1 : 0)}\r\n")
            .Append($"tab={(Features.PauseTab && port == Port.Triforce ? 1 : 0)}\r\n")
            .Append(game is null ? "" : $"game={game}\r\n")
            .ToString();
        return Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();
    }

    public Outcome Install(string folder)
    {
        Interlocked.Increment(ref _working);
        try
        {
            lock (_lock)
            {
                var outcome = InstallLocked(folder);
                _log.Write($"Install: {outcome.Message}");
                return outcome;
            }
        }
        finally
        {
            Interlocked.Decrement(ref _working);
        }
    }

    Outcome? InstallAgain(string folder)
    {
        Interlocked.Increment(ref _working);
        try
        {
            lock (_lock)
            {
                if (Manifest.Latest(folder) is not { Installed: true })
                    return null;
                var outcome = InstallLocked(folder);
                _log.Write($"Install: {outcome.Message}");
                return outcome;
            }
        }
        finally
        {
            Interlocked.Decrement(ref _working);
        }
    }

    Outcome InstallLocked(string folder)
    {
        if (!IsPort(folder))
            return new(false, "No supported version of the game was found in this folder.");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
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
        if (ours.Contains(ProxyName) && LauncherOpen(port))
            return new(false, $"{port.Launcher}.exe is still open. Close it before reinstalling.");
        var retired = reinstalling ? previous!.AddedFile(RetiredProxyName) : null;
        if (retired is not null)
        {
            var path = Path.Combine(bin, RetiredProxyName);
            if (File.Exists(path) && Manifest.Hash(bin, path).Sha256 == retired.Sha256)
                ours.Add(RetiredProxyName);
            else
                retired = null;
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
        if (SettingsBytes(port, folder) is not { } settings)
            return new(false, $"The game file this {port.Name} was built from couldn't be read. Nothing was changed.");
        var manifest = new Manifest
        {
            InstallPath = Manifest.PathOf(folder),
            Port = port.Name,
            InstalledAt = DateTime.Now,
            Files = Manifest.HashFolder(bin, ours.Contains, false),
            Added = new() { Manifest.Hash(ProxyName, proxy), Manifest.Hash(SettingsEntry, settings) }
        };
        if (retired is not null)
            manifest.SetAdded(retired);
        if (reinstalling)
            CarryFigures(previous!, manifest, bin);
        var home = Path.Combine(bin, Installation.Folder);
        var created = !Directory.Exists(home);
        if (created && !manifest.AddedFolders.Contains(Installation.Folder, StringComparer.OrdinalIgnoreCase))
            manifest.AddedFolders.Add(Installation.Folder);
        var written = new List<(string Path, byte[]? Before)>();
        try
        {
            manifest.Save();
            if (created)
                Directory.CreateDirectory(home);
            foreach (var (name, bytes) in new[] { (ProxyName, proxy), (SettingsEntry, settings) })
            {
                var path = Path.Combine(bin, name);
                written.Add((path, File.Exists(path) ? File.ReadAllBytes(path) : null));
                File.WriteAllBytes(path, bytes);
            }
        }
        catch (Exception e)
        {
            foreach (var (path, before) in written)
            {
                try
                {
                    if (before is null)
                        File.Delete(path);
                    else
                        File.WriteAllBytes(path, before);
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
            if (reinstalling)
                manifest.Discard();
            else
            {
                manifest.UninstalledAt = DateTime.Now;
                manifest.Result = $"Install failed: {e.Message}";
                manifest.Save();
            }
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
        if (_config.PauseTab && port == Port.Triforce)
            tab = PlaceTab(folder, manifest, reinstalling ? previous : null) is { } problem ? $" The pause tab was not built: {problem}." : " The pause tab was built.";
        else if (reinstalling && previous is { } old && TabRecorded(old))
            tab = RemoveTabFiles(bin, old) is { } left ? $" The pause tab's mod could not be fully removed: {left}" : " The pause tab's mod was removed.";
        return new(true, $"{(reinstalling ? "Reinstalled" : "Installed")} into {bin}. {manifest.Files.Count} upstream files recorded.{tab}");
    }

    void DropLeftovers(Manifest previous, Manifest manifest, string bin)
    {
        foreach (var record in previous.Added.Where(r => (IsRetired(r.Name) || manifest.AddedFile(r.Name) is null) && !UnderTab(r.Name)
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
                if (manifest.Added.RemoveAll(r => IsRetired(r.Name) && IsRetired(record.Name)) > 0)
                    manifest.Save();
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
        foreach (var name in previous.AddedFolders.Where(n => !IsTabFolder(n) && !(Installation.GameFolder is { } own && SamePath(own, bin) && string.Equals(n, Installation.Folder, StringComparison.OrdinalIgnoreCase))))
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
                files = TabMod.Build(new FolderFiles(Path.Combine(folder, "romfs")), _log, _config.TestTabEnvSet, _config.TestControls ? WriteLayoutDocument : null);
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
        if (PortOf(manifest) != Port.Triforce || TabRecorded(manifest) == _config.PauseTab)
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
            var manifest = Installed(_config.Triforce);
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

    public Outcome UninstallEverywhere()
    {
        foreach (var folder in Known().OrderBy(m => PortOf(m) == Port.Triforce).Select(m => m.Folder).ToList())
            if (Uninstall(folder) is { Ok: false } stopped)
                return stopped;
        return new(true, "Every bridge was removed.");
    }

    public string? StillOpen()
    {
        foreach (var manifest in Known())
            if (Blocked(PortOf(manifest), manifest.Folder) is { } open)
                return open;
        return _config.GameFolder != "" ? Blocked(_config.Selected, _config.GameFolder) : null;
    }

    public Outcome Uninstall(string folder)
    {
        Interlocked.Increment(ref _working);
        try
        {
            lock (_lock)
            {
                var outcome = UninstallLocked(folder);
                _log.Write($"Uninstall: {outcome.Message}");
                return outcome;
            }
        }
        finally
        {
            Interlocked.Decrement(ref _working);
        }
    }

    Outcome UninstallLocked(string folder)
    {
        var manifest = Manifest.Latest(folder);
        if (manifest is not { Installed: true })
            return new(false, $"Ocarina Notes isn't installed in {PortAt(folder).Name}.");
        var port = PortOf(manifest);
        if (Blocked(port, manifest.Folder) is { } blocked)
            return new(false, blocked);
        if (!Directory.Exists(manifest.Folder))
        {
            if (!Directory.Exists(Path.GetPathRoot(manifest.Folder)))
                return new(false, $"{port.Name}'s folder can't be reached: {manifest.Folder}. Connect its drive, then try again.");
            manifest.UninstalledAt = DateTime.Now;
            manifest.Result = $"{port.Name}'s folder is gone, and the bridge with it.";
            manifest.Save();
            return new(true, manifest.Result);
        }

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

        if (port != Port.Triforce)
        {
            var (off, problem) = ZeldaNotesSwitch.OffIn(port, manifest.Folder, () => Blocked(port, manifest.Folder));
            if (off > 0)
                _log.Write($"Uninstall: ZELDA NOTES switched off in {off} option save{(off == 1 ? "" : "s")} of {port.Name}; the saves as they were are kept in {ZeldaNotesSwitch.Kept}");
            if (problem is not null)
                return new(false, $"Nothing was removed — ZELDA NOTES could not be switched off in {port.Name}'s saves: {problem}. Without Ocarina Notes, {port.Name} may not start while it is on.");
        }
        for (var number = 1; port == Port.Triforce && number <= TriforceFiles.Count; number++)
        {
            var root = TriforceFiles.RootOf(manifest.Folder, number);
            var (switched, problem) = new TriforceSaves(this, manifest.Folder, root).ZeldaNotesOff();
            if (switched > 0)
                _log.Write($"Uninstall: ZELDA NOTES switched off in {switched} option save{(switched == 1 ? "" : "s")} of {Path.GetFileName(root)}");
            if (problem is not null)
                return new(false, $"Nothing was removed — ZELDA NOTES could not be switched off in File {number}: {problem}. Without Ocarina Notes, some Triforce versions can't start while it is on.");
        }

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

        var now = Manifest.HashFolder(bin, _ => false, false);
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
            var bin = BinOf(manifest);
            var path = Path.Combine(bin, SettingsEntry);
            var recorded = manifest.AddedFile(SettingsEntry);
            if (!File.Exists(path) || recorded is null)
                return;
            if (SettingsBytes(PortOf(manifest), manifest.Folder) is not { } settings)
                return;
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
            var bin = BinOf(manifest);
            var proxy = Path.Combine(bin, ProxyName);
            try
            {
                if (!HoldsRetired(manifest) && (!File.Exists(proxy) || Manifest.Hash(bin, proxy).Sha256 == EmbeddedProxyHash.Value))
                    continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                results.Add($"Updates: could not read the bridge in {folder}: {e.Message}");
                continue;
            }
            if (Blocked(PortOf(manifest), folder) is { } blocked)
            {
                lock (_lock)
                    _waiting.Add(folder);
                results.Add($"Updates: the bridge in {folder} is reinstalled later: {blocked}");
                continue;
            }
            if (InstallAgain(folder) is not { } outcome)
                continue;
            results.Add(outcome.Ok ? $"Updates: reinstalled the bridge in {folder}" : $"Updates: could not reinstall the bridge in {folder}: {outcome.Message}");
        }
        return results;
    }

    public List<Port> PutBack()
    {
        var back = new List<Port>();
        foreach (var manifest in Known())
        {
            var port = PortOf(manifest);
            var folder = manifest.Folder;
            var missing = !File.Exists(Path.Combine(BinOf(manifest), ProxyName));
            bool waiting;
            lock (_lock)
                waiting = _waiting.Contains(folder);
            if ((!missing && !waiting) || (missing && HoldsRetired(manifest)) || !port.Matches(folder))
                continue;
            var built = File.GetLastWriteTimeUtc(port.Exe(folder));
            if (DateTime.UtcNow - built < Settled || GameRunningAt(folder) || (!missing && LauncherOpen(port)))
                continue;
            if (_tried.TryGetValue(folder, out var last) && last.Built == built && DateTime.UtcNow - last.At < Again)
                continue;
            _tried[folder] = (built, DateTime.UtcNow);
            if (InstallAgain(folder) is not { Ok: true })
                continue;
            _tried.Remove(folder);
            lock (_lock)
                _waiting.Remove(folder);
            if (missing)
                back.Add(port);
        }
        return back;
    }

    public Manifest? Installed() => Installed(_config.GameFolder);

    public Manifest? Installed(string folder)
    {
        var manifest = Manifest.Latest(folder);
        return manifest is { Installed: true } ? manifest : null;
    }

    public string Status()
    {
        lock (_lock)
            return StatusLocked();
    }

    string StatusLocked()
    {
        if (_config.HasTriforce && Installed(_config.Triforce) is { } tabbed)
            SyncTabLocked(tabbed);
        return BridgeLocked(_config.GameFolder);
    }

    public string BridgeIn(string folder)
    {
        lock (_lock)
            return BridgeLocked(folder);
    }

    string BridgeLocked(string folder)
    {
        var manifest = Installed(folder);
        if (manifest is null)
            return NotInstalledStatus;
        if (PortAt(manifest.Folder).OtherGame(manifest.Folder) is not null)
            return OtherGameStatus;
        var proxy = Path.Combine(Bin(manifest.Folder), ProxyName);
        if (HoldsRetired(manifest))
            return ProxyStaleStatus;
        if (!File.Exists(proxy))
            return ProxyMissingStatus;
        if (Manifest.Hash(Bin(manifest.Folder), proxy).Sha256 != EmbeddedProxyHash.Value)
            return ProxyStaleStatus;
        return GameRunningAt(manifest.Folder) ? StatusService.GameRunning : WaitingStatus;
    }
}
