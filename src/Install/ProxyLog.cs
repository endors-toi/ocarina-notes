using System.Text;

namespace OcarinaNotes;

public sealed record ProxyGroups(string Runtime, string? Version, bool OtherGame, IReadOnlyDictionary<string, string> Outcomes)
{
    public const string Core = "core";
    public const string Photo = "photo";
    public const string Reader = "reader";
    public const string Tab = "tab";
    public const string Saves = "saves";
    public const string NotOffered = "left out (tab=0)";

    public string? Outcome(string group) => Outcomes.TryGetValue(group, out var outcome) ? outcome : null;

    public bool Installed(string group) => Outcome(group) == "installed";
}

public static class ProxyLog
{
    const int Tail = 256 * 1024;
    const string GroupsOf = "groups of ";
    const string Group = "group ";
    const string OtherGame = "standing down: this is not the game build";

    static string[] TailLines()
    {
        if (!File.Exists(DataDir.ProxyLog))
            return Array.Empty<string>();
        using var stream = new FileStream(DataDir.ProxyLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = Math.Max(0, stream.Length - Tail);
        stream.Seek(start, SeekOrigin.Begin);
        var buffer = new byte[stream.Length - start];
        stream.ReadExactly(buffer);
        return Encoding.UTF8.GetString(buffer).Split('\n');
    }

    static string? Message(string line)
    {
        var first = line.IndexOf("] [", StringComparison.Ordinal);
        if (first < 0)
            return null;
        var second = line.IndexOf("] ", first + 3, StringComparison.Ordinal);
        return second < 0 ? null : line[(second + 2)..].TrimEnd('\r');
    }

    public static bool NewestSessionStoodDown()
    {
        var stoodDown = false;
        foreach (var line in TailLines())
        {
            if (line.Contains("] loaded,"))
                stoodDown = false;
            else if (line.Contains("] standing down"))
                stoodDown = true;
        }
        return stoodDown;
    }

    public static ProxyGroups? NewestSessionGroups(Port port)
    {
        ProxyGroups? newest = null;
        string? runtime = null;
        string? version = null;
        var otherGame = false;
        Dictionary<string, string>? outcomes = null;
        void Close()
        {
            if (runtime is not null && outcomes is { Count: > 0 } && string.Equals(runtime, port.ExeName, StringComparison.OrdinalIgnoreCase))
                newest = new ProxyGroups(runtime, version, otherGame, outcomes);
        }
        try
        {
            foreach (var line in TailLines())
            {
                if (line.Contains("] loaded,"))
                {
                    Close();
                    runtime = null;
                    version = null;
                    otherGame = false;
                    outcomes = null;
                    continue;
                }
                if (Message(line) is not { } message)
                    continue;
                if (message.StartsWith(OtherGame, StringComparison.Ordinal))
                    otherGame = true;
                else if (message.StartsWith(GroupsOf, StringComparison.Ordinal))
                {
                    var rest = message[GroupsOf.Length..];
                    var space = rest.IndexOf(' ');
                    runtime = space < 0 ? rest : rest[..space];
                    var named = space < 0 ? "" : rest[(space + 1)..].Trim();
                    version = named.Length == 0 || named.StartsWith('(') ? null : named;
                    outcomes = new Dictionary<string, string>(StringComparer.Ordinal);
                }
                else if (outcomes is not null && message.StartsWith(Group, StringComparison.Ordinal))
                {
                    var colon = message.IndexOf(": ", StringComparison.Ordinal);
                    if (colon > Group.Length)
                        outcomes[message[Group.Length..colon]] = message[(colon + 2)..].Trim();
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        Close();
        return newest;
    }
}
