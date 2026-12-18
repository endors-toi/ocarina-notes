using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class HeroesPage : WorldBody
{
    const int Column = 940;
    const int Shown = 24;
    const int Section = 40;
    const int Together = 2;
    const int Chart = 520;
    const int Out = 220;
    const int In = 320;
    const int Stagger = 110;
    const double Most = 0.5;
    const double Near = 0.15;

    readonly System.Diagnostics.Stopwatch _swap = new();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 15 };
    HeroesPageModel? _model;
    bool _all;
    int _fact;
    string? _factKey;
    HeroFact[]? _leaving;

    public event Action<bool>? WidenChosen;
    public event Action<HeroGroup>? GroupChosen;

    public HeroesPage()
    {
        _tick.Tick += (_, _) => Tick();
    }

    public void Show(HeroesPageModel model)
    {
        if (_model?.Group != model.Group)
            _all = false;
        Settle();
        _model = model;
        var kept = _factKey is null ? -1 : model.Facts.ToList().FindIndex(f => f.Key == _factKey);
        _fact = kept >= 0 ? kept : 0;
        _factKey = model.Facts.Count > 0 ? model.Facts[_fact].Key : null;
        Relayout();
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_model is not { } model)
            return 0;
        var column = Math.Max(1, Math.Min(width - S(48), S(Column)));
        var x = (width - column) / 2;
        var y = S(10);
        if (model.Percent is not { } percent)
            return y + Wrap(g, "Load a save to set it beside the playthroughs shared from around its game completion.", SayFont, x, y, column, Kit.Muted) + S(Section);
        y += Head(g, model, percent, x, y, column) + S(Section);
        if ((model.Cohort?.Bucket.N ?? 0) == 0)
        {
            y += Say(g, new[] { ($"Nobody else has shared a playthrough around {percent}% yet.", false) }, x, y, column) + S(8);
            y += Wrap(g, model.Widen
                ? "Once another hero crosses it and the nightly publish counts the playthrough, this page tells what the heroes here had done."
                : $"Widen the window to take in the playthroughs shared from percents near {percent}%.", Body, x, y, column, Kit.Faint) + S(Section);
        }
        else
        {
            y += Milestones(g, model, percent, x, y, column) + S(Section);
            y += Counts(g, model, x, y, column) + S(Section);
        }
        if (model.Facts.Count > 0)
            y += Facts(g, model.Facts, x, y, column) + S(Section);
        return y;
    }

    int Facts(Graphics? g, IReadOnlyList<HeroFact> facts, int x, int y, int width)
    {
        var start = y;
        var shown = Math.Min(Together, facts.Count);
        var elapsed = _swap.ElapsedMilliseconds;
        for (var i = 0; i < shown; i++)
        {
            if (i > 0)
                y += S(Section);
            var fact = facts[(_fact + i) % facts.Count];
            if (_leaving is not { } leaving || i >= leaving.Length)
            {
                y += Fact(g, fact, x, y, width);
                continue;
            }
            var t = elapsed - i * Stagger;
            var oldHeight = Fact(null, leaving[i], x, y, width);
            int height;
            HeroFact drawn;
            double dx;
            if (t < Out)
            {
                var p = Math.Clamp(t / (double)Out, 0, 1);
                dx = p * p * p * ClientSize.Width;
                drawn = leaving[i];
                height = oldHeight;
            }
            else
            {
                var q = 1 - Math.Pow(1 - Math.Clamp((t - Out) / (double)In, 0, 1), 3);
                dx = -(1 - q) * ClientSize.Width;
                drawn = fact;
                height = (int)Math.Round(oldHeight + (Fact(null, fact, x, y, width) - oldHeight) * q);
            }
            if (g is not null)
            {
                var state = g.Save();
                g.IntersectClip(new Rectangle(0, y, ClientSize.Width, height));
                g.TranslateTransform((float)dx, 0);
                Fact(g, drawn, x, y, width);
                g.Restore(state);
            }
            y += height;
        }
        if (facts.Count <= Together)
            return y - start;
        y += S(Section) - S(10);
        var h = MoreFacts(g, x, y, () =>
        {
            _leaving = Enumerable.Range(0, shown).Select(i => facts[(_fact + i) % facts.Count]).ToArray();
            _fact = (_fact + Together) % facts.Count;
            _factKey = facts[_fact].Key;
            _swap.Restart();
            _tick.Start();
            Relayout();
        });
        return y + h - start;
    }

    void Tick()
    {
        if (_swap.ElapsedMilliseconds >= Out + In + Stagger * (Together - 1))
            Settle();
        Relayout();
    }

    void Settle()
    {
        _tick.Stop();
        _swap.Reset();
        _leaving = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _tick.Dispose();
        base.Dispose(disposing);
    }

    int Fact(Graphics? g, HeroFact fact, int x, int y, int width)
    {
        var start = y;
        y += Say(g, fact.Said, x, y, width) + S(14);
        var chart = Math.Min(width, S(Chart));
        if (fact.Bins.Count > 0)
            y += Shifted(g, x, () => Columns(g, y, chart, S(56), fact.Bins, fact.You, false, fact.Left, fact.Right, fact.Peak));
        else if (fact.Bars.Count > 0)
            y += Bars(g, fact.Bars, fact.Scale, x, y, chart);
        return y - start;
    }

    int Head(Graphics? g, HeroesPageModel model, int percent, int x, int y, int width)
    {
        var start = y;
        var cohort = model.Cohort;
        var n = cohort?.Bucket.N ?? 0;
        var pals = $"{n.ToString("#,0", CultureInfo.CurrentCulture)} {(n == 1 ? "hero of time" : "heroes of time")}";
        var range = cohort is null || cohort.Low == cohort.High ? "" : $"  ·  {cohort.Low}–{cohort.High}%";
        var over = cohort is null ? "" : range.Length == 0 ? $"{pals} at {percent}%" : $"{pals}{range}";
        if (model.Mark != RunMark.None)
            over = model.Mark == RunMark.Seeded ? $"Seeded run{(over.Length > 0 ? "  ·  " : "")}{over}" : $"Modded run{(over.Length > 0 ? "  ·  " : "")}{over}";
        var title = model.Twin is { } twin ? $"At {percent}%, a {twin}" : $"At {percent}%";
        var pills = new List<(string, bool, Action)>
        {
            ($"Exact {percent}%", !model.Widen, () => WidenChosen?.Invoke(false)),
            ($"Widen ±{model.Distance}%", model.Widen, () => WidenChosen?.Invoke(true))
        };
        var pillHeight = PillFont.Height + S(10);
        var pillsWidth = pills.Sum(p => PillWidth(p.Item1)) + S(6) * (pills.Count - 1);
        var overFont = Kit.Bold(Kit.BodySize * 0.82f, this);
        var titleFont = Kit.Display(Kit.BodySize * 2f, this);
        var beside = Math.Max(TextWidth(over.ToUpperInvariant(), overFont), TextWidth(title, titleFont)) + S(30) + pillsWidth <= width;
        if (over.Length > 0)
        {
            Draw(g, over.ToUpperInvariant(), overFont, new Rectangle(x, y, width, overFont.Height), Kit.Faint);
            y += overFont.Height + S(10);
        }
        y += Wrap(g, title, titleFont, x, y, beside ? width - pillsWidth - S(30) : width, Kit.Text);
        var pillsTop = beside ? y - pillHeight : y + S(14);
        var pillsHeight = Pills(g, x, pillsTop, width, pills, beside);
        if (!beside)
            y = pillsTop + pillsHeight;
        if (model.MarkLine is { } line)
        {
            y += S(8);
            y += Wrap(g, line, Body, x, y, width, Kit.Faint);
        }
        return y - start;
    }

    int Milestones(Graphics? g, HeroesPageModel model, int percent, int x, int y, int width)
    {
        var start = y;
        var rows = model.Rows;
        var most = rows.Count(r => r.Share >= Most);
        var mine = rows.Count(r => r.Share >= Most && r.Have);
        var (did, noun, you) = model.Group == HeroGroup.Places ? ("visited", "places", "visited") : ("played through", "story beats", "played");
        var among = HeroFacts.Among(percent);
        var which = most == rows.Count && most > 1 ? $"all these {noun}" : $"{most} of these {noun}";
        (string, bool)[] said = rows.Count == 0
            ? new[] { (model.Group == HeroGroup.Route ? "No milestone has been reached by half the playthroughs of any percent yet." : "None of these playthroughs has reached any of these milestones yet.", false) }
            : model.Group == HeroGroup.Route
                ? new[] { ("In the order heroes usually reach each milestone. You hold ", false), ($"{rows.Count(r => r.Have)}", true), (" of these.", false) }
                : most == 0
                    ? new[] { ($"Most heroes {among} had {did} none of these {noun} yet.", false) }
                    : new[] { ($"Most heroes {among} had {did} {which}. You've {you} ", false), ($"{mine}/{most}", true), (".", false) };
        y += Say(g, said, x, y, width) + S(14);
        y += Pills(g, x, y, width, new (string, bool, Action)[]
        {
            ("Story and songs", model.Group == HeroGroup.Story, () => GroupChosen?.Invoke(HeroGroup.Story)),
            ("Places", model.Group == HeroGroup.Places, () => GroupChosen?.Invoke(HeroGroup.Places)),
            ("Route order", model.Group == HeroGroup.Route, () => GroupChosen?.Invoke(HeroGroup.Route))
        });
        if (rows.Count == 0)
            return y - start;
        y += S(14);
        var font = Body;
        var tagFont = Kit.Bold(Kit.BodySize * 0.85f, this);
        var height = font.Height + S(14);
        var gap = S(8);
        var cx = 0;
        foreach (var row in _all ? rows : rows.Take(Shown))
        {
            var veiled = model.Veiled && !row.Have;
            var name = veiled ? "Unreached milestone" : row.Milestone.Name;
            var tag = $"{Math.Round(row.Share * 100).ToString("0", CultureInfo.CurrentCulture)}%";
            var tagWidth = TextWidth(tag, tagFont) + S(14);
            var lockWidth = veiled ? font.Height + S(4) : 0;
            var nameWidth = Math.Min(TextWidth(name, font) + S(2), Math.Max(S(40), width - S(27) - lockWidth - tagWidth));
            var w = S(14) + lockWidth + nameWidth + S(8) + tagWidth + S(5);
            if (cx > 0 && cx + w > width)
            {
                cx = 0;
                y += height + gap;
            }
            var box = new Rectangle(x + cx, y, w, height);
            Capsule(g, box, row.Have ? Color.FromArgb(20, Kit.Leaf) : Color.FromArgb(0x1B, 0x17, 0x14), row.Have ? Color.FromArgb(90, Kit.Leaf) : Kit.Band);
            var tx = box.X + S(14);
            if (veiled)
            {
                Lock(g, new Rectangle(tx, box.Y + (height - font.Height) / 2, font.Height, font.Height));
                tx += lockWidth;
            }
            Draw(g, name, font, new Rectangle(tx, box.Y, nameWidth, height), row.Have ? Kit.Text : Kit.Muted, TextFormatFlags.VerticalCenter);
            var tagBox = new Rectangle(box.Right - S(5) - tagWidth, box.Y + (height - tagFont.Height - S(6)) / 2, tagWidth, tagFont.Height + S(6));
            Capsule(g, tagBox, row.Have ? Kit.Leaf : Kit.Rim, Color.Empty);
            Draw(g, tag, tagFont, tagBox, Kit.Body, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            cx += w + gap;
        }
        y += height;
        if (rows.Count > Shown)
        {
            y += S(14);
            var small = Small;
            var text = _all ? "Show fewer" : $"+{rows.Count - Shown} more";
            var h = small.Height + S(10);
            var area = new Rectangle(x, y, TextWidth(text, small) + S(24) + h / 2, h);
            if (g is not null)
                KitButton.PaintPill(g, area, text, small, true, false, Hovered(area), false);
            Act(g, area, () =>
            {
                _all = !_all;
                Relayout();
            });
            y += h;
        }
        return y - start;
    }

    int Counts(Graphics? g, HeroesPageModel model, int x, int y, int width)
    {
        var start = y;
        y += Say(g, CountsLine(model.Collectibles, model.Habits), x, y, width) + S(14);
        var two = width >= S(760);
        var gap = S(48);
        var columnWidth = two ? (width - gap) / 2 : width;
        var left = CountColumn(g, model.Collectibles, x, y, columnWidth);
        var right = CountColumn(g, model.Habits, two ? x + columnWidth + gap : x, two ? y : y + left, columnWidth);
        return y + (two ? Math.Max(left, right) : left + right) - start;
    }

    static IReadOnlyList<(string, bool)> CountsLine(IReadOnlyList<CountRow> collectibles, IReadOnlyList<CountRow> habits)
    {
        var compared = collectibles.Concat(habits).Where(c => c.You is { } && c.Average is > 0).ToList();
        if (compared.Count == 0)
            return new[] { ("Your counts beside the heroes' average.", false) };
        var close = compared.Count(c => Math.Abs(c.You!.Value / c.Average!.Value - 1) < Near) * 2 >= compared.Count;
        var lead = close ? "Your counts sit close to the heroes'" : "Your counts part ways with the heroes'";
        var judged = habits.Where(c => c.You is { } && c.Average is > 0).Select(c => (c.Label, Ratio: c.You!.Value / c.Average!.Value - 1)).ToList();
        var above = judged.Where(j => j.Ratio >= Near).OrderByDescending(j => j.Ratio).FirstOrDefault();
        var below = judged.Where(j => j.Ratio <= -Near).OrderBy(j => j.Ratio).FirstOrDefault();
        if (above.Label is null && below.Label is null)
            return new[] { ($"{lead}.", false) };
        var runs = new List<(string, bool)> { ($"{lead}, with ", false) };
        if (above.Label is not null)
            runs.Add(($"{Share(above.Ratio)} more {Lower(above.Label)}", true));
        if (above.Label is not null && below.Label is not null)
            runs.Add((" and ", false));
        if (below.Label is not null)
            runs.Add(($"{Share(-below.Ratio)} fewer {Lower(below.Label)}", true));
        runs.Add((".", false));
        return runs;
    }

    static string Share(double ratio) => $"{Math.Round(ratio * 100).ToString("0", CultureInfo.CurrentCulture)}%";

    static string Lower(string label) =>
        label.Length > 1 && char.IsUpper(label[0]) && !char.IsUpper(label[1]) ? char.ToLower(label[0], CultureInfo.CurrentCulture) + label[1..] : label;

    int CountColumn(Graphics? g, IReadOnlyList<CountRow> rows, int x, int y, int width)
    {
        var rowHeight = S(34);
        var barWidth = S(100);
        var valueWidth = S(64);
        var averageWidth = S(92);
        var gap = S(14);
        var labelWidth = Math.Max(1, width - barWidth - valueWidth - averageWidth - gap * 3);
        var body = Body;
        var strong = Strong;
        var small = Small;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var top = y + i * rowHeight;
            Draw(g, row.Label, body, new Rectangle(x, top, labelWidth, rowHeight), Kit.Muted, TextFormatFlags.VerticalCenter);
            var barX = x + labelWidth + gap;
            Soft(g, new Rectangle(barX, top + (rowHeight - S(12)) / 2, barWidth, S(12)), row.You, row.Average);
            Draw(g, row.You is { } you ? Number(you) : "–", strong, new Rectangle(barX + barWidth + gap, top, valueWidth, rowHeight), Kit.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            Draw(g, row.Average is { } average ? $"avg {Number(average)}" : "avg –", small, new Rectangle(x + width - averageWidth, top, averageWidth, rowHeight), Kit.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            Rule(g, top + rowHeight - 1, x, width, Color.FromArgb(0x22, 0x1E, 0x19));
        }
        return rows.Count * rowHeight;
    }
}
