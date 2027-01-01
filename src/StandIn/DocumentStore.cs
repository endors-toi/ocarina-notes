using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using OcarinaNotes.Npln.Ugcstore;

namespace OcarinaNotes;

public sealed class StoredDocument
{
    public StoredDocument(Document document, string? upload = null, string? mimeType = null, Timestamp? deleted = null)
    {
        Document = document;
        Upload = upload;
        MimeType = mimeType;
        Deleted = deleted;
    }

    public Document Document { get; }
    public string? Upload { get; set; }
    public string? MimeType { get; set; }
    public Timestamp? Deleted { get; set; }

    public string Name => Document.Name;

    public StoredDocument Clone() => new(Document.Clone(), Upload, MimeType, Deleted?.Clone());
}

public sealed class DocumentBatch
{
    readonly DocumentStore _store;
    readonly Dictionary<string, StoredDocument> _staged = new(StringComparer.Ordinal);

    internal DocumentBatch(DocumentStore store) => _store = store;

    internal IReadOnlyCollection<StoredDocument> Staged => _staged.Values;

    public StoredDocument? Get(string name) =>
        (_staged.TryGetValue(name, out var staged) ? staged : _store.Peek(name)) is { Deleted: null } live ? live.Clone() : null;

    public void Put(StoredDocument document)
    {
        if (!DocumentStore.IsStorable(document.Name))
            throw new Refusal($"document name \"{document.Name}\" has a segment the store cannot keep");
        _staged[document.Name] = document;
    }
}

public sealed partial class DocumentStore
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static readonly JsonFormatter Formatter = new(JsonFormatter.Settings.Default);
    static readonly JsonParser Parser = new(JsonParser.Settings.Default);

    readonly Logger _log;
    readonly object _lock = new();
    readonly Dictionary<string, StoredDocument> _documents = new(StringComparer.Ordinal);

    public event Action<IReadOnlyList<StoredDocument>>? Changed;

    readonly string? _folder;

    string Root => _folder ?? DataDir.Documents;

    public DocumentStore(Logger log, string? folder = null)
    {
        _log = log;
        _folder = folder;
        Load();
    }

    public int Count
    {
        get
        {
            lock (_lock)
                return _documents.Count;
        }
    }

    public StoredDocument? Get(string name)
    {
        lock (_lock)
            return _documents.TryGetValue(name, out var document) && document.Deleted is null ? document.Clone() : null;
    }

    public StoredDocument? Recorded(string name)
    {
        lock (_lock)
            return _documents.TryGetValue(name, out var document) ? document.Clone() : null;
    }

    public IReadOnlyList<StoredDocument> List(string prefix = "")
    {
        lock (_lock)
            return _documents.Values
                .Where(d => d.Name.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(d => d.Name, StringComparer.Ordinal)
                .Select(d => d.Clone())
                .ToList();
    }

    public IReadOnlyList<StoredDocument> Children(string parent, string collection)
    {
        var prefix = $"{parent}/{collection}/";
        lock (_lock)
            return _documents.Values
                .Where(d => d.Deleted is null && d.Name.StartsWith(prefix, StringComparison.Ordinal) && d.Name.IndexOf('/', prefix.Length) < 0)
                .OrderBy(d => d.Name, StringComparer.Ordinal)
                .Select(d => d.Clone())
                .ToList();
    }

    public void Commit(Action<DocumentBatch> work)
    {
        List<StoredDocument> changed;
        lock (_lock)
        {
            var batch = new DocumentBatch(this);
            work(batch);
            changed = batch.Staged.ToList();
            foreach (var document in changed)
                Write(document);
            foreach (var document in changed)
                _documents[document.Name] = document.Clone();
        }
        var handlers = Changed;
        if (handlers is not null && changed.Count > 0)
        {
            var copies = changed.Select(d => d.Clone()).ToList();
            Task.Run(() => handlers(copies));
        }
    }

    internal StoredDocument? Peek(string name) => _documents.TryGetValue(name, out var document) ? document : null;

    public static bool IsStorable(string name)
    {
        var segments = name.Split('/');
        return segments.Length > 0 && segments.All(s => SegmentPattern().IsMatch(s) && s != "." && s != "..");
    }

    string FileFor(string name) =>
        Path.Combine(new[] { Root }.Concat(name.Split('/')).ToArray()) + ".json";

    void Write(StoredDocument document)
    {
        var record = new JsonObject
        {
            ["document"] = JsonNode.Parse(Formatter.Format(document.Document))
        };
        if (document.Upload is not null)
            record["attachment"] = new JsonObject
            {
                ["upload"] = document.Upload,
                ["mimeType"] = document.MimeType ?? ""
            };
        if (document.Deleted is not null)
            record["deleted"] = JsonNode.Parse(Formatter.Format(document.Deleted));
        var path = FileFor(document.Name);
        try
        {
            AtomicFile.Write(path, record.ToJsonString(Options));
        }
        catch (Exception e)
        {
            throw new Refusal($"document {document.Name} could not be kept: {e.Message}");
        }
    }

    void Load()
    {
        try
        {
            if (!Directory.Exists(Root))
                return;
            foreach (var path in Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    var record = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                    var document = Parser.Parse<Document>(record["document"]!.ToJsonString());
                    if (!IsStorable(document.Name) || !string.Equals(FileFor(document.Name), path, StringComparison.OrdinalIgnoreCase))
                    {
                        _log.Write($"Documents: {Path.GetRelativePath(Root, path)} does not hold the document its path names");
                        continue;
                    }
                    var attachment = record["attachment"]?.AsObject();
                    _documents[document.Name] = new StoredDocument(
                        document,
                        attachment?["upload"]?.GetValue<string>(),
                        attachment?["mimeType"]?.GetValue<string>(),
                        record["deleted"] is { } deleted ? Parser.Parse<Timestamp>(deleted.ToJsonString()) : null);
                }
                catch (Exception e)
                {
                    _log.Write($"Documents: could not read {Path.GetRelativePath(Root, path)}: {e.Message}");
                }
            }
        }
        catch (Exception e)
        {
            _log.Write($"Documents: could not load the store: {e.Message}");
        }
        if (_documents.Count > 0)
            _log.Write($"Documents: {_documents.Count} kept document(s) loaded");
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]+$")]
    private static partial Regex SegmentPattern();
}
