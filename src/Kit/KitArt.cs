using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed record KitPiece(string Name, Bitmap Bitmap, byte[]? Mask, Rectangle Opaque);

public sealed class KitAssets
{
    public KitAssets(FontFamily? body, FontFamily? bold, FontFamily? number, FontFamily? display, FontFamily? glyphs, IReadOnlyDictionary<string, KitPiece> pieces)
    {
        Body = body;
        Bold = bold;
        Number = number;
        Display = display;
        Glyphs = glyphs;
        Pieces = pieces;
        if (Piece(KitArt.Header) is { } header)
            (HeaderEdge, HeaderSide, HeaderStrip) = Edge(header.Bitmap);
    }

    const int StripRows = 8;
    const int StripBlur = 24;

    static (int Edge, int Side, Bitmap? Strip) Edge(Bitmap header)
    {
        var width = header.Width;
        var height = header.Height;
        var pixels = new byte[width * height * 4];
        var read = header.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(read.Scan0 + y * read.Stride, pixels, y * width * 4, width * 4);
        }
        finally
        {
            header.UnlockBits(read);
        }
        var edge = -1;
        for (var y = 0; y < height && edge < 0; y++)
            for (var x = 0; x < width; x++)
                if (pixels[(y * width + x) * 4 + 3] < 255)
                {
                    edge = y;
                    break;
                }
        var side = -1;
        for (var y = 0; y < height && side < 0; y++)
            if (pixels[y * width * 4 + 3] < 255)
                side = y;
        var rows = Math.Min(StripRows, edge > 0 ? edge : 0);
        if (rows == 0)
            return (edge, side, null);
        var sums = new double[width * 3];
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < width; x++)
                for (var c = 0; c < 3; c++)
                    sums[x * 3 + c] += pixels[(y * width + x) * 4 + c];
        var strip = new byte[width * 4];
        for (var x = 0; x < width; x++)
        {
            var lo = Math.Max(0, x - StripBlur);
            var hi = Math.Min(width - 1, x + StripBlur);
            for (var c = 0; c < 3; c++)
            {
                double total = 0;
                for (var i = lo; i <= hi; i++)
                    total += sums[i * 3 + c];
                strip[x * 4 + c] = (byte)Math.Round(total / ((hi - lo + 1) * rows));
            }
            strip[x * 4 + 3] = 255;
        }
        return (edge, side, KitArt.ToBitmap(strip, width, 1));
    }

    public FontFamily? Body { get; }
    public FontFamily? Bold { get; }
    public FontFamily? Number { get; }
    public FontFamily? Display { get; }
    public FontFamily? Glyphs { get; }
    public IReadOnlyDictionary<string, KitPiece> Pieces { get; }
    public int HeaderRow => Piece(KitArt.Header) is { } header ? header.Opaque.Bottom - 1 : -1;
    public int HeaderEdge { get; } = -1;
    public int HeaderSide { get; } = -1;
    public Bitmap? HeaderStrip { get; }

    public KitPiece? Piece(string name) => Pieces.GetValueOrDefault(name);
}

