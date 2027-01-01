using System.Buffers.Binary;

namespace OcarinaNotes;

public sealed record TrailPoint(DateTime Time, float X, float Y, float Z, uint Stage, int Floor, int Room);

public sealed record PlayStretch(int Start, int End, bool Title, uint? PlayId);

public sealed record PlayLogReading(IReadOnlyList<HistoryRow> Rows, IReadOnlyList<PlayStretch> Stretches, bool Full, string? Problem)
{
    public IReadOnlyList<HistoryRow> For(uint playId) =>
        Stretches.Where(s => !s.Title && s.PlayId == playId).SelectMany(s => Rows.Skip(s.Start).Take(s.End - s.Start)).ToList();

    public int Unplaced => Stretches.Where(s => !s.Title && s.PlayId is null).Sum(s => s.End - s.Start);
}

public static class PlayLog
{
    public const int Capacity = 1024;
    internal const int Loaded = 17;
    internal const int Started = 22;
    internal const int Written = 26;
    const uint History = 0x5392E233;
    const uint HistoryNext = 0x25418E68;
    const uint HistoryCount = 0xE110CEB6;
    const uint Trail = 0x3C99C416;
    const uint TrailNext = 0x9B03CB4F;
    const uint TrailCount = 0xC2A3144C;
    const int HistorySize = 24;
    const int TrailSize = 16;
    const int StartingItem = 8;
    const int StartingItems = 4;
    const int FirstYear = 2026;
    const long YearStep = 180L * 24 * 3600;
    static readonly TimeSpan CaptionBefore = TimeSpan.FromSeconds(60);
    static readonly TimeSpan CaptionAfter = TimeSpan.FromSeconds(5);
    static readonly TimeSpan SameDay = TimeSpan.FromDays(1);

    public static PlayLogReading Read(SaveSet set)
    {
        if (set.Option is not { } option)
            return Nothing("the save has no option.sav");
        if (Elements(option, History, HistoryNext, HistoryCount, HistorySize) is not { } raw)
            return Nothing("option.sav holds no play log the companion reads");
        if (raw.Count == 0)
            return new PlayLogReading(Array.Empty<HistoryRow>(), Array.Empty<PlayStretch>(), false, null);
        var secs = raw.Select(e => (long)BinaryPrimitives.ReadUInt32LittleEndian(e)).ToArray();
        if (Dates(secs, i => (int)Word(raw[i], 4), i => (int)Word(raw[i], 16), set) is not { } times)
            return Nothing("the play log's clock agrees with no slot's own time");
        var rows = new List<HistoryRow>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
            rows.Add(new HistoryRow(times[i], (int)Word(raw[i], 4), Word(raw[i], 8), Word(raw[i], 12), (int)Word(raw[i], 16), (int)Word(raw[i], 20), secs[i]) { FromSave = true });
        return new PlayLogReading(rows, Place(rows, set), raw.Count == Capacity, null);
    }

