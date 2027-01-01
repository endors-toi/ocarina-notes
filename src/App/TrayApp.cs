using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed class TrayApp : ApplicationContext
{
    public const string ShowEvent = @"Local\OcarinaNotes.Show";
    public const string SwitchFlag = "--switched";
    public const string PortFlag = "--port";

    readonly Config _config;
    readonly Logger _log;
    readonly Installer _installer;
    readonly StatusService _service;
    readonly Standin _standin;
    readonly CaptureKeeper _keeper;
    readonly MessageNames _names;
    readonly HistoryNames _history;
    readonly GameData _gameData;
    readonly LiveSave _live;
    readonly SaveTotals _totals;
    readonly SaveTrail _trail;
    readonly SaveLibrary _library;
    readonly SaveKeeper _saves;
    readonly RunWatch _runs;
    readonly PlayLogKeeper _playLog;
    readonly SceneData _scenes;
    readonly MapCatalog _maps;
    readonly QuizRecord _quiz;
    readonly AmiiboWatch _amiibo;
    readonly OcarinaSound _sound;
    readonly Compositions _compositions;
    readonly BgmGraph? _bgm;
    readonly Jukebox? _jukebox;
    readonly JukeboxArt? _jukeboxArt;
    readonly GameAudio _gameAudio;
    readonly MediaKeys? _keys;
    readonly WorldService _world;
    readonly AppServices _app;
    readonly PhotoAutoDecorate _decorate;
    readonly UninstallFlow _uninstall;
    readonly ToolStripMenuItem _music;
    LinkWatch? _where;
    readonly KitArt _art;
    readonly Thread _worker;
    readonly NotifyIcon _icon;
    readonly Notices _notices;
    readonly TabBlock? _tab;
    readonly TimelineNews _news;
    readonly ToolStripMenuItem _statusItem;
    readonly ToolStripMenuItem _updateItem;
    readonly Updater _updater;
    readonly HashSet<string> _announced = new();
    readonly ToolStripMenuItem _startWithWindows;
    readonly SynchronizationContext _ui;
    readonly EventWaitHandle? _show;
    readonly RegisteredWaitHandle? _showWait;
    readonly EventWaitHandle? _uninstallAsked;
    readonly RegisteredWaitHandle? _uninstallWait;
    bool _cheatMode;
    SettingsView? _settings;
    JournalForm? _journal;
    Tuple<MapCatalogData, IReadOnlyList<uint>>? _asked;
    string _status = "Starting…";
    Connection _connection = Connection.Starting;
    string? _switchedTo;
    bool? _ocarinaHad;
    bool _quitting;
    int _learned;
    string? _held;
    string? _moving;

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr window);

    public TrayApp(Config config, Logger log, bool openJournal, SaveLibrary library, SaveTrail trail, KitArt? art = null)
    {
        _config = config;
        _log = log;
        _library = library;
        _notices = new Notices(() => config.NoticeSeconds > 0 ? TimeSpan.FromSeconds(config.NoticeSeconds) : null);
        _cheatMode = config.CheatMode;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _installer = new Installer(config, log);
        _names = new MessageNames(log, config.Files, () => config.Place.Language, ClerkCast.GameLines);
        if (Quests.Check() is { } problem)
            log.Write($"Progress names: {problem}");
        _history = new HistoryNames(log, config.Files);
        Task.Run(_history.Warm);
        _gameData = new GameData(log, config.Files);
        _live = new LiveSave(log, config.Place, _gameData);
        _trail = trail;
        _totals = new SaveTotals(log, _live, null, () => library.Active?.PlayId, library.Behind);
        _saves = new SaveKeeper(log, library, _live, _gameData, _installer, config);
        _saves.Switch += (save, why) => _ui.Post(_ => SwitchTo(save), null);
        _runs = new RunWatch(log, config, library, _live, _gameData, _installer, _trail);
        _runs.GameClosed += _saves.GameClosed;
        _scenes = new SceneData(log, config.Files);
        _maps = new MapCatalog(log, config.Files);
        _bgm = Features.Jukebox ? new BgmGraph(log, config.Files) : null;
        _art = art ?? new KitArt(log, config.Files);

        _statusItem = new ToolStripMenuItem(_status) { Enabled = false };
        _updateItem = new ToolStripMenuItem("", null, (_, _) => OpenJournal(JournalPage.Settings)) { Visible = false };
        _startWithWindows = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true, Checked = config.StartWithWindows };
        _startWithWindows.CheckedChanged += (_, _) => SetStartWithWindows(_startWithWindows.Checked);

        _music = new ToolStripMenuItem("Play music", null, (_, _) => _jukebox?.PlayPause()) { Visible = false };
        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application,
            Text = "Ocarina Notes",
            ContextMenuStrip = Menu(),
            Visible = true
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenJournal();
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenJournal();
        };

        ApplyAutostart();
        Updater.Cleanup(log);
        _installer.SyncSettings();
        _updater = new Updater(config, log);
        _updater.Changed += () => _ui.Post(_ => UpdateChanged(), null);

        _standin = new Standin(config, log, _installer.AnyGameRunning, _live, _gameData, _trail, library.Active is { Begun: true } begun ? begun.Created : null);
        _standin.Map.Game.NewGame = _saves.NewGameBegan;
        _standin.Map.Game.Took += _saves.Took;
        _standin.Map.Game.Played = set => library.Played(set, _gameData.Current) ?? library.Latest(set);
        _totals.ParentOf = _standin.Map.Game.ParentOf;
        _service = new StatusService(config, log, _installer, _standin);
        _keeper = new CaptureKeeper(log, DataDir.Captures, () => _standin.OpenCaptures, () => (_config.CapturesDays, _config.CapturesMegabytes));
        _keeper.Pruned += () => _ui.Post(_ => _settings?.ShowCaptures(_keeper.Measure()), null);
        _service.BridgePutBack += port => _ui.Post(_ => _notices.Show(new Notice("Bridge", $"Put back in {port.Name}",
            "It was missing, and the game may not start without it while ZELDA NOTES is on.", Kit.Gold, false, null, () => OpenJournal(JournalPage.Settings))), null);
        _service.Looked += LookForGame;
        _service.StatusChanged += (status, state) => _ui.Post(_ => ShowStatus(status, state), null);
        _standin.Changed += () =>
        {
            _service.Refresh();
            _ui.Post(_ => _settings?.ShowStandin(_standin), null);
        };
        _standin.Services.LeaderboardOn = () => _config.WorldOn;
        _world = new WorldService(log, config, () => _library.Active, () => _live.Current?.Option?.Bool(WorldService.LeaderboardGate) == true,
            new WorldCapture(log, () => _config.WorldOn, _standin.Map, _standin.Services, _gameData, new WorldOutbox(log, DataDir.WorldOutbox),
                () => _library.Active?.Run, () => _library.Active is { } active ? _runs.StatesOf(active) : Array.Empty<SaveSlot>()));
        _runs.Decided += (save, run, was) =>
        {
            if (save.Id != _library.Active?.Id)
                return;
            _world.Capture.RunDecided();
            _world.RunChanged();
            _ui.Post(_ =>
            {
                if (!_quitting)
                    _journal?.RefreshView();
            }, null);
        };
        _world.Changed += () => _ui.Post(_ =>
        {
            if (!_quitting)
            {
                _settings?.ShowWorld(_world.Status());
                _journal?.RefreshView();
            }
        }, null);
        _live.Changed += _ => _ui.Post(_ =>
        {
            if (!_quitting)
                _settings?.ShowWorld(_world.Status());
        }, null);
        _world.TotalsLog = _totals.Log;
        _world.Begin();
        _runs.Start();
        _where = new LinkWatch(_standin.Map, _names, _scenes, _maps);
        _playLog = new PlayLogKeeper(log, library, _standin.History);
        var played = new PlayEvents(_history, () => _standin.Map.Game.ProgressLog, () => _maps.Current);
        _quiz = new QuizRecord(new QuizBank(_names, _maps, _standin.Uploads, _standin.Map), config, _standin.Documents, log, DataDir.Quiz);
        _sound = new OcarinaSound(log, () => _config.Files);
        _compositions = new Compositions(log, config);
        if (_bgm is not null)
        {
            _jukebox = new Jukebox(config, log, _bgm, _ui, SaveConfig);
            _jukeboxArt = new JukeboxArt(_maps, log);
            _jukebox.Changed += MusicChanged;
            _jukebox.FrontChanged += NowPlaying;
            _keys = new MediaKeys(log);
            _keys.Pressed += MediaKey;
        }
        _gameAudio = new GameAudio(config, log, () => _jukebox?.Playing == true, DataDir.Jukebox);
        _amiibo = new AmiiboWatch(config, _installer, _standin, log, _notices, model => OpenJournal(JournalPage.Amiibo, model.ToString(System.Globalization.CultureInfo.InvariantCulture)), () => _journal?.Studio.Current, _ui);
        _app = new AppServices(config, SaveConfig, log, _standin.Map, _standin.Gossip, _standin.Documents, _standin.Uploads, _names, _history, played, _scenes, _maps,
            _standin.PlayTime, _totals, _quiz, _amiibo, _standin.Figures, _sound, _compositions, _jukebox, _jukeboxArt, _gameAudio, _saves, _gameData, _world, _notices.Show);
        _news = new TimelineNews(() => TodaysRecord.Events(_standin.Documents, _standin.Uploads, _names, _standin.Gossip.State(), _totals.Log(), played, _log), _ui, log);
        _news.Arrived += Announce;
        _decorate = new PhotoAutoDecorate(config, log, _standin, _names, _totals, () => _quitting);
        _decorate.Decorated += () => _journal?.RecordChanged();
        _uninstall = new UninstallFlow(config, log, _installer, _world, _notices, Owner, SaveConfig, () => _settings?.ShowWorld(_world.Status()), Quit);
        Listen();
        if (Features.PauseTab && config.OnTriforce && config.Selected.Matches(config.GameFolder))
        {
            var screens = new TabScreens(log, config, _standin.Gossip, _standin.Figures, _standin.Documents, () => _where, _amiibo, _quiz, _maps, _names, _scenes,
                () => _journal?.Studio.Current, _ui, () => _journal?.RefreshView());
            _tab = TabBlock.Open(config.StandinPort, screens.Compose, screens.Press, screens.Closed, screens.Opened, log);
            _standin.Gossip.Changed += () => _tab?.Changed();
            _standin.Figures.Changed += () => _tab?.Changed();
            _quiz.Changed += () => _tab?.Changed();
        }
        _art.Ready += () => _ui.Post(_ => UseKit(), null);
        UseKit();
        (_show, _showWait) = Await(ShowEvent, () => _ui.Post(_ =>
        {
            if (_quitting)
                return;
            OpenJournal();
            TakeOffered();
        }, null), "a second launch");
        _ui.Post(_ => TakeOffered(), null);
        if (Installation.Installed)
            (_uninstallAsked, _uninstallWait) = Await(Installation.UninstallEvent, () => Uninstall(false), "Windows' uninstall");
        _switchedTo = library.TakeSwitched();
        if (_switchedTo is { } switched)
            _ui.Post(_ => _notices.Show(new Notice("Saves", $"Switched to {switched}", "Everything Ocarina Notes shows now belongs to this save.", Kit.Gold, false, null, () => OpenJournal(JournalPage.Saves))), null);
        if (Installation.Argument(Environment.GetCommandLineArgs(), Updater.UpdatedFlag) is { } from)
        {
            log.Write($"Updated from {from} to {Updater.CurrentText}");
            _ui.Post(_ => _notices.Show(new Notice("Update", $"Updated to v{Updater.CurrentText}", null, Kit.Gold, false)), null);
            _ = Task.Run(() =>
            {
                foreach (var line in _installer.ReinstallOutOfDate())
                    _log.Write(line);
                _service.Refresh();
            });
        }
        _updater.Begin();
        _worker = new Thread(_service.Run) { IsBackground = true, Name = "Status" };
        _worker.Start();
        _ = Task.Run(StartStandin);
        if (openJournal)
            OpenJournal();
    }

    ContextMenuStrip Menu()
    {
        var menu = new ContextMenuStrip();
        var journal = new ToolStripMenuItem("Ocarina Notes", null, (_, _) => OpenJournal());
        menu.Items.Add(journal);
        menu.Items.Add(_statusItem);
        menu.Items.Add(_updateItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Timeline", null, (_, _) => OpenJournal(JournalPage.Timeline));
        menu.Items.Add("Map", null, (_, _) => OpenJournal(JournalPage.Map));
        if (Features.Jukebox)
        {
            menu.Items.Add("Jukebox", null, (_, _) => OpenJournal(JournalPage.Jukebox));
            menu.Items.Add(_music);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startWithWindows);
        menu.Items.Add("Settings…", null, (_, _) => OpenJournal(JournalPage.Settings));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        KitStripRenderer.Style(menu);
        journal.Font = Kit.Bold(Kit.BodySize, menu);
        Kit.Follow(menu, () => journal.Font = Kit.Bold(Kit.BodySize, menu));
        return menu;
    }

    void Listen()
    {
        _standin.Uploads.Completed += upload =>
        {
            KeepPlace(upload);
            _ui.Post(_ =>
            {
                _news.Changed();
                _journal?.RecordChanged();
                _decorate.Arrived(upload);
            }, null);
        };
        _standin.Documents.Changed += _ => _ui.Post(_ =>
        {
            _news.Changed();
            _journal?.RecordChanged();
        }, null);
        _standin.Gossip.Changed += () => _ui.Post(_ =>
        {
            _news.Changed();
            _journal?.RecordChanged();
        }, null);
        _standin.History.Changed += _ => _ui.Post(_ => _journal?.HistoryChanged(), null);
        _standin.History.Merged += () => _ui.Post(_ => _news.Changed(), null);
        _standin.Setting.Changed += () => _ui.Post(_ => _journal?.ShowSetting(_standin.Setting), null);
        _standin.Map.Changed += () => _ui.Post(_ =>
        {
            _journal?.RefreshView();
            _settings?.ShowStandin(_standin);
        }, null);
        _standin.Map.Game.Changed += () => _ui.Post(_ =>
        {
            if (_quitting)
                return;
            CheckOcarina();
            _journal?.RefreshView();
        }, null);
        _standin.Angel.PlaceLabel = _names.LocationLabel;
        _standin.Angel.ItemFlags = AskedFlags;
        _maps.Ready += () => _ui.Post(_ =>
        {
            _news.Changed();
            _journal?.CatalogReady();
            _journal?.RecordChanged();
        }, null);
    }

    (EventWaitHandle?, RegisteredWaitHandle?) Await(string name, Action heard, string what)
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            return (handle, ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => heard(), null, Timeout.Infinite, false));
        }
        catch (Exception e)
        {
            _log.Write($"Could not listen for {what}: {e.Message}");
            return (null, null);
        }
    }

    void UseKit()
    {
        if (_art.Current is { } loaded && !ReferenceEquals(Kit.Art, loaded))
            Kit.Use(loaded);
    }

    public void ShowJournal(Action? shown = null)
    {
        if (_quitting)
            return;
        UseKit();
        var fresh = _journal is null;
        OpenJournal();
        if (fresh && shown is not null && _journal is { } journal)
            journal.Shown += (_, _) => shown();
    }

    (IReadOnlyList<uint> Bools, IReadOnlyList<ulong> Keys)? AskedFlags()
    {
        if (_maps.Current is not { } maps)
            return null;
        var asked = _asked;
        if (asked is null || asked.Item1 != maps)
            _asked = asked = Tuple.Create(maps, (IReadOnlyList<uint>)maps.AskedBools.Concat(GossipQuests.StoneFlags).Concat(MelodyBook.OcarinaFlags).Distinct().ToList());
        return (asked.Item2, maps.KeyFlags);
    }

    void ApplySettings()
    {
        _config.FilesChanged();
        SaveConfig();
        _settings?.ShowWorld(_world.Status());
        _installer.SyncSettings();
        _names.SetSource(_config.Files);
        _history.SetSource(_config.Files);
        _gameData.SetSource(_config.Files);
        _scenes.SetSource(_config.Files);
        _maps.SetSource(_config.Files);
        _bgm?.SetSource(_config.Files);
        _art.SetSource(_config.Files);
        _journal?.StudioSource(_config.Files);
        _service.Refresh();
    }

    async Task StartStandin()
    {
        await _standin.StartAsync();
        if (!_quitting)
            _keeper.Start();
    }

    void ShowStatus(string status, Connection state)
    {
        _status = status;
        _connection = state;
        _statusItem.Text = status;
        _settings?.StatusChanged();
        _journal?.ShowStatus(state);
    }

    SettingsView BuildSettings()
    {
        var settings = new SettingsView(_config, _installer, _standin, _compositions, _world, () => Open(_log.Path), () => Open(DataDir.ProxyLog), () => Open(DataDir.Captures), _keeper.Measure(), _log);
        settings.SettingsChanged += ApplySettings;
        settings.InstallChanged += () => _service.Refresh();
        settings.PreferencesChanged += SaveConfig;
        settings.SpoilersChanged += () => _journal?.SpoilersChanged();
        settings.CapturesChanged += _keeper.RunSoon;
        settings.DecorateNow = _decorate.All;
        settings.StartWithWindowsChanged += enabled => _startWithWindows.Checked = enabled;
        settings.MapDefaultsChanged += () => _journal?.MapDefaultsChanged();
        settings.SampleRequested += ShowSample;
        settings.UninstallRequested += () => Uninstall(false);
        settings.FollowedMoved += () => _ui.Post(_ => Restart(), null);
        settings.ShortcutsChanged += ApplyShortcuts;
        settings.CheckUpdatesNow += () => _ = _updater.CheckNow();
        settings.UpdateRequested += () => _ui.Post(_ => ApplyUpdate(), null);
        settings.WelcomeRequested += OpenWelcome;
        settings.ShowUpdate(_updater.State);
        settings.Disposed += (_, _) =>
        {
            if (ReferenceEquals(_settings, settings))
                _settings = null;
        };
        _settings = settings;
        return settings;
    }

    void KeepPlace(KeptUpload upload)
    {
        try
        {
            if (UploadKind.Of(upload) == UploadType.Image && _where?.Where() is { } place)
                PhotoPlaces.Keep(upload.Id, place, _log);
        }
        catch (Exception e)
        {
            _log.Write($"Places: could not tell where {upload.Id} was taken: {e.GetType().Name}: {e.Message}");
        }
    }

    void ShowSample()
    {
        var seconds = _config.NoticeSeconds;
        _notices.Show(new Notice(
            $"Ocarina Notes · {When.Time(DateTime.Now)}",
            "This is how notifications look",
            seconds > 0 ? $"Each stays {seconds} seconds, or while you point at it." : "Each stays until you dismiss it.",
            Kit.Gold,
            false));
    }

    void MusicChanged()
    {
        if (_jukebox is null)
            return;
        _music.Visible = _jukebox.Started;
        _music.Text = _jukebox.Playing ? "Pause music" : "Play music";
        _gameAudio.Soon();
    }

    void MediaKey(MediaKey key)
    {
        if (_quitting || _jukebox is not { HasPlayed: true })
            return;
        switch (key)
        {
            case OcarinaNotes.MediaKey.PlayPause:
                _jukebox.PlayPause();
                break;
            case OcarinaNotes.MediaKey.Next:
                _jukebox.FastForward();
                break;
            case OcarinaNotes.MediaKey.Previous:
                _jukebox.Rewind();
                break;
        }
    }

    void NowPlaying()
    {
        if (_quitting || !_config.JukeboxNotices || _jukebox is not { Playing: true, FrontPiece: not null } || _jukeboxArt is null)
            return;
        if (_journal is { IsDisposed: false, IsHandleCreated: true } journal && GetForegroundWindow() == journal.Handle)
            return;
        var (title, detail, cover) = JukeboxNames.Now(_jukebox.State, _jukebox.Seconds, _names, _maps);
        _notices.Show(new Notice(
            "Now playing",
            title,
            detail,
            Kit.Rim,
            false,
            () => _jukeboxArt.NoticePicture(cover),
            () => OpenJournal(JournalPage.Jukebox)));
    }

    void CheckOcarina()
    {
        var had = _ocarinaHad;
        _ocarinaHad = MelodyBook.Obtained(_standin.Map.Game);
        if (had != false || _ocarinaHad != true)
            return;
        _notices.Show(new Notice(
            "Ocarina",
            "\"Play Ocarina\" unlocked!",
            "The ocarina is Link's now. Play it from the Journal.",
            Kit.Gold,
            false,
            null,
            () => OpenJournal(JournalPage.Ocarina)));
    }

    void Announce(RecordEntry entry)
    {
        if (_quitting || !_config.TimelineNotices)
            return;
        var file = entry.Upload is { } id ? _standin.Uploads.Find(id)?.File : null;
        _notices.Show(new Notice(
            $"Timeline · {When.Time(entry.Time)}",
            entry.Text,
            entry.Kind == EntryKind.Quest ? "Gossip Quest completed" : null,
            KitTimeline.Core(entry.Kind),
            entry.Kind is EntryKind.Photo or EntryKind.Milestone or EntryKind.Quest,
            file is null ? null : () => RecordPhoto.Decode(file),
            () => OpenJournal(JournalPage.Timeline, entry.Key)));
    }

    void OpenJournal(JournalPage? page = null, string? select = null)
    {
        if (_journal is null)
        {
            _journal = new JournalForm(_app, new StudioArt(_log, _config.Files, _names), _connection, BuildSettings, _switchedTo, page ?? _config.StartPage);
            _journal.ShowSetting(_standin.Setting);
            _journal.FormClosed += (_, _) =>
            {
                _journal = null;
                _settings = null;
            };
            _journal.Show();
        }
        else if (_journal.WindowState == FormWindowState.Minimized)
            _journal.WindowState = FormWindowState.Normal;
        if (page is { } chosen)
            _journal.Navigate(chosen, select);
        _journal.Activate();
        _standin.Map.Retry("the Journal opened");
    }

    void OpenWelcome()
    {
        WelcomeChoices? chosen;
        using (var wizard = new ScanForm(_config, _log, _world.Status()))
        {
            if (wizard.ShowDialog(_journal) != DialogResult.OK || wizard.Chosen is null || _quitting)
                return;
            chosen = wizard.Chosen;
        }
        _config.GlobalPlayDataName = chosen.Name;
        if (Updater.Channel is not null)
            _config.CheckForUpdates = chosen.CheckForUpdates;
        if (_config.NoSpoilers != chosen.NoSpoilers)
        {
            _config.NoSpoilers = chosen.NoSpoilers;
            _journal?.SpoilersChanged();
            _journal?.MapDefaultsChanged();
        }
        _config.TimelineNotices = chosen.Notices;
        _config.AmiiboNotices = chosen.Notices;
        _config.JukeboxNotices = chosen.Notices;
        if (Installation.Installed && (chosen.StartMenu != _config.ShortcutStart || chosen.Desktop != _config.ShortcutDesktop))
        {
            _config.ShortcutStart = chosen.StartMenu;
            _config.ShortcutDesktop = chosen.Desktop;
            ApplyShortcuts();
        }
        var status = _world.Status();
        if (chosen.Share && !status.On && status.CanTurnOn)
        {
            _config.GlobalPlayData = true;
            _ = _world.TurnOnAsync();
        }
        else if (!chosen.Share && status.On)
            _world.StopSharing();
        SaveConfig();
        if (_startWithWindows.Checked != chosen.StartWithWindows)
            _startWithWindows.Checked = chosen.StartWithWindows;
        _settings?.ShowChoices();
        _log.Write($"Welcome: reopened and done, sharing {(_config.WorldOn ? "on" : "off")}, updates {(_config.CheckForUpdates ? "on" : "off")}, start with Windows {(_config.StartWithWindows ? "on" : "off")}, no spoilers {(_config.NoSpoilers ? "on" : "off")}, notifications {(chosen.Notices ? "on" : "off")}");
    }

    void ApplyShortcuts()
    {
        SaveConfig();
        if (!Installation.Installed)
            return;
        try
        {
            Shortcuts.Apply(_config.ShortcutStart, _config.ShortcutDesktop);
            _log.Write($"Shortcuts: Start menu {(_config.ShortcutStart ? "on" : "off")}, Desktop {(_config.ShortcutDesktop ? "on" : "off")}");
        }
        catch (Exception e)
        {
            _log.Write($"Shortcuts: could not be updated: {e.Message}");
        }
    }

    public void CarriedOn() => _ui.Post(_ => _notices.Show(new Notice("Ocarina Notes", "Carried on from what it had collected",
        "Your Timeline, photos and records are as you left them.", Kit.Gold, false, null, () => OpenJournal())), null);

    public void Uninstall(bool quitOnCancel) => _ui.Post(async _ =>
    {
        if (_quitting)
            return;
        if (await _uninstall.Run() == false && quitOnCancel && !_quitting)
            Quit();
    }, null);

    IWin32Window? Owner() => _journal is { IsDisposed: false, Visible: true } journal ? journal : null;

    void SetStartWithWindows(bool enabled)
    {
        _config.StartWithWindows = enabled;
        SaveConfig();
        try
        {
            if (enabled)
                Autostart.Take();
            else
                Autostart.Apply(false);
        }
        catch (Exception e)
        {
            _log.Write($"Could not update Start with Windows: {e.Message}");
        }
        _settings?.SetStartWithWindows(enabled);
    }

    void SaveConfig()
    {
        if (_cheatMode != _config.CheatMode)
        {
            _cheatMode = _config.CheatMode;
            _log.Write(_cheatMode ? "Cheat mode is on: figures, hints and quiz retries are free" : "Cheat mode is off: figures, hints and quiz retries have their prices again");
            _journal?.RefreshView();
        }
        try
        {
            _config.Save(DataDir.Config);
        }
        catch (Exception e)
        {
            _log.Write($"Could not save settings: {e.Message}");
        }
    }

    void ApplyAutostart()
    {
        try
        {
            Autostart.Apply(_config.StartWithWindows);
        }
        catch (Exception e)
        {
            _log.Write($"Could not update Start with Windows: {e.Message}");
        }
    }

    void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _log.Write($"Could not open {path}: {e.Message}");
        }
    }

    async void TakeOffered()
    {
        if (_quitting || Installation.TakeOffered() is not { } folder || _config.HasTriforce)
            return;
        _config.Triforce = folder;
        SaveConfig();
        var outcome = await Task.Run(() => _installer.Install(folder));
        if (_quitting)
            return;
        _settings?.StatusChanged();
        _notices.Show(new Notice("Ocarina Notes", outcome.Ok ? "Triforce was added" : "Triforce was added, without its bridge",
            outcome.Ok ? $"Ocarina Notes stays in {Installation.Home} and works with it from there." : outcome.Message, Kit.Gold, false, null, () => OpenJournal(JournalPage.Settings)));
    }

    void LookForGame()
    {
        var games = Following.Games(_config.KnownPorts());
        var own = games.FirstOrDefault(g => new Followed(g.Port, g.Folder).Same(new Followed(_config.Selected, _config.GameFolder)));
        if (own is not null)
        {
            _held = null;
            if (_learned == own.Id)
                return;
            _learned = own.Id;
            if (!Following.Learn(_config, own.Id))
                return;
            _log.Write($"{own.Port.Name} keeps its saves in {_config.Place.SaveRoot}");
            _ui.Post(_ => SaveConfig(), null);
            _live.Refresh();
            return;
        }
        if (games.MaxBy(g => g.Started) is { } other)
            _ui.Post(_ => MoveTo(other), null);
    }

    string? HeldBack()
    {
        if (Application.OpenForms.Cast<Form>().Any(f => f.Modal || (f.Visible && f.IsHandleCreated && !IsWindowEnabled(f.Handle))))
            return "a dialog is open";
        if (_quiz.Playing is not null)
            return "a quiz round is being played";
        if (_saves.Busy)
            return "a save is being put in";
        return _uninstall.Running || _installer.Busy ? "the bridge is being worked on" : null;
    }

    void MoveTo(RunningGame game)
    {
        if (_quitting)
            return;
        if (HeldBack() is { } why)
        {
            if (_held != why)
                _log.Write($"{game.Port.Name} started; Ocarina Notes moves to it once this ends: {why}");
            _held = why;
            return;
        }
        _config.SetFolder(game.Port, game.Folder);
        SaveConfig();
        _library.Switched(game.Port.Name);
        _log.Write($"{game.Port.Name} started; Ocarina Notes restarts onto it");
        _moving = game.Port.Name;
        Restart();
    }

    void SwitchTo(LibrarySave save)
    {
        if (_quitting)
            return;
        var left = _library.Active;
        _library.SetActive(save.Id);
        if (left is { Begun: true })
            _library.Discard(left);
        _library.Switched(save.Shown(_names));
        _log.Write($"Saves: Ocarina Notes restarts onto {save.Id}");
        Restart();
    }

    void UpdateChanged()
    {
        if (_quitting)
            return;
        var state = _updater.State;
        _settings?.ShowUpdate(state);
        if (state.Offer is not { } offer)
        {
            _updateItem.Visible = false;
            return;
        }
        _updateItem.Text = state.Ready ? $"Update to {offer.Tag}…" : $"Ocarina Notes {offer.Tag} is out…";
        _updateItem.Visible = true;
        if (_announced.Add(offer.Tag))
            _notices.Show(new Notice("Update",
                state.Ready ? $"Ocarina Notes {offer.Tag} is ready" : $"Ocarina Notes {offer.Tag} is out",
                state.Ready ? "Open Settings to see what's new and restart." : "Open Settings to see what's new and download it from GitHub.",
                Kit.Gold, false, null, () => OpenJournal(JournalPage.Settings)));
    }

    void ApplyUpdate()
    {
        if (_quitting)
            return;
        if (_installer.AnyGameRunning())
        {
            _settings?.ShowUpdateProblem("Close the game to update.");
            return;
        }
        if (_updater.Apply() is { } problem)
        {
            _settings?.ShowUpdateProblem(problem);
            return;
        }
        var tray = _journal is { IsDisposed: false, Visible: true } ? Array.Empty<string>() : new[] { Autostart.TrayFlag };
        Quit();
        var unchanged = new[] { SwitchFlag }.Concat(tray).ToArray();
        if (!Updater.HandOver(new[] { SwitchFlag, Updater.UpdatedFlag, Updater.CurrentText }.Concat(tray).ToArray(), unchanged, _log)
            && !Installation.Start(Environment.ProcessPath!, unchanged))
            _log.Write("Ocarina Notes could not start again");
    }

    public void Restart(params string[] args)
    {
        if (_quitting)
            return;
        var reopen = _journal is { IsDisposed: false, Visible: true };
        Quit();
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add(SwitchFlag);
            start.ArgumentList.Add(PortFlag);
            start.ArgumentList.Add(_moving ?? _config.Selected.Name);
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            if (!reopen)
                start.ArgumentList.Add(Autostart.TrayFlag);
            Process.Start(start);
        }
        catch (Exception e)
        {
            _log.Write($"Ocarina Notes could not start again: {e.GetType().Name}: {e.Message}");
        }
    }

    void Quit()
    {
        _quitting = true;
        _updater.Dispose();
        _showWait?.Unregister(null);
        _show?.Dispose();
        _uninstallWait?.Unregister(null);
        _uninstallAsked?.Dispose();
        _news.Dispose();
        _tab?.Dispose();
        _amiibo.Dispose();
        _notices.Dispose();
        _journal?.Close();
        _keys?.Dispose();
        _jukebox?.Dispose();
        _gameAudio.Dispose();
        _jukeboxArt?.Dispose();
        _sound.Dispose();
        _compositions.Dispose();
        _keeper.Dispose();
        _world.Dispose();
        _service.Stop();
        _worker.Join(TimeSpan.FromSeconds(3));
        _standin.Stop();
        _totals.Dispose();
        _saves.Dispose();
        _runs.Dispose();
        _playLog.Dispose();
        _live.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        ExitThread();
    }
}
