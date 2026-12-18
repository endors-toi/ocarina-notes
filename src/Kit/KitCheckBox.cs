using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitCheckBox : CheckBox
{
    const int Gap = 6;

    public KitCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        ForeColor = Kit.Text;
        Cursor = Cursors.Hand;
        Kit.Follow(this, () =>
        {
            if (AutoSize)
                Size = GetPreferredSize(Size.Empty);
            Invalidate();
        });
    }

    int Box => Math.Max(10, Font.Height - 2);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = Kit.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        return new Size(Box + Gap + text.Width + Padding.Horizontal + 2, Math.Max(Box, text.Height) + Padding.Vertical + 2);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    void PaintBehind(PaintEventArgs e)
    {
        if (BackColor.A == 255 || Parent is not { } parent)
        {
            e.Graphics.Clear(KitButton.Background(Parent));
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
        var g = e.Graphics;
        PaintBehind(e);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var box = Box;
        var area = new Rectangle(Padding.Left, Padding.Top, ClientSize.Width - Padding.Horizontal, ClientSize.Height - Padding.Vertical);
        var top = area.Top + (area.Height - box) / 2f;
        var focused = Focused && ShowFocusCues;
        var rim = focused ? 2.5f : 1.5f;
        var bounds = new RectangleF(area.Left + rim / 2 + 0.5f, top + rim / 2, box - rim - 0.5f, box - rim);
        using (var path = Kit.Rounded(bounds, 3))
        {
            if (Enabled)
                using (var fill = new SolidBrush(Kit.Button))
                    g.FillPath(fill, path);
            using var pen = new Pen(Enabled ? Kit.Rim : Kit.OffRim, rim);
            g.DrawPath(pen, path);
        }
        if (Checked)
            Kit.PaintCheck(g, bounds, Enabled ? null : Kit.Off);
        var textArea = new Rectangle(area.Left + box + Gap, area.Top, Math.Max(0, area.Width - box - Gap), area.Height);
        Kit.DrawText(g, Text, Font, textArea, Enabled ? ForeColor : Kit.Off,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}