    public static IReadOnlyList<TrailPoint> Points(SaveSet set)
    {
        if (set.Option is not { } option || Elements(option, Trail, TrailNext, TrailCount, TrailSize) is not { Count: > 0 } raw)
            return Array.Empty<TrailPoint>();
        var secs = raw.Select(e => (long)BinaryPrimitives.ReadUInt32LittleEndian(e)).ToArray();
        if (Dates(secs, _ => 0, _ => 0, set) is not { } times)
            return Array.Empty<TrailPoint>();
        var points = new List<TrailPoint>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var packed = Word(raw[i], 4);
            var room = Word(raw[i], 12);
            points.Add(new TrailPoint(times[i], (int)(packed & 0x7FF) - 1000, (int)(packed >> 22) - 500, (int)(packed >> 11 & 0x7FF) - 1000,
                Word(raw[i], 8), (int)(room >> 8) - 128, (int)(room & 0xFF) - 128));
        }
        return points;
    }

    public static SaveSlot? LastSlot(SaveSet set)
    {
        var rows = Read(set).Rows;
        return rows.LastOrDefault(r => r.Type is Loaded or Written) is { } row ? set.Slots.FirstOrDefault(s => NumberOf(s, rows) == row.I1) : null;
    }

    static int NumberOf(SaveSlot slot, IReadOnlyList<HistoryRow> rows)
    {
        if (slot.Index < SaveSet.Shown)
            return slot.Index;
        return slot.Saved is { } saved && rows.LastOrDefault(r => r.Type == Written && r.I1 >= SaveSet.Shown && r.Time - saved is var apart && apart <= CaptionBefore && apart >= -CaptionAfter) is { } wrote
            ? (int)wrote.I1
            : -1;
    }

    static PlayLogReading Nothing(string why) => new(Array.Empty<HistoryRow>(), Array.Empty<PlayStretch>(), false, why);

    static uint Word(byte[] element, int at) => BinaryPrimitives.ReadUInt32LittleEndian(element.AsSpan(at));

    static List<byte[]>? Elements(SaveFile file, uint ring, uint next, uint count, int size)
    {
        if (file.Binary(ring) is not { } bytes || bytes.Length != Capacity * size
            || file.Int(next) is not { } at || file.Int(count) is not { } held
            || at is < 0 or >= Capacity || held is < 0 or > Capacity)
            return null;
        var first = held == Capacity ? at : 0;
        return Enumerable.Range(0, held).Select(i => bytes.AsSpan((first + i) % Capacity * size, size).ToArray()).ToList();
    }

    static DateTime[]? Dates(long[] secs, Func<int, int> type, Func<int, int> slot, SaveSet set)
    {
        if (set.Newest?.Saved is not { } newest)
            return null;
        var wraps = new int[secs.Length];
        for (var i = 1; i < secs.Length; i++)
            wraps[i] = wraps[i - 1] + (secs[i - 1] - secs[i] > YearStep ? 1 : 0);
        var last = wraps[^1];
        var saves = Enumerable.Range(0, secs.Length).Where(i => type(i) == Written).ToList();
        for (var year = FirstYear; year <= Math.Max(FirstYear, newest.Year + 1); year++)
        {
            DateTime At(int i) => new DateTime(year - last + wraps[i], 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs[i]).ToLocalTime();
            var agrees = saves.Any(i => set.Slot(SaveSet.SlotName(slot(i)))?.Saved is { } saved && (At(i) - saved).Duration() < SameDay)
                || At(secs.Length - 1) >= newest - SameDay && At(secs.Length - 1) < newest.AddYears(1) - SameDay && !saves.Any(i => slot(i) == set.Newest.Index && At(i) - newest > SameDay);
            if (agrees)
                return Enumerable.Range(0, secs.Length).Select(At).ToArray();
        }
        return null;
    }

    static IReadOnlyList<PlayStretch> Place(List<HistoryRow> rows, SaveSet set)
    {
        var cuts = new SortedDictionary<int, (bool Title, bool NewGame, int Slot)> { [0] = (false, false, -1) };
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Type == Started)
                cuts[i] = (true, false, -1);
            else if (rows[i].Type == Loaded)
                cuts[Second(rows, i)] = (false, false, (int)rows[i].I1);
            else if (Begins(rows, i))
                cuts[Second(rows, i)] = (false, true, -1);
        var starts = cuts.ToList();
        var stretches = starts.Select((c, n) => (Start: c.Key, End: n + 1 < starts.Count ? starts[n + 1].Key : rows.Count, c.Value.Title, c.Value.NewGame, c.Value.Slot)).ToList();

        var group = Enumerable.Range(0, stretches.Count).ToArray();
        int Root(int n) => group[n] == n ? n : group[n] = Root(group[n]);
        var wrote = new Dictionary<int, int>();
        var lastWrite = new Dictionary<int, int>();
        var writer = new Dictionary<int, int>();
        for (var n = 0; n < stretches.Count; n++)
        {
            if (stretches[n].Slot >= 0 && wrote.TryGetValue(stretches[n].Slot, out var from))
                group[Root(n)] = Root(from);
            for (var i = stretches[n].Start; i < stretches[n].End; i++)
                if (rows[i].Type == Written)
                {
                    wrote[(int)rows[i].I1] = n;
                    lastWrite[(int)rows[i].I1] = i;
                    writer[(int)rows[i].I1] = n;
                }
        }

        var ids = new Dictionary<int, HashSet<uint>>();
        void Tell(int n, uint? id)
        {
            if (id is not { } known)
                return;
            if (!ids.TryGetValue(Root(n), out var held))
                ids[Root(n)] = held = new HashSet<uint>();
            held.Add(known);
        }
        foreach (var slot in set.Slots)
        {
            if (slot.Saved is not { } saved || NumberOf(slot, rows) is var number && number < 0)
                continue;
            if (lastWrite.TryGetValue(number, out var at) && rows[at].Time - saved is var apart && apart <= CaptionBefore && apart >= -CaptionAfter)
                Tell(writer[number], slot.PlayId);
            for (var n = 0; n < stretches.Count; n++)
                if (stretches[n].Slot == number && saved <= rows[stretches[n].Start].Time + CaptionAfter
                    && !(lastWrite.TryGetValue(number, out var later) && later >= stretches[n].Start))
                    Tell(n, slot.PlayId);
        }

        var plays = set.Slots.Select(s => s.PlayId).Distinct().ToList();
        var only = plays.Count == 1 ? plays[0] : null;
        var born = Enumerable.Range(0, stretches.Count).LastOrDefault(n => stretches[n].NewGame && (ids.GetValueOrDefault(Root(n)) is not { Count: > 0 } held || only is { } one && held.Contains(one)), -1);
        return stretches.Select((s, n) =>
        {
            uint? id = ids.GetValueOrDefault(Root(n)) is { } held ? held.Count == 1 ? held.First() : null : n >= born ? only : null;
            return new PlayStretch(s.Start, s.End, s.Title, s.Title ? null : id);
        }).ToList();
    }

    static int Second(List<HistoryRow> rows, int at)
    {
        while (at > 0 && rows[at - 1].Secs == rows[at].Secs && rows[at - 1].Type is not (Started or Written))
            at--;
        return at;
    }

    static bool Begins(List<HistoryRow> rows, int at)
    {
        if (at + StartingItems > rows.Count)
            return false;
        for (var i = at; i < at + StartingItems; i++)
            if (rows[i].Type != DayTally.Pickup || rows[i].I1 != StartingItem || rows[i].Secs != rows[at].Secs)
                return false;
        return true;
    }
}
