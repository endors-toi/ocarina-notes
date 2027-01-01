namespace OcarinaNotes;

public sealed class SaveKeeper : IDisposable
{
    readonly Logger _log;
    readonly SaveLibrary _library;
    readonly LiveSave _live;
    readonly GameData _data;
    readonly Installer _installer;
    readonly Config _config;
    readonly object _lock = new();
    string? _told;
    bool _switching;
    (LibrarySave Save, string Why)? _pending;

    public event Action<LibrarySave, string>? Switch;

    public SaveKeeper(Logger log, SaveLibrary library, LiveSave live, GameData data, Installer installer, Config config)
    {
        _log = log;
        _library = library;
        _live = live;
        _data = data;
        _installer = installer;
        _config = config;
        _told = library.Told;
        live.Changed += Follow;
        if (live.Current is { } set)
            Follow(set);
    }

    public SaveLibrary Library => _library;

    public Config Config => _config;

    public string? Recognised { get; private set; }

    public ISavePort Selected => SelectedFor(TriforceFiles.EffectiveRoot(_config.Triforce));

    public ISavePort SelectedFor(string root) => new TriforceSaves(_installer, _config.Triforce, root);

    string Followed => _config.Selected.Name;

    public bool Busy
    {
        get
        {
            if (!Monitor.TryEnter(_lock))
                return true;
            Monitor.Exit(_lock);
            return false;
        }
    }

    void Follow(SaveSet set)
    {
        try
        {
            lock (_lock)
            {
                if (_switching || set.Problems.Count > 0 || SaveLibrary.InLibrary(set.Folder))
                    return;
                if (set.Newest is null)
                    return;
                var recognised = _library.Recognise(set);
                var active = _library.Active;
                if (recognised.Save is not null && _library.Awaits(set))
                    return;
                if (recognised.Save is null)
                {
                    if (active is { HasCopy: false })
                    {
                        _library.Refresh(active, set, Followed, recognised.At);
                        Tell($"Saves: the live save {set.Profile} becomes {active.Id}'s");
                        return;
                    }
                    var added = _library.Add(set, $"Port {Followed}", null, Followed, recognised.At);
                    if (added is null)
                        return;
                    _log.Write($"Saves: the live save is new to the library ({recognised.Rule}); it is kept as {added.Id}");
                    Begin(added, "a new save");
                    return;
                }
                Recognised = recognised.Save.Id;
                Tell($"Saves: the live save is {recognised.Save.Id} ({recognised.Save.Shown(null)}), by {recognised.Rule}");
                if (recognised.Save.Id == active?.Id)
                {
                    _library.Refresh(recognised.Save, set, Followed);
                    return;
                }
                Begin(recognised.Save, $"recognised by {recognised.Rule}");
            }
        }
        catch (Exception e)
        {
            _log.Write($"Saves: following the live save failed: {e.GetType().Name}: {e.Message}");
        }
    }

    public bool NewGameBegan()
    {
        lock (_lock)
        {
            if (_switching)
                return true;
            if (_library.Active is not { HasCopy: true, Fresh: false })
                return false;
            Begin(_library.BeginNewGame(), "a new game the player started");
            return true;
        }
    }

    public void Took(SaveSlot slot)
    {
        lock (_lock)
        {
            if (_switching || _library.Active is not { } active || slot.PlayId is not { } id || active.PlayId == id)
                return;
            var holder = _library.Holding(slot);
            if (holder is null && _live.Current is { } set && _library.Recognise(set).Save is { } recognised && recognised.PlayId == id)
                holder = recognised;
            if (holder is null && _library.Saves.All(s => s.PlayId != id))
                return;
            if (holder is null)
            {
                Tell($"Saves: {slot.Name} of play data id {id} is held by more than one save in the library, and nothing on disk tells them apart; the save played stays {active.Id}");
                return;
            }
            if (holder.Id != active.Id)
                Begin(holder, $"the game loaded {slot.Name}, of play data id {id}");
        }
    }

    public void GameClosed()
    {
        lock (_lock)
        {
            if (_switching || _library.Active is not { Begun: true } || _live.Current is not { } set)
                return;
            if (_library.Recognise(set).Save is { } before)
                Begin(before, "the new game was never saved");
        }
    }

    void Begin(LibrarySave save, string why)
    {
        _switching = true;
        _log.Write($"Saves: switching to {save.Id}, {why}");
        Switch?.Invoke(save, why);
    }

    public void BeginPending()
    {
        (LibrarySave Save, string Why)? pending;
        lock (_lock)
        {
            pending = _pending;
            _pending = null;
        }
        if (pending is { } waiting)
            Begin(waiting.Save, waiting.Why);
    }

    void Tell(string line)
    {
        if (line == _told)
            return;
        _told = line;
        _log.Write(line);
    }

    public bool Plays(TriforceFile file) =>
        TriforceFiles.SameRoot(file.Root, TriforceFiles.EffectiveRoot(_config.Triforce));

    public bool Restarts(TriforceFile file) => _config.OnTriforce && Plays(file);

