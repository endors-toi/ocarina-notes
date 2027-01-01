using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace OcarinaNotes;

public sealed class SettingsView : JournalPageView
{
    const int ColumnGap = 18;
    const int CardGap = 18;
    const int LeastColumn = 400;
    const int Gutter = 10;
    const int LastShown = -1;

    readonly Config _config;
    readonly Logger _log;
    readonly Installer _installer;
    readonly Compositions _compositions;
    KitPathField _recordingsFolder;
    KitCheckBox _startWithWindows;
    KitCheckBox _popOutOnTop;
    KitCheckBox _noSpoilers;
    (KitCheckBox Box, Func<bool> Own, Action<bool> Set)[] _spoilers;
    PortRows[] _ports;
    KitPathField _studioFolder;
    KitPathField _gameFiles;
    KitButton _browse;
    KitButton _add;
    Label _filesLine;
    Label _result;
    Label _tabLine;
    Label _autostartLine;
    KitPathField _dataFolder;
    KitCheckBox _shortcutStart;
    KitCheckBox _shortcutDesktop;
    KitCheckBox _checkUpdates;
    KitCheckBox _timelineNotices;
    KitCheckBox _amiiboNotices;
    KitCheckBox _jukeboxNotices;
    KitButton _checkNow;
    KitLabel _updateResult;
    ReleaseNotesBox _releaseNotes;
    KitButton _restartUpdate;
    KitLabel _restartLine;
    KitButton _viewRelease;
    Control[] _offerRows;
    string _releasePage = Updater.ReleasesPage;
    Label _standin;
    Label _lastCall;
    Label _session;
    Label _pairing;
    Label _mapSync;
    Label _captures;
    readonly WorldService _world;
    KitCheckBox _share;
    TextBox _shareName;
    Label _worldLine;
    Label _gateLine;
    readonly Panel _scroll;
    readonly Panel _sheet;
    readonly Section[] _left;
    readonly Section[] _right;
    readonly List<KitDropdown> _combos = new();
    bool _arranging;
    bool _syncing;
    bool _pending;
    bool _stale;
    bool _busy;
    bool _failed;

    public event Action? SettingsChanged;
    public event Action? InstallChanged;
    public event Action<bool>? StartWithWindowsChanged;
    public event Action? PreferencesChanged;
    public event Action? SpoilersChanged;
    public event Action? CapturesChanged;
    public event Action? MapDefaultsChanged;
    public event Action? SampleRequested;
    public event Action? UninstallRequested;
    public event Action? FollowedMoved;
    public event Action? ShortcutsChanged;
    public event Action? CheckUpdatesNow;
    public event Action? UpdateRequested;
    public event Action? WelcomeRequested;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<Task<int>>? DecorateNow { get; set; }
    static readonly (int Value, string Text)[] DayChoices = { (1, "1 day"), (3, "3 days"), (7, "7 days"), (14, "14 days"), (30, "30 days"), (0, "forever") };
    static readonly (int Value, string Text)[] SizeChoices = { (500, "500 MB"), (1024, "1 GB"), (2048, "2 GB"), (5120, "5 GB"), (10240, "10 GB"), (0, "no limit") };
    static readonly (int Value, string Text)[] DistanceChoices = { (5, "±5%"), (10, "±10%"), (15, "±15%"), (20, "±20%") };
    static readonly (int Value, string Text)[] LingerChoices = { (5, "5 seconds"), (8, "8 seconds"), (15, "15 seconds"), (30, "30 seconds"), (0, "until dismissed") };
    public SettingsView(Config config, Installer installer, Standin standin, Compositions compositions, WorldService world, Action openLog, Action openProxyLog, Action openCaptures, FolderSize captured, Logger logger)
    {
        _config = config;
        _log = logger;
        _installer = installer;
        _compositions = compositions;
        _world = world;

        _left = new[] { GameCard(), PhotosCard(), RupeesCard(), WorldCard(), DiagnosticsCard(openLog, openProxyLog, openCaptures, captured) };
        _right = new[] { GeneralCard(), UpdatesCard(), NotificationsCard(), SpoilersCard(), MapCard(), OcarinaCard() };
        if (Features.Jukebox)
            _right = _right.Append(JukeboxCard()).ToArray();

        _sheet = new Panel { BackColor = Kit.Body, Location = Point.Empty };
        foreach (var section in _left.Concat(_right))
        {
            _sheet.Controls.Add(section.Card);
            foreach (var row in section.Rows)
            {
                row.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                row.TextChanged += (_, _) => Later();
                row.SizeChanged += (_, _) => Later();
                row.Layout += (_, _) => Later();
            }
        }
        _sheet.Layout += (_, _) => Later();

        _scroll = new SheetScroll { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Kit.Body };
        Kit.Theme(_scroll, "DarkMode_Explorer");
        KitScrollbar.Thin(_scroll);
        _scroll.Controls.Add(_sheet);
        _scroll.Resize += (_, _) => Later();
        _scroll.ClientSizeChanged += (_, _) => Later();
        Controls.Add(_scroll);
        HandleCreated += (_, _) => Later();
        VisibleChanged += (_, _) =>
        {
            if (Visible && _stale)
            {
                _stale = false;
                Later();
            }
        };

        UpdateButtons();
        ShowStandin(standin);
        Kit.Follow(this, () =>
        {
            PaintResult();
            Reflow();
            Invalidate(true);
        });
    }

