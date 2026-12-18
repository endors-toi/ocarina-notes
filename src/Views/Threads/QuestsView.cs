using System.Globalization;

namespace OcarinaNotes;

public sealed class QuestsView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    const float Numeral = 34f;
    const float SectionSize = 1.8f;
    const float TitleSize = 1.45f;
    const int Pad = 14;
    const int Gap = 12;
    const int Rail = 46;
    const int Spine = 12;
    const int Node = 22;
    const int Pip = 8;
    const int PipGap = 4;
    const int Quote = 14;
    const string MainHeading = "The Main Story";
    const string SideHeading = "Side Quests";
    const string NextLabel = "Next";
    const TextFormatFlags Measure = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    static readonly Color CardFill = Color.FromArgb(0x12, 0x0E, 0x0C);
    static readonly Color CurrentFill = Color.FromArgb(0x1E, 0x16, 0x0E);

    readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    IReadOnlyList<QuestState>? _quests;
    bool _heard;
    string _unopened = Quests.Unopened;
    string _finished = Quests.Finished;

    bool _hideNext;

    public void HideNext(bool hide) => _hideNext = hide;

    public void Show(IReadOnlyList<QuestState>? quests, bool heard, string unopened, string finished)
    {
        _quests = quests;
        _heard = heard;
        _unopened = unopened.Length > 0 ? unopened : Quests.Unopened;
        _finished = finished.Length > 0 ? finished : Quests.Finished;
        Relayout();
    }

    int Wrapped(Graphics? g, string text, Font font, int x, int y, int width, Color colour)
    {
        var height = Kit.MeasureText(text, font, new Size(Math.Max(1, width), 0), Wrap).Height;
        if (g is not null)
            Kit.DrawText(g, text, font, new Rectangle(x, y, width, height), colour, Wrap);
        return height;
    }

    static int Rich(Graphics? g, string text, Font font, int x, int y, int width, Color plain, Color marked)
    {
        var words = new List<List<(string Text, bool Marked)>>();
        var word = new List<(string, bool)>();
        var run = new System.Text.StringBuilder();
        var on = false;
        void EndRun()
        {
            if (run.Length == 0)
                return;
            word.Add((run.ToString(), on));
            run.Clear();
        }
        void EndWord()
        {
            EndRun();
            if (word.Count == 0)
                return;
            words.Add(word);
            word = new List<(string, bool)>();
        }
        foreach (var c in text)
        {
            if (c == MessageNames.Highlight)
            {
                EndRun();
                on = !on;
            }
            else if (c == ' ')
                EndWord();
            else
                run.Append(c);
        }
        EndWord();
        var space = Kit.MeasureText("x x", font, Size.Empty, Measure).Width - Kit.MeasureText("xx", font, Size.Empty, Measure).Width;
        var height = font.Height;
        var cx = 0;
        var cy = 0;
        foreach (var each in words)
        {
            var widths = each.Select(r => Kit.MeasureText(r.Text, font, Size.Empty, Measure).Width).ToList();
            var total = widths.Sum();
            if (cx > 0 && cx + space + total > width)
            {
                cy += height;
                cx = 0;
            }
            else if (cx > 0)
                cx += space;
            for (var i = 0; i < each.Count; i++)
            {
                if (g is not null)
                    Kit.DrawText(g, each[i].Text, font, new Point(x + cx, y + cy), each[i].Marked ? marked : plain, Measure);
                cx += widths[i];
            }
        }
        return cy + height;
    }

    protected override int Lay(Graphics? g, int width)
    {
        var body = Kit.Regular(Kit.BodySize, this);
        if (_quests is not { } quests)
        {
            var text = _heard
                ? "Could not read the story"
                : "Available once a save is loaded";
            return Wrapped(g, text, body, 0, 0, width, Kit.Faint);
        }
        var numeral = Kit.Number(Numeral, this);
        var total = Quests.CompletionCount;
        var done = quests.Count(q => q.Complete);
        var count = done.ToString(CultureInfo.CurrentCulture);
        var countWidth = Kit.MeasureText(count, numeral, Size.Empty, Line).Width;
        Draw(g, count, numeral, new Rectangle(0, 0, countWidth + S(2), numeral.Height), Kit.Rim);
        Draw(g, $"of {total} main quests complete", body, new Rectangle(countWidth + S(8), numeral.Height - body.Height - S(4), Math.Max(0, width - countWidth - S(8)), body.Height), Kit.Muted);
        var y = numeral.Height + S(6);
        Bar(g, new Rectangle(0, y, width - S(2), S(8)), total > 0 ? done / (double)total : 0, Kit.Rim);
        y += S(34);
        var main = quests.Where(q => !q.Side).ToList();
        var side = quests.Where(q => q.Side).ToList();
        if (main.Count > 0)
        {
            y = Section(g, MainHeading, y, width);
            y = Group(g, main, y, width, true) + S(20);
        }
        if (side.Count > 0)
        {
            y = Section(g, SideHeading, y, width);
            y = Group(g, side, y, width, false);
        }
        return y;
    }

    int Section(Graphics? g, string text, int y, int width)
    {
        var font = Kit.Display(Kit.BodySize * SectionSize, this);
        var textWidth = Math.Min(width, Kit.MeasureText(text, font, Size.Empty, Measure).Width);
        var under = (int)Math.Round(font.Height * 0.6f);
        if (g is not null)
        {
            Kit.DrawText(g, text, font, new Point(0, y), Kit.Rim, Measure);
            KitHeading.PaintUnderline(g, Kit.ArtOf(this), 0, y + font.Height, textWidth, under);
        }
        return y + font.Height + under + S(14);
    }

    int Group(Graphics? g, IReadOnlyList<QuestState> quests, int y, int width, bool line)
    {
        var rail = S(Rail);
        var cardWidth = Math.Max(1, width - rail - S(2));
        var tops = new List<int>();
        var bottom = y;
        foreach (var quest in quests)
        {
            tops.Add(bottom);
            bottom += Card(null, quest, rail, bottom, cardWidth) + S(Gap);
        }
        if (g is null)
            return bottom - S(Gap);
        var art = Kit.ArtOf(this);
        var centre = rail / 2f;
        var nodeOffset = S(Pad) + Kit.Display(Kit.BodySize * TitleSize, this).Height / 2f;
        if (line && quests.Count > 1)
        {
            var first = tops[0] + nodeOffset;
            var last = tops[^1] + nodeOffset;
            KitTimeline.PaintSpine(g, centre, first, last, S(Spine), Kit.Braid, art);
            var reached = quests.Select((q, i) => (q, i)).LastOrDefault(p => p.q.Open).i;
            if (reached > 0)
                KitTimeline.PaintSpine(g, centre, first, tops[reached] + nodeOffset, S(Spine), Kit.TabSelected, art);
        }
        for (var i = 0; i < quests.Count; i++)
        {
            var quest = quests[i];
            Card(g, quest, rail, tops[i], cardWidth);
            var at = new PointF(centre, tops[i] + nodeOffset);
            if (quest.Open && !quest.Complete)
                Halo(g, at, S(Node));
            var core = quest.Complete ? Kit.Gold : quest.Open ? Kit.Rim : Kit.Band;
            KitTimeline.PaintDiamond(g, at, core, art, S(Node), quest.Open ? Kit.Text : Kit.Plain);
        }
        return bottom - S(Gap);
    }

    static void Halo(Graphics g, PointF at, float size)
    {
        var state = g.Save();
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        foreach (var (grow, alpha) in new[] { (1f, 26), (0.75f, 46) })
        {
            var r = size * grow;
            using var glow = new SolidBrush(Color.FromArgb(alpha, Kit.Gold));
            g.FillEllipse(glow, at.X - r, at.Y - r, r * 2, r * 2);
        }
        g.Restore(state);
    }

    int Card(Graphics? g, QuestState quest, int x, int y, int width)
    {
        var height = Content(null, quest, x, y, width) - y;
        if (g is null)
            return height;
        var tile = new Rectangle(x, y, width, height);
        var current = quest.Open && !quest.Complete;
        using (var fill = new SolidBrush(current ? CurrentFill : CardFill))
            g.FillRectangle(fill, tile);
        using (var edge = new Pen(current ? Kit.TabSelected : quest.Open ? Kit.Frame : Kit.Band))
            g.DrawRectangle(edge, tile.X, tile.Y, tile.Width - 1, tile.Height - 1);
        Content(g, quest, x, y, width);
        return height;
    }

    int Content(Graphics? g, QuestState quest, int x, int y, int width)
    {
        var pad = S(Pad);
        var inner = Math.Max(1, width - pad * 2);
        var left = x + pad;
        var title = Kit.Display(Kit.BodySize * TitleSize, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var line = y + pad;
        var statusWidth = Status(g, quest, left + inner, line, title.Height, inner / 2, small, bold);
        var name = quest.Open ? quest.Title : _unopened;
        Draw(g, name, title, new Rectangle(left, line, Math.Max(0, inner - statusWidth - S(12)), title.Height), quest.Complete ? Kit.Rim : quest.Open ? Kit.Text : Kit.Plain);
        line += title.Height;
        if (!quest.Open)
            return line + pad;
        var expanded = _expanded.Contains(quest.Id);
        if (quest.Complete)
        {
            if (quest.Ending is not { Length: > 0 } ending)
                return line + pad;
            line += S(8);
            if (expanded)
                line += Wrapped(g, ending, body, left, line, inner, Kit.Muted) + S(10);
            line += Toggle(g, quest.Id, expanded ? "Hide the story" : "Read the story", left, line, small);
            return line + pad;
        }
        if (quest.Words.Count > 0)
        {
            line += S(10);
            if (expanded)
                line = Earlier(g, quest.Words.Take(quest.Words.Count - 1), left, line, inner, body);
            line += Wrapped(g, quest.Words[^1], body, left, line, inner, Kit.Muted);
        }
        if (!_hideNext && quest.Next is { } next)
            line += S(12) + NextBox(g, next, left, line + S(12), inner, body, bold);
        if (quest.Words.Count > 1)
        {
            line += S(10);
            line += Toggle(g, quest.Id, expanded ? "Hide the story so far" : $"Show the story so far ({quest.Words.Count - 1} earlier)", left, line, small);
        }
        return line + pad;
    }

    int Status(Graphics? g, QuestState quest, int right, int top, int rowHeight, int room, Font small, Font bold)
    {
        if (quest.Complete)
        {
            var mark = S(14);
            var textWidth = Kit.MeasureText(_finished, bold, Size.Empty, Measure).Width + S(2);
            var textX = right - textWidth;
            Draw(g, _finished, bold, new Rectangle(textX, top + (rowHeight - bold.Height) / 2, textWidth, bold.Height), Kit.Rim);
            if (g is not null)
            {
                var box = new RectangleF(textX - S(6) - mark, top + (rowHeight - mark) / 2f, mark, mark);
                Kit.PaintCheck(g, box, Kit.Rim);
            }
            return textWidth + S(6) + mark;
        }
        if (!quest.Open || quest.Steps == 0)
            return 0;
        var pip = S(Pip);
        var step = pip + S(PipGap);
        var pips = quest.Steps * step - S(PipGap);
        if (pips > room)
        {
            var text = $"{quest.Reached} of {quest.Steps} steps";
            var textWidth = Kit.MeasureText(text, small, Size.Empty, Measure).Width + S(2);
            Draw(g, text, small, new Rectangle(right - textWidth, top + (rowHeight - small.Height) / 2, textWidth, small.Height), Kit.Muted);
            return textWidth;
        }
        if (g is not null)
        {
            var state = g.Save();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var middle = top + rowHeight / 2f;
            var r = pip / 2f;
            for (var i = 0; i < quest.Steps; i++)
            {
                var cx = right - pips + i * step + r;
                var points = new[] { new PointF(cx, middle - r), new PointF(cx + r, middle), new PointF(cx, middle + r), new PointF(cx - r, middle) };
                using var fill = new SolidBrush(i < quest.Reached ? Kit.Rim : Kit.Band);
                g.FillPolygon(fill, points);
            }
            g.Restore(state);
        }
        return pips;
    }

    int Earlier(Graphics? g, IEnumerable<string> words, int x, int y, int width, Font body)
    {
        var quote = S(Quote);
        var top = y;
        foreach (var text in words)
            y += Wrapped(g, text, body, x + quote, y, Math.Max(1, width - quote), Kit.Faint) + S(10);
        if (g is not null && y > top)
            using (var rule = new SolidBrush(Kit.Band))
                g.FillRectangle(rule, x + S(2), top + S(2), S(2), y - top - S(14));
        return y;
    }

    int NextBox(Graphics? g, QuestNext next, int x, int y, int width, Font body, Font bold)
    {
        var accent = S(3);
        var height = NextLines(null, next, x + accent, y, width - accent, body, bold) - y;
        if (g is null)
            return height;
        using (var fill = new SolidBrush(Kit.HeaderTop))
            g.FillRectangle(fill, x, y, width, height);
        using (var bar = new SolidBrush(Kit.Rim))
            g.FillRectangle(bar, x, y, accent, height);
        NextLines(g, next, x + accent, y, width - accent, body, bold);
        return height;
    }

    int NextLines(Graphics? g, QuestNext next, int x, int y, int width, Font body, Font bold)
    {
        var pad = S(12);
        var textX = x + pad;
        var textWidth = Math.Max(1, width - pad * 2);
        var bullet = S(9);
        var line = y + S(10);
        Draw(g, NextLabel.ToUpper(CultureInfo.CurrentCulture), bold, new Rectangle(textX, line, textWidth, bold.Height), Kit.Rim);
        line += bold.Height + S(4);
        line += Rich(g, next.Text, body, textX, line, textWidth, Kit.Text, Kit.Gold);
        foreach (var item in next.Items)
        {
            line += S(6);
            if (g is not null)
                KitTimeline.PaintDiamond(g, new PointF(textX + bullet / 2f, line + body.Height / 2f), Kit.Rim, Kit.ArtOf(this), bullet, Kit.Muted);
            line += Rich(g, item, body, textX + bullet + S(8), line, Math.Max(1, textWidth - bullet - S(8)), Kit.Text, Kit.Gold);
        }
        return line + S(12);
    }

    int Toggle(Graphics? g, string id, string text, int x, int y, Font font)
    {
        var size = Kit.MeasureText(text, font, Size.Empty, Measure);
        var bounds = new Rectangle(x, y, size.Width + S(2), size.Height);
        Draw(g, text, font, bounds, Hovered(bounds) ? Kit.Gold : Kit.Rim);
        Act(g, bounds, () =>
        {
            if (!_expanded.Remove(id))
                _expanded.Add(id);
            Relayout();
        });
        return size.Height;
    }
}