    public string? Put(LibrarySave save, TriforceFile file, Action<int, int, string?>? progress = null)
    {
        lock (_lock)
        {
            var port = SelectedFor(file.Root);
            if (Ready(port, "load a save to Triforce") is { } refused)
                return refused;
            progress?.Invoke(0, 0, "Looking through Triforce's files…");
            if (InAnotherFile(save, file) is { } other)
                return $"{save.Shown(null)} is already in {other.Name}. A save sits in one file at a time.";
            var plays = Restarts(file);
            var (keptRefusal, _, owner) = KeepLive(port, plays, progress);
            if (keptRefusal is not null)
                return keptRefusal;
            if (owner?.Id == save.Id)
                return $"{save.Shown(null)} is already in {file.Name}.";
            if (port.Put(save, progress) is { } putRefusal)
            {
                _log.Write($"Saves: putting {save.Id} in Triforce's {Path.GetFileName(port.Root)} was refused: {putRefusal}");
                return putRefusal;
            }
            _library.Placed(port.Root);
            _log.Write($"Saves: {save.Id} is in Triforce's {Path.GetFileName(port.Root)}{(owner is null ? "" : $", in place of {owner.Id}")}");
            if (plays)
            {
                _switching = true;
                _pending = (save, $"put in {file.Name}, the file Triforce plays");
            }
            return null;
        }
    }

    public string? PlayNext(TriforceFile file)
    {
        if (_installer.GameRunningAt(_config.Triforce))
            return "Close the game to choose the file it plays.";
        if (SaveSet.ProfileIn(Path.Combine(file.Root, "save")) is null)
            return $"{file.Name} holds no save yet: load one into it first.";
        if (TriforceFiles.SetCurrent(_config.Triforce, file.Number) is { } refused)
            return refused;
        _log.Write($"Saves: Triforce plays {file.Name} ({Path.GetFileName(file.Root)}) at its next start");
        _live.Refresh();
        return null;
    }

    public (LibrarySave? Save, string? Refused) NewGame()
    {
        lock (_lock)
        {
            SaveSet? options = null;
            if (Selected.Live() is { } folder)
            {
                try
                {
                    var current = SaveSet.Read(folder, _data.Current);
                    if (current.Problems.Count == 0)
                        options = current;
                }
                catch (Exception e)
                {
                    _log.Write($"Saves: the options for a new game could not be read: {e.Message}");
                }
            }
            if (options is null)
                return (null, "Triforce has no save yet: start the game once, then start a new game.");
            if (_library.AddNewGame(options) is not { } fresh)
                return (null, "The new game could not be prepared in the library.");
            _log.Write($"Saves: {fresh.Id} is a new game, from the options of the save Triforce plays");
            return (fresh, null);
        }
    }

    LibrarySave? HolderIn(string root)
    {
        if (SaveSet.ProfileIn(Path.Combine(root, "save")) is not { } folder)
            return null;
        try
        {
            var set = SaveSet.Read(folder, null);
            return set.Problems.Count == 0 ? _library.Holder(set, Port.Triforce.Name) : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    TriforceFile? InAnotherFile(LibrarySave save, TriforceFile target)
    {
        foreach (var file in TriforceFiles.All(_config.Triforce))
            if (file.Number != target.Number && HolderIn(file.Root)?.Id == save.Id)
                return file;
        return null;
    }

    string? Ready(ISavePort port, string what)
    {
        if (_switching)
            return "Ocarina Notes is already switching saves.";
        if (!port.CanTake)
            return $"Ocarina Notes does not write saves into {port.Name}.";
        if (port.Running())
            return $"Close the game to {what}.";
        return null;
    }

    (string? Refused, SaveSet? Live, LibrarySave? Owner) KeepLive(ISavePort port, bool plays, Action<int, int, string?>? progress = null)
    {
        progress?.Invoke(0, 0, "Keeping the save already there…");
        if (port.Live() is not { } liveFolder)
            return (null, null, null);
        SaveSet live;
        try
        {
            live = SaveSet.Read(liveFolder, _data.Current);
        }
        catch (Exception e)
        {
            return ($"The save already there could not be read, so it was not replaced: {e.Message}", null, null);
        }
        if (live.Problems.Count > 0)
            return ($"The save already there could not be read whole, so it was not replaced: {live.Problems[0]}", null, null);
        if (live.Newest is null)
            return (null, live, _library.Holder(live, port.Name));
        var owner = _library.Holder(live, port.Name) ?? (plays ? _library.Recognise(live).Save : null);
        if (owner is null)
        {
            owner = _library.Add(live, $"Port {port.Name}", null, port.Name);
            if (owner is null)
                return ("The save already there could not be kept first, so it was not replaced.", null, null);
            _log.Write($"Saves: before the put, the save in Triforce's {Path.GetFileName(port.Root)} was kept as {owner.Id}");
        }
        else if (!_library.Refresh(owner, live, port.Name))
            return ("The save already there could not be kept first, so it was not replaced.", null, null);
        return (null, live, owner);
    }

    public (LibrarySave? Save, string Said) Import(string folder, string origin)
    {
        if (FolderSaves.Find(folder) is not { } found)
            return (null, "No save was found in that folder.");
        SaveSet set;
        try
        {
            set = SaveSet.Read(found, _data.Current);
        }
        catch (Exception e)
        {
            return (null, $"The save could not be read: {e.Message}");
        }
        if (set.Problems.Count > 0)
            return (null, $"The save could not be read whole: {set.Problems[0]}");
        if (set.Slots.Count == 0)
            return (null, "That folder holds no slot of the game.");
        if (_library.Same(set.Files) is { } same)
            return (same, "Already in your library.");
        var added = _library.Add(set, origin, null, null);
        if (added is null)
            return (null, "The save could not be copied into the library.");
        _log.Write($"Saves: {found} was imported as {added.Id}");
        return (added, "Imported.");
    }

    public void Dispose() => _live.Changed -= Follow;
}
