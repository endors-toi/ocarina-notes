using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public enum ItemKind
{
    Chest,
    HeartPiece,
    GoldSkulltula,
    DekuScrub,
    GossipStone,
    HiddenHole,
    SoftSoil
}

public sealed record MapItem(
    ulong Hash,
    ItemKind Kind,
    string Stage,
    double X,
    double Z,
    long? Room,
    IReadOnlyList<string>? Floors,
    uint? BoolFlag,
    ulong? KeyFlag)
{
    public bool InChest { get; init; }

    public bool Landmark => Kind is ItemKind.GossipStone or ItemKind.HiddenHole or ItemKind.DekuScrub;

    public bool Underground { get; init; }

    public int? Age { get; init; }

    public IReadOnlyList<ulong> OtherKeys { get; init; } = Array.Empty<ulong>();

    public bool HasFlag => BoolFlag is not null || KeyFlag is not null;
}

public sealed record MapFloor(string Token, long FloorNum, string? Texture, string? Mask);

public sealed record MapArea(
    int Index,
    string Label,
    IReadOnlyList<string> Stages,
    bool IsDungeon,
    bool ListOnly,
    double CameraX,
    double CameraZ,
    double Height,
    IReadOnlyDictionary<int, string> Ages,
    IReadOnlyList<MapFloor> Floors,
    IReadOnlyList<MapItem> Items)
{
    public string Folder => IsDungeon ? MapCatalog.DungeonFolder : MapCatalog.FieldFolder;

    public uint VisitFlag { get; } = Murmur3.Hash(MapCatalog.VisitPrefix + Label);

    public (double U, double V) ToTexture(double x, double z, int width, int height)
    {
        var scale = Height / (IsDungeon ? width : height);
        return (width / 2.0 + (x - CameraX) / scale, height / 2.0 + (z - CameraZ) / scale);
    }

    public MapFloor? Floor(string token) => Floors.FirstOrDefault(f => f.Token == token);
}

public sealed record ZoneArt(int Width, int Height, int Step, bool[] Drawn)
{
    public bool Covers(MapArea area, double x, double z)
    {
        var (u, v) = area.ToTexture(x, z, Width, Height);
        var (column, row) = ((int)Math.Floor(u) / Step, (int)Math.Floor(v) / Step);
        var columns = (Width + Step - 1) / Step;
        return u >= 0 && v >= 0 && column < columns && row < (Height + Step - 1) / Step && Drawn[row * columns + column];
    }
}

public sealed record MapCatalogData(
    IReadOnlyList<MapArea> Areas,
    IReadOnlyList<uint> BoolFlags,
    IReadOnlyList<ulong> KeyFlags,
    IReadOnlyDictionary<string, (int Area, int Age)> Stages,
    IReadOnlyDictionary<string, IReadOnlyList<(int Area, ZoneArt Art)>> Zones)
{
    public IReadOnlyList<uint> VisitFlags { get; } = Areas.Select(a => a.VisitFlag).Distinct().ToList();

    public IReadOnlyList<uint> AskedBools { get; } = BoolFlags.Concat(Areas.Select(a => a.VisitFlag)).Distinct().ToList();

    public (MapArea Area, int Age)? AreaOf(string? stage) =>
        stage is not null && Stages.TryGetValue(stage, out var found) ? (Areas[found.Area], found.Age) : null;

    public (MapArea Area, int Age)? AreaOf(string? stage, string? zone)
    {
        if (AreaOf(stage) is not { } host)
            return null;
        if (zone is not null && Zones.TryGetValue(stage!, out var zones))
            foreach (var (area, _) in zones)
                if (Areas[area].Label == zone)
                    return (Areas[area], host.Age);
        return host;
    }

    public (MapArea Area, int Age)? AreaAt(string? stage, double x, double z)
    {
        if (AreaOf(stage) is not { } host)
            return null;
        if (Zones.TryGetValue(stage!, out var zones))
            foreach (var (area, art) in zones)
                if (art.Covers(Areas[area], x, z))
                    return (Areas[area], host.Age);
        return host;
    }
}

