using System.Globalization;
using System.Security.Cryptography;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public enum SyncState
{
    NotConnected,
    Asking,
    Syncing,
    Ended,
    NoAnswer
}

public enum SessionPhase
{
    NotConnected,
    Checking,
    Connecting,
    Opening,
    Open,
    Refused,
    NoAnswer,
    Ended
}

public sealed record PorterEntry(long Sequence, DateTime Time, bool FromGame, string Type, MapValue Fields);

public sealed record ProgressLine(string Label, int Set, int? Capacity, int Bytes);

public sealed class MapSync
{
    const long GameId = 2;
    const int EntriesKept = 500;
    const string ChatOperation = "chat_operation";
    const string SyncStart = "map_sync_start";
    const string SyncEnd = "map_sync_end";
    const string StartAck = "map_sync_start_ack";
    const string ActorCheck = "gossip_research_actor_check_request";
    const string PorterSessionId = "porter_session_id";
    const string GameSessionId = "game_session_id";
    public const string PlayerInfo = "map_sync_player_info";
    static readonly Dictionary<string, string> Reasons = new(StringComparer.Ordinal)
    {
        ["pairing_not_active"] = "the game says it is not paired",
        ["restricted"] = "restricted",
        ["nsa_unavailable"] = "no network account",
        ["unknown"] = "unknown"
    };
    public const string ChatResult = "chat_operation_result";
    public const string SaveDataFlags = "update_save_data_flags";
    internal const string LoadingStage = "LoadSaveData";

    public static bool IsPlace(string? stage) => !string.IsNullOrEmpty(stage) && stage != LoadingStage;
    const string ConnectDomainSuffix = "nintendo.net";
    const int ConnectDomainBuffer = 0x80;
    const long ConnectPort = 443;
    static readonly TimeSpan AckWait = TimeSpan.FromSeconds(10);
    static readonly TimeSpan DisconnectGrace = TimeSpan.FromSeconds(5);
    static readonly TimeSpan ReconnectAfter = TimeSpan.FromSeconds(10);
    const string StandDown = "nothing more is sent for it until the message stream reopens or Map or the Journal is opened";
    static readonly (string Key, string Label, int Bytes, int Bits)[] FlagLists =
    {
        ("location", "Locations", 8, 34),
        ("soft_soil", "Soft soil patches", 2, 10),
        ("business_scrub", "Business Scrubs", 4, 18),
        ("treasure_box", "Treasure chests", 24, 186),
        ("episode", "Story events", 32, 235),
        ("scarecrow", "Scarecrows", 2, 16),
        ("heart_pieces", "Pieces of Heart", 8, 36),
        ("room", "Rooms", 40, 300),
        ("floor", "Floors", 8, 44),
        ("defeated_enemy", "Enemies defeated", 16, 125),
        ("gold_skulltula", "Gold Skulltulas", 16, 101),
        ("hidden_grotto", "Hidden grottos", 8, 47),
        ("icon", "Map icons", 8, 36),
        ("knowledge", "Knowledge", 8, 55),
        ("state", "States", 8, 54),
        ("ocarina_score", "Ocarina songs", 2, 12)
    };

    readonly Logger _log;
    readonly NplnServices _services;
    readonly AngelService _angel;
    readonly object _lock = new();
    readonly LinkedList<PorterEntry> _entries = new();
    readonly Dictionary<string, PorterEntry> _last = new(StringComparer.Ordinal);
    readonly HashSet<string> _ended = new(StringComparer.Ordinal);
    readonly HashSet<string> _oddLists = new(StringComparer.Ordinal);
    System.Threading.Timer? _wait;
    PorterEntry? _placed;
    long _sequence;
    long? _stream;
    string? _porter;
    string? _game;
    SyncState _state = SyncState.NotConnected;
    System.Threading.Timer? _sessionWait;
    SessionPhase _phase = SessionPhase.NotConnected;
    SessionPhase _unanswered = SessionPhase.NotConnected;
    string? _phaseReason;
    long? _chatStream;
    long _session;
    long _sessionGeneration;
    bool _retried;
    bool _quitting;

