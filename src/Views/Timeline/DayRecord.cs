using System.Globalization;
using System.Text;

namespace OcarinaNotes;

public sealed record DayLine(string Text, string? Icon = null);

public sealed record DaySection(string Heading, long? Total, IReadOnlyList<DayLine> Lines);

public sealed class DayRecord
{
    public const string Empty = "Nothing this record counts happened yet.";
    public const string Footer = "Counted from what the game sent and from the log it keeps in its save.";
    public const string Deposited = "Rupees deposited";

    DayRecord(DateTime day, int entries, IReadOnlyList<DaySection> sections, long enemies, long rupees)
    {
        Day = day;
        Entries = entries;
        Sections = sections;
        Enemies = enemies;
        Rupees = rupees;
    }

    public DateTime Day { get; }
    public int Entries { get; }
    public IReadOnlyList<DaySection> Sections { get; }
    public long Enemies { get; }
    public long Rupees { get; }

    public string Text()
    {
        var text = new StringBuilder();
        foreach (var section in Sections)
        {
            text.Append(section.Total is { } total ? $"{section.Heading}: {total}" : section.Heading).Append("\r\n");
            foreach (var line in section.Lines)
                text.Append("    ").Append(line.Text).Append("\r\n");
            text.Append("\r\n");
        }
        if (Sections.Count == 0)
            text.Append(Empty).Append("\r\n\r\n");
        text.Append(Footer);
        return text.ToString();
    }

    public static DayRecord? Load(DateTime day, HistoryNames history, MessageNames names, Logger log) =>
        HistoryTally.For(day, history, log) is { Entries: > 0 } tally ? Build(tally, Deposits.Read(), names, log) : null;

    public static DayRecord Build(DayTally tally, IReadOnlyList<Deposit> deposits, MessageNames names, Logger log)
    {
        var day = tally.Day;
        var sections = new List<DaySection>();

        var defeated = tally.Defeated
            .Where(d => d.Key.StartsWith(DayTally.EnemyPrefix, StringComparison.Ordinal))
            .Select(d => (HistoryWords.Display(d.Key, names), d.Value))
            .ToList();
        var enemies = defeated.Sum(d => d.Value);
        if (enemies > 0)
            sections.Add(new DaySection("Enemies defeated", enemies, Plain(HistoryWords.Counted(defeated))));

        if (tally.Collected > 0)
            sections.Add(new DaySection("Rupees collected", tally.Collected, Array.Empty<DayLine>()));

        var todays = deposits.Where(d => d.Time.Date == day.Date).ToList();
        var spends = Spending.Match(tally.Spends, todays);
        if (spends.Count > 0)
        {
            var bought = spends
                .Select(s => (Item: s.Item is { } item ? HistoryWords.Name(item, names) : HistoryWords.Unnamed, Icon: ItemArt.Actor(s.Item), Price: s.Rupees))
                .GroupBy(b => b.Item)
                .Select(g => (Name: g.Key, g.First().Icon, Count: g.Count(), Rupees: g.Sum(b => b.Price)))
                .OrderBy(g => g.Name == HistoryWords.Unnamed).ThenByDescending(g => g.Rupees).ThenBy(g => g.Name, StringComparer.CurrentCulture)
                .Select(g => new DayLine($"{g.Name} × {g.Count} ({g.Rupees} rupees)", g.Icon))
                .ToList();
            sections.Add(new DaySection("Rupees spent", spends.Sum(s => s.Rupees), bought));
        }

        if (todays.Count > 0)
            sections.Add(new DaySection(Deposited, todays.Sum(d => d.Amount), Array.Empty<DayLine>()));

        var picked = tally.Pickups.Sum(p => p.Value);
        if (picked > 0)
            sections.Add(new DaySection("Items picked up", picked, Counted(tally.Pickups.Select(p => (HistoryWords.Name(p.Key, names), p.Value, (string?)ItemArt.Actor(p.Key))))));

        if (tally.ItemsUsed.Count > 0)
            sections.Add(new DaySection("Items used", null, Counted(tally.ItemsUsed.Select(u => (HistoryWords.ItemKind(u.Key, log), u.Value, (string?)ItemArt.ItemKind(u.Key))))));

        var magic = tally.Magic
            .GroupBy(m => HistoryWords.MagicKind(m.Key, log))
            .Select(g => (Name: g.Key, Icon: ItemArt.Magic(g.First().Key), Count: g.Sum(m => m.Value.Count), Amount: g.Sum(m => m.Value.Amount)))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.CurrentCulture)
            .Select(g => new DayLine($"{g.Name} × {g.Count} ({g.Amount} magic)", g.Icon))
            .ToList();
        if (magic.Count > 0)
            sections.Add(new DaySection("Magic used", null, magic));

        if (tally.Songs.Count > 0)
            sections.Add(new DaySection("Songs played", null, Counted(tally.Songs.Select(p => (HistoryWords.Name(p.Key, names), p.Value, ItemArt.Song(p.Key, names))))));

        var places = tally.Places.Select(p => HistoryWords.PlaceName(p.Stage, names)).Distinct().ToList();
        if (places.Count > 0)
            sections.Add(new DaySection("Places visited", null, Plain(places)));

        var deaths = tally.Deaths.Select(d => ($"{HistoryWords.Cause(d.Key.Cause, names)} — {HistoryWords.Reason(d.Key.Reason, d.Key.Sub, log)}", d.Value)).ToList();
        var died = deaths.Sum(d => d.Value);
        if (died > 0)
        {
            var lines = HistoryWords.Counted(deaths).ToList();
            lines[0] += " (most frequent)";
            sections.Add(new DaySection("Deaths", died, Plain(lines)));
        }

        return new DayRecord(day, tally.Entries, sections, enemies, tally.Collected);
    }

    static IReadOnlyList<DayLine> Plain(IEnumerable<string> lines) => lines.Select(l => new DayLine(l)).ToList();

    static IReadOnlyList<DayLine> Counted(IEnumerable<(string Name, long Count, string? Icon)> rows) => rows
        .GroupBy(r => r.Name)
        .Select(g => (Name: g.Key, Count: g.Sum(r => r.Count), g.First().Icon))
        .OrderByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.CurrentCulture)
        .Select(g => new DayLine($"{g.Name} × {g.Count}", g.Icon))
        .ToList();
}
