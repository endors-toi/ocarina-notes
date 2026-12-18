using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class SheetArt : IDisposable
{
    public const string ParchmentName = "OcarinaBgLarge_01";
    public const string StaffName = "OcarinaGlowScore_00";
    public const string GlowName = "OcarinaGlowScore_01";
    public const string MissName = "OcarinaBgMiss_00";
    public const string DiscShadowName = "OcarinaButtonSh_00";
    public const string KeyShadowName = "OcarinaButtonLRSh_00";
    public const string BurstName = "OcarinaSuccessEff_00";
    public const string FailureName = "OcarinaFailureEff_00";
    public static readonly Color DiscColour = Color.FromArgb(0x46, 0x34, 0x2C);
    public static readonly Color LitColour = Color.FromArgb(0x8E, 0x63, 0x3C);
    public static readonly Color LetterColour = Color.FromArgb(0xFF, 0xFF, 0xFF);
    public static readonly Color StaffColour = Color.FromArgb(140, 0x4B, 0x37, 0x2D);
    public static readonly Color GlowColour = Color.FromArgb(0xFF, 0xF4, 0xC8);
    public static readonly Color MissColour = Color.FromArgb(0xC0, 0x13, 0x0B);
    public static readonly Color BurstColour = Color.FromArgb(0xFF, 0xE9, 0x9A);
    public static readonly Color FailureColour = Color.FromArgb(0x5A, 0x0C, 0x06);
    public static readonly Color ShadowColour = Color.FromArgb(150, 0x20, 0x14, 0x0E);
    const int Cached = 4;

    readonly object _lock = new();
    readonly List<(Size Size, Bitmap Bitmap)> _bases = new();
    bool _disposed;

    SheetArt()
    {
    }

    public Bitmap? Parchment { get; private set; }
    public Bitmap? Staff { get; private set; }
    public Bitmap? Glow { get; private set; }
    public Bitmap? Miss { get; private set; }
    public Bitmap? DiscShadow { get; private set; }
    public Bitmap? KeyShadow { get; private set; }
    public Bitmap? Burst { get; private set; }
    public Bitmap? Failure { get; private set; }
    public Dictionary<OcarinaNote, Bitmap> Discs { get; } = new();
    public Dictionary<OcarinaNote, Bitmap> LitDiscs { get; } = new();

    public int Count => new[] { Parchment, Staff, Glow, Miss, DiscShadow, KeyShadow, Burst, Failure }.Count(b => b is not null) + Discs.Count;

    public static int Total => 8 + NoteTable.All.Length;

    public static IEnumerable<string> Names =>
        new[] { ParchmentName, StaffName, GlowName, MissName, DiscShadowName, KeyShadowName, BurstName, FailureName }.Concat(NoteTable.All.Select(ButtonName));

    static string ButtonName(OcarinaNote note) => $"OcarinaButton{NoteTable.Letter(note)}_00";

    public static SheetArt Build(PackTextures pack, Action<string, Exception> failed)
    {
        var art = new SheetArt();
        BntxTexture? Find(string name)
        {
            try
            {
                return pack.Find(name);
            }
            catch (Exception e)
            {
                failed(name, e);
                return null;
            }
        }
        Bitmap? Mask(string name, Color colour)
        {
            if (Find(name) is not { } texture)
                return null;
            try
            {
                return Tint(Bntx.DecodeMask(texture), texture.Width, texture.Height, colour);
            }
            catch (Exception e)
            {
                failed(name, e);
                return null;
            }
        }
        if (Find(ParchmentName) is { } parchment)
        {
            try
            {
                art.Parchment = KitArt.ToBitmap(Bgra(Bntx.Decode(parchment).Rgba), parchment.Width, parchment.Height);
            }
            catch (Exception e)
            {
                failed(ParchmentName, e);
            }
        }
        art.Staff = Mask(StaffName, StaffColour);
        art.Glow = Mask(GlowName, GlowColour);
        art.Miss = Mask(MissName, MissColour);
        art.DiscShadow = Mask(DiscShadowName, ShadowColour);
        art.KeyShadow = Mask(KeyShadowName, ShadowColour);
        art.Burst = Mask(BurstName, BurstColour);
        art.Failure = Mask(FailureName, FailureColour);
        foreach (var note in NoteTable.All)
        {
            var name = ButtonName(note);
            if (Find(name) is not { } button)
                continue;
            try
            {
                var rgba = Bntx.Decode(button).Rgba;
                art.Discs[note] = KitArt.ToBitmap(Swapped(rgba, DiscColour), button.Width, button.Height);
                art.LitDiscs[note] = KitArt.ToBitmap(Swapped(rgba, LitColour), button.Width, button.Height);
            }
            catch (Exception e)
            {
                failed(name, e);
            }
        }
        return art;
    }

    public Bitmap? Base(Size size)
    {
        if (Parchment is null && Staff is null)
            return null;
        if (size.Width <= 0 || size.Height <= 0)
            return null;
        lock (_lock)
        {
            if (_disposed)
                return null;
            var known = _bases.FindIndex(b => b.Size == size);
            if (known >= 0)
            {
                var hit = _bases[known];
                _bases.RemoveAt(known);
                _bases.Add(hit);
                return hit.Bitmap;
            }
            var bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var whole = new Rectangle(Point.Empty, size);
                if (Parchment is not null)
                    g.DrawImage(Parchment, whole);
                else
                    SheetPainter.PlainPaper(g, whole);
                var scale = size.Width / (float)SheetPainter.Width;
                var clip = SheetPainter.StaffClip;
                g.SetClip(new RectangleF((clip.X + SheetPainter.Width / 2f) * scale, (clip.Y + SheetPainter.Height / 2f) * scale, clip.Width * scale, clip.Height * scale));
                if (Staff is not null)
                    g.DrawImage(Staff, whole);
                else
                    SheetPainter.PlainStaff(g, whole);
            }
            _bases.Add((size, bitmap));
            while (_bases.Count > Cached)
            {
                _bases[0].Bitmap.Dispose();
                _bases.RemoveAt(0);
            }
            return bitmap;
        }
    }

    static byte[] Bgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        return bgra;
    }

    static byte[] Swapped(byte[] rgba, Color disc)
    {
        var bgra = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            var v = (rgba[i] + rgba[i + 1] + rgba[i + 2]) / (3f * 255f);
            bgra[i] = (byte)Math.Round(LetterColour.B + (disc.B - LetterColour.B) * v);
            bgra[i + 1] = (byte)Math.Round(LetterColour.G + (disc.G - LetterColour.G) * v);
            bgra[i + 2] = (byte)Math.Round(LetterColour.R + (disc.R - LetterColour.R) * v);
            bgra[i + 3] = rgba[i + 3];
        }
        return bgra;
    }

    static Bitmap Tint(byte[] mask, int width, int height, Color colour)
    {
        var bgra = new byte[mask.Length * 4];
        for (var i = 0; i < mask.Length; i++)
        {
            bgra[i * 4] = colour.B;
            bgra[i * 4 + 1] = colour.G;
            bgra[i * 4 + 2] = colour.R;
            bgra[i * 4 + 3] = (byte)(mask[i] * colour.A / 255);
        }
        return KitArt.ToBitmap(bgra, width, height);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var (_, bitmap) in _bases)
                bitmap.Dispose();
            _bases.Clear();
        }
        foreach (var bitmap in new[] { Parchment, Staff, Glow, Miss, DiscShadow, KeyShadow, Burst, Failure })
            bitmap?.Dispose();
        foreach (var bitmap in Discs.Values.Concat(LitDiscs.Values))
            bitmap.Dispose();
    }
}