    public event Action? Changed;
    public event Action? SyncStarted;

    public MapSync(Logger log, NplnServices services, AngelService angel, KeptState kept, CurrentGame game)
    {
        _log = log;
        _services = services;
        _angel = angel;
        Kept = kept;
        Game = game;
        services.MessagesOpened += StreamOpened;
        services.MessagesClosed += StreamClosed;
        services.GameMessageReceived += Received;
        angel.Heard += SessionHeard;
        angel.Changed += SessionChanged;
    }

    public AngelService Angel => _angel;

    public KeptState Kept { get; }

    public CurrentGame Game { get; }

    public (SessionPhase Phase, string? Reason) Session
    {
        get
        {
            lock (_lock)
                return (_phase, _phaseReason);
        }
    }

    public SyncState State
    {
        get
        {
            lock (_lock)
                return _state;
        }
    }

    public (string? Porter, string? Game) Sessions
    {
        get
        {
            lock (_lock)
                return (_porter, _game);
        }
    }

    public static IReadOnlyList<string> ListKeys => Array.ConvertAll(FlagLists, l => l.Key);

    public static int? ListBytes(string key) => FlagLists.FirstOrDefault(l => l.Key == key) is { Key: not null } list ? list.Bytes : null;

    public PorterEntry? Last(string type)
    {
        lock (_lock)
            return _last.GetValueOrDefault(type);
    }

    public PorterEntry? LastPlaced()
    {
        lock (_lock)
            return _placed ?? Kept.Place();
    }

    public (DateTime Time, IReadOnlyList<ProgressLine> Lines)? Progress()
    {
        var entry = Last(SaveDataFlags);
        if (entry is null)
            return null;
        var lines = new List<ProgressLine>();
        foreach (var (key, label, bytes, bits) in FlagLists)
        {
            if (!entry.Fields.Fields.TryGetValue(key, out var value) || value.ValueTypeCase != Value.ValueTypeOneofCase.BytesValue)
            {
                Odd(key, "is missing or not bytes");
                continue;
            }
            var data = value.BytesValue.Span;
            var set = 0;
            foreach (var b in data)
                set += System.Numerics.BitOperations.PopCount(b);
            var expected = data.Length == bytes;
            if (!expected)
                Odd(key, $"has {data.Length} bytes, not {bytes}");
            lines.Add(new ProgressLine(label, set, expected ? bits : null, data.Length));
        }
        return (entry.Time, lines);
    }

    void Odd(string key, string what)
    {
        lock (_lock)
            if (!_oddLists.Add(key))
                return;
        _log.Write($"Map: the flag list {key} {what}; shown raw");
    }

    public string SyncLine() => "Map sync: " + State switch
    {
        SyncState.NotConnected => "not connected, it starts when ZELDA NOTES connects in the game",
        SyncState.Asking => "asking the game…",
        SyncState.Syncing => "syncing",
        SyncState.Ended => "ended",
        SyncState.NoAnswer => "the game did not answer",
        _ => ""
    };

    public string PairingLine()
    {
        var answer = Last(ChatResult);
        if (answer is null)
            return "Pairing: not asked yet";
        var result = LinkWatch.Field(answer.Fields, "result") ?? "";
        var reason = LinkWatch.Field(answer.Fields, "reason");
        var time = When.Relative(answer.Time);
        if (result == "success")
            return $"Pairing: paired {time}";
        var words = reason is not null && Reasons.TryGetValue(reason, out var said) ? said : "unknown";
        return $"Pairing: {words} at {time}";
    }

    public DateTime? Updated()
    {
        DateTime? newest = null;
        void Take(DateTime? time)
        {
            if (time is { } at && at > DateTime.MinValue && (newest is null || at > newest))
                newest = at;
        }
        List<PorterEntry> entries;
        lock (_lock)
            entries = _last.Values.Where(e => e.FromGame).ToList();
        foreach (var entry in entries)
            Take(entry.Time);
        Take(LastPlaced()?.Time);
        if (_angel.Current is { } session && session.LatestSnapshot() is { Count: > 0 } snapshot)
            Take(snapshot.Time);
        if (Game.Records() is { ThisRun: true } records)
            Take(records.Time);
        Take(Game.Slot?.Saved);
        return newest;
    }

