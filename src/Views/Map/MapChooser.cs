using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class MapChooser : JournalView
{
    const int Pad = 18;
    const int ColumnLeast = 220;
    const int ColumnGap = 24;
    const int GroupGap = 18;
    const int RowPad = 6;
    const int Marker = 8;

    readonly List<(Rectangle Bounds, int Area)> _rows = new();
    IReadOnlyList<(string Name, IReadOnlyList<MapChoice> Choices)> _groups = Array.Empty<(string, IReadOnlyList<MapChoice>)>();
    int? _selected;
    int? _hover;
    int _scroll;
    int _content;

    public event Action<int>? Chosen;
    public event Action? Dismissed;

    public MapChooser()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Kit.Raised;
    }

    public void Show(IReadOnlyList<(string Name, IReadOnlyList<MapChoice> Choices)> groups, int? selected)
    {
        _groups = groups;
        _selected = selected;
        _hover = null;
        _scroll = 0;
        Invalidate();
    }

    public void Update(IReadOnlyList<(string Name, IReadOnlyList<MapChoice> Choices)> groups, int? selected)
    {
        if (selected == _selected && groups.Count == _groups.Count
            && groups.Zip(_groups).All(pair => pair.First.Name == pair.Second.Name && pair.First.Choices.SequenceEqual(pair.Second.Choices)))
            return;
        _groups = groups;
        _selected = selected;
        Invalidate();
    }

    Font Heading => Kit.Bold(Kit.BodySize * 0.95f, this);

    Font Row => Kit.Regular(Kit.BodySize * 1.05f, this);

    int RowHeight => Row.Height + S(RowPad) * 2;

    int GroupHeight(int count) => Heading.Height + S(6) + count * RowHeight;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        _rows.Clear();
        using (var edge = new Pen(Kit.Band))
            g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        if (_groups.Count == 0)
            return;
        var pad = S(Pad);
        var inner = Math.Max(1, Width - pad * 2);
        var columns = Math.Max(1, Math.Min(_groups.Count, (inner + S(ColumnGap)) / (S(ColumnLeast) + S(ColumnGap))));
        var columnWidth = (inner - S(ColumnGap) * (columns - 1)) / columns;
        var heights = new int[columns];
        var placed = new List<(int Column, int Top, int Group)>();
        for (var i = 0; i < _groups.Count; i++)
        {
            var column = Array.IndexOf(heights, heights.Min());
            placed.Add((column, heights[column], i));
            heights[column] += GroupHeight(_groups[i].Choices.Count) + S(GroupGap);
        }
        _content = heights.Max() - S(GroupGap) + pad * 2;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _content - Height));
        var state = g.Save();
        g.SetClip(new Rectangle(1, 1, Width - 2, Height - 2));
        var heading = Heading;
        var row = Row;
        foreach (var (column, top, index) in placed)
        {
            var (name, choices) = _groups[index];
            var x = pad + column * (columnWidth + S(ColumnGap));
            var y = pad + top - _scroll;
            Draw(g, name.ToUpper(CultureInfo.CurrentCulture), heading, new Rectangle(x, y, columnWidth, heading.Height), Kit.Rim);
            y += heading.Height + S(6);
            foreach (var choice in choices)
            {
                var bounds = new Rectangle(x, y, columnWidth, RowHeight);
                var selected = choice.Area == _selected;
                if (selected || choice.Area == _hover)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using var path = Kit.Rounded(bounds, S(6));
                    using var fill = new SolidBrush(selected ? Kit.TabSelected : Kit.Tab);
                    g.FillPath(fill, path);
                    g.SmoothingMode = SmoothingMode.None;
                }
                var textX = x + S(10);
                if (choice.Link)
                {
                    JournalArt.PlainDiamond(g, new PointF(x + S(10) + S(Marker) / 2f, y + RowHeight / 2f), Kit.Gold);
                    textX += S(Marker) + S(8);
                }
                var text = choice.ListOnly ? $"{choice.Name} · no map" : choice.Name;
                Draw(g, text, row, new Rectangle(textX, y, Math.Max(0, bounds.Right - textX - S(6)), RowHeight), choice.Hidden ? Kit.Plain : Kit.Text, TextFormatFlags.VerticalCenter);
                _rows.Add((bounds, choice.Area));
                y += RowHeight;
            }
        }
        g.Restore(state);
    }

    int? At(Point point)
    {
        foreach (var (bounds, area) in _rows)
            if (bounds.Contains(point))
                return area;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hover = At(e.Location);
        if (hover == _hover)
            return;
        _hover = hover;
        Cursor = hover is null ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        if (At(e.Location) is { } area)
            Chosen?.Invoke(area);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var most = Math.Max(0, _content - Height);
        var next = Math.Clamp(_scroll - e.Delta * RowHeight * 3 / SystemInformation.MouseWheelScrollDelta, 0, most);
        if (next == _scroll)
            return;
        _scroll = next;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Escape || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
            Dismissed?.Invoke();
    }
}
