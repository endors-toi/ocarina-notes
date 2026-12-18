using System.Diagnostics;
using Microsoft.Win32;

namespace OcarinaNotes;

public static class Installation
{
    public const string Folder = "ocarina_notes";
    public const string ExeName = "OcarinaNotes.exe";
    public const string InstalledFlag = "--installed";
    public const string UninstallFlag = "--uninstall";
    public const string UninstallEvent = @"Local\OcarinaNotes.Uninstall";
    const string Key = @"Software\OcarinaNotes";
    const string InstalledValue = "Installed";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OcarinaNotes";
    const string WriteTest = "OcarinaNotes.write-test";

    public static string? GameFolder { get; } = Find();

    public static bool Installed => GameFolder is not null;

#if DEBUG
    public static bool Setup => false;
#else
    public static bool Setup => !Installed;
#endif

    public static string SetupData => Path.Combine(Path.GetTempPath(), "OcarinaNotes-setup");

    public static string Exe => Environment.ProcessPath!;

    public static string Home => Path.GetDirectoryName(Exe)!;

    public static string In(string triforce) => Path.Combine(triforce, Folder);

    public static string ExeIn(string triforce) => Path.Combine(In(triforce), ExeName);

    static string? Find()
    {
#if DEBUG
        return null;
#else
        var home = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Environment.ProcessPath!) ?? "");
        if (!string.Equals(Path.GetFileName(home), Folder, StringComparison.OrdinalIgnoreCase))
            return null;
        var parent = Path.GetDirectoryName(home);
        return parent is not null && Port.Detect(parent) is not null ? Path.TrimEndingDirectorySeparator(parent) : null;
#endif
    }

    public static bool Writable(string folder)
    {
        try
        {
            var test = Path.Combine(folder, WriteTest);
            File.WriteAllBytes(test, Array.Empty<byte>());
            File.Delete(test);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static string? Argument(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static Version? VersionOf(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public static string? Registered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(InstalledValue) as string is { Length: > 0 } path ? path : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public static void Register(string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (key.GetValue(InstalledValue) as string != exe)
            key.SetValue(InstalledValue, exe);
    }

    public static bool Start(string exe, IEnumerable<string> args)
    {
        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    public static void Repoint(Config config, Logger log)
    {
        if (!Installed)
            return;
        var problems = new List<string>();
        void Try(string what, Action act)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                problems.Add($"{what}: {e.Message}");
            }
        }
        Try("the installed copy's place", () => Register(Exe));
        Try("the Installed apps entry", WriteEntry);
        Try("the shortcuts", () => Shortcuts.Apply(config.ShortcutStart, config.ShortcutDesktop));
        if (config.StartWithWindows)
            Try("Start with Windows", Autostart.Take);
        log.Write(problems.Count == 0
            ? $"Install: Windows' pointers name {Home}"
            : $"Install: some of Windows' pointers could not be set: {string.Join("; ", problems)}");
    }

    static void WriteEntry()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Ocarina Notes");
        key.SetValue("DisplayVersion", Updater.CurrentText);
        key.SetValue("DisplayIcon", Exe);
        key.SetValue("InstallLocation", Home);
        key.SetValue("UninstallString", $"\"{Exe}\" {UninstallFlag}");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, Size(Home) / 1024), RegistryValueKind.DWord);
    }

    static long Size(string folder)
    {
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                total += file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return total;
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
    }

    public static void Clean(bool everything, Logger log)
    {
        static string Quoted(string path) => "'" + path.Replace("'", "''") + "'";
        var files = new[] { Exe, Exe + ".old", Exe + ".new" };
        var entries = everything ? DataDir.Entries.Select(e => Path.Combine(DataDir.Root, e)).ToArray() : Array.Empty<string>();
        var script = string.Join("\n",
            $"$p = Get-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue",
            "if ($p) { $p.WaitForExit() }",
            "Start-Sleep -Milliseconds 300",
            $"foreach ($f in @({string.Join(",", files.Select(Quoted))})) {{",
            "  for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $f); $i++) {",
            "    Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue",
            "    if (Test-Path -LiteralPath $f) { Start-Sleep -Milliseconds 250 }",
            "  }",
            "}",
            entries.Length == 0 ? "" : $"foreach ($e in @({string.Join(",", entries.Select(Quoted))})) {{ if (Test-Path -LiteralPath $e) {{ Remove-Item -LiteralPath $e -Recurse -Force -ErrorAction SilentlyContinue }} }}",
            $"$dir = {Quoted(Home)}",
            "if ((Test-Path -LiteralPath $dir) -and -not (Get-ChildItem -LiteralPath $dir -Force)) { Remove-Item -LiteralPath $dir -Force -ErrorAction SilentlyContinue }");
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        try
        {
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            };
            foreach (var arg in new[] { "-NoProfile", "-WindowStyle", "Hidden", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            log.Write(everything
                ? $"Uninstall: Ocarina Notes and everything it collected are removed from {Home} once it quits"
                : $"Uninstall: Ocarina Notes is removed from {Home} once it quits; what it collected stays there");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            log.Write($"Uninstall: the cleanup could not be started, so {Exe} stays: {e.Message}");
        }
    }
}
