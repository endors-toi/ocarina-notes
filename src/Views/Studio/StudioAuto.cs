using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class StudioAuto
{
    const int SampleWidth = 160;
    const int SampleHeight = 90;
    const double Band = 0.12;
    const double CaptionLeft = 0.04;
    const double CaptionRight = 0.62;
    const double CaptionTop = 0.74;
    const double CaptionBottom = 0.95;
    const double Bright = 0.40;
    const double GoldContrast = 3.0;
    const double Grey = 0.18;
    const double GoldHueApart = 50;
    const double MedalShare = 0.30;
    const double MedalInset = 0.11;

    public static string? Decorate(KeptUpload upload, RecordEntry entry, MessageNames names)
    {
        if (File.Exists(StudioEdit.PathOf(upload.Id)))
            return null;
        if (entry.Kind == EntryKind.Milestone)
            return Milestone(upload, entry);
        if (entry is { Kind: EntryKind.Photo, Type: "discover_npc" })
            return Npc(upload, entry, names);
        return null;
    }

    static string? Npc(KeptUpload upload, RecordEntry entry, MessageNames names)
    {
        var name = names.Find(entry.Target) ?? (entry.Text.StartsWith("Met ", StringComparison.Ordinal) ? entry.Text[4..] : "");
        if (name.Length == 0)
            return null;
        using var image = Decode(upload.File);
        if (image is null)
            return null;
        var edit = StudioEdit.Default(upload.Id, image.Size, name);
        edit.Caption.Kind = StudioCaption.NpcKind;
        edit.Caption.Sub = names.Nickname(entry.Target) ?? "";
        edit.Caption.Shown = true;
        edit.Keep(image.Size);
        return edit.Caption.Sub.Length == 0 ? "the Met NPC caption" : $"the Met NPC caption, {name} · {edit.Caption.Sub}";
    }

    static string? Milestone(KeptUpload upload, RecordEntry entry)
    {
        using var image = Decode(upload.File);
        if (image is null)
            return null;
        var edit = StudioEdit.Default(upload.Id, image.Size, entry.Text, true);
        edit.Frame = Random.Shared.Next(2) == 0 ? StudioArt.TitleCard : StudioArt.TitleCardBraided;
        edit.Colour = Colour(image);
        edit.Caption.Shown = true;
        var medal = TodaysRecord.Milestone(entry.Target) is not null;
        if (medal)
        {
            var height = Math.Round(image.Height * MedalShare, 1);
            var inset = image.Height * MedalInset;
            edit.Stamps.Add(new StudioStampPlacement
            {
                Family = StudioArt.MedalFamily,
                Name = entry.Target,
                X = Math.Round(image.Width - inset - height / 2, 1),
                Y = Math.Round(image.Height - inset - height / 2, 1),
                Height = height
            });
        }
        edit.Keep(image.Size);
        return $"{edit.Frame} in {edit.Colour}, the caption{(medal ? " and its medal" : "")}";
    }

    static Bitmap? Decode(string file)
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(file));
            using var decoded = Image.FromStream(stream);
            return new Bitmap(decoded);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or ExternalException)
        {
            return null;
        }
    }

    public static string Colour(Bitmap image)
    {
        using var small = new Bitmap(SampleWidth, SampleHeight, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(image, new Rectangle(0, 0, SampleWidth, SampleHeight));
        }
        var pixels = new byte[SampleWidth * SampleHeight * 4];
        var data = small.LockBits(new Rectangle(0, 0, SampleWidth, SampleHeight), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < SampleHeight; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * SampleWidth * 4, SampleWidth * 4);
        }
        finally
        {
            small.UnlockBits(data);
        }
        var band = (int)Math.Round(SampleHeight * Band);
        double r = 0, gr = 0, b = 0;
        var count = 0;
        for (var y = 0; y < SampleHeight; y++)
            for (var x = 0; x < SampleWidth; x++)
            {
                var edge = x < band || y < band || x >= SampleWidth - band || y >= SampleHeight - band;
                var caption = x >= SampleWidth * CaptionLeft && x < SampleWidth * CaptionRight && y >= SampleHeight * CaptionTop && y < SampleHeight * CaptionBottom;
                if (!edge && !caption)
                    continue;
                var i = (y * SampleWidth + x) * 4;
                b += pixels[i];
                gr += pixels[i + 1];
                r += pixels[i + 2];
                count++;
            }
        var mean = Color.FromArgb((int)Math.Round(r / count), (int)Math.Round(gr / count), (int)Math.Round(b / count));
        var light = Luminance(mean);
        if (light > Bright)
            return StudioEdit.Dark;
        var gold = Kit.Rim;
        var saturation = mean.GetSaturation();
        var apart = Math.Abs(mean.GetHue() - gold.GetHue());
        apart = Math.Min(apart, 360 - apart);
        if (Contrast(Luminance(gold), light) >= GoldContrast && (saturation < Grey || apart >= GoldHueApart))
            return StudioEdit.Gold;
        return StudioEdit.Light;
    }

    static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    static double Linear(byte channel)
    {
        var v = channel / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}
