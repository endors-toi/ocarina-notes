namespace OcarinaNotes;

public sealed class KitStripRenderer : ToolStripProfessionalRenderer
{
    readonly Control? _owner;

    public KitStripRenderer(Control? owner = null)
    {
        _owner = owner;
        RoundedEdges = false;
    }

    public static void Style(ToolStrip strip, Control? owner = null)
    {
        strip.Renderer = new KitStripRenderer(owner ?? strip);
        strip.Font = Kit.Regular(Kit.BodySize, owner ?? strip);
        strip.BackColor = strip is StatusStrip ? Kit.Strip : Kit.Raised;
        strip.ForeColor = strip is StatusStrip ? Kit.Muted : Kit.Text;
        Kit.Follow(strip, () =>
        {
            strip.Font = Kit.Regular(Kit.BodySize, owner ?? strip);
            strip.Invalidate();
        });
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var fill = new SolidBrush(e.ToolStrip is StatusStrip ? Kit.Strip : Kit.Raised);
        e.Graphics.FillRectangle(fill, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Kit.Frame);
        if (e.ToolStrip is StatusStrip)
            e.Graphics.DrawLine(pen, 0, 0, e.ToolStrip.Width, 0);
        else if (e.ToolStrip is ToolStripDropDown)
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var fill = new SolidBrush(Kit.Raised);
        e.Graphics.FillRectangle(fill, e.AffectedBounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled)
            return;
        using var fill = new SolidBrush(Kit.HeaderBottom);
        e.Graphics.FillRectangle(fill, new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.ToolStrip is StatusStrip ? Kit.Muted : e.Item.Enabled ? Kit.Text : Kit.Muted;
        if (!Kit.IsGameFace(e.TextFont))
        {
            base.OnRenderItemText(e);
            return;
        }
        var area = e.TextRectangle;
        if ((e.TextFormat & (TextFormatFlags.HorizontalCenter | TextFormatFlags.Right)) == 0)
            area.Width = Math.Max(area.Width, e.Item.Width - area.X);
        Kit.DrawText(e.Graphics, e.Text, e.TextFont!, area, e.TextColor, e.TextFormat);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Kit.Frame);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 4, y, e.Item.Width - 4, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        var side = Math.Min(r.Width, r.Height) + 2;
        var box = new RectangleF(r.Left + (r.Width - side) / 2f, r.Top + (r.Height - side) / 2f, side, side);
        Kit.PaintCheck(e.Graphics, box);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Kit.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is not StatusStrip strip || !strip.SizingGrip)
            return;
        var grip = strip.SizeGripBounds;
        using var dot = new SolidBrush(Kit.Frame);
        for (var i = 0; i < 3; i++)
            for (var j = 0; i + j < 3; j++)
                e.Graphics.FillRectangle(dot, grip.Right - 5 - i * 4, grip.Bottom - 5 - j * 4, 2, 2);
    }
}
