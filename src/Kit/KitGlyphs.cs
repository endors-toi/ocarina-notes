using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public static class KitGlyphs
{
    public static readonly Color RecordRed = Color.FromArgb(0xE5, 0x3B, 0x2C);

    public static void Paint(Graphics g, KitGlyph glyph, RectangleF box, Color colour, bool filled = false)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var u = box.Width / 18f;
        using var pen = new Pen(colour, Math.Max(1.4f, 1.6f * u)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(colour);
        PointF P(float x, float y) => new(box.X + x * u, box.Y + y * u);
        switch (glyph)
        {
            case KitGlyph.Pencil:
            {
                var body = new[] { P(3, 15), P(3.4f, 11.6f), P(12.6f, 2.4f), P(15.6f, 5.4f), P(6.4f, 14.6f) };
                g.DrawPolygon(pen, body);
                g.DrawLine(pen, P(10.8f, 4.2f), P(13.8f, 7.2f));
                g.DrawLine(pen, P(3.4f, 11.6f), P(6.4f, 14.6f));
                break;
            }
            case KitGlyph.Close:
                g.DrawLine(pen, P(4, 4), P(14, 14));
                g.DrawLine(pen, P(14, 4), P(4, 14));
                break;
            case KitGlyph.Pin:
            {
                var head = new[] { P(6, 2.5f), P(12, 2.5f), P(11, 4), P(11, 8.5f), P(13.5f, 11), P(4.5f, 11), P(7, 8.5f), P(7, 4) };
                if (filled)
                    g.FillPolygon(brush, head);
                g.DrawPolygon(pen, head);
                g.DrawLine(pen, P(9, 11), P(9, 16));
                break;
            }
            case KitGlyph.PopOut:
                g.DrawLines(pen, new[] { P(8, 3.5f), P(3.5f, 3.5f), P(3.5f, 14.5f), P(14.5f, 14.5f), P(14.5f, 10) });
                g.DrawLine(pen, P(8.5f, 9.5f), P(15, 3));
                g.DrawLines(pen, new[] { P(10.5f, 3), P(15, 3), P(15, 7.5f) });
                break;
            case KitGlyph.PopIn:
                g.DrawLines(pen, new[] { P(8, 3.5f), P(3.5f, 3.5f), P(3.5f, 14.5f), P(14.5f, 14.5f), P(14.5f, 10) });
                g.DrawLine(pen, P(15, 3), P(8.5f, 9.5f));
                g.DrawLines(pen, new[] { P(8.5f, 5), P(8.5f, 9.5f), P(13, 9.5f) });
                break;
            case KitGlyph.Save:
                g.DrawLine(pen, P(9, 2.5f), P(9, 11));
                g.DrawLines(pen, new[] { P(5, 7.5f), P(9, 11.5f), P(13, 7.5f) });
                g.DrawLines(pen, new[] { P(3, 11.5f), P(3, 15), P(15, 15), P(15, 11.5f) });
                break;
            case KitGlyph.Import:
                g.DrawLines(pen, new[] { P(9.5f, 3), P(15, 3), P(15, 15), P(9.5f, 15) });
                g.DrawLine(pen, P(2.5f, 9), P(11, 9));
                g.DrawLines(pen, new[] { P(7.5f, 5.5f), P(11, 9), P(7.5f, 12.5f) });
                break;
            case KitGlyph.Plus:
                g.DrawLine(pen, P(9, 3.5f), P(9, 14.5f));
                g.DrawLine(pen, P(3.5f, 9), P(14.5f, 9));
                break;
            case KitGlyph.Copy:
                using (var back = Kit.Rounded(new RectangleF(P(6.5f, 6.5f), new SizeF(9 * u, 9 * u)), 1.5f * u))
                    g.DrawPath(pen, back);
                g.DrawLines(pen, new[] { P(11.5f, 4), P(11.5f, 2.5f), P(2.5f, 2.5f), P(2.5f, 11.5f), P(4, 11.5f) });
                break;
            case KitGlyph.Previous:
                g.DrawLines(pen, new[] { P(11.5f, 3.5f), P(6, 9), P(11.5f, 14.5f) });
                break;
            case KitGlyph.Next:
                g.DrawLines(pen, new[] { P(6.5f, 3.5f), P(12, 9), P(6.5f, 14.5f) });
                break;
            case KitGlyph.Trash:
                g.DrawLine(pen, P(3, 4.5f), P(15, 4.5f));
                g.DrawLines(pen, new[] { P(7, 4.5f), P(7, 2.5f), P(11, 2.5f), P(11, 4.5f) });
                g.DrawLines(pen, new[] { P(4.5f, 4.5f), P(5.5f, 15.5f), P(12.5f, 15.5f), P(13.5f, 4.5f) });
                g.DrawLine(pen, P(7.5f, 7.5f), P(7.5f, 13));
                g.DrawLine(pen, P(10.5f, 7.5f), P(10.5f, 13));
                break;
            case KitGlyph.Reset:
            {
                var radius = 6f * u;
                var centre = P(9, 9.5f);
                g.DrawArc(pen, centre.X - radius, centre.Y - radius, radius * 2, radius * 2, 8, 296);
                g.FillPolygon(brush, new[] { P(10.6f, 7.6f), P(15.8f, 7.6f), P(15.8f, 2.4f) });
                break;
            }
            case KitGlyph.Done:
                g.DrawLines(pen, new[] { P(3.5f, 9.5f), P(7.5f, 13.5f), P(14.5f, 4.5f) });
                break;
            case KitGlyph.Record:
                g.FillEllipse(brush, box.X + 3.5f * u, box.Y + 3.5f * u, 11 * u, 11 * u);
                break;
            case KitGlyph.Sun:
                g.FillEllipse(brush, box.X + 5.5f * u, box.Y + 5.5f * u, 7 * u, 7 * u);
                for (var i = 0; i < 8; i++)
                {
                    var angle = i * MathF.PI / 4;
                    var (sin, cos) = MathF.SinCos(angle);
                    g.DrawLine(pen, P(9 + cos * 5.6f, 9 + sin * 5.6f), P(9 + cos * 7.8f, 9 + sin * 7.8f));
                }
                break;
            case KitGlyph.Stop:
                using (var square = Kit.Rounded(new RectangleF(P(4, 4), new SizeF(10 * u, 10 * u)), 1.6f * u))
                    g.FillPath(brush, square);
                break;
            case KitGlyph.Recording:
                g.DrawEllipse(pen, box.X + 1.5f * u, box.Y + 1.5f * u, 15 * u, 15 * u);
                g.FillEllipse(brush, box.X + 5 * u, box.Y + 5 * u, 8 * u, 8 * u);
                break;
            case KitGlyph.Clear:
                g.DrawPolygon(pen, new[] { P(2.5f, 11.5f), P(9.5f, 4.5f), P(15.5f, 10.5f), P(10.5f, 15.5f), P(6.5f, 15.5f) });
                g.DrawLine(pen, P(6, 8), P(12, 14));
                g.DrawLine(pen, P(10.5f, 15.5f), P(16, 15.5f));
                break;
            case KitGlyph.Play:
            {
                var play = new[] { P(5, 3), P(15, 9), P(5, 15) };
                g.FillPolygon(brush, play);
                g.DrawPolygon(pen, play);
                break;
            }
            case KitGlyph.Pause:
                using (var left = Kit.Rounded(new RectangleF(P(4, 3), new SizeF(3.6f * u, 12 * u)), 1f * u))
                    g.FillPath(brush, left);
                using (var right = Kit.Rounded(new RectangleF(P(10.4f, 3), new SizeF(3.6f * u, 12 * u)), 1f * u))
                    g.FillPath(brush, right);
                break;
            case KitGlyph.Rewind:
            {
                var near = new[] { P(9, 4), P(2.5f, 9), P(9, 14) };
                var far = new[] { P(16, 4), P(9.5f, 9), P(16, 14) };
                g.FillPolygon(brush, near);
                g.DrawPolygon(pen, near);
                g.FillPolygon(brush, far);
                g.DrawPolygon(pen, far);
                break;
            }
            case KitGlyph.FastForward:
            {
                var near = new[] { P(2, 4), P(8.5f, 9), P(2, 14) };
                var far = new[] { P(9, 4), P(15.5f, 9), P(9, 14) };
                g.FillPolygon(brush, near);
                g.DrawPolygon(pen, near);
                g.FillPolygon(brush, far);
                g.DrawPolygon(pen, far);
                break;
            }
            case KitGlyph.Chart:
                g.DrawLines(pen, new[] { P(3, 2.5f), P(3, 15), P(15.5f, 15) });
                g.DrawLine(pen, P(6.5f, 12.5f), P(6.5f, 9.5f));
                g.DrawLine(pen, P(9.5f, 12.5f), P(9.5f, 6f));
                g.DrawLine(pen, P(12.5f, 12.5f), P(12.5f, 8f));
                break;
            case KitGlyph.Target:
                g.DrawEllipse(pen, box.X + 2.5f * u, box.Y + 2.5f * u, 13 * u, 13 * u);
                g.DrawEllipse(pen, box.X + 6f * u, box.Y + 6f * u, 6 * u, 6 * u);
                g.FillEllipse(brush, box.X + 8f * u, box.Y + 8f * u, 2 * u, 2 * u);
                break;
            case KitGlyph.Eyedropper:
            {
                var body = new[] { P(2.5f, 15.5f), P(6.2f, 10.2f), P(5.4f, 9.4f), P(10.4f, 4.4f), P(13.6f, 7.6f), P(8.6f, 12.6f), P(7.8f, 11.8f) };
                g.DrawPolygon(pen, body);
                g.DrawLine(pen, P(5.4f, 9.4f), P(8.6f, 12.6f));
                g.DrawLine(pen, P(9.4f, 5.4f), P(12.6f, 8.6f));
                break;
            }
        }
        g.Restore(state);
    }
}