    public string? Freshness(bool playing) => State == SyncState.Syncing
        ? "Updating live"
        : Updated() is { } time ? $"{(playing ? "Updated" : "Last played")} {When.Relative(time)}" : null;

    public string SessionLine()
    {
        var (phase, reason) = Session;
        return phase switch
        {
            SessionPhase.Open when _angel.Current is { IsOpen: true } session => $"Session: open since {When.Relative(session.Opened)}",
            SessionPhase.Checking => "Session: asking for the pairing check…",
            SessionPhase.Connecting => "Session: connecting…",
            SessionPhase.Opening => "Session: waiting for the game to open it…",
            SessionPhase.NotConnected => "Session: none, the game is not connected",
            _ => $"Session: none, {reason ?? "not asked yet"}"
        };
    }

    public void Retry(string why)
    {
        lock (_lock)
        {
            if (_phase is SessionPhase.Refused or SessionPhase.NoAnswer or SessionPhase.Ended or SessionPhase.NotConnected)
            {
                _retried = false;
                BeginSessionLocked(why);
            }
            if (_state is SyncState.NoAnswer or SyncState.Ended)
                StartSyncLocked();
        }
        _angel.RetryReads(why);
        Changed?.Invoke();
    }

    public void Quit()
    {
        lock (_lock)
        {
            _quitting = true;
            EndLocked();
            EndSessionLocked();
        }
    }

    void BeginSessionLocked(string why)
    {
        if (_quitting || _phase is SessionPhase.Checking or SessionPhase.Connecting or SessionPhase.Opening or SessionPhase.Open)
            return;
        _sessionWait?.Dispose();
        _sessionGeneration++;
        if (CheckLocked())
            _log.Write($"Map: asked the game for its session ({why})");
    }

    bool CheckLocked()
    {
        if (Push(ChatOperation, With("op", "check")) is not { } stream)
        {
            _phase = SessionPhase.NotConnected;
            _phaseReason = null;
            return false;
        }
        _chatStream = stream.Id;
        _phase = SessionPhase.Checking;
        _phaseReason = null;
        WaitLocked(SessionPhase.Checking, "answer the pairing check");
        return true;
    }

    void ChatAnsweredLocked(MapValue fields)
    {
        var op = Text(fields, "op");
        var result = Text(fields, "result");
        var reason = Text(fields, "reason");
        var answer = reason is null ? result ?? "(no result)" : $"{result ?? "(no result)"} / {reason}";
        if (op == "check" && AwaitingLocked(SessionPhase.Checking))
        {
            if (result == "success")
                ConnectLocked();
            else
                RefuseLocked($"the game answered the pairing check {answer}");
        }
        else if (op == "connect" && AwaitingLocked(SessionPhase.Connecting))
        {
            if (result == "success")
            {
                _phase = SessionPhase.Opening;
                _log.Write("Map: connect answered success; waiting for the game to open the session");
                WaitLocked(SessionPhase.Opening, "open the session");
            }
            else
            {
                _angel.Wanted = false;
                RefuseLocked($"the game refused connect: {answer}");
            }
        }
    }

    bool AwaitingLocked(SessionPhase phase)
    {
        if (_phase == phase)
            return true;
        if (_phase != SessionPhase.NoAnswer || _unanswered != phase)
            return false;
        _log.Write($"Map: the game's late answer to {(phase == SessionPhase.Checking ? "the pairing check" : "connect")} is taken up");
        _phaseReason = null;
        return true;
    }

