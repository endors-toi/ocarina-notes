using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace OcarinaNotes;

public static class Shortcuts
{
    const string Name = "Ocarina Notes.lnk";

    public static string StartMenu => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name);

    public static string Desktop => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name);

    public static void Apply(bool start, bool desktop)
    {
        Set(StartMenu, start);
        Set(Desktop, desktop);
    }

    public static void Set(string path, bool wanted)
    {
        var mine = !File.Exists(path) || Target(path) is not { } target || !File.Exists(target)
            || string.Equals(Path.GetFullPath(target), Path.GetFullPath(Installation.Exe), StringComparison.OrdinalIgnoreCase);
        if (!mine)
            return;
        if (!wanted)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(Installation.Exe);
            link.SetWorkingDirectory(Installation.Home);
            link.SetIconLocation(Installation.Exe, 0);
            link.SetDescription("Ocarina Notes");
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    static string? Target(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        var buffer = Marshal.AllocHGlobal(1040);
        try
        {
            ((IPersistFile)link).Load(path, 0);
            link.GetPath(buffer, 520, IntPtr.Zero, 0);
            return Marshal.PtrToStringUni(buffer) is { Length: > 0 } target ? target : null;
        }
        catch (Exception e) when (e is COMException or ArgumentException or IOException)
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink
    {
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath(IntPtr file, int size, IntPtr data, int flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr window, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