public sealed class KitArt
{
    public const string Header = "MenuHeader_00";
    public const string Paper = "LocalMapPaper_00";
    public const string DecoLine = "LocationDecoLine_00";
    public const string Braid = "ChallengeIndexDeco_00";
    public const string DotOutline = "ChallengeIndexDot_00";
    public const string DotCore = "ChallengeIndexDot_01";
    public const string Separator = "OptionSeparateMark_00";
    public const string Filigree = "EnemyInfoDeco_00";
    public const string ShopLine = "ShopLine_00";
    public const string TruthMark = "MessageWindowTruthMark_00";
    public const string Compass = "MapTexWorldDeco_00";
    public const string Rhomb = "DemoNicknameDeco_02";
    public const string ClearMark = "ClearMark_00";
    static readonly Dictionary<string, int> Shrinks = new() { [Compass] = 3 };
    public static readonly string[] Textures = { Header, Paper, DecoLine, Braid, DotOutline, DotCore, Separator, Filigree, ShopLine, TruthMark, Compass, Rhomb, ClearMark };
    public const string Crest = "PairAppIcon_00_v110";
    public const string OverviewIcon = "OcarinaMelodyIcon_00";
    public const string MapIcon = "Item_Dungeon_Map";
    public const string RecordIcon = "Item_ZeldaLetter";
    public const string StudioIcon = "Armor_GlassTruth";
    public const string FoesIcon = "MapIconBoss_01";
    public const string PlayDataIcon = "Item_Token_Gold";
    public const string ThreadsIcon = "Item_Ocarina_Time";
    public const string OcarinaIcon = "Item_Ocarina_Fairy";
    public const string GossipIcon = "Armor_Child_Mask_Truth";
    public const string AmiiboIcon = "AmiiboIcon_01";
    public const string GlobalIcon = "Item_Dungeon_Compass";
    public const string QuizIcon = "QuestionIcon_00";
    public const string JukeboxIcon = "MapIconSkullKid_00";
    public const string SavesIcon = "DataFileImportantIcon_03";
    public const string ChestMarker = "MapIconTreasure_00";
    public const string ChestDoneMarker = "MapIconTreasure_01";
    public const string HeartPieceMarker = "MapIconCollectHeartPiece_00";
    public const string HeartPieceDoneMarker = "MapIconCollectHeartPieceCheck_00";
    public const string SkulltulaMarker = "MapIconCollectSkullSign_00";
    public const string SkulltulaDoneMarker = "MapIconCollectSkullSignCheck_00";
    public const string ScrubMarker = "Item_ScrubBusinessSeed";
    public const string SoilMarker = "MapIconMagicBean_00";
    public static readonly string[] Icons = { Crest, OverviewIcon, MapIcon, RecordIcon, StudioIcon, FoesIcon, PlayDataIcon, ThreadsIcon, OcarinaIcon, JukeboxIcon, GossipIcon, AmiiboIcon, GlobalIcon, QuizIcon, SavesIcon, ChestMarker, ChestDoneMarker, HeartPieceMarker, HeartPieceDoneMarker, SkulltulaMarker, SkulltulaDoneMarker, ScrubMarker, SoilMarker };
    static readonly string[] CommonIcons = { OverviewIcon, FoesIcon, JukeboxIcon, AmiiboIcon, QuizIcon, SavesIcon, ChestMarker, ChestDoneMarker, HeartPieceMarker, HeartPieceDoneMarker, SkulltulaMarker, SkulltulaDoneMarker, SoilMarker };
    const string NotesPack = "UI/Layout2Archive/ZeldaNotes.Product.100.Nin_Ounce_NVN2.bntx.zs";
    const string IconFolder = "UI/Tex/Icon";
    const string IconSuffix = ".bntx.zs";
    const string Scalable = "Font2/Scalable";
    const string FontSuffix = ".Nin_Ounce_NVN2.bfotf.zs";
    const uint WrapKey = 0x18029A7F;
    const string BodyFile = "ClarimoUDPE-Regular";
    const string BoldFile = "ClarimoUDPE-DemiBold";
    const string NumberFile = "NinDev-Number";
    const string DisplayFile = "CetraDisplayPro-Medium";
    const string GlyphsFile = "Nin-ZeldaGlyphs-v3-Deco";
    const string BodyFamily = "Clarimo UD PE";
    const string BoldFamily = "Clarimo UD PE DemiBold";
    const string NumberFamily = "NinDev-Number";
    const string DisplayFamily = "Cetra Display Pro Medium";
    const string GlyphsFamily = "Nin-Zelda Glyphs v3";
    const string PromptsFile = "prompts/keyboard/External.bfotf";
    const string PromptsFamily = "External";

    static readonly object Registered = new();
    static readonly PrivateFontCollection Collection = new();
    static readonly Dictionary<string, string> Families = new(StringComparer.Ordinal);

    readonly Logger _log;
    readonly InstallLoad<KitAssets> _assets;

    public event Action? Ready
    {
        add => _assets.Ready += value;
        remove => _assets.Ready -= value;
    }

    public KitArt(Logger log, string folder)
    {
        _log = log;
        _assets = new(folder, Load, e => _log.Write($"Kit: showing the kit failed: {e.GetType().Name}: {e.Message}"));
    }

    public KitAssets? Current => _assets.Current;

    public Task Loading => _assets.Loading;

    public static List<Bitmap> RandomItems(string folder, int count)
    {
        var items = new List<Bitmap>();
        var dir = Path.Combine(folder ?? "", "romfs", IconFolder);
        if (!Directory.Exists(dir))
            return items;
        var names = Directory.GetFiles(dir, "Item_*" + IconSuffix)
            .Select(f => Path.GetFileName(f)[..^IconSuffix.Length])
            .Where(n => !n.EndsWith("_PouchIcon", StringComparison.Ordinal))
            .OrderBy(_ => Random.Shared.Next())
            .ToList();
        foreach (var name in names)
        {
            if (items.Count == count)
                break;
            try
            {
                var pack = Zs.Read(Path.Combine(dir, name + IconSuffix));
                items.Add(FromColour(name, Bntx.Find(pack, name)).Bitmap);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ZstdSharp.ZstdException)
            {
            }
        }
        return items;
    }

