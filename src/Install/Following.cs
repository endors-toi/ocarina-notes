using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed record Followed(Port Port, string Folder)
{
    public bool Same(Followed other) => Port == other.Port && TriforceFiles.SameRoot(Folder, other.Folder);
}

public static class Following
{
    const int QueryLimited = 0x1000;
    const int CommandLineInformation = 60;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(int access, bool inherit, int process);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr process, int kind, IntPtr buffer, int length, out int needed);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CommandLineToArgvW(string line, out int count);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    public static string? Stranger(int process, Config config)
    {
        if (process == 0)
            return null;
        try
        {
            using var game = System.Diagnostics.Process.GetProcessById(process);
            var port = Port.All.FirstOrDefault(p => string.Equals(p.ProcessName, game.ProcessName, StringComparison.OrdinalIgnoreCase));
            if (port is null)
                return null;
            if (port != config.Selected)
                return port.Name;
            return game.MainModule?.FileName is { } path && port.FolderOf(path) is { } folder && !TriforceFiles.SameRoot(folder, config.GameFolder) ? $"another {port.Name}" : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public static void Adopt(Config config)
    {
        foreach (var manifest in Manifest.Latest().Where(m => m.Installed).OrderBy(m => m.InstalledAt))
            if (Port.ByName(manifest.Port) is var port && config.FolderOf(port).Length == 0)
                config.SetFolder(port, manifest.Folder);
        foreach (var (port, folder) in config.KnownPorts())
            if (port.Launcher is not null && port.Newest(folder) is var newest && !TriforceFiles.SameRoot(newest, folder))
                config.SetFolder(port, newest);
    }

    public static Followed? Choose(Config config, string? wanted)
    {
        var known = config.KnownPorts();
        var running = Games(known);
        if (running.Count > 0)
        {
            var game = running.FirstOrDefault(g => g.Port.Name == config.LastPort) ?? running.MaxBy(g => g.Started)!;
            return new Followed(game.Port, game.Folder);
        }
        var there = known.Where(k => k.Port.Matches(k.Folder)).ToList();
        if (there.FirstOrDefault(k => k.Port.Name == wanted) is { } asked)
            return asked;
        if (there.Count < 2)
            return there.FirstOrDefault();
        return there.Select(k => (Port: k, Saved: Saved(k))).OrderByDescending(k => k.Saved ?? DateTime.MinValue).First().Port;
    }

    public static IReadOnlyList<RunningGame> Games(IReadOnlyList<Followed> known) =>
        known.Select(k => PortScan.Running(k.Port)).OfType<RunningGame>()
            .Where(g => g.Port.Launcher is not null || known.Any(k => k.Port == g.Port && TriforceFiles.SameRoot(k.Folder, g.Folder)))
            .ToList();

    public static bool Learn(Config config, int process)
    {
        var port = config.Selected;
        if (port.Family != PortFamily.User || UserOf(process) is not { Read: true } told || config.PortUsers.GetValueOrDefault(port.Name) == told.User)
            return false;
        config.SetUser(port, told.User);
        return true;
    }

    static DateTime? Saved(Followed followed)
    {
        try
        {
            var place = PortPlace.Of(followed.Port, followed.Folder);
            return (followed.Port == Port.Triforce ? place.SaveRoots : new[] { place.SaveRoot }).Select(SaveSet.NewestIn).Max();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static (bool Read, string? User) UserOf(int process)
    {
        if (CommandLine(process) is not { } line)
            return (false, null);
        var pointers = CommandLineToArgvW(line, out var count);
        if (pointers == IntPtr.Zero)
            return (false, null);
        try
        {
            for (var i = 1; i + 1 < count; i++)
                if (Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointers, i * IntPtr.Size)) == "--user")
                    return (true, Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointers, (i + 1) * IntPtr.Size)) is { Length: > 0 } user ? user : null);
            return (true, null);
        }
        finally
        {
            LocalFree(pointers);
        }
    }

    static string? CommandLine(int process)
    {
        var handle = OpenProcess(QueryLimited, false, process);
        if (handle == IntPtr.Zero)
            return null;
        var buffer = IntPtr.Zero;
        try
        {
            NtQueryInformationProcess(handle, CommandLineInformation, IntPtr.Zero, 0, out var needed);
            if (needed <= 0)
                return null;
            buffer = Marshal.AllocHGlobal(needed);
            if (NtQueryInformationProcess(handle, CommandLineInformation, buffer, needed, out _) != 0)
                return null;
            var length = (ushort)Marshal.ReadInt16(buffer);
            var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            return text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, length / 2);
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
            CloseHandle(handle);
        }
    }
}