    [MemberNotNull(nameof(_ports), nameof(_gameFiles), nameof(_browse), nameof(_add), nameof(_filesLine), nameof(_result), nameof(_tabLine))]
    Section GameCard()
    {
        _ports = Port.All.OrderByDescending(p => p == _config.Selected).Select(PortBlock).ToArray();
        _add = new KitButton { Text = "Add…", AutoSize = true, Margin = P(3, 3, 6, 3) };
        _add.Click += (_, _) => AddPort();
        var remove = new KitButton { Text = "Uninstall Ocarina Notes", AutoSize = true, Margin = P(0, 3, 3, 3), Visible = Installation.Installed && Installation.GameFolder is null };
        remove.Click += (_, _) => UninstallRequested?.Invoke();
        _result = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        _gameFiles = new KitPathField("");
        _browse = new KitButton { Text = "Browse…", AutoSize = true };
        _browse.Click += (_, _) => BrowseFiles();
        _filesLine = Wrapped("", Kit.Faint, P(3, 3, 3, 0));

        var tabChoices = new[] { TabScreen.None, TabScreen.Gossip, TabScreen.Cards, TabScreen.Quiz, TabScreen.Map }.Select(s => ((int)s, TabScreenName(s))).ToArray();
        var tabCombo = Choice(tabChoices, (int)_config.TabScreen, n => TabScreenName((TabScreen)n));
        tabCombo.Margin = P(0, 3, 3, 3);
        tabCombo.SelectedIndexChanged += (_, _) =>
        {
            if (tabCombo.SelectedItem is not Option { } option)
                return;
            var chosen = (TabScreen)option.Value;
            if (_config.TabScreen == chosen)
                return;
            var wasOn = _config.PauseTab;
            _config.PauseTabScreen = chosen == TabScreen.None ? Config.Off : chosen.ToString();
            PreferencesChanged?.Invoke();
            if (wasOn == _config.PauseTab)
                return;
            _installer.TabWanted();
            InstallChanged?.Invoke();
            UpdateButtons();
        };
        var pauseTab = Flow(P(0, 6, 0, 0), Words("Ocarina Notes tab in the pause menu", P(3, 0, 8, 0)), tabCombo);
        var pauseTabCaption = Wrapped("What the Ocarina Notes tab in the game's − menu shows. It changes the next time the page opens.", Kit.Faint, P(3, 3, 3, 0));
        _tabLine = Wrapped("", Kit.Gold, P(3, 3, 3, 0));
        foreach (var row in new Control[] { pauseTab, pauseTabCaption, _tabLine })
            Hide(row, !Features.PauseTab);
        var rows = _ports.SelectMany(p => p.Rows).ToList();
        rows.AddRange(new Control[] { Flow(P(0, 9, 0, 0), _add, remove), _result, pauseTab, pauseTabCaption, _tabLine, Words("Game files", P(3, 9, 3, 0)), new PathRow(_gameFiles, _browse) { Margin = P(3, 3, 3, 3) }, _filesLine });
        return Card("Your game", rows.ToArray());
    }

    sealed record PortRows(Port Port, Label Heading, KitPathField Folder, KitButton Install, KitButton Uninstall, Label Support, Label Note, Control[] Rows);

    PortRows PortBlock(Port port)
    {
        var heading = Wrapped(port.Name, Kit.Text, P(3, port == _config.Selected ? 0 : 12, 3, 0));
        heading.Font = Kit.Bold(Kit.BodySize, this);
        Kit.Follow(heading, () => heading.Font = Kit.Bold(Kit.BodySize, this));
        var folder = new KitPathField(_config.FolderOf(port));
        var install = new KitButton { Text = "Install", AutoSize = true, Margin = P(3, 3, 6, 3) };
        install.Click += async (_, _) => await Run(() => _installer.Install(_config.FolderOf(port)));
        var uninstall = new KitButton { Text = "Uninstall", AutoSize = true, Margin = P(0, 3, 3, 3) };
        uninstall.Click += async (_, _) =>
        {
            if (IsHome(port))
                UninstallRequested?.Invoke();
            else
                await Run(() => _installer.Uninstall(_config.FolderOf(port)));
        };
        var support = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        var note = Wrapped("", Kit.Gold, P(3, 3, 3, 0));
        return new PortRows(port, heading, folder, install, uninstall, support, note,
            new Control[] { heading, new PathRow(folder) { Margin = P(3, 3, 3, 3) }, Flow(P(0, 3, 0, 0), install, uninstall), support, note });
    }

    static bool IsHome(Port port) => port == Port.Triforce && Installation.GameFolder is not null;

