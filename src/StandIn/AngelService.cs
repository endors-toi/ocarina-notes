using System.Buffers.Binary;
using System.Globalization;
using System.Threading.Channels;
using Google.Protobuf;
using OcarinaNotes.Npln.Angel;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record SessionHeard(bool FromGame, string Type, MapValue Fields);

public sealed record SessionView(
    IReadOnlyDictionary<string, Value> Player,
    string? Stage,
    string? Zone,
    string? Place,
    IReadOnlyDictionary<uint, bool> BoolFlags,
    IReadOnlyDictionary<ulong, bool> KeyFlags,
    bool ItemsAnswered);

public sealed class SentRequest
{
    public SentRequest(long id, uint method, string name, DateTime sent, bool refresh)
    {
        Id = id;
        Method = method;
        Name = name;
        Sent = sent;
        Refresh = refresh;
    }

    public long Id { get; }
    public uint Method { get; }
    public string Name { get; }
    public DateTime Sent { get; }
    public bool Refresh { get; }
    public MapValue? Reply { get; internal set; }
    public DateTime? Answered { get; internal set; }
    internal bool Overdue { get; set; }
}

public sealed class AngelService
{
    const string ConnectSession = "/nn.npln.angel.v1.SessionService/ConnectSession";
    const string RequestId = "__request_id";
    const string KeepAlive = "__keepalive";
    const string EventName = "EN";
    public const uint Handshake = 0x0d1743f3;
    public const uint Initialized = 0x59523bd2;
    public const uint SnapshotEvent = 0x680a27ac;
    public const uint FlagsEvent = 0xda1076f8;
    public const uint ActorRead = 0x9889cc1d;
    public const uint FlagRead = 0xceffb241;
    public const uint ExtendedRead = 0xb1ff5ad6;
    const string ActorInstanceIds = "ActorInstanceIDs";
    const string InstanceIds = "InstanceIDs";
    static readonly string[] SnapshotKeys = { "StageID", "PlayerPos", "ActorInstanceInfoList", "PlayerIsChild", "BoolFlagLength" };
    static readonly string[] FlagHashKeys =
    {
        "BoolFlagNameHashes", "U64KeyBoolFlagNameHashes", "S32FlagNameHashes", "EnumFlagNameHashes", "StringFlagNameHashes",
        "DFBoolNameHashes", "DFS32NameHashes", "DFStringNameHashes", "PouchBottleItemNumNameHashes"
    };
    static readonly string[] ExtendedHashKeys = { "SPEFlagHashes", "SPEIntGameDataHashes", "SPEEnumGameDataHashes", "SPEStringGameDataHashes" };
    const uint SubArea = 0xf74e0e8e;
    static readonly string[] SubAreaKeys = { "EnumFlagNameHashes", "StringFlagNameHashes" };
    const string ExtendedSubAreaKey = "SPEStringGameDataHashes";
    public const uint Place = 0xc458f1eb;
    const string StringNameList = "StringFlagNameHashList";
    const string StringValueList = "StringList";
    const string BoolNamesKey = "BoolFlagNameHashes";
    const string StringNamesKey = "StringFlagNameHashes";
    const string KeyNamesKey = "U64KeyBoolFlagNameHashes";
    const string NumberNamesKey = "S32FlagNameHashes";
    const string ExtendedNumberNamesKey = "SPEIntGameDataHashes";
    const int BoolCapacity = 1000;
    const int KeyCapacity = 290;
    const string Hint = "HintConditions";
    const string BoolNameList = "BoolFlagNameHashList";
    const string BoolValueList = "BoolList";
    const string KeyNameList = "U64KeyBoolFlagNameHashList";
    const string KeyValueList = "U64KeyBoolList";
    static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    static readonly TimeSpan HandshakeWait = TimeSpan.FromSeconds(5);
    static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(10);
    static readonly TimeSpan KeepAliveAfter = TimeSpan.FromSeconds(30);
    static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(10);
    static readonly TimeSpan CountsEvery = TimeSpan.FromMinutes(1);

    readonly Logger _log;
    readonly AuthService _auth;
    readonly bool _recordsProbe;
    readonly object _lock = new();
    readonly HashSet<string> _findings = new(StringComparer.Ordinal);
    AngelSession? _current;
    long _ids;
    int _headersLogged;
    volatile bool _wanted;

