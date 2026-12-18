using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record Composition(string Id, string Name, DateTime Made, IReadOnlyList<MelodyNote> Notes, string Path);

public sealed record ImportResult(int Imported, int Already, int Unreadable);

public sealed class Compositions : IDisposable
{
    public const int MostNotes = 64;
    public const int NameLength = 32;
    public const string Extension = ".ocarina";
    const int Format = 1;
    const int SettleMs = 400;
    const int RetryMs = 1500;
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    readonly Logger _log;
    readonly Config _config;
    readonly object _lock = new();
    readonly System.Threading.Timer _settle;
    readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);
    List<Composition> _all = new();
    string _signature = "";
    string _folder = "";
    FileSystemWatcher? _watcher;
    bool _disposed;

    public Compositions(Logger log, Config config)
    {
        _log = log;
        _config = config;
        _settle = new System.Threading.Timer(_ => Reload(true));
        _folder = Resolve(config.RecordingsFolder);
        Watch();
        Reload(false);
    }

    public event Action? Changed;

    public string Folder
    {
        get
        {
            lock (_lock)
                return _folder;
        }
    }

    public IReadOnlyList<Composition> All
    {
        get
        {
            lock (_lock)
                return _all.OrderByDescending(c => c.Made).ToList();
        }
    }

    public static string DefaultFolder => DataDir.Recordings;

    string Resolve(string chosen)
    {
        var folder = string.IsNullOrWhiteSpace(chosen) ? DefaultFolder : chosen;
        try
        {
            Directory.CreateDirectory(folder);
            return folder;
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: the recordings folder {folder} cannot be used ({e.Message}); recordings are kept in {DefaultFolder}");
            Directory.CreateDirectory(DefaultFolder);
            return DefaultFolder;
        }
    }

    public void Use(string folder, bool move)
    {
        var from = Folder;
        var to = Resolve(folder);
        if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
            return;
        if (move)
        {
            var moved = 0;
            foreach (var file in Files(from))
            {
                try
                {
                    File.Move(file, Unique(to, Path.GetFileNameWithoutExtension(file), null));
                    moved++;
                }
                catch (Exception e)
                {
                    _log.Write($"Play Ocarina: could not move {Path.GetFileName(file)} to {to}: {e.Message}");
                }
            }
            _log.Write($"Play Ocarina: {moved} recording(s) moved from {from} to {to}");
        }
        lock (_lock)
            _folder = to;
        _config.RecordingsFolder = string.Equals(Path.GetFullPath(to), Path.GetFullPath(DefaultFolder), StringComparison.OrdinalIgnoreCase) ? "" : to;
        _log.Write($"Play Ocarina: recordings are kept in {to}");
        Watch();
        Reload(true);
    }

    public string NextName()
    {
        lock (_lock)
        {
            for (var n = _all.Count + 1; ; n++)
            {
                var name = $"Melody {n}";
                if (!_all.Any(c => string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)))
                    return name;
            }
        }
    }

    public void Add(string name, IReadOnlyList<MelodyNote> notes)
    {
        var fitted = Fit(name);
        var path = Unique(Folder, FileName(fitted), null);
        if (!Write(path, fitted, DateTime.Now, notes.Take(MostNotes).ToList()))
            return;
        _log.Write($"Play Ocarina: composition \"{fitted}\" kept as {Path.GetFileName(path)} with {Math.Min(notes.Count, MostNotes)} note(s)");
        Reload(true);
    }

    public void Rename(string id, string name)
    {
        if (Find(id) is not { } composition)
            return;
        var fitted = Fit(name);
        var path = Unique(Folder, FileName(fitted), composition.Path);
        if (!Write(path, fitted, composition.Made, composition.Notes))
            return;
        if (!string.Equals(path, composition.Path, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(composition.Path);
            }
            catch (Exception e)
            {
                _log.Write($"Play Ocarina: renamed \"{composition.Name}\" to {Path.GetFileName(path)} but could not remove {Path.GetFileName(composition.Path)}: {e.Message}");
            }
        }
        Reload(true);
    }

    public void Delete(string id)
    {
        if (Find(id) is not { } composition)
            return;
        try
        {
            File.Delete(composition.Path);
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: could not delete {composition.Path}: {e.Message}");
            return;
        }
        _log.Write($"Play Ocarina: {Path.GetFileName(composition.Path)} was deleted");
        Reload(true);
    }

    public Composition? Find(string id)
    {
        lock (_lock)
            return _all.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public ImportResult Import(IEnumerable<string> chosen)
    {
        var folder = Folder;
        var files = new List<string>();
        foreach (var path in chosen)
        {
            if (Directory.Exists(path))
                files.AddRange(Files(path));
            else if (File.Exists(path))
                files.Add(path);
        }
        var existing = Files(folder).Select(f => (Path: f, Bytes: TryBytes(f))).ToList();
        int imported = 0, already = 0, unreadable = 0;
        foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                already++;
                continue;
            }
            var bytes = TryBytes(file);
            string? why = "it could not be read";
            if (bytes is null || Parse(bytes, file, out why) is null)
            {
                unreadable++;
                _log.Write($"Play Ocarina: {file} was not imported: {why ?? "it is not a song"}");
                continue;
            }
            if (existing.Any(e => e.Bytes is { } held && held.AsSpan().SequenceEqual(bytes)))
            {
                already++;
                continue;
            }
            try
            {
                var target = Unique(folder, FileName(Path.GetFileNameWithoutExtension(file)), null);
                File.WriteAllBytes(target, bytes);
                existing.Add((target, bytes));
                imported++;
            }
            catch (Exception e)
            {
                unreadable++;
                _log.Write($"Play Ocarina: could not copy {file} into {folder}: {e.Message}");
            }
        }
        _log.Write($"Play Ocarina: import of {files.Count} file(s): {imported} imported, {already} already kept, {unreadable} not songs");
        Reload(true);
        return new ImportResult(imported, already, unreadable);
    }

    public static string Fit(string name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length > NameLength ? trimmed[..NameLength] : trimmed;
    }

    static string FileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string((name ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return safe.Length == 0 ? "Melody" : safe;
    }

    static string Unique(string folder, string stem, string? mine)
    {
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(folder, (n == 1 ? stem : $"{stem} ({n})") + Extension);
            if (!File.Exists(path) || string.Equals(path, mine, StringComparison.OrdinalIgnoreCase))
                return path;
        }
    }

    static IEnumerable<string> Files(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*" + Extension)
                .Where(f => string.Equals(Path.GetExtension(f), Extension, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    static byte[]? TryBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        try
        {
            var watcher = new FileSystemWatcher(Folder, "*" + Extension)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false
            };
            watcher.Created += (_, _) => Soon(SettleMs);
            watcher.Changed += (_, _) => Soon(SettleMs);
            watcher.Deleted += (_, _) => Soon(SettleMs);
            watcher.Renamed += (_, _) => Soon(SettleMs);
            watcher.Error += (_, e) =>
            {
                _log.Write($"Play Ocarina: watching {Folder} failed ({e.GetException().Message}); watching again");
                Soon(RetryMs, true);
            };
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: could not watch {Folder} for outside changes: {e.Message}");
        }
    }

    void Soon(int ms, bool rewatch = false)
    {
        if (_disposed)
            return;
        if (rewatch)
        {
            try
            {
                Directory.CreateDirectory(Folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            Watch();
        }
        _settle.Change(ms, Timeout.Infinite);
    }

    void Reload(bool announce)
    {
        if (_disposed)
            return;
        var folder = Folder;
        var found = new List<Composition>();
        var signature = new List<string>();
        var busy = false;
        foreach (var file in Files(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            DateTime written;
            byte[] bytes;
            try
            {
                written = File.GetLastWriteTimeUtc(file);
                bytes = File.ReadAllBytes(file);
            }
            catch (IOException)
            {
                busy = true;
                continue;
            }
            catch (Exception e)
            {
                Refuse(file, written: default, e.Message);
                continue;
            }
            signature.Add($"{file}|{written.Ticks}|{bytes.Length}");
            if (Parse(bytes, file, out var why) is { } composition)
                found.Add(composition);
            else
                Refuse(file, written, why ?? "it is not a song");
        }
        if (busy)
            _settle.Change(RetryMs, Timeout.Infinite);
        var joined = string.Join("\n", signature);
        lock (_lock)
        {
            if (folder != _folder || joined == _signature)
                return;
            _signature = joined;
            _all = found;
        }
        _log.Write($"Play Ocarina: {found.Count} composition(s) in {folder}");
        if (announce)
            Changed?.Invoke();
    }

    void Refuse(string file, DateTime written, string why)
    {
        lock (_lock)
            if (!_refused.Add($"{file}|{written.Ticks}"))
                return;
        _log.Write($"Play Ocarina: {Path.GetFileName(file)} in the recordings folder is left out: {why}");
    }

    static Composition? Parse(byte[] bytes, string path, out string? why)
    {
        why = null;
        try
        {
            if (JsonNode.Parse(bytes) is not JsonObject record)
                throw new InvalidDataException("it is not a song file");
            if (record["ocarina"]?.GetValue<int>() is not { } format || format < 1)
                throw new InvalidDataException("it is not a song file");
            if (format > Format)
                throw new InvalidDataException($"it was written by a newer Ocarina Notes (format {format})");
            var notes = ReadNotes(record["notes"]);
            if (notes.Count == 0)
                throw new InvalidDataException("it holds no notes");
            var name = Fit(record["name"]?.GetValue<string>() ?? "");
            if (name.Length == 0)
                name = Fit(Path.GetFileNameWithoutExtension(path));
            var made = record["made"]?.GetValue<string>() is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
                ? when.ToLocalTime()
                : File.Exists(path) ? File.GetLastWriteTime(path) : DateTime.Now;
            return new Composition(Path.GetFileName(path), name, made, notes.Take(MostNotes).ToList(), path);
        }
        catch (Exception e)
        {
            why = e is InvalidDataException ? e.Message : $"{e.GetType().Name}: {e.Message}";
            return null;
        }
    }

    static List<MelodyNote> ReadNotes(JsonNode? node)
    {
        if (node is not JsonArray list)
            throw new InvalidDataException("it lacks its notes");
        var notes = new List<MelodyNote>();
        foreach (var entry in list)
        {
            if (NoteTable.FromLetter(entry?["note"]?.GetValue<string>()) is not { } note)
                throw new InvalidDataException("it holds a note that is not L, R, A, X or Y");
            notes.Add(new MelodyNote(note, Math.Max(0, entry!["length"]?.GetValue<int>() ?? 0), Math.Max(0, entry["rest"]?.GetValue<int>() ?? 0), ReadBend(entry["bend"])));
        }
        return notes;
    }

    static IReadOnlyList<BendPoint>? ReadBend(JsonNode? node)
    {
        if (node is not JsonArray list || list.Count == 0)
            return null;
        var points = new List<BendPoint>();
        foreach (var item in list)
        {
            if (item is not JsonArray { Count: 2 } pair)
                throw new InvalidDataException("a bend holds a point that is not a time and a pitch");
            var at = pair[0]!.GetValue<int>();
            var by = pair[1]!.GetValue<float>();
            if (at < 0 || !float.IsFinite(by) || (points.Count > 0 && at < points[^1].At))
                throw new InvalidDataException("a bend holds a point out of order or out of range");
            points.Add(new BendPoint(at, Math.Clamp(by, -OcarinaInput.BendMost, OcarinaInput.BendMost)));
        }
        return points;
    }

    bool Write(string path, string name, DateTime made, IReadOnlyList<MelodyNote> notes)
    {
        var list = new JsonArray();
        foreach (var note in notes)
        {
            var entry = new JsonObject { ["note"] = NoteTable.Letter(note.Note), ["length"] = note.Length, ["rest"] = note.Rest };
            if (note.Bend is { Count: > 0 } bend)
                entry["bend"] = new JsonArray(bend.Select(p => (JsonNode)new JsonArray(p.At, p.By)).ToArray());
            list.Add(entry);
        }
        var record = new JsonObject
        {
            ["ocarina"] = Format,
            ["name"] = name,
            ["made"] = made.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            ["notes"] = list
        };
        try
        {
            AtomicFile.WriteUnique(path, record.ToJsonString(Options));
            return true;
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: could not keep {path}: {e.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _settle.Dispose();
    }
}