public sealed class MapCatalog
{
    public const string FieldFolder = "UI/CustomTex/Map/Field";
    public const string VisitPrefix = "IsVisitLocation.";
    public const string DungeonFolder = "UI/CustomTex/Map/Dungeon";
    const string MenuPath = "Game/MapMenuInfo/MapMenuInfo.game__ui__MapMenuInfo.bgyml";
    const string CapturePath = "Game/MapCaptureInfo/MapCaptureInfo.game__MapCaptureInfo.bgyml";
    const string GameDataPath = "GameData/GameDataList.Product.110.byml.zs";
    const string TextureSuffix = ".bntx.zs";
    const string ChestPrefix = "Obj_TBox_";
    const string GoldSkulltula = "Enemy_Skulltula_Gold";
    const string BusinessScrub = "Enemy_Scrub_Business";
    const string ScrubFirstItem = "ScrubBusiness_ShopItemActorName0";
    const string HoleEntrance = "LookAttentionActor_HidingHoleEntrance";
    const string SoilPrefix = "Obj_SmallFarm_";
    const string SoilInsects = "DiveInsectGameData";
    const string SoilFlagPrefix = "Gimmick_MagicBeanSoil_";
    const string PlantedPrefix = "IsPlantedMagicBean_SmallFarm.";
    const string Childhood = "Sequence_IsChildhood";
    const double SameSpot = 2;
    const double HoleReach = 25;
    const double HoleFloorBelow = 6;
    const double HoleFloorAbove = 2;
    const double HoleDepth = 8;
    const string HoleExit = "HidingHole_Exit";
    const string Destination = "DestinationAnchor";
    const string OffsetAnchor = "MapIconOffsetAnchor";
    static readonly string[] GossipStones = { "Obj_GossipStone_A_01", "Obj_GossipStone_A_02" };
    const string HeartAnchor = "HeartPieceAnchor";
    const string HeartPath = "HeartPieceAnchor_GameDataPath";
    static readonly string[] Pieces = { "Obj_Heart_Piece", "Obj_GerudoValley_Heart_Piece" };
    static readonly string[] ListOnly = { "GerudoTrainingGround", "InsideGanonCastle" };
    static readonly string[] FloorTokens = { "B4", "B3", "B2", "B1", "1F", "2F", "3F", "4F", "5F" };
    const int FirstAboveGround = 4;
    const string LocationArea = "LocationArea";
    const int ZoneStep = 4;
    const byte ZoneDrawn = 128;

    readonly Logger _log;
    readonly object _lock = new();
    readonly Dictionary<(string Folder, string Name), DecodedTexture> _icons = new();
    readonly InstallLoad<MapCatalogData> _catalog;

    public event Action? Ready
    {
        add => _catalog.Ready += value;
        remove => _catalog.Ready -= value;
    }

    public MapCatalog(Logger log, string folder)
    {
        _log = log;
        _catalog = new(folder, Load, e => _log.Write($"Maps: showing the catalog failed: {e.GetType().Name}: {e.Message}"));
    }

    public MapCatalogData? Current => _catalog.Current;

    public void SetFolder(string folder) => _catalog.SetFolder(folder);

    public void Log(string message) => _log.Write(message);

    public string GameFolder => _catalog.Folder;

    public static string Token(long floorNum) => floorNum < 0 ? $"B{-floorNum}" : $"{floorNum + 1}F";

    public static long FloorNum(string token) => Array.IndexOf(FloorTokens, token) - FirstAboveGround;

    public DecodedTexture ReadTexture(string folder, string name, bool log = true)
    {
        var root = _catalog.Folder;
        var watch = Stopwatch.StartNew();
        var texture = Bntx.Read(Zs.Read(Path.Combine(root, "romfs", folder, name + TextureSuffix)));
        var decoded = Bntx.Decode(texture);
        if (log || decoded.ErrorBlocks > 0)
            _log.Write($"Maps: {name} decoded in {watch.ElapsedMilliseconds} ms ({decoded.Width} × {decoded.Height}{(decoded.ErrorBlocks > 0 ? $", {decoded.ErrorBlocks} block(s) the decoder could not read, shown magenta" : "")})");
        if (folder == FieldFolder)
            Reveal(name, decoded);
        return decoded;
    }

    void Reveal(string name, DecodedTexture decoded)
    {
        if (Current?.Areas.FirstOrDefault(a => MapReveal.Has(a.Label) && a.Ages.Values.Contains(name)) is not { } area)
            return;
        var watch = Stopwatch.StartNew();
        MapReveal.Paint(decoded, area);
        _log.Write($"Maps: {name} shows the companion's outline of {area.Label} in {watch.ElapsedMilliseconds} ms");
    }

