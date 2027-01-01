using System.Collections.Concurrent;
using System.Threading.Channels;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using OcarinaNotes.Npln.Appconfig;
using OcarinaNotes.Npln.Common;
using OcarinaNotes.Npln.Leaderboard;
using OcarinaNotes.Npln.Messaging;
using OcarinaNotes.Npln.Ugcstore;

namespace OcarinaNotes;

public sealed record GameMessage(DateTime Time, string Type, MapValue Fields, bool NeedAck);

public sealed class MessageStream
{
    readonly Channel<RecvMessageResponse> _queue = Channel.CreateUnbounded<RecvMessageResponse>(new UnboundedChannelOptions { SingleReader = true });

    public MessageStream(long id, string connection, Identity identity, string authority)
    {
        Id = id;
        Connection = connection;
        Identity = identity;
        Authority = authority;
    }

    public long Id { get; }
    public string Connection { get; }
    public Identity Identity { get; }
    public string Authority { get; }

    internal ChannelReader<RecvMessageResponse> Reader => _queue.Reader;

    internal bool Enqueue(RecvMessageResponse message) => _queue.Writer.TryWrite(message);

    internal void Complete() => _queue.Writer.TryComplete();
}

public sealed class NplnServices
{
    const string Messaging = "/nn.npln.messaging.v1.Messaging/";
    const string Appconfig = "/nn.npln.appconfig.v1.Appconfig/";
    const string Ugcstore = "/nn.npln.ugcstore.v1.Ugcstore/";
    const string Leaderboard = "/nn.npln.leaderboard.v1.LeaderboardService/";
    const string CurrentTenant = "tenants/current";
    const string CurrentUser = "tenants/current/users/current";
    const string DocumentsPrefix = "tenants/current/documents/";
    const string UploadPath = "/upload/";
    const string NameField = "__name__";
    const string WholeDocument = "*";
    const string Concierge = "/profiles/concierge";
    const string AccountSettings = "user_settings/";
    const string TitleSelected = "has_ever_selected_title";
    const string ZeldaNotesTitle = "2";
    const string NumberingList = "virtualAmiiboNumberingIdList";
    static readonly HashSet<string> HeardConfigs = new(StringComparer.Ordinal) { NumberingList };
    const string TrackedList = "List";
    const string GameSettingsPath = "games/2/user_settings/";
    const string VirtualAmiibo = "virtual_amiibo";
    const string Pandemonium = "pandemonium";
    static readonly HashSet<string> GameMessageTypes = new(StringComparer.Ordinal)
    {
        "chat_operation_result",
        "map_sync_start_ack",
        "map_sync_player_info",
        "update_save_data_flags",
        "gossip_research_stone_action"
    };
    static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(30);
    static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
    static readonly TimeSpan AckDelay = TimeSpan.FromMilliseconds(200);
    static readonly TimeSpan RollUpEvery = TimeSpan.FromMinutes(1);
    const string PlayerInfo = "map_sync_player_info";
    static readonly string[] PlaceKeys = { "stage_id", "zone_id", "state_id", "is_indoor", "is_child", "game_session_id", "research_actor_exists" };

    readonly Logger _log;
    readonly AuthService _auth;
    readonly Uploads _uploads;
    readonly DocumentStore _store;
    readonly ConcurrentDictionary<string, Timestamp> _documentsServed = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, bool> _sendersHeard = new(StringComparer.Ordinal);
    readonly object _playerInfoLock = new();
    string? _playerPlace;
    long _playerInfoQuiet;
    long _playerInfoAcked;
    DateTime _rollUpDue = DateTime.MinValue;
    readonly object _streamsLock = new();
    readonly List<MessageStream> _streams = new();
    long _streamIds;

    public event Action<MessageStream>? MessagesOpened;
    public event Action<MessageStream>? MessagesClosed;
    public event Action<GameMessage>? GameMessageReceived;
    public event Action<int, bool>? FigureRead;
    public event Action<int, MapValue>? FigureCommitted;
    public event Action<DateTime>? GameSettingsServed;
    public event Action<DateTime, ByteString>? ScoreRegistered;

    public Func<bool> LeaderboardOn { get; set; } = () => false;

