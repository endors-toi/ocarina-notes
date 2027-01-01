using System.Diagnostics;
using System.Globalization;

namespace OcarinaNotes;

public sealed record SlotGlance(string Name, DateTime? Saved, string? Place, bool Manual, Bitmap? Picture);

public sealed record SaveGlance(DateTime? Saved, string? Place, int? Life, int? MaxLife, int? Rupees, int? Tokens, long? Seconds, ProgressReading? Progress, Bitmap? Picture, IReadOnlyList<SlotGlance> Slots)
{
    public void Dispose()
    {
        Picture?.Dispose();
        foreach (var slot in Slots)
            slot.Picture?.Dispose();
    }
}

public sealed record FileView(TriforceFile File, bool Empty, SaveGlance? Glance, LibrarySave? Holder, bool Unread);

public sealed class SavesView : JournalPageView
{
    static readonly TimeSpan RunningEvery = TimeSpan.FromSeconds(2);

    readonly SaveKeeper _keeper;
    readonly GameData _data;
    readonly Logger _log;
    readonly MessageNames _names;
    readonly Action<Notice> _notice;
    readonly Func<double> _played;
    readonly KitCard _card;
    readonly SavesList _list;
    readonly object _lock = new();
    readonly Dictionary<string, (string Key, SaveGlance? Glance)> _glances = new(StringComparer.Ordinal);
    readonly HashSet<string> _loading = new(StringComparer.Ordinal);
    readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, long> _banked = new(StringComparer.Ordinal);
    IReadOnlyList<FileView> _files = Array.Empty<FileView>();
    IReadOnlyDictionary<string, IReadOnlyList<string>> _live = new Dictionary<string, IReadOnlyList<string>>();
    string? _filesKey;
    bool _filesReading;
    DateTime _checked = DateTime.MinValue;
    bool _checking;

