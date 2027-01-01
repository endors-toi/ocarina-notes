using System.Globalization;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed class PlayLogKeeper : IDisposable
{
    const string Record = "playlog.json";
    const string HistoryFolder = "history";
    const int Rule = 1;

    readonly Logger _log;
    readonly SaveLibrary _library;
    readonly DailyHistory _history;
    readonly object _lock = new();
    readonly HashSet<string> _findings = new(StringComparer.Ordinal);

    public PlayLogKeeper(Logger log, SaveLibrary library, DailyHistory history)
    {
        _log = log;
        _library = library;
        _history = history;
        library.Kept += Take;
        Task.Run(Backfill);
    }

    void Backfill()
    {
        foreach (var save in _library.Saves.Where(s => s is { HasCopy: true, Fresh: false }).OrderByDescending(s => s.Id == _library.Active?.Id))
        {
            if (save.Files is { } files && files.TryGetValue(SaveSet.OptionFile, out var hash) && Known(save).Hash == hash)
                continue;
            try
            {
                Take(save, SaveSet.Read(save.Copy, null));
            }
            catch (Exception e)
            {
                Finding($"copy:{save.Id}", $"{save.Id}'s copy could not be read for its play log: {e.GetType().Name}: {e.Message}");
            }
        }
    }

    void Take(LibrarySave save, SaveSet set)
    {
        lock (_lock)
            try
            {
                if (save.PlayId is not { } play || !set.Files.TryGetValue(SaveSet.OptionFile, out var hash))
                    return;
                var known = Known(save);
                if (known.Hash == hash)
                    return;
                var reading = PlayLog.Read(set);
                if (reading.Problem is { } problem)
                {
                    Finding($"{save.Id}:{problem}", $"{save.Id}'s play log is not read: {problem}");
                    return;
                }
                if (reading.Rows.Count == 0)
                    return;
                var rows = reading.For(play);
                var added = _history.Merge(Path.Combine(save.Folder, HistoryFolder), rows);
                if (reading.Unplaced > 0)
                    Finding($"unplaced:{save.Id}", $"{reading.Unplaced} entries of {save.Id}'s play log belong to no playthrough that can be told, and are left out");
                if (reading.Full && known.Newest is { } newest && reading.Rows[0].Time > newest)
                    _log.Write($"Play log: {save.Id} played more than the game's log holds; what it recorded between {Stamp(newest)} and {Stamp(reading.Rows[0].Time)} is lost");
                if (added > 0)
                    _log.Write($"Play log: {added} entr{(added == 1 ? "y" : "ies")} of {save.Id} the session did not hear, taken from the save ({rows.Count} of its {reading.Rows.Count} entries are this playthrough's)");
                AtomicFile.Write(Path.Combine(save.Folder, Record), new JsonObject
                {
                    ["rule"] = Rule,
                    ["option"] = hash,
                    ["newest"] = reading.Rows[^1].Time.ToString("O", CultureInfo.InvariantCulture)
                }.ToJsonString());
            }
            catch (Exception e)
            {
                Finding($"take:{save.Id}:{e.Message}", $"{save.Id}'s play log could not be kept: {e.GetType().Name}: {e.Message}; it is read again at the next change");
            }
    }

    static (string? Hash, DateTime? Newest) Known(LibrarySave save)
    {
        try
        {
            var path = Path.Combine(save.Folder, Record);
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject record || record["rule"]?.GetValue<int>() != Rule)
                return default;
            var newest = DateTime.TryParse(record["newest"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at.ToLocalTime() : (DateTime?)null;
            return (record["option"]?.GetValue<string>(), newest);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return default;
        }
    }

    static string Stamp(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    void Finding(string key, string what)
    {
        lock (_findings)
            if (!_findings.Add(key))
                return;
        _log.Write($"Play log: {what}");
    }

    public void Dispose() => _library.Kept -= Take;
}
