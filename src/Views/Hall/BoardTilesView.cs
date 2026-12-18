using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public enum StandKind
{
    Placed,
    Pending,
    Save
}

public sealed record BoardStand(StandKind Kind, long Time, int Rank, int Of, bool Estimated, int Mine, long? Gap, string? GapTo, long? Lead, int? Tie = null)
{
    public string RankText => $"{(Estimated ? "≈" : "")}#{Rank.ToString(CultureInfo.CurrentCulture)}";

    public string SaveText => Tie is { } tie ? $"ties #{(tie + 1).ToString(CultureInfo.CurrentCulture)}" : $"would be {RankText}";

    public string Climb => Gap is { } gap ? $"{Seconds(gap)} to {GapTo}"
        : Lead is { } lead ? $"Ahead by {Seconds(lead)}"
        : Kind == StandKind.Placed && Rank == 1 ? "The only record"
        : "";

    public static string Seconds(long hundredths) => hundredths < 6000
        ? $"{(hundredths / 100.0).ToString("0.00", CultureInfo.CurrentCulture)} s"
        : HallRecords.Time(hundredths);

    public WorldEntry? Entry(BoardRow row) => Kind == StandKind.Placed && Mine >= 0 && row.Board is { } board && Mine < board.Best.Count ? board.Best[Mine] : null;

    public static BoardStand? For(BoardRow row)
    {
        if (row.You is not { } you)
            return null;
        var best = row.Board?.Best ?? Array.Empty<WorldEntry>();
        var count = row.Board?.Count ?? 0;
        var beyond = count > best.Count && (best.Count == 0 || you > best[^1].Time);
        var mine = -1;
        if (row.Witnessed)
            for (var i = 0; i < best.Count && mine < 0; i++)
                if (best[i].Time == you)
                    mine = i;
        var counted = row.Witnessed && (mine >= 0 || beyond);
        var kind = counted ? StandKind.Placed : row.Witnessed ? StandKind.Pending : StandKind.Save;
        var (rank, of) = row.Board is { Count: > 0 } board ? board.Place(you, counted) : (1, 1);
        long? gap = null;
        string? to = null;
        long? lead = null;
        if (beyond && best.Count > 0)
        {
            gap = you - best[^1].Time;
            to = $"#{best.Count.ToString(CultureInfo.CurrentCulture)}";
        }
        else
        {
            var above = -1;
            for (var i = 0; i < best.Count; i++)
                if (i != mine && best[i].Time < you)
                    above = i;
            if (above >= 0)
            {
                gap = you - best[above].Time;
                to = $"#{(above + 1).ToString(CultureInfo.CurrentCulture)}";
            }
            else
                for (var i = 0; i < best.Count; i++)
                    if (i != mine && best[i].Time > you)
                    {
                        lead = best[i].Time - you;
                        break;
                    }
        }
        int? tie = null;
        if (kind == StandKind.Save)
            for (var i = 0; i < best.Count && tie is null; i++)
                if (best[i].Time == you)
                    tie = i;
        return new BoardStand(kind, you, rank, of, beyond, mine, gap, to, lead, tie);
    }
}

public sealed record BoardGroup(string? Label, IReadOnlyList<BoardRow> Rows);

public static class BoardTags
{
    public const string Unverified = "UNVERIFIED";

    public static IReadOnlyList<(string Text, Color Colour)> Of(WorldEntry entry, int rank)
    {
        var tags = new List<(string, Color)>();
        if (RunMarks.Tag(entry.Mark) is { } mark)
            tags.Add((mark, HeroCurve.Tint(entry.Mark)));
        if (rank <= BoardTilesView.Podium && !entry.Verified)
            tags.Add((Unverified, Kit.Muted));
        return tags;
    }

    public static Font Font(Control owner) => Kit.Bold(Kit.BodySize * 0.72f, owner);

