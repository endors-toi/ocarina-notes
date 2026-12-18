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
    string _folder;
    Lazy<Task<Loaded>> _loaded;

    public HistoryNames(Logger log, string folder)
    {
        _log = log;
        _folder = folder;
        _loaded = Start(folder);
    }

    public void SetFolder(string folder)
    {
        lock (_lock)
        {
            if (string.Equals(_folder, folder, StringComparison.OrdinalIgnoreCase))
                return;
            _folder = folder;
            _loaded = Start(folder);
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

    Lazy<Task<Loaded>> Start(string folder) => new(() => Task.Run(() => Load(folder)));

    Loaded Load(string folder)
    {
        try
        {
            var romfs = Path.Combine(folder ?? "", "romfs");
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(romfs))
            {
                _log.Write($"History: {romfs} does not exist; history names show raw hashes");
                return Nothing;
            }
            var actors = new Dictionary<uint, string>();
            var packs = Path.Combine(romfs, "Pack", "Actor");
            if (Directory.Exists(packs))
                foreach (var file in Directory.EnumerateFiles(packs, "*" + PackSuffix))
                {
                    var name = Path.GetFileName(file);
                    actors.TryAdd(Crc32.Hash(name[..^PackSuffix.Length]), name[..^PackSuffix.Length]);
                }
            var icons = Path.Combine(romfs, "UI", "Tex", "Icon");
            if (Directory.Exists(icons))
                foreach (var file in Directory.EnumerateFiles(icons, "*" + IconSuffix))
                {
                    var name = Path.GetFileName(file)[..^IconSuffix.Length];
                    actors.TryAdd(Crc32.Hash(name), name);
                }
            var stages = new Dictionary<uint, string>();
            var banc = Path.Combine(romfs, "Banc");
            if (Directory.Exists(banc))
                foreach (var file in Directory.EnumerateFiles(banc, "*" + StageSuffix, SearchOption.AllDirectories))
                {
                    var name = Path.GetFileName(file);
                    stages.TryAdd(Murmur3.Hash(name[..^StageSuffix.Length]), name[..^StageSuffix.Length]);
                }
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
