namespace OcarinaNotes;

public abstract class KitHover : Control
{
    protected bool Hover { get; set; }

    protected override void OnMouseEnter(EventArgs e)
    {
        Hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        Hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }
}