    public void SetFolder(string folder) => _assets.SetFolder(folder);

    KitAssets Load(string folder)
    {
        var watch = Stopwatch.StartNew();
        var romfs = Path.Combine(folder ?? "", "romfs");
        byte[]? dictionary = null;
        string? dictionaryFailure = null;
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(romfs))
                dictionaryFailure = $"{romfs} does not exist";
            else if ((dictionary = Zs.Dictionary(folder, Zs.Common)) is null)
                dictionaryFailure = $"ZsDic.pack.zs holds no {Zs.Common}";
        }
        catch (Exception e)
        {
            dictionaryFailure = $"{e.GetType().Name}: {e.Message}";
        }
        FontFamily? Face(string file, string family)
        {
            try
            {
                if (dictionaryFailure is not null)
                    throw new InvalidDataException(dictionaryFailure);
                return Register(file, family, romfs, dictionary!);
            }
            catch (Exception e)
            {
                _log.Write($"Kit: {file} unavailable: {Reason(e)}; drawn plain");
                return null;
            }
        }
        var body = Face(BodyFile, BodyFamily);
        var bold = Face(BoldFile, BoldFamily);
        var number = Face(NumberFile, NumberFamily);
        var display = Face(DisplayFile, DisplayFamily);
        var glyphs = Face(GlyphsFile, GlyphsFamily);

        var pieces = new Dictionary<string, KitPiece>(StringComparer.Ordinal);
        PackTextures? pack = null;
        string? packFailure = null;
        try
        {
            if (!Directory.Exists(romfs))
                packFailure = $"{romfs} does not exist";
            else
                pack = UiPack.Textures(romfs, Textures.Concat(CommonIcons));
        }
        catch (Exception e)
        {
            packFailure = Reason(e);
        }
        void Take(string name, Func<string, BntxTexture> source)
        {
            try
            {
                var texture = source(name);
                pieces[name] = texture.Kind == TextureKind.Bc4 ? FromMask(name, texture) : FromColour(name, texture);
            }
            catch (Exception e)
            {
                _log.Write($"Kit: {name} unavailable: {Reason(e)}; drawn plain");
            }
        }
        BntxTexture Common(string name) => packFailure is null ? pack!.Find(name) : throw new InvalidDataException(packFailure);
        foreach (var name in Textures)
            Take(name, Common);
        var textures = pieces.Count;
        foreach (var name in CommonIcons)
            Take(name, Common);
        pack = null;
        Func<string, BntxTexture> Plain(string path) => name =>
        {
            if (!Directory.Exists(romfs))
                throw new InvalidDataException($"{romfs} does not exist");
            return Bntx.Find(Zs.Read(Path.Combine(romfs, path)), name);
        };
        Take(Crest, Plain(NotesPack));
        foreach (var name in Icons.Except(CommonIcons).Where(n => n != Crest))
            Take(name, Plain($"{IconFolder}/{name}{IconSuffix}"));
        var icons = pieces.Count - textures;
        var faces = new[] { body, bold, number, display, glyphs }.Count(f => f is not null);
        _log.Write($"Kit: {faces} of 5 face(s), {textures} of {Textures.Length} texture(s) and {icons} of {Icons.Length} icon(s) read from the game's install in {watch.ElapsedMilliseconds} ms");
        MemoryTrim.Soon();
        return new KitAssets(body, bold, number, display, glyphs, pieces);
    }

    public static Bitmap? CrestOf(string folder)
    {
        try
        {
            var texture = Bntx.Find(Zs.Read(Path.Combine(folder ?? "", "romfs", NotesPack)), Crest);
            return (texture.Kind == TextureKind.Bc4 ? FromMask(Crest, texture) : FromColour(Crest, texture)).Bitmap;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ZstdSharp.ZstdException)
        {
            return null;
        }
    }

    static string Reason(Exception e) => e is InvalidDataException or FileNotFoundException or DirectoryNotFoundException
        ? e.Message
        : $"{e.GetType().Name}: {e.Message}";

    static FontFamily Register(string file, string family, string romfs, byte[] dictionary)
    {
        lock (Registered)
        {
            if (Families.TryGetValue(file, out var known))
                return Find(known) ?? throw new InvalidDataException($"{known} is registered but not found");
        }
        var path = Path.Combine(romfs, Scalable, file + FontSuffix);
        using var decompressor = Zs.With(dictionary);
        return Add(file, family, Unwrap(decompressor.Unwrap(File.ReadAllBytes(path)).ToArray()));
    }

    public static FontFamily? Prompts(string folder, Logger log)
    {
        var path = Path.Combine(folder, PromptsFile);
        lock (Registered)
        {
            if (Families.TryGetValue(PromptsFile, out var known))
                return Find(known);
        }
        if (!File.Exists(path))
            return null;
        try
        {
            return Add(PromptsFile, PromptsFamily, Unwrap(File.ReadAllBytes(path)));
        }
        catch (Exception e)
        {
            log.Write($"Kit: {PromptsFile} unavailable: {Reason(e)}; the mouse hints are drawn plain");
            return null;
        }
    }

    static FontFamily Add(string file, string family, byte[] font)
    {
        lock (Registered)
        {
            if (Families.TryGetValue(file, out var known))
                return Find(known) ?? throw new InvalidDataException($"{known} is registered but not found");
            var memory = Marshal.AllocHGlobal(font.Length);
            Marshal.Copy(font, 0, memory, font.Length);
            uint count = 0;
            if (AddFontMemResourceEx(memory, (uint)font.Length, IntPtr.Zero, ref count) == IntPtr.Zero || count == 0)
                throw new InvalidDataException("GDI did not register the face");
            Collection.AddMemoryFont(memory, font.Length);
            Families[file] = family;
            return Find(family) ?? throw new InvalidDataException($"the face does not name itself {family}");
        }
    }

    static FontFamily? Find(string family) => Collection.Families.FirstOrDefault(f => f.Name == family);

    public static byte[] Unwrap(byte[] data)
    {
        if (data.Length < 8)
            throw new InvalidDataException("the font file is too short");
        Span<byte> key = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(key, WrapKey);
        for (var i = 0; i < 4; i++)
            key[i] ^= data[i];
        Span<byte> sized = stackalloc byte[4];
        for (var i = 0; i < 4; i++)
            sized[i] = (byte)(data[4 + i] ^ key[i]);
        var size = BinaryPrimitives.ReadUInt32BigEndian(sized);
        if (size > data.Length - 8)
            throw new InvalidDataException($"the wrapper holds {size} bytes but the file {data.Length - 8}");
        var font = new byte[size];
        for (var i = 0; i < font.Length; i++)
            font[i] = (byte)(data[8 + i] ^ key[i % 4]);
        if (!(font.Length >= 4 && (font.AsSpan(0, 4).SequenceEqual("OTTO"u8) || font.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 1, 0, 0 }))))
            throw new InvalidDataException("the unwrapped file is not a font");
        return font;
    }

    static KitPiece FromMask(string name, BntxTexture texture)
    {
        var mask = Bntx.DecodeMask(texture);
        var width = texture.Width;
        var height = texture.Height;
        if (Shrinks.TryGetValue(name, out var factor))
            (mask, width, height) = Shrink(mask, width, height, factor);
        var bgra = new byte[mask.Length * 4];
        for (var i = 0; i < mask.Length; i++)
        {
            bgra[i * 4] = 255;
            bgra[i * 4 + 1] = 255;
            bgra[i * 4 + 2] = 255;
            bgra[i * 4 + 3] = mask[i];
        }
        return new KitPiece(name, ToBitmap(bgra, width, height), mask, Opaque(name, bgra, width, height));
    }

    static (byte[] Mask, int Width, int Height) Shrink(byte[] mask, int width, int height, int factor)
    {
        var w = width / factor;
        var h = height / factor;
        var shrunk = new byte[w * h];
        var area = factor * factor;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var sum = 0;
                for (var dy = 0; dy < factor; dy++)
                    for (var dx = 0; dx < factor; dx++)
                        sum += mask[(y * factor + dy) * width + x * factor + dx];
                shrunk[y * w + x] = (byte)((sum + area / 2) / area);
            }
        return (shrunk, w, h);
    }

    static KitPiece FromColour(string name, BntxTexture texture)
    {
        var decoded = Bntx.Decode(texture);
        var rgba = decoded.Rgba;
        var bgra = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        return new KitPiece(name, ToBitmap(bgra, decoded.Width, decoded.Height), null, Opaque(name, bgra, decoded.Width, decoded.Height));
    }

    public static Bitmap ToBitmap(byte[] bgra, int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var locked = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(bgra, y * width * 4, locked.Scan0 + y * locked.Stride, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }
        return bitmap;
    }

    public static Rectangle Opaque(string name, byte[] bgra, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (bgra[(y * width + x) * 4 + 3] == 0)
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        if (right < 0)
            throw new InvalidDataException($"{name} holds no opaque pixel");
        return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    [DllImport("gdi32.dll")]
    static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, ref uint pcFonts);
}