    public Dictionary<string, DecodedTexture> ReadIcons(IReadOnlyList<string> names)
    {
        var root = _catalog.Folder;
        lock (_lock)
            if (names.All(name => _icons.ContainsKey((root, name))))
                return names.ToDictionary(name => name, name => _icons[(root, name)]);
        var watch = Stopwatch.StartNew();
        var pack = UiPack.Textures(Path.Combine(root, "romfs"), names);
        var icons = names.ToDictionary(name => name, name => Bntx.Decode(pack.Find(name)));
        lock (_lock)
            foreach (var (name, icon) in icons)
                _icons[(root, name)] = icon;
        _log.Write($"Maps: {icons.Count} map icon(s) read from the game's UI in {watch.ElapsedMilliseconds} ms");
        return icons;
    }

    MapCatalogData? Load(string folder)
    {
        try
        {
            var watch = Stopwatch.StartNew();
            var romfs = Path.Combine(folder, "romfs");
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(romfs))
            {
                _log.Write($"Maps: {romfs} does not exist; the Map window shows no map");
                return null;
            }
            var menu = Entries(Path.Combine(romfs, MenuPath), "MapMenuParamArray");
            var capture = Entries(Path.Combine(romfs, CapturePath), "MapCaptureParamArray");
            if (capture.Count < menu.Count)
                throw new InvalidDataException($"{menu.Count} map entries but {capture.Count} captures");
            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sub in new[] { FieldFolder, DungeonFolder })
            {
                var dir = Path.Combine(romfs, sub);
                if (Directory.Exists(dir))
                    foreach (var file in Directory.EnumerateFiles(dir, "*" + TextureSuffix))
                        files.Add(Path.GetFileName(file)[..^TextureSuffix.Length]);
            }
            var (bools, keys) = GameData(folder, romfs);
            var placementDictionary = new Lazy<byte[]?>(() => Zs.Dictionary(folder, Zs.Placements));
            var stagesOf = menu.Select(StagesOf).ToList();
            int? EntryOf(string stage)
            {
                for (var i = 0; i < menu.Count; i++)
                    if (Banc(menu[i]).FirstOrDefault() == stage)
                        return i;
                for (var i = 0; i < menu.Count; i++)
                    if (stagesOf[i].Contains(stage))
                        return i;
                return null;
            }
            var stageIndex = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            var areas = new List<MapArea>();
            var locations = new List<HashSet<string>>();
            var unknownFloors = 0;
            for (var i = 0; i < menu.Count; i++)
            {
                var entry = menu[i];
                var camera = capture[i];
                var position = Byml.Map(camera.GetValueOrDefault("CameraPos"));
                var dungeon = camera.GetValueOrDefault("IsDungeon") is true;
                var banc = Banc(entry);
                var stages = stagesOf[i].Distinct().Where(s => EntryOf(s) == i).ToList();
                foreach (var stage in stages)
                    stageIndex[stage] = (i, banc.IndexOf(stage) is var at and >= 0 ? at : 1);
                var textures = (Byml.List(entry.GetValueOrDefault("TextureName")) ?? Array.Empty<object?>()).Select(t => t as string ?? "").ToList();
                var ages = new Dictionary<int, string>();
                var floors = new List<MapFloor>();
                if (dungeon)
                {
                    var prefix = textures.FirstOrDefault() ?? "";
                    foreach (var token in FloorTokens)
                    {
                        var main = First(files, prefix, token, "Main");
                        var mask = First(files, prefix, token, "Alpha");
                        if (main is not null || mask is not null)
                            floors.Add(new MapFloor(token, FloorNum(token), main, mask));
                    }
                }
                else
                    for (var age = 0; age < 2; age++)
                        if (age < textures.Count && files.Contains(textures[age]) && age < banc.Count && EntryOf(banc[age]) == i)
                            ages[age] = textures[age];
                var area = new MapArea(i, entry.GetValueOrDefault("LocationName") as string ?? $"area {i}", stages, dungeon, false,
                    Byml.Number(position?.GetValueOrDefault("X")) ?? 0, Byml.Number(position?.GetValueOrDefault("Z")) ?? 0,
                    Byml.Number(camera.GetValueOrDefault("Height")) ?? 1, ages, floors, Array.Empty<MapItem>());
                var labels = new HashSet<string>(StringComparer.Ordinal);
                locations.Add(labels);
                var items = Items(romfs, placementDictionary, stages, bools, keys, stage => stageIndex[stage].Item2, labels);
                if (dungeon)
                {
                    var masks = floors.Where(f => f.Mask is not null).ToDictionary(f => f.Token, f => Bntx.Read(Zs.Read(Path.Combine(romfs, DungeonFolder, f.Mask + TextureSuffix))));
                    var decoded = masks.ToDictionary(m => m.Key, m => (m.Value.Width, m.Value.Height, Data: Bntx.Mask(m.Value)));
                    items = items.Select(item => item with { Floors = FloorsOf(area, item, decoded) }).ToList();
                    unknownFloors += items.Count(item => item.Floors is null);
                }
                areas.Add(area with { Items = items });
            }
            var zones = Zones(romfs, areas, locations);
            foreach (var stage in ListOnly)
                areas.Add(new MapArea(areas.Count, stage, new[] { stage }, false, true, 0, 0, 1, new Dictionary<int, string>(), Array.Empty<MapFloor>(),
                    Items(romfs, placementDictionary, new[] { stage }, bools, keys, _ => 0, new HashSet<string>(StringComparer.Ordinal))));
            for (var i = menu.Count; i < areas.Count; i++)
                stageIndex.TryAdd(areas[i].Stages[0], (i, 0));

