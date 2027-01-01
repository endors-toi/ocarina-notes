using System.Diagnostics;
using System.IO.Enumeration;

namespace OcarinaNotes;

public sealed record FoundSave(string Port, string Folder);

public sealed record SaveSource(string Name, string Exe, string? Marker, Func<string, IEnumerable<string>> Roots)
{
    public bool Matches(string exeDir) => Marker is null || File.Exists(Path.Combine(exeDir, Marker));
}

public static class SaveSources
{
    const string TitleId = "0400486024DEC000";
    const int DriveDepth = 7;
    const int SaveDepth = 5;

    static readonly (string Folder, string Name)[] Emulators = { ("eden", "Lichii or Fritchii"), ("fritchii", "Fritchii") };

    public static readonly SaveSource[] Ports =
    {
        Of(Port.ByName("Triforce")),
        Of(Port.ByName("Hookshot")),
        Of(Port.ByName("HeyListen")),
        Of(Port.ByName("Longshot")),
        new("Longshot", "longshot.exe", "longshot_vk.dll", dir => PortPlace.Of(Port.ByName("Longshot"), dir).SaveRoots),
        Of(Port.ByName("Project ReLink")),
        Of(Port.ByName("Ocarina Reborn")),
        new("NX2navi", "ocarina.exe", null, ProfileSaves),
        new("NX2Saria", "nx2saria.exe", @"romfs\romfs.bin", ProfileSaves),
        new("Rekarina", "Rekarina.exe", @"exefs\main.npdm", ProfileSaves)
    };

    static readonly object Lock = new();
    static List<(SaveSource Source, string Dir)>? _scanned;

    static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    static SaveSource Of(Port port) => new(port.Name, port.ExeName, port.RendererName, dir => RootsOf(port, GameFolder(port, dir)));

    static IEnumerable<string> RootsOf(Port port, string folder) =>
        port == Port.Triforce ? new[] { Path.Combine(TriforceFiles.RootOf(folder, 1), "save") } : PortPlace.Of(port, folder).SaveRoots;

    static string GameFolder(Port port, string exeDir) => port.FolderOf(Path.Combine(exeDir, port.ExeName)) ?? exeDir;

    static IEnumerable<string> ProfileSaves(string exeDir) => new[] { Path.Combine(exeDir, "profile") };

    public static bool Scanned
    {
        get
        {
            lock (Lock)
                return _scanned is not null;
        }
    }

    public static void Find(Config config, Action<FoundSave> found, CancellationToken stop)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Offer(string port, IEnumerable<string> roots, bool titled)
        {
            foreach (var root in roots)
                foreach (var folder in SaveFolders(root, titled, stop))
                {
                    var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                    if (!SaveLibrary.InLibrary(full) && seen.Add(full))
                        found(new FoundSave(port, full));
                }
        }

        foreach (var (port, folder) in config.KnownPorts())
            Offer(port.Name, RootsOf(port, folder), false);
        foreach (var port in Port.All.Where(p => p.Launcher is not null))
            Offer(port.Name, new[] { Path.Combine(AppData, port.Launcher!, "save") }, false);
        foreach (var (folder, name) in Emulators)
            Offer(name, new[] { Path.Combine(AppData, folder, "nand", "user", "save") }, true);
        foreach (var source in Ports)
            foreach (var dir in Running(source))
                Offer(source.Name, source.Roots(dir), false);

        List<(SaveSource Source, string Dir)>? known;
        lock (Lock)
            known = _scanned;
        if (known is null)
        {
            known = Scan(stop, (source, dir) => Offer(source.Name, source.Roots(dir), false));
            if (known is null)
                return;
            lock (Lock)
                _scanned = known;
            return;
        }
        foreach (var (source, dir) in known)
        {
            if (stop.IsCancellationRequested)
                return;
            Offer(source.Name, source.Roots(dir), false);
        }
    }

    static IEnumerable<string> Running(SaveSource source)
    {
        var dirs = new List<string>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(source.Exe)))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } path && Path.GetDirectoryName(path) is { } dir && source.Matches(dir))
                        dirs.Add(dir);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                }
            }
        }
        return dirs;
    }

    static List<(SaveSource Source, string Dir)>? Scan(CancellationToken stop, Action<SaveSource, string> each)
    {
        var names = Ports.Select(p => p.Exe).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<(SaveSource Source, string Dir)>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MaxRecursionDepth = DriveDepth,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;
            var files = new FileSystemEnumerable<string>(drive.RootDirectory.FullName, (ref FileSystemEntry e) => e.ToFullPath(), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && names.Contains(e.FileName.ToString()),
                ShouldRecursePredicate = (ref FileSystemEntry e) => !stop.IsCancellationRequested && !PortScan.Skipped.Contains(e.FileName.ToString())
            };
            try
            {
                foreach (var file in files)
                {
                    if (Path.GetDirectoryName(file) is not { } dir)
                        continue;
                    foreach (var source in Ports)
                    {
                        if (!string.Equals(Path.GetFileName(file), source.Exe, StringComparison.OrdinalIgnoreCase) || !source.Matches(dir))
                            continue;
                        found.Add((source, dir));
                        each(source, dir);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            if (stop.IsCancellationRequested)
                return null;
        }
        return found;
    }

    static IEnumerable<string> SaveFolders(string root, bool titled, CancellationToken stop)
    {
        var folders = new List<string>();
        try
        {
            if (!Directory.Exists(root))
                return folders;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = SaveDepth, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var dir in Directory.EnumerateDirectories(root, "*", options).Prepend(root))
            {
                if (stop.IsCancellationRequested)
                    break;
                if (titled && !string.Equals(Path.GetFileName(dir), TitleId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (SaveSet.IsSave(dir))
                    folders.Add(dir);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return folders;
    }
}
