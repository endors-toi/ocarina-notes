using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public enum KitGlyph
{
    Pencil,
    Close,
    Pin,
    PopOut,
    PopIn,
    Save,
    Copy,
    Previous,
    Next,
    Trash,
    Reset,
    Done,
    Record,
    Stop,
    Recording,
    Clear,
    Play,
    Pause,
    Rewind,
    FastForward,
    Sun,
    Import,
    Plus,
    Chart,
    Target,
    Eyedropper
}

public sealed class KitIconButton : KitHover
{
    const int GlyphSize = 18;
    const int Pad = 4;
    const int LabelGap = 6;

    readonly int _glyphSize;
    KitGlyph _glyph;

    public KitIconButton(KitGlyph glyph, string name, string? label = null, int glyphSize = GlyphSize)
    {
        _glyph = glyph;
        _glyphSize = glyphSize;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = label ?? name;
        Text = label ?? "";
        Fit();
        Kit.Follow(this, () =>
        {
            Fit();
            Invalidate();
        });
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public KitGlyph Glyph
    {
        get => _glyph;
        set
        {
            if (_glyph == value)
                return;
            _glyph = value;
            Invalidate();
        }
    }

    int S(int value) => LogicalToDeviceUnits(value);

    Font LabelFont => Kit.Bold(Kit.BodySize, this);

    void Fit()
    {
        var side = S(_glyphSize) + S(Pad) * 2;
        var label = Text.Length == 0 ? 0 : S(LabelGap) + Kit.MeasureText(Text, LabelFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + S(Pad);
        Size = new Size(side + label, Math.Max(side, LabelFont.Height + S(Pad)));
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Fit();
        Invalidate();
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        Fit();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && CanFocus)
            Focus();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            e.Handled = true;
            OnClick(EventArgs.Empty);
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

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (BackColor.A == 255)
        {
            using var fill = new SolidBrush(BackColor);
            e.Graphics.FillRectangle(fill, ClientRectangle);
            return;
        }
        base.OnPaintBackground(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var colour = !Enabled ? Kit.Off : Hover ? Kit.Gold : Kit.Rim;
        var side = S(_glyphSize) + S(Pad) * 2;
        var glyph = new Rectangle(S(Pad), (Height - S(_glyphSize)) / 2, S(_glyphSize), S(_glyphSize));
        KitGlyphs.Paint(g, _glyph, glyph, colour, false);
        if (Text.Length > 0)
            Kit.DrawText(g, Text, LabelFont, new Rectangle(side - S(Pad) + S(LabelGap), 0, Width - side - S(LabelGap) + S(Pad), Height), colour,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues)
            using (var ring = new Pen(Kit.Rim) { DashStyle = DashStyle.Dot })
                g.DrawRectangle(ring, 0, 0, Width - 1, Height - 1);
    }
}