    void ConnectLocked()
    {
        var stream = _services.Newest;
        if (stream is null)
        {
            _phase = SessionPhase.NotConnected;
            return;
        }
        var domain = stream.Authority;
        if (!domain.EndsWith(ConnectDomainSuffix, StringComparison.Ordinal) || domain.Length >= ConnectDomainBuffer)
        {
            RefuseLocked($"the game's own host \"{domain}\" is one it would refuse to connect to");
            return;
        }
        _session = _angel.LastId;
        _angel.Wanted = true;
        var fields = With("op", "connect");
        fields.Fields["domain"] = new Value { StringValue = domain };
        fields.Fields["port"] = new Value { IntegerValue = ConnectPort };
        fields.Fields["is_ssl"] = new Value { BooleanValue = true };
        if (Push(ChatOperation, fields) is not { } pushed)
        {
            _angel.Wanted = false;
            _phase = SessionPhase.NotConnected;
            return;
        }
        _chatStream = pushed.Id;
        _phase = SessionPhase.Connecting;
        WaitLocked(SessionPhase.Connecting, "answer connect");
    }

    void RefuseLocked(string reason)
    {
        _sessionWait?.Dispose();
        _phase = SessionPhase.Refused;
        _phaseReason = reason;
        _log.Write($"Map: no session: {reason}; {StandDown}");
    }

    void WaitLocked(SessionPhase phase, string what)
    {
        _sessionWait?.Dispose();
        var generation = ++_sessionGeneration;
        _sessionWait = new System.Threading.Timer(_ => SessionUnanswered(generation, phase, what), null, AckWait, Timeout.InfiniteTimeSpan);
    }

    void SessionUnanswered(long generation, SessionPhase phase, string what)
    {
        lock (_lock)
        {
            if (generation != _sessionGeneration || _phase != phase)
                return;
            _phase = SessionPhase.NoAnswer;
            _unanswered = phase;
            _phaseReason = $"the game did not {what} within {AckWait.TotalSeconds:0} s";
            _log.Write($"Map: no session: {_phaseReason}; {StandDown}");
        }
        Changed?.Invoke();
    }

    void EndSessionLocked()
    {
        _sessionWait?.Dispose();
        _sessionGeneration++;
        var connected = _phase is SessionPhase.Connecting or SessionPhase.Opening or SessionPhase.Open
            || _phase == SessionPhase.NoAnswer && _angel.Wanted;
        _angel.Wanted = false;
        _chatStream = null;
        if (!connected)
            return;
        Push(ChatOperation, With("op", "disconnect"));
        _angel.EndLater(DisconnectGrace, $"still open {DisconnectGrace.TotalSeconds:0} s after disconnect");
    }

    void LoseSessionLocked(MessageStream stream)
    {
        _chatStream = null;
        _sessionWait?.Dispose();
        _sessionGeneration++;
        var active = _phase is SessionPhase.Checking or SessionPhase.Connecting or SessionPhase.Opening or SessionPhase.Open or SessionPhase.NoAnswer
            || _phase == SessionPhase.Ended && _retried;
        _phase = SessionPhase.NotConnected;
        _phaseReason = null;
        if (active)
        {
            _angel.Wanted = false;
            _angel.End("the message stream closed");
            _log.Write($"Map: message stream {stream.Id} closed; the session goes with it");
        }
        if (_services.Newest is { } other && other.Id != stream.Id)
        {
            _retried = false;
            BeginSessionLocked($"message stream {other.Id} is still open");
        }
    }

    void SessionHeard(SessionHeard heard)
    {
        lock (_lock)
            AddLocked(heard.FromGame, heard.Type, heard.Fields);
        Changed?.Invoke();
    }

    void SessionChanged()
    {
        lock (_lock)
        {
            var session = _angel.Current;
            if (session is null)
                return;
            if (session.IsOpen && _angel.Wanted && session.Id > _session
                && _phase is SessionPhase.Connecting or SessionPhase.Opening or SessionPhase.NoAnswer)
            {
                _sessionWait?.Dispose();
                _sessionGeneration++;
                _session = session.Id;
                _phase = SessionPhase.Open;
                _phaseReason = null;
            }
            else if (!session.IsOpen && session.Id == _session && _phase == SessionPhase.Open)
            {
                _angel.Wanted = false;
                _phase = SessionPhase.Ended;
                if (_quitting)
                    _phaseReason = session.EndedWhy;
                else if (!_retried && _services.Newest is not null)
                {
                    _retried = true;
                    _phaseReason = $"session {session.Id} ended ({session.EndedWhy}); asking again in {ReconnectAfter.TotalSeconds:0} s";
                    _log.Write($"Map: {_phaseReason}");
                    var generation = ++_sessionGeneration;
                    var ended = session.Id;
                    _sessionWait?.Dispose();
                    _sessionWait = new System.Threading.Timer(_ => Reconnect(generation, ended), null, ReconnectAfter, Timeout.InfiniteTimeSpan);
                }
                else
                {
                    _phaseReason = $"session {session.Id} ended ({session.EndedWhy})";
                    _log.Write($"Map: {_phaseReason}; {StandDown}");
                }
            }
        }
        Changed?.Invoke();
    }