    public static int Width(IReadOnlyList<(string Text, Color Colour)> tags, Control owner, int gap) =>
        tags.Sum(t => Kit.MeasureText(t.Text, Font(owner), Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + gap * 2 + gap);

    public static int Draw(Graphics? g, IReadOnlyList<(string Text, Color Colour)> tags, Control owner, int x, Rectangle row, int gap)
    {
        var font = Font(owner);
        var height = font.Height + gap;
        var start = x;
        foreach (var (text, colour) in tags)
        {
            var width = Kit.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + gap * 2;
            var box = new Rectangle(x, row.Y + (row.Height - height) / 2, width, height);
            if (g is not null)
            {
                var state = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Kit.Pill(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1)))
                using (var edge = new Pen(Color.FromArgb(0xA0, colour)))
                    g.DrawPath(edge, path);
                g.Restore(state);
                Kit.DrawText(g, text, font, box, colour, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            x += width + gap;
        }
        return x - start;
    }
}

public sealed class BoardTilesView : WorldBody
{
    const int Shown = 8;
    public const int Podium = 3;

    static readonly Color TileFill = Color.FromArgb(0x12, 0x0E, 0x0C);

    IReadOnlyList<BoardGroup> _groups = Array.Empty<BoardGroup>();
    string? _selected;
    bool _hidden;
    bool _all;

    public event Action<string?>? Chosen;

    public void Show(IReadOnlyList<BoardGroup> groups, string? selected, bool hidden)
    {
        if (selected != _selected)
            _all = false;
        _groups = groups;
        _selected = selected;
        _hidden = hidden;
        Relayout();
    }

    Font TimeFont => Kit.Number(14f, this);
    Font FootFont => Kit.Bold(Kit.BodySize * 0.88f, this);

    int TileHeight()
    {
        var line = Math.Max(TimeFont.Height, Small.Height) + S(2);
        return S(8) + S(FoeTimesView.ArtHeight) + S(6) + line * Podium + S(5) + S(5) + Math.Max(FootFont.Height, Small.Height) + S(8);
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_hidden)
            return Wrap(g, "The leaderboards open once Link enters the Hall of Fallen Foes, as your spoiler settings ask.", Body, 0, 0, width, Kit.Faint);
        var gap = S(FoeTimesView.Gap);
        var columns = Math.Max(1, (width + gap) / (S(FoeTimesView.TileWidth) + gap));
        var tileWidth = Math.Max(1, (width - gap * (columns - 1)) / columns);
        var height = TileHeight();
        var label = Kit.Bold(Kit.BodySize * 0.85f, this);
        var y = 0;
        foreach (var group in _groups)
        {
            if (group.Rows.Count == 0)
                continue;
            if (group.Label is { } text)
            {
                y += y > 0 ? S(10) : 0;
                Draw(g, text.ToUpper(CultureInfo.CurrentCulture), label, new Rectangle(0, y, width, label.Height), Kit.Plain);
                y += label.Height + S(8);
            }
            for (var start = 0; start < group.Rows.Count; start += columns)
            {
                var row = group.Rows.Skip(start).Take(columns).ToList();
                for (var i = 0; i < row.Count; i++)
                    Tile(g, new Rectangle(i * (tileWidth + gap), y, tileWidth, height), row[i]);
                y += height + gap;
                if (row.FirstOrDefault(r => r.Row == _selected) is { } open)
                    y += Drawer(g, y, width - S(1), open) + gap;
            }
        }
        return Math.Max(0, y - gap);
    }

