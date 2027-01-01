using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed class LibrarySave
{
    public LibrarySave(string id, DateTime created, string origin)
    {
        Id = id;
        Created = created;
        Origin = origin;
    }

    public string Id { get; }

    public string? Name { get; set; }

    public DateTime Created { get; }

    public string Origin { get; }

    public string? Profile { get; set; }

    public string? Place { get; set; }

    public DateTime? Saved { get; set; }

    public Dictionary<string, HashSet<string>> Seen { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string>? Files { get; set; }

    public uint? PlayId { get; set; }

    public RunInfo? Run { get; set; }

    public string? Port { get; set; }

    public string CopiedFrom => Port ?? OcarinaNotes.Port.Triforce.Name;

    public string Folder => SaveLibrary.FolderOf(Id);

    public string Copy => Path.Combine(Folder, SaveLibrary.CopyFolder);

    public bool HasCopy => Files is { Count: > 0 };

    public bool Fresh => HasCopy && Seen.Count == 0;

    public bool Begun => !HasCopy && Origin == SaveLibrary.NewGameOrigin;

    public bool HasSeen(string hash) => Seen.Values.Any(s => s.Contains(hash));

    public string Shown(MessageNames? names)
    {
        if (!string.IsNullOrWhiteSpace(Name))
            return Name;
        var place = Place is null ? null : names?.Location(Place) ?? Place;
        var when = Saved ?? Created;
        if (place is null && Origin == SaveLibrary.NewGameOrigin)
            return $"New game, {When.Short(when)}";
        return place is null ? $"Save of {When.Short(when)}" : $"{place}, {When.Short(when)}";
    }
}

public sealed record Recognition(LibrarySave? Save, string Rule)
{
    public SaveSlot? At { get; init; }
}

public sealed class SaveLibrary
{
    public const string CopyFolder = "save";
    public const string NewGameOrigin = "New game";
    const string SaveRecord = "save.json";
    const int NameLimit = 40;
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    readonly Logger _log;
    readonly SaveTrail _trail;
    readonly PortPlace _place;
    readonly object _lock = new();
    readonly List<LibrarySave> _saves = new();
    readonly Dictionary<string, DateTime> _placed = new(StringComparer.OrdinalIgnoreCase);
    string? _active;
    string? _switched;

    SaveLibrary(Logger log, SaveTrail trail, PortPlace place)
    {
        _log = log;
        _trail = trail;
        _place = place;
    }

    public string? Told { get; private set; }

    public static string Root => Path.Combine(DataDir.Notes, "saves");

    public static string Index => Path.Combine(DataDir.Notes, "saves.json");

    public static string FolderOf(string id) => Path.Combine(Root, id);

    public event Action? Changed;

    public event Action<LibrarySave, SaveSet>? Kept;

    public IReadOnlyList<LibrarySave> Saves
    {
        get
        {
            lock (_lock)
                return _saves.ToArray();
        }
    }

    public LibrarySave? Active
    {
        get
        {
            lock (_lock)
                return _saves.FirstOrDefault(s => s.Id == _active);
        }
    }

    public LibrarySave? Find(string id)
    {
        lock (_lock)
            return _saves.FirstOrDefault(s => s.Id == id);
    }

    public static SaveLibrary Open(Logger log, PortPlace place, SaveTrail trail)
    {
        var library = new SaveLibrary(log, trail, place);
        library.Load();
        library.Begin();
        DataDir.Pair(library.Active!.Folder);
        return library;
    }

    void Load()
    {
        try
        {
            if (!File.Exists(Index))
                return;
            var index = JsonNode.Parse(File.ReadAllText(Index))!.AsObject();
            _active = index["active"]?.GetValue<string>();
            _switched = index["switched"]?.GetValue<string>();
            if (index["placed"]?.AsObject() is { } placed)
                foreach (var (root, stamp) in placed)
                    if (Time(stamp) is { } at)
                        _placed[root] = at;
            foreach (var id in index["saves"]?.AsArray().Select(n => n?.GetValue<string>()).OfType<string>() ?? Enumerable.Empty<string>())
                if (ReadSave(id) is { } save)
                    _saves.Add(save);
        }
        catch (Exception e)
        {
            _log.Write($"Saves: the library's index could not be read: {e.GetType().Name}: {e.Message}");
        }
    }

    LibrarySave? ReadSave(string id)
    {
        var path = Path.Combine(FolderOf(id), SaveRecord);
        try
        {
            var record = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var save = new LibrarySave(id, Time(record["created"]) ?? DateTime.Now, record["origin"]?.GetValue<string>() ?? "")
            {
                Name = record["name"]?.GetValue<string>(),
                Profile = record["profile"]?.GetValue<string>(),
                Place = record["place"]?.GetValue<string>(),
                Saved = Time(record["saved"]),
                PlayId = record["play_id"]?.GetValue<uint>(),
                Run = RunInfo.FromJson(record["run"]),
                Port = record["port"]?.GetValue<string>()
            };
            if (record["seen"]?.AsObject() is { } seen)
                foreach (var (slot, hashes) in seen)
                    save.Seen[slot] = hashes?.AsArray().Select(h => h?.GetValue<string>()).OfType<string>().ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
            if (record["files"]?.AsObject() is { } files)
                save.Files = files.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value!.GetValue<string>(), StringComparer.OrdinalIgnoreCase);
            if (save is { HasCopy: true, Fresh: false, PlayId: null })
                Identify(save);
            return save;
        }
        catch (Exception e)
        {
            _log.Write($"Saves: the save {id} could not be read and is left out of the library: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    void Identify(LibrarySave save)
    {
        try
        {
            var copy = SaveSet.Read(save.Copy, null);
            save.PlayId = (Written(copy) ?? copy.Newest)?.PlayId;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _log.Write($"Saves: {save.Id}'s copy could not be read for its play data id: {e.GetType().Name}: {e.Message}");
            return;
        }
        if (save.PlayId is null)
            return;
        lock (_lock)
            WriteLocked(save);
    }

    string PortName => _place.Port.Name;

    void Begin()
    {
        var live = ReadLive(out var none);
        lock (_lock)
        {
            if (_saves.Count == 0)
            {
                var first = NewLocked($"Port {PortName}");
                _active = first.Id;
                _log.Write("Saves: the library is empty; a save waits for the game's save");
                WriteLocked(first);
            }
            if (_active is null || _saves.All(s => s.Id != _active))
                _active = _saves[0].Id;
            WriteIndexLocked();
        }
        if (live is null)
        {
            if (none && Active is { } held && held.CopiedFrom != PortName)
                Await();
            return;
        }
        var recognised = Recognise(live);
        if (Active is { HasCopy: false } empty && (recognised.Save is null || recognised.Save == empty))
        {
            Refresh(empty, live, PortName, recognised.At);
            _log.Write($"Saves: the live save {live.Profile} becomes {empty.Id}'s");
            return;
        }
        if (recognised.Save is null)
        {
            var added = Add(live, $"Port {PortName}", null, PortName, recognised.At);
            if (added is null)
                return;
            SetActive(added.Id);
            _log.Write($"Saves: the live save is new to the library ({recognised.Rule}); it is kept as {added.Id} and played");
            return;
        }
        if (Active is { Begun: true } begun && recognised.Save != begun)
        {
            if (begun.CopiedFrom == PortName && Awaits(live) && _trail.Hears())
            {
                _log.Write($"Saves: {begun.Id} is the new game being played; it waits for its first save");
                return;
            }
            SetActive(recognised.Save.Id);
            Discard(begun);
            _log.Write($"Saves: the new game {begun.Id} was never saved, so {recognised.Save.Id} is played again");
        }
        Told = $"Saves: the live save is {recognised.Save.Id} ({recognised.Save.Shown(null)}), by {recognised.Rule}";
        _log.Write(Told);
        if (recognised.Save.Id != Active?.Id)
            SetActive(recognised.Save.Id);
        if (recognised.Save.Id == Active?.Id)
            Refresh(recognised.Save, live, PortName);
    }

    void Await()
    {
        LibrarySave empty;
        lock (_lock)
            empty = _saves.FirstOrDefault(s => !s.HasCopy && s.CopiedFrom == PortName) ?? NewLocked($"Port {PortName}");
        var left = Active;
        SetActive(empty.Id);
        if (left is { Begun: true })
            Discard(left);
        _log.Write($"Saves: {PortName} has no save yet; {empty.Id} waits for its first");
    }

    public LibrarySave? Holder(SaveSet set, string port)
    {
        var at = (IsPlayed(set) ? Played(set, null) : Written(set)) ?? set.Newest;
        lock (_lock)
            return Exact(set, at?.PlayId) ?? Playing(set, at, false)?.Save ?? Across(at, port);
    }

    public bool Awaits(SaveSet live) =>
        Active is { Begun: true } begun
        && (_trail.Hears() ? _trail.Standing(begun.Created) is null : live.Newest is { } newest && newest.Saved < begun.Created);

    public LibrarySave? Holding(SaveSlot slot)
    {
        lock (_lock)
        {
            if (slot.PlayId is not { } id)
                return null;
            var same = _saves.Where(s => s.PlayId == id).ToList();
            var seen = same.Where(s => s.HasSeen(slot.Hash)).ToList();
            return seen.Count == 1 ? seen[0] : seen.Count == 0 && same.Count == 1 ? same[0] : null;
        }
    }

    public LibrarySave BeginNewGame()
    {
        LibrarySave save;
        lock (_lock)
        {
            save = NewLocked(NewGameOrigin);
            save.Port = PortName;
            WriteLocked(save);
        }
        Changed?.Invoke();
        return save;
    }

    LibrarySave? Across(SaveSlot? at, string port) =>
        at?.PlayId is { } id
            ? _saves.Where(s => s.PlayId == id && s.HasCopy && s.CopiedFrom != port && s.Saved is not null && at.Saved < s.Saved)
                .OrderByDescending(s => s.Id == _active).ThenByDescending(s => s.Saved).FirstOrDefault()
            : null;

    LibrarySave? Exact(SaveSet set, uint? id) =>
        _saves.FirstOrDefault(s => s.Files is { } mine && SaveSet.SameFiles(mine, set.Files) && (id is null || s.PlayId is null || s.PlayId == id));

    Recognition? Playing(SaveSet set, SaveSlot? at, bool seenBefore)
    {
        var id = at?.PlayId;
        var newest = at?.Saved;
        var same = _saves.Where(s => id is null || s.PlayId is null || s.PlayId == id).ToArray();
        var onward = same.Where(s => newest is null || s.Saved is null || newest >= s.Saved).ToArray();
        var told = id is null ? "no play data id" : $"play data id {id}";
        foreach (var slot in set.Slots.OrderByDescending(s => s.Saved))
        {
            var holders = (seenBefore ? same : onward).Where(s => s.HasSeen(slot.Hash))
                .GroupBy(s => s.Files is { } files ? set.Slots.Count(o => files.ContainsValue(o.Hash)) : 0)
                .OrderByDescending(g => g.Key)
                .FirstOrDefault()?.ToList();
            if (holders is null)
                continue;
            if ((holders.Count == 1 ? holders[0] : holders.FirstOrDefault(s => s.Id == _active)) is { } owner)
                return new Recognition(owner, $"{told}, {slot.Name} seen before");
        }
        return id is not null && onward.Where(s => s.PlayId == id).OrderByDescending(s => s.Id == _active).ThenByDescending(s => s.Saved).FirstOrDefault() is { } further
            ? new Recognition(further, $"{told}, played on")
            : null;
    }

    public static bool InLibrary(string folder) =>
        Path.GetFullPath(folder).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    SaveSet? ReadLive(out bool none)
    {
        none = false;
        try
        {
            var root = _place.SaveRoot;
            if (root.Length == 0)
                return null;
            if (SaveSet.ProfileIn(root) is not { } profile)
            {
                none = Directory.Exists(_place.Folder);
                return null;
            }
            var set = SaveSet.Read(profile, null);
            return set.Problems.Count == 0 && set.Newest is not null ? set : null;
        }
        catch (Exception e)
        {
            _log.Write($"Saves: the live save could not be read at start: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    public void Placed(string root)
    {
        lock (_lock)
        {
            _placed[Path.GetFileName(Path.TrimEndingDirectorySeparator(root))] = DateTime.Now;
            WriteIndexLocked();
        }
    }

    DateTime? PlacedHere()
    {
        if (_place.Folder.Length == 0 || _place.Port != Port.Triforce)
            return null;
        var root = _place.UserRoot;
        lock (_lock)
            return _placed.TryGetValue(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)), out var at) ? at : null;
    }

    public SaveTouch? LastTouch()
    {
        if (_place.Folder.Length == 0)
            return null;
        return _place.Port == Port.Triforce
            ? _trail.Last(run => run.RunId is { } id && GameSessions.FileOf(_place.Folder, id) == TriforceFiles.PlayedFile(_place.Folder), PlacedHere())
            : _trail.Last(run => GameSessions.Tied(_place, run), null);
    }

    public SaveSlot? Latest(SaveSet set) =>
        Active?.PlayId is { } mine ? set.Slots.Where(s => s.PlayId == mine && s.Saved is not null).MaxBy(s => s.Saved) : set.Newest;

    public static SaveSlot? Written(SaveSet set) =>
        TriforceFiles.CardSlot(set.Folder) is { } name ? set.Slot(name) : null;

    SaveSlot? Recorded(SaveSet live) => _place.Port == Port.Triforce ? Written(live) : PlayLog.LastSlot(live);

    public SaveSlot? Played(SaveSet live, GameDataTable? table)
    {
        if (LastTouch() is not { } touch)
            return Recorded(live);
        if (touch.Slot != SaveTouch.Temporary)
            return touch.In(live) ?? Recorded(live);
        try
        {
            return _place.TemporarySave() is { } path ? SaveSlot.ReadTemporary(path, table) : Recorded(live);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Recorded(live);
        }
    }

    bool IsPlayed(SaveSet set) =>
        _place.Folder.Length > 0
        && Path.GetDirectoryName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(set.Folder)) ?? "") is { } root
        && TriforceFiles.SameRoot(root, _place.UserRoot);

    public Recognition Recognise(SaveSet live)
    {
        var at = Played(live, null) ?? live.Newest;
        var placed = PlacedHere();
        lock (_lock)
            return RecogniseLocked(live, at, placed) with { At = at };
    }

    Recognition RecogniseLocked(SaveSet live, SaveSlot? at, DateTime? placed)
    {
        if (Exact(live, at?.PlayId) is { } same)
            return new Recognition(same, "files");
        if (Playing(live, at, true) is { } playing)
            return playing;
        if (at?.PlayId is not { } id)
            return new Recognition(null, "no play data id");
        if (Across(at, PortName) is { } across)
            return new Recognition(across, $"play data id {id}, further on in {across.CopiedFrom}");
        if (_saves.Any(s => s.PlayId == id))
            return new Recognition(null, $"an older copy of play data id {id}");
        if (_saves.FirstOrDefault(s => s.Id == _active) is { Fresh: true } fresh && placed is { } put && put >= fresh.Created.AddSeconds(-1))
            return new Recognition(fresh, $"new game, play data id {id}, played in the file it was put in");
        return new Recognition(null, $"a new play data id {id}");
    }

    public LibrarySave? Add(SaveSet set, string origin, string? name, string? port, SaveSlot? at = null)
    {
        LibrarySave save;
        lock (_lock)
        {
            save = NewLocked(origin);
            save.Name = name;
        }
        if (!Refresh(save, set, port, at))
        {
            Discard(save);
            return null;
        }
        Changed?.Invoke();
        return save;
    }

    public LibrarySave? AddNewGame(SaveSet live)
    {
        var files = live.Files
            .Where(f => string.Equals(f.Key, SaveSet.OptionFile, StringComparison.OrdinalIgnoreCase) || string.Equals(f.Key, SaveSet.AccountFile, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase);
        if (files.Count == 0)
            return null;
        LibrarySave save;
        lock (_lock)
            save = NewLocked(NewGameOrigin);
        if (!Store(save, live, files, false))
        {
            Discard(save);
            return null;
        }
        Changed?.Invoke();
        return save;
    }

    public void Discard(LibrarySave save)
    {
        lock (_lock)
        {
            if (save.Id == _active)
                return;
            _saves.Remove(save);
            WriteIndexLocked();
        }
        TryDelete(save.Folder);
        Changed?.Invoke();
    }

    public LibrarySave? Same(IReadOnlyDictionary<string, string> files)
    {
        lock (_lock)
            return _saves.FirstOrDefault(s => s.Files is { } mine && SaveSet.SameFiles(mine, files));
    }

    LibrarySave NewLocked(string origin)
    {
        var save = new LibrarySave(NewId(), DateTime.Now, origin);
        _saves.Add(save);
        Directory.CreateDirectory(save.Folder);
        WriteLocked(save);
        WriteIndexLocked();
        return save;
    }

    bool KeepsAhead(LibrarySave save, SaveSet set, string? port)
    {
        if (!save.HasCopy || port is null || save.CopiedFrom == port || save.Saved is not { } kept || save.PlayId is not { } id)
            return false;
        var mine = set.Slots.Where(s => s.PlayId == id && s.Saved is not null).ToList();
        if (mine.Count == 0 || mine.Max(s => s.Saved) >= kept)
            return false;
        lock (_lock)
            if (See(save, mine))
            {
                WriteLocked(save);
                _log.Write($"Saves: {port} holds {save.Id} at an earlier point than its copy, from {save.CopiedFrom}; the copy stays as it is");
            }
        return true;
    }

    public bool Behind(DateTime saved) => Active is { } active && active.CopiedFrom != PortName && active.Saved is { } kept && saved < kept;

    static bool See(LibrarySave save, IEnumerable<SaveSlot> slots)
    {
        var added = false;
        foreach (var slot in slots)
        {
            if (!save.Seen.TryGetValue(slot.Name, out var seen))
                save.Seen[slot.Name] = seen = new HashSet<string>(StringComparer.Ordinal);
            added |= seen.Add(slot.Hash);
        }
        return added;
    }

    public bool Refresh(LibrarySave save, SaveSet set, string? port, SaveSlot? at = null)
    {
        if (KeepsAhead(save, set, port))
            return true;
        if (!Store(save, set, set.Files, true, at, port))
            return false;
        Kept?.Invoke(save, set);
        return true;
    }

    static SaveSlot? Head(LibrarySave save, SaveSet set, SaveSlot? at) =>
        save.PlayId is { } mine
            ? set.Slots.Where(s => s.PlayId == mine && s.Saved is not null).MaxBy(s => s.Saved)
            : at ?? Written(set) ?? set.Newest;

    bool Store(LibrarySave save, SaveSet set, IReadOnlyDictionary<string, string> files, bool whole, SaveSlot? at = null, string? port = null)
    {
        if (save.Files is { } kept && SaveSet.SameFiles(kept, files))
            return true;
        var head = whole ? Head(save, set, at) : null;
        if (whole && save.PlayId is not null && head is null)
            return true;
        var staged = save.Copy + ".new";
        var old = save.Copy + ".old";
        try
        {
            TryDelete(staged);
            foreach (var (name, hash) in files)
            {
                var bytes = SaveFile.Load(Path.Combine(set.Folder, name));
                if (Sha256(bytes) != hash)
                {
                    TryDelete(staged);
                    _log.Write($"Saves: {set.Profile}'s {name} changed while it was copied; the copy waits for the next change");
                    return false;
                }
                var path = Path.Combine(staged, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
            foreach (var marker in RunJudge.Markers)
                if (Marked(set.Folder, marker) is { } found)
                    File.Copy(found, Path.Combine(staged, marker), true);
            if (whole && TriforceFiles.CardBeside(set.Folder) is { } card)
            {
                try
                {
                    File.Copy(card, Path.Combine(staged, TriforceFiles.CardName), true);
                }
                catch (IOException)
                {
                    if (File.Exists(Path.Combine(save.Copy, TriforceFiles.CardName)))
                        File.Copy(Path.Combine(save.Copy, TriforceFiles.CardName), Path.Combine(staged, TriforceFiles.CardName), true);
                }
            }
            TryDelete(old);
            if (Directory.Exists(save.Copy))
                Directory.Move(save.Copy, old);
            Directory.Move(staged, save.Copy);
            TryDelete(old);
        }
        catch (Exception e)
        {
            TryDelete(staged);
            _log.Write($"Saves: {save.Id}'s copy could not be written: {e.GetType().Name}: {e.Message}");
            return false;
        }
        lock (_lock)
        {
            save.Files = new Dictionary<string, string>(files, StringComparer.OrdinalIgnoreCase);
            save.Profile = set.Profile;
            save.Saved = head?.Saved;
            save.Place = head?.Caption.Place;
            save.PlayId = head?.PlayId;
            if (port is not null)
                save.Port = port;
            if (whole)
                See(save, set.Slots.Where(s => head?.PlayId is not { } id || s.PlayId == id));
            WriteLocked(save);
        }
        Changed?.Invoke();
        return true;
    }

    public void SetActive(string id)
    {
        lock (_lock)
        {
            if (_active == id)
                return;
            _active = id;
            WriteIndexLocked();
        }
        Changed?.Invoke();
    }

    public void Switched(string? shown)
    {
        lock (_lock)
        {
            _switched = shown;
            WriteIndexLocked();
        }
    }

    public string? TakeSwitched()
    {
        lock (_lock)
        {
            var shown = _switched;
            if (shown is null)
                return null;
            _switched = null;
            WriteIndexLocked();
            return shown;
        }
    }

    public void SetRun(LibrarySave save, RunInfo? run)
    {
        lock (_lock)
        {
            save.Run = run;
            WriteLocked(save);
        }
    }

    public string? Rename(LibrarySave save, string name)
    {
        name = name.Trim();
        if (name.Length > NameLimit)
            return $"A name holds at most {NameLimit} characters.";
        if (name.Any(char.IsControl))
            return "A name cannot hold control characters.";
        lock (_lock)
        {
            save.Name = name.Length == 0 ? null : name;
            WriteLocked(save);
        }
        Changed?.Invoke();
        return null;
    }

    public string? Remove(LibrarySave save)
    {
        lock (_lock)
        {
            if (save.Id == _active)
                return "The save you play cannot be removed.";
        }
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(save.Folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception e)
        {
            return $"Its folder could not be moved to the Recycle Bin: {e.Message}";
        }
        lock (_lock)
        {
            _saves.Remove(save);
            WriteIndexLocked();
        }
        _log.Write($"Saves: {save.Id} was removed from the library");
        Changed?.Invoke();
        return null;
    }

    internal static string? Marked(string folder, string name) =>
        new[] { folder, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) }
            .OfType<string>()
            .Select(at => Path.Combine(at, name))
            .FirstOrDefault(File.Exists);

    void WriteIndexLocked()
    {
        var index = new JsonObject
        {
            ["active"] = _active,
            ["saves"] = new JsonArray(_saves.Select(s => (JsonNode?)JsonValue.Create(s.Id)).ToArray())
        };
        if (_switched is not null)
            index["switched"] = _switched;
        if (_placed.Count > 0)
            index["placed"] = new JsonObject(_placed.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)JsonValue.Create(Stamp(p.Value)))));
        Atomic(Index, index);
    }

    void WriteLocked(LibrarySave save)
    {
        var record = new JsonObject
        {
            ["name"] = save.Name,
            ["created"] = Stamp(save.Created),
            ["origin"] = save.Origin,
            ["profile"] = save.Profile,
            ["place"] = save.Place,
            ["saved"] = save.Saved is { } saved ? Stamp(saved) : null,
            ["seen"] = new JsonObject(save.Seen.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s =>
                KeyValuePair.Create(s.Key, (JsonNode?)new JsonArray(s.Value.Order(StringComparer.Ordinal).Select(h => (JsonNode?)JsonValue.Create(h)).ToArray()))))
        };
        if (save.Run is { } run)
            record["run"] = run.ToJson();
        if (save.PlayId is { } play)
            record["play_id"] = play;
        if (save.Port is not null)
            record["port"] = save.Port;
        if (save.Files is { } files)
            record["files"] = new JsonObject(files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Select(f => KeyValuePair.Create(f.Key, (JsonNode?)JsonValue.Create(f.Value))));
        Atomic(Path.Combine(save.Folder, SaveRecord), record);
    }

    void Atomic(string path, JsonObject record)
    {
        try
        {
            AtomicFile.Write(path, record.ToJsonString(Options));
        }
        catch (Exception e)
        {
            _log.Write($"Saves: {path} could not be written: {e.Message}");
        }
    }

    static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static string NewId()
    {
        const string Alphabet = "abcdefghijklmnopqrstuvwxyz234567";
        var bytes = RandomNumberGenerator.GetBytes(16);
        var chars = new char[26];
        for (var i = 0; i < chars.Length; i++)
        {
            var bit = i * 5;
            var value = 0;
            for (var b = 0; b < 5; b++, bit++)
                if (bit < 128 && (bytes[bit >> 3] >> (7 - (bit & 7)) & 1) == 1)
                    value |= 1 << (4 - b);
            chars[i] = Alphabet[value];
        }
        return new string(chars);
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    static string Stamp(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    static DateTime? Time(JsonNode? node) =>
        node?.GetValue<string>() is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? time.ToLocalTime()
            : null;
}
