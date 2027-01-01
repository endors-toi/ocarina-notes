using System.Collections.Concurrent;
using System.Globalization;

namespace OcarinaNotes;

public sealed class RunWatch : IDisposable
{
    static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);
    const string Backups = "save-backup";
    const string SaveFolder = "save";
    const int BackupDepth = 4;

    readonly Logger _log;
    readonly Config _config;
    readonly SaveLibrary _library;
    readonly GameData _data;
    readonly Installer _installer;
    readonly SaveTrail _trail;
    readonly ModCatalog _mods;
    readonly CheatWatch _cheats;
    readonly SemaphoreSlim _busy = new(1, 1);
    readonly System.Threading.Timer _timer;
    readonly object _lock = new();
    readonly Dictionary<string, IReadOnlyList<RunState>> _states = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, (DateTime Written, uint? PlayId)> _ids = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, string> _told = new(StringComparer.Ordinal);
    readonly Action<SaveSet> _liveChanged;
    (int Id, DateTime Started)? _game;
    bool _dirty = true;
    bool _waitedTold;
    bool _closing;

    public event Action<LibrarySave, RunInfo, RunInfo?>? Decided;

    public event Action? GameClosed;

    public RunWatch(Logger log, Config config, SaveLibrary library, LiveSave live, GameData data, Installer installer, SaveTrail trail)
    {
        _log = log;
        _config = config;
        _library = library;
        _data = data;
        _installer = installer;
        _trail = trail;
        _mods = new ModCatalog(log, () => config.GameFolder, () => config.Place.Mods, () => config.Files, () => config.TestMods);
        _cheats = new CheatWatch(log, Path.Combine(DataDir.Notes, "cheats.json"));
        _timer = new System.Threading.Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        _liveChanged = _ =>
        {
            lock (_lock)
            {
                _dirty = true;
            }
        };
        live.Changed += _liveChanged;
        library.Changed += Soon;
        Live = live;
    }

    LiveSave Live { get; }

    public ModCatalog Mods => _mods;

    public RunInfo? Current => _library.Active?.Run;

    public void Start()
    {
        _game = _installer.GameProcess(_config.GameFolder);
        _timer.Change(TimeSpan.Zero, Poll);
    }

    void Soon()
    {
        lock (_lock)
            _dirty = true;
    }

    public static int? FileOf(string folder, SaveTrail trail, int? process) =>
        process is { } id && trail.RunIdOf(id) is { } run ? GameSessions.FileOf(folder, run) : null;

    void Tick()
    {
        var game = _installer.GameProcess(_config.GameFolder);
        if (_config.OnTriforce && TriforceFiles.Playing(_config.GameFolder, FileOf(_config.GameFolder, _trail, game?.Id)))
            Live.Refresh();
        var started = game is not null && game != _game;
        if (game is { } playing && _cheats.Look(_config.Place, playing))
            Soon();
        if (game is null && _closing)
            GameClosed?.Invoke();
        _closing = game is null && _game is not null;
        _game = game;
        bool dirty;
        lock (_lock)
        {
            dirty = _dirty || started;
            _dirty = false;
        }
        if (dirty)
            _ = Task.Run(PassAsync);
    }

    async Task PassAsync()
    {
        if (!await _busy.WaitAsync(0))
        {
            lock (_lock)
                _dirty = true;
            return;
        }
        try
        {
            if (await _data.Loading is not { } table)
            {
                if (!_waitedTold)
                    _log.Write("Run: the game's table is not read, so no run is judged");
                _waitedTold = true;
                return;
            }
            var mods = _mods.Read();
            var active = _library.Active?.Id;
            var sessions = _cheats.Mark(_config.Place, GameSessions.Read(_config.Place, _game?.Id, _trail.Runs()));
            foreach (var save in _library.Saves)
            {
                if (!save.HasCopy)
                    continue;
                var mine = save.Id == active;
                var kept = save.Run;
                var full = mine || kept is null or { PlayId: null } or { Why: RunReason.RowsUnexplained };
                if (full)
                    Judge(save, table, mods, sessions, kept, mine);
            }
        }
        catch (Exception e)
        {
            _log.Write($"Run: judging the runs failed: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            _busy.Release();
        }
    }

    void Judge(LibrarySave save, GameDataTable table, IReadOnlyList<ModFolder> mods, IReadOnlyList<GameSession> sessions, RunInfo? kept, bool played)
    {
        var states = States(save, table);
        var id = save.PlayId ?? states.Where(s => s.Slot.Saved is not null).MaxBy(s => s.Slot.Saved)?.Slot.PlayId;
        var known = kept is not null && kept.PlayId == id ? kept : null;
        if (known is { ForGood: true })
            return;
        var evidence = new RunEvidence(states, sessions, played, Multiworld(save), mods, _mods.Facts, _mods.Rows, _mods.VanillaChests(), table) { PacksUnread = _config.Selected.Family == PortFamily.Profile };
        var (fresh, lines) = RunJudge.Decide(evidence, DateTime.Now);
        if (RunJudge.Settle(known, fresh) is { } run)
        {
            Apply(save, kept, run with { PlayId = id }, lines);
            return;
        }
        if (kept is not null)
            _library.SetRun(save, null);
        Tell(save, "why", states.Count == 0 ? [$"Run: {save.Id} has no saved state yet, so its run waits for the first"] : lines.Select(l => $"Run: {save.Id}: {l}").ToArray());
    }

    void Tell(LibrarySave save, string about, params string[] lines)
    {
        var text = string.Join("\n", lines);
        var key = $"{save.Id} {about}";
        if (_told.TryGetValue(key, out var told) && told == text)
            return;
        _told[key] = text;
        foreach (var line in lines)
            _log.Write(line);
    }

    void Apply(LibrarySave save, RunInfo? kept, RunInfo run, IReadOnlyList<string> lines)
    {
        if (kept is not null && kept.Kind == run.Kind && kept.Why == run.Why && kept.PlayId == run.PlayId && kept.SameSeed(run) && kept.Mods.SequenceEqual(run.Mods))
            return;
        foreach (var line in lines)
            _log.Write($"Run: {save.Id}: {line}");
        _library.SetRun(save, run);
        _log.Write($"Run: {save.Id} is {run.Told()}{(kept is null ? "" : $", was {kept.Told()}")}");
        Decided?.Invoke(save, run, kept);
    }

    bool Multiworld(LibrarySave save)
    {
        if (RunJudge.Markers.Any(m => SaveLibrary.Marked(save.Copy, m) is not null))
            return true;
        if (save.Id != _library.Active?.Id || Live.Current is not { } live)
            return false;
        var root = _config.Place.UserRoot;
        return RunJudge.Markers.Any(m => SaveLibrary.Marked(live.Folder, m) is not null || (root.Length > 0 && File.Exists(Path.Combine(root, m))));
    }

    public IReadOnlyList<SaveSlot> StatesOf(LibrarySave save)
    {
        IReadOnlyList<RunState>? known;
        lock (_lock)
            _states.TryGetValue(save.Id, out known);
        known ??= _data.Current is { } table ? States(save, table) : [];
        return known.Select(s => s.Slot).ToList();
    }

    IReadOnlyList<RunState> States(LibrarySave save, GameDataTable table)
    {
        var own = new List<SaveSlot>();
        try
        {
            own.AddRange(SaveSet.Read(save.Copy, table).Slots.Where(s => s.Saved is not null));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Tell(save, "copy", $"Run: {save.Id}'s copy could not be read: {e.Message}");
        }
        var newest = own.Where(s => save.PlayId is not { } mine || s.PlayId == mine).MaxBy(s => s.Saved);
        var id = newest?.PlayId;
        var slots = own.Where(s => ReferenceEquals(s, newest) || (id is not null && s.PlayId == id)).DistinctBy(s => s.Hash).ToDictionary(s => s.Hash, StringComparer.Ordinal);
        var files = slots.Keys.ToDictionary(h => h, _ => new HashSet<int>(), StringComparer.Ordinal);
        var mine = slots.Count;
        if (newest is not null && save.Profile is { Length: > 0 } profile && _config.GameFolder.Length > 0)
        {
            var others = _library.Saves.Where(s => s.Id != save.Id).ToList();
            foreach (var (number, sets) in Sets(profile))
            {
                foreach (var set in sets)
                    foreach (var folder in SaveSet.SlotFolders(set))
                    {
                        if (id is null || Found(folder, table, id.Value) is not { Saved: not null } slot)
                            continue;
                        if (files.TryGetValue(slot.Hash, out var at))
                        {
                            at.Add(number);
                            continue;
                        }
                        if (slot.Saved > newest.Saved || others.Any(o => o.HasSeen(slot.Hash)))
                            continue;
                        slots[slot.Hash] = slot;
                        files[slot.Hash] = [number];
                    }
            }
        }
        var states = slots.Select(s => new RunState(s.Value, files[s.Key])).ToList();
        Tell(save, "states", $"Run: {save.Id}: play data {(id is { } play ? play.ToString(CultureInfo.InvariantCulture) : "without an id")}, {mine} slot(s) of its own and {states.Count - mine} earlier state(s) with the same id");
        lock (_lock)
            _states[save.Id] = states;
        return states;
    }

    IEnumerable<(int Number, List<string> Sets)> Sets(string profile)
    {
        var place = _config.Place;
        if (place.Port != Port.Triforce)
        {
            var sets = new List<string> { Path.Combine(place.SaveRoot, profile) };
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = BackupDepth, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var backups in place.Backups.Where(Directory.Exists))
                sets.AddRange(Directory.EnumerateDirectories(backups, profile, options).Where(SaveSet.IsSave));
            yield return (1, sets);
            yield break;
        }
        for (var number = 1; number <= TriforceFiles.Count; number++)
        {
            var root = TriforceFiles.RootOf(_config.GameFolder, number);
            var backups = Path.Combine(root, Backups, profile);
            var sets = new List<string> { Path.Combine(root, SaveFolder, profile) };
            if (Directory.Exists(backups))
                sets.AddRange(Directory.EnumerateDirectories(backups));
            yield return (number, sets);
        }
    }

    SaveSlot? Found(string folder, GameDataTable table, uint id)
    {
        var path = Path.Combine(folder, SaveSlot.ProgressFile);
        try
        {
            if (!File.Exists(path))
                return null;
            var written = File.GetLastWriteTimeUtc(path);
            if (_ids.TryGetValue(path, out var known) && known.Written == written && known.PlayId != id)
                return null;
            var slot = SaveSlot.Read(folder, table);
            _ids[path] = (written, slot.PlayId);
            return slot.PlayId == id ? slot : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Live.Changed -= _liveChanged;
        _library.Changed -= Soon;
    }
}