    public NplnServices(Logger log, AuthService auth, Uploads uploads, DocumentStore store)
    {
        _log = log;
        _auth = auth;
        _uploads = uploads;
        _store = store;
    }

    public void Register(Dispatch dispatch, HttpDispatch http)
    {
        dispatch.Unary<IssueUploadUriRequest, IssueUploadUriResponse>(Ugcstore + "IssueUploadUri", IssueUploadUri);
        http.Prefix(UploadPath, call => _uploads.Handle(call));
        dispatch.Stream<RecvMessageRequest, RecvMessageResponse>(Messaging + "RecvMessage", RecvMessageAsync);
        dispatch.Unary<SendMessageRequest, SendMessageResponse>(Messaging + "SendMessage", SendMessage);
        dispatch.Unary<SendAckRequest, SendAckResponse>(Messaging + "SendAck", SendAck);
        dispatch.Unary<FindApplicationConfigRequest, FindApplicationConfigResponse>(Appconfig + "FindApplicationConfig", FindApplicationConfig);
        dispatch.Unary<GetDocumentRequest, Document>(Ugcstore + "GetDocument", GetDocument);
        dispatch.Stream<RunQueryRequest, RunQueryResponse>(Ugcstore + "RunQuery", RunQueryAsync);
        dispatch.Unary<CommitDocumentsRequest, CommitDocumentsResponse>(Ugcstore + "CommitDocuments", CommitDocuments);
        dispatch.Stream<BulkGetDocumentsRequest, BulkGetDocumentsResponse>(Ugcstore + "BulkGetDocuments", BulkGetDocumentsAsync);
        dispatch.Unary<RegisterScoreRequest, Score>(Leaderboard + "RegisterScore", RegisterScore);
    }

    Score RegisterScore(Call call, RegisterScoreRequest request)
    {
        _auth.Authorize(call);
        if (!LeaderboardOn())
            throw new Refusal($"Global Play Data is off for this game, so the game's score is refused: {Describe(request)}");
        if (request.Field1 is not { } score)
            throw new Refusal($"no score: {Describe(request)}");
        _log.Write($"Stand-in: the game registers a score, {score.Field3} on {(score.Field1.Length > 0 ? score.Field1 : "an unnamed board")}");
        try
        {
            ScoreRegistered?.Invoke(DateTime.Now, request.ToByteString());
        }
        catch (Exception e)
        {
            _log.Write($"Stand-in: keeping the game's score failed: {e.GetType().Name}: {e.Message}");
        }
        return score;
    }

