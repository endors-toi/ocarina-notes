using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace OcarinaNotes;

public sealed record Release(Version Version, string Tag, DateTime Published, string Page, string Notes);

public sealed record UpdateState(string? Result, Release? Offer, IReadOnlyList<Release> Newer, bool Ready, bool Manual)
{
    public static readonly UpdateState None = new(null, null, Array.Empty<Release>(), false, false);
}

public sealed class Updater : IDisposable
{
    public const string ReleasesPage = "https://github.com/endors-toi/ocarina-notes/releases";
    public const string UpdatedFlag = "--updated";
    const string Api = "https://api.github.com/repos/endors-toi/ocarina-notes/";
    const string Asset = "OcarinaNotes.exe";
    const string DigestPrefix = "sha256:";
    static readonly TimeSpan First = TimeSpan.FromMinutes(1);
    static readonly TimeSpan Every = TimeSpan.FromHours(6);

    public static string? Channel { get; } = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "UpdateChannel")?.Value is { Length: > 0 } channel ? channel : null;

    public static Version Current { get; } = Plain(Assembly.GetEntryAssembly()?.GetName().Version);

    public static string CurrentText => Current.ToString(3);

    static string Exe => Environment.ProcessPath!;

    static string Next => Exe + ".new";

    static string Old => Exe + ".old";

    readonly Config _config;
    readonly Logger _log;
    readonly HttpClient _api;
    readonly HttpClient _download;
    readonly System.Threading.Timer _timer;
    readonly SemaphoreSlim _checking = new(1, 1);
    string? _ignoredFeed;
    string? _ready;

    public UpdateState State { get; private set; } = UpdateState.None;

    public event Action? Changed;

    public Updater(Config config, Logger log)
    {
        _config = config;
        _log = log;
        _api = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _download = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        foreach (var client in new[] { _api, _download })
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"OcarinaNotes/{CurrentText}");
        _timer = new System.Threading.Timer(_ => _ = Scheduled(), null, Timeout.Infinite, Timeout.Infinite);
    }

    static Version Plain(Version? version) => version is null ? new Version(0, 0, 0) : new Version(version.Major, version.Minor, Math.Max(0, version.Build));

    public void Begin()
    {
        if (Channel is null)
        {
            _log.Write("Updates: this copy was built from source, so it never checks for updates");
            return;
        }
        _timer.Change(First, Every);
    }

    async Task Scheduled()
    {
        if (_config.CheckForUpdates)
            await Check();
    }

    public Task CheckNow() => Channel is null ? Task.CompletedTask : Check();

    string Base()
    {
        var feed = _config.UpdateFeed;
        if (string.IsNullOrWhiteSpace(feed))
            return Api;
        if (Uri.TryCreate(feed, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1"
            && !uri.IsDefaultPort && uri.PathAndQuery == "/" && feed.EndsWith('/'))
            return feed;
        if (_ignoredFeed != feed)
        {
            _ignoredFeed = feed;
            _log.Write($"Updates: UpdateFeed {feed} is not of the form http://127.0.0.1:<port>/ and is ignored");
        }
        return Api;
    }

    async Task Check()
    {
        if (!await _checking.WaitAsync(0))
            return;
        try
        {
            var at = DateTime.Now;
            List<Release> newer;
            (string Url, string Digest)? asset;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Base() + "releases?per_page=30");
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                using var response = await _api.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
                (newer, asset) = Parse(await response.Content.ReadAsStringAsync());
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
            {
                _log.Write($"Updates: could not check: {e.Message}");
                Publish(State with { Result = $"Couldn't reach GitHub · {When.Time(at)}" });
                return;
            }
            if (newer.Count == 0)
            {
                _log.Write($"Updates: checked, {CurrentText} is the newest release");
                Publish(new UpdateState($"Up to date · checked {When.Time(at)}", null, newer, false, false));
                return;
            }
            var candidate = newer[0];
            if (asset is not { } found)
            {
                _log.Write($"Updates: {candidate.Tag} has no {Asset} carrying a sha256 digest, so nothing is offered");
                Publish(new UpdateState($"Up to date · checked {When.Time(at)}", null, Array.Empty<Release>(), false, false));
                return;
            }
            if (!Installation.Writable(Path.GetDirectoryName(Exe)!))
            {
                _log.Write($"Updates: {candidate.Tag} is out, and this folder can't be written, so it is offered as a download from GitHub");
                Publish(new UpdateState($"{candidate.Tag} is out", candidate, newer, false, true));
                return;
            }
            var digest = found.Digest[DigestPrefix.Length..];
            if (!Matches(Next, digest))
            {
                try
                {
                    await Download(found.Url);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
                {
                    TryDelete(Next);
                    _log.Write($"Updates: could not download {candidate.Tag}: {e.Message}");
                    Publish(State with { Result = $"Couldn't reach GitHub · {When.Time(at)}" });
                    return;
                }
                if (!Matches(Next, digest))
                {
                    TryDelete(Next);
                    _log.Write($"Updates: the download of {candidate.Tag} does not match its sha256 digest, so it was deleted and nothing is offered");
                    Publish(new UpdateState($"The download of {candidate.Tag} didn't verify · {When.Time(at)}", null, Array.Empty<Release>(), false, false));
                    return;
                }
                _log.Write($"Updates: downloaded {candidate.Tag} and verified it against its digest");
            }
            else
                _log.Write($"Updates: {candidate.Tag} is already downloaded and verified");
            _ready = digest;
            Publish(new UpdateState($"{candidate.Tag} is ready", candidate, newer, true, false));
        }
        finally
        {
            _checking.Release();
        }
    }

    static (List<Release> Newer, (string Url, string Digest)? Asset) Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var found = new List<(Release Release, (string, string)? Asset)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (Bool(item, "draft") || Bool(item, "prerelease"))
                continue;
            if (Text(item, "tag_name") is not { } tag || Tagged(tag) is not { } version || version <= Current)
                continue;
            var published = Text(item, "published_at") is { } when && DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : DateTime.MinValue;
            (string, string)? asset = null;
            if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                    if (Text(a, "name") == Asset && Text(a, "browser_download_url") is { } url
                        && Text(a, "digest") is { } digest && digest.StartsWith(DigestPrefix, StringComparison.Ordinal) && digest.Length == DigestPrefix.Length + 64)
                        asset = (url, digest.ToLowerInvariant());
            found.Add((new Release(version, tag, published, Text(item, "html_url") ?? ReleasesPage, Text(item, "body") ?? ""), asset));
        }
        found.Sort((a, b) => b.Release.Version.CompareTo(a.Release.Version));
        return (found.Select(f => f.Release).ToList(), found.Count > 0 ? found[0].Asset : null);
    }

    static Version? Tagged(string tag)
    {
        var parts = tag.StartsWith('v') ? tag[1..].Split('.') : Array.Empty<string>();
        if (parts.Length != 3)
            return null;
        var numbers = new int[3];
        for (var i = 0; i < 3; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return null;
        return new Version(numbers[0], numbers[1], numbers[2]);
    }

    static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static bool Bool(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    async Task Download(string url)
    {
        using var response = await _download.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        await using var source = await response.Content.ReadAsStreamAsync();
        await using var target = new FileStream(Next, FileMode.Create, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(target);
    }

    static bool Matches(string path, string digest)
    {
        if (!File.Exists(path))
            return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(SHA256.HashData(stream)).Equals(digest, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    void Publish(UpdateState state)
    {
        State = state;
        Changed?.Invoke();
    }

    public string? Apply()
    {
        if (State is not { Ready: true, Offer: { } offer } || _ready is not { } digest)
            return "There is no update ready.";
        if (!Matches(Next, digest))
        {
            _log.Write($"Updates: the download of {offer.Tag} no longer matches its digest; nothing was replaced");
            return "The download no longer matches; check again.";
        }
        _log.Write($"Updates: {offer.Tag} is put in place once Ocarina Notes has closed, and it starts again into it");
        return null;
    }

    public static bool HandOver(IReadOnlyList<string> updated, IReadOnlyList<string> unchanged, Logger log)
    {
        static string Quoted(string text) => "'" + text.Replace("'", "''") + "'";
        static string List(IEnumerable<string> items) => "@(" + string.Join(",", items.Select(Quoted)) + ")";
        var script = string.Join("\n",
            $"$exe = {Quoted(Exe)}",
            $"$next = {Quoted(Next)}",
            $"$old = {Quoted(Old)}",
            $"$log = {Quoted(DataDir.Log)}",
            $"$p = Get-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue",
            "if ($p -and -not $p.WaitForExit(120000)) {",
            "  Add-Content -LiteralPath $log -Value ('[{0:yyyy-MM-dd HH:mm:ss}] Updates: Ocarina Notes did not close within two minutes, so the update was left for the next restart' -f (Get-Date))",
            "  exit",
            "}",
            "Start-Sleep -Milliseconds 300",
            $"$start = {List(updated)}",
            "$moved = $false",
            "$done = $false",
            "$problem = ''",
            "for ($i = 0; $i -lt 40 -and -not $done; $i++) {",
            "  try {",
            "    if (-not $moved) {",
            "      if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force -ErrorAction Stop }",
            "      Move-Item -LiteralPath $exe -Destination $old -ErrorAction Stop",
            "      $moved = $true",
            "    }",
            "    Move-Item -LiteralPath $next -Destination $exe -ErrorAction Stop",
            "    $done = $true",
            "  } catch {",
            "    $problem = $_.Exception.Message",
            "    Start-Sleep -Milliseconds 250",
            "  }",
            "}",
            "if (-not $done) {",
            "  if ($moved -and -not (Test-Path -LiteralPath $exe)) { Move-Item -LiteralPath $old -Destination $exe -ErrorAction SilentlyContinue }",
            "  Add-Content -LiteralPath $log -Value ('[{0:yyyy-MM-dd HH:mm:ss}] Updates: the update could not be put in place ({1}); Ocarina Notes starts again as it was' -f (Get-Date), $problem)",
            $"  $start = {List(unchanged)}",
            "}",
            "Start-Process -FilePath $exe -WorkingDirectory (Split-Path -LiteralPath $exe) -ArgumentList $start");
        try
        {
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            };
            foreach (var arg in new[] { "-NoProfile", "-WindowStyle", "Hidden", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)) })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            log.Write($"Updates: the update could not be handed over ({e.Message}); Ocarina Notes starts again as it was");
            return false;
        }
    }

    public static void Cleanup(Logger log)
    {
        if (!File.Exists(Old))
            return;
        try
        {
            File.Delete(Old);
            log.Write("Updates: removed the copy set aside by the last update");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Write($"Updates: the copy set aside by the last update is still in use; it is removed at a later start ({e.Message})");
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _api.Dispose();
        _download.Dispose();
    }
}
