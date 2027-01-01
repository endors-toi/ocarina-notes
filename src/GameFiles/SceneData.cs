using System.Collections.Concurrent;

namespace OcarinaNotes;

public sealed record LocationBox(string Label, double[] Centre, double[] HalfSize, double[] Rotate)
{
    public double Volume => HalfSize[0] * HalfSize[1] * HalfSize[2];

    public bool Contains(double x, double y, double z)
    {
        var dx = x - Centre[0];
        var dy = y - Centre[1];
        var dz = z - Centre[2];
        (dx, dy) = Turn(dx, dy, -Rotate[2]);
        (dx, dz) = Turn(dx, dz, Rotate[1]);
        (dy, dz) = Turn(dy, dz, -Rotate[0]);
        return Math.Abs(dx) <= HalfSize[0] && Math.Abs(dy) <= HalfSize[1] && Math.Abs(dz) <= HalfSize[2];
    }

    static (double, double) Turn(double a, double b, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return (cos * a - sin * b, sin * a + cos * b);
    }
}

public sealed record Placement(string Actor, long? Room);

public sealed record SceneInfo(
    bool IsDungeon,
    IReadOnlyList<LocationBox> Boxes,
    IReadOnlyDictionary<ulong, Placement> Placements,
    IReadOnlyDictionary<uint, string> Actors)
{
    public LocationBox? BoxAt(double x, double y, double z) =>
        Boxes.Where(b => b.Contains(x, y, z)).OrderBy(b => b.Volume).FirstOrDefault();

    public LocationBox? BoxOver(double x, double z) =>
        Boxes.Where(b => b.Contains(x, b.Centre[1], z)).OrderBy(b => b.Volume).FirstOrDefault();
}

public sealed class SceneData
{
    const string LocationArea = "LocationArea";
    static readonly SceneInfo Nothing = new(false, Array.Empty<LocationBox>(), new Dictionary<ulong, Placement>(), new Dictionary<uint, string>());

    readonly Logger _log;
    readonly object _lock = new();
    GameSource _source;
    ConcurrentDictionary<string, Lazy<Task<SceneInfo>>> _scenes = new(StringComparer.Ordinal);
    Lazy<byte[]?> _dictionary;

    public SceneData(Logger log, GameSource source)
    {
        _log = log;
        _source = source;
        _dictionary = new Lazy<byte[]?>(() => Zs.Dictionary(source, Zs.Placements));
    }

    public void SetSource(GameSource source)
    {
        lock (_lock)
        {
            if (_source.Same(source))
                return;
            _source = source;
            _scenes = new(StringComparer.Ordinal);
            _dictionary = new Lazy<byte[]?>(() => Zs.Dictionary(source, Zs.Placements));
        }
    }

    public SceneInfo? Find(string stage)
    {
        if (string.IsNullOrEmpty(stage) || !stage.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            return null;
        GameSource source;
        ConcurrentDictionary<string, Lazy<Task<SceneInfo>>> scenes;
        Lazy<byte[]?> dictionary;
        lock (_lock)
        {
            source = _source;
            scenes = _scenes;
            dictionary = _dictionary;
        }
        var task = scenes.GetOrAdd(stage, s => new Lazy<Task<SceneInfo>>(() => Task.Run(() => Load(source, dictionary, s)))).Value;
        return task.IsCompletedSuccessfully ? task.Result : null;
    }

    SceneInfo Load(GameSource source, Lazy<byte[]?> dictionary, string stage)
    {
        try
        {
            if (!source.Present)
            {
                _log.Write($"Scenes: {source.Shown} not there; {stage} shows by its stage name");
                return Nothing;
            }
            var dungeon = IsDungeon(source, stage);
            var (boxes, placements) = Placements(source, dictionary, stage);
            var actors = new Dictionary<uint, string>();
            foreach (var placement in placements.Values)
                actors.TryAdd(Murmur3.Hash(placement.Actor), placement.Actor);
            _log.Write($"Scenes: {stage}: {(dungeon ? "a dungeon" : "not a dungeon")}, {placements.Count} placement(s), {boxes.Count} location box(es){(boxes.Count == 0 ? "" : $" ({string.Join(", ", boxes.Select(b => b.Label))})")}");
            return new SceneInfo(dungeon, boxes, placements, actors);
        }
        catch (Exception e)
        {
            _log.Write($"Scenes: reading {stage} failed, it shows by its stage name: {e.GetType().Name}: {e.Message}");
            return Nothing;
        }
    }

    static bool IsDungeon(GameSource source, string stage)
    {
        var path = $"Scene/Component/DungeonParam/{stage}.game__scene__DungeonParam.bgyml";
        if (!source.Has(path))
            return false;
        var root = Byml.Map(Byml.Read(source.Read(path)));
        return root is not null && !(root.GetValueOrDefault("IsFieldData") is true);
    }

    static (List<LocationBox>, Dictionary<ulong, Placement>) Placements(GameSource source, Lazy<byte[]?> dictionary, string stage)
    {
        var boxes = new List<LocationBox>();
        var placements = new Dictionary<ulong, Placement>();
        foreach (var fields in Actors(source, dictionary, stage))
        {
            if (fields.GetValueOrDefault("Gyaml") is not string gyaml || gyaml.Length == 0)
                continue;
            var dynamic = Byml.Map(fields.GetValueOrDefault("Dynamic"));
            if (HashOf(fields) is { } hash)
                placements.TryAdd(hash, new Placement(gyaml, Byml.Number(dynamic?.GetValueOrDefault("DefaultDungeonRoomIndex")) is { } room ? (long)room : null));
            if (gyaml != LocationArea || dynamic?.GetValueOrDefault("Location") is not string label || label.Length == 0)
                continue;
            boxes.Add(new LocationBox(
                label,
                Vector(fields.GetValueOrDefault("Translate"), 0),
                Vector(fields.GetValueOrDefault("Scale"), 1),
                Vector(fields.GetValueOrDefault("Rotate"), 0)));
        }
        return (boxes, placements);
    }

    internal static ulong? HashOf(IReadOnlyDictionary<string, object?> fields) =>
        fields.GetValueOrDefault("Hash") switch { ulong u => u, long l => unchecked((ulong)l), _ => null };

    internal static IEnumerable<IReadOnlyDictionary<string, object?>> Actors(GameSource source, Lazy<byte[]?> dictionary, string stage)
    {
        var all = source.List("Banc", true);
        var files = new[] { $"{stage}_Static.bcett.byml.zs", $"{stage}_Dynamic.bcett.byml.zs" }
            .SelectMany(name => all.Where(f => string.Equals(GameSource.NameOf(f), name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (files.Count == 0)
            yield break;
        if (dictionary.Value is not { } dict)
            throw new InvalidDataException($"ZsDic.pack.zs holds no {Zs.Placements}");
        using var decompressor = Zs.With(dict);
        foreach (var file in files)
        {
            var root = Byml.Map(Byml.Read(decompressor.Unwrap(source.Read(file)).ToArray()));
            foreach (var actor in Byml.List(root?.GetValueOrDefault("Actors")) ?? Array.Empty<object?>())
                if (Byml.Map(actor) is { } fields)
                    yield return fields;
        }
    }

    internal static double[] Vector(object? node, double fallback)
    {
        var list = Byml.List(node);
        var vector = new[] { fallback, fallback, fallback };
        if (list is null || list.Count != 3)
            return vector;
        for (var i = 0; i < 3; i++)
            vector[i] = Byml.Number(list[i]) ?? fallback;
        return vector;
    }

}