    async Task RecvMessageAsync(Call call, RecvMessageRequest request, Func<RecvMessageResponse, Task> send, CancellationToken aborted)
    {
        var identity = _auth.Authorize(call);
        if (request.User != CurrentUser && request.User != identity.Name)
            throw new Refusal($"user is neither {CurrentUser} nor {identity.Name}: {Describe(request)}");
        var keepAlive = new RecvMessageResponse { KeepAlive = new KeepAlive { IdleTimeout = Duration.FromTimeSpan(IdleTimeout) } };
        await send(keepAlive);
        var authority = new Microsoft.AspNetCore.Http.HostString(call.Header("Host") ?? "").Host;
        var stream = new MessageStream(Interlocked.Increment(ref _streamIds), call.Connection, identity, authority);
        lock (_streamsLock)
            _streams.Add(stream);
        try
        {
            MessagesOpened?.Invoke(stream);
            while (true)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(aborted);
                wait.CancelAfter(KeepAliveInterval);
                RecvMessageResponse next;
                try
                {
                    next = await stream.Reader.ReadAsync(wait.Token);
                }
                catch (OperationCanceledException) when (!aborted.IsCancellationRequested)
                {
                    next = keepAlive;
                }
                await send(next);
            }
        }
        finally
        {
            lock (_streamsLock)
                _streams.Remove(stream);
            stream.Complete();
            MessagesClosed?.Invoke(stream);
        }
    }

    public MessageStream? Newest
    {
        get
        {
            lock (_streamsLock)
                return _streams.Count > 0 ? _streams[^1] : null;
        }
    }

    public MessageStream? Push(string type, MapValue fields)
    {
        var stream = Enqueue(type, s => new RecvMessageResponse
        {
            Message = new RecvMessage
            {
                MessageBody = new MessageBody
                {
                    MessageRequestId = Guid.NewGuid().ToString(),
                    NeedAck = false,
                    Fields = fields.Clone(),
                    MessageType = type
                },
                SenderUser = s.Identity.Name + Concierge,
                MessageResumeToken = Guid.NewGuid().ToString("N"),
                SendTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow)
            }
        });
        if (stream is not null)
            _log.Write($"Stand-in: pushed {type} on message stream {stream.Id}: {MapSync.Describe(fields)}");
        return stream;
    }

    void AckLater(string type, string requestId, string receiver)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(AckDelay);
            var what = $"the ack for {type} {requestId}";
            var stream = Enqueue(what, s => new RecvMessageResponse
            {
                Ack = new RecvAck
                {
                    Ack = new AckBody { MessageRequestId = requestId, SenderUser = s.Identity.Name },
                    ReceiverUser = receiver,
                    AckResumeToken = Guid.NewGuid().ToString("N"),
                    AckSendTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow)
                }
            });
            if (stream is null)
                return;
            if (type == PlayerInfo)
                Interlocked.Increment(ref _playerInfoAcked);
            else
                _log.Write($"Stand-in: delivered {what} from {receiver} on message stream {stream.Id}");
        });
    }

    bool Repeated(string type, MapValue fields)
    {
        if (type != PlayerInfo)
            return false;
        var place = string.Join(", ", PlaceKeys.Select(k => fields.Fields.TryGetValue(k, out var v) ? $"{k}={MapSync.Describe(v)}" : $"{k}=?"));
        string? rollUp = null;
        bool repeated;
        lock (_playerInfoLock)
        {
            repeated = place == _playerPlace;
            _playerPlace = place;
            if (repeated)
                _playerInfoQuiet++;
            var now = DateTime.UtcNow;
            if (now >= _rollUpDue)
            {
                var acked = Interlocked.Exchange(ref _playerInfoAcked, 0);
                if (_playerInfoQuiet > 0 || acked > 0)
                    rollUp = $"Stand-in: {_playerInfoQuiet} more {PlayerInfo} in the last minute with Link's place unchanged, {acked} acknowledged ({place})";
                _playerInfoQuiet = 0;
                _rollUpDue = now + RollUpEvery;
            }
        }
        if (rollUp is not null)
            _log.Write(rollUp);
        return repeated;
    }

    MessageStream? Enqueue(string what, Func<MessageStream, RecvMessageResponse> build)
    {
        MessageStream? stream;
        lock (_streamsLock)
            stream = _streams.Count > 0 ? _streams[^1] : null;
        if (stream is null)
        {
            _log.Write($"Stand-in: no message stream is open, so {what} was not sent");
            return null;
        }
        if (!stream.Enqueue(build(stream)))
        {
            _log.Write($"Stand-in: message stream {stream.Id} closed before {what} could be sent");
            return null;
        }
        return stream;
    }

    SendMessageResponse SendMessage(Call call, SendMessageRequest request)
    {
        var identity = _auth.Authorize(call);
        if (request.User != CurrentUser && request.User != identity.Name)
            throw new Refusal($"user is neither {CurrentUser} nor {identity.Name}: {Describe(request)}");
        if (request.ReceiverUsers.Count != 1 || !request.ReceiverUsers[0].EndsWith(Concierge, StringComparison.Ordinal))
            throw new Refusal($"receivers are not exactly one name ending in {Concierge}: {Describe(request)}");
        var body = request.MessageBody ?? throw new Refusal($"no message body: {Describe(request)}");
        if (!GameMessageTypes.Contains(body.MessageType))
            throw new Refusal($"message type {body.MessageType} is not one the game's code was read sending: {Describe(request)}");
        var sender = $"user {request.User}, receiver {request.ReceiverUsers[0]}";
        if (_sendersHeard.TryAdd(sender, true))
            _log.Write($"Stand-in: SendMessage heard from {sender}");
        var fields = body.Fields ?? new MapValue();
        if (!Repeated(body.MessageType, fields))
            _log.Write($"Stand-in: the game sent {body.MessageType} {body.MessageRequestId}{(body.NeedAck ? " (asking for an ack)" : "")}: {MapSync.Describe(fields)}");
        if (body.NeedAck && body.MessageRequestId.Length > 0)
            AckLater(body.MessageType, body.MessageRequestId, request.ReceiverUsers[0]);
        else if (body.NeedAck)
            _log.Write($"Stand-in: finding on SendMessage: {body.MessageType} asks for an ack but carries no message_request_id");
        try
        {
            GameMessageReceived?.Invoke(new GameMessage(DateTime.Now, body.MessageType, fields, body.NeedAck));
        }
        catch (Exception e)
        {
            _log.Write($"Stand-in: handling {body.MessageType} failed: {e.GetType().Name}: {e.Message}");
        }
        return new SendMessageResponse();
    }

    SendAckResponse SendAck(Call call, SendAckRequest request)
    {
        var identity = _auth.Authorize(call);
        if (request.User != CurrentUser && request.User != identity.Name)
            throw new Refusal($"user is neither {CurrentUser} nor {identity.Name}: {Describe(request)}");
        _log.Write($"Stand-in: the game acknowledged: {Describe(request)}");
        return new SendAckResponse();
    }

    FindApplicationConfigResponse FindApplicationConfig(Call call, FindApplicationConfigRequest request)
    {
        var identity = _auth.Authorize(call);
        if (request.Field1 != CurrentTenant && request.Field1 != identity.Tenant)
            throw new Refusal($"field 1 is neither {CurrentTenant} nor {identity.Tenant}: {Describe(request)}");
        if (request.Field2.Length == 0)
            throw new Refusal($"field 2 (the configuration's name) is empty: {Describe(request)}");
        if (!HeardConfigs.Contains(request.Field2))
            throw new Refusal($"application config {request.Field2} has not been heard, so it is left unfound: {Describe(request)}");
        var list = new ArrayValue();
        foreach (var model in FigureTable.Tracked.Order())
            list.Values.Add(new Npln.Common.Value { IntegerValue = model });
        var record = new FindApplicationConfigResponse_1 { Field3 = new MapValue() };
        record.Field3.Fields[TrackedList] = new Npln.Common.Value { ArrayValue = list };
        _log.Write($"Stand-in: application config {request.Field2} answered with the {list.Values.Count} figures ZELDA NOTES tracks");
        return new FindApplicationConfigResponse { Field1 = record };
    }

    Document GetDocument(Call call, GetDocumentRequest request)
    {
        var identity = _auth.Authorize(call);
        CheckDocumentName("name", request.Name, identity, request);
        if (FigureRecord.Model(request.Name) is { } model)
        {
            var kept = _store.Get(request.Name);
            FigureRead?.Invoke(model, kept is not null);
            return kept?.Document ?? throw new Absent($"{request.Name} has never been written");
        }
        return Read(request.Name, identity);
    }

    async Task BulkGetDocumentsAsync(Call call, BulkGetDocumentsRequest request, Func<BulkGetDocumentsResponse, Task> send, CancellationToken aborted)
    {
        var identity = _auth.Authorize(call);
        if (request.Field1 != CurrentTenant && request.Field1 != identity.Tenant)
            throw new Refusal($"field 1 is neither {CurrentTenant} nor {identity.Tenant}: {Describe(request)}");
        if (request.Names.Count == 0)
            throw new Refusal($"no names: {Describe(request)}");
        foreach (var name in request.Names)
            CheckDocumentName("name", name, identity, request);
        if (request.RuleContext is { } context && context.Fields.Count != 0)
            throw new Refusal($"a rule context: {Describe(request)}");
        var readTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
        var answers = new List<string>();
        foreach (var name in request.Names)
        {
            var response = new BulkGetDocumentsResponse { ReadTime = readTime };
            if (name == GameSettingsName(identity))
                response.Found = GameSettings(name).Document;
            else if (_store.Get(name) is { } kept)
                response.Found = kept.Document;
            else
                response.Missing = name;
            answers.Add($"{name} {(response.ResultCase == BulkGetDocumentsResponse.ResultOneofCase.Found ? "found" : "missing")}");
            await send(response);
        }
        _log.Write($"Stand-in: bulk read answered: {string.Join("; ", answers)}");
    }

    static string GameSettingsName(Identity identity) => DocumentsPrefix + GameSettingsPath + identity.User;

    StoredDocument GameSettings(string name)
    {
        var leaderboard = LeaderboardOn();
        var amiibo = false;
        var pandemonium = (bool?)null;
        _store.Commit(batch =>
        {
            var existing = batch.Get(name);
            var fields = existing?.Document.Fields?.Fields;
            var hasAmiibo = fields?.ContainsKey(VirtualAmiibo) == true;
            var hasPandemonium = fields?.ContainsKey(Pandemonium) == true;
            if (hasAmiibo && hasPandemonium == leaderboard)
                return;
            var now = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
            var stored = existing ?? new StoredDocument(new Document { Name = name, Fields = new MapValue(), CreateTime = _documentsServed.TryGetValue(name, out var served) ? served : now });
            var kept = stored.Document.Fields ??= new MapValue();
            if (!hasAmiibo)
            {
                kept.Fields[VirtualAmiibo] = new Npln.Common.Value { MapValue = Activated() };
                amiibo = true;
            }
            if (leaderboard && !hasPandemonium)
            {
                kept.Fields[Pandemonium] = new Npln.Common.Value { MapValue = Activated() };
                pandemonium = true;
            }
            else if (!leaderboard && hasPandemonium)
            {
                kept.Fields.Remove(Pandemonium);
                pandemonium = false;
            }
            stored.Document.UpdateTime = now;
            batch.Put(stored);
        });
        if (amiibo)
            _log.Write($"Stand-in: speaking for the app, {name} is kept with {VirtualAmiibo} {{is_activated: true}}, which lets ZELDA NOTES write the game's amiibo scans");
        if (pandemonium == true)
            _log.Write($"Stand-in: speaking for the app, {name} is kept with {Pandemonium} {{is_activated: true}}, which opens the game's leaderboard while Global Play Data is on");
        else if (pandemonium == false)
            _log.Write($"Stand-in: speaking for the app, {Pandemonium} is taken out of {name}, since Global Play Data is off");
        try
        {
            GameSettingsServed?.Invoke(DateTime.Now);
        }
        catch (Exception e)
        {
            _log.Write($"Stand-in: noting the settings read failed: {e.GetType().Name}: {e.Message}");
        }
        return _store.Get(name)!;
    }

    static MapValue Activated()
    {
        var activated = new MapValue();
        activated.Fields["is_activated"] = new Npln.Common.Value { BooleanValue = true };
        return activated;
    }

    Document Read(string name, Identity identity)
    {
        if (name == GameSettingsName(identity))
            return GameSettings(name).Document;
        if (_store.Get(name) is { } kept)
            return kept.Document;
        if (name == DocumentsPrefix + AccountSettings + identity.User)
            return AppSettings(name).Document;
        var created = _documentsServed.GetOrAdd(name, _ => Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow));
        return new Document
        {
            Name = name,
            Fields = new MapValue(),
            CreateTime = created,
            UpdateTime = created
        };
    }

    StoredDocument AppSettings(string name)
    {
        var now = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
        var selected = new MapValue();
        selected.Fields[ZeldaNotesTitle] = new Npln.Common.Value { BooleanValue = true };
        var document = new Document { Name = name, Fields = new MapValue(), CreateTime = now, UpdateTime = now };
        document.Fields.Fields[TitleSelected] = new Npln.Common.Value { MapValue = selected };
        var written = false;
        _store.Commit(batch =>
        {
            if (batch.Get(name) is not null)
                return;
            batch.Put(new StoredDocument(document));
            written = true;
        });
        if (written)
            _log.Write($"Stand-in: speaking for the app, {name} is kept with {TitleSelected} {{{ZeldaNotesTitle}: true}}, which opens the rupee transfer");
        return _store.Get(name) ?? new StoredDocument(document);
    }

    async Task RunQueryAsync(Call call, RunQueryRequest request, Func<RunQueryResponse, Task> send, CancellationToken aborted)
    {
        var identity = _auth.Authorize(call);
        CheckDocumentName("parent", request.Parent, identity, request);
        if (request.QueryTypeCase != RunQueryRequest.QueryTypeOneofCase.StructuredQuery)
            throw new Refusal($"no structured query: {Describe(request)}");
        var query = request.StructuredQuery;
        var namesOnly = query.Select is not null;
        if (query.Select is { } projection && (projection.Fields.Count != 1 || projection.Fields[0].FieldPath != NameField))
            throw new Refusal($"a projection other than {NameField} alone: {Describe(request)}");
        if (query.From.Count != 1 || query.From[0].AllDescendants || query.From[0].CollectionId.Length == 0)
            throw new Refusal($"not one direct collection: {Describe(request)}");
        if (query.Where is not null || query.OrderBy.Count != 0 || query.Offset != 0 || query.StartAt is not null || query.EndAt is not null)
            throw new Refusal($"a filter, order, offset or cursor: {Describe(request)}");
        if (request.RuleContext is { } context && context.Fields.Count != 0)
            throw new Refusal($"a rule context: {Describe(request)}");
        var readTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
        var found = _store.Children(request.Parent, query.From[0].CollectionId);
        if (query.Limit is { } limit)
            found = found.Take(Math.Max(0, limit)).ToList();
        if (found.Count == 0)
        {
            await send(new RunQueryResponse { ReadTime = readTime });
            return;
        }
        foreach (var kept in found)
        {
            var document = kept.Document;
            if (namesOnly)
                document = new Document { Name = document.Name, Fields = new MapValue(), CreateTime = document.CreateTime, UpdateTime = document.UpdateTime };
            await send(new RunQueryResponse { Document = document, ReadTime = readTime });
        }
    }

    CommitDocumentsResponse CommitDocuments(Call call, CommitDocumentsRequest request)
    {
        var identity = _auth.Authorize(call);
        if (request.Tenant != CurrentTenant && request.Tenant != identity.Tenant)
            throw new Refusal($"tenant is neither {CurrentTenant} nor {identity.Tenant}: {Describe(request)}");
        if (request.RuleContext is { } context && context.Fields.Count != 0)
            throw new Refusal($"a rule context: {Describe(request)}");
        if (request.WriteOperations.Count == 0)
            throw new Refusal($"no write operations: {Describe(request)}");
        var commitTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
        var response = new CommitDocumentsResponse { CommitTime = commitTime };
        var written = new List<string>();
        var deposits = new List<Deposit>();
        var figures = new List<(int Model, MapValue Fields)>();
        var deleted = new List<string>();
        _store.Commit(batch =>
        {
            foreach (var operation in request.WriteOperations)
            {
                switch (operation.OperationTypeCase)
                {
                    case WriteOperation.OperationTypeOneofCase.UpdateDocument:
                        written.Add(Update(batch, operation.UpdateDocument, identity, commitTime, request, deposits, figures));
                        break;
                    case WriteOperation.OperationTypeOneofCase.DeleteDocument:
                        written.Add(Delete(batch, operation.DeleteDocument, identity, commitTime, request));
                        deleted.Add(operation.DeleteDocument.Name);
                        response.WriteResults.Add(new WriteResult());
                        continue;
                    case WriteOperation.OperationTypeOneofCase.ImportAttachment:
                        written.Add(Import(batch, operation.ImportAttachment, identity, request));
                        break;
                    case WriteOperation.OperationTypeOneofCase.UnsetAttachment:
                        written.Add(Unset(batch, operation.UnsetAttachment, identity, request));
                        break;
                    default:
                        throw new Refusal($"write operation {operation.OperationTypeCase} has not been heard: {Describe(request)}");
                }
                response.WriteResults.Add(new WriteResult { UpdateTime = commitTime });
            }
        });
        foreach (var name in deleted)
            _documentsServed.TryRemove(name, out _);
        _log.Write($"Stand-in: committed {written.Count} write(s): {string.Join("; ", written)}");
        foreach (var deposit in deposits)
        {
            _log.Write($"Stand-in: Link deposited {deposit.Amount} rupees with {Wallet.Holder}; the balance is {deposit.Balance}");
            Deposits.Record(deposit, _log);
        }
        foreach (var (model, fields) in figures)
            FigureCommitted?.Invoke(model, fields);
        return response;
    }

    static long Balance(StoredDocument? document) =>
        document?.Document.Fields?.Fields is { } fields && fields.TryGetValue("balance", out var value)
            && value.ValueTypeCase == Npln.Common.Value.ValueTypeOneofCase.IntegerValue
            ? value.IntegerValue
            : 0;

    string Update(DocumentBatch batch, UpdateDocumentRequest update, Identity identity, Timestamp commitTime, IMessage request, List<Deposit> deposits, List<(int Model, MapValue Fields)> figures)
    {
        var incoming = update.Document ?? throw new Refusal($"an update without a document: {Describe(request)}");
        CheckDocumentName("document name", incoming.Name, identity, request);
        if (incoming.CreateTime is not null || incoming.UpdateTime is not null)
            throw new Refusal($"an update that sets the document's times: {Describe(request)}");
        var fields = incoming.Fields ?? new MapValue();
        var existing = batch.Get(incoming.Name);
        var served = _documentsServed.TryGetValue(incoming.Name, out var servedTime) ? servedTime : null;
        CheckPrecondition(update.CurrentDocument, incoming.Name, existing?.Document.UpdateTime ?? served, request);
        var before = Balance(existing);
        var paths = update.UpdateMask?.Paths;
        var stored = existing ?? new StoredDocument(new Document { Name = incoming.Name, Fields = new MapValue(), CreateTime = served ?? commitTime });
        var target = stored.Document.Fields ??= new MapValue();
        if (paths is null || paths.Count == 1 && paths[0] == WholeDocument)
        {
            target.Fields.Clear();
            target.Fields.Add(fields.Fields);
        }
        else
        {
            var named = paths.Select(p => FieldName(p, request)).ToHashSet(StringComparer.Ordinal);
            if (paths.Count == 0 || named.Count != paths.Count)
                throw new Refusal($"an empty or repeated mask: {Describe(request)}");
            var outside = fields.Fields.Keys.FirstOrDefault(k => !named.Contains(k));
            if (outside is not null)
                throw new Refusal($"field {outside} is outside the mask: {Describe(request)}");
            foreach (var name in named)
            {
                if (fields.Fields.TryGetValue(name, out var value))
                    target.Fields[name] = value.Clone();
                else
                    target.Fields.Remove(name);
            }
        }
        stored.Document.UpdateTime = commitTime;
        if (FigureRecord.Model(incoming.Name) is { } model)
            figures.Add((model, target.Clone()));
        if (Wallet.IsWallet(incoming.Name))
        {
            var after = Balance(stored);
            if (after > before)
                deposits.Add(new Deposit(commitTime.ToDateTime().ToLocalTime(), after - before, after));
        }
        batch.Put(stored);
        return $"{incoming.Name} ({string.Join(", ", target.Fields.Keys)})";
    }

    string Delete(DocumentBatch batch, DeleteDocumentRequest delete, Identity identity, Timestamp commitTime, IMessage request)
    {
        CheckDocumentName("document name", delete.Name, identity, request);
        var existing = batch.Get(delete.Name);
        var served = _documentsServed.TryGetValue(delete.Name, out var servedTime) ? servedTime : null;
        CheckPrecondition(delete.CurrentDocument, delete.Name, existing?.Document.UpdateTime ?? served, request);
        if (existing is null)
            return $"{delete.Name} deleted (it was never kept)";
        existing.Deleted = commitTime;
        batch.Put(existing);
        return $"{delete.Name} deleted{(existing.Upload is null ? "" : ", its picture kept in the record")}";
    }

    static void CheckPrecondition(Precondition? condition, string name, Timestamp? currentTime, IMessage request)
    {
        switch (condition?.ConditionTypeCase)
        {
            case null:
                break;
            case Precondition.ConditionTypeOneofCase.UpdateTime:
                if (currentTime is null || !currentTime.Equals(condition.UpdateTime))
                    throw new Refusal($"{name}: precondition update_time {condition.UpdateTime} but the document's is {currentTime?.ToString() ?? "unknown"}");
                break;
            case Precondition.ConditionTypeOneofCase.Exists when !condition.Exists:
                if (currentTime is not null)
                    throw new Refusal($"{name}: precondition exists false but the document exists (update_time {currentTime})");
                break;
            case Precondition.ConditionTypeOneofCase.Exists:
                if (currentTime is null)
                    throw new Refusal($"{name}: precondition exists true but the document does not exist");
                break;
            default:
                throw new Refusal($"a precondition that has not been heard: {Describe(request)}");
        }
    }

    string Import(DocumentBatch batch, ImportAttachmentRequest import, Identity identity, IMessage request)
    {
        CheckDocumentName("attachment parent", import.Parent, identity, request);
        var document = batch.Get(import.Parent) ?? throw new Refusal($"attachment for {import.Parent}, which does not exist: {Describe(request)}");
        if (!Uri.TryCreate(import.Uri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.AbsolutePath.StartsWith(UploadPath, StringComparison.Ordinal) || uri.Query.Length != 0)
            throw new Refusal($"attachment URI {import.Uri} is not an upload address the stand-in issues: {Describe(request)}");
        var id = uri.AbsolutePath[UploadPath.Length..];
        var upload = _uploads.Find(id) ?? throw new Refusal($"attachment URI {import.Uri} names no completed upload: {Describe(request)}");
        document.Upload = upload.Id;
        document.MimeType = import.MimeType;
        batch.Put(document);
        return $"{import.Parent} attachment {upload.Id}";
    }

    string Unset(DocumentBatch batch, UnsetAttachmentRequest unset, Identity identity, IMessage request)
    {
        CheckDocumentName("attachment parent", unset.Parent, identity, request);
        if (unset.Force)
            throw new Refusal($"an attachment unset with force, which has not been heard: {Describe(request)}");
        var document = batch.Get(unset.Parent) ?? throw new Refusal($"unsetting the attachment of {unset.Parent}, which does not exist: {Describe(request)}");
        if (document.Upload is not null)
            throw new Refusal($"unsetting attachment {document.Upload} of {unset.Parent}, which stays kept: {Describe(request)}");
        return $"{unset.Parent} attachment unset (it had none)";
    }

    static string FieldName(string path, IMessage request)
    {
        if (path.Length >= 2 && path[0] == '`' && path[^1] == '`' && path.IndexOf('`', 1) == path.Length - 1)
            return path[1..^1];
        if (path.Length > 0 && (char.IsLetter(path[0]) || path[0] == '_') && path.All(c => char.IsLetterOrDigit(c) || c == '_'))
            return path;
        throw new Refusal($"field path {path} is not a single top-level field: {Describe(request)}");
    }

    IssueUploadUriResponse IssueUploadUri(Call call, IssueUploadUriRequest request)
    {
        var identity = _auth.Authorize(call);
        if (request.Tenant != CurrentTenant && request.Tenant != identity.Tenant)
            throw new Refusal($"tenant is neither {CurrentTenant} nor {identity.Tenant}: {Describe(request)}");
        var host = new Microsoft.AspNetCore.Http.HostString(call.Header("Host") ?? "").Host;
        if (string.IsNullOrEmpty(host))
            throw new Refusal($"the call names no authority to upload to: {Describe(request)}");
        var id = _uploads.Issue();
        var uri = $"https://{host}{UploadPath}{id}";
        _log.Write($"Stand-in: upload {id} issued (resumable {request.Resumable}) at {uri}");
        return new IssueUploadUriResponse { Uri = uri };
    }

    static void CheckDocumentName(string field, string name, Identity identity, IMessage request)
    {
        if (!name.StartsWith(DocumentsPrefix, StringComparison.Ordinal))
            throw new Refusal($"{field} is not under {DocumentsPrefix}: {Describe(request)}");
        var userSegment = name.IndexOf("/users/", StringComparison.Ordinal);
        if (userSegment >= 0)
        {
            var user = name[(userSegment + "/users/".Length)..];
            var end = user.IndexOf('/');
            if ((end < 0 ? user : user[..end]) != identity.User)
                throw new Refusal($"{field} names a user other than the token's {identity.User}: {Describe(request)}");
        }
    }

    static string Describe(IMessage message) => JsonFormatter.Default.Format(message);
}