    public event Action? Changed;
    public event Action<SessionHeard>? Heard;
    public event Action<MapValue, DateTime>? HistoryHeard;

    public AngelService(Logger log, AuthService auth, bool recordsProbe)
    {
        _log = log;
        _auth = auth;
        _recordsProbe = recordsProbe;
        HallRecords.Check(log);
        if (!recordsProbe)
            log.Write("Probe: the Hall of Fallen Foes probe is off (RecordsProbe in the settings file); the records are read and kept, and their changes are not logged");
    }

    public AngelSession? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public bool Wanted
    {
        get => _wanted;
        set => _wanted = value;
    }

    public void RetryReads(string why)
    {
        if (Current is { IsOpen: true } session)
            StartReads(session, why);
    }

    public long LastId => Interlocked.Read(ref _ids);

    public Func<(IReadOnlyList<uint> Bools, IReadOnlyList<ulong> Keys)?>? ItemFlags { get; set; }

    public Func<uint, string?>? PlaceLabel { get; set; }

    public void Register(Dispatch dispatch) =>
        dispatch.Duplex<ConnectSessionRequest, ConnectSessionResponse>(ConnectSession, ConnectAsync);

    public void End(string why) => Current?.End(why);

    public void EndLater(TimeSpan delay, string why)
    {
        var last = LastId;
        _ = Task.Run(async () =>
        {
            await Task.Delay(delay);
            if (Current is { } session && session.Id <= last)
                session.End(why);
        });
    }

    async Task ConnectAsync(Call call, ChannelReader<ConnectSessionRequest> incoming, Func<ConnectSessionResponse, bool> send, CancellationToken aborted)
    {
        if (Interlocked.Exchange(ref _headersLogged, 1) == 0)
            _log.Write($"Angel: the first session's headers: {Headers(call)}");
        if (call.Header("authorization") is not null)
            _auth.Authorize(call);
        else
            Finding("no-authorization", "the session carries no authorization header; accepted");
        var session = new AngelSession(Interlocked.Increment(ref _ids), call.Connection, send);
        if (!_wanted)
        {
            _log.Write($"Angel: finding: the game opened session {session.Id} on {call.Connection} while the stand-in had not asked for one; ended at once with status 0");
            return;
        }
        AngelSession? previous;
        lock (_lock)
        {
            previous = _current;
            _current = session;
        }
        previous?.End("a newer session opened");
        _log.Write($"Angel: session {session.Id} opened on connection {call.Connection}");
        Raise();
        Ask(session, Handshake, "Handshake", null);
        session.HandshakeSent = DateTime.UtcNow;
        var reading = ReadAsync(session, incoming);
        var ticking = TickAsync(session);
        var done = await Task.WhenAny(reading, session.Ended);
        if (done == reading)
            session.End(aborted.IsCancellationRequested ? "the game reset it" : "the game ended its side");
        var why = await session.Ended;
        await ticking;
        _log.Write($"Angel: session {session.Id} ended ({why}) after {Minutes(DateTime.Now - session.Opened)}; {Counts(session)}");
        Raise();
    }

