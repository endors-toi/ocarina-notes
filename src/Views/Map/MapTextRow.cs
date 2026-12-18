using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class MapTextRow : JournalView
{
    const int Spacing = 18;

    readonly Color _rest;
    readonly Color _hover;
    readonly List<Rectangle> _bounds = new();
    IReadOnlyList<(string Key, string Text)> _items = Array.Empty<(string, string)>();
    string? _selected;
    int _over = -1;

    public event Action<string>? Chosen;

    public MapTextRow(Color rest, Color hover)
    {
        _rest = rest;
        _hover = hover;
        SetStyle(ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    Font RowFont => Kit.Bold(Kit.BodySize, this);

    public int PreferredHeight => RowFont.Height + S(4);

    public int PreferredWidth => _items.Count == 0 ? 0 : _items.Sum(i => Kit.MeasureText(i.Text, RowFont, Size.Empty, Line).Width + 1) + S(Spacing) * (_items.Count - 1);

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            Invalidate();
        }
    }

    public void Show(IReadOnlyList<(string Key, string Text)> items, string? selected)
    {
        _items = items;
        _selected = selected;
        _over = -1;
        AccessibleName = string.Join(", ", items.Select(i => i.Text));
        Invalidate();
    }

    int Index(string? key)
    {
        for (var i = 0; i < _items.Count; i++)
            if (_items[i].Key == key)
                return i;
        return -1;
    }

    void Place()
    {
        _bounds.Clear();
        var x = 0;
        foreach (var (_, text) in _items)
        {
            var width = Kit.MeasureText(text, RowFont, Size.Empty, Line).Width + 1;
            _bounds.Add(new Rectangle(x, 0, Math.Max(0, Math.Min(width, Width - x)), Height));
            x += width + S(Spacing);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Place();
        for (var i = 0; i < _items.Count; i++)
        {
            if (_bounds[i].Width <= 0)
                break;
            var colour = _items[i].Key == _selected ? Kit.Gold : i == _over ? _hover : _rest;
            Draw(g, _items[i].Text, RowFont, _bounds[i], colour, TextFormatFlags.VerticalCenter);
        }
        if (Focused && _bounds.Count > 0)
        {
            var focus = _bounds[Math.Max(0, Index(_selected))];
            using var ring = new Pen(Kit.Rim) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(ring, focus.X, focus.Y + S(2), Math.Max(0, focus.Width - 1), Math.Max(0, focus.Height - S(4) - 1));
        }
    }

    int HitAt(Point point)
    {
        Place();
        return _bounds.FindIndex(b => b.Width > 0 && b.Contains(point));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = HitAt(e.Location);
        if (over == _over)
            return;
        _over = over;
        Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _over = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && HitAt(e.Location) is var hit and >= 0)
            Chosen?.Invoke(_items[hit].Key);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var at = Index(_selected);
        switch (e.KeyCode)
        {
            case Keys.Left when at > 0:
                Chosen?.Invoke(_items[at - 1].Key);
                break;
            case Keys.Right when at >= 0 && at < _items.Count - 1:
                Chosen?.Invoke(_items[at + 1].Key);
                break;
            case Keys.Enter or Keys.Space when _items.Count == 1:
                Chosen?.Invoke(_items[0].Key);
                break;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}
