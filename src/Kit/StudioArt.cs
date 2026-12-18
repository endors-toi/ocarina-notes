using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed record StudioStamp(string Family, string Name, string Display, Bitmap Bitmap);

public sealed record StudioFamily(string Name, IReadOnlyList<StudioStamp> Stamps);

public sealed record StudioFrame(string Name, Bitmap Mask);

public sealed record StudioFaces(FontFamily? GlyphDeco, FontFamily? GlyphPlain, FontFamily? MedalNumber);

public sealed class StudioAssets : IDisposable
{
    readonly Dictionary<(string, string), StudioStamp> _stamps = new();
    readonly Dictionary<(Bitmap, int), Bitmap> _tints = new();
    readonly Dictionary<string, StudioStamp?> _medals = new(StringComparer.Ordinal);
    bool _disposed;

    public StudioAssets(IReadOnlyList<StudioFrame> frames, IReadOnlyList<StudioFamily> families, IReadOnlyDictionary<string, StudioStamp> bosses, StudioFaces faces,
        RupeeModels? rupeeModels, SheetArt? sheet, Bitmap? npcDeco)
    {
        RupeeModels = rupeeModels;
        Sheet = sheet;
        NpcDeco = npcDeco;
        Frames = frames;
        Families = families;
        Bosses = bosses;
        GlyphDeco = faces.GlyphDeco;
        GlyphPlain = faces.GlyphPlain;
        MedalNumber = faces.MedalNumber;
        foreach (var family in families)
            foreach (var stamp in family.Stamps)
                _stamps.TryAdd((family.Name, stamp.Name), stamp);
    }

    public IReadOnlyList<StudioFrame> Frames { get; }
    public IReadOnlyList<StudioFamily> Families { get; }
    public IReadOnlyDictionary<string, StudioStamp> Bosses { get; }
    public FontFamily? GlyphDeco { get; }
    public FontFamily? GlyphPlain { get; }
    public FontFamily? MedalNumber { get; }
    public RupeeModels? RupeeModels { get; }
    public SheetArt? Sheet { get; }
    public Bitmap? NpcDeco { get; }

    public StudioFrame? Frame(string name) => Frames.FirstOrDefault(f => f.Name == name);

    public StudioStamp? Stamp(string family, string name) => family == StudioArt.MedalFamily ? Medal(name) : _stamps.GetValueOrDefault((family, name));

    public StudioStamp? Medal(string id)
    {
        lock (_medals)
        {
            if (_disposed)
                return null;
            if (_medals.TryGetValue(id, out var known))
                return known;
            StudioStamp? medal = null;
            try
            {
                if (StudioMedal.Draw(id, this) is { } bitmap)
                    medal = new StudioStamp(StudioArt.MedalFamily, id, TodaysRecord.MilestoneText(id), bitmap);
            }
            catch (Exception)
            {
            }
            _medals[id] = medal;
            return medal;
        }
    }

    public StudioFamily? Family(string name) => Families.FirstOrDefault(f => f.Name == name);

    public Bitmap Tinted(Bitmap mask, Color colour)
    {
        lock (_tints)
        {
            if (_tints.TryGetValue((mask, colour.ToArgb()), out var known))
                return known;
            var width = mask.Width;
            var height = mask.Height;
            var pixels = new byte[width * height * 4];
            var read = mask.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < height; y++)
                    Marshal.Copy(read.Scan0 + y * read.Stride, pixels, y * width * 4, width * 4);
            }
            finally
            {
                mask.UnlockBits(read);
            }
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = colour.B;
                pixels[i + 1] = colour.G;
                pixels[i + 2] = colour.R;
                pixels[i + 3] = (byte)(pixels[i + 3] * colour.A / 255);
            }
            var tinted = KitArt.ToBitmap(pixels, width, height);
            _tints[(mask, colour.ToArgb())] = tinted;
            return tinted;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Sheet?.Dispose();
        NpcDeco?.Dispose();
        foreach (var frame in Frames)
            frame.Mask.Dispose();
        foreach (var family in Families)
            foreach (var stamp in family.Stamps)
                stamp.Bitmap.Dispose();
        lock (_medals)
        {
            foreach (var medal in _medals.Values)
                medal?.Bitmap.Dispose();
            _medals.Clear();
        }
        lock (_tints)
        {
            foreach (var tint in _tints.Values)
                tint.Dispose();
            _tints.Clear();
        }
    }
}