    void Reconnect(long generation, long ended)
    {
        lock (_lock)
        {
            if (generation != _sessionGeneration || _phase != SessionPhase.Ended)
                return;
            BeginSessionLocked($"{ReconnectAfter.TotalSeconds:0} s after session {ended} ended");
        }
        Changed?.Invoke();
    }

    void StreamOpened(MessageStream stream)
    {
        lock (_lock)
        {
            _retried = false;
            BeginSessionLocked($"message stream {stream.Id} opened");
            if (_porter is null)
            {
                _log.Write($"Map: message stream {stream.Id} opened; the map sync starts");
                StartSyncLocked();
            }
        }
        Changed?.Invoke();
    }

    void StreamClosed(MessageStream stream)
    {
        var synced = false;
        lock (_lock)
        {
            var chat = _chatStream == stream.Id;
            if (chat)
                LoseSessionLocked(stream);
            if (_stream != stream.Id)
            {
                if (!chat)
                    return;
            }
            else
            {
                _log.Write($"Map: message stream {stream.Id} closed; sync {_porter} forgotten");
                _porter = null;
                _game = null;
                _stream = null;
                _state = SyncState.NotConnected;
                synced = true;
            }
        }
        if (synced)
            Game.Closed();
        Changed?.Invoke();
    }

    public bool CheckActor(string actorId, string why)
    {
        lock (_lock)
        {
            if (_porter is null || _game is null || _state != SyncState.Syncing)
            {
                _log.Write($"Gossip: no sync is open, so the actor check for {actorId} ({why}) was not sent");
                return false;
            }
            var fields = Ids(_porter, _game);
            fields.Fields["actor_id"] = new Value { StringValue = actorId };
            if (Push(ActorCheck, fields) is null)
                return false;
            _log.Write($"Gossip: asked the game for actor {actorId} on sync {_porter}/{_game} ({why})");
            return true;
        }
    }

    void Received(GameMessage message)
    {
        var started = false;
        PorterEntry entry;
        lock (_lock)
        {
            entry = AddLocked(true, message.Type, message.Fields);
            _last[message.Type] = entry;
            if (message.Type == ChatResult)
                ChatAnsweredLocked(message.Fields);
            if (message.Type == PlayerInfo && IsPlace(Text(message.Fields, "stage_id")))
            {
                _placed = entry;
                Kept.TakePlace(entry);
            }
            var porter = Text(message.Fields, PorterSessionId);
            var game = Text(message.Fields, GameSessionId);
            if (porter is not null && porter == _porter)
            {
                if (message.Type == StartAck && game is not null && _game is null)
                {
                    _game = game;
                    _state = SyncState.Syncing;
                    started = true;
                    _log.Write($"Map: sync {_porter} acknowledged as game session {_game}");
                }
            }
            else if (porter is not null && game is not null && _ended.Add(Pair(porter, game)))
            {
                _log.Write($"Map: the game reported on sync {porter}/{game}, which the stand-in does not hold; ending it");
                Push(SyncEnd, Ids(porter, game));
                if (_state != SyncState.Syncing)
                    StartSyncLocked();
            }
        }
        if (message.Type == PlayerInfo)
            Game.Stage(Text(message.Fields, "stage_id"));
        else if (message.Type == SaveDataFlags)
            Game.Report(entry);
        if (started)
            SyncStarted?.Invoke();
        Changed?.Invoke();
    }