            var all = areas.SelectMany(a => a.Items.Select(item => (Area: a, Item: item))).ToList();
            var boolFlags = all.Where(x => x.Item.BoolFlag is not null).Select(x => x.Item.BoolFlag!.Value).Distinct().ToList();
            var keyFlags = all.Where(x => x.Item.KeyFlag is not null).SelectMany(x => x.Item.OtherKeys.Prepend(x.Item.KeyFlag!.Value)).Distinct().ToList();
            var missingKeys = keyFlags.Count(k => !keys.Contains(k));
            var missingVisits = areas.Where(a => !bools.Contains(a.VisitFlag)).Select(a => a.Label).ToList();
            int Count(ItemKind kind, bool listOnly) => all.Count(x => x.Item.Kind == kind && x.Area.ListOnly == listOnly);
            var hearts = all.Where(x => x.Item.Kind == ItemKind.HeartPiece).ToList();
            _log.Write($"Maps: {areas.Count(a => !a.ListOnly)} map areas and {areas.Count(a => a.ListOnly)} list-only; "
                + $"{Count(ItemKind.Chest, false)} chests on maps and {Count(ItemKind.Chest, true)} list-only; "
                + $"{hearts.Count} heart pieces ({hearts.Count(x => x.Item.BoolFlag is not null && !x.Item.InChest)} named, {hearts.Count(x => x.Item.KeyFlag is not null)} placed, {hearts.Count(x => x.Item.InChest)} in chests, {hearts.Count(x => !x.Item.HasFlag)} not known); "
                + $"{Count(ItemKind.GoldSkulltula, false) + Count(ItemKind.GoldSkulltula, true)} Gold Skulltulas; "
                + $"{Count(ItemKind.DekuScrub, false) + Count(ItemKind.DekuScrub, true)} Deku Scrubs, {Count(ItemKind.GossipStone, false) + Count(ItemKind.GossipStone, true)} Gossip Stones and {Count(ItemKind.HiddenHole, false) + Count(ItemKind.HiddenHole, true)} hidden holes; "
                + $"{Count(ItemKind.SoftSoil, false)} soft soil patches ({all.Count(x => x.Item.Kind == ItemKind.SoftSoil && x.Item.BoolFlag is not null)} with a planted flag);{all.Count(x => x.Item.Age == 0)} item(s) only Young Link reaches and {all.Count(x => x.Item.Age == 1)} only Adult Link; "
                + $"{all.Count(x => x.Item.Underground)} underground item(s) shown at their hole; {unknownFloors} dungeon item(s) on no known floor; "
                + string.Concat(zones.Values.SelectMany(z => z).Select(z => z.Area).Distinct().Select(a => $"{areas[a].Label} inside another stage, with {areas[a].Items.Count} item(s) of it; "))
                + $"the flag read asks {boolFlags.Count} Bool flags and {keyFlags.Count} keyed flags"
                + (missingKeys > 0 ? $" ({missingKeys} key(s) the GameData table does not list)" : "")
                + $", and {areas.Count - missingVisits.Count} of {areas.Count} visit flags"
                + (missingVisits.Count > 0 ? $" (the GameData table lists no {VisitPrefix}{string.Join($", {VisitPrefix}", missingVisits)})" : "")
                + $"; read in {watch.ElapsedMilliseconds} ms");
            MemoryTrim.Soon();
            return new MapCatalogData(areas, boolFlags, keyFlags, stageIndex, zones);
        }
        catch (Exception e)
        {
            _log.Write($"Maps: reading the game's map tables failed, the Map window shows no map: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    static List<IReadOnlyDictionary<string, object?>> Entries(string path, string key) =>
        (Byml.List(Byml.Map(Byml.Read(File.ReadAllBytes(path)))?.GetValueOrDefault(key)) ?? throw new InvalidDataException($"{Path.GetFileName(path)} has no {key}"))
            .Select(e => Byml.Map(e) ?? new Dictionary<string, object?>())
            .ToList();

    static List<string> Banc(IReadOnlyDictionary<string, object?> entry) =>
        (Byml.List(entry.GetValueOrDefault("BancName")) ?? Array.Empty<object?>()).Select(b => b as string ?? "").ToList();

    static List<string> StagesOf(IReadOnlyDictionary<string, object?> entry)
    {
        var stages = Banc(entry);
        foreach (var change in Byml.List(entry.GetValueOrDefault("ChangeBancInfo")) ?? Array.Empty<object?>())
            if (Byml.Map(change)?.GetValueOrDefault("BancName") is string name)
                stages.Add(name);
        return stages.Where(s => s.Length > 0).ToList();
    }

    static string? First(HashSet<string> files, string prefix, string token, string layer)
    {
        var plain = $"{prefix}_{token}_{layer}";
        if (files.Contains(plain))
            return plain;
        var pattern = new Regex($"^{Regex.Escape($"{prefix}_{token}_")}.+_{layer}$");
        return files.Where(f => pattern.IsMatch(f)).Order(StringComparer.Ordinal).FirstOrDefault();
    }

    static (HashSet<uint> Bools, HashSet<ulong> Keys) GameData(string folder, string romfs)
    {
        using var decompressor = Zs.Reader(folder, Zs.Common);
        var root = Byml.Map(Byml.Read(decompressor.Unwrap(File.ReadAllBytes(Path.Combine(romfs, GameDataPath))).ToArray()));
        var data = Byml.Map(root?.GetValueOrDefault("Data")) ?? throw new InvalidDataException("the GameData table has no Data");
        var bools = new HashSet<uint>();
        foreach (var entry in Byml.List(data.GetValueOrDefault("Bool")) ?? Array.Empty<object?>())
            if (Byml.Map(entry)?.GetValueOrDefault("Hash") is { } hash && Unsigned(hash) is { } value)
                bools.Add(unchecked((uint)value));
        var keys = new HashSet<ulong>();
        foreach (var entry in Byml.List(data.GetValueOrDefault("Bool64bitKey")) ?? Array.Empty<object?>())
            if (Byml.Map(entry)?.GetValueOrDefault("Hash") is { } hash && Unsigned(hash) is { } value)
                keys.Add(value);
        return (bools, keys);
    }

    static ulong? Unsigned(object value) => value switch
    {
        uint u => u,
        int i => unchecked((uint)i),
        ulong ul => ul,
        long l => unchecked((ulong)l),
        _ => null
    };

    static Dictionary<string, IReadOnlyList<(int Area, ZoneArt Art)>> Zones(string romfs, List<MapArea> areas, List<HashSet<string>> locations)
    {
        var zones = new Dictionary<string, IReadOnlyList<(int Area, ZoneArt Art)>>(StringComparer.Ordinal);
        for (var host = 0; host < locations.Count; host++)
        {
            if (areas[host].IsDungeon)
                continue;
            var inside = new List<(int Area, ZoneArt Art)>();
            foreach (var zone in areas.Where(a => a.Index != host && !a.IsDungeon && a.Ages.Count > 0 && locations[host].Contains(a.Label)).ToList())
            {
                var art = ZoneArtOf(romfs, zone.Ages[zone.Ages.Keys.Min()]);
                var moved = areas[host].Items.Where(item => art.Covers(zone, item.X, item.Z)).ToList();
                areas[host] = areas[host] with { Items = areas[host].Items.Except(moved).ToList() };
                areas[zone.Index] = areas[zone.Index] with { Items = areas[zone.Index].Items.Concat(moved).ToList() };
                inside.Add((zone.Index, art));
            }
            if (inside.Count > 0)
                foreach (var stage in areas[host].Stages)
                    zones[stage] = inside;
        }
        return zones;
    }

    static ZoneArt ZoneArtOf(string romfs, string texture)
    {
        var decoded = Bntx.Decode(Bntx.Read(Zs.Read(Path.Combine(romfs, FieldFolder, texture + TextureSuffix))));
        var columns = (decoded.Width + ZoneStep - 1) / ZoneStep;
        var rows = (decoded.Height + ZoneStep - 1) / ZoneStep;
        var drawn = new bool[columns * rows];
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var (x, y) = (Math.Min(column * ZoneStep + ZoneStep / 2, decoded.Width - 1), Math.Min(row * ZoneStep + ZoneStep / 2, decoded.Height - 1));
                drawn[row * columns + column] = decoded.Rgba[(y * decoded.Width + x) * 4 + 3] >= ZoneDrawn;
            }
        return new ZoneArt(decoded.Width, decoded.Height, ZoneStep, drawn);
    }

    static List<MapItem> Items(string romfs, Lazy<byte[]?> dictionary, IReadOnlyList<string> stages, HashSet<uint> bools, HashSet<ulong> keys, Func<string, int> ageOf, HashSet<string> locations)
    {
        var items = new Dictionary<ulong, MapItem>();
        var stones = new HashSet<string>(StringComparer.Ordinal);
        var seenIn = new Dictionary<ulong, HashSet<string>>();
        var stoneIn = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var stoneOf = new Dictionary<ulong, string>();
        var presentAt = new Dictionary<ulong, int>();
        var held = new HashSet<ulong>();
        var heldAt = new Dictionary<ulong, (double X, double Z)>();
        var heights = new Dictionary<ulong, double>();
        var placedByGame = new HashSet<ulong>();
        var scenes = stages.Select(stage => (Stage: stage, Actors: SceneData.Actors(romfs, dictionary, stage).ToList())).ToList();
        var placed = new Dictionary<ulong, IReadOnlyDictionary<string, object?>>();
        foreach (var (stage, actors) in scenes)
            foreach (var actor in actors)
            {
                if (actor.GetValueOrDefault("Gyaml") as string == LocationArea && Byml.Map(actor.GetValueOrDefault("Dynamic"))?.GetValueOrDefault("Location") is string location)
                    locations.Add(location);
                if (SceneData.HashOf(actor) is not { } placedHash)
                    continue;
                placed.TryAdd(placedHash, actor);
                Seen(seenIn, placedHash).Add(stage);
                if (GossipStones.Contains(actor.GetValueOrDefault("Gyaml") as string ?? "") && actor.GetValueOrDefault("Name") is string stoneName)
                    Seen(stoneIn, stoneName).Add(stage);
                if (Byml.Map(actor.GetValueOrDefault("Presence")) is { } presence && presence.GetValueOrDefault("FlagName") as string == Childhood)
                    presentAt[placedHash] = presence.GetValueOrDefault("IsNegation") is true ? 1 : 0;
            }
        foreach (var (stage, actors) in scenes)
        {
            foreach (var actor in actors)
            {
                if (actor.GetValueOrDefault("Gyaml") is not string gyaml || SceneData.HashOf(actor) is not { } hash || items.ContainsKey(hash))
                    continue;
                var dynamic = Byml.Map(actor.GetValueOrDefault("Dynamic"));
                var at = SceneData.Vector(actor.GetValueOrDefault("Translate"), 0);
                long? room = Byml.Number(dynamic?.GetValueOrDefault("DefaultDungeonRoomIndex")) is { } r ? (long)r : null;
                MapItem? item = null;
                if (gyaml.StartsWith(ChestPrefix, StringComparison.Ordinal))
                {
                    var flag = Murmur3.Hash($"IsTreasureBoxOpen.{hash}");
                    if (bools.Contains(flag))
                        item = new MapItem(hash, ItemKind.Chest, stage, at[0], at[2], room, null, flag, null);
                }
                else if (gyaml == GoldSkulltula)
                    item = new MapItem(hash, ItemKind.GoldSkulltula, stage, at[0], at[2], room, null, null, hash);
                else if (gyaml == BusinessScrub && keys.Contains(hash) && !Pieces.Contains(dynamic?.GetValueOrDefault(ScrubFirstItem) as string ?? ""))
                    item = new MapItem(hash, ItemKind.DekuScrub, stage, at[0], at[2], room, null, null, null);
                else if (GossipStones.Contains(gyaml) && actor.GetValueOrDefault("Name") is string stone && stones.Add(stone))
                {
                    item = new MapItem(hash, ItemKind.GossipStone, stage, at[0], at[2], room, null, null, null);
                    stoneOf[hash] = stone;
                }
                else if (gyaml == HoleEntrance)
                    item = new MapItem(hash, ItemKind.HiddenHole, stage, at[0], at[2], room, null, null, null);
                else if (gyaml.StartsWith(SoilPrefix, StringComparison.Ordinal) && dynamic?.GetValueOrDefault(SoilInsects) is string soil && soil.StartsWith(SoilFlagPrefix, StringComparison.Ordinal))
                {
                    var planted = Murmur3.Hash($"{PlantedPrefix}{hash}");
                    item = new MapItem(hash, ItemKind.SoftSoil, stage, at[0], at[2], room, null, bools.Contains(planted) ? planted : null, null);
                }
                else if (gyaml == HeartAnchor)
                {
                    if (dynamic?.GetValueOrDefault(HeartPath) is string path && path.Length > 0)
                        item = new MapItem(hash, ItemKind.HeartPiece, stage, at[0], at[2], room, null, Murmur3.Hash(path), null);
                    else
                    {
                        uint? boolFlag = null;
                        ulong? keyFlag = null;
                        foreach (var target in References(actor))
                        {
                            if (placed.GetValueOrDefault(target)?.GetValueOrDefault("Gyaml") is not string holder)
                                continue;
                            if (Pieces.Contains(holder))
                                keyFlag = target;
                            else if (holder.StartsWith(ChestPrefix, StringComparison.Ordinal) && bools.Contains(Murmur3.Hash($"IsTreasureBoxOpen.{target}")))
                            {
                                boolFlag = Murmur3.Hash($"IsTreasureBoxOpen.{target}");
                                held.Add(target);
                                heldAt[target] = (at[0], at[2]);
                            }
                            else
                                continue;
                            break;
                        }
                        item = new MapItem(hash, ItemKind.HeartPiece, stage, at[0], at[2], room, null, boolFlag, keyFlag) { InChest = boolFlag is not null };
                    }
                }
                if (item is null)
                    continue;
                if (item.Kind != ItemKind.HeartPiece && IconAnchor(actor, placed) is { } icon)
                {
                    item = item with { X = icon.X, Z = icon.Z };
                    placedByGame.Add(hash);
                }
                items[hash] = item;
                heights[hash] = at[1];
            }
        }
        var kept = new List<MapItem>();
        var keptIn = new Dictionary<ulong, HashSet<string>>();
        foreach (var item in items.Values.Where(item => !(item.Kind == ItemKind.Chest && held.Contains(item.Hash))))
        {
            var where = stoneOf.TryGetValue(item.Hash, out var name) ? stoneIn[name] : seenIn[item.Hash];
            var twin = item.Kind is ItemKind.DekuScrub or ItemKind.GossipStone or ItemKind.HiddenHole
                ? kept.FindIndex(k => k.Kind == item.Kind && Math.Abs(k.X - item.X) < SameSpot && Math.Abs(k.Z - item.Z) < SameSpot)
                : -1;
            if (twin < 0)
            {
                kept.Add(item);
                keptIn[item.Hash] = new HashSet<string>(where, StringComparer.Ordinal);
                continue;
            }
            keptIn[kept[twin].Hash].UnionWith(where);
            if (item.KeyFlag is { } key)
                kept[twin] = kept[twin] with { OtherKeys = kept[twin].OtherKeys.Append(key).ToList() };
        }
        var shown = kept.ToDictionary(item => item.Hash);
        Underground(scenes.SelectMany(s => s.Actors), placed, shown, heights, heldAt, placedByGame);
        var bothAges = stages.Select(ageOf).Distinct().Count() > 1;
        int? AgeOf(MapItem item)
        {
            if (presentAt.TryGetValue(item.Hash, out var present))
                return present;
            if (!bothAges)
                return null;
            var ages = keptIn[item.Hash].Select(ageOf).Distinct().ToList();
            return ages.Count == 1 ? ages[0] : null;
        }
        return kept.Select(item => shown[item.Hash] with { Age = AgeOf(item) }).ToList();
    }

    static HashSet<string> Seen<TKey>(Dictionary<TKey, HashSet<string>> table, TKey key) where TKey : notnull
    {
        if (!table.TryGetValue(key, out var set))
            table[key] = set = new HashSet<string>(StringComparer.Ordinal);
        return set;
    }

    static void Underground(IEnumerable<IReadOnlyDictionary<string, object?>> actors, Dictionary<ulong, IReadOnlyDictionary<string, object?>> placed,
        Dictionary<ulong, MapItem> items, Dictionary<ulong, double> heights, Dictionary<ulong, (double X, double Z)> heldAt, HashSet<ulong> placedByGame)
    {
        var landings = new List<(double[] Floor, double Top)>();
        foreach (var actor in actors)
        {
            if (actor.GetValueOrDefault("Gyaml") as string != "EventRequestActor"
                || Byml.Map(actor.GetValueOrDefault("Dynamic"))?.GetValueOrDefault("RequestEventName") is not string name
                || !name.StartsWith(HoleExit, StringComparison.Ordinal))
                continue;
            var points = References(actor)
                .Select(target => placed.GetValueOrDefault(target))
                .Where(anchor => anchor?.GetValueOrDefault("Gyaml") as string == Destination)
                .Select(anchor => SceneData.Vector(anchor!.GetValueOrDefault("Translate"), 0))
                .OrderBy(at => at[1])
                .ToList();
            if (points.Count > 0 && landings.All(known => Distance(known.Floor, points[0]) > 1))
                landings.Add((points[0], points[^1][1]));
        }
        var rooms = heldAt
            .Where(held => placed.ContainsKey(held.Key))
            .Select(held => (Chest: SceneData.Vector(placed[held.Key].GetValueOrDefault("Translate"), 0), Entrance: held.Value))
            .ToList();
        foreach (var hash in items.Keys.ToList())
        {
            var item = items[hash];
            if (item.Kind is ItemKind.HeartPiece or ItemKind.HiddenHole || placedByGame.Contains(hash))
                continue;
            var at = new[] { item.X, heights[hash], item.Z };
            (double X, double Z)? entrance = rooms.Where(room => Distance(room.Chest, at) < SameSpot).Select(room => ((double, double)?)room.Entrance).FirstOrDefault();
            if (entrance is null)
            {
                var below = landings
                    .Where(landing => Across(landing.Floor, at) <= HoleReach && at[1] >= landing.Floor[1] - HoleFloorBelow
                        && at[1] <= landing.Floor[1] + HoleFloorAbove && at[1] < landing.Top - HoleDepth)
                    .OrderBy(landing => Across(landing.Floor, at))
                    .Select(landing => ((double, double)?)(landing.Floor[0], landing.Floor[2]))
                    .FirstOrDefault();
                entrance = below;
            }
            if (entrance is { } spot)
                items[hash] = item with { X = spot.X, Z = spot.Z, Underground = true };
        }
    }

    static (double X, double Z)? IconAnchor(IReadOnlyDictionary<string, object?> actor, Dictionary<ulong, IReadOnlyDictionary<string, object?>> placed)
    {
        foreach (var target in References(actor))
            if (placed.GetValueOrDefault(target) is { } anchor && anchor.GetValueOrDefault("Gyaml") as string == OffsetAnchor)
            {
                var at = SceneData.Vector(anchor.GetValueOrDefault("Translate"), 0);
                return (at[0], at[2]);
            }
        return null;
    }

    static double Across(double[] a, double[] b) => Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[2] - b[2], 2));

    static double Distance(double[] a, double[] b) =>
        Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2) + Math.Pow(a[2] - b[2], 2));

    static IEnumerable<ulong> References(IReadOnlyDictionary<string, object?> actor)
    {
        foreach (var link in Byml.List(actor.GetValueOrDefault("Links")) ?? Array.Empty<object?>())
            if (Byml.Map(link) is { } map && map.GetValueOrDefault("Name") as string == "Reference" && map.GetValueOrDefault("Dst") is { } dst && Unsigned(dst) is { } target)
                yield return target;
    }

    static IReadOnlyList<string>? FloorsOf(MapArea area, MapItem item, Dictionary<string, (int Width, int Height, byte[] Data)> masks)
    {
        if (item.Room is not { } room || room < 0 || room > 254)
            return null;
        var code = (byte)(255 - room);
        var at = new List<string>();
        var anywhere = new List<string>();
        foreach (var floor in area.Floors)
        {
            if (!masks.TryGetValue(floor.Token, out var mask))
                continue;
            var (u, v) = area.ToTexture(item.X, item.Z, mask.Width, mask.Height);
            var (x, y) = ((int)Math.Floor(u), (int)Math.Floor(v));
            if (x >= 0 && x < mask.Width && y >= 0 && y < mask.Height
                && (mask.Data[(y * mask.Width + x) * 2] == code || mask.Data[(y * mask.Width + x) * 2 + 1] == code))
                at.Add(floor.Token);
            else if (Array.IndexOf(mask.Data, code) >= 0)
                anywhere.Add(floor.Token);
        }
        return at.Count > 0 ? at : anywhere.Count > 0 ? anywhere : null;
    }
}
