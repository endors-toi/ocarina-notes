namespace OcarinaNotes;

public sealed class HistoryNames
{
    const string PackSuffix = ".pack.zs";
    const string IconSuffix = ".bntx.zs";
    const string StageSuffix = "_Static.bcett.byml.zs";
    static readonly Loaded Nothing = new(new Dictionary<uint, string>(), new Dictionary<uint, string>());

    sealed record Loaded(IReadOnlyDictionary<uint, string> Actors, IReadOnlyDictionary<uint, string> Stages);

    readonly Logger _log;
    readonly object _lock = new();
    GameSource _source;
    Lazy<Task<Loaded>> _loaded;

    public HistoryNames(Logger log, GameSource source)
    {
        _log = log;
        _source = source;
        _loaded = Start(source);
    }

    public void SetSource(GameSource source)
    {
        lock (_lock)
        {
            if (_source.Same(source))
                return;
            _source = source;
            _loaded = Start(source);
        }
    }

    public void Warm() => _ = Get();

    public object Version
    {
        get
        {
            lock (_lock)
                return _loaded;
        }
    }

    public string? Actor(uint crc) => Get()?.Actors.GetValueOrDefault(crc);

    public string? Stage(uint murmur) => Get()?.Stages.GetValueOrDefault(murmur);

    Loaded? Get()
    {
        Lazy<Task<Loaded>> loaded;
        lock (_lock)
            loaded = _loaded;
        return loaded.Value.GetAwaiter().GetResult();
    }

    Lazy<Task<Loaded>> Start(GameSource source) => new(() => Task.Run(() => Load(source)));

    Loaded Load(GameSource source)
    {
        try
        {
            if (!source.Present)
            {
                _log.Write($"History: {source.Shown} not there; history names show raw hashes");
                return Nothing;
            }
            var actors = new Dictionary<uint, string>();
            foreach (var name in source.List("Pack/Actor").Select(GameSource.NameOf).Where(n => n.EndsWith(PackSuffix, StringComparison.OrdinalIgnoreCase)))
                actors.TryAdd(Crc32.Hash(name[..^PackSuffix.Length]), name[..^PackSuffix.Length]);
            foreach (var name in source.List("UI/Tex/Icon").Select(GameSource.NameOf).Where(n => n.EndsWith(IconSuffix, StringComparison.OrdinalIgnoreCase)))
                actors.TryAdd(Crc32.Hash(name[..^IconSuffix.Length]), name[..^IconSuffix.Length]);
            var stages = new Dictionary<uint, string>();
            foreach (var name in source.List("Banc", true).Select(GameSource.NameOf).Where(n => n.EndsWith(StageSuffix, StringComparison.OrdinalIgnoreCase)))
                stages.TryAdd(Murmur3.Hash(name[..^StageSuffix.Length]), name[..^StageSuffix.Length]);
            _log.Write($"History: {actors.Count} actor ids and {stages.Count} stage ids read from the install");
            return new Loaded(actors, stages);
        }
        catch (Exception e)
        {
            _log.Write($"History: could not read the install's actor and stage ids ({e.GetType().Name}: {e.Message}); history names show raw hashes");
            return Nothing;
        }
    }
}
