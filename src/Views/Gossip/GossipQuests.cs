using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record GossipTarget(string Stage, string ActorId);

public sealed record GossipSpot(string Stage, ulong Hash, double X, double Z);

public sealed record GossipNear(string? Stage, double X, double Z, double Radius);

public sealed record GossipQuest(int Number, int Points, string Area, string? Stone, string? Action, string? ActionId, IReadOnlyList<GossipTarget> Targets, IReadOnlyList<GossipSpot> Spots)
{
    public bool IsStone => Stone is not null;

    public string Title => GossipWords.Quests[Number - 1].Title;

    public string Rumor => IsStone ? $"{GossipWords.Quests[Number - 1].Rumor} {GossipWords.ActionLine(Action)}" : GossipWords.Quests[Number - 1].Rumor;

    public string Clue => GossipWords.Quests[Number - 1].Clue;

    public string Answer => GossipWords.Quests[Number - 1].Answer;

    public string? Target(string stage) => Targets.FirstOrDefault(t => t.Stage == stage)?.ActorId;

    public bool Names(string actorId) => Targets.Any(t => t.ActorId == actorId);

    public IReadOnlyList<GossipNear> Near(string stage)
    {
        if (GossipWords.Spots.TryGetValue(Number, out var set) && set.Where(s => s.Stage is null || s.Stage == stage).ToList() is { Count: > 0 } hand)
            return hand;
        return Spots.Where(s => s.Stage == stage).Select(s => new GossipNear(stage, s.X, s.Z, GossipQuests.Radius)).ToList();
    }

    public double? Distance(string stage, double x, double z)
    {
        double? nearest = null;
        foreach (var spot in Near(stage))
        {
            var apart = Math.Sqrt((x - spot.X) * (x - spot.X) + (z - spot.Z) * (z - spot.Z)) - spot.Radius;
            if (nearest is null || apart < nearest)
                nearest = apart;
        }
        return nearest;
    }
}

public sealed record GossipReaction(DateTime Time, string Stone, string Action);

public sealed record GossipState(int? Active, IReadOnlyDictionary<int, DateTime> Done, IReadOnlyDictionary<int, int> Hints, IReadOnlyList<GossipReaction> Reactions, IReadOnlyDictionary<int, string> Photos, int Dwell, int? Awaiting)
{
    public int Points => Done.Keys.Sum(n => GossipQuests.Quest(n)?.Points ?? 0);
}

public sealed class GossipQuests
{
    public const int HintCount = 2;
    public const int DwellReports = 5;
    public const double Radius = 5;
    public const string StoneAction = "gossip_research_stone_action";
    public const string BlewPrefix = "BlewOcarinaByGossipStone.";
    public const string GonePrefix = "GossipStoneDisappear.";
    const string PhotoMark = "/dailyReport/";
    const string RegularPrefix = "photos/regular__";
    const int ReactionsKept = 300;
    const int PhotoEarliness = 30;
    static readonly TimeSpan PhotoWindow = TimeSpan.FromMinutes(2);
    static readonly long[] HintCosts = { 20, 50 };
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static readonly Dictionary<int, GossipQuest> ByNumber = GossipTable.Quests.ToDictionary(q => q.Number);

    public static IReadOnlyList<string> Stones { get; } = GossipTable.Quests.Where(q => q.IsStone).Select(q => q.Stone!).ToList();

    public static IReadOnlyList<uint> StoneFlags { get; } = Stones.SelectMany(s => new[] { Murmur3.Hash(BlewPrefix + s), Murmur3.Hash(GonePrefix + s) }).ToList();

    public static int TotalPoints { get; } = GossipTable.Quests.Sum(q => q.Points);

    public static GossipQuest? Quest(int number) => ByNumber.GetValueOrDefault(number);

