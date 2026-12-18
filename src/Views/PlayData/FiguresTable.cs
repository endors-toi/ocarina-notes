using System.Globalization;

namespace OcarinaNotes;

public sealed class FiguresTable : WorldBody
{
    const int Plot = 110;
    const int NameLeast = 150;
    static readonly Color HeadFill = Color.FromArgb(0x1B, 0x17, 0x14);
    static readonly Color RowRule = Color.FromArgb(0x30, 0x2B, 0x25);

    readonly Action<DateTime> _openDay;
    PlayLedgerModel? _model;
    LedgerSection? _section;
    int _sort = -1;
    bool _ascending;
    string? _pin;
    string _find = "";

    public FiguresTable(Action<DateTime> openDay) => _openDay = openDay;

    Font HeadFont => Kit.Bold(Kit.BodySize * 0.85f, this);

    public void Show(PlayLedgerModel model, LedgerSection section, string? pin, bool moved)
    {
        if (_section?.Id != section.Id || moved)
        {
            _sort = -1;
            _pin = pin;
        }
        else if (_pin is { } kept && section.Rows.All(r => r.Key != kept))
            _pin = null;
        _model = model;
        _section = section;
        Relayout();
        if (moved && pin is null)
            AutoScrollPosition = Point.Empty;
    }

    public void Find(string text)
    {
        _find = text.Trim();
        Relayout();
    }

    List<LedgerRow> Rows()
    {
        if (_section is not { } section)
            return new List<LedgerRow>();
        IEnumerable<LedgerRow> rows = section.Rows;
        if (_find.Length > 0)
            rows = rows.Where(r => r.Name.Contains(_find, StringComparison.CurrentCultureIgnoreCase) || (r.Group?.Contains(_find, StringComparison.CurrentCultureIgnoreCase) ?? false));
        if (_sort >= 0 && _sort < section.Columns.Count)
        {
            var column = section.Columns[_sort];
            var keyed = rows.Select(r => (Row: r, Key: column.Key(r))).ToList();
            var known = keyed.Where(k => k.Key is not null);
            var ordered = _sort == 0 && keyed.All(k => k.Key is null)
                ? (_ascending ? keyed.OrderBy(k => k.Row.Name, StringComparer.CurrentCulture) : keyed.OrderByDescending(k => k.Row.Name, StringComparer.CurrentCulture)).Select(k => k.Row)
                : (_ascending ? known.OrderBy(k => k.Key) : known.OrderByDescending(k => k.Key)).Select(k => k.Row).Concat(keyed.Where(k => k.Key is null).Select(k => k.Row));
            rows = ordered;
        }
        return rows.ToList();
    }

    public (string Name, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows)? Table()
    {
        if (_section is not { } section)
            return null;
        var header = section.Columns.Select(c => c.Label).ToList();
        var grouped = section.Rows.Any(r => r.Group is not null);
        if (grouped)
            header.Insert(0, "Group");
        var rows = Rows().Select(r =>
        {
            var cells = section.Columns.Select(c => c.Text(r)).ToList();
            if (grouped)
                cells.Insert(0, r.Group ?? "");
            if (r.Tag is { } tag)
                cells[grouped ? 1 : 0] += $" ({tag.ToLower(CultureInfo.CurrentCulture)})";
            return (IReadOnlyList<string>)cells;
        }).ToList();
        return (section.Name, header, rows);
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_model is not { } model || _section is not { } section)
            return 0;
        width = Math.Max(1, width - S(18));
        var report = model.Report;
        var y = S(14);
        var over = Kit.Bold(Kit.BodySize * 0.82f, this);
        var overText = $"{report.Period.Label} · every figure{(report.Previous is { } before ? $" beside {PlayLedger.NowLabel(before.Period)}" : "")}";
        Draw(g, overText.ToUpper(CultureInfo.CurrentCulture), over, new Rectangle(0, y, width, over.Height), Kit.Faint);
        y += over.Height + S(10);
        y += Wrap(g, section.Name, Kit.Display(Kit.BodySize * 1.6f, this), 0, y, width, Kit.Text) + S(10);
        y += Say(g, section.Said, 0, y, width) + S(18);
        var rows = Rows();
        if (rows.Count == 0)
        {
            var text = section.Rows.Count == 0 ? section.Empty : $"Nothing in {section.Name} matches “{_find}”.";
            return y + Wrap(g, text, Body, 0, y, width, Kit.Faint) + S(18);
        }
        var columns = section.Columns;
        var body = Body;
        var strong = Strong;
        var head = HeadFont;
        var tagFont = Kit.Bold(Kit.BodySize * 0.72f, this);
        var texts = rows.Select(r => columns.Select(c => c.Text(r)).ToArray()).ToList();
        var widths = new int[columns.Count];
        for (var i = 1; i < columns.Count; i++)
            widths[i] = Math.Max(TextWidth(columns[i].Label + " ↓", head), texts.Max(t => TextWidth(t[i], columns[i].Tone == LedgerTone.Now ? strong : body))) + S(28);
        var others = widths.Skip(1).Sum();
        var room = width - S(NameLeast);
        if (others > room && others > 0)
            for (var i = 1; i < columns.Count; i++)
                widths[i] = Math.Max(S(48), widths[i] * Math.Max(0, room) / others);
        widths[0] = Math.Max(S(80), width - widths.Skip(1).Sum());
        var lefts = new int[columns.Count];
        for (var i = 1; i < columns.Count; i++)
            lefts[i] = lefts[i - 1] + widths[i - 1];

