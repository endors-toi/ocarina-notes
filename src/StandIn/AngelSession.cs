using System.Buffers.Binary;
using System.Globalization;
using System.Threading.Channels;
using Google.Protobuf;
using OcarinaNotes.Npln.Angel;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed class AngelSession
{
    const string RequestId = "__request_id";
    const string MethodName = "MN";
    const string Arguments = "Args";
    const string Hint = "HintConditions";
    const string StageKey = "StageID";
    const string ZoneKey = "ZoneID";
    const string RoomKey = "RoomID";
    const int ChainSteps = 4;
    static readonly string[] PlayerKeys = { StageKey, ZoneKey, "StateID", RoomKey, "FloorNum", "PlayerPos", "PlayerPosForConcierge", "PlayerFrontForConcierge", "PlayerIsChild" };

    readonly object _lock = new();
    readonly Dictionary<string, Value> _player = new(StringComparer.Ordinal);
    readonly Dictionary<uint, bool> _boolFlags = new();
    readonly Dictionary<ulong, bool> _keyFlags = new();
    IReadOnlyList<uint> _askedBools = Array.Empty<uint>();
    IReadOnlyList<ulong> _askedKeys = Array.Empty<ulong>();
    bool _itemsAnswered;
    DateTime _itemsRead;
    string? _stage;
    string? _place;
    string? _zone;
    bool _refreshing;
    DateTime _refreshAt;
    (string? Stage, long? Room) _refreshFor;
    readonly Func<ConnectSessionResponse, bool> _send;
    readonly TaskCompletionSource<string> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly CancellationTokenSource _ending = new();
    readonly Dictionary<long, SentRequest> _requests = new();
    readonly Dictionary<string, long> _kinds = new(StringComparer.Ordinal);
    long _requestIds;
    long _snapshots;
    MapValue? _snapshot;
    DateTime _snapshotTime;
    int _readStep;

    internal AngelSession(long id, string connection, Func<ConnectSessionResponse, bool> send)
    {
        Id = id;
        Connection = connection;
        Opened = DateTime.Now;
        LastSent = DateTime.UtcNow;
        _send = send;
    }

    public long Id { get; }
    public string Connection { get; }
    public DateTime Opened { get; }
    public bool IsOpen => !_ended.Task.IsCompleted;
    public string? EndedWhy => _ended.Task.IsCompleted ? _ended.Task.Result : null;
    public long FramesIn { get; private set; }
    public long BytesIn { get; private set; }
    public long FramesOut { get; private set; }
    public long BytesOut { get; private set; }
    public long Refreshes { get; private set; }

    internal Task<string> Ended => _ended.Task;
    internal CancellationToken Ending => _ending.Token;
    internal DateTime LastSent { get; private set; }
    internal DateTime? HandshakeSent { get; set; }
    internal bool InitializedSent { get; private set; }
    internal ArrayValue ActorIds { get; set; } = new();
    internal bool ItemsProbed { get; set; }
    public string? Probe { get; internal set; }
    internal string? ProbeLogged { get; set; }

    internal void KeepPlace(string? label)
    {
        lock (_lock)
            _place = label;
    }

    internal bool ProbeInFlagRead { get; set; }
    internal bool ProbeListsTold { get; set; }
    internal bool ToldNoItems { get; set; }
    internal RecordsProbe Records { get; } = new();

    internal (IReadOnlyList<uint> Bools, IReadOnlyList<ulong> Keys) Asked
    {
        get
        {
            lock (_lock)
                return (_askedBools, _askedKeys);
        }
        set
        {
            lock (_lock)
                (_askedBools, _askedKeys) = value;
        }
    }

    public (long Count, DateTime Time, MapValue? Fields) LatestSnapshot()
    {
        lock (_lock)
            return (_snapshots, _snapshotTime, _snapshot);
    }

    public SessionView View()
    {
        lock (_lock)
            return new SessionView(
                new Dictionary<string, Value>(_player, StringComparer.Ordinal),
                _stage,
                _zone,
                _place,
                new Dictionary<uint, bool>(_boolFlags),
                new Dictionary<ulong, bool>(_keyFlags),
                _itemsAnswered);
    }

    internal (string? Stage, bool Answered, Dictionary<uint, bool> Bools, Dictionary<ulong, bool> Keys, DateTime Read) Items()
    {
        lock (_lock)
            return (_stage, _itemsAnswered, new Dictionary<uint, bool>(_boolFlags), new Dictionary<ulong, bool>(_keyFlags), _itemsRead);
    }

    public IReadOnlyDictionary<string, long> Kinds()
    {
        lock (_lock)
            return new Dictionary<string, long>(_kinds, StringComparer.Ordinal);
    }

    internal bool End(string why)
    {
        if (!_ended.TrySetResult(why))
            return false;
        try
        {
            _ending.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        return true;
    }

    internal bool MarkInitialized()
    {
        lock (_lock)
        {
            if (InitializedSent)
                return false;
            InitializedSent = true;
            return true;
        }
    }

    internal bool MarkInitializedAnswered()
    {
        lock (_lock)
        {
            if (InitializedAnswered)
                return false;
            InitializedAnswered = true;
            return true;
        }
    }

    internal bool InitializedAnswered { get; private set; }

    internal bool BeginChain()
    {
        lock (_lock)
        {
            if (_readStep is > 0 and < ChainSteps)
                return false;
            _readStep = 1;
            return true;
        }
    }

    internal bool StopReads()
    {
        lock (_lock)
        {
            var reading = _readStep > 0;
            _readStep = 0;
            return reading;
        }
    }

    internal bool Advance(int from)
    {
        lock (_lock)
        {
            if (_readStep != from)
                return false;
            _readStep = from + 1;
            return true;
        }
    }

    internal void ChainDone()
    {
        lock (_lock)
        {
            _refreshAt = DateTime.Now;
            _refreshFor = (_stage, RoomLocked());
        }
    }

    internal string? StartRefresh(TimeSpan every)
    {
        var now = DateTime.Now;
        lock (_lock)
        {
            if (_readStep < ChainSteps || _refreshing)
                return null;
            var place = (_stage, RoomLocked());
            var why = place != _refreshFor
                ? "the stage or room changed"
                : now - _refreshAt >= every ? $"{every.TotalSeconds:0} s passed" : null;
            if (why is null)
                return null;
            _refreshing = true;
            _refreshAt = now;
            _refreshFor = place;
            Refreshes++;
            return why;
        }
    }

    internal void EndRefresh()
    {
        lock (_lock)
            _refreshing = false;
    }

    long? RoomLocked() =>
        _player.TryGetValue(RoomKey, out var room) && room.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? room.IntegerValue : null;

    internal void KeepState(MapValue fields)
    {
        if (!fields.Fields.TryGetValue(Hint, out var hint) || hint.ValueTypeCase != Value.ValueTypeOneofCase.MapValue)
            return;
        var conditions = hint.MapValue;
        lock (_lock)
        {
            foreach (var key in PlayerKeys)
                if (conditions.Fields.TryGetValue(key, out var value))
                    _player[key] = value;
            if (conditions.Fields.TryGetValue(StageKey, out var stage) && stage.ValueTypeCase == Value.ValueTypeOneofCase.StringValue && MapSync.IsPlace(stage.StringValue))
            {
                if (stage.StringValue != _stage)
                    (_zone, _place) = (null, null);
                _stage = stage.StringValue;
                if (conditions.Fields.TryGetValue(ZoneKey, out var zone) && zone.ValueTypeCase == Value.ValueTypeOneofCase.StringValue && zone.StringValue.Length > 0)
                    _zone = zone.StringValue;
            }
        }
    }

    internal void KeepItems(IEnumerable<(uint Hash, bool Set)> bools, IEnumerable<(ulong Key, bool Set)> keys, bool answered)
    {
        lock (_lock)
        {
            if (answered && _askedBools.Count + _askedKeys.Count > 0)
            {
                _itemsAnswered = true;
                _itemsRead = DateTime.Now;
            }
            foreach (var (hash, set) in bools)
                _boolFlags[hash] = set;
            foreach (var (key, set) in keys)
                _keyFlags[key] = set;
        }
    }

    internal List<SentRequest> TakeOverdue(TimeSpan after)
    {
        var now = DateTime.Now;
        lock (_lock)
        {
            var overdue = _requests.Values.Where(r => r.Reply is null && !r.Overdue && now - r.Sent >= after).OrderBy(r => r.Id).ToList();
            foreach (var request in overdue)
                request.Overdue = true;
            return overdue;
        }
    }

    internal void CountIn(int bytes)
    {
        lock (_lock)
        {
            FramesIn++;
            BytesIn += bytes;
        }
    }

    internal bool CountKind(string kind)
    {
        lock (_lock)
        {
            _kinds[kind] = _kinds.GetValueOrDefault(kind) + 1;
            return _kinds[kind] == 1;
        }
    }

    internal void KeepSnapshot(MapValue fields)
    {
        lock (_lock)
        {
            _snapshots++;
            _snapshot = fields;
            _snapshotTime = DateTime.Now;
        }
    }

    internal bool Send(MapValue fields)
    {
        if (!IsOpen)
            return false;
        var response = new ConnectSessionResponse { Field1 = new Payload { Field3 = fields } };
        var size = response.CalculateSize();
        if (!_send(response))
            return false;
        lock (_lock)
        {
            FramesOut++;
            BytesOut += size;
            LastSent = DateTime.UtcNow;
        }
        return true;
    }

    internal (SentRequest Request, MapValue Fields)? Request(uint method, string name, MapValue? args, bool refresh)
    {
        SentRequest sent;
        var fields = new MapValue();
        lock (_lock)
        {
            sent = new SentRequest(++_requestIds, method, name, DateTime.Now, refresh);
            fields.Fields[RequestId] = new Value { IntegerValue = sent.Id };
            fields.Fields[MethodName] = new Value { IntegerValue = method };
            if (args is not null)
                fields.Fields[Arguments] = new Value { MapValue = args };
            _requests[sent.Id] = sent;
        }
        if (!Send(fields))
        {
            lock (_lock)
                _requests.Remove(sent.Id);
            return null;
        }
        return (sent, fields);
    }

    internal SentRequest? Answer(long id, MapValue fields)
    {
        lock (_lock)
        {
            if (!_requests.TryGetValue(id, out var sent) || sent.Reply is not null)
                return null;
            sent.Reply = fields;
            sent.Answered = DateTime.Now;
            if (sent.Refresh)
                _requests.Remove(id);
            return sent;
        }
    }

    public static Value? Find(MapValue fields, string key)
    {
        if (fields.Fields.TryGetValue(key, out var value))
            return value;
        foreach (var nested in fields.Fields.Values)
            if (nested.ValueTypeCase == Value.ValueTypeOneofCase.MapValue && nested.MapValue.Fields.TryGetValue(key, out var inner))
                return inner;
        return null;
    }
}
