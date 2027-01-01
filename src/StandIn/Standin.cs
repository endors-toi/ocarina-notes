using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Logging;

namespace OcarinaNotes;

public sealed record CallSummary(string Path, DateTime At);

public sealed class Standin
{
    static readonly TimeSpan Idle = TimeSpan.FromSeconds(2);
    static readonly TimeSpan Recent = TimeSpan.FromSeconds(30);
    static readonly TimeSpan BootWindow = TimeSpan.FromSeconds(30);
    static readonly TimeSpan OffGrace = TimeSpan.FromSeconds(5);
    const string TokenPath = "/nn.npln.auth.v1.Auth/IssuePrearrangedUserToken";
    const string ValidatePath = "/nn.npln.auth.v1.Auth/ValidateToken";
    const string SendMessagePath = "/nn.npln.messaging.v1.Messaging/SendMessage";
    const string RecvMessagePath = "/nn.npln.messaging.v1.Messaging/RecvMessage";
    const string Paired = "Ocarina Notes is paired with another game";
    static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    readonly Config _config;
    readonly Logger _log;
    readonly Dispatch _dispatch;
    readonly HttpDispatch _http = new();
    readonly object _captureLock = new();
    readonly CaptureFile _calls = new("session");
    readonly ConcurrentDictionary<CaptureFile, bool> _tapes = new();
    readonly ConcurrentDictionary<string, bool> _names = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, bool> _connections = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, bool> _strangers = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, int> _peers = new(StringComparer.Ordinal);
    readonly object _ownerLock = new();
    readonly Func<bool> _gameRunning;
    int _owner;
    int _ownerStreams;
    WebApplication? _app;
    EventWaitHandle? _listening;
    int _open;
    long _accepted;
    long _recorded;
    long _lastCallTicks;
    long _streamsOpened;
    volatile bool _stopping;

    public event Action? Changed;

    public Standin(Config config, Logger log, Func<bool> gameRunning, LiveSave live, GameData data, SaveTrail trail, DateTime? begun)
    {
        _config = config;
        _log = log;
        _gameRunning = gameRunning;
        Setting = GameSetting.Load(log, DataDir.Setting);
        _dispatch = new Dispatch(log);
        var auth = new AuthService(log);
        auth.Register(_dispatch);
        Uploads = new Uploads(log);
        Documents = new DocumentStore(log);
        Documents.Changed += changed => TodaysRecord.OwnSongs(changed, Uploads);
        Uploads.Completed += _ => TodaysRecord.OwnSongs(Documents.List(), Uploads);
        TodaysRecord.OwnSongs(Documents.List(), Uploads);
        var services = new NplnServices(log, auth, Uploads, Documents);
        services.MessagesOpened += stream => MessagesOpened(stream.Connection);
        services.MessagesClosed += stream => MessagesClosed(stream.Connection);
        services.Register(_dispatch, _http);
        Angel = new AngelService(log, auth, config.RecordsProbe);
        Angel.Register(_dispatch);
        History = new DailyHistory(log);
        Angel.HistoryHeard += (fields, at) =>
        {
            History.Take(fields, at);
        };
        var kept = new KeptState(log, DataDir.State);
        Map = new MapSync(log, services, Angel, kept, new CurrentGame(log, Angel, live, data, kept, trail, begun, DataDir.ProgressLog, DataDir.RecordsLog));
        Gossip = new GossipQuests(log, config, services, Map, Documents, new GamePhoto(log, config.StandinPort), DataDir.Gossip);
        Figures = new Figures(log, config, Map, Gossip, Documents, DataDir.Amiibo);
        Services = services;
        PlayTime = new PlayClock(log, Map, DataDir.PlayTime, DataDir.Sessions);
        PlayTime.Start();
        _calls.Rolled += (old, now) => _log.Write($"Stand-in: calls are now recorded in {Path.GetFileName(now)} ({Path.GetFileName(old)} reached {CaptureFile.RollText})");
    }

    public MapSync Map { get; }
    public GossipQuests Gossip { get; }
    public Figures Figures { get; }
    public NplnServices Services { get; }
    public PlayClock PlayTime { get; }
    public DailyHistory History { get; }
    public AngelService Angel { get; }
    public Uploads Uploads { get; }
    public DocumentStore Documents { get; }
    public GameSetting Setting { get; }

    public long Recorded => Interlocked.Read(ref _recorded);
    public long Accepted => Interlocked.Read(ref _accepted);
    public CallSummary? LastCall { get; private set; }
    public string? Failure { get; private set; }
    public string? CapturePath => _calls.Current;

