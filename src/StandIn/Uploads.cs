using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public sealed class KeptUpload
{
    public string Id { get; set; } = "";
    public DateTime Issued { get; set; }
    public DateTime Completed { get; set; }
    public long Size { get; set; }
    public string? ContentType { get; set; }
    public string? Scarecrow { get; set; }

    [JsonIgnore]
    public string? Folder { get; set; }

    public string File => Path.Combine(Folder ?? DataDir.Uploads, Id);
}

public sealed partial class Uploads
{
    const long MemoryLimit = 64L * 1024 * 1024;
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    readonly Logger _log;
    readonly object _lock = new();
    readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    long _buffered;

    public event Action<KeptUpload>? Completed;

    readonly string? _folder;

    string Root => _folder ?? DataDir.Uploads;

    public Uploads(Logger log, string? folder = null)
    {
        _log = log;
        _folder = folder;
    }

    KeptUpload? Parse(string meta)
    {
        var upload = JsonSerializer.Deserialize<KeptUpload>(System.IO.File.ReadAllText(meta));
        if (upload is not null)
            upload.Folder = _folder;
        return upload;
    }

    public string Issue()
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        lock (_lock)
            _sessions[id] = new Session(DateTime.Now);
        return id;
    }

    public IReadOnlyList<KeptUpload> List()
    {
        var kept = new List<KeptUpload>();
        try
        {
            if (!Directory.Exists(Root))
                return kept;
            foreach (var meta in Directory.EnumerateFiles(Root, "*.json"))
            {
                try
                {
                    var upload = Parse(meta);
                    if (upload is not null && IdPattern().IsMatch(upload.Id) && System.IO.File.Exists(upload.File))
                        kept.Add(upload);
                }
                catch (Exception e)
                {
                    _log.Write($"Uploads: could not read {Path.GetFileName(meta)}: {e.Message}");
                }
            }
        }
        catch (Exception e)
        {
            _log.Write($"Uploads: could not list kept uploads: {e.Message}");
        }
        return kept.OrderByDescending(u => u.Completed).ToList();
    }

    public void Own(string id, string scarecrow)
    {
        if (!IdPattern().IsMatch(id))
            return;
        lock (_lock)
        {
            if (Kept(id) is not { } upload || upload.Scarecrow == scarecrow)
                return;
            upload.Scarecrow = scarecrow;
            try
            {
                AtomicFile.Write(upload.File + ".json", JsonSerializer.SerializeToUtf8Bytes(upload, Options));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Write($"Uploads: {id} could not be marked as {scarecrow}'s song: {e.Message}");
            }
        }
    }

    public KeptUpload? Find(string id)
    {
        if (!IdPattern().IsMatch(id))
            return null;
        lock (_lock)
        {
            if (_sessions.TryGetValue(id, out var session))
                return session.Done;
            return Kept(id);
        }
    }

    public HttpReply Handle(HttpCall call)
    {
        var id = call.Path["/upload/".Length..];
        if (!IdPattern().IsMatch(id))
            return new HttpReply(404) { Finding = $"upload id {Quote(id)} is not one the stand-in issues" };
        var range = call.Header("Content-Range");
        KeptUpload? kept;
        lock (_lock)
        {
            if (_sessions.TryGetValue(id, out var session))
                return Answer(call, id, session, range);
            kept = Kept(id);
        }
        if (kept is null)
            return new HttpReply(404) { Finding = $"upload {id} was neither issued in this run nor kept" };
        if (call.Method == "PUT" && range is not null && StatusQuery().Match(range) is { Success: true } query
            && long.TryParse(query.Groups[1].Value, out var total) && total == kept.Size)
            return new HttpReply(200) { Kept = Relative(kept) };
        return new HttpReply(400) { Finding = $"{call.Method} on the completed upload {id} with Content-Range {Quote(range)}" };
    }

    HttpReply Answer(HttpCall call, string id, Session session, string? range)
    {
        if (call.Method != "PUT")
            return new HttpReply(400) { Finding = $"{call.Method} on upload {id}" };
        if (range is null)
            return Whole(call, id, session);
        if (StatusQuery().Match(range) is { Success: true } query)
        {
            if (call.Body.Length != 0)
                return new HttpReply(400) { Finding = $"status query on upload {id} carries {call.Body.Length} bytes" };
            if (!SameTotal(session, query.Groups[1].Value, out var finding))
                return new HttpReply(400) { Finding = $"upload {id}: {finding}" };
            if (session.Done is { } done)
                return new HttpReply(200) { Kept = Relative(done) };
            return Resume(session);
        }
        if (Chunk().Match(range) is not { Success: true } chunk
            || !long.TryParse(chunk.Groups[1].Value, out var first)
            || !long.TryParse(chunk.Groups[2].Value, out var last)
            || last < first)
            return new HttpReply(400) { Finding = $"upload {id}: Content-Range {Quote(range)} is not understood" };
        if (!SameTotal(session, chunk.Groups[3].Value, out var mismatch))
            return new HttpReply(400) { Finding = $"upload {id}: {mismatch}" };
        if (session.Done is not null)
            return new HttpReply(400) { Finding = $"upload {id}: chunk {first}-{last} after the upload completed" };
        if (call.Body.Length != last - first + 1)
            return new HttpReply(400) { Finding = $"upload {id}: Content-Range {first}-{last} but {call.Body.Length} bytes sent" };
        if (last + 1 > session.Total)
            return new HttpReply(400) { Finding = $"upload {id}: chunk {first}-{last} runs past the total {session.Total}" };
        if (first != session.Data.Length)
        {
            var resume = Resume(session);
            return new HttpReply(resume.Status) { Finding = $"upload {id}: chunk starts at {first} but {session.Data.Length} bytes are held" }.Copy(resume);
        }
        if (_buffered + call.Body.Length > MemoryLimit)
            return new HttpReply(400) { Finding = $"upload {id}: partial uploads would exceed {MemoryLimit} bytes in memory" };
        session.Data.Write(call.Body);
        _buffered += call.Body.Length;
        session.ContentType ??= call.Header("Content-Type");
        if (last + 1 < session.Total)
            return Resume(session);
        return Finish(id, session);
    }

    HttpReply Whole(HttpCall call, string id, Session session)
    {
        if (session.Done is not null)
            return new HttpReply(400) { Finding = $"PUT without Content-Range on the completed upload {id} ({call.Body.Length} bytes)" };
        if (session.Data.Length > 0 || session.Total is not null)
            return new HttpReply(400) { Finding = $"PUT without Content-Range on upload {id} after {session.Data.Length} bytes arrived in chunks" };
        if (call.Body.Length == 0)
            return new HttpReply(400) { Finding = $"PUT without Content-Range on upload {id} carries no bytes" };
        var length = call.Header("Content-Length");
        if (length is null || !long.TryParse(length, out var declared) || declared != call.Body.Length)
            return new HttpReply(400) { Finding = $"PUT on upload {id}: Content-Length {Quote(length)} but {call.Body.Length} bytes sent" };
        if (_buffered + call.Body.Length > MemoryLimit)
            return new HttpReply(400) { Finding = $"upload {id}: {call.Body.Length} bytes would exceed {MemoryLimit} bytes in memory" };
        session.Data.Write(call.Body);
        _buffered += call.Body.Length;
        session.Total = call.Body.Length;
        session.ContentType ??= call.Header("Content-Type");
        return Finish(id, session);
    }

    HttpReply Finish(string id, Session session)
    {
        var completed = Keep(id, session);
        if (completed is null)
            return new HttpReply(500) { Finding = $"upload {id}: could not be kept" };
        _buffered -= session.Data.Length;
        session.Done = completed;
        session.Data = new MemoryStream();
        _log.Write($"Uploads: {id} complete, {completed.Size} bytes kept");
        var handlers = Completed;
        if (handlers is not null)
            Task.Run(() => handlers(completed));
        return new HttpReply(200) { Kept = Relative(completed) };
    }

    static HttpReply Resume(Session session)
    {
        var reply = new HttpReply(308);
        if (session.Data.Length > 0)
            reply.With("Range", $"bytes=0-{session.Data.Length - 1}");
        return reply;
    }

    static bool SameTotal(Session session, string text, out string finding)
    {
        finding = "";
        if (!long.TryParse(text, out var total) || total <= 0)
        {
            finding = $"total {Quote(text)} is not a positive size";
            return false;
        }
        if (session.Total is { } known && known != total)
        {
            finding = $"total changed from {known} to {total}";
            return false;
        }
        session.Total = total;
        return true;
    }

    KeptUpload? Keep(string id, Session session)
    {
        var upload = new KeptUpload
        {
            Id = id,
            Folder = _folder,
            Issued = session.Issued,
            Completed = DateTime.Now,
            Size = session.Data.Length,
            ContentType = session.ContentType
        };
        try
        {
            AtomicFile.Write(upload.File, session.Data.ToArray());
            AtomicFile.Write(upload.File + ".json", JsonSerializer.SerializeToUtf8Bytes(upload, Options));
            return upload;
        }
        catch (Exception e)
        {
            _log.Write($"Uploads: could not keep {id}: {e.Message}");
            return null;
        }
    }

    KeptUpload? Kept(string id)
    {
        var meta = Path.Combine(Root, id + ".json");
        try
        {
            if (!System.IO.File.Exists(meta))
                return null;
            var upload = Parse(meta);
            return upload is not null && upload.Id == id && System.IO.File.Exists(upload.File) ? upload : null;
        }
        catch (Exception e)
        {
            _log.Write($"Uploads: could not read {id}: {e.Message}");
            return null;
        }
    }

    static string Relative(KeptUpload upload) => Path.GetRelativePath(DataDir.Root, upload.File);

    static string Quote(string? text) => text is null ? "(none)" : $"\"{text}\"";

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^bytes \*/(\d+)$")]
    private static partial Regex StatusQuery();

    [GeneratedRegex(@"^bytes (\d+)-(\d+)/(\d+)$")]
    private static partial Regex Chunk();

    sealed class Session
    {
        public Session(DateTime issued) => Issued = issued;

        public DateTime Issued { get; }
        public long? Total { get; set; }
        public MemoryStream Data { get; set; } = new();
        public string? ContentType { get; set; }
        public KeptUpload? Done { get; set; }
    }
}
