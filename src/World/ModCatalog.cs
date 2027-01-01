using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZstdSharp;

namespace OcarinaNotes;

public enum ModState
{
    On,
    Off,
    Removed
}

public enum ModVerdict
{
    Allowed,
    NotAllowed,
    Ours,
    Seed
}

public sealed record SeedMeta(string? Seed, string? Settings, string? Preset, string? Ootrr, DateTime Made, bool Multiworld);

public sealed record ModFolder(string Name, string Path, ModState State, string? Title, string? Author, ModVerdict Verdict, string? Why, SeedMeta? Seed)
{
    public string? Id { get; init; }

    public string Shown => Title is { Length: > 0 } title ? title : Name.TrimStart('-', '_', '~');
}

public sealed record ChestChange(ulong Key, string? Vanilla, string? Seeded, bool Progressive);

public sealed record SeedFacts(IReadOnlySet<uint> Rows, IReadOnlyList<ChestChange> Chests);

public sealed class ModCatalog
{
    public const string RemovedFolder = ".removed";
    const string Manifest = "triforce_mod.json";
    const string Rando = "triforce_rando.json";
    const string TablePath = "GameData/GameDataList.Product.110.byml.zs";
    const int Depth = 4;
    const string ChestPrefix = "Obj_TBox_";
    const string Progressive = "OOTRR_Prog";
    static readonly string[] SeedFiles = { Path.Combine("ootrr", "seed.ootrr"), "Seed.ootrr" };
    static readonly HashSet<string> AllowedTops = new(StringComparer.OrdinalIgnoreCase)
    {
        "Model", "Tex", "Sound", "Voice", "Effect", "Font2", "UI", "Layout2Shader", "Shader", "Movie", "Mals", "ELink2", "SLink2", "Env",
        "CameraAnimation", "Bake", "PreComputedCulling", "TerrainArc", "Foliage", "AS", "AnimationEvent", "agl", "Lib"
    };
    static readonly Regex SeedToml = new("description\\s*=\\s*\"OOTRR randomizer seed", RegexOptions.CultureInvariant);

    static readonly Regex ModId = new("^\\s*id\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.CultureInvariant);

    readonly Logger _log;
    readonly Func<IReadOnlyList<string>> _roots;
    readonly Func<string> _game;
    readonly Func<GameSource> _source;
    readonly Func<IReadOnlyList<string>> _extra;
    readonly object _lock = new();
    readonly Dictionary<string, (long Stamp, int Count, ModVerdict Verdict, string? Why)> _verdicts = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTime Made, SeedFacts Facts)> _facts = new(StringComparer.OrdinalIgnoreCase);
    string? _told;
    bool _loaded;
    (string Source, IReadOnlyDictionary<ulong, string?> Chests)? _vanilla;
    (string Source, IReadOnlySet<uint> Hashes)? _vanillaRows;

    public ModCatalog(Logger log, Func<string> game, Func<IReadOnlyList<string>> roots, Func<GameSource> source, Func<IReadOnlyList<string>> extra)
    {
        _log = log;
        _game = game;
        _roots = roots;
        _source = source;
        _extra = extra;
    }

    static string CachePath => System.IO.Path.Combine(DataDir.Notes, "mods.json");