    public IReadOnlyList<string> OpenCaptures =>
        _tapes.Keys.Select(t => t.Current).Prepend(_calls.Current).OfType<string>().ToList();

    public bool Connected =>
        Volatile.Read(ref _open) > 0
        || DateTime.UtcNow - new DateTime(Interlocked.Read(ref _lastCallTicks), DateTimeKind.Utc) < Recent;

    public async Task StartAsync()
    {
        try
        {
            CertificateAuthority.Ensure(_log);
            var ca = CertificateAuthority.Load();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = DataDir.Root });
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(new LogBridge(_log));
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.AspNetCore.Server.Kestrel", LogLevel.Information);
            builder.Logging.AddFilter("Microsoft.AspNetCore.Server.Kestrel.Https", LogLevel.Debug);
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.AddServerHeader = false;
                kestrel.Listen(IPAddress.Loopback, _config.StandinPort, listen =>
                {
                    listen.Protocols = HttpProtocols.Http1AndHttp2;
                    listen.Use(next => async connection =>
                    {
                        Interlocked.Increment(ref _open);
                        _connections[connection.ConnectionId] = true;
                        var pid = LoopbackPeer.Pid(connection.RemoteEndPoint, _config.StandinPort);
                        _peers[connection.ConnectionId] = pid;
                        var stranger = Following.Stranger(pid, _config);
                        _strangers[connection.ConnectionId] = stranger is not null;
                        _log.Write($"Stand-in: connection {connection.ConnectionId} opened from {connection.RemoteEndPoint} (process {pid}{(stranger is null ? "" : $", {stranger}, which is not the port followed: it is refused")})");
                        Changed?.Invoke();
                        try
                        {
                            await next(connection);
                        }
                        finally
                        {
                            Interlocked.Decrement(ref _open);
                            _connections.TryRemove(connection.ConnectionId, out _);
                            _peers.TryRemove(connection.ConnectionId, out _);
                            _strangers.TryRemove(connection.ConnectionId, out _);
                            _log.Write($"Stand-in: connection {connection.ConnectionId} closed");
                            Changed?.Invoke();
                        }
                    });
                    listen.UseHttps(new HttpsConnectionAdapterOptions
                    {
                        ServerCertificateSelector = (_, name) =>
                        {
                            var key = name ?? "";
                            if (_names.TryAdd(key, true))
                                _log.Write($"Stand-in: TLS for SNI {(name is null ? "(none)" : name)}");
                            return ca.For(name);
                        }
                    });
                });
            });
            _app = builder.Build();
            _app.Run(HandleAsync);
            await _app.StartAsync();
            _log.Write($"Stand-in listening on 127.0.0.1:{_config.StandinPort} (TLS, HTTP/2 for gRPC and HTTP/1.1 by ALPN)");
            Signal();
        }
        catch (Exception e)
        {
            Failure = e.Message;
            _log.Write($"Stand-in failed to start: {e.Message}");
        }
        Changed?.Invoke();
    }

    public void Stop()
    {
        _stopping = true;
        Map.Quit();
        Angel.End("the companion is quitting");
        PlayTime.Stop();
        Map.Kept.Stop();
        Map.Game.Stop();
        _listening?.Dispose();
        _listening = null;
        var app = _app;
        if (app is null)
            return;
        try
        {
            Task.Run(() => app.StopAsync()).Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception e) when (e is AggregateException or ObjectDisposedException)
        {
        }
    }

    void Signal()
    {
        var name = $@"Local\OcarinaNotes.Standin.{_config.StandinPort}";
        try
        {
            _listening = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        }
        catch (Exception e)
        {
            _log.Write($"Stand-in: could not signal that it listens ({name}): {e.Message}");
        }
    }

    async Task HandleAsync(HttpContext context)
    {
        if (context.Request.Protocol == "HTTP/1.1")
        {
            await HandleHttpAsync(context);
            return;
        }
        var accepted = Interlocked.Increment(ref _accepted);
        var time = DateTime.Now;
        var path = context.Request.Path.Value ?? "";
        var claimed = path == RecvMessagePath && Claim(context.Connection.Id);
        var foreign = !claimed && Foreign(context.Connection.Id);
        try
        {
            if (!foreign && _dispatch.FindDuplex(path) is { } duplex)
            {
                await HandleDuplexAsync(context, path, duplex, time);
                return;
            }
            var method = foreign ? null : _dispatch.Find(path);
            var (bytes, end) = await ReadRequestAsync(context, method is null);
            var frames = Framing.Split(bytes, out var consumed);
            Reply reply;
            if (end == "reset")
                reply = new Reply();
            else if (foreign)
                reply = Reply.TrailersOnly(context, 14, Paired);
            else if (method is null)
                reply = Reply.TrailersOnly(context, 14, Reply.Listening);
            else
                reply = await method.AnswerAsync(context, new Call(path, context.Request.Headers, context.Connection.Id), frames);
            Record(context, time, bytes, frames, consumed, end, reply, accepted);
        }
        finally
        {
            if (claimed)
                Release();
        }
    }

    int Peer(string connection) => _peers.TryGetValue(connection, out var pid) ? pid : 0;

    bool Claim(string connection)
    {
        var pid = Peer(connection);
        if (pid == 0 || Stranger(connection))
            return false;
        lock (_ownerLock)
        {
            if (_owner != 0 && _owner != pid)
                return false;
            if (_owner == 0)
                _log.Write($"Stand-in: paired with the game in process {pid}");
            _owner = pid;
            _ownerStreams++;
            return true;
        }
    }

    void Release()
    {
        lock (_ownerLock)
        {
            if (--_ownerStreams > 0)
                return;
            _log.Write($"Stand-in: the game in process {_owner} closed its message stream; the next game to open one is paired");
            _owner = 0;
        }
    }

    bool Stranger(string connection) => _strangers.TryGetValue(connection, out var stranger) && stranger;

    bool Foreign(string connection)
    {
        if (Stranger(connection))
            return true;
        var pid = Peer(connection);
        lock (_ownerLock)
            return pid != 0 && _owner != 0 && _owner != pid;
    }

    async Task HandleDuplexAsync(HttpContext context, string path, IDuplexMethod method, DateTime time)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = null;
        if (context.Features.Get<IHttpMinRequestBodyDataRateFeature>() is { } rate)
            rate.MinDataRate = null;
        var file = SessionFile(path);
        try
        {
            using var tape = new FrameTape(file, _log);
            _log.Write($"Stand-in: duplex call {path} on {context.Connection.Id} opened; frames go to {(tape.Path is null ? "(no file)" : Path.GetFileName(tape.Path))}");
            Changed?.Invoke();
            var reply = await method.AnswerAsync(context, new Call(path, context.Request.Headers, context.Connection.Id), tape);
            RecordDuplex(context, time, tape, reply);
        }
        finally
        {
            if (file is not null)
                _tapes.TryRemove(file, out _);
        }
    }

    CaptureFile? SessionFile(string call)
    {
        var file = new CaptureFile("angel");
        try
        {
            file.Open();
        }
        catch (Exception e)
        {
            file.Dispose();
            _log.Write($"Stand-in: could not open a session file: {e.Message}");
            return null;
        }
        file.Rolled += (_, now) => _log.Write($"Stand-in: frames of duplex call {call} continue in {Path.GetFileName(now)}");
        _tapes[file] = true;
        return file;
    }

    void RecordDuplex(HttpContext context, DateTime time, FrameTape tape, Reply reply)
    {
        var tls = context.Features.Get<ITlsHandshakeFeature>();
        var record = new
        {
            time = time.ToString("O"),
            ended = DateTime.Now.ToString("O"),
            connection = context.Connection.Id,
            sni = tls?.HostName,
            alpn = context.Request.Protocol,
            authority = context.Request.Host.Value,
            method = context.Request.Method,
            scheme = context.Request.Scheme,
            path = context.Request.Path.Value + context.Request.QueryString.Value,
            headers = Headers(context.Request.Headers),
            messages = Array.Empty<object>(),
            sessionFile = tape.Path is null ? null : Path.GetFileName(tape.Path),
            sessionFiles = tape.Paths.Select(Path.GetFileName).ToArray(),
            framesIn = tape.In,
            bytesIn = tape.InBytes,
            framesOut = tape.Out,
            bytesOut = tape.OutBytes,
            bodyBytes = tape.InBytes,
            end = tape.End,
            answer = new
            {
                status = reply.Status,
                message = reply.Message,
                headers = reply.Headers,
                messages = Array.Empty<object>(),
                outcome = reply.Outcome
            }
        };
        if (Append(record, record.path ?? "", time) is not { } recorded)
            return;
        var answered = reply.Status is { } status ? $"grpc-status {status}" : "no answer";
        _log.Write($"Stand-in: duplex call {record.path} on {record.connection} ({tape.In} message(s) in, {tape.InBytes} bytes, {tape.End}); {answered}, {tape.Out} message(s) sent, {tape.OutBytes} bytes, {reply.Outcome}; frames in {record.sessionFile ?? "(no file)"}{(record.sessionFiles.Length > 1 ? $" ({record.sessionFiles.Length} files)" : "")}; recorded {recorded} of {Accepted} accepted");
        Changed?.Invoke();
    }

    async Task HandleHttpAsync(HttpContext context)
    {
        var accepted = Interlocked.Increment(ref _accepted);
        var time = DateTime.Now;
        var path = context.Request.Path.Value ?? "";
        var (bytes, end) = await ReadRequestAsync(context, false);
        HttpReply reply;
        if (end == "reset")
            reply = HttpReply.Reset();
        else if (Foreign(context.Connection.Id))
        {
            reply = new HttpReply(503);
            await reply.WriteAsync(context);
        }
        else
        {
            var handler = _http.Find(path);
            if (handler is null)
                reply = new HttpReply(404) { Finding = $"no HTTP/1.1 handler for {context.Request.Method} {path}" };
            else
            {
                try
                {
                    reply = handler(new HttpCall(context.Request.Method, path, context.Request.Headers, bytes));
                }
                catch (Exception e)
                {
                    reply = new HttpReply(500) { Finding = $"handler for {context.Request.Method} {path} failed: {e.GetType().Name}: {e.Message}" };
                }
            }
            if (reply.Finding is not null)
                _log.Write($"Stand-in: finding on HTTP/1.1 {context.Request.Method} {path}: {reply.Finding}");
            await reply.WriteAsync(context);
        }
        RecordHttp(context, time, bytes, end, reply, accepted);
    }

    static async Task<(byte[] bytes, string end)> ReadRequestAsync(HttpContext context, bool idleEnds)
    {
        var body = new MemoryStream();
        var reader = context.Request.BodyReader;
        string end;
        try
        {
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                if (idleEnds)
                    idle.CancelAfter(Idle);
                System.IO.Pipelines.ReadResult read;
                try
                {
                    read = await reader.ReadAsync(idle.Token);
                }
                catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
                {
                    end = "idle timeout";
                    break;
                }
                foreach (var segment in read.Buffer)
                    body.Write(segment.Span);
                reader.AdvanceTo(read.Buffer.End);
                if (read.IsCompleted)
                {
                    end = "end of stream";
                    break;
                }
            }
        }
        catch (Exception)
        {
            end = "reset";
        }
        if (context.RequestAborted.IsCancellationRequested)
            end = "reset";
        return (body.ToArray(), end);
    }

    void Record(HttpContext context, DateTime time, byte[] bytes, List<Frame> frames, int consumed, string end, Reply reply, long accepted)
    {
        var headers = Headers(context.Request.Headers);
        var tls = context.Features.Get<ITlsHandshakeFeature>();
        var record = new
        {
            time = time.ToString("O"),
            ended = DateTime.Now.ToString("O"),
            connection = context.Connection.Id,
            sni = tls?.HostName,
            alpn = context.Request.Protocol,
            authority = context.Request.Host.Value,
            method = context.Request.Method,
            scheme = context.Request.Scheme,
            path = context.Request.Path.Value + context.Request.QueryString.Value,
            headers,
            messages = frames.Select(Describe).ToList(),
            trailing = consumed < bytes.Length ? Convert.ToBase64String(bytes, consumed, bytes.Length - consumed) : null,
            bodyBytes = bytes.Length,
            end,
            answer = new
            {
                status = reply.Status,
                message = reply.Message,
                headers = reply.Headers,
                messages = reply.Messages.Select(Describe).ToList(),
                outcome = reply.Outcome
            }
        };
        if (Append(record, record.path ?? "", time) is not { } recorded)
            return;
        var answered = reply.Status is { } status ? $"grpc-status {status}" : "no answer";
        if (reply.Status != 0 || record.path != SendMessagePath)
            _log.Write($"Stand-in: call {record.path} on {record.connection} ({frames.Count} message(s), {bytes.Length} bytes, {end}); {answered}, {reply.Messages.Count} message(s) sent, {reply.Outcome}; recorded {recorded} of {accepted} accepted");
        Changed?.Invoke();
        if (reply.Status == 0 && record.path == ValidatePath)
            Setting.Learn(SettingState.On, "ValidateToken answered", CapturePath);
        else if (reply.Status == 0 && record.path == TokenPath)
            WatchBoot();
    }

    void MessagesOpened(string connection)
    {
        Interlocked.Increment(ref _streamsOpened);
        Setting.Learn(SettingState.On, "RecvMessage stream opened", CapturePath);
    }

    void MessagesClosed(string connection)
    {
        if (_stopping)
            return;
        var opened = Interlocked.Read(ref _streamsOpened);
        After(OffGrace, () =>
        {
            if (_connections.ContainsKey(connection) && Interlocked.Read(ref _streamsOpened) == opened)
                Setting.Learn(SettingState.Off, "RecvMessage stream reset with its connection left open", CapturePath);
        });
    }

    void WatchBoot()
    {
        var opened = Interlocked.Read(ref _streamsOpened);
        After(BootWindow, () =>
        {
            if (Interlocked.Read(ref _streamsOpened) == opened && _gameRunning())
                Setting.Learn(SettingState.Off, $"token answered and no RecvMessage stream within {BootWindow.TotalSeconds:0} s", CapturePath);
        });
    }

    void After(TimeSpan delay, Action action) => _ = Task.Run(async () =>
    {
        await Task.Delay(delay);
        if (_stopping)
            return;
        try
        {
            action();
        }
        catch (Exception e)
        {
            _log.Write($"Stand-in: setting check failed: {e.Message}");
        }
    });

    void RecordHttp(HttpContext context, DateTime time, byte[] bytes, string end, HttpReply reply, long accepted)
    {
        var tls = context.Features.Get<ITlsHandshakeFeature>();
        var alpn = context.Features.Get<ITlsApplicationProtocolFeature>()?.ApplicationProtocol;
        var record = new
        {
            time = time.ToString("O"),
            ended = DateTime.Now.ToString("O"),
            connection = context.Connection.Id,
            protocol = context.Request.Protocol,
            sni = tls?.HostName,
            alpn = alpn is { Length: > 0 } negotiated ? Encoding.ASCII.GetString(negotiated.Span) : null,
            authority = context.Request.Host.Value,
            method = context.Request.Method,
            scheme = context.Request.Scheme,
            path = context.Request.Path.Value + context.Request.QueryString.Value,
            headers = Headers(context.Request.Headers),
            bodyBytes = bytes.Length,
            kept = reply.Kept,
            finding = reply.Finding,
            end,
            answer = new
            {
                status = reply.Status,
                headers = reply.Headers,
                bodyBytes = reply.Body.Length,
                outcome = reply.Outcome
            }
        };
        if (Append(record, record.path ?? "", time) is not { } recorded)
            return;
        var answered = reply.Status is { } status ? $"status {status}" : "no answer";
        _log.Write($"Stand-in: HTTP/1.1 {record.method} {record.path} on {record.connection} ({bytes.Length} bytes, {end}); {answered}, {reply.Outcome}; recorded {recorded} of {accepted} accepted");
        Changed?.Invoke();
    }

    static SortedDictionary<string, string[]> Headers(IHeaderDictionary source)
    {
        var headers = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var header in source)
            headers[header.Key.ToLowerInvariant()] = header.Value.Select(v => v ?? "").ToArray();
        return headers;
    }

    long? Append(object record, string path, DateTime time)
    {
        var line = JsonSerializer.Serialize(record, Options);
        long recorded;
        try
        {
            lock (_captureLock)
            {
                _calls.Write(line);
                recorded = Interlocked.Increment(ref _recorded);
            }
        }
        catch (Exception e)
        {
            _log.Write($"Stand-in: could not record {path}: {e.Message}");
            return null;
        }
        LastCall = new CallSummary(path, time);
        Interlocked.Exchange(ref _lastCallTicks, DateTime.UtcNow.Ticks);
        return recorded;
    }

    static object Describe(Frame frame) => new
    {
        compressed = frame.Compressed,
        length = frame.Length,
        data = Convert.ToBase64String(frame.Data)
    };

    sealed class LogBridge : ILoggerProvider
    {
        readonly Logger _log;

        public LogBridge(Logger log) => _log = log;

        public ILogger CreateLogger(string categoryName) => new Bridge(_log, categoryName);

        public void Dispose()
        {
        }

        sealed class Bridge : ILogger
        {
            readonly Logger _log;
            readonly string _category;

            public Bridge(Logger log, string category)
            {
                _log = log;
                _category = category[(category.LastIndexOf('.') + 1)..];
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = formatter(state, exception);
                if (exception is not null)
                    text += $" ({exception.GetType().Name}: {exception.Message})";
                _log.Write($"Kestrel {_category} {logLevel}: {text}");
            }
        }
    }
}