    void AddPort()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose your game's folder. For Longshot or Project ReLink, choose the folder that contains versions.",
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var (port, folder) = Port.In(dialog.SelectedPath);
        if (port is null || folder is null)
        {
            ShowResult(new Outcome(false, Port.NotFound));
            return;
        }
        if (IsHome(port))
        {
            ShowResult(new Outcome(false, "Ocarina Notes is installed in a Triforce already, and serves that one."));
            return;
        }
        var known = _config.FolderOf(port);
        if (TriforceFiles.SameRoot(known, folder))
        {
            ShowResult(new Outcome(true, $"{port.Name} is already here."));
            return;
        }
        if (known.Length > 0 && _installer.Installed(known) is not null)
        {
            ShowResult(new Outcome(false, $"Uninstall the bridge from the {port.Name} in {known} first."));
            return;
        }
        _config.SetFolder(port, folder);
        ShowResult(null);
        SettingsChanged?.Invoke();
        UpdateButtons();
        if (port == _config.Selected)
            FollowedMoved?.Invoke();
    }

    void BrowseFiles()
    {
        var kind = KitPrompt.Choose(FindForm(), "Choose the game's files", "Ocarina Notes reads the game's names, maps, art and sounds from them, and changes nothing in them.", "Cancel", "A .nup file", "A romfs folder");
        if (kind < 0)
            return;
        string chosen;
        if (kind == 0)
        {
            using var file = new OpenFileDialog { Title = "Choose your .nup of the game, with its update", Filter = "The game's package (*.nup)|*.nup|All files|*.*" };
            if (file.ShowDialog(FindForm()) != DialogResult.OK)
                return;
            chosen = file.FileName;
        }
        else
        {
            using var folder = new FolderBrowserDialog { Description = "Choose the game's romfs folder", UseDescriptionForTitle = true };
            if (folder.ShowDialog(FindForm()) != DialogResult.OK)
                return;
            chosen = folder.SelectedPath;
        }
        if (GameSource.Chosen(chosen).Problem is { } problem)
        {
            _filesLine.Text = problem;
            _filesLine.ForeColor = Kit.Gold;
            return;
        }
        _config.GameFiles = chosen;
        SettingsChanged?.Invoke();
        UpdateButtons();
    }

    void ShowPorts()
    {
        foreach (var rows in _ports)
        {
            var folder = _config.FolderOf(rows.Port);
            foreach (var row in rows.Rows)
                Hide(row, folder.Length == 0);
            if (folder.Length == 0)
                continue;
            if (rows.Folder.Text != folder)
                rows.Folder.Text = folder;
            var there = rows.Port.Matches(folder);
            var bridge = _installer.BridgeIn(folder);
            var installed = bridge != Installer.NotInstalledStatus;
            var support = PortSupport.Read(rows.Port, folder);
            rows.Heading.Text = support.Heading;
            rows.Install.Text = installed ? "Reinstall" : "Install";
            rows.Install.Enabled = !_busy && there;
            rows.Uninstall.Enabled = !_busy && (installed || IsHome(rows.Port));
            var lines = new List<string> { there ? $"Bridge: {BridgeWords(bridge)}" : $"{rows.Port.Name} isn't in this folder any more." };
            if (installed && there)
                lines.AddRange(PortSupport.For(rows.Port).Select(f => $"{f.Title}: {(f.Group == ProxyGroups.Tab && !_config.PauseTab && support.Of(f.Group) != Support.Unavailable ? "available, off in Settings" : support.Words(support.Of(f.Group)))}"));
            Say(rows.Support, string.Join("\n", lines));
            Say(rows.Note, support.Note ?? "");
            if (rows.Port == Port.Triforce)
                Say(_tabLine, support.Of(ProxyGroups.Tab) == Support.Unavailable ? "The pause tab isn't available on this Triforce version." : "");
        }
        _add.Enabled = !_busy;
        Say(_gameFiles, _config.Files.Present ? _config.Files.Shown : "Not found");
        _browse.Enabled = !_busy && _config.FilesFrom is null;
        var problem = _config.FilesProblem;
        _filesLine.ForeColor = _config.Files.Present ? Kit.Faint : Kit.Gold;
        Say(_filesLine, _config.Files.Present
            ? _config.FilesFrom is { } from ? $"Names, maps, art and sounds are read from {from}'s own copy of the game." : "Names, maps, art and sounds are read from the copy you chose."
            : $"{(problem is null ? "" : problem + " ")}Without the game's files, Ocarina Notes works from your saves alone and is drawn plain. Choose your .nup or a romfs folder.");
    }

    static void Say(Control control, string text)
    {
        if (control.Text != text)
            control.Text = text;
    }

    static string BridgeWords(string status) => status switch
    {
        Installer.NotInstalledStatus => "not installed",
        Installer.ProxyMissingStatus => "missing, reinstall it",
        Installer.ProxyStaleStatus => "out of date, reinstall it",
        Installer.OtherGameStatus => "installed, for a game version Ocarina Notes doesn't know",
        _ => "installed"
    };

    [MemberNotNull(nameof(_studioFolder))]
    Section PhotosCard()
    {
        var autoDecorate = Check("Auto-decorate milestone screenshots", _config.AutoDecorateMilestones, P(3, 0, 12, 0), on =>
        {
            if (_config.AutoDecorateMilestones == on)
                return;
            _config.AutoDecorateMilestones = on;
            PreferencesChanged?.Invoke();
        });
        autoDecorate.Anchor = AnchorStyles.Left;
        var autoNpc = Check("Auto-caption NPC screenshots", _config.AutoDecorateNpcs, P(3, 0, 12, 0), on =>
        {
            if (_config.AutoDecorateNpcs == on)
                return;
            _config.AutoDecorateNpcs = on;
            PreferencesChanged?.Invoke();
        });
        autoNpc.Anchor = AnchorStyles.Left;
        var decorateNow = new KitButton { Text = "Decorate Now", AutoSize = true, Anchor = AnchorStyles.Left, Margin = P(0, 3, 3, 3) };
        decorateNow.Click += async (_, _) =>
        {
            if (DecorateNow is not { } run)
                return;
            decorateNow.Enabled = false;
            decorateNow.Text = "Decorating…";
            var made = 0;
            try
            {
                made = await run();
            }
            catch (Exception e)
            {
                _log.Write($"Studio: decorating the screenshots stopped: {e.GetType().Name}: {e.Message}");
            }
            if (decorateNow.IsDisposed)
                return;
            decorateNow.Text = made == 0 ? "Nothing to decorate" : $"Decorated {made}";
            decorateNow.Enabled = true;
        };
        _studioFolder = new KitPathField(PhotoExport.Folder(_config));
        var browseStudio = new KitButton { Text = "Browse…", AutoSize = true };
        browseStudio.Click += (_, _) => BrowseStudio();
        var openStudio = new KitButton { Text = "Open", AutoSize = true };
        openStudio.Click += (_, _) => Reveal(PhotoExport.Folder(_config));
        var studioRow = new PathRow(_studioFolder, browseStudio, openStudio) { Margin = P(3, 3, 3, 3) };
        return Card("Photos",
            Flow(P(0, 0, 0, 0), autoDecorate, decorateNow),
            autoNpc,
            Words("Photo Studio export location", P(3, 6, 3, 0)),
            studioRow);
    }

    Section RupeesCard()
    {
        var confirmSpending = Check("Ask for confirmation before spending rupees", _config.ConfirmSpending, P(3, 0, 3, 0), on =>
        {
            if (_config.ConfirmSpending == on)
                return;
            _config.ConfirmSpending = on;
            PreferencesChanged?.Invoke();
        });

        var cheat = Check("Cheat mode: no rupee prices", _config.CheatMode, P(3, 0, 3, 0), on =>
        {
            if (_config.CheatMode == on)
                return;
            _config.CheatMode = on;
            PreferencesChanged?.Invoke();
        });
        var cheatCaption = Wrapped("Makes cards, Gossip Quests' hints and quiz retries free, and takes nothing from the rupees with ZELDA NOTES Co. The quiz still pays.", Kit.Faint, P(3, 3, 3, 0));
        return Card("Rupees",
            confirmSpending,
            cheat,
            cheatCaption);
    }

    [MemberNotNull(nameof(_share), nameof(_shareName), nameof(_worldLine), nameof(_gateLine))]
    Section WorldCard()
    {
        _share = Check("Share my play data with other players", _config.GlobalPlayData, P(3, 0, 3, 0), on => _ = ShareChanged(on));
        var shareCaption = Wrapped("Sends your progress and Hall records to Ocarina Notes' own service once a day. Nothing goes to Nintendo.", Kit.Faint, P(3, 3, 3, 0));
        _shareName = new TextBox { MaxLength = 32, Width = S(220), Text = _config.GlobalPlayDataName, Margin = P(0, 3, 3, 3), Anchor = AnchorStyles.Left };
        _shareName.TextChanged += (_, _) => _config.GlobalPlayDataName = _shareName.Text;
        _shareName.Leave += (_, _) => PreferencesChanged?.Invoke();
        var nameRow = Flow(P(0, 6, 0, 0), Words("Online name (optional)", P(3, 0, 8, 0)), new KitField(_shareName));
        var distance = Choice(DistanceChoices, _config.WorldDistance, n => $"±{n}%");
        distance.Margin = P(0, 3, 3, 3);
        distance.SelectedIndexChanged += (_, _) =>
        {
            if (distance.SelectedItem is not Option { } option || _config.WorldDistance == option.Value)
                return;
            _config.WorldDistance = option.Value;
            PreferencesChanged?.Invoke();
        };
        var distanceRow = Flow(P(0, 6, 0, 0), Words("Heroes of Time widens its window up to", P(3, 0, 8, 0)), distance);
        var distanceCaption = Wrapped("With Widen on, Heroes of Time takes in the percents around yours, one at a time, until it holds enough playthroughs or reaches this distance.", Kit.Faint, P(3, 3, 3, 0));
        _worldLine = Wrapped("", Kit.Faint, P(3, 6, 3, 0));
        _gateLine = Wrapped("", Kit.Faint, P(3, 6, 3, 0));
        ShowWorld(_world.Status());
        return Card("Global Play Data",
            _share,
            shareCaption,
            nameRow,
            distanceRow,
            distanceCaption,
            _worldLine,
            _gateLine);
    }

    [MemberNotNull(nameof(_standin), nameof(_lastCall), nameof(_session), nameof(_pairing), nameof(_mapSync), nameof(_captures))]
    Section DiagnosticsCard(Action openLog, Action openProxyLog, Action openCaptures, FolderSize captured)
    {
        _standin = Wrapped("", Kit.Text, P(3, 0, 3, 0));
        _lastCall = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        _session = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        _pairing = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        _mapSync = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        var days = Choice(DayChoices, _config.CapturesDays, n => $"{n} days");
        var size = Choice(SizeChoices, _config.CapturesMegabytes, n => CaptureKeeper.Limit(n));
        days.SelectedIndexChanged += (_, _) =>
        {
            if (days.SelectedItem is not Option { } option || _config.CapturesDays == option.Value)
                return;
            _config.CapturesDays = option.Value;
            PreferencesChanged?.Invoke();
            CapturesChanged?.Invoke();
        };
        size.SelectedIndexChanged += (_, _) =>
        {
            if (size.SelectedItem is not Option { } option || _config.CapturesMegabytes == option.Value)
                return;
            _config.CapturesMegabytes = option.Value;
            PreferencesChanged?.Invoke();
            CapturesChanged?.Invoke();
        };
        days.Margin = P(0, 3, 8, 3);
        size.Margin = P(0, 3, 3, 3);
        var keep = Flow(P(0, 6, 0, 0), Words("Keep captures for", P(3, 0, 6, 0)), days, Words("up to", P(0, 0, 6, 0)), size);
        var captures = new KitButton { Text = "Open captures folder", AutoSize = true, Anchor = AnchorStyles.Left, Margin = P(3, 3, 8, 3) };
        captures.Click += (_, _) => openCaptures();
        _captures = Words("", P(0, 0, 3, 0));
        _captures.ForeColor = Kit.Faint;
        ShowCaptures(captured);
        var capturesRow = Flow(P(0, 3, 0, 0), captures, _captures);

        var log = Link("Open log");
        log.Click += (_, _) => openLog();
        var proxyLog = Link("Open bridge log");
        proxyLog.Click += (_, _) => openProxyLog();
        return Card("Diagnostics",
            _standin,
            _lastCall,
            _pairing,
            _mapSync,
            _session,
            keep,
            capturesRow,
            Flow(P(0, 6, 0, 0), log, proxyLog));
    }

    [MemberNotNull(nameof(_startWithWindows), nameof(_autostartLine), nameof(_dataFolder), nameof(_shortcutStart), nameof(_shortcutDesktop))]
    Section GeneralCard()
    {
        var start = StartChoice();
        start.Margin = P(0, 3, 3, 3);
        var startRow = Flow(P(0, 0, 0, 6), Words("Open the Journal on", P(3, 0, 6, 0)), start);
        _startWithWindows = Check("Start Ocarina Notes with Windows", _config.StartWithWindows, P(3, 0, 3, 0), on => StartWithWindowsChanged?.Invoke(on));
        _autostartLine = Wrapped("", Kit.Faint, P(3, 3, 3, 0));
        _dataFolder = new KitPathField(Path.TrimEndingDirectorySeparator(DataDir.Root));
        var openData = new KitButton { Text = "Open", AutoSize = true };
        openData.Click += (_, _) => Reveal(DataDir.Root);
        var dataRow = new PathRow(_dataFolder, openData) { Margin = P(3, 3, 3, 3) };
        _shortcutStart = Check(StartMenuSwitch, _config.ShortcutStart, P(3, 6, 3, 0), on =>
        {
            if (_config.ShortcutStart == on)
                return;
            _config.ShortcutStart = on;
            ShortcutsChanged?.Invoke();
        });
        _shortcutDesktop = Check(DesktopSwitch, _config.ShortcutDesktop, P(3, 0, 3, 0), on =>
        {
            if (_config.ShortcutDesktop == on)
                return;
            _config.ShortcutDesktop = on;
            ShortcutsChanged?.Invoke();
        });
        Hide(_shortcutStart, !Installation.Installed);
        Hide(_shortcutDesktop, !Installation.Installed);
        var welcome = Link("Welcome wizard");
        welcome.Margin = P(3, 9, 3, 3);
        welcome.Click += (_, _) => WelcomeRequested?.Invoke();
        return Card("General",
            startRow,
            _startWithWindows,
            _autostartLine,
            _shortcutStart,
            _shortcutDesktop,
            Words("Data folder", P(3, 6, 3, 0)),
            dataRow,
            welcome);
    }

    [MemberNotNull(nameof(_checkUpdates), nameof(_updateResult), nameof(_checkNow), nameof(_releaseNotes), nameof(_restartUpdate), nameof(_restartLine), nameof(_viewRelease), nameof(_offerRows))]
    Section UpdatesCard()
    {
        var releaseNotesLink = Link("Release notes");
        releaseNotesLink.Click += (_, _) => Reveal(Updater.ReleasesPage);
        _checkUpdates = Check("Automatically check for updates",_config.CheckForUpdates, P(3, 6, 3, 0), on =>
        {
            if (_config.CheckForUpdates == on)
                return;
            _config.CheckForUpdates = on;
            PreferencesChanged?.Invoke();
        });
        _updateResult = Words("", P(0, 0, 3, 0));
        _updateResult.ForeColor = Kit.Faint;
        _checkNow = new KitButton { Text = "Check now", AutoSize = true, Anchor = AnchorStyles.Left, Margin = P(3, 3, 8, 3) };
        _checkNow.Click += (_, _) =>
        {
            _updateResult.Text = "Checking…";
            CheckUpdatesNow?.Invoke();
        };
        _releaseNotes = new ReleaseNotesBox
        {
            Font = SystemFonts.MessageBoxFont,
            BackColor = Kit.Body,
            ForeColor = Kit.Text,
            Height = S(180),
            Margin = P(3, 6, 3, 3)
        };
        Kit.Theme(_releaseNotes, "DarkMode_Explorer");
        KitScrollbar.Thin(_releaseNotes);
        _restartUpdate = new KitButton { Text = "Restart to update", AutoSize = true, Anchor = AnchorStyles.Left, Margin = P(0, 3, 8, 3) };
        _restartUpdate.Click += (_, _) => UpdateRequested?.Invoke();
        _restartLine = Words("", P(0, 0, 3, 0));
        _restartLine.ForeColor = Kit.Faint;
        _viewRelease = Link("View on GitHub");
        _viewRelease.Margin = P(3, 3, 3, 0);
        _viewRelease.Click += (_, _) => Reveal(_releasePage);
        var restartRow = Flow(P(0, 3, 0, 0), _restartUpdate, _restartLine);
        _offerRows = new Control[] { _releaseNotes, restartRow, _viewRelease };
        var updateRows = Updater.Channel is null
            ? new Control[] { Words($"Version {Updater.CurrentText}", P(3, 0, 3, 0)), releaseNotesLink, Wrapped("Updates are off: this copy was built from source.", Kit.Faint, P(3, 6, 3, 0)) }
            : new Control[] { Words($"Version {Updater.CurrentText}", P(3, 0, 3, 0)), releaseNotesLink, _checkUpdates, Flow(P(0, 3, 0, 0), _checkNow, _updateResult) }.Concat(_offerRows).ToArray();
        foreach (var row in _offerRows)
            Hide(row, true);
        return Card("Updates", updateRows);
    }

    [MemberNotNull(nameof(_timelineNotices), nameof(_amiiboNotices), nameof(_jukeboxNotices))]
    Section NotificationsCard()
    {
        _timelineNotices = Check("Show a notification for each new Timeline item", _config.TimelineNotices, P(3, 0, 3, 3), on =>
        {
            if (_config.TimelineNotices == on)
                return;
            _config.TimelineNotices = on;
            PreferencesChanged?.Invoke();
        });
        _amiiboNotices = Check("Show a notice for each card read", _config.AmiiboNotices, P(3, 0, 3, 0), on =>
        {
            if (_config.AmiiboNotices == on)
                return;
            _config.AmiiboNotices = on;
            PreferencesChanged?.Invoke();
        });
        _jukeboxNotices = Check("Show a notice when the Jukebox's music changes piece", _config.JukeboxNotices, P(3, 6, 3, 0), on =>
        {
            if (_config.JukeboxNotices == on)
                return;
            _config.JukeboxNotices = on;
            PreferencesChanged?.Invoke();
        });
        Hide(_jukeboxNotices, !Features.Jukebox);
        var amiiboCaption = Wrapped("Triforce's own amiibo notices stay held back while Ocarina Notes runs, so with this off a card read shows nothing.", Kit.Faint, P(3, 3, 3, 0));
        var linger = Choice(LingerChoices, _config.NoticeSeconds, n => $"{n} seconds");
        linger.Margin = P(0, 3, 12, 3);
        linger.SelectedIndexChanged += (_, _) =>
        {
            if (linger.SelectedItem is not Option { } option || _config.NoticeSeconds == option.Value)
                return;
            _config.NoticeSeconds = option.Value;
            PreferencesChanged?.Invoke();
        };
        var sample = new KitButton { Text = "Show a sample", AutoSize = true, Anchor = AnchorStyles.Left, Margin = P(0, 3, 3, 3) };
        sample.Click += (_, _) => SampleRequested?.Invoke();
        var lingerRow = Flow(P(0, 6, 0, 0), Words("Keep on screen for", P(3, 0, 6, 0)), linger, sample);
        return Card("Notifications",
            _timelineNotices,
            _amiiboNotices,
            amiiboCaption,
            _jukeboxNotices,
            lingerRow);
    }

    [MemberNotNull(nameof(_noSpoilers), nameof(_spoilers))]
    Section SpoilersCard()
    {
        _noSpoilers = Check("No spoilers mode", _config.NoSpoilers, P(3, 0, 3, 0), on =>
        {
            if (_syncing || _config.NoSpoilers == on)
                return;
            _config.SetSpoilers(on);
            ShowSpoilers();
            SpoilersSaved(true);
        });
        var spoilersCaption = Wrapped("All content that the current save has not reached will be hidden", Kit.Faint, P(3, 3, 3, 6));
        (KitCheckBox, Func<bool>, Action<bool>) Spoiler(string text, Func<bool> own, Action<bool> set, bool map)
        {
            var box = Check(text, own(), P(3, 0, 3, 3), on =>
            {
                if (_syncing)
                    return;
                if (_config.NoSpoilers)
                {
                    if (on)
                        return;
                    _config.SetSpoilers(true);
                }
                else if (own() == on)
                    return;
                set(on);
                _config.SpoilerChanged();
                ShowSpoilers();
                SpoilersSaved(map);
            });
            return (box, own, set);
        }
        _spoilers = new[]
        {
            Spoiler("Map: hide places not visited", () => _config.HideUnvisited, on => _config.HideUnvisited = on, true),
            Spoiler("Hall of Fallen Foes: hide until Link enters it", () => _config.HideHallUntilEntered, on => _config.HideHallUntilEntered = on, false),
            Spoiler("Threads of Time: hide each quest's next step", () => _config.HideNextSteps, on => _config.HideNextSteps = on, false),
            Spoiler("Play Ocarina: hide songs not learned", () => _config.HideUnlearnedSongs, on => _config.HideUnlearnedSongs = on, false),
            Spoiler("ZELDA Quiz: only ask about what the save has reached", () => _config.QuizReachedOnly, on => _config.QuizReachedOnly = on, false)
        };
        ShowSpoilers();
        return Card("Spoilers", new Control[] { _noSpoilers, spoilersCaption }.Concat(_spoilers.Select(s => (Control)s.Box)).ToArray());
    }

    [MemberNotNull(nameof(_popOutOnTop))]
    Section MapCard()
    {
        _popOutOnTop = Check("Keep the popped-out map on top of other windows", _config.MapPopOutPinned, P(3, 0, 3, 0), on =>
        {
            if (_config.MapPopOutPinned == on)
                return;
            _config.MapPopOutPinned = on;
            PreferencesChanged?.Invoke();
            MapDefaultsChanged?.Invoke();
        });
        return Card("Map",
            _popOutOnTop);
    }

    [MemberNotNull(nameof(_recordingsFolder))]
    Section OcarinaCard()
    {
        var recognize = Check("Recognize recorded songs", _config.RecognizeCompositions, P(3, 0, 3, 3), on =>
        {
            if (_config.RecognizeCompositions == on)
                return;
            _config.RecognizeCompositions = on;
            PreferencesChanged?.Invoke();
        });
        var n64 = Check("N64 Mode", _config.N64Mode, P(3, 0, 3, 0), on =>
        {
            if (_config.N64Mode == on)
                return;
            _config.N64Mode = on;
            PreferencesChanged?.Invoke();
        });
        var n64Caption = Wrapped("Notes show as the N64's A and C buttons, and the C-Down note moves from R to the controller's bottom face button, and the keyboard plays A from Space and the C buttons from the arrow keys.", Kit.Faint, P(3, 3, 3, 0));
        _recordingsFolder = new KitPathField(_compositions.Folder);
        var browseRecordings = new KitButton { Text = "Browse…", AutoSize = true };
        browseRecordings.Click += (_, _) => BrowseRecordings();
        var openRecordings = new KitButton { Text = "Open", AutoSize = true };
        openRecordings.Click += (_, _) => Reveal(_compositions.Folder);
        var recordingsRow = new PathRow(_recordingsFolder, browseRecordings, openRecordings) { Margin = P(3, 3, 3, 0) };
        var recordingsCaption = Wrapped($"Each recording is a {Compositions.Extension} file here. Songs dropped into this folder from outside appear in the Library.", Kit.Faint, P(3, 3, 3, 0));
        return Card("Play Ocarina",
            recognize,
            n64,
            n64Caption,
            Words("Recordings folder", P(3, 6, 3, 0)),
            recordingsRow,
            recordingsCaption);
    }

    Section JukeboxCard()
    {
        var muteGame = Check("Mute the game while a track plays", _config.JukeboxMuteGame, P(3, 0, 3, 0), on =>
        {
            if (_config.JukeboxMuteGame == on)
                return;
            _config.JukeboxMuteGame = on;
            PreferencesChanged?.Invoke();
        });
        return Card("Jukebox", muteGame);
    }

    Padding P(int left, int top, int right, int bottom) => new(S(left), S(top), S(right), S(bottom));

    static Label Wrapped(string text, Color colour, Padding margin) => new KitLabel { Text = text, AutoSize = false, ForeColor = colour, BackColor = Kit.Raised, Margin = margin };

    static KitLabel Words(string text, Padding margin) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Kit.Text, BackColor = Kit.Raised, Margin = margin };

    static KitCheckBox Check(string text, bool on, Padding margin, Action<bool> changed)
    {
        var box = new KitCheckBox { Text = text, AutoSize = true, Checked = on, Margin = margin };
        box.CheckedChanged += (_, _) => changed(box.Checked);
        return box;
    }

    static FlowLayoutPanel Flow(Padding margin, params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = false, WrapContents = true, Margin = margin, Padding = Padding.Empty, BackColor = Kit.Raised };
        flow.Controls.AddRange(controls);
        return flow;
    }

    KitButton Link(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = P(3, 3, 8, 3)
    };

    sealed record Section(KitCard Card, Control[] Rows);

    static Section Card(string heading, params Control[] rows)
    {
        var body = new Panel { BackColor = Kit.Raised };
        body.Controls.AddRange(rows);
        return new Section(new KitCard(heading, body, boxed: true), rows);
    }

    void Later()
    {
        if (_arranging || _pending || !IsHandleCreated || IsDisposed)
            return;
        if (!Visible)
        {
            _stale = true;
            return;
        }
        _pending = true;
        BeginInvoke(() =>
        {
            _pending = false;
            if (!IsDisposed)
                Reflow();
        });
    }

    void Reflow()
    {
        if (_arranging || IsDisposed)
            return;
        _arranging = true;
        try
        {
            foreach (var combo in _combos)
                FitCombo(combo);
            var bar = _scroll.VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth;
            var width = _scroll.ClientSize.Width - bar - S(Gutter);
            if (width <= 0)
                return;
            _sheet.SuspendLayout();
            var top = 0;
            int bottom;
            if (width >= S(LeastColumn) * 2 + S(ColumnGap))
            {
                var column = (width - S(ColumnGap)) / 2;
                bottom = Math.Max(Stack(_left, 0, top, column), Stack(_right, column + S(ColumnGap), top, column));
            }
            else
                bottom = Stack(_right, 0, Stack(_left, 0, top, width) + S(CardGap), width);
            _sheet.ResumeLayout(false);
            _sheet.Size = new Size(width, bottom + S(12));
        }
        finally
        {
            _arranging = false;
        }
    }

    static Size Measure(Label label, int width)
    {
        var size = label.GetPreferredSize(new Size(width, 0));
        return width > 0 ? new Size(Math.Min(size.Width, width), size.Height) : size;
    }

    int Stack(Section[] sections, int x, int y, int width)
    {
        foreach (var (card, rows) in sections)
        {
            var height = Column(rows, 0, 0, Math.Max(0, width - card.Padding.Horizontal));
            card.Bounds = new Rectangle(x, y, width, card.Chrome + height);
            y = card.Bottom + S(CardGap);
        }
        return y - S(CardGap);
    }

    static int Column(Control[] rows, int x, int y, int width)
    {
        foreach (var row in rows)
        {
            if (row.Tag as string == HiddenRow)
                continue;
            var margin = row.Margin;
            var room = Math.Max(0, width - margin.Horizontal);
            var location = new Point(x + margin.Left, y + margin.Top);
            switch (row)
            {
                case PathRow path:
                    path.Bounds = new Rectangle(location, new Size(room, path.RowHeight));
                    break;
                case TextBoxBase { Multiline: true } box:
                    box.Bounds = new Rectangle(location, new Size(room, box.Height));
                    break;
                case FlowLayoutPanel flow:
                    flow.Bounds = new Rectangle(location, new Size(room, flow.GetPreferredSize(new Size(room, 0)).Height));
                    break;
                case Label { AutoSize: false } label:
                    label.Bounds = new Rectangle(location, new Size(room, label.Text.Length == 0 ? 0 : Measure(label, room).Height));
                    break;
                default:
                    row.Location = location;
                    break;
            }
            y = row.Bottom + margin.Bottom;
        }
        return y;
    }

    static void FitCombo(KitDropdown combo)
    {
        var width = combo.WidthFor();
        if (combo.Width != width)
            combo.Width = width;
    }

    public override void Tick()
    {
        ShowSpoilers();
        if (_popOutOnTop.Checked != _config.MapPopOutPinned)
            _popOutOnTop.Checked = _config.MapPopOutPinned;
        var studio = PhotoExport.Folder(_config);
        if (_studioFolder.Text != studio)
            _studioFolder.Text = studio;
        var recordings = _compositions.Folder;
        if (_recordingsFolder.Text != recordings)
            _recordingsFolder.Text = recordings;
    }

    public override void Entering()
    {
        Tick();
        UpdateButtons();
        ShowWorld(_world.Status());
        Rest();
    }

    void Rest()
    {
        if (IsHandleCreated)
            BeginInvoke(() =>
            {
                if (!IsDisposed && Visible)
                    _scroll.Focus();
            });
    }

    public void ShowChoices()
    {
        ShowSpoilers();
        if (_checkUpdates.Checked != _config.CheckForUpdates)
            _checkUpdates.Checked = _config.CheckForUpdates;
        if (_shareName.Text != _config.GlobalPlayDataName)
            _shareName.Text = _config.GlobalPlayDataName;
        SetStartWithWindows(_config.StartWithWindows);
        if (_timelineNotices.Checked != _config.TimelineNotices)
            _timelineNotices.Checked = _config.TimelineNotices;
        if (_amiiboNotices.Checked != _config.AmiiboNotices)
            _amiiboNotices.Checked = _config.AmiiboNotices;
        if (_jukeboxNotices.Checked != _config.JukeboxNotices)
            _jukeboxNotices.Checked = _config.JukeboxNotices;
        if (_shortcutStart.Checked != _config.ShortcutStart)
            _shortcutStart.Checked = _config.ShortcutStart;
        if (_shortcutDesktop.Checked != _config.ShortcutDesktop)
            _shortcutDesktop.Checked = _config.ShortcutDesktop;
        ShowWorld(_world.Status());
    }

    void ShowSpoilers()
    {
        _syncing = true;
        try
        {
            var all = _config.NoSpoilers;
            if (_noSpoilers.Checked != all)
                _noSpoilers.Checked = all;
            foreach (var (box, own, _) in _spoilers)
            {
                var shown = all || own();
                if (box.Checked != shown)
                    box.Checked = shown;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    void SpoilersSaved(bool map)
    {
        PreferencesChanged?.Invoke();
        SpoilersChanged?.Invoke();
        if (map)
            MapDefaultsChanged?.Invoke();
    }

    public const string StartMenuSwitch = "Add Ocarina Notes to the Start menu";
    public const string DesktopSwitch = "Add a Desktop shortcut";

    public void ShowStandin(Standin standin)
    {
        var state = standin.Failure is { } failure ? $"not running: {failure}" : $"{standin.Recorded} call{(standin.Recorded == 1 ? "" : "s")} recorded";
        _standin.Text = $"127.0.0.1:{_config.StandinPort} · {state}";
        _lastCall.Text = standin.LastCall is { } call ? $"Last call: {call.Path}, {When.Relative(call.At)}" : "No calls yet";
        _pairing.Text = standin.Map.PairingLine();
        _mapSync.Text = standin.Map.SyncLine();
        _session.Text = standin.Map.SessionLine();
    }

    public void ShowCaptures(FolderSize size) => _captures.Text = $"Captures: {size.Text}";

    public void ShowWorld(WorldStatus status)
    {
        _syncing = true;
        try
        {
            _share.Checked = status.On;
            _share.Enabled = status.On || status.CanTurnOn;
        }
        finally
        {
            _syncing = false;
        }
        _worldLine.Text = WorldLine(status);
        _gateLine.Text = status.GateSaved && !status.On
            ? "Sharing was once on for this game's profile, so the game still offers its Hall of Fallen Foes times. Ocarina Notes refuses them and shares nothing."
            : "";
    }

    public static string WorldLine(WorldStatus status)
    {
        if (status.Withdrawing)
            return status.Problem is { } problem ? $"Deleting what you sent… ({problem})" : "Deleting what you sent…";
        if (!status.On && status.ShareAgainAt is { } again)
            return $"You can share again {When.Relative(again)}";
        var sentLine = status.LastSent is { } sent ? $"Last sent {When.Relative(sent)}" : "Not sent yet";
        return sentLine + (status.LastFetch is { } fetched ? $" · last fetched {When.Relative(fetched)}" : "");
    }


    public static bool ConfirmStopSharing(IWin32Window? owner) => KitDialog.Show(owner, "Stop sharing?",
        "Everything this install sent to Ocarina Notes' service is deleted, and Heroes of Time and the Leaderboards close. Contributions older than 90 days remain only inside the anonymous Heroes of Time totals. You can share again after 24 hours. Your own data on this computer stays.",
        "Stop sharing");

    async Task ShareChanged(bool on)
    {
        if (_syncing || _config.GlobalPlayData == on)
            return;
        if (!on && !ConfirmStopSharing(FindForm()))
        {
            ShowWorld(_world.Status());
            return;
        }
        if (on)
        {
            _config.GlobalPlayData = true;
            PreferencesChanged?.Invoke();
            await _world.TurnOnAsync();
        }
        else
        {
            _world.StopSharing();
            PreferencesChanged?.Invoke();
        }
        if (IsDisposed)
            return;
        ShowWorld(_world.Status());
        if (!_share.Enabled || _shareName.Focused)
            Rest();
    }

    sealed record Option(int Value, string Text)
    {
        public override string ToString() => Text;
    }

    KitDropdown Choice((int Value, string Text)[] choices, int current, Func<int, string> other)
    {
        var combo = new KitDropdown { Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        foreach (var (value, text) in choices)
            combo.Items.Add(new Option(value, text));
        if (!choices.Any(c => c.Value == current))
            combo.Items.Add(new Option(current, other(current)));
        combo.SelectedItem = combo.Items.Cast<Option>().First(o => o.Value == current);
        _combos.Add(combo);
        return combo;
    }

    static string TabScreenName(TabScreen screen) => screen switch
    {
        TabScreen.Gossip => "Gossip Quests",
        TabScreen.Cards => "Amiibo Cards",
        TabScreen.Quiz => "ZELDA Quiz",
        TabScreen.Map => "Map",
        _ => "Off"
    };

    KitDropdown StartChoice()
    {
        var choices = JournalViews.All.Where(v => v.Starts && v.Offered).Select(v => ((int)v.Page, v.Title)).Append((LastShown, "the last view shown")).ToArray();
        var current = _config.StartView == Config.LastShown ? LastShown : (int)Config.PageNamed(_config.StartView);
        var combo = Choice(choices, choices.Any(c => c.Item1 == current) ? current : (int)JournalPage.Overview, n => JournalViews.Title((JournalPage)n));
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (combo.SelectedItem is not Option { } option)
                return;
            var chosen = option.Value == LastShown ? Config.LastShown : ((JournalPage)option.Value).ToString();
            if (_config.StartView == chosen)
                return;
            _config.StartView = chosen;
            PreferencesChanged?.Invoke();
        };
        return combo;
    }

    void BrowseStudio()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose where Photo Studio exports photos",
            UseDescriptionForTitle = true,
            InitialDirectory = PhotoExport.Folder(_config)
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        _config.StudioFolder = dialog.SelectedPath;
        _studioFolder.Text = PhotoExport.Folder(_config);
        PreferencesChanged?.Invoke();
    }

    void BrowseRecordings()
    {
        var current = _compositions.Folder;
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose where Play Ocarina keeps its recordings",
            UseDescriptionForTitle = true,
            InitialDirectory = current
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var chosen = dialog.SelectedPath;
        if (string.Equals(Path.GetFullPath(chosen), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase))
            return;
        var move = false;
        var held = _compositions.All.Count;
        if (held > 0)
        {
            var choice = KitPrompt.Choose(FindForm(), "Move your recordings?",
                $"{held} recording{(held == 1 ? " is" : "s are")} in {current}. Move {(held == 1 ? "it" : "them")} to the new folder, or leave {(held == 1 ? "it" : "them")} there and show only the songs the new folder holds?",
                "Cancel", "Move them", "Leave them");
            if (choice < 0)
                return;
            move = choice == 0;
        }
        _compositions.Use(chosen, move);
        _recordingsFolder.Text = _compositions.Folder;
        PreferencesChanged?.Invoke();
    }

    void Reveal(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _log.Write($"Settings: could not open {folder}: {e.Message}");
        }
    }

    async Task Run(Func<Outcome> operation)
    {
        _busy = true;
        UpdateButtons();
        _failed = false;
        PaintResult();
        _result.Text = "Working…";
        Outcome outcome;
        try
        {
            outcome = await Task.Run(operation);
        }
        catch (Exception e)
        {
            outcome = new Outcome(false, e.Message);
        }
        _busy = false;
        if (IsDisposed)
            return;
        ShowResult(outcome);
        UpdateButtons();
        InstallChanged?.Invoke();
    }

    void ShowResult(Outcome? outcome)
    {
        _result.Text = outcome?.Message ?? "";
        _failed = outcome is { Ok: false };
        PaintResult();
    }

    void PaintResult()
    {
        _result.ForeColor = _failed ? Kit.Gold : Kit.Faint;
        _result.Font = _failed ? Kit.Bold(Kit.BodySize, this) : Kit.Regular(Kit.BodySize, this);
    }

    const string HiddenRow = "hidden";

    bool AnyGameRunning() => _installer.AnyGameRunning();

    static void Hide(Control row, bool hidden)
    {
        row.Visible = !hidden;
        row.Tag = hidden ? HiddenRow : null;
    }

    public void ShowUpdate(UpdateState state)
    {
        var result = state.Result ?? "";
        if (_updateResult.Text != result)
            _updateResult.Text = result;
        var offer = state.Offer;
        foreach (var row in _offerRows)
            Hide(row, offer is null);
        if (offer is null)
            return;
        _releasePage = offer.Page;
        _viewRelease.Text = state.Manual ? "Download it from GitHub" : "View on GitHub";
        Hide(_restartUpdate.Parent!, state.Manual);
        _releaseNotes.ShowNotes(state.Newer.Select(r =>
            ($"{r.Tag} · {(r.Published == DateTime.MinValue ? "" : When.Short(r.Published.ToLocalTime()))}", r.Notes.Trim())).ToList());
        Later();
    }

    public void ShowUpdateProblem(string problem) => _updateResult.Text = problem;

    void ShowData()
    {
        var running = AnyGameRunning();
        _restartUpdate.Enabled = !running;
        var closing = running ? "Close the game to update" : "";
        if (_restartLine.Text != closing)
            _restartLine.Text = closing;
        string autostart;
        try
        {
            autostart = Autostart.Other() is { } other ? $"Another copy of Ocarina Notes starts with Windows: {other}" : "";
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            autostart = "";
        }
        if (_autostartLine.Text != autostart)
            _autostartLine.Text = autostart;
    }

    void UpdateButtons()
    {
        try
        {
            ShowPorts();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            _log.Write($"Settings: the ports could not be shown: {e.Message}");
        }
        ShowData();
        Later();
    }

    public void StatusChanged()
    {
        if (!_busy)
            UpdateButtons();
    }

    public void SetStartWithWindows(bool enabled)
    {
        if (_startWithWindows.Checked != enabled)
            _startWithWindows.Checked = enabled;
        ShowData();
    }

    sealed class SheetScroll : Panel
    {
        Control? _shown;

        public SheetScroll()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
        }

        protected override Point ScrollToControl(Control activeControl)
        {
            if (activeControl == _shown)
                return DisplayRectangle.Location;
            _shown = activeControl;
            return base.ScrollToControl(activeControl);
        }
    }

    sealed class PathRow : Panel
    {
        readonly Control _field;
        readonly Control[] _buttons;

        public PathRow(Control field, params Control[] buttons)
        {
            _field = field;
            _buttons = buttons;
            BackColor = Kit.Raised;
            field.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            field.Margin = Padding.Empty;
            Controls.Add(field);
            foreach (var button in buttons)
            {
                button.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                Controls.Add(button);
            }
        }

        public int RowHeight => _buttons.Aggregate(_field.Height, (most, button) => Math.Max(most, button.Height));

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            var height = RowHeight;
            var gap = LogicalToDeviceUnits(6);
            var x = ClientSize.Width;
            for (var i = _buttons.Length - 1; i >= 0; i--)
            {
                var button = _buttons[i];
                x -= button.Width;
                button.Location = new Point(x, (height - button.Height) / 2);
                x -= gap;
            }
            _field.Bounds = new Rectangle(0, (height - _field.Height) / 2, Math.Max(0, x), _field.Height);
        }
    }
}
