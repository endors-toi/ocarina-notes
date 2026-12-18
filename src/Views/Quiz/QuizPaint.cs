using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public static class QuizPaint
{
    public static readonly Color Ember = Color.FromArgb(0xF0, 0x8A, 0x3C);
    public static readonly Color Late = Color.FromArgb(0xE8, 0x50, 0x50);

    public static void Faded(Graphics g, Bitmap bitmap, Rectangle place)
    {
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(new[]
        {
            new[] { 0.3f, 0.3f, 0.3f, 0, 0 },
            new[] { 0.59f, 0.59f, 0.59f, 0, 0 },
            new[] { 0.11f, 0.11f, 0.11f, 0, 0 },
            new[] { 0f, 0, 0, 0.45f, 0 },
            new[] { 0f, 0, 0, 0, 1 }
        }));
        g.DrawImage(bitmap, place, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, attributes);
    }

    public static int Tier(int streak) => streak switch { < 3 => 0, < 5 => 1, < 10 => 2, < 15 => 3, < 20 => 4, < 30 => 5, _ => 6 };

    public static string TierWord(int streak) => Tier(streak) switch
    {
        0 => "Streak",
        1 => "Heating up!",
        2 => "On fire!",
        3 => "Unstoppable!",
        4 => "Blazing!",
        5 => "Legendary!",
        _ => "Hero of Time!"
    };

    public static Color Heat(int streak) => Tier(streak) switch { 0 => Kit.Text, 1 or 2 => Kit.Gold, _ => Ember };

    public static void PaintFlame(Graphics g, RectangleF r, int tier)
    {
        using (var outer = Flame(r))
        using (var fill = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Kit.Gold, tier >= 3 ? Late : Ember, LinearGradientMode.Vertical))
            g.FillPath(fill, outer);
        var inner = new RectangleF(r.X + r.Width * 0.28f, r.Y + r.Height * 0.42f, r.Width * 0.44f, r.Height * 0.54f);
        using (var core = Flame(inner))
        using (var fill = new SolidBrush(Color.FromArgb(220, 0xFF, 0xF1, 0xB8)))
            g.FillPath(fill, core);
    }

    public static GraphicsPath Flame(RectangleF r)
    {
        var cx = r.X + r.Width / 2;
        var shoulder = r.Y + r.Height * 0.65f;
        var path = new GraphicsPath();
        path.AddBezier(cx, r.Y, cx + r.Width * 0.1f, r.Y + r.Height * 0.25f, r.Right, r.Y + r.Height * 0.4f, r.Right, shoulder);
        path.AddBezier(r.Right, shoulder, r.Right, r.Bottom + r.Height * 0.07f, r.X, r.Bottom + r.Height * 0.07f, r.X, shoulder);
        path.AddBezier(r.X, shoulder, r.X, r.Y + r.Height * 0.42f, cx - r.Width * 0.25f, r.Y + r.Height * 0.35f, cx, r.Y);
        path.CloseFigure();
        return path;
    }

    public static double Since(DateTime at) => (DateTime.UtcNow - at).TotalMilliseconds;

    public static float Ease(double t) => (float)(1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3));

    public static void Veil(Graphics g, Rectangle r, float shown, Color colour)
    {
        if (shown >= 1)
            return;
        using var brush = new SolidBrush(Color.FromArgb((int)(255 * (1 - shown)), colour));
        g.FillRectangle(brush, r);
    }

    public static void Check(Graphics g, Rectangle r, Color colour, int width)
    {
        using var pen = new Pen(colour, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.12f, r.Y + r.Height * 0.55f),
            new PointF(r.X + r.Width * 0.4f, r.Y + r.Height * 0.82f),
            new PointF(r.X + r.Width * 0.9f, r.Y + r.Height * 0.2f)
        });
    }

    public static void Cross(Graphics g, Rectangle r, Color colour, int width)
    {
        using var pen = new Pen(colour, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, r.Left + r.Width * 0.15f, r.Top + r.Height * 0.15f, r.Right - r.Width * 0.15f, r.Bottom - r.Height * 0.15f);
        g.DrawLine(pen, r.Right - r.Width * 0.15f, r.Top + r.Height * 0.15f, r.Left + r.Width * 0.15f, r.Bottom - r.Height * 0.15f);
    }
}