    void Tile(Graphics? g, Rectangle tile, BoardRow row)
    {
        var stand = BoardStand.For(row);
        var crown = stand is { Kind: StandKind.Placed, Rank: 1 };
        var selected = row.Row == _selected;
        var hovered = Hovered(tile);
        if (g is not null)
        {
            using (var fill = new SolidBrush(TileFill))
                g.FillRectangle(fill, tile);
            var edge = crown ? Kit.Gold : selected || hovered ? Kit.Rim : Kit.Frame;
            using var pen = new Pen(edge, selected || crown && hovered ? S(2) : 1);
            pen.Alignment = PenAlignment.Inset;
            g.DrawRectangle(pen, tile.X, tile.Y, tile.Width - 1, tile.Height - 1);
        }
        var pad = S(8);
        var art = new Rectangle(tile.X + pad, tile.Y + pad, tile.Width - pad * 2, S(FoeTimesView.ArtHeight));
        if (row.Card is { } card)
        {
            if (g is not null)
                FoeTimesView.DrawCard(g, card, art);
        }
        else
            Draw(g, row.Name, Strong, art, Kit.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        var timeFont = TimeFont;
        var small = Small;
        var strong = Strong;
        var line = Math.Max(timeFont.Height, small.Height) + S(2);
        var rankWidth = TextWidth("3", strong) + S(6);
        var timeWidth = TextWidth("00:00.00", timeFont) + S(6);
        var y = art.Bottom + S(6);
        var best = row.Board?.Best ?? Array.Empty<WorldEntry>();
        for (var i = 0; i < Podium; i++)
        {
            var box = new Rectangle(art.X, y, art.Width, line);
            var rankColour = i < best.Count ? Place(i + 1) : Kit.Plain;
            Draw(g, (i + 1).ToString(CultureInfo.CurrentCulture), strong, new Rectangle(box.X, box.Y, rankWidth, box.Height), rankColour, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            var timeBox = new Rectangle(box.X + rankWidth + S(2), box.Y, timeWidth, box.Height);
            if (i < best.Count)
            {
                var mine = stand is { Kind: StandKind.Placed } s && s.Mine == i;
                Draw(g, HallRecords.Time(best[i].Time), timeFont, timeBox, rankColour, TextFormatFlags.VerticalCenter);
                var nameBox = new Rectangle(timeBox.Right + S(4), box.Y, Math.Max(1, box.Right - timeBox.Right - S(4)), box.Height);
                Draw(g, mine ? "You" : best[i].Name, mine ? FootFont : small, nameBox, mine ? Kit.Leaf : Kit.Faint, TextFormatFlags.VerticalCenter);
            }
            else
                Draw(g, "— no time yet —", small, new Rectangle(timeBox.X, box.Y, box.Right - timeBox.X, box.Height), Kit.Plain, TextFormatFlags.VerticalCenter);
            y += line;
        }
        y += S(5);
        Rule(g, y, art.X, art.Width, Kit.Band);
        y += S(5);
        var (left, leftColour, right) = Footer(stand);
        var foot = FootFont;
        var footHeight = Math.Max(foot.Height, small.Height);
        var leftWidth = Math.Min(art.Width, TextWidth(left, foot) + S(2));
        Draw(g, left, foot, new Rectangle(art.X, y, leftWidth, footHeight), leftColour, TextFormatFlags.VerticalCenter);
        if (right.Length > 0)
            Draw(g, right, small, new Rectangle(art.X + leftWidth + S(8), y, Math.Max(1, art.Width - leftWidth - S(8)), footHeight), Kit.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        var key = row.Row;
        Act(g, tile, () => Chosen?.Invoke(selected ? null : key));
    }

    static (string Left, Color Colour, string Right) Footer(BoardStand? stand) => stand switch
    {
        null => ("No time yet", Kit.Plain, ""),
        { Kind: StandKind.Placed, Rank: 1 } s => ("You hold #1", Kit.Gold, s.Climb),
        { Kind: StandKind.Placed } s => ($"You {s.RankText} of {s.Of.ToString("#,0", CultureInfo.CurrentCulture)}", Kit.Leaf, s.Climb),
        { Kind: StandKind.Pending } s => ("Pending", Kit.Plain, $"{HallRecords.Time(s.Time)} joins next publish"),
        { } s => ($"Save {HallRecords.Time(s.Time)}", Kit.Muted, s.SaveText)
    };

    static Color Place(int rank) => rank switch
    {
        1 => Kit.Gold,
        2 => Kit.Muted,
        3 => Kit.Rim,
        _ => Kit.Faint
    };

    int Drawer(Graphics? g, int top, int width, BoardRow row)
    {
        var height = Opened(null, top, width, row);
        if (g is null)
            return height;
        Fill(g, new Rectangle(0, top, width, height), Kit.Body);
        Opened(g, top, width, row);
        using (var edge = new Pen(Kit.Rim))
            g.DrawRectangle(edge, 0, top, width - 1, height - 1);
        return height;
    }

    int Opened(Graphics? g, int top, int width, BoardRow row)
    {
        var inner = S(14);
        var x = inner;
        var w = width - inner * 2;
        var y = top + inner;
        var title = Kit.Display(Kit.BodySize * 1.3f, this);
        var small = Small;
        var board = row.Board;
        var best = board?.Best ?? Array.Empty<WorldEntry>();
        var count = board?.Count ?? 0;
        var pills = new List<(string Text, bool Selected, Action Act)>();
        if (best.Count > Shown)
            pills.Add((_all ? "Show fewer" : $"Show all {best.Count.ToString(CultureInfo.CurrentCulture)}", false, () =>
            {
                _all = !_all;
                Relayout();
            }));
        pills.Add(("Close", false, () => Chosen?.Invoke(null)));
        var pillsWidth = pills.Sum(p => PillWidth(p.Text)) + S(6) * (pills.Count - 1);
        var pillHeight = PillFont.Height + S(10);
        var headHeight = Math.Max(title.Height, pillHeight);
        if (g is not null)
            Pills(g, x, y + (headHeight - pillHeight) / 2, w, pills, true);
        var countText = count == 0 ? "" : $"{count.ToString("#,0", CultureInfo.CurrentCulture)} {(count == 1 ? "record" : "records")}";
        var nameWidth = Math.Max(1, Math.Min(TextWidth(row.Name, title) + S(4), w - pillsWidth - S(12) - (countText.Length > 0 ? TextWidth(countText, small) + S(12) : 0)));
        Draw(g, row.Name, title, new Rectangle(x, y, nameWidth, headHeight), Kit.Text, TextFormatFlags.VerticalCenter);
        if (countText.Length > 0)
            Draw(g, countText, small, new Rectangle(x + nameWidth + S(12), y, Math.Max(1, w - pillsWidth - nameWidth - S(24)), headHeight), Kit.Faint, TextFormatFlags.VerticalCenter);
        y += headHeight + S(10);
        var stand = BoardStand.For(row);
        if (count == 0)
            y += Empty(g, x, y, w, row, stand);
        else
        {
            Draw(g, "Fastest first · ties go to the earlier date", small, new Rectangle(x, y, w, small.Height), Kit.Faint);
            y += small.Height + S(8);
            y += Ladder(g, x, y, w, row, stand);
        }
        return y + inner - top;
    }

    int Empty(Graphics? g, int x, int y, int width, BoardRow row, BoardStand? stand)
    {
        var inner = S(16);
        var textY = y + inner;
        var textWidth = width - inner * 2;
        textY += Wrap(g, $"No records on {row.Name} yet", Strong, x + inner, textY, textWidth, Kit.Text, TextFormatFlags.HorizontalCenter) + S(6);
        var line = stand switch
        {
            { Kind: StandKind.Pending } s => $"Your witnessed {HallRecords.Time(s.Time)} opens this board and takes #1 at the next publish.",
            _ => "The first time set while Ocarina Notes runs takes #1."
        };
        textY += Wrap(g, line, Body, x + inner, textY, textWidth, Kit.Faint, TextFormatFlags.HorizontalCenter);
        if (stand is { Kind: StandKind.Save } save)
            textY += S(6) + Wrap(g, $"Your save's {HallRecords.Time(save.Time)} would take #1", Body, x + inner, textY + S(6), textWidth, Kit.Muted, TextFormatFlags.HorizontalCenter);
        var height = textY + inner - y;
        Dashed(g, new Rectangle(x, y, width, height), Kit.Band);
        return height;
    }

    enum Item
    {
        Entry,
        You,
        Gap,
        None
    }

    int Ladder(Graphics? g, int x, int y, int width, BoardRow row, BoardStand? stand)
    {
        var best = row.Board?.Best ?? Array.Empty<WorldEntry>();
        var items = best.Select((_, i) => (Kind: Item.Entry, Index: i, Text: "")).ToList();
        var you = -1;
        if (stand is { } s)
        {
            if (s.Estimated)
            {
                items.Add((Item.You, -1, ""));
                you = items.Count - 1;
            }
            else if (s.Kind == StandKind.Placed && s.Mine >= 0)
                you = s.Mine;
            else
            {
                you = items.FindIndex(e => e.Kind == Item.Entry && best[e.Index].Time > s.Time);
                if (you < 0)
                    you = items.Count;
                items.Insert(you, (Item.You, -1, ""));
            }
        }
        var shown = new SortedSet<int>();
        if (_all || items.Count <= Shown)
            for (var i = 0; i < items.Count; i++)
                shown.Add(i);
        else
        {
            for (var i = 0; i < Podium; i++)
                shown.Add(i);
            for (var i = you - 1; you >= 0 && i <= you + 1; i++)
                if (i >= 0 && i < items.Count)
                    shown.Add(i);
            if (stand is { Estimated: true } && items.Count >= 2)
                shown.Add(items.Count - 2);
        }
        var rows = new List<(Item Kind, int Index, string Text)>();
        var prev = -1;
        foreach (var i in shown)
        {
            if (i - prev > 1)
                rows.Add((Item.Gap, -1, $"{items.Skip(prev + 1).Take(i - prev - 1).Count(e => e.Kind == Item.Entry).ToString("#,0", CultureInfo.CurrentCulture)} more"));
            if (items[i].Kind == Item.You && stand is { Estimated: true } below && below.Rank - best.Count - 1 > 0)
                rows.Add((Item.Gap, -1, $"about {(below.Rank - best.Count - 1).ToString("#,0", CultureInfo.CurrentCulture)} more below the top {best.Count.ToString(CultureInfo.CurrentCulture)}"));
            rows.Add(items[i]);
            prev = i;
        }
        var tail = items.Skip(prev + 1).Count(e => e.Kind == Item.Entry);
        if (tail > 0)
            rows.Add((Item.Gap, -1, $"{tail.ToString("#,0", CultureInfo.CurrentCulture)} more, down to #{best.Count.ToString(CultureInfo.CurrentCulture)}"));
        if (stand is null)
            rows.Add((Item.None, -1, ""));
        var strong = Strong;
        var small = Small;
        var timeFont = Kit.Number(16f, this);
        var rowHeight = Math.Max(strong.Height, timeFont.Height) + S(12);
        var rankWidth = TextWidth("≈#100", strong) + S(10);
        var timeWidth = TextWidth("00:00.00", timeFont) + S(4);
        var dateWidth = TextWidth("0000-00-00", small) + S(16);
        var showDate = width > S(420);
        var top = y;
        foreach (var (kind, index, text) in rows)
        {
            if (kind == Item.Gap)
            {
                var gapHeight = small.Height + S(6);
                Draw(g, $"· · ·   {text}   · · ·", small, new Rectangle(x, y, width, gapHeight), Kit.Plain, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                y += gapHeight + S(4);
                continue;
            }
            var box = new Rectangle(x, y, width, rowHeight);
            var timeBox = new Rectangle(box.Right - S(12) - timeWidth, box.Y, timeWidth, box.Height);
            var dateBox = new Rectangle(timeBox.X - dateWidth, box.Y, dateWidth - S(8), box.Height);
            var rankBox = new Rectangle(box.X + S(12), box.Y, rankWidth, box.Height);
            var whoBox = new Rectangle(rankBox.Right, box.Y, Math.Max(1, (showDate ? dateBox.X : timeBox.X) - rankBox.Right - S(8)), box.Height);
            var mine = kind == Item.You && stand is { Kind: StandKind.Placed } || kind == Item.Entry && stand is { Kind: StandKind.Placed } p && p.Mine == index;
            if (kind == Item.None)
            {
                Dashed(g, box, Kit.Frame);
                Draw(g, "—", strong, rankBox, Kit.Plain, TextFormatFlags.VerticalCenter);
                Draw(g, "Your time goes here once you set one", Body, whoBox, Kit.Faint, TextFormatFlags.VerticalCenter);
            }
            else if (mine && stand is { } m)
            {
                Fill(g, box, Mix(Kit.Leaf, TileFill, 0.16));
                if (g is not null)
                    using (var bar = new SolidBrush(Kit.Leaf))
                        g.FillRectangle(bar, box.X, box.Y, S(3), box.Height);
                Draw(g, m.RankText, strong, rankBox, Kit.Leaf, TextFormatFlags.VerticalCenter);
                var chip = Chip(g, whoBox, "You");
                if (kind == Item.Entry)
                    chip += S(6) + BoardTags.Draw(g, BoardTags.Of(best[index], index + 1), this, whoBox.X + chip + S(6), box, S(5));
                if (m.Climb.Length > 0)
                    Draw(g, m.Climb, FootFont, new Rectangle(whoBox.X + chip + S(8), box.Y, Math.Max(1, whoBox.Width - chip - S(8)), box.Height), Kit.Leaf, TextFormatFlags.VerticalCenter);
                Draw(g, HallRecords.Time(m.Time), timeFont, timeBox, Kit.Leaf, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                if (showDate)
                    Draw(g, kind == Item.Entry ? best[index].Date : "estimated", small, dateBox, Kit.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            else if (kind == Item.You && stand is { } ghost)
            {
                Dashed(g, box, Kit.Frame);
                Draw(g, ghost.RankText, strong, rankBox, Kit.Plain, TextFormatFlags.VerticalCenter);
                var label = ghost.Kind == StandKind.Pending ? "Witnessed · joins at the next publish" : $"Your save · {ghost.SaveText}";
                Draw(g, label, FootFont, whoBox, Kit.Faint, TextFormatFlags.VerticalCenter);
                Draw(g, HallRecords.Time(ghost.Time), timeFont, timeBox, Kit.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            else
            {
                var entry = best[index];
                var colour = Place(index + 1);
                Fill(g, box, Surface);
                Draw(g, $"#{(index + 1).ToString(CultureInfo.CurrentCulture)}", strong, rankBox, index < Podium ? colour : Kit.Plain, TextFormatFlags.VerticalCenter);
                var tags = BoardTags.Of(entry, index + 1);
                var tagsWidth = tags.Count == 0 ? 0 : BoardTags.Width(tags, this, S(5)) + S(4);
                var nameWidth = Math.Max(1, Math.Min(TextWidth(entry.Name, strong) + S(2), whoBox.Width - tagsWidth));
                Draw(g, entry.Name, strong, new Rectangle(whoBox.X, whoBox.Y, nameWidth, whoBox.Height), Kit.Text, TextFormatFlags.VerticalCenter);
                if (tags.Count > 0)
                    BoardTags.Draw(g, tags, this, whoBox.X + nameWidth + S(6), box, S(5));
                Draw(g, HallRecords.Time(entry.Time), timeFont, timeBox, index < Podium ? colour : Kit.Rim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                if (showDate)
                    Draw(g, entry.Date, small, dateBox, Kit.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            y += rowHeight + S(4);
        }
        return y - S(4) - top;
    }

    int Chip(Graphics? g, Rectangle row, string text)
    {
        var font = FootFont;
        var height = font.Height + S(4);
        var width = TextWidth(text, font) + S(16);
        var box = new Rectangle(row.X, row.Y + (row.Height - height) / 2, width, height);
        if (g is not null)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Kit.Pill(new RectangleF(box.X, box.Y, box.Width, box.Height)))
            using (var fill = new SolidBrush(Color.FromArgb(0x2E, Kit.Leaf)))
                g.FillPath(fill, path);
            g.Restore(state);
        }
        Draw(g, text, font, box, Kit.Leaf, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return width;
    }

    static void Fill(Graphics? g, Rectangle box, Color colour)
    {
        if (g is null)
            return;
        using var fill = new SolidBrush(colour);
        g.FillRectangle(fill, box);
    }

    static void Dashed(Graphics? g, Rectangle box, Color colour)
    {
        if (g is null)
            return;
        using var edge = new Pen(colour) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
    }

    internal static Color Mix(Color top, Color under, double share) => Color.FromArgb(
        (int)(top.R * share + under.R * (1 - share)),
        (int)(top.G * share + under.G * (1 - share)),
        (int)(top.B * share + under.B * (1 - share)));
}

public sealed class StandingView : WorldBody
{
    IReadOnlyList<BoardRow> _rows = Array.Empty<BoardRow>();
    bool _hidden;

    public void Show(IReadOnlyList<BoardRow> rows, bool hidden)
    {
        _rows = rows;
        _hidden = hidden;
        Relayout();
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_hidden)
            return Wrap(g, "Hidden until Link enters the Hall of Fallen Foes.", Body, 0, 0, width, Kit.Faint);
        var stands = _rows.Select(r => (Row: r, Stand: BoardStand.For(r))).Where(r => r.Stand is { Kind: StandKind.Placed }).Select(r => (r.Row, Stand: r.Stand!)).ToList();
        var body = Body;
        var small = Small;
        var y = 0;
        var medals = new (int Count, string Label, Color Colour)[]
        {
            (stands.Count(s => s.Stand.Rank == 1), "First places", Kit.Gold),
            (stands.Count(s => s.Stand.Rank <= 3), "On the podium", Kit.Muted),
            (stands.Count(s => s.Stand.Rank <= 10), "In the top 10", Kit.Rim)
        };
        var gap = S(8);
        var tileWidth = Math.Max(1, (width - S(2) - gap * 2) / 3);
        var figure = Kit.Number(20f, this);
        var tileHeight = S(8) + figure.Height + small.Height + S(8);
        for (var i = 0; i < medals.Length; i++)
        {
            var tile = new Rectangle(i * (tileWidth + gap), y, tileWidth, tileHeight);
            Tile(g, tile);
            Draw(g, medals[i].Count.ToString(CultureInfo.CurrentCulture), figure, new Rectangle(tile.X + S(10), tile.Y + S(8), tile.Width - S(20), figure.Height), medals[i].Colour);
            Draw(g, medals[i].Label, small, new Rectangle(tile.X + S(10), tile.Y + S(8) + figure.Height, tile.Width - S(20), small.Height), Kit.Plain);
        }
        y += tileHeight + S(12);
        var ties = _rows.Count(r => BoardStand.For(r) is { Kind: StandKind.Save, Tie: not null });
        if (ties > 0)
        {
            Draw(g, $"{ties.ToString(CultureInfo.CurrentCulture)} tied, from your save", body, new Rectangle(0, y - S(4), width, body.Height), Kit.Muted);
            y += body.Height + S(8);
        }
        var climb = stands.Where(s => s.Stand.Gap is not null).OrderBy(s => s.Stand.Gap).FirstOrDefault();
        if (climb.Row is null)
            return y - S(12);
        Rule(g, y, 0, width - S(2), Kit.Band);
        y += S(10);
        Draw(g, "Closest climb", Kit.Bold(Kit.BodySize * 0.88f, this), new Rectangle(0, y, width, small.Height), Kit.Faint);
        y += small.Height + S(2);
        var climbTags = climb.Stand.Entry(climb.Row) is { } own ? BoardTags.Of(own, climb.Stand.Rank) : Array.Empty<(string, Color)>();
        var climbName = Math.Max(1, Math.Min(TextWidth(climb.Row.Name, Strong) + S(2), width - (climbTags.Count == 0 ? 0 : BoardTags.Width(climbTags, this, S(5)) + S(4))));
        Draw(g, climb.Row.Name, Strong, new Rectangle(0, y, climbName, Strong.Height), Kit.Text);
        if (climbTags.Count > 0)
            BoardTags.Draw(g, climbTags, this, climbName + S(6), new Rectangle(0, y, width, Strong.Height), S(5));
        y += Strong.Height + S(2);
        var gapText = climb.Stand.Climb;
        var gapWidth = Math.Min(width, TextWidth(gapText, Strong) + S(4));
        Draw(g, gapText, Strong, new Rectangle(0, y, gapWidth, Strong.Height), Kit.Leaf);
        Draw(g, $"from {climb.Stand.RankText}", body, new Rectangle(gapWidth + S(6), y, Math.Max(1, width - gapWidth - S(6)), Strong.Height), Kit.Plain, TextFormatFlags.VerticalCenter);
        return y + Strong.Height;
    }
}