    public static (MapArea Area, string? Texture, GossipSpot Spot)? MapOf(MapCatalogData data, IEnumerable<GossipSpot> spots)
    {
        foreach (var spot in spots)
        {
            if (data.AreaAt(spot.Stage, spot.X, spot.Z) is not { } at || at.Area.ListOnly)
                continue;
            var area = at.Area;
            string? texture;
            if (area.IsDungeon)
            {
                var item = area.Items.FirstOrDefault(i => i.Hash == spot.Hash);
                var floor = item?.Floors?.FirstOrDefault() is { } token ? area.Floor(token) : null;
                texture = (floor ?? area.Floors.FirstOrDefault(f => f.Texture is not null))?.Texture;
            }
            else if (!area.Ages.TryGetValue(at.Age, out texture) && area.Ages.Count > 0)
                texture = area.Ages[area.Ages.Keys.Min()];
            return (area, texture, spot);
        }
        return null;
    }

    public static long HintCost(int bought) => bought < HintCosts.Length ? HintCosts[bought] : 0;

    public static (GossipQuest? Quest, string Why) Suggest(GossipState state, IReadOnlySet<string> gone, string? stage, double[]? position, int? except)
    {
        var open = GossipTable.Quests.Where(q => q.Number != except && !state.Done.ContainsKey(q.Number) && !(q.Stone is { } stone && gone.Contains(stone))).ToList();
        string why;
        if (MapSync.IsPlace(stage) && position is { Length: 3 })
        {
            var near = open
                .Select(q => (Quest: q, Distance: q.Spots.Where(s => s.Stage == stage).Select(s => Math.Sqrt((s.X - position[0]) * (s.X - position[0]) + (s.Z - position[2]) * (s.Z - position[2]))).DefaultIfEmpty(double.MaxValue).Min()))
                .Where(c => c.Distance < double.MaxValue)
                .OrderBy(c => c.Distance)
                .FirstOrDefault();
            if (near.Quest is not null)
                return (near.Quest, $"the nearest open quest in {stage}, {near.Distance:0.0} from Link at {position[0]:0.0}, {position[2]:0.0}");
            why = $"no open quest stands in {stage}";
        }
        else
            why = MapSync.IsPlace(stage) ? $"Link's place {stage} has no position" : "Link's place is not known";
        return (open.OrderBy(q => q.Points).ThenBy(q => q.Number).FirstOrDefault(), $"{why}, so the open quest with the fewest points");
    }

    readonly Logger _log;
    readonly Config _config;
    readonly MapSync _sync;
    readonly DocumentStore _store;
    readonly GamePhoto _photo;
    readonly string _path;
    readonly object _lock = new();
    readonly Dictionary<int, DateTime> _done = new();
    readonly Dictionary<int, int> _hints = new();
    readonly Dictionary<int, string> _photos = new();
    readonly List<GossipReaction> _reactions = new();
    readonly HashSet<(int, string)> _noTarget = new();
    int? _active;
    string? _stage;
    string? _sent;
    int _dwell;
    int _seen = -1;
    int? _awaiting;
    int? _offered;
    string? _offeredStage;
    DateTime _asked;
    long _version;
    bool _failed;

    public event Action? Changed;

    public GossipQuests(Logger log, Config config, NplnServices services, MapSync sync, DocumentStore store, GamePhoto photo, string path)
    {
        _log = log;
        _config = config;
        _sync = sync;
        _store = store;
        _photo = photo;
        _path = path;
        Load();
        sync.SyncStarted += SyncStarted;
        services.GameMessageReceived += Received;
        store.Changed += Committed;
    }

    public long Version
    {
        get
        {
            lock (_lock)
                return _version;
        }
    }

    public GossipState State()
    {
        lock (_lock)
            return new GossipState(_active, new Dictionary<int, DateTime>(_done), new Dictionary<int, int>(_hints), _reactions.ToList(), new Dictionary<int, string>(_photos), _dwell, _awaiting);
    }

    public void Pick(int? number)
    {
        lock (_lock)
        {
            if (number is { } n && Quest(n) is null || number == _active)
                return;
            _active = number;
            _dwell = 0;
            _seen = -1;
            _version++;
            _log.Write(number is { } chosen ? $"Gossip: quest #{chosen} ({Quest(chosen)!.Title}) is the active quest" : "Gossip: no quest is active");
            SendLocked("the quest was picked");
            SaveLocked();
        }
    }