    public SavesView(SaveKeeper keeper, GameData data, MessageNames names, StudioArt studio, string? switched, Func<double> played, Logger log, Action<Notice> notice)
    {
        _keeper = keeper;
        _played = played;
        _data = data;
        _log = log;
        _names = names;
        _notice = notice;
        _list = new SavesList(this, names, studio);
        if (switched is not null)
            _list.Message = $"Switched to {switched}.";
        _card = new KitCard("Your saves", _list);
        _card.HeaderAction("Import", OpenImport).Glyph = KitGlyph.Import;
        Controls.Add(_card);
        keeper.Library.Changed += LibraryChanged;
        data.Ready += LibraryChanged;
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate(true);
        });
    }

    internal SaveKeeper Keeper => _keeper;

    internal double Played() => _played();

    internal ISavePort Port => _keeper.Selected;

    internal bool HasTriforce => _keeper.Config.HasTriforce;

    internal IReadOnlyList<string> PortsOf(LibrarySave save) => _live.TryGetValue(save.Id, out var ports) ? ports : Array.Empty<string>();

    IReadOnlyList<Followed> OtherPorts() => _keeper.Config.KnownPorts().Where(k => k.Port != OcarinaNotes.Port.Triforce && k.Port.Matches(k.Folder)).ToList();

    internal bool Running { get; private set; }

    internal IReadOnlyList<FileView> Files => _files;

    internal TriforceFile? FileOf(LibrarySave save) => _files.FirstOrDefault(f => f.Holder?.Id == save.Id)?.File;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        _card.Bounds = new Rectangle(0, 0, Width, Height);
    }

    internal long Banked(LibrarySave save)
    {
        if (!_banked.TryGetValue(save.Id, out var banked))
            _banked[save.Id] = banked = Wallet.Banked(save.Folder);
        return banked;
    }

    public override void Entering()
    {
        _banked.Clear();
        _checked = DateTime.MinValue;
        Tick();
        _list.Refill();
    }

    public override void Tick()
    {
        if (IsDisposed || _checking || DateTime.Now - _checked < RunningEvery)
            return;
        _checked = DateTime.Now;
        _checking = true;
        var port = Port;
        var here = HasTriforce;
        var folder = here ? port.Folder : "";
        var others = OtherPorts();
        Task.Run(() =>
        {
            bool running;
            string key;
            try
            {
                running = here && port.Running();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                running = false;
            }
            try
            {
                key = $"{FilesKey(folder)}#{string.Join("|", others.Select(o => Stamp(PortPlace.Of(o.Port, o.Folder).SaveRoot)))}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                key = "";
            }
            Post(() =>
            {
                _checking = false;
                if (key != _filesKey)
                    ReadFiles(key);
                if (running == Running)
                    return;
                Running = running;
                _list.Invalidate();
            });
        });
    }

    static string FilesKey(string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return "";
        var parts = new List<string> { TriforceFiles.Current(folder).ToString(CultureInfo.InvariantCulture) };
        for (var number = 1; number <= TriforceFiles.Count; number++)
        {
            var save = Path.Combine(TriforceFiles.RootOf(folder, number), "save");
            parts.Add(Stamp(save));
        }
        return string.Join("|", parts);
    }

    static string Stamp(string save) => !Directory.Exists(save)
        ? "-"
        : string.Join(",", Directory.EnumerateDirectories(save).Select(d => $"{Path.GetFileName(d)}@{Directory.GetLastWriteTimeUtc(d).Ticks}"));

    IReadOnlyDictionary<string, IReadOnlyList<string>> LiveIn(IReadOnlyList<Followed> others)
    {
        var live = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (port, at) in others)
        {
            try
            {
                if (SaveSet.ProfileIn(PortPlace.Of(port, at).SaveRoot) is not { } profile)
                    continue;
                var set = SaveSet.Read(profile, null);
                if (set.Problems.Count == 0 && _keeper.Library.Holder(set, port.Name) is { } holder)
                    live[holder.Id] = live.GetValueOrDefault(holder.Id, Array.Empty<string>()).Append(port.Name).ToList();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _log.Write($"Saves: the save in {port.Name} could not be read: {e.Message}");
            }
        }
        return live;
    }

    void ReadFiles(string key)
    {
        if (_filesReading)
            return;
        _filesReading = true;
        var folder = HasTriforce ? Port.Folder : "";
        var others = OtherPorts();
        var table = _data.Current;
        Task.Run(() =>
        {
            var views = new List<FileView>();
            if (!string.IsNullOrEmpty(folder))
                foreach (var file in TriforceFiles.All(folder))
                {
                    if (SaveSet.ProfileIn(Path.Combine(file.Root, "save")) is not { } profile)
                    {
                        views.Add(new FileView(file, true, null, null, false));
                        continue;
                    }
                    try
                    {
                        var set = SaveSet.Read(profile, table);
                        if (set.Problems.Count > 0)
                        {
                            views.Add(new FileView(file, false, null, null, true));
                            continue;
                        }
                        var holder = _keeper.Library.Holder(set, "Triforce");
                        if (holder is null && set.Newest is { } newest && !_keeper.Restarts(file) && _added.Add($"{file.Root}|{newest.Hash}"))
                        {
                            holder = _keeper.Library.Add(set, "Port Triforce", null, "Triforce");
                            _log.Write(holder is null
                                ? $"Saves: the save in {file.Name} could not be added to the library"
                                : $"Saves: the save in {file.Name} was new to the library; it is kept as {holder.Id}");
                        }
                        views.Add(new FileView(file, false, Read(set, table), holder, false));
                    }
                    catch (Exception e)
                    {
                        _log.Write($"Saves: {file.Name}'s save could not be read: {e.GetType().Name}: {e.Message}");
                        views.Add(new FileView(file, false, null, null, true));
                    }
                }
            var live = LiveIn(others);
            void Drop(IEnumerable<FileView> dropped)
            {
                foreach (var view in dropped)
                    view.Glance?.Dispose();
            }
            if (!Post(() =>
            {
                _filesReading = false;
                var old = _files;
                _files = views;
                _live = live;
                _filesKey = key;
                Drop(old);
                _list.Refill();
            }))
                Drop(views);
        });
    }

    public override void ArtChanged() => _list.Invalidate();

    void LibraryChanged() => Post(() =>
    {
        _banked.Clear();
        _filesKey = null;
        _checked = DateTime.MinValue;
        Tick();
        _list.Refill();
    });

    internal SaveGlance? Glance(LibrarySave save)
    {
        var key = $"{save.Saved:O}|{string.Join(",", save.Files?.Values.Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>())}|{_data.Current is not null}";
        lock (_lock)
        {
            if (_glances.TryGetValue(save.Id, out var known) && known.Key == key)
                return known.Glance;
            if (!_loading.Add(save.Id))
                return known.Glance;
        }
        var table = _data.Current;
        Task.Run(() =>
        {
            SaveGlance? glance = null;
            try
            {
                glance = Read(save, table);
            }
            catch (Exception e)
            {
                _log.Write($"Saves: {save.Id}'s glance could not be read: {e.GetType().Name}: {e.Message}");
            }
            SaveGlance? old;
            lock (_lock)
            {
                _loading.Remove(save.Id);
                old = _glances.TryGetValue(save.Id, out var known) ? known.Glance : null;
                _glances[save.Id] = (key, glance);
            }
            if (!Post(() =>
            {
                old?.Dispose();
                _list.Refill();
            }))
                old?.Dispose();
        });
        return null;
    }

    static SaveGlance? Read(LibrarySave save, GameDataTable? table) => save.HasCopy ? Read(SaveSet.Read(save.Copy, table), table) : null;

    internal static SaveGlance? Read(SaveSet set, GameDataTable? table)
    {
        if (set.Newest is not { } newest)
            return null;
        ProgressReading? progress = null;
        if (table is not null)
        {
            var lists = SaveProgress.Of(newest, table);
            progress = GameProgress.Of(newest.Saved ?? DateTime.Now, key => lists.Lists.GetValueOrDefault(key));
        }
        var seconds = newest.Totals() is { } totals && totals.TryGetValue("playtime_total", out var played) ? played : (long?)null;
        var slots = set.Slots.OrderBy(s => s.Index).Select(s => new SlotGlance(s.Name, s.Saved, s.Caption.Place, s.Manual, Picture(s.Picture()))).ToList();
        var caption = newest.Caption;
        return new SaveGlance(newest.Saved, caption.Place, caption.Life, caption.MaxLife, caption.Rupees, caption.Tokens, seconds, progress, Picture(newest.Picture()), slots);
    }

    static Bitmap? Picture(byte[]? jpeg)
    {
        if (jpeg is not { Length: > 0 })
            return null;
        try
        {
            using var stream = new MemoryStream(jpeg);
            using var image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    internal string Holds(FileView view)
    {
        if (view.Empty)
            return "Empty";
        if (view.Unread)
            return "A save that could not be read";
        if (view.Holder is { } holder)
            return holder.Shown(_names);
        if (view.Glance?.Place is { } place)
            return _names.Location(place) ?? place;
        return view.Glance is null ? "A new game" : "A save";
    }

    internal void Put(LibrarySave save)
    {
        if (Running)
        {
            _list.Message = "Close the game to load a save to Triforce.";
            return;
        }
        var shown = save.Shown(_names);
        if (AskFile($"Loading: {shown}", $"Choose the file {shown} goes into. The game finds it there at once, and the save already in that file stays in your library.{Beyond(save)}") is not { } file)
            return;
        string? refused;
        try
        {
            refused = KitProgress.Run(FindForm(), "Loading to Triforce", $"Loading {shown} into {file.Name}…", report => _keeper.Put(save, file, report));
        }
        catch (Exception e)
        {
            refused = $"The save was not loaded: {e.Message}";
        }
        _filesKey = null;
        if (refused is not null)
        {
            _list.Message = refused;
            _keeper.BeginPending();
            return;
        }
        if (_keeper.Plays(file) || file.Current)
        {
            _list.Message = $"{shown} is in {file.Name}, the file Triforce plays.{(_keeper.Restarts(file) ? " Ocarina Notes restarts onto it." : "")}";
            _keeper.BeginPending();
            return;
        }
        var playing = _files.FirstOrDefault(f => _keeper.Plays(f.File))?.File.Name ?? "another file";
        _list.Message = $"{shown} is in {file.Name}. Triforce still plays {playing} until you select {file.Name}.";
        if (KitPrompt.Choose(FindForm(), $"Select {file.Name}?", "When a save is selected, Triforce will play that file at its next start.", "Not now", $"Select {file.Name}") == 0)
            PlayNext(file);
        _keeper.BeginPending();
    }

    string Beyond(LibrarySave save)
    {
        try
        {
            return TriforceSaves.UnlistedLine(SaveSet.Read(save.Copy, null), _names.Location) is { } line ? $"\n\n{line}" : "";
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    internal void PlayNext(TriforceFile file)
    {
        var refused = _keeper.PlayNext(file);
        _filesKey = null;
        _list.Message = refused ?? $"Triforce plays {file.Name} at its next start.{(_keeper.Config.OnTriforce ? " Ocarina Notes restarts onto its save." : "")}";
    }

    TriforceFile? AskFile(string heading, string intro)
    {
        var files = _files.Count > 0 ? _files : TriforceFiles.All(Port.Folder).Select(f => new FileView(f, !f.Exists, null, null, false)).ToList();
        return SaveFilePicker.Ask(FindForm(), heading, intro, files, Holds, _keeper.Plays);
    }

    internal void Export(LibrarySave save)
    {
        if (Running)
        {
            _list.Message = "Close the game to export a save.";
            return;
        }
        using var dialog = new FolderBrowserDialog { Description = "Choose where the save goes. A folder carrying its name will hold the save inside it, ready to copy into any port.", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var shown = save.Shown(_names);
        var chosen = dialog.SelectedPath;
        string? refused;
        string? written;
        try
        {
            (refused, written) = KitProgress.Run(FindForm(), "Exporting save", $"Exporting {shown} to {chosen}…", report =>
            {
                var refused = FolderSaves.Export(save, shown, chosen, out var written, report);
                return (refused, written);
            });
        }
        catch (Exception e)
        {
            refused = $"The save could not be exported: {e.Message}";
            written = null;
        }
        _list.Message = refused ?? $"Exported to {written}.";
        if (refused is null)
        {
            _log.Write($"Saves: {save.Id} was exported to {written}");
            _notice(new Notice("Saves", "Save exported", written, Kit.Gold, false, null, () => OpenFolder(written)));
        }
        else
            _notice(new Notice("Saves", "Export failed", refused, Kit.Alert, false));
    }

    void OpenFolder(string? folder)
    {
        if (folder is null)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _log.Write($"Saves: the exported folder {folder} could not be opened: {e.Message}");
        }
    }

    internal void Remove(LibrarySave save, string shown)
    {
        var file = FileOf(save);
        var text = file is null
            ? $"{shown} and everything Ocarina Notes kept for it go to the Recycle Bin."
            : $"{shown} and everything Ocarina Notes kept for it go to the Recycle Bin. Its save stays in {file.Name}.";
        if (KitPrompt.Choose(FindForm(), "Remove this save?", text, "Keep it", "Remove") != 0)
            return;
        _list.Message = _keeper.Library.Remove(save) ?? $"Removed {shown}. Its folder is in the Recycle Bin.";
    }

    internal string? Rename(LibrarySave save, string name) => _keeper.Library.Rename(save, name);

    internal void NewGame()
    {
        var (fresh, refused) = _keeper.NewGame();
        if (fresh is null)
        {
            _list.Message = refused ?? "The new game could not be prepared.";
            return;
        }
        _list.Message = $"{fresh.Shown(_names)} is in your library. Load it to Triforce to play it.";
        if (!Running)
            Put(fresh);
    }

    void OpenImport()
    {
        if (SaveImport.Ask(FindForm(), _keeper, _data, _names, _keeper.Config) is not { } request)
            return;
        Import(request.Folder, request.Origin);
    }

    void Import(string folder, string origin)
    {
        _list.Message = "Importing…";
        Task.Run(() =>
        {
            var (_, said) = _keeper.Import(folder, origin);
            Post(() => _list.Message = said);
        });
    }

    bool Post(Action act)
    {
        if (IsDisposed || !IsHandleCreated)
            return false;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    act();
            });
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _keeper.Library.Changed -= LibraryChanged;
            _data.Ready -= LibraryChanged;
            lock (_lock)
            {
                foreach (var (_, (_, glance)) in _glances)
                    glance?.Dispose();
                _glances.Clear();
            }
            foreach (var view in _files)
                view.Glance?.Dispose();
            _files = Array.Empty<FileView>();
        }
        base.Dispose(disposing);
    }
}
