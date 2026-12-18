using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitButton : Button
{
    const int GlyphGap = 6;

    bool _hover;
    bool _pressed;
    KitGlyph? _glyph;
    Color? _glyphColour;

    public KitButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Padding = new Padding(10, 3, 10, 3);
        Cursor = Cursors.Hand;
        ApplyKit();
        Kit.Follow(this, ApplyKit);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public KitGlyph? Glyph
    {
        get => _glyph;
        set
        {
            _glyph = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color? GlyphColour
    {
        get => _glyphColour;
        set
        {
            _glyphColour = value;
            Invalidate();
        }
    }

    int GlyphSpan => _glyph is null ? 0 : GlyphSize + LogicalToDeviceUnits(GlyphGap);

    int GlyphSize => (int)Math.Round(Font.Height * 0.9f);

    void ApplyKit()
    {
        Font = Kit.Bold(Kit.BodySize, this);
        Invalidate();
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        ApplyKit();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = Kit.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        var height = text.Height + Padding.Vertical + 6;
        if (Text.Length == 0 && _glyph is not null)
            return new Size(height * 3 / 2, height);
        return new Size(Math.Max(text.Width + GlyphSpan + Padding.Horizontal + height / 2, height * 2), height);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space)
        {
            _pressed = false;
            Invalidate();
        }
        base.OnKeyUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    void PaintBehind(PaintEventArgs e)
    {
        if (BackColor.A == 255)
        {
            e.Graphics.Clear(BackColor);
            return;
        }
        if (Parent is not { } parent)
        {
            e.Graphics.Clear(Kit.Body);
            return;
        }
        e.Graphics.Clear(KitButton.Background(parent));
        var state = e.Graphics.Save();
        e.Graphics.TranslateTransform(-Left, -Top);
        var behind = new PaintEventArgs(e.Graphics, Bounds);
        InvokePaintBackground(parent, behind);
        InvokePaint(parent, behind);
        e.Graphics.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintBehind(e);
        if (_glyph is not { } glyph)
        {
            PaintPill(e.Graphics, ClientRectangle, Text, Font, Enabled, Focused && ShowFocusCues && Enabled, _hover, _pressed);
            return;
        }
        PaintPill(e.Graphics, ClientRectangle, "", Font, Enabled, Focused && ShowFocusCues && Enabled, _hover, _pressed);
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var text = Kit.MeasureText(Text, Font, Size.Empty, flags);
        var size = GlyphSize;
        var left = Text.Length == 0 ? (Width - size) / 2f : (Width - (size + LogicalToDeviceUnits(GlyphGap) + text.Width)) / 2f;
        KitGlyphs.Paint(e.Graphics, glyph, new RectangleF(left, (Height - size) / 2f, size, size), Enabled ? _glyphColour ?? Kit.Text : Kit.Off);
        var textLeft = (int)Math.Round(left + size + LogicalToDeviceUnits(GlyphGap));
        Kit.DrawText(e.Graphics, Text, Font, new Rectangle(textLeft, 0, Width - textLeft, Height), Enabled ? Kit.Text : Kit.Off, flags | TextFormatFlags.VerticalCenter);
    }

    public static void PaintPill(Graphics g, Rectangle area, string text, Font font, bool enabled, bool focused, bool hover, bool pressed)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rim = focused ? 2.5f : 1.5f;
        var bounds = new RectangleF(area.Left + rim / 2 + 0.5f, area.Top + rim / 2 + 0.5f, area.Width - rim - 1.5f, area.Height - rim - 1.5f);
        using (var path = Kit.Pill(bounds))
        {
            if (enabled)
                using (var brush = new SolidBrush(pressed ? Kit.Tab : hover ? Kit.HeaderBottom : Kit.Button))
                    g.FillPath(brush, path);
            using var pen = new Pen(enabled ? Kit.Rim : Kit.OffRim, rim);
            g.DrawPath(pen, path);
        }
        g.SmoothingMode = smoothing;
        Kit.DrawText(g, text, font, area, enabled ? Kit.Text : Kit.Off,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    internal static Color Background(Control? parent)
    {
        for (var c = parent; c is not null; c = c.Parent)
            if (c.BackColor.A == 255)
                return c.BackColor;
        return Kit.Body;
    }
}
