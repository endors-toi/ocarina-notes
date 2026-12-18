using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public static class QuizPictures
{
    const int Opaque = 40;

    public static bool Slow(QuizArt art) => art.Kind is QuizArtKind.Map or QuizArtKind.Photo;

    public static StudioStamp? Stamp(QuizArt art, StudioAssets? studio) => studio is null ? null : art.Kind switch
    {
        QuizArtKind.Icon => studio.Stamp(StudioArt.ItemFamily, art.Key) ?? studio.Stamp(StudioArt.MapIconFamily, art.Key),
        QuizArtKind.Song => studio.Stamp(StudioArt.SongFamily, art.Key),
        QuizArtKind.Boss => studio.Bosses.GetValueOrDefault(art.Key),
        _ => null
    };

    public static string? MapTexture(QuizArt art, MapCatalogData? maps)
    {
        if (maps?.Areas.FirstOrDefault(a => a.Label == art.Key && !a.ListOnly) is not { } area)
            return null;
        if (area.IsDungeon)
            return art.Floor is { } token ? area.Floor(token)?.Texture : null;
        return art.Floor is null && area.Ages.Count > 0 ? area.Ages[area.Ages.Keys.Min()] : null;
    }

    public static bool Available(QuizArt art, StudioAssets? studio, MapCatalogData? maps, Uploads uploads) => art.Kind switch
    {
        QuizArtKind.Map => MapTexture(art, maps) is not null,
        QuizArtKind.Photo => uploads.Find(art.Key) is { } upload && File.Exists(upload.File),
        _ => Stamp(art, studio) is not null
    };

    public static Bitmap? Load(QuizArt art, StudioAssets? studio, MapCatalog maps, Uploads uploads, Size box)
    {
        try
        {
            switch (art.Kind)
            {
                case QuizArtKind.Map:
                {
                    var data = maps.Current;
                    if (MapTexture(art, data) is not { } name || data!.Areas.FirstOrDefault(a => a.Label == art.Key) is not { } area)
                        return null;
                    using var cropped = Crop(maps.ReadTexture(area.Folder, name, false));
                    return cropped is null ? null : Shown(cropped, art, box);
                }
                case QuizArtKind.Photo:
                {
                    if (uploads.Find(art.Key) is not { } upload)
                        return null;
                    using var stream = new MemoryStream(File.ReadAllBytes(upload.File));
                    using var photo = new Bitmap(stream);
                    return Shown(photo, art, box);
                }
                default:
                    return Stamp(art, studio) is { } stamp ? Shown(stamp.Bitmap, art, box) : null;
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static Bitmap? Crop(DecodedTexture texture)
    {
        int left = texture.Width, top = texture.Height, right = -1, bottom = -1;
        for (var y = 0; y < texture.Height; y++)
            for (var x = 0; x < texture.Width; x++)
            {
                if (texture.Rgba[(y * texture.Width + x) * 4 + 3] <= Opaque)
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        if (right < left || bottom < top)
            return null;
        var width = right - left + 1;
        var height = bottom - top + 1;
        var bgra = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var from = ((top + y) * texture.Width + left + x) * 4;
                var to = (y * width + x) * 4;
                bgra[to] = texture.Rgba[from + 2];
                bgra[to + 1] = texture.Rgba[from + 1];
                bgra[to + 2] = texture.Rgba[from];
                bgra[to + 3] = texture.Rgba[from + 3];
            }
        return KitArt.ToBitmap(bgra, width, height);
    }

    static Bitmap Shown(Bitmap source, QuizArt art, Size box)
    {
        if (art.Zoom is <= 0 or >= 1)
            return Fit(source, box);
        using var part = Part(source, art.Zoom, art.Seed);
        return Fit(part, box);
    }

    static Bitmap Part(Bitmap source, double zoom, int seed)
    {
        const int probeSide = 64;
        const int tries = 40;
        var pixels = new byte[probeSide * probeSide * 4];
        using (var probe = new Bitmap(probeSide, probeSide, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(probe))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(source, new Rectangle(0, 0, probeSide, probeSide), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }
            var data = probe.LockBits(new Rectangle(0, 0, probeSide, probeSide), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < probeSide; y++)
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * probeSide * 4, probeSide * 4);
            }
            finally
            {
                probe.UnlockBits(data);
            }
        }
        var w = Math.Max(1, (int)(probeSide * zoom));
        var h = Math.Max(1, (int)(probeSide * zoom));
        var random = new Random(seed);
        var best = ((probeSide - w) / 2, (probeSide - h) / 2);
        var top = double.MinValue;
        for (var i = 0; i < tries; i++)
        {
            var x = random.Next(probeSide - w + 1);
            var y = random.Next(probeSide - h + 1);
            var score = Detail(pixels, probeSide, x, y, w, h);
            if (score > top)
            {
                top = score;
                best = (x, y);
            }
        }
        var sx = source.Width / (double)probeSide;
        var sy = source.Height / (double)probeSide;
        var from = new Rectangle((int)(best.Item1 * sx), (int)(best.Item2 * sy), Math.Max(1, (int)(w * sx)), Math.Max(1, (int)(h * sy)));
        var part = new Bitmap(from.Width, from.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(part))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, from.Width, from.Height), from, GraphicsUnit.Pixel);
        }
        return part;
    }

    static double Detail(byte[] pixels, int side, int x, int y, int w, int h)
    {
        int opaque = 0;
        double sum = 0, squares = 0;
        for (var row = y; row < y + h; row++)
            for (var column = x; column < x + w; column++)
            {
                var at = (row * side + column) * 4;
                if (pixels[at + 3] <= Opaque)
                    continue;
                opaque++;
                var light = 0.114 * pixels[at] + 0.587 * pixels[at + 1] + 0.299 * pixels[at + 2];
                sum += light;
                squares += light * light;
            }
        if (opaque == 0)
            return 0;
        var mean = sum / opaque;
        var spread = Math.Sqrt(Math.Max(0, squares / opaque - mean * mean));
        var filled = opaque / (double)(w * h);
        return filled * filled * (8 + spread);
    }

    static Bitmap Fit(Bitmap source, Size box)
    {
        var scale = Math.Min(box.Width / (double)source.Width, box.Height / (double)source.Height);
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var fitted = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(fitted);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        return fitted;
    }
}
