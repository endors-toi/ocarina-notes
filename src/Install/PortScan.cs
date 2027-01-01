using System.Diagnostics;
using System.IO.Enumeration;

namespace OcarinaNotes;

public static class PortScan
{
    internal static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "$Recycle.Bin", "System Volume Information", "ProgramData", "AppData", "Recovery",
        "$WinREAgent", "node_modules", ".git", ".vs", "obj", "venv", "__pycache__", "WindowsApps"
    };

    public static Dictionary<string, string> Find(IReadOnlyCollection<Port> ports, CancellationToken stop = default, Action? first = null, string within = "")
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var port in within.Length > 0 ? Array.Empty<Port>() : ports)
            if ((Running(port)?.Folder ?? InData(port)) is { } folder)
                found[port.Name] = folder;
        var wanted = ports.Where(p => !found.ContainsKey(p.Name)).ToList();
        if (wanted.Count == 0)
            return found;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MaxRecursionDepth = 7,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        if (within.Length == 0 && Directory.Exists(Installation.UserPrograms))
        {
            foreach (var (name, folder) in OnDrive(Installation.UserPrograms, wanted, options, stop, first))
                found.TryAdd(name, folder);
            wanted = ports.Where(p => !found.ContainsKey(p.Name)).ToList();
            if (wanted.Count == 0)
                return found;
        }
        var drives = within.Length > 0 ? new List<string> { within } : DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToList();
        var each = new Dictionary<string, string>[drives.Count];
        Parallel.For(0, drives.Count, i => each[i] = OnDrive(drives[i], wanted, options, stop, first));
        foreach (var on in each)
            foreach (var (name, folder) in on)
                found.TryAdd(name, folder);
        return found;
    }

    static Dictionary<string, string> OnDrive(string root, IReadOnlyList<Port> ports, EnumerationOptions options, CancellationToken stop, Action? first)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var wanted = ports.ToList();
        var files = new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) =>
            {
                stop.ThrowIfCancellationRequested();
                return !e.IsDirectory && IsWanted(wanted, e.FileName);
            },
            ShouldRecursePredicate = (ref FileSystemEntry e) =>
            {
                stop.ThrowIfCancellationRequested();
                return !Skipped.Contains(e.FileName.ToString());
            }
        };
        try
        {
            foreach (var file in files)
            {
                foreach (var port in wanted.ToList())
                {
                    if (port.FolderOf(file) is not { } folder)
                        continue;
                    found[port.Name] = port.Newest(folder);
                    wanted.Remove(port);
                    first?.Invoke();
                }
                if (wanted.Count == 0)
                    break;
            }
        }
        catch (Exception)
        {
        }
        return found;
    }

    static bool IsWanted(List<Port> wanted, ReadOnlySpan<char> name)
    {
        foreach (var port in wanted)
            if (name.Equals(port.ExeName, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    static string? InData(Port port) =>
        port.Launcher is null ? null : port.FolderIn(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), port.Launcher));

    public static RunningGame? Running(Port port)
    {
        RunningGame? newest = null;
        foreach (var p in Process.GetProcessesByName(port.ProcessName))
        {
            using (p)
            {
                try
                {
                    if (p.MainModule?.FileName is { } path && port.FolderOf(path) is { } folder && (newest is null || p.StartTime > newest.Started))
                        newest = new RunningGame(port, folder, p.Id, p.StartTime);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                }
            }
        }
        return newest;
    }
}

public sealed record RunningGame(Port Port, string Folder, int Id, DateTime Started);
