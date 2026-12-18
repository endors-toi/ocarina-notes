using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record OwnedFigure(int Model, string How, DateTime At, bool Claimed);

public sealed record PlacedFigure(int Model, int Process, DateTime Started);

public sealed class Figures
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    const string Episode = "episode";
    const uint HyruleField = 0xDDA673CB;

    readonly Logger _log;
    readonly Config _config;
    readonly MapSync _sync;
    readonly GossipQuests _gossip;
    readonly DocumentStore _store;
    readonly string _path;
    readonly object _lock = new();
    readonly Dictionary<int, OwnedFigure> _owned = new();
    static readonly int HyruleFieldBit = PlaceBit(HyruleField);
    PlacedFigure? _placed;
    object? _progressSeen;
    bool _unlocked;
    long _version;

    public event Action? Changed;

    public event Action? UnlockedLive;

    public Figures(Logger log, Config config, MapSync sync, GossipQuests gossip, DocumentStore store, string path)
    {
        _log = log;
        _config = config;
        _sync = sync;
        _gossip = gossip;
        _store = store;
        _path = path;
        Load();
        var changed = CheckStory();
        changed |= CheckQuests();
        if (changed)
            Raise();
        sync.Changed += () =>
        {
            if (CheckStory())
                Raise();
        };
        sync.Game.Changed += () =>
        {
            if (CheckStory())
                Raise();
        };
        gossip.Changed += () =>
        {
            if (CheckQuests())
                Raise();
        };
    }

    public long Version
    {
        get
        {
            lock (_lock)
                return _version;
        }
    }

    public bool Unlocked
    {
        get
        {
            lock (_lock)
                return _unlocked;
        }
    }

    public bool Owns(int model)
    {
        lock (_lock)
            return _unlocked && _owned.ContainsKey(model);
    }

    public IReadOnlyDictionary<int, OwnedFigure> Owned()
    {
        lock (_lock)
            return _unlocked ? new Dictionary<int, OwnedFigure>(_owned) : new Dictionary<int, OwnedFigure>();
    }

    public PlacedFigure? Placed
    {
        get
        {
            lock (_lock)
                return _placed;
        }
    }

    public void Place(PlacedFigure? placed)
    {
        lock (_lock)
        {
            if (_placed == placed)
                return;
            _placed = placed;
            _version++;
            SaveLocked();
        }
        Raise();
    }

    public bool Buy(int model)
    {
        if (FigureTable.Find(model) is not { Gain: FigureGain.Price } figure)
            return false;
        lock (_lock)
        {
            if (!_unlocked || _owned.ContainsKey(model))
                return false;
            if (_config.CheatMode)
                _log.Write($"Amiibo: {figure.Name} ({model}) taken free in cheat mode");
            else if (Wallet.Debit(_store, figure.Amount) is { } left)
                _log.Write($"Amiibo: {figure.Name} ({model}) bought for {figure.Amount} rupees; {Wallet.Holder} now holds {left}");
            else
            {
                _log.Write($"Amiibo: {figure.Name} ({model}) not bought: {Wallet.Holder} holds fewer than {figure.Amount} rupees");
                return false;
            }
            _owned[model] = new OwnedFigure(model, _config.CheatMode ? "taken free in cheat mode" : $"bought for {figure.Amount} rupees", DateTime.Now, true);
            _version++;
            SaveLocked();
        }
        Raise();
        return true;
    }

    public bool Claim(int model)
    {
        lock (_lock)
        {
            if (!_owned.TryGetValue(model, out var figure) || figure.Claimed)
                return false;
            _owned[model] = figure with { Claimed = true };
            _version++;
            SaveLocked();
        }
        Raise();
        return true;
    }

    bool CheckStory()
    {
        var version = GameProgress.Version(_sync);
        lock (_lock)
        {
            if (Equals(version, _progressSeen))
                return false;
            _progressSeen = version;
        }
        var lists = GameProgress.Lists(_sync);
        var places = lists?.List(Milestones.PlaceList);
        var unlocked = HyruleFieldBit >= 0 && places is { } flags
            && flags.Length == MapSync.ListBytes(Milestones.PlaceList) && GameProgress.Bit(flags, HyruleFieldBit);
        bool changed;
        lock (_lock)
        {
            changed = unlocked != _unlocked;
            _unlocked = unlocked;
        }
        if (!unlocked)
            return changed;
        var episode = lists?.List(Episode);
        var granted = false;
        lock (_lock)
        {
            granted |= GrantLocked(FigureTable.First, "after stepping into Hyrule Field");
            if (episode is not null)
                foreach (var figure in FigureTable.All.Where(f => f.Gain == FigureGain.Story && GameProgress.Bit(episode, f.Amount)))
                    granted |= GrantLocked(figure.Model, $"after {figure.Story}");
        }
        if (changed)
            granted |= CheckQuests();
        if (changed && lists is { Kept: false })
            UnlockedLive?.Invoke();
        return granted || changed;
    }

    bool CheckQuests()
    {
        if (!Unlocked)
            return false;
        var found = _gossip.State().Done.Count;
        var granted = false;
        lock (_lock)
            foreach (var figure in FigureTable.All.Where(f => f.Gain == FigureGain.Quests && found >= f.Amount))
                granted |= GrantLocked(figure.Model, $"for {figure.Amount} Gossip Quests completed");
        return granted;
    }

    static int PlaceBit(ulong flag) =>
        SaveLists.All.FirstOrDefault(l => l.Name == Milestones.PlaceList) is { } places
            ? Array.FindIndex(places.Sources, source => source is [{ Kind: SaveBitKind.Flag } one] && one.Value == flag)
            : -1;

    bool GrantLocked(int model, string how)
    {
        if (_owned.ContainsKey(model) || FigureTable.Find(model) is not { } figure)
            return false;
        _owned[model] = new OwnedFigure(model, how, DateTime.Now, false);
        _version++;
        _log.Write($"Amiibo: {figure.Name} ({model}) is on the shelf, {how}");
        SaveLocked();
        return true;
    }

    void Raise() => Changed?.Invoke();

    void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;
            var record = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
            foreach (var (key, value) in record["owned"]?.AsObject() ?? new JsonObject())
                if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var model) && FigureTable.Find(model) is { } known
                    && value?["how"]?.GetValue<string>() is { } how && value["at"]?.GetValue<string>() is { } at
                    && DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
                {
                    var claimed = value["claimed"] is JsonValue flag && flag.TryGetValue<bool>(out var saved) ? saved : known.Gain == FigureGain.Price;
                    _owned[model] = new OwnedFigure(model, how, time.ToLocalTime(), claimed);
                }
            if (record["placed"] is JsonObject placed && placed["model"]?.GetValue<int>() is { } m && FigureTable.Find(m) is not null
                && placed["process"]?.GetValue<int>() is { } process && placed["started"]?.GetValue<string>() is { } started
                && DateTime.TryParse(started, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since))
                _placed = new PlacedFigure(m, process, since.ToLocalTime());
            _log.Write($"Amiibo: {_owned.Count} figure(s) on the shelves{(_placed is { } p ? $", {p.Model} last on the touchpoint" : "")}");
        }
        catch (Exception e)
        {
            _log.Write($"Amiibo: could not read {_path}, the shelves start from nothing: {e.GetType().Name}: {e.Message}");
            _owned.Clear();
            _placed = null;
        }
    }

    static string Stamp(DateTime time) => time.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    void SaveLocked()
    {
        var owned = new JsonObject();
        foreach (var (model, figure) in _owned.OrderBy(o => o.Key))
            owned[model.ToString(CultureInfo.InvariantCulture)] = new JsonObject { ["how"] = figure.How, ["at"] = Stamp(figure.At), ["claimed"] = figure.Claimed };
        var record = new JsonObject
        {
            ["owned"] = owned,
            ["placed"] = _placed is { } p ? new JsonObject { ["model"] = p.Model, ["process"] = p.Process, ["started"] = Stamp(p.Started) } : null
        };
        try
        {
            AtomicFile.Write(_path, record.ToJsonString(Options));
        }
        catch (Exception e)
        {
            _log.Write($"Amiibo: could not save {_path}: {e.GetType().Name}: {e.Message}");
        }
    }
}