    public static IReadOnlySet<string> Gone(ItemFlags? flags) => Stones
        .Where(s => flags is not null && flags.Bools.TryGetValue(Murmur3.Hash(GonePrefix + s), out var gone) && gone)
        .ToHashSet(StringComparer.Ordinal);

    public int? Offer(LinkWatch watch)
    {
        var placed = _sync.LastPlaced();
        var stage = LinkWatch.Field(placed?.Fields ?? new(), "stage_id");
        var position = placed is null ? null : LinkWatch.PositionOf(placed.Fields, "player_pos");
        return Offer(Gone(watch.Flags(watch.OpenView())), stage, position);
    }

    public int? Offer(IReadOnlySet<string> gone, string? stage, double[]? position)
    {
        lock (_lock)
        {
            var keep = _offered is { } s && s != _active && Quest(s) is { } kept && !_done.ContainsKey(s)
                && !(kept.Stone is { } stone && gone.Contains(stone)) && _offeredStage == stage;
            if (keep)
                return _offered;
            var (quest, why) = Suggest(State(), gone, stage, position, _active);
            if (quest?.Number != _offered)
                _log.Write(quest is null ? $"Gossip: no quest to suggest ({why})" : $"Gossip: suggesting quest #{quest.Number} ({quest.Title}): {why}");
            _offered = quest?.Number;
            _offeredStage = stage;
            return _offered;
        }
    }

    public bool BuyHint(int number)
    {
        lock (_lock)
        {
            if (Quest(number) is null || _done.ContainsKey(number))
                return false;
            var bought = _hints.GetValueOrDefault(number);
            if (bought >= HintCount)
                return false;
            var cost = HintCost(bought);
            if (_config.CheatMode)
                _log.Write($"Gossip: hint {bought + 1} of quest #{number} taken free in cheat mode");
            else if (Wallet.Debit(_store, cost) is { } left)
                _log.Write($"Gossip: hint {bought + 1} of quest #{number} bought for {cost} rupees; {Wallet.Holder} now holds {left}");
            else
            {
                _log.Write($"Gossip: hint {bought + 1} of quest #{number} not bought: {Wallet.Holder} holds fewer than {cost} rupees");
                return false;
            }
            _hints[number] = bought + 1;
            _version++;
            SaveLocked();
            return true;
        }
    }

    void SyncStarted()
    {
        lock (_lock)
        {
            _stage = null;
            _sent = null;
            _dwell = 0;
            _seen = -1;
        }
    }

    void Received(GameMessage message)
    {
        if (message.Type == StoneAction)
            Reacted(message);
        else if (message.Type == MapSync.PlayerInfo)
            Reported(message);
    }

    void Reacted(GameMessage message)
    {
        var stone = LinkWatch.Field(message.Fields, "stone_id");
        var action = LinkWatch.Field(message.Fields, "action_id");
        if (string.IsNullOrEmpty(stone) || string.IsNullOrEmpty(action))
            return;
        var done = false;
        lock (_lock)
        {
            _reactions.Add(new GossipReaction(message.Time, stone, action));
            if (_reactions.Count > ReactionsKept)
                _reactions.RemoveRange(0, _reactions.Count - ReactionsKept);
            _version++;
            var quest = GossipTable.Quests.FirstOrDefault(q => q.Stone == stone && q.ActionId == action);
            if (quest is not null && !_done.ContainsKey(quest.Number))
            {
                DoneLocked(quest, $"the game reported {stone} {action}", message.Time);
                done = true;
            }
            SaveLocked();
        }
        if (done)
            Changed?.Invoke();
    }

