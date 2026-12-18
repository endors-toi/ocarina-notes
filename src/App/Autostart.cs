using Microsoft.Win32;

namespace OcarinaNotes;

public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "OcarinaNotes";

    public const string TrayFlag = "--tray";

    static string Command => $"\"{Environment.ProcessPath}\" {TrayFlag}";

    static string? Named(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var close = command.IndexOf('"', 1);
            return close > 1 ? command[1..close] : null;
        }
        var space = command.IndexOf(' ');
        return space < 0 ? command : command[..space];
    }

    static bool NamesThis(string? command) =>
        Named(command) is { } path && string.Equals(Path.GetFullPath(path), Path.GetFullPath(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);

    static string? OtherCopy(string? command) =>
        command is not null && !NamesThis(command) && Named(command) is { } path && File.Exists(path) ? path : null;

    public static string? Other()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return OtherCopy(key?.GetValue(ValueName) as string);
    }

    public static void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        var value = key.GetValue(ValueName) as string;
        if (enabled)
        {
            if (OtherCopy(value) is null && value != Command)
                key.SetValue(ValueName, Command);
        }
        else if (NamesThis(value))
        {
            key.DeleteValue(ValueName);
        }
    }

    public static void Take()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (key.GetValue(ValueName) as string != Command)
            key.SetValue(ValueName, Command);
    }
}
