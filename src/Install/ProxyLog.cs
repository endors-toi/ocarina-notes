using System.Globalization;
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
    const string Loaded = "loaded,";
    const string GroupsOf = "groups of ";
    const string Group = "group ";
    const string StandingDown = "standing down";
    const string OtherGame = "standing down: this is not the game build";

    sealed class Session
    {
        public string? Runtime;
        public string? Version;
        public bool OtherGame;
        public bool StoodDown;
        public readonly Dictionary<string, string> Outcomes = new(StringComparer.Ordinal);
    }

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

    static bool Read(string line, out int process, out string message)
    {
        process = 0;
        message = "";
        var first = line.IndexOf("] [", StringComparison.Ordinal);
        if (first < 0)
            return false;
        var colon = line.IndexOf(':', first + 3);
        var second = line.IndexOf("] ", first + 3, StringComparison.Ordinal);
        if (second < 0 || colon < 0 || colon > second
            || !int.TryParse(line.AsSpan(first + 3, colon - first - 3), NumberStyles.None, CultureInfo.InvariantCulture, out process))
            return false;
        message = line[(second + 2)..].TrimEnd('\r');
        return true;
    }

    static List<Session> Sessions()
    {
        var sessions = new List<Session>();
        var open = new Dictionary<int, Session>();
        foreach (var line in TailLines())
        {
            if (!Read(line, out var process, out var message))
                continue;
            if (message.StartsWith(Loaded, StringComparison.Ordinal))
            {
                sessions.Add(open[process] = new Session());
                continue;
            }
            if (!open.TryGetValue(process, out var session))
                continue;
            if (message.StartsWith(StandingDown, StringComparison.Ordinal))
            {
                session.StoodDown = true;
                session.OtherGame |= message.StartsWith(OtherGame, StringComparison.Ordinal);
            }
            else if (message.StartsWith(GroupsOf, StringComparison.Ordinal))
            {
                var rest = message[GroupsOf.Length..];
                var space = rest.IndexOf(' ');
                session.Runtime = space < 0 ? rest : rest[..space];
                var named = space < 0 ? "" : rest[(space + 1)..].Trim();
                session.Version = named.Length == 0 || named.StartsWith('(') ? null : named;
            }
            else if (session.Runtime is not null && message.StartsWith(Group, StringComparison.Ordinal)
                && message.IndexOf(": ", StringComparison.Ordinal) is var cut && cut > Group.Length)
                session.Outcomes[message[Group.Length..cut]] = message[(cut + 2)..].Trim();
        }
        return sessions;
    }

    static Session? Newest(Port port) =>
        Sessions().LastOrDefault(s => s.Outcomes.Count > 0 && string.Equals(s.Runtime, port.ExeName, StringComparison.OrdinalIgnoreCase));

    public static bool NewestSessionStoodDown(Port port) => Newest(port) is { StoodDown: true };

    public static ProxyGroups? NewestSessionGroups(Port port)
    {
        try
        {
            return Newest(port) is { } newest ? new ProxyGroups(newest.Runtime!, newest.Version, newest.OtherGame, newest.Outcomes) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
