using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace OcarinaNotes;

public enum ClerkTextureFormat
{
    Rgba8,
    Bc4,
    Bc7
}

public sealed record ClerkTexture(string Name, int Width, int Height, ClerkTextureFormat Format, bool Srgb, byte[] Data);

public sealed record GameModel(BfresModel Model, IReadOnlyDictionary<string, ClerkTexture> Textures, IReadOnlySet<int> Drawn);

public sealed record Clerk(BfresModel Model, IReadOnlyDictionary<string, BfresClip> Clips, IReadOnlyDictionary<string, ClerkTexture> Textures, IReadOnlySet<int> Drawn)
{
    public GameModel Look => new(Model, Textures, Drawn);
}

public sealed record Creature(BfresModel Model, IReadOnlyDictionary<string, BfresClip> Clips, IReadOnlyDictionary<string, ClerkTexture> Textures, IReadOnlySet<int> Drawn)
{
    public GameModel Look => new(Model, Textures, Drawn);
}

public static class ClerkAssets
{
    public const string RupeeBody = "Obj_Rupee_Body_Alb";
    const string ShutterTexture = "CmnTex_Etc_ShadowTemple_Shutter_B_Alb";
    const float ShutterStrip = 0.17f;
    static readonly (string File, string Whose)[] Wallets =
    {
        ("Item_Wallet_Medium.Item_Wallet_Medium.bfres.zs", "the adult's wallet"),
        ("Item_Wallet_Large.Item_Wallet_Large.bfres.zs", "the giant's wallet")
    };
    static readonly string[] Read = { "_a0", "_a1", "_n0", "_rgh0", "_ao0", "_mt0", "_gn3", "_e0" };
    static readonly string[] Required = { "_a0", "_e0", "_gn3" };

    public static Task<Clerk?> Load(string folder, ClerkCast cast, Logger log) => Task.Run(() =>
    {
        try
        {
            return Build(folder, cast, log);
        }
        catch (Exception e)
        {
            log.Write($"Playground: {cast.Who} unavailable: {e.GetType().Name}: {e.Message}; the counter stands empty");
            return null;
        }
        finally
        {
            MemoryTrim.Soon();
        }
    });

    public static Task<GameModel?> LoadWallet(string folder, int look, Logger log) => Task.Run(() =>
    {
        var (file, whose) = Wallets[look];
        try
        {
            var watch = Stopwatch.StartNew();
            var romfs = Romfs(folder);
            BfresModel model;
            using (var decompressor = Zs.Reader(folder, Zs.Common))
                model = BfresModel.Parse(decompressor.Unwrap(File.ReadAllBytes(Path.Combine(romfs, "Model", file))).ToArray());
            var made = Look(model, romfs, log, whose + "'s");
            log.Write($"Playground: {whose} read from the install in {watch.ElapsedMilliseconds} ms: {model.Shapes.Count} shapes, {made.Textures.Count} textures");
            return made;
        }
        catch (Exception e)
        {
            log.Write($"Playground: {whose} unavailable: {e.GetType().Name}: {e.Message}; the table does without it");
            return null;
        }
        finally
        {
            MemoryTrim.Soon();
        }
    });