    void Reported(GameMessage message)
    {
        var stage = LinkWatch.Field(message.Fields, "stage_id");
        var answer = LinkWatch.Field(message.Fields, "research_actor_exists");
        var position = LinkWatch.PositionOf(message.Fields, "player_pos");
        var done = false;
        lock (_lock)
        {
            ExpireLocked();
            if (_active is { } n && Quest(n) is { IsStone: false } quest && !_done.ContainsKey(n) && _sent is not null && quest.Names(_sent))
            {
                var inView = answer == _sent + "_true";
                var distance = MapSync.IsPlace(stage) && position is { Length: 3 } ? quest.Distance(stage!, position[0], position[2]) : null;
                var close = distance is <= 0;
                var seen = !inView ? "not in view" : close ? "in view and close" : distance is { } d ? $"in view, {d:0.0} beyond reach" : "in view, Link's place not told";
                var kind = !inView ? 0 : close ? 2 : 1;
                if (kind != _seen)
                {
                    _seen = kind;
                    if (inView || _dwell > 0)
                        _log.Write($"Gossip: quest #{n}'s target is {seen} (Link at {Coordinates(position)} in {stage})");
                }
                var dwell = inView && close ? _dwell + 1 : 0;
                if (dwell != _dwell)
                {
                    _dwell = dwell;
                    _version++;
                }
                if (_dwell >= DwellReports)
                {
                    _dwell = 0;
                    _seen = -1;
                    DoneLocked(quest, $"the game reported {answer} for {DwellReports} reports in a row with Link within reach, last at {Coordinates(position)}", message.Time);
                    SaveLocked();
                    done = true;
                }
            }
            else if (_dwell != 0)
            {
                _dwell = 0;
                _version++;
            }
            if (MapSync.IsPlace(stage) && stage != _stage)
            {
                var first = _stage is null;
                _stage = stage;
                _dwell = 0;
                _seen = -1;
                SendLocked(first ? $"the sync's first report, in {stage}" : $"Link is now in {stage}");
            }
        }
        if (done)
            Changed?.Invoke();
    }

    static string Coordinates(double[]? position) => position is { Length: 3 }
        ? string.Join(", ", position.Select(v => v.ToString("0.00", CultureInfo.InvariantCulture)))
        : "an unknown spot";

    void DoneLocked(GossipQuest quest, string why, DateTime time)
    {
        _done[quest.Number] = time;
        _version++;
        _log.Write($"Gossip: quest #{quest.Number} ({quest.Title}) done, {quest.Points} points: {why}");
        AskPhotoLocked(quest.Number);
    }

    void AskPhotoLocked(int number)
    {
        ExpireLocked();
        if (_awaiting is { } waiting)
        {
            _log.Write($"Gossip: no photo is asked for quest #{number}: quest #{waiting}'s photo has not arrived yet");
            return;
        }
        if (!_photo.Request())
        {
            _log.Write($"Gossip: no photo is asked for quest #{number}: the photo request could not be signalled");
            return;
        }
        _awaiting = number;
        _asked = DateTime.UtcNow;
        _log.Write($"Gossip: asked the game for a photo of quest #{number}");
    }

    void ExpireLocked()
    {
        if (_awaiting is not { } number || DateTime.UtcNow - _asked < PhotoWindow)
            return;
        _log.Write($"Gossip: no photo arrived within {PhotoWindow.TotalMinutes:0} minutes of quest #{number}'s request; it stays without one");
        _awaiting = null;
        _version++;
    }

