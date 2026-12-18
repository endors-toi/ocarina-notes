using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class StudioMedal
{
    public const int Size = 256;
    const int Lobes = 12;
    const int Steps = Lobes * 8;
    const float Radius = 0.47f;
    const float Notch = 0.035f;
    const float InnerShare = 0.88f;
    const float IconBox = 0.46f;
    const float IconCentre = 0.40f;
    const float NumberShare = 0.20f;
    const float NumberCentre = 0.765f;
    const float LoneNumberShare = 0.34f;
    const float Grain = 0.16f;
    const float Faintest = 0.28f;
    const string NumberFallback = "Georgia";
    const string AmiiboCounter = "virtual_amiibo_used_total";

    static readonly Color Face = Color.FromArgb(0xE2, 0xBA, 0x5C);
    static readonly Color Shine = Color.FromArgb(0xF2, 0xD3, 0x80);
    static readonly Color Edge = Color.FromArgb(0xB0, 0x86, 0x32);
    static readonly Color Ink = Color.FromArgb(0x5C, 0x3E, 0x18);

    static readonly Dictionary<string, (string Family, string Name)> Icons = new(StringComparer.Ordinal)
    {
        ["defeat_total"] = (StudioArt.ItemFamily, "Armor_Child_Mask_Skull"),
        ["death_times"] = (StudioArt.MapIconFamily, "MapIconBoss_01"),
        ["grass_cut_count_total"] = (StudioArt.ItemFamily, "Weapon_Sword_Kokiri"),
        ["npc_talked_count"] = (StudioArt.ItemFamily, "Armor_Child_Mask_Gerudo"),
        ["gossip_stone_access_total"] = (StudioArt.ItemFamily, "Armor_Child_Mask_Truth"),
        ["pots_broken_total"] = (StudioArt.MapIconFamily, "MapIconShopMedicine_00"),
        ["playtime_total"] = (StudioArt.MapIconFamily, "MapIconShopBombchu_00"),
        ["z_targeting_total"] = (StudioArt.SongFamily, "OcarinaMelodyIcon_12"),
        ["jump_count_total"] = (StudioArt.MapIconFamily, "MapIconRunningRace_00"),
        ["roll_count_total"] = (StudioArt.ItemFamily, "Armor_Child_Mask_Goron"),
        ["used_item_total"] = (StudioArt.ItemFamily, "Item_Bomb"),
        ["used_special_item_total"] = (StudioArt.ItemFamily, "Item_Hookshot"),
        ["used_magic_power_total"] = (StudioArt.ItemFamily, "Item_FairyBless_MP"),
        ["rupee_total"] = (StudioArt.RupeeFamily, "Obj_Rupee_Green"),
        ["travel_distance_total"] = (StudioArt.ItemFamily, "Armor_Adult_HoverBoot"),
        ["treasure_box_count"] = (StudioArt.MapIconFamily, "MapIconTreasure_00"),
        ["gold_skulltula_count"] = (StudioArt.ItemFamily, "Item_Token_Gold"),
        ["virtual_amiibo_used_total"] = (StudioArt.ItemFamily, "Armor_Child_Mask_Amiibo0"),
        ["fishing_total"] = (StudioArt.ItemFamily, "Animal_Fish_Bass"),
        ["mini_game_play_total"] = (StudioArt.MapIconFamily, "MapIconMiniGameTarget_00"),
        ["ocarina_play_total"] = (StudioArt.ItemFamily, "Item_Ocarina_Time"),
        ["cucco_flight_distance_total"] = (StudioArt.ItemFamily, "Item_PocketCucco"),
        ["underwater_time_total"] = (StudioArt.ItemFamily, "Item_Scale_Silver"),
        ["stones_lifted_total"] = (StudioArt.ItemFamily, "Armor_Child_Gauntlet_Goron"),
        ["sword_swing_count_total"] = (StudioArt.ItemFamily, "Weapon_Sword_Kokiri")
    };

    static readonly Dictionary<string, float> Tilts = new(StringComparer.Ordinal)
    {
        ["grass_cut_count_total"] = 50f
    };

    public static Bitmap? Icon(string counter, StudioAssets art)
    {
        if (counter == AmiiboCounter && Kit.Trimmed(Kit.Art, KitArt.AmiiboIcon, Kit.Text) is { } logo)
            return logo;
        return Icons.TryGetValue(counter, out var source) ? art.Stamp(source.Family, source.Name)?.Bitmap : null;
    }

    public static Bitmap? Draw(string id, StudioAssets art)
    {
        if (TodaysRecord.Milestone(id) is not { } milestone)
            return null;
        var icon = Icon(milestone.Counter, art);
        var bitmap = new Bitmap(Size, Size, PixelFormat.Format32bppPArgb);
        try
        {
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using var outline = Outline(Size * Radius);
                using (var fill = new PathGradientBrush(outline) { CenterColor = Shine, SurroundColors = new[] { Face }, CenterPoint = new PointF(Size * 0.42f, Size * 0.36f) })
                    g.FillPath(fill, outline);
            }
            Roughen(bitmap, id.GetHashCode());
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var outline = Outline(Size * Radius))
                using (var rim = new Pen(Color.FromArgb(170, Edge), Size * 0.008f))
                    g.DrawPath(rim, outline);
                using (var inner = Outline(Size * Radius * InnerShare))
                using (var line = new Pen(Edge, Size * 0.014f))
                    g.DrawPath(line, inner);
                if (icon is not null)
                    using (var engraved = Engrave(icon))
                    {
                        var tilt = Tilts.GetValueOrDefault(milestone.Counter);
                        var radians = tilt * Math.PI / 180;
                        var (cos, sin) = ((float)Math.Abs(Math.Cos(radians)), (float)Math.Abs(Math.Sin(radians)));
                        var box = Size * IconBox;
                        var scale = Math.Min(box / (engraved.Width * cos + engraved.Height * sin), box / (engraved.Width * sin + engraved.Height * cos));
                        var w = engraved.Width * scale;
                        var h = engraved.Height * scale;
                        var state = g.Save();
                        g.TranslateTransform(Size / 2f, Size * IconCentre);
                        g.RotateTransform(tilt);
                        g.DrawImage(engraved, new RectangleF(-w / 2, -h / 2, w, h));
                        g.Restore(state);
                    }
                var family = art.MedalNumber ?? Kit.Art?.Number;
                var pixels = Size * (icon is null ? LoneNumberShare : NumberShare);
                using var font = family is not null ? new Font(family, pixels, FontStyle.Regular, GraphicsUnit.Pixel) : new Font(NumberFallback, pixels, FontStyle.Bold, GraphicsUnit.Pixel);
                using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                var centre = new PointF(Size / 2f, Size * (icon is null ? 0.5f : NumberCentre));
                using (var shine = new SolidBrush(Color.FromArgb(150, Shine)))
                    g.DrawString(milestone.Threshold, font, shine, new PointF(centre.X, centre.Y + Size * 0.006f), format);
                using (var ink = new SolidBrush(Ink))
                    g.DrawString(milestone.Threshold, font, ink, centre, format);
            }
            return bitmap;
        }
        catch (Exception)
        {
            bitmap.Dispose();
            throw;
        }
    }

    static GraphicsPath Outline(float radius)
    {
        var points = new PointF[Steps];
        for (var i = 0; i < Steps; i++)
        {
            var angle = i / (double)Steps * 2 * Math.PI - Math.PI / 2;
            var r = radius * (1 - Notch * Math.Sqrt(Math.Abs(Math.Cos(Lobes / 2.0 * angle))));
            points[i] = new PointF((float)(Size / 2.0 + r * Math.Cos(angle)), (float)(Size / 2.0 + r * Math.Sin(angle)));
        }
        var path = new GraphicsPath();
        path.AddPolygon(points);
        return path;
    }

    static void Roughen(Bitmap bitmap, int seed)
    {
        var random = new Random(seed);
        var data = bitmap.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            var row = new byte[Size * 4];
            for (var y = 0; y < Size; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (var x = 0; x < Size; x++)
                {
                    var i = x * 4;
                    var factor = 1 + (random.NextSingle() - 0.5f) * Grain;
                    for (var c = 0; c < 3; c++)
                        row[i + c] = (byte)Math.Min(row[i + 3], Math.Round(row[i + c] * factor));
                }
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    static Bitmap Engrave(Bitmap icon)
    {
        var width = icon.Width;
        var height = icon.Height;
        var pixels = new byte[width * height * 4];
        var read = icon.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(read.Scan0 + y * read.Stride, pixels, y * width * 4, width * 4);
        }
        finally
        {
            icon.UnlockBits(read);
        }
        float darkest = 1, lightest = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128)
                continue;
            var l = Luminance(pixels, i);
            darkest = Math.Min(darkest, l);
            lightest = Math.Max(lightest, l);
        }
        var span = Math.Max(0.05f, lightest - darkest);
        var engraved = new byte[pixels.Length];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var light = Math.Clamp((Luminance(pixels, i) - darkest) / span, 0, 1);
            engraved[i] = Ink.B;
            engraved[i + 1] = Ink.G;
            engraved[i + 2] = Ink.R;
            engraved[i + 3] = (byte)Math.Round(pixels[i + 3] * (Faintest + (1 - Faintest) * (1 - light)));
        }
        return KitArt.ToBitmap(engraved, width, height);
    }

    static float Luminance(byte[] bgra, int i) => (0.0722f * bgra[i] + 0.7152f * bgra[i + 1] + 0.2126f * bgra[i + 2]) / 255f;
}
