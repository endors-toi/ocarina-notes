using System.Globalization;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public sealed record GameSession(DateTime Start, DateTime End, int File, IReadOnlyList<string> Mods, string? RunId, bool Live)
{
    public ProxyRun? Run { get; init; }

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
    const int Kept = 4;
    const int HeadLines = 4000;
    static readonly Regex Played = new(@"^\[[^\]]*\] save files: file (\d+) of \d+", RegexOptions.CultureInvariant);
    static readonly Regex Identified = new(@"^\[[^\]]*\] run_id: ([0-9a-f]+)$", RegexOptions.CultureInvariant);
    static readonly Regex Loaded = new(@"^\[[^\]]*\] mods: (.+): \d+ RomFS files?$", RegexOptions.CultureInvariant);
    static readonly Regex Built = new(@"^\[[^\]]*\] mods: (.+?) (?:is built into the game|changed since the game was built)", RegexOptions.CultureInvariant);
    static readonly char[] Separators = ['/', '\\'];
    static readonly object Lock = new();
    static readonly Dictionary<string, (DateTime Created, long Length, bool Whole, Head Head)> Heads = new(StringComparer.OrdinalIgnoreCase);

    sealed record Head(int File, IReadOnlyList<string> Mods, string? RunId);

    static string LogPath(string game, int number) =>
        Path.Combine(game, number == 0 ? "triforce_log.txt" : $"triforce_log.{number.ToString(CultureInfo.InvariantCulture)}.txt");

    public static IReadOnlyList<GameSession> Read(string game, int? playing, IReadOnlyList<ProxyRun> runs)
    {
        var running = playing is not null;
        var sessions = new List<GameSession>();
        if (game.Length == 0)
            return sessions;
        DateTime? before = null;
        for (var number = Kept; number >= 0; number--)
        {
            var path = LogPath(game, number);
            try
            {
                if (!File.Exists(path))
                    continue;
                var start = Whole(File.GetCreationTime(path));
                var end = number == 0 && running ? DateTime.Now : File.GetLastWriteTime(path);
                if (before is { } last && start < last)
                    start = last;
                before = end;
                if (start > end)
                    continue;
                var head = HeadOf(path);
                if (head.File == 0)
                    continue;
                var live = number == 0 && running;
                sessions.Add(new GameSession(start, end, head.File, head.Mods, head.RunId, live).With(runs, live ? playing : null));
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
        for (var number = 0; number <= Kept; number++)
        {
            var path = LogPath(game, number);
            try
            {
                if (File.Exists(path) && HeadOf(path) is { } head && head.RunId == runId)
                    return head.File == 0 ? null : head.File;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    static DateTime Whole(DateTime time) => new(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond, time.Kind);

    static Head HeadOf(string path)
    {
        var created = File.GetCreationTimeUtc(path);
        var length = new FileInfo(path).Length;
        lock (Lock)
            if (Heads.TryGetValue(path, out var known) && known.Created == created && (known.Whole || known.Length == length))
                return known.Head;
        var file = 0;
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
                    Add(mods, loaded.Groups[1].Value);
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
