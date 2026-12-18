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

    public static Dictionary<string, string> Find(IReadOnlyCollection<Port> ports, CancellationToken stop = default)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var port in ports)
            if (Running(port) is { } folder)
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
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (stop.IsCancellationRequested)
                return found;
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;
            var files = new FileSystemEnumerable<string>(drive.RootDirectory.FullName, (ref FileSystemEntry e) => e.ToFullPath(), options)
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
                    if (stop.IsCancellationRequested)
                        return found;
                    foreach (var port in wanted.ToList())
                    {
                        if (port.FolderOf(file) is not { } folder)
                            continue;
                        found[port.Name] = folder;
                        wanted.Remove(port);
                    }
                    if (wanted.Count == 0)
                        return found;
                }
            }
            catch (OperationCanceledException)
            {
                return found;
            }
            catch (Exception)
            {
            }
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

    static string? Running(Port port)
    {
        string? folder = null;
        foreach (var p in Process.GetProcessesByName(port.ProcessName))
        {
            using (p)
            {
                try
                {
                    if (folder is null && p.MainModule?.FileName is { } path)
                        folder = port.FolderOf(path);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                }
            }
        }
        return folder;
    }
}
