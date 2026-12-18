using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Google.Protobuf;
using OcarinaNotes.Play;

namespace OcarinaNotes;

public sealed record WorldStatus(bool On, bool Known, DateTime? LastSent, DateTime? LastFetch, string? Problem, bool GateSaved, bool Withdrawing, DateTime? ShareAgainAt)
{
    public bool CanTurnOn => !Withdrawing && ShareAgainAt is null;
}

public sealed class WorldService : IDisposable
{
    static readonly TimeSpan Wake = TimeSpan.FromHours(1);
    static readonly TimeSpan FirstWake = TimeSpan.FromSeconds(30);
    static readonly TimeSpan PushSlack = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ShareWait = TimeSpan.FromHours(24);
    const int MaxBody = 256 * 1024;
    const int DefaultDifficulty = 20;
    const int MinDifficulty = 16;
    const int MaxDifficulty = 28;
    const long MaxFetched = 4 * 1024 * 1024;
    const int MaxFiles = 200;
    static readonly System.Text.RegularExpressions.Regex HallRow = new(@"^(foe|rush):[A-Za-z0-9_]{1,64}$");
    public const uint LeaderboardGate = 0x35dff7c6;

    readonly Logger _log;
    readonly Config _config;
    readonly Func<LibrarySave?> _save;
    readonly Func<bool> _gateSaved;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    readonly SemaphoreSlim _busy = new(1, 1);
    readonly object _lock = new();
    readonly Dictionary<string, string> _etags = new(StringComparer.Ordinal);
    readonly System.Threading.Timer _timer;
    DateTime? _lastSent;
    DateTime? _lastFetch;
    string? _problem;
    string? _logged;
    DateTime _loggedDay;
    DateTime _nextSend = DateTime.MinValue;
    int _failures;
    bool _withdrawing;
    DateTime? _stoppedAt;
    DateTime? _sharedSince;

    public event Action? Changed;

