using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitDropdown : KitHover
{
    const int Inset = 10;
    const int Chevron = 8;

    readonly List<object> _items = new();
    int _index = -1;
    ContextMenuStrip? _menu;

    public KitDropdown()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        ForeColor = Kit.Text;
        Font = Kit.Regular(Kit.BodySize, this);
        Cursor = Cursors.Hand;
        Kit.Follow(this, () =>
        {
            Font = Kit.Regular(Kit.BodySize, this);
            Height = PreferredHeight;
            Invalidate();
        });
        Height = PreferredHeight;
    }

    public event EventHandler? SelectedIndexChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public List<object> Items => _items;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public object? SelectedItem
    {
        get => _index >= 0 && _index < _items.Count ? _items[_index] : null;
        set => Choose(value is null ? -1 : _items.IndexOf(value));
    }

    int PreferredHeight => Kit.MeasureText("Ag", Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Height + LogicalToDeviceUnits(12);

    public int WidthFor()
    {
        var widest = 0;
        foreach (var item in _items)
            widest = Math.Max(widest, Kit.MeasureText(item.ToString() ?? "", Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
        return widest + LogicalToDeviceUnits(Inset * 3 + Chevron);
    }

    void Choose(int index)
    {
        if (index == _index)
            return;
        _index = index;
        Invalidate();
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    void Open()
    {
        if (_items.Count == 0)
            return;
        _menu?.Dispose();
        _menu = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
        KitStripRenderer.Style(_menu, this);
        for (var i = 0; i < _items.Count; i++)
        {
            var index = i;
            var entry = new ToolStripMenuItem(_items[i].ToString()) { Checked = i == _index };
            entry.Click += (_, _) => Choose(index);
            _menu.Items.Add(entry);
        }
        _menu.MinimumSize = new Size(Width, 0);
        _menu.Show(this, new Point(0, Height));
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Hover = false;
        base.OnEnabledChanged(e);
        Invalidate();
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

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
            Open();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
            return;
        if (e.KeyCode is Keys.Space or Keys.Enter || e.KeyCode == Keys.Down && e.Alt)
            Open();
        else if (e.KeyCode == Keys.Up && _index > 0)
            Choose(_index - 1);
        else if (e.KeyCode == Keys.Down && _index < _items.Count - 1)
            Choose(_index + 1);
        else
            return;
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(KitButton.Background(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var focused = Focused && ShowFocusCues;
        var rim = focused ? 2.5f : 1.5f;
        var bounds = new RectangleF(rim / 2 + 0.5f, rim / 2 + 0.5f, Width - rim - 1.5f, Height - rim - 1.5f);
        using (var path = Kit.Rounded(bounds, LogicalToDeviceUnits(4)))
        {
            if (Enabled)
                using (var fill = new SolidBrush(Hover ? Kit.HeaderBottom : Kit.Button))
                    g.FillPath(fill, path);
            using var pen = new Pen(Enabled ? Kit.Rim : Kit.OffRim, rim);
            g.DrawPath(pen, path);
        }
        var inset = LogicalToDeviceUnits(Inset);
        var chevron = LogicalToDeviceUnits(Chevron);
        var ink = Enabled ? Kit.Text : Kit.Off;
        var text = SelectedItem?.ToString() ?? "";
        Kit.DrawText(g, text, Font, new Rectangle(inset, 0, Math.Max(0, Width - inset * 2 - chevron), Height), ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        var cx = Width - inset - chevron / 2f;
        var cy = Height / 2f;
        using var arrow = new Pen(Enabled ? Kit.Rim : Kit.Off, Math.Max(1.5f, chevron / 5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(arrow, new[] { new PointF(cx - chevron / 2f, cy - chevron / 4f), new PointF(cx, cy + chevron / 4f), new PointF(cx + chevron / 2f, cy - chevron / 4f) });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _menu?.Dispose();
        base.Dispose(disposing);
    }
}
