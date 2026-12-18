namespace OcarinaNotes;

public static class RupeeBox
{
    static readonly (string Stamp, int Value, Color Plain)[] Rupees =
    {
        ("Obj_Rupee_Gold", 200, Color.FromArgb(0xE8, 0xB8, 0x30)),
        ("Obj_Rupee_Purple", 50, Color.FromArgb(0xA0, 0x40, 0xD0)),
        ("Obj_Rupee_Red", 20, Color.FromArgb(0xD0, 0x30, 0x30)),
        ("Obj_Rupee_Blue", 5, Color.FromArgb(0x30, 0x70, 0xE0)),
        ("Obj_Rupee_Green", 1, Color.FromArgb(0x30, 0xB0, 0x40))
    };

    public static void Coin(Graphics g, long amount, RectangleF box, StudioAssets? art)
    {
        var coin = Array.FindIndex(Rupees, r => amount >= r.Value);
        if (coin < 0)
            coin = Rupees.Length - 1;
        var state = g.Save();
        g.TranslateTransform(box.X + box.Width / 2, box.Y + box.Height / 2);
        Flat(g, coin, box.Height, art);
        g.Restore(state);
    }

    static void Flat(Graphics g, int coin, float length, StudioAssets? art)
    {
        var bitmap = art?.Stamp(StudioArt.RupeeFamily, Rupees[coin].Stamp)?.Bitmap;
        if (bitmap is not null)
        {
            var width = length * bitmap.Width / bitmap.Height;
            g.DrawImage(bitmap, new RectangleF(-width / 2, -length / 2, width, length));
            return;
        }
        var half = length * 0.3f;
        using var fill = new SolidBrush(Rupees[coin].Plain);
        g.FillPolygon(fill, new[]
        {
            new PointF(0, -length / 2), new PointF(half, -length / 4), new PointF(half, length / 4),
            new PointF(0, length / 2), new PointF(-half, length / 4), new PointF(-half, -length / 4)
        });
    }
}
