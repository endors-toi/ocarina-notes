using System.Globalization;

namespace OcarinaNotes;

public sealed class PlayStoryView : WorldBody
{
    const int Column = 880;
    const int Section = 40;
    const int Together = 2;
    const int Chart = 580;
    const int TwoColumns = 700;

    PlayStory? _story;
    string _group = "Adventure";
    int _fact;
    string? _factKey;

    public event Action<StoryDoor>? Door;

    Font OverFont => Kit.Bold(Kit.BodySize * 0.82f, this);

    public void Show(PlayStory story)
    {
        _story = story;
        var kept = _factKey is null ? -1 : story.Facts.ToList().FindIndex(f => f.Key == _factKey);
        _fact = kept >= 0 ? kept : 0;
        _factKey = story.Facts.Count > 0 ? story.Facts[_fact].Key : null;
        if (story.Groups.All(g => g.Name != _group))
            _group = story.Groups.FirstOrDefault()?.Name ?? _group;
        Relayout();
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_story is not { } story)
            return Wrap(g, "Counting Link's adventure…", Body, S(24), S(10), Math.Max(1, width - S(48)), Kit.Faint);
        var column = Math.Max(1, Math.Min(width - S(48), S(Column)));
        var x = (width - column) / 2;
        var y = S(10);
        var section = S(Section);

        y += Over(g, story.Over, x, y, column);
        y += Wrap(g, story.Title, Kit.Display(Kit.BodySize * 2f, this), x, y, column, Kit.Text) + S(12);
        y += Say(g, story.Said, x, y, column) + S(14);
        y += DoorButton(g, story.HeadDoor, x, y) + section;

        if (story.Reach.Count > 0)
        {
            y += Over(g, "Within reach", x, y, column);
            y += Say(g, story.ReachSaid, x, y, column) + S(10);
            y += Reach(g, story.Reach, x, y, column) + S(14);
            y += DoorButton(g, new StoryDoor("counters", "All 27 counters and their medals"), x, y) + section;
        }

        if (story.Groups.FirstOrDefault(gr => gr.Name == _group) is { } group)
        {
            y += Over(g, "The adventure", x, y, column);
            y += Say(g, group.Said, x, y, column) + S(14);
            y += Pills(g, x, y, column, story.Groups.Select(gr => (gr.Name, gr.Name == _group, (Action)(() =>
            {
                _group = gr.Name;
                Relayout();
            }))).ToList()) + S(14);
            if (group.Chips.Count > 0)
                y += Chips(g, group.Chips, x, y, column) + S(14);
            y += DoorButton(g, group.Door, x, y) + section;
        }

        y += Over(g, story.CountsOver, x, y, column);
        y += Say(g, story.CountsSaid, x, y, column) + S(14);
        y += Counts(g, story, x, y, column) + section;

