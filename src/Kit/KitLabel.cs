using System.Drawing.Text;

namespace OcarinaNotes;

public class KitLabel : Label
{
    public KitLabel() => UseCompatibleTextRendering = true;

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Kit.IsGameFace(Font))
            e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
        base.OnPaint(e);
    }
}