    public static Task<Creature?> LoadCreature(string folder, string modelFile, IReadOnlyList<(string File, string Prefix)> animations, string whose, Logger log) => Task.Run(() =>
    {
        try
        {
            var watch = Stopwatch.StartNew();
            var romfs = Romfs(folder);
            BfresModel model;
            var clips = new Dictionary<string, BfresClip>(StringComparer.Ordinal);
            using (var decompressor = Zs.Reader(folder, Zs.Common))
            {
                model = BfresModel.Parse(decompressor.Unwrap(File.ReadAllBytes(Path.Combine(romfs, "Model", modelFile))).ToArray());
                foreach (var (file, prefix) in animations)
                {
                    var path = Path.Combine(romfs, "Model", file);
                    if (!File.Exists(path))
                    {
                        log.Write($"Playground: {whose} {file} is not in the install; it does without those clips");
                        continue;
                    }
                    foreach (var clip in BfresAnimation.Parse(decompressor.Unwrap(File.ReadAllBytes(path)).ToArray()))
                        clips[prefix + clip.Name] = clip with { Name = prefix + clip.Name };
                }
            }
            var look = Look(model, romfs, log, whose + "'s");
            log.Write($"Playground: {whose} read from the install in {watch.ElapsedMilliseconds} ms: {model.Shapes.Count} shapes, {model.Bones.Count} bones, {look.Textures.Count} textures, {clips.Count} clips");
            return new Creature(model, clips, look.Textures, look.Drawn);
        }
        catch (Exception e)
        {
            log.Write($"Playground: {whose} unavailable: {e.GetType().Name}: {e.Message}; the table does without it");
            return null;
        }
        finally
        {
            MemoryTrim.Soon();
        }
    });