public sealed class StudioArt : IDisposable
{
    public const string ItemFamily = "Items";
    public const string RupeeFamily = "Rupees";
    public const string SongFamily = "Songs";
    public const string MapIconFamily = "Map icons";
    public const string HeartFamily = "Hearts";
    public const string BossFamily = "Bosses";
    public const string MedalFamily = "Medals";
    public static readonly string[] FamilyNames = { ItemFamily, RupeeFamily, HeartFamily, MapIconFamily, SongFamily, BossFamily };
    public const string TitleCard = "LocationDeco_00";
    public const string TitleCardBraided = "LocationDeco_01";
    public static readonly string[] FrameNames = { TitleCard, TitleCardBraided };
    public const string BossPrefix = "Enemy_DungeonBoss_";
    public const string NpcDecoName = "DemoNicknameDeco_01";
    public static readonly string[] BossNames =
    {
        "Barinade", "BongoBongo", "Dodongo", "Ganon", "Ganondorf", "Gohma", "Morpha", "PhantomGanon", "Twinrova", "Volvagia"
    };
    const string IconFolder = "UI/Tex/Icon";
    const string BossFolder = "UI/CustomTex/BossName";
    const string Suffix = ".bntx.zs";
    const string RupeePrefix = "Obj_Rupee_";
    const string PouchSuffix = "_PouchIcon";
    const string MapIconPrefix = "MapIcon";
    const string ShadowPart = "Sh_";
    const string Fallback = "USen";
    static readonly string[] Rupees = { "Obj_Rupee_Green", "Obj_Rupee_Blue", "Obj_Rupee_Red", "Obj_Rupee_Purple", "Obj_Rupee_Gold" };
    static readonly string[] Songs = Enumerable.Range(0, 13).Select(i => $"OcarinaMelodyIcon_{i:00}").ToArray();
    public const string Heart = "HeartW_00_ASTC4x4";
    static readonly string[] Hearts = { Heart, "HeartFrame_00", "HeartKiraKira_00" };
    const float ShadowAlpha = 0.85f;
    const string Scalable = "Font2/Scalable";
    const string FontSuffix = ".Nin_Ounce_NVN2.bfotf.zs";
    const string ModelFolder = "Model";
    const string RupeeModel = "Obj_Rupee.Obj_Rupee.bfres.zs";
    const string GoldRupeeModel = "Obj_Rupee.Obj_Rupee_Gold.bfres.zs";
    static readonly (string File, string Family)[] FaceFiles =
    {
        ("Nin-ZeldaGlyphs-v3-Deco", "Nin-Zelda Glyphs v3"),
        ("Nin-ZeldaGlyphs-v3-Plain", "Nin-Zelda Glyphs v3 Plain"),
        ("NinDev-NumberDeco", "NinDev-Number")
    };
    static readonly object FaceLock = new();
    static readonly Dictionary<string, PrivateFontCollection> Faces = new(StringComparer.Ordinal);

    readonly Logger _log;
    readonly MessageNames _names;
    readonly object _lock = new();
    string _folder;
    Task<StudioAssets> _loading;
    bool _disposed;

    public event Action? Ready;

    public StudioArt(Logger log, string folder, MessageNames names)
    {
        _log = log;
        _names = names;
        _folder = folder;
        _loading = Start(folder);
    }

    public StudioAssets? Current
    {
        get
        {
            Task<StudioAssets> loading;
            lock (_lock)
            {
                if (_disposed)
                    return null;
                loading = _loading;
            }
            return loading.IsCompletedSuccessfully ? loading.Result : null;
        }
    }

    public string Folder
    {
        get
        {
            lock (_lock)
                return _folder;
        }
    }

