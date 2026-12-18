namespace OcarinaNotes;

public sealed class KitPathField : Control
{
    const int Inset = 8;

    public KitPathField(string text)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Text = text;
        Font = Kit.Regular(Kit.BodySize, this);
        Height = Wanted;
        Kit.Follow(this, () =>
        {
            Font = Kit.Regular(Kit.BodySize, this);
            Height = Wanted;
            Invalidate();
        });
    }

    int Wanted => Kit.MeasureText("Ag", Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Height + LogicalToDeviceUnits(12);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var fill = new SolidBrush(Kit.Body))
            g.FillRectangle(fill, ClientRectangle);
        using (var pen = new Pen(Kit.Frame))
            g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        var inset = LogicalToDeviceUnits(Inset);
        Kit.DrawText(g, Text, Font, new Rectangle(inset, 0, Math.Max(0, Width - inset * 2), Height), Kit.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.PathEllipsis);
    }
}