    void Committed(IReadOnlyList<StoredDocument> documents)
    {
        var paired = false;
        lock (_lock)
        {
            ExpireLocked();
            if (_awaiting is not { } number)
                return;
            foreach (var document in documents)
            {
                var name = document.Name;
                var at = name.IndexOf(RegularPrefix, StringComparison.Ordinal);
                if (at < 0 || document.Deleted is not null || !name.Contains(PhotoMark, StringComparison.Ordinal))
                    continue;
                var asked = new DateTimeOffset(_asked).ToUnixTimeSeconds();
                if (long.TryParse(name[(at + RegularPrefix.Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out var taken) && taken < asked - PhotoEarliness)
                    continue;
                _photos[number] = name;
                _awaiting = null;
                _version++;
                _log.Write($"Gossip: quest #{number}'s photo is the game's {name[(at + "photos/".Length)..]}, committed {(DateTime.UtcNow - _asked).TotalSeconds:0} s after the request");
                SaveLocked();
                paired = true;
                break;
            }
        }
        if (paired)
            Changed?.Invoke();
    }

    void SendLocked(string why)
    {
        if (_active is not { } n || Quest(n) is not { IsStone: false } quest || _done.ContainsKey(n) || _stage is null || _sync.State != SyncState.Syncing)
            return;
        if (quest.Target(_stage) is not { } actor)
        {
            if (_noTarget.Add((n, _stage)))
                _log.Write($"Gossip: quest #{n}'s target does not stand in {_stage}; no actor check is sent there");
            return;
        }
        if (_sync.CheckActor(actor, $"quest #{n}, {why}"))
        {
            _sent = actor;
            _dwell = 0;
            _seen = -1;
        }
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;
            var record = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
            if (record["active"] is { } active && Quest(active.GetValue<int>()) is not null)
                _active = active.GetValue<int>();
            foreach (var (key, value) in record["done"]?.AsObject() ?? new JsonObject())
                if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && Quest(n) is not null && value is not null
                    && DateTime.TryParse(value.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
                    _done[n] = time.ToLocalTime();
            foreach (var (key, value) in record["hints"]?.AsObject() ?? new JsonObject())
                if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && Quest(n) is not null && value is not null)
                    _hints[n] = Math.Clamp(value.GetValue<int>(), 0, HintCount);
            foreach (var (key, value) in record["photos"]?.AsObject() ?? new JsonObject())
                if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && Quest(n) is not null && value?.GetValue<string>() is { Length: > 0 } name)
                    _photos[n] = name;
            foreach (var item in record["reactions"]?.AsArray() ?? new JsonArray())
                if (item?["time"]?.GetValue<string>() is { } text && item["stone"]?.GetValue<string>() is { } stone && item["action"]?.GetValue<string>() is { } action
                    && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
                    _reactions.Add(new GossipReaction(time.ToLocalTime(), stone, action));
            _log.Write($"Gossip: {_done.Count} quest(s) done, {_photos.Count} with a photo, {_hints.Values.Sum()} hint(s) bought and {_reactions.Count} stone reaction(s) kept");
        }
        catch (Exception e)
        {
            _log.Write($"Gossip: could not read {_path}, the quests start from nothing: {e.GetType().Name}: {e.Message}");
            _active = null;
            _done.Clear();
            _hints.Clear();
            _photos.Clear();
            _reactions.Clear();
        }
    }

    void SaveLocked()
    {
        var done = new JsonObject();
        foreach (var (n, time) in _done.OrderBy(d => d.Key))
            done[n.ToString(CultureInfo.InvariantCulture)] = Stamp(time);
        var hints = new JsonObject();
        foreach (var (n, count) in _hints.OrderBy(h => h.Key))
            hints[n.ToString(CultureInfo.InvariantCulture)] = count;
        var photos = new JsonObject();
        foreach (var (n, name) in _photos.OrderBy(p => p.Key))
            photos[n.ToString(CultureInfo.InvariantCulture)] = name;
        var reactions = new JsonArray();
        foreach (var reaction in _reactions)
            reactions.Add(new JsonObject { ["time"] = Stamp(reaction.Time), ["stone"] = reaction.Stone, ["action"] = reaction.Action });
        var record = new JsonObject { ["active"] = _active, ["done"] = done, ["hints"] = hints, ["photos"] = photos, ["reactions"] = reactions };
        try
        {
            AtomicFile.Write(_path, record.ToJsonString(Options));
            _failed = false;
        }
        catch (Exception e)
        {
            if (_failed)
                return;
            _failed = true;
            _log.Write($"Gossip: could not keep {_path}: {e.Message}");
        }
    }

    static string Stamp(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
}