    public WorldService(Logger log, Config config, Func<LibrarySave?> save, Func<bool> gateSaved, WorldCapture capture)
    {
        _log = log;
        _config = config;
        _save = save;
        _gateSaved = gateSaved;
        Capture = capture;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OcarinaNotes", PlayRecord.CompanionVersion.Split('+')[0]));
        LoadState();
        _timer = new System.Threading.Timer(_ => _ = WakeAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public WorldCapture Capture { get; }

    public RunInfo? Run => _save()?.Run;

    public string? SaveId => _save()?.Id;

    public Func<IReadOnlyList<TotalsReading>>? TotalsLog { get; set; }

    public void Begin()
    {
        if (_config.WorldOn && !Status().CanTurnOn)
            _config.GlobalPlayData = false;
        _log.Write($"World: the service is {_config.WorldSubmitAddress}, its published files {_config.WorldPagesAddress}");
        if (_config.WorldOn)
            _ = Task.Run(() =>
            {
                WorldIdentity.Create(_log);
                Capture.Start();
            });
        _timer.Change(FirstWake, Timeout.InfiniteTimeSpan);
    }

    public static DateTime NextPush(DateTime utc) => utc.Date.AddDays(1);

    public void RunChanged()
    {
        if (!_config.WorldOn)
            return;
        lock (_lock)
            _lastFetch = null;
        _ = Task.Run(RunAsync);
    }

    public WorldStatus Status()
    {
        var gate = _gateSaved();
        lock (_lock)
        {
            var again = _stoppedAt is { } stopped && stopped + ShareWait > DateTime.Now ? stopped + ShareWait : (DateTime?)null;
            return new WorldStatus(_config.WorldOn, File.Exists(DataDir.WorldIdentity), _lastSent, _lastFetch, _problem, gate, _withdrawing, again);
        }
    }

    public async Task TurnOnAsync()
    {
        if (!_config.WorldOn)
            return;
        if (!Status().CanTurnOn)
        {
            _config.GlobalPlayData = false;
            Raise();
            return;
        }
        await Task.Run(() =>
        {
            WorldIdentity.Create(_log);
            Capture.Start();
        });
        lock (_lock)
            _sharedSince = DateTime.UtcNow;
        SaveState();
        _log.Write($"World: Global Play Data is on; the first push is at {NextPush(DateTime.UtcNow):yyyy-MM-dd HH:mm} UTC");
        await RunAsync();
    }

    public void StopSharing()
    {
        _config.GlobalPlayData = false;
        Capture.Stop();
        var known = WorldIdentity.Load(_log) is not null;
        try
        {
            Capture.Outbox.Clear();
        }
        catch (Exception e)
        {
            _log.Write($"World: the outbox could not be cleared: {e.Message}");
        }
        lock (_lock)
        {
            _lastSent = null;
            _lastFetch = null;
            _nextSend = DateTime.MinValue;
            _failures = 0;
            _etags.Clear();
            _problem = null;
            _withdrawing = known;
            _stoppedAt = DateTime.Now;
            _sharedSince = null;
        }
        try
        {
            if (Directory.Exists(DataDir.WorldPublished))
                Directory.Delete(DataDir.WorldPublished, true);
        }
        catch (Exception e)
        {
            _log.Write($"World: the fetched files could not be removed: {e.Message}");
        }
        SaveState();
        _log.Write(known ? "World: sharing is off; everything this install sent is being withdrawn" : "World: sharing is off; this install had sent nothing");
        Raise();
        if (known)
            _ = Task.Run(WithdrawSoonAsync);
    }

    public async Task<bool> WithdrawNowAsync()
    {
        if (_config.WorldOn)
            StopSharing();
        await _busy.WaitAsync();
        try
        {
            bool withdrawing;
            lock (_lock)
                withdrawing = _withdrawing;
            if (withdrawing)
                await WithdrawAsync();
            lock (_lock)
                return !_withdrawing;
        }
        catch (Exception e)
        {
            Problem($"the withdrawal failed: {e.GetType().Name}: {e.Message}; it is tried again later");
            return false;
        }
        finally
        {
            _busy.Release();
        }
    }

    async Task WithdrawSoonAsync()
    {
        await _busy.WaitAsync();
        try
        {
            bool withdrawing;
            lock (_lock)
                withdrawing = _withdrawing;
            if (withdrawing)
                await WithdrawAsync();
        }
        catch (Exception e)
        {
            Problem($"the withdrawal failed: {e.GetType().Name}: {e.Message}; it is tried again later");
        }
        finally
        {
            _busy.Release();
        }
    }

    async Task WithdrawAsync()
    {
        if (WorldIdentity.Load(_log) is not { } identity)
        {
            Withdrawn(null);
            return;
        }
        if (Address(_config.WorldSubmitAddress, "the service's address") is not { } submit)
            return;
        var difficulty = await DifficultyAsync();
        var nonce = await Task.Run(() => Work([], difficulty));
        using var request = new HttpRequestMessage(HttpMethod.Post, submit + "/v1/withdraw") { Content = new ByteArrayContent([]) };
        Sign(request, identity, nonce);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Problem($"the service could not be reached ({e.Message}); the withdrawal is tried again later");
            return;
        }
        using (response)
        {
            if (response.StatusCode is not (HttpStatusCode.NoContent or HttpStatusCode.Forbidden))
            {
                Problem($"the withdrawal was refused ({(int)response.StatusCode}); it is tried again later");
                return;
            }
            Withdrawn(response.StatusCode == HttpStatusCode.NoContent ? identity.InstallId : null);
        }
    }

    void Withdrawn(string? installId)
    {
        _log.Write(installId is null ? "World: the service holds nothing from this install" : $"World: everything {installId} sent is withdrawn");
        WorldIdentity.Forget(_log);
        lock (_lock)
        {
            _withdrawing = false;
            _problem = null;
        }
        SaveState();
        Raise();
    }

    async Task WakeAsync()
    {
        try
        {
            await RunAsync();
        }
        finally
        {
            var utc = DateTime.UtcNow;
            var push = NextPush(utc) - utc + PushSlack;
            _timer.Change(push < Wake ? push : Wake, Timeout.InfiniteTimeSpan);
        }
    }

    async Task RunAsync()
    {
        bool withdrawing;
        lock (_lock)
            withdrawing = _withdrawing;
        if (!withdrawing && !_config.WorldOn)
            return;
        if (!await _busy.WaitAsync(0))
            return;
        try
        {
            lock (_lock)
                withdrawing = _withdrawing;
            if (withdrawing)
            {
                await WithdrawAsync();
                return;
            }
            if (!_config.WorldOn)
                return;
            if (WorldIdentity.Load(_log) is not { } identity)
                identity = await Task.Run(() => WorldIdentity.Create(_log));
            DateTime? sent, fetched;
            lock (_lock)
            {
                sent = _lastSent;
                fetched = _lastFetch;
            }
            DateTime next;
            DateTime anchor;
            lock (_lock)
            {
                next = _nextSend;
                _sharedSince ??= DateTime.UtcNow;
                anchor = sent?.ToUniversalTime() ?? _sharedSince.Value;
            }
            SaveState();
            var utc = DateTime.UtcNow;
            if (anchor < utc.Date && utc >= next)
                await SendAsync(identity, Address(_config.WorldSubmitAddress, "the service's address"), await DifficultyAsync());
            if (_config.WorldOn && (fetched is not { } f || f.Date != DateTime.Now.Date))
                await FetchAsync();
        }
        catch (Exception e)
        {
            Problem($"{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            _busy.Release();
        }
    }

    async Task<int> DifficultyAsync()
    {
        if (Pages() is not { } pages)
            return DefaultDifficulty;
        try
        {
            using var response = await _http.GetAsync(pages + "/v1/config.json", HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode || await LimitedAsync(response) is not { } bytes)
                return DefaultDifficulty;
            var difficulty = JsonNode.Parse(bytes)?["difficulty"]?.GetValue<int>() ?? DefaultDifficulty;
            return Math.Clamp(difficulty, MinDifficulty, MaxDifficulty);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return DefaultDifficulty;
        }
    }

    string? Address(string configured, string what)
    {
        var text = configured.Trim().TrimEnd('/');
        if (text.Length == 0)
        {
            Problem($"{what} is not set");
            return null;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            Problem($"{what} must be an https address");
            return null;
        }
        return text;
    }

    static async Task<byte[]?> LimitedAsync(HttpResponseMessage response)
    {
        if (response.Content.Headers.ContentLength is > MaxFetched)
            return null;
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > MaxFetched)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    void Refused(HttpStatusCode code)
    {
        DateTime next;
        lock (_lock)
        {
            if (code is HttpStatusCode.TooManyRequests or HttpStatusCode.InsufficientStorage)
            {
                _failures = 0;
                next = NextPush(DateTime.UtcNow);
            }
            else
            {
                _failures++;
                next = DateTime.UtcNow.AddHours(Math.Min(24, 1 << Math.Min(5, _failures - 1)));
            }
            _nextSend = next;
        }
        SaveState();
    }

    async Task SendAsync(WorldIdentity identity, string? submit, int difficulty)
    {
        if (_save() is not { Run: { } run } save)
            return;
        var pending = Capture.Outbox.Pending();
        if (pending.Empty)
            return;
        if (submit is null)
        {
            Problem("the service's address is not known");
            return;
        }
        var name = _config.GlobalPlayDataName.Trim();
        var port = _config.Selected.Name;
        var offset = 0;
        while (offset < pending.Ids.Count)
        {
            var (part, body) = Part(identity, save.Id, save.PlayId, port, name, run, pending, offset);
            if (part.Empty)
            {
                Problem("one piece of evidence is larger than the service accepts and stays in the outbox");
                return;
            }
            var nonce = await Task.Run(() => Work(body, difficulty));
            using var request = new HttpRequestMessage(HttpMethod.Post, submit + "/v1/submit") { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
            Sign(request, identity, nonce);
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                Refused(HttpStatusCode.ServiceUnavailable);
                Problem($"the service could not be reached ({e.Message}); the outbox is kept and sent later");
                return;
            }
            using (response)
                if (response.StatusCode != HttpStatusCode.NoContent)
                {
                    Refused(response.StatusCode);
                    Problem(response.StatusCode switch
                    {
                        HttpStatusCode.TooManyRequests => "the service's daily budget is spent; the outbox is kept and sent tomorrow",
                        HttpStatusCode.InsufficientStorage => "the service is full and accepts nothing new for now; the outbox is kept and offered again tomorrow",
                        _ => $"the send was refused ({(int)response.StatusCode}); the outbox is kept and sent later"
                    });
                    return;
                }
            Capture.Outbox.Sent(part);
            offset += part.Ids.Count;
            lock (_lock)
            {
                _lastSent = DateTime.Now;
                _nextSend = DateTime.MinValue;
                _failures = 0;
                _problem = null;
                _logged = null;
            }
            _log.Write($"World: a send is accepted, {part.Snapshots.Count} snapshot(s) and {part.Hall.Count} piece(s) of Hall evidence in {body.Length} bytes");
        }
        SaveState();
        Raise();
    }

    static (WorldPending Part, byte[] Body) Part(WorldIdentity identity, string saveId, uint? playId, string port, string name, RunInfo run, WorldPending pending, int offset)
    {
        var ids = new List<long>();
        var snapshots = new List<Snapshot>();
        var hall = new List<HallEvidence>();
        var body = Array.Empty<byte>();
        var snapshotCount = pending.Snapshots.Count;
        for (var i = offset; i < pending.Ids.Count; i++)
        {
            if (i < snapshotCount)
                snapshots.Add(pending.Snapshots[i]);
            else
                hall.Add(pending.Hall[i - snapshotCount]);
            var trial = PlayRecord.Build(identity, saveId, playId, port, name, run, new WorldPending([.. ids, pending.Ids[i]], snapshots, hall), DateTime.Now).ToByteArray();
            if (trial.Length > MaxBody)
            {
                if (i < snapshotCount)
                    snapshots.RemoveAt(snapshots.Count - 1);
                else
                    hall.RemoveAt(hall.Count - 1);
                break;
            }
            ids.Add(pending.Ids[i]);
            body = trial;
        }
        return (new WorldPending(ids, snapshots, hall), body);
    }

    async Task FetchAsync()
    {
        if (Pages() is not { } pages)
            return;
        var (index, indexChanged) = await GetAsync(pages, "v1/index.json");
        if (index is null)
            return;
        var files = new List<string>();
        try
        {
            var node = JsonNode.Parse(await File.ReadAllTextAsync(index))!.AsObject();
            foreach (var p in node["heroes"]?.AsArray() ?? [])
                if (p?.GetValue<int>() is >= 0 and <= 100 and var percent)
                    files.Add($"v1/heroes/{percent.ToString(CultureInfo.InvariantCulture)}.json");
            foreach (var row in node["hall"]?.AsArray() ?? [])
                if (row?.GetValue<string>() is { } text && HallRow.IsMatch(text))
                    files.Add($"v1/hall/{text.Replace(':', '-')}.json");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            Problem("the published index could not be read");
            return;
        }
        if (files.Count > MaxFiles)
            files = files.Take(MaxFiles).ToList();
        var optional = new List<string> { "v1/milestones.json", "v1/profiles.json" };
        var changed = indexChanged ? 1 : 0;
        var failed = 0;
        foreach (var file in files.Concat(optional))
        {
            var (got, fresh) = await GetAsync(pages, file, optional.Contains(file));
            if (got is null)
                failed += optional.Contains(file) ? 0 : 1;
            else if (fresh)
                changed++;
        }
        files.AddRange(optional);
        lock (_lock)
            _lastFetch = DateTime.Now;
        _log.Write($"World: the published files are fetched, {changed} of {files.Count + 1} changed{(failed > 0 ? $", {failed} could not be fetched" : "")}");
        SaveState();
        Raise();
    }

    async Task<(string? Local, bool Fresh)> GetAsync(string pages, string file, bool optional = false)
    {
        var local = Path.Combine(DataDir.WorldPublished, file.Replace('/', Path.DirectorySeparatorChar));
        using var request = new HttpRequestMessage(HttpMethod.Get, pages + "/" + file);
        string? etag;
        lock (_lock)
            etag = _etags.GetValueOrDefault(file);
        if (etag is not null && File.Exists(local))
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.NotModified)
            return (local, false);
        if (optional && response.StatusCode == HttpStatusCode.NotFound)
        {
            try
            {
                if (File.Exists(local))
                    File.Delete(local);
            }
            catch (IOException)
            {
            }
            lock (_lock)
                _etags.Remove(file);
            return (null, false);
        }
        if (!response.IsSuccessStatusCode)
        {
            Problem($"{file} could not be fetched ({(int)response.StatusCode})");
            return (null, false);
        }
        if (await LimitedAsync(response) is not { } bytes)
        {
            Problem($"{file} is larger than a published file can be, and is not kept");
            return (null, false);
        }
        await AtomicFile.WriteAsync(local, bytes);
        if (response.Headers.ETag?.ToString() is { } tag)
            lock (_lock)
                _etags[file] = tag;
        return (local, true);
    }

    string? Pages() => Address(_config.WorldPagesAddress, "the service's published address");

    static void Sign(HttpRequestMessage request, WorldIdentity identity, long nonce)
    {
        request.Headers.Add("X-Install", identity.InstallId);
        request.Headers.Add("X-Key", identity.KeyText);
        request.Headers.Add("X-Work", nonce.ToString(CultureInfo.InvariantCulture));
    }

    public static long Work(byte[] body, int difficulty)
    {
        using var start = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        start.AppendData(body);
        Span<byte> digest = stackalloc byte[32];
        Span<byte> text = stackalloc byte[20];
        for (long nonce = 0; ; nonce++)
        {
            using var attempt = start.Clone();
            nonce.TryFormat(text, out var written, default, CultureInfo.InvariantCulture);
            attempt.AppendData(text[..written]);
            attempt.GetHashAndReset(digest);
            if (Zeros(digest) >= difficulty)
                return nonce;
        }
    }

    static int Zeros(ReadOnlySpan<byte> digest)
    {
        var zeros = 0;
        foreach (var b in digest)
        {
            if (b == 0)
            {
                zeros += 8;
                continue;
            }
            return zeros + BitOperations.LeadingZeroCount((uint)b) - 24;
        }
        return zeros;
    }

    void Problem(string text)
    {
        var log = false;
        lock (_lock)
        {
            _problem = text;
            if (_logged != text || _loggedDay != DateTime.Now.Date)
            {
                _logged = text;
                _loggedDay = DateTime.Now.Date;
                log = true;
            }
        }
        if (log)
            _log.Write($"World: {text}");
        Raise();
    }

    void LoadState()
    {
        try
        {
            if (!File.Exists(DataDir.WorldState))
                return;
            var node = JsonNode.Parse(File.ReadAllText(DataDir.WorldState))!.AsObject();
            _lastSent = Time(node["last_sent"]);
            _lastFetch = Time(node["last_fetch"]);
            _nextSend = Time(node["next_send"])?.ToUniversalTime() ?? DateTime.MinValue;
            _failures = node["failures"]?.GetValue<int>() ?? 0;
            _withdrawing = node["withdrawing"]?.GetValue<bool>() ?? false;
            _stoppedAt = Time(node["stopped_at"]);
            _sharedSince = Time(node["shared_since"])?.ToUniversalTime();
            foreach (var (file, tag) in node["etags"]?.AsObject() ?? [])
                _etags[file] = tag!.GetValue<string>();
        }
        catch (Exception e)
        {
            _log.Write($"World: {DataDir.WorldState} could not be read: {e.Message}");
        }
    }

    static DateTime? Time(JsonNode? node) =>
        node?.GetValue<string>() is { } text ? DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime() : null;

    void SaveState()
    {
        JsonObject record;
        lock (_lock)
        {
            var etags = new JsonObject();
            foreach (var (file, tag) in _etags.OrderBy(e => e.Key, StringComparer.Ordinal))
                etags[file] = tag;
            record = new JsonObject
            {
                ["last_sent"] = _lastSent?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["last_fetch"] = _lastFetch?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["next_send"] = _nextSend > DateTime.MinValue ? DateTime.SpecifyKind(_nextSend, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture) : null,
                ["failures"] = _failures,
                ["withdrawing"] = _withdrawing,
                ["stopped_at"] = _stoppedAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["shared_since"] = _sharedSince is { } since ? DateTime.SpecifyKind(since, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture) : null,
                ["etags"] = etags
            };
        }
        try
        {
            AtomicFile.WriteUnique(DataDir.WorldState, record.ToJsonString());
        }
        catch (Exception e)
        {
            _log.Write($"World: the send and fetch state could not be kept: {e.Message}");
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
            _log.Write($"World: showing the state failed: {e.GetType().Name}: {e.Message}");
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _http.Dispose();
        Capture.Dispose();
    }
}