    void StartSyncLocked()
    {
        EndLocked();
        var porter = RandomNumberGenerator.GetHexString(16, true);
        if (Push(SyncStart, With(PorterSessionId, porter)) is not { } started)
        {
            _state = SyncState.NotConnected;
            return;
        }
        _porter = porter;
        _game = null;
        _stream = started.Id;
        _state = SyncState.Asking;
        _wait?.Dispose();
        _wait = new System.Threading.Timer(_ => Unanswered(porter), null, AckWait, Timeout.InfiniteTimeSpan);
    }

    void Unanswered(string porter)
    {
        lock (_lock)
        {
            if (_porter != porter || _game is not null || _state != SyncState.Asking)
                return;
            _state = SyncState.NoAnswer;
            _log.Write($"Map: the game did not answer sync {porter} within {AckWait.TotalSeconds:0} s");
        }
        Changed?.Invoke();
    }

    void EndLocked()
    {
        if (_porter is null)
            return;
        if (_game is not null)
        {
            _ended.Add(Pair(_porter, _game));
            Push(SyncEnd, Ids(_porter, _game));
        }
        else
            _log.Write($"Map: sync {_porter} forgotten before the game acknowledged it");
        _porter = null;
        _game = null;
        _stream = null;
        _state = SyncState.Ended;
    }

    MessageStream? Push(string type, MapValue fields)
    {
        var stream = _services.Push(type, fields);
        if (stream is not null)
            AddLocked(false, type, fields);
        return stream;
    }

    PorterEntry AddLocked(bool fromGame, string type, MapValue fields)
    {
        var entry = new PorterEntry(++_sequence, DateTime.Now, fromGame, type, fields);
        _entries.AddLast(entry);
        while (_entries.Count > EntriesKept)
            _entries.RemoveFirst();
        return entry;
    }

    static string Pair(string porter, string game) => porter + "/" + game;

    static MapValue Fields() => new() { Fields = { ["game_id"] = new Value { IntegerValue = GameId } } };

    static MapValue With(string key, string value)
    {
        var fields = Fields();
        fields.Fields[key] = new Value { StringValue = value };
        return fields;
    }

    static MapValue Ids(string porter, string game)
    {
        var fields = With(PorterSessionId, porter);
        fields.Fields[GameSessionId] = new Value { StringValue = game };
        return fields;
    }

    static string? Text(MapValue fields, string key) =>
        fields.Fields.TryGetValue(key, out var value) && value.ValueTypeCase == Value.ValueTypeOneofCase.StringValue && value.StringValue.Length > 0
            ? value.StringValue
            : null;

    public static string Describe(MapValue fields) =>
        string.Join(", ", fields.Fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}={Describe(f.Value)}"));

    public static string Describe(Value value) => value.ValueTypeCase switch
    {
        Value.ValueTypeOneofCase.NullValue => "null",
        Value.ValueTypeOneofCase.BooleanValue => value.BooleanValue ? "true" : "false",
        Value.ValueTypeOneofCase.IntegerValue => value.IntegerValue.ToString(CultureInfo.InvariantCulture),
        Value.ValueTypeOneofCase.FloatValue => value.FloatValue.ToString("0.###", CultureInfo.InvariantCulture),
        Value.ValueTypeOneofCase.DoubleValue => value.DoubleValue.ToString("0.###", CultureInfo.InvariantCulture),
        Value.ValueTypeOneofCase.TimestampValue => value.TimestampValue.ToDateTime().ToString("O", CultureInfo.InvariantCulture),
        Value.ValueTypeOneofCase.StringValue => $"\"{value.StringValue}\"",
        Value.ValueTypeOneofCase.BytesValue => $"<{value.BytesValue.Length} bytes {Convert.ToHexString(value.BytesValue.Span).ToLowerInvariant()}>",
        Value.ValueTypeOneofCase.ArrayValue => $"[{string.Join(", ", value.ArrayValue.Values.Select(Describe))}]",
        Value.ValueTypeOneofCase.MapValue => $"{{{Describe(value.MapValue)}}}",
        Value.ValueTypeOneofCase.ReferenceValue => $"ref {value.ReferenceValue}",
        _ => "(unset)"
    };
}
