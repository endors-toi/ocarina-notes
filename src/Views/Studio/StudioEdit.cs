using System.Text.Json;
using System.Text.Json.Serialization;

namespace OcarinaNotes;

public sealed class StudioCrop
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    [JsonIgnore]
    public Rectangle Rectangle => new(X, Y, Width, Height);
}

public sealed class StudioCaption
{
    public const string TextKind = "Text";
    public const string NpcKind = "Npc";

    public bool Shown { get; set; }
    public string Kind { get; set; } = TextKind;
    public string Text { get; set; } = "";
    public string Sub { get; set; } = "";
    public double X { get; set; } = StudioEdit.CaptionX;
    public double Y { get; set; } = StudioEdit.CaptionY;
    public double Size { get; set; } = 1;
}

public sealed class StudioStampPlacement
{
    public string Family { get; set; } = "";
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Height { get; set; }
    public double Rotation { get; set; }
}

public sealed class StudioEdit
{
    public const int MinimumWidth = 480;
    public const double CaptionX = 0.06;
    public const double CaptionY = 0.80;
    public const string NoFrame = "None";
    public const string Light = "Light";
    public const string Gold = "Gold";
    public const string Dark = "Dark";
    public static readonly string[] Colours = { Light, Gold, Dark };
    public const string Custom = "Custom";
    public const double SmallestCaption = 0.4;
    public const double LargestCaption = 3;
    public static readonly int[] Upscales = { 1, 2, 4 };
    public const string AppFont = "Clarimo";
    public const string GlyphFont = "Zelda";
    public static readonly string[] Fonts = { AppFont, GlyphFont };

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static readonly HashSet<string> Unreadable = new(StringComparer.Ordinal);

    public string Upload { get; set; } = "";
    public StudioCrop Crop { get; set; } = new();
    public string Frame { get; set; } = NoFrame;
    public string Colour { get; set; } = Light;
    public string CustomColour { get; set; } = "";
    public int Upscale { get; set; } = 1;
    public StudioCaption Caption { get; set; } = new();
    public bool Date { get; set; }
    public string Font { get; set; } = AppFont;
    public List<StudioStampPlacement> Stamps { get; set; } = new();

    public static StudioEdit Default(string upload, Size image, string caption, bool milestone = false) => new()
    {
        Upload = upload,
        Crop = new StudioCrop { Width = image.Width, Height = image.Height },
        Caption = new StudioCaption { Text = caption },
        Font = milestone ? GlyphFont : AppFont
    };

    public bool Untouched(Size image) =>
        Crop.X == 0 && Crop.Y == 0 && Crop.Width == image.Width && Crop.Height == image.Height
        && Frame == NoFrame && Stamps.Count == 0 && !Caption.Shown && !Date && Upscale == 1;

    [JsonIgnore]
    public Color Tint => Colour switch
    {
        Gold => Kit.Rim,
        Dark => Kit.Ink,
        Custom when Parse(CustomColour) is { } picked => picked,
        _ => Kit.Text
    };

    [JsonIgnore]
    public Size Output => new(Crop.Width * Upscale, Crop.Height * Upscale);

    public Color Shadow(float light) => Dim(Tint) ? Color.FromArgb(128, Kit.Text) : Color.FromArgb((int)Math.Round(255 * light), Kit.Strip);

    static bool Dim(Color c) => (c.R * 0.299f + c.G * 0.587f + c.B * 0.114f) / 255f < 0.35f;

    public static Color? Parse(string? hex)
    {
        if (hex is not { Length: 7 } || hex[0] != '#' || !int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return null;
        return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string PathOf(string upload) => Path.Combine(DataDir.Studio, upload + ".json");

    public static StudioEdit? Load(string upload, Size image, Logger log)
    {
        var path = PathOf(upload);
        try
        {
            if (!File.Exists(path))
                return null;
            var edit = JsonSerializer.Deserialize<StudioEdit>(File.ReadAllText(path));
            if (edit is null)
                throw new InvalidDataException("the file holds no edit");
            if (edit.Upload != upload)
                throw new InvalidDataException($"it names the upload {edit.Upload}");
            edit.Normalize(image);
            lock (Unreadable)
                Unreadable.Remove(upload);
            return edit;
        }
        catch (Exception e)
        {
            bool first;
            lock (Unreadable)
                first = Unreadable.Add(upload);
            if (first)
                log.Write($"Studio: the edits of {upload} are unreadable ({e.Message}); the photo shows bare until it is decorated again");
            return null;
        }
    }

    public void Keep(Size image)
    {
        var path = PathOf(Upload);
        if (Untouched(image))
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(this, Options));
        lock (Unreadable)
            Unreadable.Remove(Upload);
    }

    public static void Forget(string upload)
    {
        var path = PathOf(upload);
        if (File.Exists(path))
            File.Delete(path);
        lock (Unreadable)
            Unreadable.Remove(upload);
    }

    public void Normalize(Size image)
    {
        Crop ??= new StudioCrop();
        Caption ??= new StudioCaption();
        Caption.Text ??= "";
        Caption.Sub ??= "";
        if (Caption.Kind != StudioCaption.NpcKind)
            Caption.Kind = StudioCaption.TextKind;
        Stamps ??= new List<StudioStampPlacement>();
        Stamps.RemoveAll(s => s is null);
        if (Array.IndexOf(Colours, Colour) < 0 && !(Colour == Custom && Parse(CustomColour) is not null))
            Colour = Light;
        CustomColour ??= "";
        if (Array.IndexOf(Upscales, Upscale) < 0)
            Upscale = 1;
        if (!double.IsFinite(Caption.Size) || Caption.Size <= 0)
            Caption.Size = 1;
        Caption.Size = Math.Clamp(Caption.Size, SmallestCaption, LargestCaption);
        Frame ??= NoFrame;
        if (Array.IndexOf(Fonts, Font) < 0)
            Font = AppFont;
        Crop = Fit(Crop.X, Crop.Y, Crop.Width, image);
        Caption.X = Math.Clamp(Caption.X, 0, 1);
        Caption.Y = Math.Clamp(Caption.Y, 0, 1);
    }

    public static int Tall(int width) => (int)Math.Round(width * 9 / 16.0, MidpointRounding.AwayFromZero);

    public static int MaxWidth(Size image) => Math.Min(image.Width, image.Height * 16 / 9);

    public static StudioCrop Fit(int x, int y, int width, Size image)
    {
        var most = MaxWidth(image);
        width = Math.Clamp(width, Math.Min(MinimumWidth, most), most);
        var height = Math.Min(Tall(width), image.Height);
        x = Math.Clamp(x, 0, image.Width - width);
        y = Math.Clamp(y, 0, image.Height - height);
        return new StudioCrop { X = x, Y = y, Width = width, Height = height };
    }

    public StudioEdit Clone() => JsonSerializer.Deserialize<StudioEdit>(JsonSerializer.SerializeToUtf8Bytes(this))!;
}