        if (story.Facts.Count > 0)
        {
            y += Over(g, "Facts", x, y, column);
            y += Facts(g, story.Facts, x, y, column) + section;
        }
        return y;
    }

    int Over(Graphics? g, string text, int x, int y, int width)
    {
        var font = OverFont;
        Draw(g, text.ToUpper(CultureInfo.CurrentCulture), font, new Rectangle(x, y, width, font.Height), Kit.Faint);
        return font.Height + S(10);
    }

    int DoorButton(Graphics? g, StoryDoor door, int x, int y)
    {
        var font = Strong;
        var height = font.Height + S(12);
        var mark = height - S(8);
        var textWidth = TextWidth(door.Text, font);
        var box = new Rectangle(x, y, S(16) + textWidth + S(10) + mark + S(4), height);
        var hovered = Hovered(box);
        Capsule(g, box, Kit.Body, hovered ? Kit.Rim : Kit.Frame);
        Draw(g, door.Text, font, new Rectangle(box.X + S(16), box.Y, textWidth + S(2), height), Kit.Rim, TextFormatFlags.VerticalCenter);
        var circle = new Rectangle(box.Right - S(4) - mark, box.Y + S(4), mark, mark);
        Capsule(g, circle, Kit.Button, Color.Empty);
        Draw(g, "›", font, circle, Kit.Rim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        Act(g, box, () => Door?.Invoke(door));
        return height;
    }

    int Reach(Graphics? g, IReadOnlyList<ReachRow> rows, int x, int y, int width)
    {
        var strong = Strong;
        var small = Small;
        var rowHeight = Math.Max(S(46), strong.Height + small.Height + S(12));
        var medal = S(26);
        var right = S(130);
        var nameWidth = Math.Max(S(120), (width - medal - right - S(36)) * 2 / 5);
        var rungX = x + medal + S(12) + nameWidth + S(12);
        var rungWidth = Math.Max(S(60), x + width - right - S(12) - rungX);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var top = y + i * rowHeight;
            var disc = new Rectangle(x, top + (rowHeight - medal) / 2, medal, medal);
            Capsule(g, disc, Kit.Rim, Color.Empty);
            Draw(g, row.Medals.ToString(CultureInfo.CurrentCulture), Kit.Bold(Kit.BodySize * 0.8f, this), disc, Kit.Body, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            var textTop = top + (rowHeight - strong.Height - small.Height - S(2)) / 2;
            Draw(g, row.Name, strong, new Rectangle(disc.Right + S(12), textTop, nameWidth, strong.Height), Kit.Text);
            Draw(g, $"{row.Format(row.Value)} now", small, new Rectangle(disc.Right + S(12), textTop + strong.Height + S(2), nameWidth, small.Height), Kit.Faint);
            var fromText = row.Format(row.From);
            var toText = row.Format(row.To);
            var fromWidth = TextWidth(fromText, small) + S(8);
            var toWidth = TextWidth(toText, strong) + S(8);
            Draw(g, fromText, small, new Rectangle(rungX, top, fromWidth, rowHeight), Kit.Plain, TextFormatFlags.VerticalCenter);
            Draw(g, toText, strong, new Rectangle(rungX + rungWidth - toWidth, top, toWidth, rowHeight), Kit.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            var track = new Rectangle(rungX + fromWidth, top + (rowHeight - S(10)) / 2, Math.Max(S(20), rungWidth - fromWidth - toWidth), S(10));
            Capsule(g, track, Kit.Band, Color.Empty);
            var span = Math.Max(1e-9, row.To - row.From);
            var done = Math.Clamp((row.Value - row.From) / span, 0, 1);
            var gain = Math.Clamp(row.Gain / span, 0, done);
            var doneWidth = (int)Math.Round(track.Width * done);
            if (doneWidth > 0)
                Capsule(g, new Rectangle(track.X, track.Y, Math.Max(track.Height, doneWidth), track.Height), Color.FromArgb(150, Kit.Rim), Color.Empty);
            var gainWidth = (int)Math.Round(track.Width * gain);
            if (g is not null && gainWidth > 0)
                using (var fill = new SolidBrush(Kit.Leaf))
                    g.FillRectangle(fill, track.X + doneWidth - gainWidth, track.Y, gainWidth, track.Height);
            var left = row.Format(row.To - row.Value);
            var leftWidth = TextWidth(left, strong) + S(2);
            var rest = " to go";
            Draw(g, rest, Body, new Rectangle(x + width - TextWidth(rest, Body) - S(2), top, TextWidth(rest, Body) + S(2), rowHeight), Kit.Faint, TextFormatFlags.VerticalCenter);
            Draw(g, left, strong, new Rectangle(x + width - TextWidth(rest, Body) - S(2) - leftWidth, top, leftWidth, rowHeight), Kit.Leaf, TextFormatFlags.VerticalCenter);
            Rule(g, top + rowHeight - 1, x, width, Color.FromArgb(0x22, 0x1E, 0x19));
        }
        return rows.Count * rowHeight;
    }

    int Chips(Graphics? g, IReadOnlyList<(string Label, string Tag, bool Have)> chips, int x, int y, int width)
    {
        var font = Body;
        var tagFont = Kit.Bold(Kit.BodySize * 0.85f, this);
        var height = font.Height + S(14);
        var gap = S(8);
        var cx = 0;
        var top = y;
        foreach (var (label, tag, have) in chips)
        {
            var tagWidth = TextWidth(tag, tagFont) + S(14);
            var nameWidth = Math.Min(TextWidth(label, font) + S(2), Math.Max(S(40), width - S(27) - tagWidth));
            var w = S(14) + nameWidth + S(8) + tagWidth + S(5);
            if (cx > 0 && cx + w > width)
            {
                cx = 0;
                top += height + gap;
            }
            var box = new Rectangle(x + cx, top, w, height);
            Capsule(g, box, have ? Color.FromArgb(20, Kit.Leaf) : Color.FromArgb(0x1B, 0x17, 0x14), have ? Color.FromArgb(90, Kit.Leaf) : Kit.Band);
            Draw(g, label, font, new Rectangle(box.X + S(14), box.Y, nameWidth, height), have ? Kit.Text : Kit.Muted, TextFormatFlags.VerticalCenter);
            var tagBox = new Rectangle(box.Right - S(5) - tagWidth, box.Y + (height - tagFont.Height - S(6)) / 2, tagWidth, tagFont.Height + S(6));
            Capsule(g, tagBox, have ? Kit.Leaf : Kit.Rim, Color.Empty);
            Draw(g, tag, tagFont, tagBox, Kit.Body, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            cx += w + gap;
        }
        return top + height - y;
    }

    int Counts(Graphics? g, PlayStory story, int x, int y, int width)
    {
        var rows = story.Counts;
        var two = width >= S(TwoColumns);
        var gap = S(44);
        var columnWidth = two ? (width - gap) / 2 : width;
        var perColumn = two ? (rows.Count + 1) / 2 : rows.Count;
        var rowHeight = S(36);
        var body = Body;
        var strong = Strong;
        var small = Small;
        var compared = story.WasShort is not null;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var cx = x + (two && i >= perColumn ? columnWidth + gap : 0);
            var top = y + (two && i >= perColumn ? i - perColumn : i) * rowHeight;
            var wasWidth = compared ? S(96) : 0;
            var valueWidth = S(96);
            var softWidth = compared ? S(92) : 0;
            var labelWidth = Math.Max(1, columnWidth - wasWidth - valueWidth - softWidth - S(36));
            Draw(g, row.Label, body, new Rectangle(cx, top, labelWidth, rowHeight), Kit.Muted, TextFormatFlags.VerticalCenter);
            if (compared)
                Soft(g, new Rectangle(cx + labelWidth + S(12), top + (rowHeight - S(12)) / 2, softWidth, S(12)), row.Now, row.Was);
            Draw(g, row.Format(row.Now), strong, new Rectangle(cx + columnWidth - wasWidth - valueWidth, top, valueWidth, rowHeight), Kit.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            if (compared)
                Draw(g, row.Was is { } was ? $"{story.WasShort} {row.Format(was)}" : "–", small, new Rectangle(cx + columnWidth - wasWidth, top, wasWidth, rowHeight), Kit.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            Rule(g, top + rowHeight - 1, cx, columnWidth, Color.FromArgb(0x22, 0x1E, 0x19));
        }
        return perColumn * rowHeight;
    }

    int Facts(Graphics? g, IReadOnlyList<StoryFact> facts, int x, int y, int width)
    {
        var start = y;
        var shown = Math.Min(Together, facts.Count);
        var chart = Math.Min(width, S(Chart));
        for (var i = 0; i < shown; i++)
        {
            if (i > 0)
                y += S(Section);
            var fact = facts[(_fact + i) % facts.Count];
            y += Say(g, fact.Said, x, y, width) + S(14);
            if (fact.Bars.Count > 0)
                y += Bars(g, fact.Bars, fact.Scale, x, y, chart) + S(14);
            y += DoorButton(g, fact.Door, x, y);
        }
        if (facts.Count <= Together)
            return y - start;
        y += S(Section) - S(10);
        var h = MoreFacts(g, x, y, () =>
        {
            _fact = (_fact + Together) % facts.Count;
            _factKey = facts[_fact].Key;
            Relayout();
        });
        return y + h - start;
    }
}
