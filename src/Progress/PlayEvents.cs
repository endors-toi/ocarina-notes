namespace OcarinaNotes;

public sealed class PlayEvents
{
    const string BossPrefix = "Enemy_DungeonBoss_";
    const string LocationList = "location";
    const int ChestContents = 7;
    static readonly TimeSpan SaveBefore = TimeSpan.FromSeconds(5);
    static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(60);
    static readonly TimeSpan Together = TimeSpan.FromSeconds(60);
    static readonly HashSet<string> LeftOut = new(StringComparer.Ordinal)
    {
        "Obj_Rupee_Green", "Obj_Rupee_Blue", "Obj_Rupee_Red", "TBox_Rupee_Green", "TBox_Rupee_Blue", "TBox_Rupee_Red", "Pouch_Amiibo"
    };

    sealed record Digest(long Length, DateTime Written, IReadOnlyList<HistoryRow> Rows);

    readonly HistoryNames _history;
    readonly Func<ProgressLog?> _progress;
    readonly Func<MapCatalogData?> _maps;
    readonly Dictionary<string, Digest> _days = new(StringComparer.OrdinalIgnoreCase);

    public PlayEvents(HistoryNames history, Func<ProgressLog?> progress, Func<MapCatalogData?> maps)
    {
        _history = history;
        _progress = progress;
        _maps = maps;
    }

    public IReadOnlyList<RecordEntry> Build(MessageNames names, IReadOnlyList<TotalsReading> totals, IReadOnlyList<EarnedMedal> written)
    {
        var rows = Rows();
        if (!rows.Any(r => r.FromSave))
            return Array.Empty<RecordEntry>();
        var entries = new List<RecordEntry>();
        var repeats = new Dictionary<(long, int, uint, uint, long, long), int>();
        foreach (var row in rows.Where(r => r.FromSave))
        {
            var nth = repeats[row.Key] = repeats.GetValueOrDefault(row.Key) + 1;
            switch (row.Type)
            {
                case PlayLog.Loaded:
                    Add("load_save_data", "");
                    break;
                case DayTally.Death:
                    Add("game_over", "");
                    break;
                case DayTally.Defeat when _history.Actor(row.H2) is { } foe && Boss(foe):
                    Add("defeat_enemy", foe);
                    break;
                case DayTally.Pickup when row.I1 == ChestContents && _history.Actor(row.H1) is { } item
                    && !LeftOut.Contains(item) && HistoryWords.Named(item, names) != item:
                    Add("get_item", item);
                    break;
            }

            void Add(string type, string target)
            {
                if (entries.Count == 0 || entries[^1] is var last && (last.Type != type || last.Target != target || row.Time - last.Time > Together))
                    entries.Add(Entry(row, nth, type, target, names));
            }
        }
        foreach (var (row, stage) in Discoveries(rows))
            entries.Add(Entry(row, 1, "discover_location", stage, names));
        var heard = written.Select(m => (m.Counter, m.Threshold)).ToHashSet();
        foreach (var medal in PlayFigures.Medals(totals, written).Dated)
            if (!heard.Contains((medal.Counter, medal.Threshold))
                && rows.Any(r => r is { Type: PlayLog.Written, FromSave: true } && r.Time >= medal.Time - SaveBefore && r.Time <= medal.Time + SaveAfter))
            {
                var id = $"{medal.Counter}_{medal.Threshold}";
                entries.Add(new RecordEntry($"log:{id}", medal.Time, TodaysRecord.MilestoneText(id), EntryKind.Milestone, null, id) { Type = TodaysRecord.MilestoneType, Target = id, FromSave = true });
            }
        return entries;
    }

    static RecordEntry Entry(HistoryRow row, int nth, string type, string target, MessageNames names) =>
        new($"log:{row.Time:yyyyMMdd}:{row.Secs}:{row.Type}:{row.H1:x8}:{row.H2:x8}:{row.I1}:{nth}", row.Time, TodaysRecord.PhotoText(type, target, names), EntryKind.Photo, null,
            target.Length == 0 ? type : $"{type} · {target}") { Type = type, Target = target, FromSave = true };

    static bool Boss(string foe) => foe.StartsWith(BossPrefix, StringComparison.Ordinal) && foe.IndexOf('_', BossPrefix.Length) < 0;

    IEnumerable<(HistoryRow Row, string Stage)> Discoveries(IReadOnlyList<HistoryRow> rows)
    {
        if (_maps() is not { } maps || _progress() is not { } progress || SaveLists.All.FirstOrDefault(l => l.Name == LocationList) is not { } list)
            yield break;
        DateTime? from = null;
        byte[]? before = null;
        var found = new Dictionary<int, (DateTime From, DateTime Until)>();
        foreach (var (time, lists) in progress.Replay())
        {
            if (!lists.TryGetValue(LocationList, out var now))
                continue;
            if (before is not null && from is { } since)
                for (var bit = 0; bit < Math.Min(before.Length, now.Length) * 8; bit++)
                    if ((now[bit >> 3] >> (bit & 7) & 1) == 1 && (before[bit >> 3] >> (bit & 7) & 1) == 0)
                        found.TryAdd(bit, (since, time));
            before ??= new byte[now.Length];
            for (var i = 0; i < Math.Min(before.Length, now.Length); i++)
                before[i] |= now[i];
            from ??= time;
        }
        if (found.Count == 0)
            yield break;
        var visits = new Dictionary<uint, int>();
        for (var i = 0; i < list.Sources.Length; i++)
            if (list.Sources[i] is [{ Kind: SaveBitKind.Flag } source])
                visits.TryAdd((uint)source.Value, i);
        var told = new HashSet<int>();
        foreach (var row in rows.Where(r => r.Type == DayTally.StageChange))
            if (_history.Stage(row.H2) is { } stage && maps.AreaOf(stage) is { } area && visits.TryGetValue(area.Area.VisitFlag, out var bit)
                && found.TryGetValue(bit, out var span) && row.Time >= span.From && row.Time <= span.Until + SaveBefore && told.Add(bit) && row.FromSave)
                yield return (row, stage);
    }

    IReadOnlyList<HistoryRow> Rows()
    {
        lock (_days)
        {
            foreach (var day in DailyHistory.Days())
            {
                var file = new FileInfo(DailyHistory.FileFor(day));
                if (!file.Exists || _days.TryGetValue(file.FullName, out var known) && known.Length == file.Length && known.Written == file.LastWriteTimeUtc)
                    continue;
                var (length, written) = (file.Length, file.LastWriteTimeUtc);
                _days[file.FullName] = new Digest(length, written, DailyHistory.Read(day, out _).Where(Matters).ToList());
            }
            return _days.Values.SelectMany(d => d.Rows).OrderBy(r => r.Time).ToList();
        }
    }

    static bool Matters(HistoryRow row) =>
        row.Type is PlayLog.Loaded or PlayLog.Written or DayTally.Death or DayTally.Defeat or DayTally.StageChange
        || row.Type == DayTally.Pickup && row.I1 == ChestContents;
}
