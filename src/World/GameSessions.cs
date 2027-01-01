using System.Globalization;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public sealed record GameSession(DateTime Start, DateTime End, int File, IReadOnlyList<string> Mods, string? RunId, bool Live)
{
    public ProxyRun? Run { get; init; }

    public bool Cheats { get; init; }

    public bool Wrote(RunState state) =>
        state.Slot.Saved is { } saved && saved >= Start && saved <= End && state.Files.Contains(File)
        && (Run is not { Hears: true } heard || heard.Touches.Any(t => t.Wrote(state.Slot)));

    public GameSession With(IReadOnlyList<ProxyRun> runs, int? playing) =>
        this with
        {
            Run = (RunId is null ? null : runs.LastOrDefault(r => r.RunId == RunId))
                ?? (playing is { } process ? runs.LastOrDefault(r => r.Process == process) : null)
        };
}

public static class GameSessions
{
    const int Kept = PortPlace.OlderLogs;
    const int HeadLines = 4000;
    static readonly Regex Played = new(@"^\[[^\]]*\] save files: file (\d+) of \d+", RegexOptions.CultureInvariant);
    static readonly Regex Identified = new(@"^\[[^\]]*\] run_id: ([0-9a-f]+)$", RegexOptions.CultureInvariant);
    static readonly Regex Loaded = new(@"^\[[^\]]*\] mods: (.+): \d+ RomFS files?(?: \(.*\)|, .*)?$", RegexOptions.CultureInvariant);
    static readonly Regex Built = new(@"^\[[^\]]*\] mods: (.+?) (?:is built into the game|changed since the game was built)", RegexOptions.CultureInvariant);
    static readonly char[] Separators = ['/', '\\'];
    static readonly object Lock = new();
    static readonly Dictionary<string, (DateTime Created, long Length, bool Whole, Head Head)> Heads = new(StringComparer.OrdinalIgnoreCase);

    sealed record Head(int File, IReadOnlyList<string> Mods, string? RunId);

    static readonly TimeSpan Started = TimeSpan.FromSeconds(30);
    const string OwnMods = "system/";

    public static bool Tied(PortPlace place, ProxyRun run)
    {
        var logs = Enumerable.Range(0, PortPlace.OlderLogs + 1).Select(place.Log).Where(File.Exists).ToList();
        try
        {
            return run.RunId is { } id
                ? logs.Any(l => HeadOf(l, place).RunId == id)
                : logs.Count(l => (File.GetCreationTime(l) - run.Loaded).Duration() <= Started) == 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static ProxyRun? Beside(DateTime created, IReadOnlyList<ProxyRun> runs) =>
        runs.Where(r => r.RunId is null && (r.Loaded - created).Duration() <= Started).ToList() is [var only] ? only : null;

    public static IReadOnlyList<GameSession> Read(PortPlace place, int? playing, IReadOnlyList<ProxyRun> runs)
    {
        var running = playing is not null;
        var sessions = new List<GameSession>();
        if (place.Folder.Length == 0)
            return sessions;
        DateTime? before = null;
        for (var number = Kept; number >= 0; number--)
        {
            var path = place.Log(number);
            try
            {
                if (!File.Exists(path))
                    continue;
                var created = File.GetCreationTime(path);
                var start = Whole(created);
                var end = number == 0 && running ? DateTime.Now : File.GetLastWriteTime(path);
                if (before is { } last && start < last)
                    start = last;
                before = end;
                if (start > end)
                    continue;
                var head = HeadOf(path, place);
                if (head.File == 0)
                    continue;
                var live = number == 0 && running;
                var session = new GameSession(start, end, head.File, head.Mods, head.RunId, live).With(runs, live ? playing : null);
                sessions.Add(session.Run is null && place.Port != Port.Triforce && Beside(created, runs) is { } run ? session with { Run = run } : session);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return sessions;
    }

    public static int? FileOf(string game, string runId)
    {
        if (game.Length == 0)
            return null;
        var place = PortPlace.Of(Port.Triforce, game);
        for (var number = 0; number <= Kept; number++)
        {
            var path = place.Log(number);
            try
            {
                if (File.Exists(path) && HeadOf(path, place) is { } head && head.RunId == runId)
                    return head.File == 0 ? null : head.File;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    static DateTime Whole(DateTime time) => new(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond, time.Kind);

    static Head HeadOf(string path, PortPlace place)
    {
        var created = File.GetCreationTimeUtc(path);
        var length = new FileInfo(path).Length;
        lock (Lock)
            if (Heads.TryGetValue(path, out var known) && known.Created == created && (known.Whole || known.Length == length))
                return known.Head;
        var file = place.Port == Port.Triforce ? 0 : 1;
        string? id = null;
        var mods = new List<string>();
        var lines = 0;
        using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
            for (; lines < HeadLines && reader.ReadLine() is { } line; lines++)
            {
                if (id is null && Identified.Match(line) is { Success: true } identified)
                    id = identified.Groups[1].Value;
                else if (Played.Match(line) is { Success: true } played)
                    file = int.Parse(played.Groups[1].Value, CultureInfo.InvariantCulture);
                else if (Loaded.Match(line) is { Success: true } loaded)
                {
                    if (place.Port.Family != PortFamily.Profile || !loaded.Groups[1].Value.StartsWith(OwnMods, StringComparison.Ordinal))
                        Add(mods, loaded.Groups[1].Value);
                }
                else if (Built.Match(line) is { Success: true } built)
                    Add(mods, ModOf(built.Groups[1].Value));
            }
        var head = new Head(file, mods, id);
        lock (Lock)
            Heads[path] = (created, length, lines >= HeadLines, head);
        return head;
    }

    static void Add(List<string> mods, string name)
    {
        if (name.Length > 0 && !mods.Contains(name, StringComparer.OrdinalIgnoreCase))
            mods.Add(name);
    }

    static string ModOf(string named)
    {
        var parts = named.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        var code = Array.FindIndex(parts, p => string.Equals(p, "exefs", StringComparison.OrdinalIgnoreCase));
        return code > 0 ? parts[code - 1] : parts.Length > 0 ? parts[^1] : "";
    }
}