    public bool SetFolder(string folder)
    {
        Task<StudioAssets> old;
        lock (_lock)
        {
            if (_disposed || string.Equals(_folder, folder, StringComparison.OrdinalIgnoreCase))
                return false;
            _folder = folder;
            old = _loading;
            _loading = Start(folder);
        }
        Release(old);
        return true;
    }

    public void Dispose()
    {
        Task<StudioAssets> old;
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            old = _loading;
        }
        Release(old);
    }

    static void Release(Task<StudioAssets> loading)
    {
        if (loading.IsCompletedSuccessfully)
            loading.Result.Dispose();
        else
            loading.ContinueWith(t => t.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    Task<StudioAssets> Start(string folder)
    {
        var loading = Task.Run(() => Load(folder));
        loading.ContinueWith(t =>
        {
            lock (_lock)
                if (_disposed || _loading != t)
                    return;
            try
            {
                Ready?.Invoke();
            }
            catch (Exception e)
            {
                _log.Write($"Studio: showing the studio's art failed: {e.GetType().Name}: {e.Message}");
            }
        }, TaskContinuationOptions.OnlyOnRanToCompletion);
        return loading;
    }

    StudioAssets Load(string folder)
    {
        var watch = Stopwatch.StartNew();
        var romfs = Path.Combine(folder ?? "", "romfs");
        var rooted = !string.IsNullOrEmpty(folder) && Directory.Exists(romfs);

        PackTextures? pack = null;
        IReadOnlyList<string> mapNames = Array.Empty<string>();
        try
        {
            if (!rooted)
                throw new DirectoryNotFoundException($"{romfs} does not exist");
            try
            {
                mapNames = UiPack.Names(romfs).Where(n => n.StartsWith(MapIconPrefix, StringComparison.Ordinal) && !n.Contains(ShadowPart, StringComparison.Ordinal)).ToList();
            }
            catch (Exception e)
            {
                _log.Write($"Studio: the Common pack's texture names are unreadable ({Reason(e)}); map icons are drawn plain");
            }
            pack = UiPack.Textures(romfs, FrameNames.Concat(SheetArt.Names).Concat(Songs).Concat(mapNames).Concat(Hearts).Append(NpcDecoName));
        }
        catch (Exception e)
        {
            _log.Write($"Studio: the Common pack is unreadable ({Reason(e)}); its frames, songs, map icons and hearts are drawn plain");
        }

        var frames = new List<StudioFrame>();
        if (pack is not null)
            foreach (var name in FrameNames)
                if (FromPack(pack, name) is { } texture)
                {
                    try
                    {
                        frames.Add(new StudioFrame(name, MaskBitmap(texture)));
                    }
                    catch (Exception e)
                    {
                        _log.Write($"Studio: {name} unavailable: {Reason(e)}; drawn plain");
                    }
                }

        Bitmap? npcDeco = null;
        if (pack is not null && FromPack(pack, NpcDecoName) is { } deco)
        {
            try
            {
                npcDeco = Trimmed(ColourBgra(deco), deco.Width, deco.Height, NpcDecoName);
            }
            catch (Exception e)
            {
                _log.Write($"Studio: {NpcDecoName} unavailable: {Reason(e)}; the NPC caption draws without its ornaments");
            }
        }

        var items = new List<StudioStamp>();
        var rupees = new List<StudioStamp>();
        string[] files = Array.Empty<string>();
        try
        {
            if (!rooted)
                throw new DirectoryNotFoundException($"{romfs} does not exist");
            files = Directory.GetFiles(Path.Combine(romfs, IconFolder), "*" + Suffix)
                .Select(f => Path.GetFileName(f)[..^Suffix.Length])
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception e)
        {
            _log.Write($"Studio: the item icons are unreadable ({Reason(e)}); items and rupees are drawn plain");
        }
        var itemNames = files.Where(n => !n.StartsWith(RupeePrefix, StringComparison.Ordinal) && !n.EndsWith(PouchSuffix, StringComparison.Ordinal)).ToArray();
        var rupeeNames = files.Length == 0 ? Array.Empty<string>() : Rupees;
        var icons = new ConcurrentDictionary<string, StudioStamp>(StringComparer.Ordinal);
        Parallel.ForEach(itemNames.Select(n => (ItemFamily, n)).Concat(rupeeNames.Select(n => (RupeeFamily, n))), pair =>
        {
            var (family, name) = pair;
            try
            {
                var texture = Bntx.Read(Zs.Read(Path.Combine(romfs, IconFolder, name + Suffix)));
                icons[name] = new StudioStamp(family, name, Display(name), Trimmed(ColourBgra(texture), texture.Width, texture.Height, name));
            }
            catch (Exception e)
            {
                _log.Write($"Studio: {name} unavailable: {Reason(e)}; drawn plain");
            }
        });
        foreach (var name in itemNames)
            if (icons.TryGetValue(name, out var stamp))
                items.Add(stamp);
        foreach (var name in rupeeNames)
            if (icons.TryGetValue(name, out var stamp))
                rupees.Add(stamp);

        var songs = new List<StudioStamp>();
        var mapIcons = new List<StudioStamp>();
        var hearts = new List<StudioStamp>();
        SheetArt? sheet = null;
        if (pack is not null)
        {
            sheet = SheetArt.Build(pack, (name, e) => _log.Write($"Studio: {name} unavailable: {Reason(e)}; the ocarina's sheet draws it plain"));
            songs.AddRange(PackStamps(pack, SongFamily, Songs));
            mapIcons.AddRange(PackStamps(pack, MapIconFamily, mapNames));
            hearts.AddRange(PackStamps(pack, HeartFamily, Hearts));
        }
        pack = null;

        var code = _names.LanguageCode;
        var fellBack = false;
        var bosses = new Dictionary<string, StudioStamp>(StringComparer.Ordinal);
        var bossFolder = Path.Combine(romfs, BossFolder);
        if (!rooted || !Directory.Exists(bossFolder))
            _log.Write($"Studio: {bossFolder} does not exist; the boss cards are drawn plain");
        else
            foreach (var boss in BossNames)
            {
                var id = BossPrefix + boss;
                try
                {
                    var language = code;
                    if (!File.Exists(Path.Combine(bossFolder, $"{id}_{language}{Suffix}")))
                    {
                        language = Fallback;
                        if (code != Fallback)
                            fellBack = true;
                    }
                    var body = ReadMask(Path.Combine(bossFolder, $"{id}_{language}{Suffix}"));
                    var shadow = ReadMask(Path.Combine(bossFolder, $"{id}_Sh_{language}{Suffix}"));
                    bosses[id] = new StudioStamp(BossFamily, id, Display(id), BossCard(body, shadow, id));
                }
                catch (Exception e)
                {
                    _log.Write($"Studio: the {id} card unavailable: {Reason(e)}; drawn plain");
                }
            }

        var dictionary = ModelDictionary(folder ?? "", rooted, out var dictionaryFailure);
        var faces = LoadFaces(folder ?? "", dictionary, dictionaryFailure);
        var rupeeModels = LoadRupeeModels(romfs, dictionary, dictionaryFailure, rupees);

        var families = new List<StudioFamily>
        {
            new(ItemFamily, items),
            new(RupeeFamily, rupees),
            new(HeartFamily, hearts),
            new(MapIconFamily, mapIcons),
            new(SongFamily, songs),
            new(BossFamily, BossNames.Select(b => BossPrefix + b).Where(bosses.ContainsKey).Select(id => bosses[id]).ToList())
        };
        var fallback = fellBack ? $" ({Fallback} for {code})" : "";
        var faceCount = new[] { faces.GlyphDeco, faces.GlyphPlain, faces.MedalNumber }.Count(f => f is not null);
        var models = rupeeModels is null ? "no rupee model" : $"the rupee models in {rupeeModels.Tints.Count} colour(s)";
        _log.Write($"Studio: {frames.Count} of {FrameNames.Length} frame(s), {faceCount} of {FaceFiles.Length} face(s), {items.Count} item(s), {rupees.Count} rupee(s), {models}, {songs.Count} song(s), {sheet?.Count ?? 0} of {SheetArt.Total} ocarina sheet piece(s), {mapIcons.Count} map icon(s), {hearts.Count} heart(s) and {bosses.Count} of {BossNames.Length} boss card(s){fallback} read from the game's install in {watch.ElapsedMilliseconds} ms");
        MemoryTrim.Soon();
        return new StudioAssets(frames, families, bosses, faces, rupeeModels, sheet, npcDeco);
    }

    static byte[]? ModelDictionary(string folder, bool rooted, out string? failure)
    {
        failure = null;
        try
        {
            if (!rooted)
                failure = $"{Path.Combine(folder, "romfs")} does not exist";
            else if (Zs.Dictionary(folder, Zs.Common) is { } dictionary)
                return dictionary;
            else
                failure = $"ZsDic.pack.zs holds no {Zs.Common}";
        }
        catch (Exception e)
        {
            failure = Reason(e);
        }
        return null;
    }

    RupeeModels? LoadRupeeModels(string romfs, byte[]? dictionary, string? failure, IReadOnlyList<StudioStamp> rupees)
    {
        try
        {
            if (dictionary is null)
                throw new InvalidDataException(failure ?? $"no {Zs.Common}");
            using var decompressor = Zs.With(dictionary);
            RupeeMesh Mesh(string file) => RupeeMesh.Parse(decompressor.Unwrap(File.ReadAllBytes(Path.Combine(romfs, ModelFolder, file))).ToArray());
            var body = Mesh(RupeeModel);
            var gold = Mesh(GoldRupeeModel);
            var tints = new Dictionary<string, RupeeTint>(StringComparer.Ordinal);
            foreach (var stamp in rupees)
            {
                try
                {
                    tints[stamp.Name] = RupeeMesh.Tint(stamp.Bitmap);
                }
                catch (Exception e)
                {
                    _log.Write($"Studio: the {stamp.Name} colour unavailable: {Reason(e)}; that rupee is drawn flat");
                }
            }
            return new RupeeModels(body, gold, tints);
        }
        catch (Exception e)
        {
            _log.Write($"Studio: the rupee models unavailable: {Reason(e)}; the rupees are drawn flat");
            return null;
        }
    }

    StudioFaces LoadFaces(string folder, byte[]? dictionary, string? failure)
    {
        var found = new FontFamily?[FaceFiles.Length];
        for (var i = 0; i < FaceFiles.Length; i++)
        {
            var (file, family) = FaceFiles[i];
            try
            {
                if (failure is not null)
                    throw new InvalidDataException(failure);
                found[i] = Face(Path.Combine(folder, "romfs"), dictionary!, file, family);
            }
            catch (Exception e)
            {
                _log.Write($"Studio: {file} unavailable: {Reason(e)}; drawn in the kit's face");
            }
        }
        return new StudioFaces(found[0], found[1], found[2]);
    }

    static FontFamily Face(string romfs, byte[] dictionary, string file, string family)
    {
        lock (FaceLock)
            if (Faces.TryGetValue(file, out var known))
                return known.Families[0];
        using var decompressor = Zs.With(dictionary);
        var font = KitArt.Unwrap(decompressor.Unwrap(File.ReadAllBytes(Path.Combine(romfs, Scalable, file + FontSuffix))).ToArray());
        lock (FaceLock)
        {
            if (Faces.TryGetValue(file, out var known))
                return known.Families[0];
            var collection = new PrivateFontCollection();
            var memory = Marshal.AllocHGlobal(font.Length);
            Marshal.Copy(font, 0, memory, font.Length);
            collection.AddMemoryFont(memory, font.Length);
            if (collection.Families.Length != 1 || collection.Families[0].Name != family)
                throw new InvalidDataException($"the face does not name itself {family}");
            Faces[file] = collection;
            return collection.Families[0];
        }
    }

    string Display(string name) => _names.Find(name) ?? name;

    BntxTexture? FromPack(PackTextures pack, string name)
    {
        try
        {
            return pack.Find(name);
        }
        catch (Exception e)
        {
            _log.Write($"Studio: {name} unavailable: {Reason(e)}; drawn plain");
            return null;
        }
    }

    IEnumerable<StudioStamp> PackStamps(PackTextures pack, string family, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            StudioStamp? stamp = null;
            try
            {
                if (FromPack(pack, name) is { } texture)
                    stamp = new StudioStamp(family, name, Display(name), Trimmed(ColourBgra(texture), texture.Width, texture.Height, name));
            }
            catch (Exception e)
            {
                _log.Write($"Studio: {name} unavailable: {Reason(e)}; drawn plain");
            }
            if (stamp is not null)
                yield return stamp;
        }
    }

    static (byte[] Mask, int Width, int Height) ReadMask(string path)
    {
        var texture = Bntx.Read(Zs.Read(path));
        return (Bntx.DecodeMask(texture), texture.Width, texture.Height);
    }

    static Bitmap MaskBitmap(BntxTexture texture)
    {
        var mask = Bntx.DecodeMask(texture);
        var bgra = new byte[mask.Length * 4];
        for (var i = 0; i < mask.Length; i++)
        {
            bgra[i * 4] = 255;
            bgra[i * 4 + 1] = 255;
            bgra[i * 4 + 2] = 255;
            bgra[i * 4 + 3] = mask[i];
        }
        return KitArt.ToBitmap(bgra, texture.Width, texture.Height);
    }

    static byte[] ColourBgra(BntxTexture texture)
    {
        if (texture.Kind == TextureKind.Bc4)
        {
            var mask = Bntx.DecodeMask(texture);
            var grey = new byte[mask.Length * 4];
            for (var i = 0; i < mask.Length; i++)
            {
                grey[i * 4] = 255;
                grey[i * 4 + 1] = 255;
                grey[i * 4 + 2] = 255;
                grey[i * 4 + 3] = mask[i];
            }
            return grey;
        }
        var rgba = Bntx.Decode(texture).Rgba;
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

    static Bitmap BossCard((byte[] Mask, int Width, int Height) body, (byte[] Mask, int Width, int Height) shadow, string name)
    {
        if (body.Width != shadow.Width || body.Height != shadow.Height)
            throw new InvalidDataException($"{name}: the body is {body.Width} × {body.Height} but its shadow {shadow.Width} × {shadow.Height}");
        var width = body.Width;
        var height = body.Height;
        var bgra = new byte[width * height * 4];
        var text = Kit.Text;
        var strip = Kit.Strip;
        for (var i = 0; i < width * height; i++)
        {
            var sa = shadow.Mask[i] / 255f * ShadowAlpha;
            var ba = body.Mask[i] / 255f;
            var a = ba + sa * (1 - ba);
            if (a <= 0)
                continue;
            float Mix(byte top, byte under) => (top * ba + under * sa * (1 - ba)) / a;
            bgra[i * 4] = (byte)Math.Round(Mix(text.B, strip.B));
            bgra[i * 4 + 1] = (byte)Math.Round(Mix(text.G, strip.G));
            bgra[i * 4 + 2] = (byte)Math.Round(Mix(text.R, strip.R));
            bgra[i * 4 + 3] = (byte)Math.Round(a * 255);
        }
        return Trimmed(bgra, width, height, name);
    }

    static Bitmap Trimmed(byte[] bgra, int width, int height, string name)
    {
        var opaque = KitArt.Opaque(name, bgra, width, height);
        var (w, h) = (opaque.Width, opaque.Height);
        var trimmed = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(bgra, ((opaque.Top + y) * width + opaque.Left) * 4, trimmed, y * w * 4, w * 4);
        return KitArt.ToBitmap(trimmed, w, h);
    }

    static string Reason(Exception e) => e is InvalidDataException or FileNotFoundException or DirectoryNotFoundException
        ? e.Message
        : $"{e.GetType().Name}: {e.Message}";
}