    public static Task<Bitmap?> LoadShutter(string folder, Logger log) => Task.Run(() =>
    {
        try
        {
            var path = Path.Combine(Romfs(folder), "Tex", ShutterTexture + ".bntx.zs");
            var (texture, _) = Texture(Bntx.FirstMip(Zs.Read(path)), ShutterTexture);
            if (texture.Format != ClerkTextureFormat.Rgba8)
                throw new InvalidDataException("not a colour texture");
            var strip = Math.Max(1, (int)(texture.Width * ShutterStrip));
            var slat = new Bitmap(texture.Height, strip, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data = slat.LockBits(new Rectangle(0, 0, slat.Width, slat.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, slat.PixelFormat);
            try
            {
                var row = new byte[slat.Width * 4];
                for (var y = 0; y < slat.Height; y++)
                {
                    for (var x = 0; x < slat.Width; x++)
                    {
                        var at = (x * texture.Width + y) * 4;
                        row[x * 4] = texture.Data[at + 2];
                        row[x * 4 + 1] = texture.Data[at + 1];
                        row[x * 4 + 2] = texture.Data[at];
                        row[x * 4 + 3] = 255;
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
                }
            }
            finally
            {
                slat.UnlockBits(data);
            }
            return slat;
        }
        catch (Exception e)
        {
            log.Write($"Playground: the shutter's {ShutterTexture} unavailable: {e.GetType().Name}: {e.Message}; the shutter is drawn plain");
            return null;
        }
        finally
        {
            MemoryTrim.Soon();
        }
    });

    static string Romfs(string folder)
    {
        var romfs = Path.Combine(folder ?? "", "romfs");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(romfs))
            throw new DirectoryNotFoundException($"{romfs} does not exist");
        return romfs;
    }

    static Clerk Build(string folder, ClerkCast cast, Logger log)
    {
        var watch = Stopwatch.StartNew();
        var romfs = Romfs(folder);
        var wanted = cast.Clips.ToHashSet(StringComparer.Ordinal);
        BfresModel model;
        var clips = new Dictionary<string, BfresClip>(StringComparer.Ordinal);
        using (var decompressor = Zs.Reader(folder, Zs.Common))
        {
            model = BfresModel.Parse(decompressor.Unwrap(File.ReadAllBytes(Path.Combine(romfs, "Model", $"{cast.Model}.{cast.Model}.bfres.zs"))).ToArray());
            foreach (var file in cast.Animations)
            {
                var path = Path.Combine(romfs, "Model", file + ".anim.bfres.zs");
                if (!File.Exists(path))
                {
                    log.Write($"Playground: {cast.Who}'s {file} is not in the install; the clerk does without those clips");
                    continue;
                }
                foreach (var clip in BfresAnimation.Parse(decompressor.Unwrap(File.ReadAllBytes(path)).ToArray(), wanted.Contains))
                    clips[clip.Name] = clip;
            }
        }
        foreach (var missing in wanted.Where(n => !clips.ContainsKey(n)))
            log.Write($"Playground: {cast.Who}'s {missing} clip is not in the install; the clerk does without it");
        var look = Look(model, romfs, log, cast.Who + "'s");
        var decoded = look.Textures.Values.Sum(t => (long)t.Data.Length) / 1048576.0;
        log.Write(string.Create(CultureInfo.InvariantCulture,
            $"Playground: {cast.Who} read from the install in {watch.ElapsedMilliseconds} ms: {model.Shapes.Count} shapes, {model.Shapes.Sum(sh => sh.Positions.Length)} vertices, {model.Bones.Count} bones, {model.MatrixBones.Length} matrices, {look.Textures.Count} textures ({decoded:0.0} MB decoded), {clips.Count} clips"));
        if (model.MatrixBones.Length > ModelRenderer.Matrices)
            log.Write($"Playground: {cast.Who} skins with {model.MatrixBones.Length} matrices, more than the {ModelRenderer.Matrices} the renderer holds");
        return new Clerk(model, clips, look.Textures, look.Drawn);
    }

    static GameModel Look(BfresModel model, string romfs, Logger log, string whose)
    {
        var wanted = model.Materials.SelectMany(m => Read.Where(m.Samplers.ContainsKey).Select(s => m.Samplers[s])).Distinct(StringComparer.Ordinal).ToList();
        var textures = new ConcurrentDictionary<string, ClerkTexture>(StringComparer.Ordinal);
        Parallel.ForEach(wanted, name =>
        {
            try
            {
                var path = Path.Combine(romfs, "Tex", name + ".bntx.zs");
                if (!File.Exists(path))
                    throw new FileNotFoundException("no Tex/ file");
                var (texture, errors) = Texture(Bntx.FirstMip(Zs.Read(path)), name);
                textures[name] = texture;
                if (errors > 0)
                    log.Write($"Playground: {whose} {name} holds {errors} block(s) the decoder could not read");
            }
            catch (Exception e)
            {
                log.Write($"Playground: {whose} {name} unavailable: {e.Message}");
            }
        });

        var drawn = new HashSet<int>();
        for (var i = 0; i < model.Materials.Count; i++)
        {
            var material = model.Materials[i];
            var key = Required.FirstOrDefault(material.Samplers.ContainsKey);
            if (key is not null && textures.ContainsKey(material.Samplers[key]))
                drawn.Add(i);
            else
                log.Write($"Playground: {whose} {material.Name} has no texture to draw with; it is left out");
        }
        if (drawn.Count == 0)
            throw new InvalidDataException("no material can be drawn");
        return new GameModel(model, new Dictionary<string, ClerkTexture>(textures, StringComparer.Ordinal), drawn);
    }

    static (ClerkTexture, int) Texture(BntxTexture texture, string name)
    {
        var srgb = Bntx.IsSrgb(texture.Format);
        switch (texture.Kind)
        {
            case TextureKind.Astc:
                var decoded = Bntx.Decode(texture);
                return (new ClerkTexture(name, texture.Width, texture.Height, ClerkTextureFormat.Rgba8, srgb, decoded.Rgba), decoded.ErrorBlocks);
            case TextureKind.Bc1:
                return (new ClerkTexture(name, texture.Width, texture.Height, ClerkTextureFormat.Rgba8, srgb, Bntx.DecodeBc1(texture)), 0);
            case TextureKind.Bc4:
                return (new ClerkTexture(name, texture.Width, texture.Height, ClerkTextureFormat.Bc4, false, Bntx.Deswizzle(texture)), 0);
            case TextureKind.Bc7:
                return (new ClerkTexture(name, texture.Width, texture.Height, ClerkTextureFormat.Bc7, srgb, Bntx.Deswizzle(texture)), 0);
            default:
                throw new InvalidDataException($"format 0x{texture.Format:x4} is not one the clerk is drawn with");
        }
    }
}