    async Task ReadAsync(AngelSession session, ChannelReader<ConnectSessionRequest> incoming)
    {
        await foreach (var request in incoming.ReadAllAsync())
        {
            try
            {
                Received(session, request);
            }
            catch (Exception e)
            {
                _log.Write($"Angel: handling a message on session {session.Id} failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }

    async Task TickAsync(AngelSession session)
    {
        using var timer = new PeriodicTimer(Tick);
        var counts = DateTime.UtcNow + CountsEvery;
        var keptAlive = false;
        try
        {
            while (await timer.WaitForNextTickAsync(session.Ending))
            {
                var now = DateTime.UtcNow;
                if (!session.InitializedSent && session.HandshakeSent is { } asked && now - asked >= HandshakeWait)
                {
                    _log.Write($"Angel: no reply to Handshake on session {session.Id} within {HandshakeWait.TotalSeconds:0} s; saying Initialized anyway");
                    SayInitialized(session);
                }
                foreach (var overdue in session.TakeOverdue(ReplyWait))
                {
                    _log.Write($"Angel: no reply to {overdue.Name} #{overdue.Id} on session {session.Id} within {ReplyWait.TotalSeconds:0} s; it is not asked again");
                    Next(session, overdue, null);
                }
                if (session.StartRefresh(RefreshEvery) is { } why)
                {
                    if (session.Refreshes == 1)
                        _log.Write($"Angel: session {session.Id}: first refresh of the actor and flag reads ({why}); later refreshes are counted, not logged");
                    if (!Ask(session, ActorRead, "the actor read (refresh)", null, true))
                        session.EndRefresh();
                }
                if (now - session.LastSent >= KeepAliveAfter)
                {
                    var fields = new MapValue { Fields = { [KeepAlive] = new Value { BooleanValue = true } } };
                    if (session.Send(fields))
                    {
                        if (!keptAlive)
                            _log.Write($"Angel: sent {KeepAlive} on session {session.Id} after {KeepAliveAfter.TotalSeconds:0} s with nothing else to say");
                        keptAlive = true;
                        Tell(new SessionHeard(false, $"session {KeepAlive}", fields));
                    }
                }
                if (now >= counts)
                {
                    counts = now + CountsEvery;
                    _log.Write($"Angel: session {session.Id} open {Minutes(DateTime.Now - session.Opened)}; {Counts(session)}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    void Received(AngelSession session, ConnectSessionRequest request)
    {
        var size = request.CalculateSize();
        session.CountIn(size);
        var payload = request.Field1;
        if (payload is null || payload.ValueCase != Payload.ValueOneofCase.Field3)
        {
            var what = payload is null ? "no payload" : $"a payload of kind {payload.ValueCase}";
            Finding("payload-" + what, $"a message on session {session.Id} carries {what}, not a map; kept whole in the session file");
            Tell(new SessionHeard(true, $"session message with {what}", new MapValue()));
            return;
        }
        var fields = payload.Field3;
        if (fields.Fields.TryGetValue(KeepAlive, out var alive) && alive.ValueTypeCase == Value.ValueTypeOneofCase.BooleanValue && alive.BooleanValue)
        {
            if (session.CountKind(KeepAlive))
                _log.Write($"Angel: the game sent {KeepAlive} on session {session.Id}: {MapSync.Describe(fields)}");
            Tell(new SessionHeard(true, $"session {KeepAlive}", fields));
            return;
        }
        if (fields.Fields.TryGetValue(EventName, out var name))
        {
            Event(session, name, fields, size);
            return;
        }
        if (fields.Fields.TryGetValue(RequestId, out var id) && id.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue)
        {
            Reply(session, id.IntegerValue, fields);
            return;
        }
        if (session.CountKind("unclassified"))
            _log.Write($"Angel: finding: session {session.Id} carried a message with neither {EventName} nor an integer {RequestId}: {MapSync.Describe(fields)}");
        Tell(new SessionHeard(true, "session message", fields));
    }

    void Event(AngelSession session, Value name, MapValue fields, int size)
    {
        uint? code = name.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? unchecked((uint)name.IntegerValue) : null;
        var kind = code switch
        {
            SnapshotEvent when SnapshotKeys.Any(k => AngelSession.Find(fields, k) is not null) => "snapshot",
            SnapshotEvent => "history",
            FlagsEvent => "UpdateSaveDataFlags",
            { } other => $"event 0x{other:x8}",
            null => $"event {EventName}={MapSync.Describe(name)}"
        };
        var label = code is { } c ? $"{kind} ({EventName} 0x{c:x8})" : kind;
        if (session.CountKind(kind))
            _log.Write($"Angel: first {label} on session {session.Id} ({size} bytes): {MapSync.Describe(fields)}");
        switch (kind)
        {
            case "snapshot":
                session.KeepSnapshot(fields);
                session.KeepState(fields);
                KeepItems(session, fields, false);
                TakePlace(session, fields);
                ProbeRecords(session, fields, "a snapshot");
                Raise();
                return;
            case "history":
                HistoryHeard?.Invoke(fields, DateTime.Now);
                break;
        }
        Tell(new SessionHeard(true, $"session {label}", fields));
    }

    void Reply(AngelSession session, long id, MapValue fields)
    {
        var sent = session.Answer(id, fields);
        if (sent is null)
        {
            _log.Write($"Angel: finding: session {session.Id} carried a reply to {RequestId} {id}, which the stand-in did not ask or which was already answered: {MapSync.Describe(fields)}");
            Tell(new SessionHeard(true, $"session reply #{id}", fields));
            return;
        }
        var after = (sent.Answered!.Value - sent.Sent).TotalMilliseconds;
        if (!sent.Refresh || session.Refreshes == 1)
            _log.Write($"Angel: the game answered {sent.Name} #{id} on session {session.Id} after {after.ToString("0", CultureInfo.InvariantCulture)} ms: {MapSync.Describe(fields)}");
        Tell(new SessionHeard(true, $"session reply to {sent.Name} #{id}", fields));
        switch (sent.Method)
        {
            case FlagRead or ExtendedRead:
                session.KeepState(fields);
                KeepItems(session, fields, true);
                ProbePlace(session, sent, fields);
                ProbeRecords(session, fields, $"{sent.Name} #{id}");
                if (_recordsProbe && sent.Method == ExtendedRead && !sent.Refresh && session.Records.Unanswered() is { } unanswered)
                    _log.Write($"{unanswered} (session {session.Id})");
                break;
        }
        if (sent.Refresh && sent.Overdue)
            _log.Write($"Angel: {sent.Name} #{id} on session {session.Id} was answered after its refresh had moved on; kept, and nothing more is asked for it");
        else
            Next(session, sent, fields);
        Raise();
    }

    void Next(AngelSession session, SentRequest sent, MapValue? reply)
    {
        if (sent.Refresh)
        {
            NextRefresh(session, sent, reply);
            return;
        }
        switch (sent.Method)
        {
            case Handshake:
                SayInitialized(session);
                break;
            case Initialized when session.MarkInitializedAnswered():
                StartReads(session, "the session is initialized");
                break;
            case ActorRead when session.Advance(1):
                session.ActorIds = Echoed(session, reply);
                Ask(session, FlagRead, "the flag read", ReadArgs(session, session.ActorIds, false));
                break;
            case FlagRead when session.Advance(2):
                Ask(session, ExtendedRead, "the extended read", ReadArgs(session, session.ActorIds, true));
                break;
            case ExtendedRead when session.Advance(3):
                session.ChainDone();
                break;
        }
    }

    void NextRefresh(AngelSession session, SentRequest sent, MapValue? reply)
    {
        if (sent.Method == ActorRead && reply is not null)
        {
            session.ActorIds = Echoed(session, reply);
            if (Ask(session, FlagRead, "the flag read (refresh)", ReadArgs(session, session.ActorIds, false), true))
                return;
        }
        session.EndRefresh();
    }

    ArrayValue Echoed(AngelSession session, MapValue? reply)
    {
        if (reply is null)
            return new ArrayValue();
        var ids = AngelSession.Find(reply, InstanceIds);
        if (ids is null)
        {
            _log.Write($"Angel: the actor read's reply on session {session.Id} has no {InstanceIds}; the flag read asks for no actors");
            return new ArrayValue();
        }
        if (ids.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue)
        {
            _log.Write($"Angel: finding: the actor read's {InstanceIds} on session {session.Id} is {ids.ValueTypeCase}, not an array; the flag read asks for no actors");
            return new ArrayValue();
        }
        return ids.ArrayValue.Clone();
    }

    MapValue ReadArgs(AngelSession session, ArrayValue actorIds, bool extended)
    {
        var args = new MapValue();
        foreach (var key in FlagHashKeys)
            args.Fields[key] = new Value { ArrayValue = new ArrayValue() };
        if (extended)
            foreach (var key in ExtendedHashKeys)
                args.Fields[key] = new Value { ArrayValue = new ArrayValue() };
        foreach (var key in SubAreaKeys)
            args.Fields[key].ArrayValue.Values.Add(new Value { IntegerValue = SubArea });
        args.Fields[StringNamesKey].ArrayValue.Values.Add(new Value { IntegerValue = Place });
        if (extended)
        {
            args.Fields[ExtendedSubAreaKey].ArrayValue.Values.Add(new Value { IntegerValue = SubArea });
            args.Fields[ExtendedSubAreaKey].ArrayValue.Values.Add(new Value { IntegerValue = Place });
        }
        args.Fields[ActorInstanceIds] = new Value { ArrayValue = actorIds.Clone() };
        AddItems(session, args);
        AddProbe(args, extended);
        return args;
    }

    static void AddProbe(MapValue args, bool extended)
    {
        var boolList = args.Fields[BoolNamesKey].ArrayValue.Values;
        foreach (var hash in HallRecords.Bools.Take(Math.Max(0, BoolCapacity - boolList.Count)))
            boolList.Add(new Value { IntegerValue = hash });
        var numberKeys = extended ? new[] { NumberNamesKey, ExtendedNumberNamesKey } : new[] { NumberNamesKey };
        foreach (var key in numberKeys)
            foreach (var hash in HallRecords.Numbers)
                args.Fields[key].ArrayValue.Values.Add(new Value { IntegerValue = hash });
    }

    void ProbeRecords(AngelSession session, MapValue fields, string from)
    {
        try
        {
            var changes = session.Records.Keep(fields, from);
            if (_recordsProbe)
                foreach (var change in changes)
                    _log.Write($"{change.Line} (session {session.Id})");
        }
        catch (Exception e)
        {
            Finding("records-probe", $"reading the Hall of Fallen Foes probe from {from} failed: {e.GetType().Name}: {e.Message}");
        }
    }

    void AddItems(AngelSession session, MapValue args)
    {
        (IReadOnlyList<uint> Bools, IReadOnlyList<ulong> Keys)? items = null;
        try
        {
            items = ItemFlags?.Invoke();
        }
        catch (Exception e)
        {
            Finding("items-failed", $"listing the map's items for the flag read failed, the read asks none: {e.GetType().Name}: {e.Message}");
        }
        if (items is not { } asked)
        {
            if (!session.ToldNoItems)
                _log.Write($"Angel: the map catalog is not ready; session {session.Id}'s read asks no items, and a later refresh asks them");
            session.ToldNoItems = true;
            return;
        }
        var bools = asked.Bools.Take(BoolCapacity).ToList();
        var keys = asked.Keys.Take(KeyCapacity).ToList();
        if (bools.Count < asked.Bools.Count || keys.Count < asked.Keys.Count)
            Finding("capacity", $"the map holds {asked.Bools.Count} Bool flags and {asked.Keys.Count} keyed flags, past the read's limits of {BoolCapacity} and {KeyCapacity}; the read asks the first {bools.Count} and {keys.Count}");
        var boolList = args.Fields[BoolNamesKey].ArrayValue.Values;
        foreach (var hash in bools)
            boolList.Add(new Value { IntegerValue = hash });
        var keyList = args.Fields[KeyNamesKey].ArrayValue.Values;
        var bytes = new byte[8];
        foreach (var key in keys)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, key);
            keyList.Add(new Value { BytesValue = ByteString.CopyFrom(bytes) });
        }
        session.Asked = (bools, keys);
    }

    void KeepItems(AngelSession session, MapValue fields, bool reply)
    {
        if (!fields.Fields.TryGetValue(Hint, out var hint) || hint.ValueTypeCase != Value.ValueTypeOneofCase.MapValue)
            return;
        var conditions = hint.MapValue;
        var valueKinds = new SortedSet<string>(StringComparer.Ordinal);
        var keyKinds = new SortedSet<string>(StringComparer.Ordinal);
        var bools = Pairs(conditions, BoolNameList, BoolValueList, valueKinds, null)
            .Select(p => (Hash: unchecked((uint)p.Name), p.Set))
            .Where(b => !HallRecords.Has(b.Hash))
            .ToList();
        var keys = Pairs(conditions, KeyNameList, KeyValueList, valueKinds, keyKinds)
            .Select(p => (Key: p.Name, p.Set))
            .ToList();
        session.KeepItems(bools, keys, reply);
        var (askedBools, askedKeys) = session.Asked;
        if (!reply || session.ItemsProbed || askedBools.Count + askedKeys.Count == 0)
            return;
        session.ItemsProbed = true;
        var boolSet = askedBools.ToHashSet();
        var keySet = askedKeys.ToHashSet();
        var heardBools = bools.Where(b => boolSet.Contains(b.Hash)).ToList();
        var heardKeys = keys.Where(k => keySet.Contains(k.Key)).ToList();
        _log.Write($"Angel: the flag read answered {heardBools.Count} of {askedBools.Count} Bool flags ({heardBools.Count(b => b.Set)} set) "
            + $"and {heardKeys.Count} of {askedKeys.Count} keyed flags ({heardKeys.Count(k => k.Set)} set); "
            + $"value kinds {(valueKinds.Count == 0 ? "(none)" : string.Join(", ", valueKinds))}, key kinds {(keyKinds.Count == 0 ? "(none)" : string.Join(", ", keyKinds))}");
    }

    List<(ulong Name, bool Set)> Pairs(MapValue conditions, string namesKey, string valuesKey, SortedSet<string> valueKinds, SortedSet<string>? nameKinds)
    {
        var pairs = new List<(ulong, bool)>();
        if (!conditions.Fields.TryGetValue(namesKey, out var names) || names.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue
            || !conditions.Fields.TryGetValue(valuesKey, out var values) || values.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue)
            return pairs;
        var nameList = names.ArrayValue.Values;
        var valueList = values.ArrayValue.Values;
        if (nameList.Count != valueList.Count)
        {
            Finding($"length-{namesKey}", $"{namesKey} holds {nameList.Count} names but {valuesKey} {valueList.Count} values; that list is skipped");
            return pairs;
        }
        for (var i = 0; i < nameList.Count; i++)
        {
            nameKinds?.Add(nameList[i].ValueTypeCase.ToString());
            valueKinds.Add(valueList[i].ValueTypeCase.ToString());
            ulong? name = nameList[i].ValueTypeCase switch
            {
                Value.ValueTypeOneofCase.IntegerValue => unchecked((ulong)nameList[i].IntegerValue),
                Value.ValueTypeOneofCase.BytesValue when nameList[i].BytesValue.Length == 8 => BinaryPrimitives.ReadUInt64LittleEndian(nameList[i].BytesValue.Span),
                _ => null
            };
            bool? set = valueList[i].ValueTypeCase switch
            {
                Value.ValueTypeOneofCase.BooleanValue => valueList[i].BooleanValue,
                Value.ValueTypeOneofCase.IntegerValue => valueList[i].IntegerValue != 0,
                _ => null
            };
            if (name is { } n && set is { } v)
                pairs.Add((n, v));
        }
        return pairs;
    }

    void StartReads(AngelSession session, string why)
    {
        if (!session.IsOpen || !session.InitializedAnswered || !session.BeginChain())
            return;
        _log.Write($"Angel: session {session.Id}: the reads start ({why})");
        if (!Ask(session, ActorRead, "the actor read", null))
            session.StopReads();
    }

    static Value? PlaceAnswer(MapValue fields)
    {
        Value? answer = null;
        if (fields.Fields.TryGetValue(Hint, out var hint) && hint.ValueTypeCase == Value.ValueTypeOneofCase.MapValue
            && hint.MapValue.Fields.TryGetValue(StringNameList, out var names) && names.ValueTypeCase == Value.ValueTypeOneofCase.ArrayValue
            && hint.MapValue.Fields.TryGetValue(StringValueList, out var values) && values.ValueTypeCase == Value.ValueTypeOneofCase.ArrayValue)
        {
            var list = names.ArrayValue.Values;
            for (var i = 0; i < list.Count && i < values.ArrayValue.Values.Count; i++)
                if (list[i].ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue && unchecked((uint)list[i].IntegerValue) == Place)
                    answer = values.ArrayValue.Values[i];
        }
        return answer;
    }

    void TakePlace(AngelSession session, MapValue fields)
    {
        if (PlaceAnswer(fields) is { ValueTypeCase: Value.ValueTypeOneofCase.IntegerValue } answer)
            session.KeepPlace(PlaceLabel?.Invoke(unchecked((uint)answer.IntegerValue)));
    }

    void ProbePlace(AngelSession session, SentRequest sent, MapValue fields)
    {
        try
        {
            var answer = PlaceAnswer(fields);
            TakePlace(session, fields);
            var text = answer is null ? null : $"{MapSync.Describe(answer)} ({PlaceText(answer)})";
            session.Probe = answer is null ? null : PlaceText(answer);
            if ((text ?? "") != (session.ProbeLogged ?? ""))
            {
                session.ProbeLogged = text;
                _log.Write(text is null ? $"Angel: 0x{Place:x8} is not answered on session {session.Id}" : $"Angel: 0x{Place:x8} reads {text} on session {session.Id}");
            }
            if (sent.Method == FlagRead && !sent.Refresh && answer is not null)
                session.ProbeInFlagRead = true;
            if (sent.Method != ExtendedRead || session.ProbeListsTold)
                return;
            session.ProbeListsTold = true;
            var speKeys = fields.Fields
                .Where(f => f.Key.StartsWith("SPE", StringComparison.Ordinal) && !f.Key.StartsWith("SPEx", StringComparison.Ordinal)
                    && f.Value.ValueTypeCase == Value.ValueTypeOneofCase.ArrayValue
                    && f.Value.ArrayValue.Values.Any(v => v.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue && unchecked((uint)v.IntegerValue) == Place))
                .Select(f => f.Key)
                .ToList();
            var lists = new List<string>();
            if (session.ProbeInFlagRead)
                lists.Add("the flag read's String list");
            if (answer is not null)
                lists.Add("the extended read's String list");
            if (speKeys.Count > 0)
                lists.Add($"the extended read's {string.Join(", ", speKeys)}");
            _log.Write($"Angel: session {session.Id}: 0x{Place:x8} was answered by {(lists.Count == 0 ? "neither the flag read nor the extended read" : string.Join(" and ", lists))}");
        }
        catch (Exception e)
        {
            Finding("probe", $"reading 0x{Place:x8} from a reply failed: {e.GetType().Name}: {e.Message}");
        }
    }

    string PlaceText(Value answer)
    {
        if (answer.ValueTypeCase != Value.ValueTypeOneofCase.IntegerValue)
            return MapSync.Describe(answer);
        var hash = unchecked((uint)answer.IntegerValue);
        return PlaceLabel?.Invoke(hash) ?? $"0x{hash:x8}";
    }

    void SayInitialized(AngelSession session)
    {
        if (session.MarkInitialized())
            Ask(session, Initialized, "Initialized", null);
    }

    bool Ask(AngelSession session, uint method, string name, MapValue? args, bool refresh = false)
    {
        if (session.Request(method, name, args, refresh) is not { } asked)
        {
            _log.Write($"Angel: session {session.Id} closed before {name} could be sent");
            return false;
        }
        if (!refresh || session.Refreshes == 1)
            _log.Write($"Angel: asked {name} #{asked.Request.Id} on session {session.Id}: {MapSync.Describe(asked.Fields)}");
        Tell(new SessionHeard(false, $"session request {name} #{asked.Request.Id}", asked.Fields));
        return true;
    }

    void Finding(string key, string what)
    {
        lock (_findings)
            if (!_findings.Add(key))
                return;
        _log.Write($"Angel: finding: {what}");
    }

    void Tell(SessionHeard heard)
    {
        try
        {
            Heard?.Invoke(heard);
        }
        catch (Exception e)
        {
            _log.Write($"Angel: showing a session message failed: {e.GetType().Name}: {e.Message}");
        }
    }

    void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            _log.Write($"Angel: a session change failed to show: {e.GetType().Name}: {e.Message}");
        }
    }

    static string Counts(AngelSession session)
    {
        var kinds = session.Kinds();
        var described = kinds.Count == 0 ? "nothing classified" : string.Join(", ", kinds.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} {k.Value}"));
        return $"{session.FramesIn} message(s) in ({session.BytesIn} bytes), {session.FramesOut} out ({session.BytesOut} bytes); {session.Refreshes} refresh(es); {described}";
    }

    static string Minutes(TimeSpan span) => span.TotalMinutes < 1
        ? $"{span.TotalSeconds:0} s"
        : $"{span.TotalMinutes:0.#} min";

    static string Headers(Call call) => string.Join("; ", call.Headers
        .OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
        .Select(h => h.Key.Equals("authorization", StringComparison.OrdinalIgnoreCase)
            ? $"{h.Key.ToLowerInvariant()}: ({h.Value.ToString().Length} characters)"
            : $"{h.Key.ToLowerInvariant()}: {h.Value}"));
}