        var headHeight = head.Height + S(18);
        if (g is not null)
            using (var fill = new SolidBrush(HeadFill))
                g.FillRectangle(fill, 0, y, width, headHeight);
        for (var i = 0; i < columns.Count; i++)
        {
            var cell = new Rectangle(lefts[i], y, widths[i], headHeight);
            var sorted = _sort == i;
            var label = sorted ? $"{columns[i].Label} {(_ascending ? "↑" : "↓")}" : columns[i].Label;
            var colour = sorted ? Kit.Rim : Hovered(cell) ? Kit.Text : Kit.Faint;
            Draw(g, label, head, Rectangle.Inflate(cell, -S(14), 0), colour, TextFormatFlags.VerticalCenter | (i == 0 ? TextFormatFlags.Default : TextFormatFlags.Right));
            var index = i;
            Act(g, cell, () => Sort(index));
        }
        y += headHeight;
        Rule(g, y - 1, 0, width, Kit.Band);

        var grouped = _sort < 0 && section.Rows.Any(r => r.Group is not null);
        string? group = null;
        var small = Small;
        var rowHeight = body.Height + S(16);
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            if (grouped && row.Group != group)
            {
                group = row.Group;
                var groupHeight = small.Height + S(18);
                Draw(g, (group ?? "").ToUpper(CultureInfo.CurrentCulture), Kit.Bold(Kit.BodySize * 0.8f, this), new Rectangle(S(14), y + S(10), width - S(14), small.Height), Kit.Plain);
                y += groupHeight;
            }
            var box = new Rectangle(0, y, width, rowHeight);
            var pinned = row.Key == _pin;
            if (g is not null)
                using (var fill = new SolidBrush(pinned ? BoardTilesView.Mix(Kit.Rim, Kit.Raised, 0.14) : Hovered(box) ? BoardTilesView.Mix(Kit.Text, Kit.Raised, 0.04) : Kit.Raised))
                    g.FillRectangle(fill, box);
            for (var i = 0; i < columns.Count; i++)
            {
                var text = texts[r][i];
                var cell = Rectangle.Inflate(new Rectangle(lefts[i], y, widths[i], rowHeight), -S(14), 0);
                if (i == 0)
                {
                    var tagWidth = row.Tag is { } tag ? TextWidth(tag, tagFont) + S(14) : 0;
                    var nameWidth = Math.Min(TextWidth(text, body) + S(2), Math.Max(S(20), cell.Width - (tagWidth > 0 ? tagWidth + S(8) : 0)));
                    Draw(g, text, body, new Rectangle(cell.X, cell.Y, nameWidth, cell.Height), Kit.Text, TextFormatFlags.VerticalCenter);
                    if (row.Tag is { } shown)
                    {
                        var tagBox = new Rectangle(cell.X + nameWidth + S(8), y + (rowHeight - tagFont.Height - S(4)) / 2, tagWidth, tagFont.Height + S(4));
                        Capsule(g, tagBox, Kit.Leaf, Color.Empty);
                        Draw(g, shown, tagFont, tagBox, Kit.Body, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                    continue;
                }
                var (font, colour) = columns[i].Tone switch
                {
                    LedgerTone.Now => (strong, Kit.Text),
                    LedgerTone.Change => (strong, text.StartsWith('+') ? Kit.Rim : Kit.Plain),
                    LedgerTone.Faint => (body, Kit.Faint),
                    _ => (body, Kit.Text)
                };
                Draw(g, text, font, cell, colour, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            Rule(g, y + rowHeight - 1, 0, width, RowRule);
            var key = row.Key;
            Act(g, box, () =>
            {
                _pin = _pin == key ? null : key;
                Relayout();
            });
            y += rowHeight;
            if (pinned)
                y += Pinned(g, model, row, y, width);
        }
        return y + S(24);
    }

    void Sort(int column)
    {
        if (_sort == column)
        {
            if (_ascending == (column == 0))
                _ascending = !_ascending;
            else
                _sort = -1;
        }
        else
        {
            _sort = column;
            _ascending = column == 0;
        }
        Relayout();
    }

    int Pinned(Graphics? g, PlayLedgerModel model, LedgerRow row, int top, int width)
    {
        var height = Detail(null, model, row, top, width);
        if (g is null)
            return height;
        using (var fill = new SolidBrush(Kit.Body))
            g.FillRectangle(fill, 0, top, width, height);
        Detail(g, model, row, top, width);
        using (var edge = new Pen(Kit.Rim))
            g.DrawRectangle(edge, 0, top, width - 1, height - 1);
        return height;
    }

    int Detail(Graphics? g, PlayLedgerModel model, LedgerRow row, int top, int width)
    {
        var report = model.Report;
        var inner = S(16);
        var x = inner;
        var w = Math.Max(1, width - inner * 2);
        var y = top + inner;
        var buckets = report.Time.Buckets;
        string? sentence = row.Note;
        List<ChartColumn>? columns = null;
        if (row.Series is { } series && buckets.Count > 0)
        {
            var values = buckets.Select(series).ToList();
            var best = values.Select((v, i) => (v, i)).MaxBy(p => p.v);
            var lit = values.Count(v => v > 0);
            if (sentence is null)
                sentence = lit == 0
                    ? "Nothing of this in the period's history."
                    : $"{(lit == 1 ? "All on" : "Most on")} *{PlayLedger.BucketName(report, buckets[best.i])}*: *{row.Format(best.v)}*.";
            if (lit > 0 && buckets.Count > 1)
            {
                var ghosts = report.Previous?.Time.Buckets;
                columns = buckets.Select((b, i) =>
                {
                    Action? open = null;
                    if (report.Time.Unit == BucketUnit.Day && model.HistoryDays.Contains(b.Start.Date))
                    {
                        var day = b.Start.Date;
                        open = () => _openDay(day);
                    }
                    return new ChartColumn(PlayLedger.BucketLabel(report, b), values[i], ghosts is not null && i < ghosts.Count ? series(ghosts[i]) : null, open);
                }).ToList();
            }
        }
        sentence ??= $"*{row.Name}*: *{row.NowText ?? (row.Now is { } now ? row.Format(now) : "not known")}*.";
        y += Say(g, HeroFacts.Runs(sentence), x, y, w) + S(12);
        if (columns is not null)
        {
            var format = row.Format;
            y += KitChart.Across(Pen(g, Kit.Body), x, p => KitChart.Columns(p, y, w, columns, v => v <= 0 ? "0" : format(v), Plot)) + S(10);
            if (report.Previous is { } previous)
                y += Wrap(g, $"Gold for {report.Period.Label}, grey for {previous.Period.Label}.", Small, x, y, w, Kit.Faint) + S(6);
        }
        if (row.Bucket is { } bucket && report.Time.Unit == BucketUnit.Day && model.HistoryDays.Contains(bucket.Start.Date))
        {
            var small = Small;
            var text = "Open in the Timeline";
            var h = small.Height + S(10);
            var area = new Rectangle(x, y, TextWidth(text, small) + S(24) + h / 2, h);
            if (g is not null)
                KitButton.PaintPill(g, area, text, small, true, false, Hovered(area), false);
            var day = bucket.Start.Date;
            Act(g, area, () => _openDay(day));
            y += h + S(6);
        }
        return y + inner - S(6) - top;
    }
}
