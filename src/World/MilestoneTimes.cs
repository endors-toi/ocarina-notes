using System.Globalization;

namespace OcarinaNotes;

public static class MilestoneTimes
{
    public const long Gap = 3600;
    const string Played = "playtime_total";
    static readonly string[] Lists = { Quests.List, Quests.SongList, Milestones.PlaceList };

    public static string Key(string list, int bit) => $"{list}:{bit.ToString(CultureInfo.InvariantCulture)}";

    public static IReadOnlyDictionary<string, long> Own(IReadOnlyList<SaveSlot> states, GameDataTable? table, IReadOnlyList<TotalsReading>? totals, ProgressLog? progress)
    {
        var points = new List<(long Played, Func<string, byte[]?> List)>();
        if (table is not null)
            foreach (var slot in states)
            {
                if (slot.Totals() is not { } values || !values.TryGetValue(Played, out var played) || played <= 0)
                    continue;
                var lists = SaveProgress.Of(slot, table);
                points.Add((played, key => lists.Lists.GetValueOrDefault(key)));
            }
        if (progress is not null && totals is { Count: > 0 })
        {
            var replay = progress.Replay().ToList();
            foreach (var reading in totals)
            {
                if (!reading.Values.TryGetValue(Played, out var played) || played <= 0)
                    continue;
                var at = replay.LastOrDefault(r => r.Time <= reading.Saved);
                if (at.Lists is { } lists)
                    points.Add((played, key => lists.GetValueOrDefault(key)));
            }
        }
        points.Sort((a, b) => a.Played.CompareTo(b.Played));
        var times = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var list in Lists)
        {
            var bits = (MapSync.ListBytes(list) ?? 0) * 8;
            for (var bit = 0; bit < bits; bit++)
            {
                var first = points.FindIndex(p => p.List(list) is { } bytes && GameProgress.Bit(bytes, bit));
                if (first <= 0 || points[first - 1].List(list) is null || points[first].Played - points[first - 1].Played > Gap)
                    continue;
                times[Key(list, bit)] = points[first].Played;
            }
        }
        return times;
    }
}