    public IReadOnlyList<ModFolder> Read()
    {
        LoadCache();
        var found = new List<ModFolder>();
        var roots = new List<string>();
        roots.AddRange(_roots());
        roots.AddRange(_extra().Where(r => !string.IsNullOrWhiteSpace(r)));
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;
            Walk(root, "", 0, ModState.On, found);
            var removed = System.IO.Path.Combine(root, RemovedFolder);
            if (Directory.Exists(removed))
                foreach (var folder in Directory.EnumerateDirectories(removed).Order(StringComparer.OrdinalIgnoreCase))
                    if (Describe(folder, System.IO.Path.GetFileName(folder), ModState.Removed) is { } mod)
                        found.Add(mod);
        }
        SaveCache();
        var told = string.Join("; ", found.Where(m => m.Verdict != ModVerdict.Seed).Select(m => $"{m.Name} ({m.State.ToString().ToLowerInvariant()}): {Said(m)}"))
            + $" | {found.Count(m => m.Verdict == ModVerdict.Seed)} seed(s)";
        if (told != _told)
        {
            _told = told;
            foreach (var mod in found)
                _log.Write(mod.Verdict == ModVerdict.Seed
                    ? $"Mods: {mod.Name} ({mod.State.ToString().ToLowerInvariant()}) is a seed: {mod.Seed?.Seed}, OOTRR {mod.Seed?.Ootrr ?? "?"}, made {mod.Seed?.Made.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC{(mod.Seed?.Multiworld == true ? ", multiworld" : "")}"
                    : $"Mods: {mod.Name} ({mod.State.ToString().ToLowerInvariant()}): {Said(mod)}");
        }
        return found;
    }

    static string Said(ModFolder mod) => mod.Verdict switch
    {
        ModVerdict.Allowed => "allowed",
        ModVerdict.Ours => "allowed (Ocarina Notes' own)",
        _ => $"not allowed ({mod.Why})"
    };

    void Walk(string folder, string prefix, int depth, ModState state, List<ModFolder> found)
    {
        IEnumerable<string> children;
        try
        {
            children = Directory.EnumerateDirectories(folder).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var child in children)
        {
            var name = System.IO.Path.GetFileName(child);
            if (name.StartsWith('.'))
                continue;
            var childState = state == ModState.On && name[0] is '-' or '_' ? ModState.Off : state;
            var shown = prefix.Length == 0 ? name : $"{prefix}/{name}";
            if (Describe(child, shown, childState) is { } mod)
                found.Add(mod);
            else if (depth + 1 < Depth)
                Walk(child, shown, depth + 1, childState, found);
        }
    }

    ModFolder? Describe(string folder, string name, ModState state) =>
        Read(folder, name, state) is { } mod ? mod with { Id = IdOf(folder) } : null;

    static string? IdOf(string folder)
    {
        try
        {
            var path = System.IO.Path.Combine(folder, "mod.toml");
            return File.Exists(path) && ModId.Match(File.ReadLines(path).TakeWhile(l => !l.TrimStart().StartsWith('[')).FirstOrDefault(l => ModId.IsMatch(l)) ?? "") is { Success: true } id ? id.Groups[1].Value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    ModFolder? Read(string folder, string name, ModState state)
    {
        var seed = SeedOf(folder);
        var isMod = seed is not null || new[] { "romfs", "exefs", "cheats" }.Any(d => Directory.Exists(System.IO.Path.Combine(folder, d)));
        if (!isMod)
            return null;
        var (title, author) = ManifestOf(folder);
        if (seed is not null)
            return new ModFolder(name, folder, state, title, author, ModVerdict.Seed, null, seed);
        if (IsOurs(folder))
            return new ModFolder(name, folder, state, title, author, ModVerdict.Ours, null, null);
        var (verdict, why) = Verdict(folder);
        return new ModFolder(name, folder, state, title, author, verdict, why, null);
    }

    bool IsOurs(string folder)
    {
        if (_game() is not { Length: > 0 } game)
            return false;
        var full = System.IO.Path.GetFullPath(folder).TrimEnd('\\');
        return new[] { TabMod.Folder, TabMod.OffFolder, TabMod.ProbeFolder }
            .Any(own => string.Equals(full, System.IO.Path.GetFullPath(System.IO.Path.Combine(game, own)).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    static (string? Title, string? Author) ManifestOf(string folder)
    {
        try
        {
            var path = System.IO.Path.Combine(folder, Manifest);
            if (!File.Exists(path))
                return (null, null);
            var node = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            return (node?["name"]?.GetValue<string>(), node?["author"]?.GetValue<string>());
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
            return (null, null);
        }
    }

    static SeedMeta? SeedOf(string folder)
    {
        var rando = System.IO.Path.Combine(folder, Rando);
        var seedFile = SeedFiles.Select(f => System.IO.Path.Combine(folder, f)).FirstOrDefault(File.Exists);
        var marked = File.Exists(rando) || seedFile is not null || File.Exists(System.IO.Path.Combine(folder, "Spoiler.txt"));
        var toml = System.IO.Path.Combine(folder, "mod.toml");
        if (!marked && File.Exists(toml))
        {
            try
            {
                marked = SeedToml.IsMatch(File.ReadAllText(toml));
            }
            catch (IOException)
            {
            }
        }
        if (!marked)
            return null;
        string? seed = null, settings = null, preset = null, ootrr = null;
        DateTime? made = null;
        try
        {
            if (File.Exists(rando) && JsonNode.Parse(File.ReadAllText(rando))?.AsObject() is { } r)
            {
                seed = Text(r["seed"]);
                settings = Text(r["settings"]);
                preset = Text(r["preset"]);
                ootrr = Text(r["ootrr"]);
                if (Text(r["made"]) is { } stamp && DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when))
                    made = when;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
        }
        try
        {
            if (seedFile is not null && JsonNode.Parse(File.ReadAllText(seedFile))?.AsObject() is { } s)
            {
                seed ??= Text(s["seed"]);
                settings ??= Text(s["settings"]) ?? Text(s["settings_string"]);
                if (ootrr is null && Text(s["generator"]) is { } generator)
                    ootrr = generator.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
        }
        made ??= File.GetLastWriteTimeUtc(seedFile ?? (File.Exists(rando) ? rando : folder));
        var bare = System.IO.Path.GetFileName(folder).TrimStart('-', '_', '~');
        var multiworld = bare.StartsWith("Archipelia", StringComparison.OrdinalIgnoreCase);
        if (seed is null && bare.StartsWith("Randomizer ", StringComparison.OrdinalIgnoreCase))
            seed = bare["Randomizer ".Length..];
        return new SeedMeta(seed, settings, preset, ootrr, DateTime.SpecifyKind(made.Value, DateTimeKind.Utc), multiworld);
    }

    static string? Text(JsonNode? node)
    {
        try
        {
            return node?.GetValue<string>() is { Length: > 0 } text ? text : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    (ModVerdict, string?) Verdict(string folder)
    {
        long stamp = 0;
        var count = 0;
        var files = new List<string>();
        foreach (var top in new[] { "romfs", "exefs", "cheats" })
        {
            var at = System.IO.Path.Combine(folder, top);
            if (!Directory.Exists(at))
                continue;
            foreach (var file in Directory.EnumerateFiles(at, "*", SearchOption.AllDirectories))
            {
                files.Add(file);
                count++;
                stamp = Math.Max(stamp, File.GetLastWriteTimeUtc(file).Ticks);
            }
        }
        var key = Key(folder);
        lock (_lock)
            if (_verdicts.TryGetValue(key, out var known) && known.Stamp == stamp && known.Count == count)
                return (known.Verdict, known.Why);
        var judged = Judge(folder, files);
        lock (_lock)
            _verdicts[key] = (stamp, count, judged.Item1, judged.Item2);
        return judged;
    }

    string Key(string folder)
    {
        var full = System.IO.Path.GetFullPath(folder).TrimEnd('\\');
        if (_game() is not { Length: > 0 } game)
            return full;
        var root = System.IO.Path.GetFullPath(game).TrimEnd('\\') + "\\";
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full[root.Length..] : full;
    }

    (ModVerdict, string?) Judge(string folder, List<string> files)
    {
        foreach (var file in files)
        {
            var parts = System.IO.Path.GetRelativePath(folder, file).Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            if (!string.Equals(parts[0], "romfs", StringComparison.OrdinalIgnoreCase))
                return (ModVerdict.NotAllowed, $"{parts[0]}: code");
            if (parts.Length < 3)
                return (ModVerdict.NotAllowed, $"romfs/{parts[^1]}");
            var top = parts[1];
            if (string.Equals(top, "Pack", StringComparison.OrdinalIgnoreCase))
            {
                if (JudgePack(file, string.Join('/', parts.Skip(1))) is { } why)
                    return (ModVerdict.NotAllowed, why);
                continue;
            }
            if (!AllowedTops.Contains(top))
                return (ModVerdict.NotAllowed, $"romfs/{top}");
        }
        return (ModVerdict.Allowed, null);
    }

    string? JudgePack(string file, string inRomfs)
    {
        try
        {
            var source = _source();
            var mine = Sarc.Map(Zs.Unwrap(_source(), File.ReadAllBytes(file)) ?? throw new InvalidDataException("not readable"));
            var theirs = source.Has(inRomfs) && Zs.Unwrap(source, source.Read(inRomfs)) is { } plain ? Sarc.Map(plain) : new Dictionary<string, byte[]>();
            foreach (var (entry, bytes) in mine)
            {
                if (theirs.TryGetValue(entry, out var same) && same.AsSpan().SequenceEqual(bytes))
                    continue;
                var top = entry.Split('/')[0];
                if (!entry.Contains('/') || !AllowedTops.Contains(top))
                    return $"romfs/{inRomfs}: {top}";
            }
            return null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or ZstdException)
        {
            return $"romfs/{inRomfs}: unreadable";
        }
    }

    public IReadOnlyDictionary<ulong, string?> VanillaChests()
    {
        var source = _source();
        lock (_lock)
            if (_vanilla is { } known && known.Source == source.Id)
                return known.Chests;
        var chests = new Dictionary<ulong, string?>();
        foreach (var (key, item, _) in Chests(source))
            chests.TryAdd(key, item);
        lock (_lock)
            _vanilla = (source.Id, chests);
        return chests;
    }

    public IReadOnlySet<uint> VanillaRows()
    {
        var source = _source();
        lock (_lock)
            if (_vanillaRows is { } known && known.Source == source.Id)
                return known.Hashes;
        var rows = TableRows(source.Read(TablePath), false);
        lock (_lock)
            _vanillaRows = (source.Id, rows);
        return rows;
    }

    public SeedFacts? Facts(ModFolder mod)
    {
        if (mod.Seed is not { } seed)
            return null;
        lock (_lock)
            if (_facts.TryGetValue(mod.Path, out var known) && known.Made == seed.Made)
                return known.Facts;
        try
        {
            var romfs = System.IO.Path.Combine(mod.Path, "romfs");
            var table = System.IO.Path.Combine(romfs, TablePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            var vanillaRows = VanillaRows();
            var rows = File.Exists(table) ? TableRows(File.ReadAllBytes(table), true).Where(h => !vanillaRows.Contains(h)).ToHashSet() : new HashSet<uint>();
            var vanilla = VanillaChests();
            var changes = new List<ChestChange>();
            var seen = new HashSet<ulong>();
            foreach (var (key, item, progressive) in Chests(new FolderFiles(romfs)))
            {
                if (!seen.Add(key) || !vanilla.TryGetValue(key, out var was) || was == item)
                    continue;
                changes.Add(new ChestChange(key, was, item, progressive));
            }
            var facts = new SeedFacts(rows, changes);
            lock (_lock)
                _facts[mod.Path] = (seed.Made, facts);
            _log.Write($"Mods: {mod.Name}: {rows.Count} saved row(s) added, {changes.Count} chest(s) changed");
            return facts;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _log.Write($"Mods: {mod.Name} could not be read as a seed: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    public IReadOnlySet<uint> Rows(ModFolder mod)
    {
        var table = System.IO.Path.Combine(mod.Path, "romfs", TablePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
        if (!File.Exists(table))
            return new HashSet<uint>();
        try
        {
            var vanilla = VanillaRows();
            return TableRows(File.ReadAllBytes(table), true).Where(h => !vanilla.Contains(h)).ToHashSet();
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            return new HashSet<uint>();
        }
    }

    HashSet<uint> TableRows(byte[] raw, bool savedOnly)
    {
        var plain = Zs.Unwrap(_source(), raw) ?? throw new InvalidDataException("the GameData table does not unwrap");
        var data = Byml.Map(Byml.Map(Byml.Read(plain))?.GetValueOrDefault("Data")) ?? throw new InvalidDataException("the GameData table has no Data");
        var rows = new HashSet<uint>();
        foreach (var (kind, list) in data)
        {
            if (kind == nameof(GameDataKind.Bool64bitKey))
                continue;
            foreach (var item in Byml.List(list) ?? Array.Empty<object?>())
            {
                if (Byml.Map(item) is not { } entry || entry.GetValueOrDefault("Hash") is not { } hash)
                    continue;
                if (savedOnly && Byml.Number(entry.GetValueOrDefault("SaveFileIndex")) != 0)
                    continue;
                rows.Add(hash switch { uint u => u, int i => unchecked((uint)i), ulong ul => unchecked((uint)ul), long l => unchecked((uint)l), _ => 0 });
            }
        }
        rows.Remove(0);
        return rows;
    }

    IEnumerable<(ulong Key, string? Item, bool Progressive)> Chests(GameSource within)
    {
        foreach (var file in within.List("Banc", true).Where(f => f.EndsWith(".bcett.byml.zs", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (Zs.Unwrap(_source(), within.Read(file)) is not { } plain)
                continue;
            foreach (var actor in Byml.List(Byml.Map(Byml.Read(plain))?.GetValueOrDefault("Actors")) ?? Array.Empty<object?>())
            {
                if (Byml.Map(actor) is not { } fields || fields.GetValueOrDefault("Gyaml") is not string gyaml || !gyaml.StartsWith(ChestPrefix, StringComparison.Ordinal))
                    continue;
                if (SceneData.HashOf(fields) is not { } key)
                    continue;
                var dynamic = Byml.Map(fields.GetValueOrDefault("Dynamic"));
                yield return (key, dynamic?.GetValueOrDefault("Drop__DropActor") as string, (dynamic?.GetValueOrDefault("GetEventName") as string)?.StartsWith(Progressive, StringComparison.Ordinal) == true);
            }
        }
    }

    void LoadCache()
    {
        lock (_lock)
        {
            if (_loaded)
                return;
            _loaded = true;
            try
            {
                if (!File.Exists(CachePath))
                    return;
                foreach (var (path, node) in JsonNode.Parse(File.ReadAllText(CachePath))!.AsObject())
                    if (node?.AsObject() is { } o && Enum.TryParse<ModVerdict>(o["verdict"]?.GetValue<string>(), out var verdict))
                        _verdicts[path] = (o["stamp"]?.GetValue<long>() ?? 0, o["count"]?.GetValue<int>() ?? 0, verdict, o["why"]?.GetValue<string>());
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
            {
                _log.Write($"Mods: the verdicts kept could not be read and are judged again: {e.Message}");
            }
        }
    }

    void SaveCache()
    {
        JsonObject record;
        lock (_lock)
        {
            record = new JsonObject();
            foreach (var (path, v) in _verdicts.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase))
                record[path] = new JsonObject { ["stamp"] = v.Stamp, ["count"] = v.Count, ["verdict"] = v.Verdict.ToString(), ["why"] = v.Why };
        }
        try
        {
            AtomicFile.Write(CachePath, record.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Write($"Mods: the verdicts could not be kept: {e.Message}");
        }
    }
}
