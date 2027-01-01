using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static OcarinaNotes.WelcomeArt;

namespace OcarinaNotes;

public sealed record WelcomeChoices(bool Share, string Name, bool CheckForUpdates, bool StartWithWindows, bool NoSpoilers, bool Notices, bool StartMenu, bool Desktop);

public sealed class ScanForm : Form
{
    enum Phase { Scanning, Loading, Found, Missing, Data, Sharing, Choices }

    enum Sight { Unseen, Playing, Shrinking, Settled }

    const string SpoilersCaption = "All content that the current save has not reached will be hidden";
    const string NoticesCaption = "A note above the tray for each new Timeline item and each card read, never taking focus from the game";
    const string HeroesLine = "See what other heroes at your point in the adventure had done, and how you compare";
    const string UpdatesFromSource = "Updates are off: this copy was built from source.";
    const int PageLeft = 64;
    const int PageTitle = 34;
    const int ShareTop = 400;
    const int HeroesTop = 102;
    const int HeroesHeight = 240;
    const double HeroesPace = 1.35;
    const double ShrinkSeconds = 0.9;
    const int ChoicesTop = 112;
    const int ChoiceStep = 88;
    const int ShortStep = 50;
    const int SeparatorGap = 22;
    const int ScanSeconds = 30;
    const int MoreSeconds = 12;
    const int CaptionHeight = 52;
    const int RowsTop = 362;
    const int RowStep = 34;
    const int ReasonStep = 30;
    const int HomeStep = 48;

    static readonly (string Icon, string Label, string Text)[] Sources =
    {
        (KitArt.SavesIcon, "Your save", "Everything the game has saved: your progress, your quests, your records and your totals, from the very start of your adventure. Ocarina Notes reads it even with the game closed."),
        (KitArt.Crest, "ZELDA NOTES, live", "While you play, the game tells Ocarina Notes where Link is, what you find and every photo it takes, just as it would tell the ZELDA NOTES app."),
        (KitArt.RecordIcon, "Kept by Ocarina Notes", "Ocarina Notes keeps what the game tells it, day by day: your Timeline, your sessions, your records as they fall. These begin today, so your totals cover your whole adventure while the details fill in as you play.")
    };

    readonly Config _config;
    readonly Logger _log;
    readonly Bitmap? _fallback;
    Bitmap? _portLogo;
    readonly KitButton _change;
    readonly List<(Port Port, KitCheckBox Box)> _switches = new();
    string? _home;
    bool _homeSettled;
    Bitmap? _blurred;
    readonly KitButton _accept;
    readonly KitButton _browse;
    readonly KitButton _back;
    readonly KitButton _next;
    readonly KitCheckBox _share;
    readonly KitCheckBox _updates;
    readonly KitCheckBox _autostart;
    readonly KitCheckBox _spoilers;
    readonly KitCheckBox _notices;
    readonly KitCheckBox _startMenu;
    readonly KitCheckBox _desktop;
    readonly TextBox _name;
    readonly KitField _nameField;
    readonly WorldStatus? _again;
    readonly Installer _installer;
    readonly SetupFlow _setup;
    HeroCurve? _heroes;
    Sight _sight;
    double _shrinkAt;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    Font _title = null!;
    Font _label = null!;
    Font _path = null!;
    Font _files = null!;
    Font _hero = null!;
    List<Bitmap> _items = new();
    Dictionary<string, string> _found = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _versions = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _otherGames = new(StringComparer.OrdinalIgnoreCase);
    Phase _phase;
    double _since;
    string? _error;
    int _attempt;
    bool _busy;

    public KitArt? Art { get; private set; }

    public WelcomeChoices? Chosen { get; private set; }

    public ScanForm(Config config, Logger log, WorldStatus? again = null)
    {
        _config = config;
        _log = log;
        _again = again;
        _phase = again is null ? Phase.Scanning : Phase.Data;
        Text = "Ocarina Notes";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        _fallback = Icon.ExtractIcon(Environment.ProcessPath!, 0, 256)?.ToBitmap();
        StartPosition = again is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        ShowInTaskbar = again is null;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        Kit.Apply(this);
        ClientSize = _again is null ? new Size(S(560), S(540)) : new Size(S(780), S(660));
        Refonts();

        _installer = new Installer(config, log);
        _setup = new SetupFlow(log, _installer);
        _accept = new KitButton { Text = "Install the bridge", AutoSize = true, Visible = false };
        _accept.Click += (_, _) =>
        {
            if (Installation.Setup)
                SetupGo();
            else
                InstallAll();
        };
        _browse = new KitButton { Text = "Browse…", AutoSize = true, Visible = false };
        _browse.Click += (_, _) => Browse();
        _change = new KitButton { Text = "Change…", AutoSize = true, Visible = false };
        _change.Click += (_, _) => ChangeHome();
        _back = new KitButton { Text = "Back", AutoSize = true, Visible = false };
        _back.Click += (_, _) => Back();
        _next = new KitButton { Text = "Next", AutoSize = true, Visible = false };
        _next.Click += (_, _) => Next();
        _share = Switch("Share my play data", again?.On ?? true);
        _share.CheckedChanged += (_, _) =>
        {
            ShareColour();
            ShowHeroes();
            Invalidate();
        };
        ShareColour();
        _updates = Switch("Check for updates", config.CheckForUpdates);
        _autostart = Switch("Start Ocarina Notes with Windows", config.StartWithWindows);
        _spoilers = Switch("NO SPOILERS MODE", again is null || config.NoSpoilers);
        _notices = Switch("Show notifications", config.TimelineNotices || config.AmiiboNotices);
        _startMenu = Switch(SettingsView.StartMenuSwitch, config.ShortcutStart);
        _desktop = Switch(SettingsView.DesktopSwitch, config.ShortcutDesktop);
        _name = new TextBox { MaxLength = 32, Width = S(260), Text = config.GlobalPlayDataName };
        _nameField = new KitField(_name) { Visible = false };
        Controls.Add(_accept);
        Controls.Add(_browse);
        Controls.Add(_change);
        Controls.Add(_back);
        Controls.Add(_next);
        Controls.Add(_share);
        Controls.Add(_spoilers);
        Controls.Add(_notices);
        Controls.Add(_updates);
        Controls.Add(_desktop);
        Controls.Add(_startMenu);
        Controls.Add(_autostart);
        Controls.Add(_nameField);
        AcceptButton = _accept;
        Refonts();

        _timer.Tick += (_, _) => Tick();
        Shown += async (_, _) =>
        {
            if (_again is not null)
            {
                _timer.Start();
                Begin(Phase.Data);
            }
            else if (Installation.Installed && config.KnownPorts().Where(k => k.Port.Matches(k.Folder)).ToDictionary(k => k.Port.Name, k => k.Folder) is { Count: > 0 } known)
            {
                _timer.Start();
                await Reveal(known);
                if (!IsDisposed)
                    InstallAll();
            }
            else if (Installation.Setup && SetupFlow.Older() is { } older)
            {
                _timer.Start();
                _home = older.Home;
                _homeSettled = true;
                await Reveal(older.Ports);
            }
            else
                await Scan();
        };
        Resize += (_, _) => PlaceButtons();
    }

    static KitCheckBox Switch(string text, bool on) => new() { Text = text, AutoSize = true, Checked = on, Visible = false, BackColor = Color.Transparent };

    bool Page => _phase is Phase.Data or Phase.Sharing or Phase.Choices;

    bool Shares => _again is not null || _found.Count > 0;

    bool ShareLocked => _again is { } status && !status.On && !status.CanTurnOn;

    void ShareColour() => _share.ForeColor = _share.Checked ? Kit.Gold : Kit.Text;

    void Refonts()
    {
        _title = Kit.Bold(Kit.BodySize * 1.7f, this);
        _label = Kit.Bold(Kit.BodySize * 1.15f, this);
        _path = Kit.Regular(Kit.BodySize * 1.15f, this);
        _files = Kit.Bold(Kit.BodySize * 1.45f, this);
        _hero = Kit.Glyphs(Kit.BodySize * 4.6f, this);
        if (_share is null)
            return;
        foreach (var box in new[] { _share, _updates, _autostart, _spoilers, _notices, _startMenu, _desktop })
        {
            box.Font = box == _share || box == _spoilers ? _label : _path;
            box.Size = box.GetPreferredSize(Size.Empty);
        }
    }

    double Now => _clock.Elapsed.TotalSeconds;

    double Age => Now - _since;

    PointF Centre => new(ClientSize.Width / 2f, S(165));

    int S(int value) => (int)Math.Round(value * DeviceDpi / 96.0);

    async Task Scan()
    {
        ResizeFor(Phase.Scanning);
        _timer.Start();
        var stop = new CancellationTokenSource(TimeSpan.FromSeconds(ScanSeconds));
        var scan = Task.Run(() =>
        {
            try
            {
                return PortScan.Find(Port.All, stop.Token, () => stop.CancelAfter(TimeSpan.FromSeconds(MoreSeconds)), _config.TestScan);
            }
            catch (Exception e)
            {
                _log.Write($"Could not look for the game: {e.Message}");
                return new Dictionary<string, string>();
            }
        });
        var minimum = Task.Delay(1200);
        var done = await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(ScanSeconds)));
        if (IsDisposed)
            return;
        if (done != scan)
        {
            _log.Write($"Scan: the drives were not read whole within {ScanSeconds} s");
            stop.Cancel();
            await scan;
        }
        await minimum;
        if (IsDisposed)
            return;
        if (scan.Result.Count > 0)
            await Reveal(scan.Result);
        else
            Begin(Phase.Missing);
    }

    Port Target => Port.All.First(p => _found.ContainsKey(p.Name));

    bool OwnHome => Installation.Setup && _home is not null && !(_found.TryGetValue(Port.Triforce.Name, out var triforce) && TriforceFiles.SameRoot(_home, Installation.In(triforce)));

    void SettleHome()
    {
        if (!Installation.Setup || _homeSettled)
            return;
        _home = _found.TryGetValue(Port.Triforce.Name, out var triforce) ? Installation.In(triforce) : Installation.ProposedHome;
    }

    async Task Reveal(Dictionary<string, string> found)
    {
        _found = new(found, StringComparer.OrdinalIgnoreCase);
        _error = null;
        _versions.Clear();
        _otherGames.Clear();
        foreach (var port in Port.All)
            if (_found.TryGetValue(port.Name, out var folder))
            {
                var version = port.Version(folder);
                if (version is not null)
                    _versions[port.Name] = version;
                if (port.OtherGame(folder) is { } other)
                    _otherGames[port.Name] = other;
                _log.Write($"Found {port.Name}{(version is null ? "" : $" {version}")} at {folder}{(_otherGames.ContainsKey(port.Name) ? ", built from another game version" : "")}");
            }
        var attempt = ++_attempt;
        SettleHome();
        Switches();
        LoadLogo(_found[Target.Name]);
        Begin(Phase.Loading);
        await Prepare(_found[Target.Name], 8);
        if (!IsDisposed && attempt == _attempt)
            Begin(Phase.Found);
    }

    void Switches()
    {
        var was = _switches.ToDictionary(s => s.Port, s => s.Box.Checked);
        foreach (var (_, box) in _switches)
            box.Dispose();
        _switches.Clear();
        foreach (var port in Port.All.Where(p => _found.ContainsKey(p.Name)))
        {
            var known = !_otherGames.ContainsKey(port.Name);
            var box = Switch(_versions.TryGetValue(port.Name, out var version) ? $"{port.Name} {version}" : port.Name, known && was.GetValueOrDefault(port, true));
            box.Enabled = known;
            box.Font = _label;
            box.Size = box.GetPreferredSize(Size.Empty);
            box.CheckedChanged += (_, _) => _accept.Enabled = !_busy && Bridged().Count > 0;
            _switches.Add((port, box));
            Controls.Add(box);
        }
    }

    List<string> Bridged() => _switches.Where(s => s.Box.Checked).Select(s => s.Port.Name).ToList();

    bool Asks => _phase == Phase.Found && !Installation.Installed && (!Installation.Setup || _home is null || SetupFlow.ActionFor(_home) == SetupAction.Install);

    void ChangeHome()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose where Ocarina Notes is installed",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(Installation.UserPrograms) ? Installation.UserPrograms : ""
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        var home = Installation.HomeIn(dialog.SelectedPath);
        _error = Installation.Refused(home);
        if (_error is null)
        {
            _home = home;
            _homeSettled = true;
            _accept.Text = AcceptText();
        }
        PlaceButtons();
        Invalidate();
    }

    void LoadLogo(string folder)
    {
        _portLogo?.Dispose();
        _portLogo = null;
        try
        {
            var exe = Target.Exe(folder);
            if (File.Exists(exe))
                _portLogo = Icon.ExtractIcon(exe, 0, 256)?.ToBitmap();
        }
        catch (Exception e)
        {
            _log.Write($"Scan: could not read {Target.Name}'s logo: {e.Message}");
        }
    }

    async Task Prepare(string folder, int items)
    {
        var source = GameSource.Of(Target.PackageIn(folder)) ?? GameSource.None;
        if (Art is null)
            Art = new KitArt(_log, source);
        else
            Art.SetSource(source);
        var art = Art;
        var picked = Task.Run(() =>
        {
            try
            {
                return KitArt.RandomItems(source, items);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new List<Bitmap>();
            }
        });
        try
        {
            await Task.WhenAll(art.Loading, picked);
        }
        catch (Exception e)
        {
            _log.Write($"Kit: loading for the scan failed: {e.Message}");
        }
        if (IsDisposed)
            return;
        Kit.Use(art.Current);
        Refonts();
        PlaceButtons();
        foreach (var item in _items)
            item.Dispose();
        _items = picked.IsCompletedSuccessfully ? picked.Result : new();
    }

    int FoundExtra => Math.Max(0, _found.Count - 1) * RowStep + _otherGames.Count * ReasonStep + (OwnHome ? HomeStep : 0);

    void ResizeFor(Phase phase)
    {
        var size = phase is Phase.Scanning or Phase.Missing ? new Size(S(560), S(540)) : new Size(S(780), S(660) + (phase == Phase.Found ? S(FoundExtra) : 0));
        if (ClientSize == size)
            return;
        var centre = new Point(Location.X + ClientSize.Width / 2, Location.Y + ClientSize.Height / 2);
        ClientSize = size;
        var area = Screen.FromPoint(centre).WorkingArea;
        Location = new Point(
            Math.Clamp(centre.X - size.Width / 2, area.Left, Math.Max(area.Left, area.Right - size.Width)),
            Math.Clamp(centre.Y - size.Height / 2, area.Top, Math.Max(area.Top, area.Bottom - size.Height)));
    }

    void Begin(Phase phase)
    {
        ResizeFor(phase);
        _phase = phase;
        _since = Now;
        _accept.Visible = false;
        _browse.Visible = phase == Phase.Missing;
        _accept.Text = AcceptText();
        _busy = false;
        _accept.Enabled = phase != Phase.Found || Installation.Installed || !Asks || Bridged().Count > 0;
        _change.Visible = false;
        foreach (var (_, box) in _switches)
            box.Visible = false;
        if (phase == Phase.Sharing)
            PlayHeroes();
        _next.Text = phase != Phase.Choices ? "Next" : _again is null ? "Start" : "Done";
        _share.Enabled = Shares && !ShareLocked;
        if (!Shares)
            _share.Checked = false;
        ShareColour();
        ShowPage();
        _updates.Visible = phase == Phase.Choices && Updater.Channel is not null;
        _updates.Enabled = Updater.Channel is not null;
        _autostart.Visible = phase == Phase.Choices;
        _spoilers.Visible = phase == Phase.Choices;
        _notices.Visible = phase == Phase.Choices;
        _startMenu.Visible = phase == Phase.Choices && Installation.Installed;
        _desktop.Visible = phase == Phase.Choices && Installation.Installed;
        AcceptButton = Page ? _next : _accept;
        PlaceButtons();
        if (_next.Visible)
            _next.Focus();
        Invalidate();
    }

    bool HeroesAlone => _phase == Phase.Sharing && _sight is Sight.Unseen or Sight.Playing;

    Rectangle HeroesWhole => new(0, S(HeroesTop), ClientSize.Width, ClientSize.Height - S(HeroesTop));

    Rectangle HeroesView => new(S(PageLeft), S(HeroesTop), ClientSize.Width - 2 * S(PageLeft), S(HeroesHeight));

    Rectangle HeroesCaption => new(S(PageLeft), HeroesView.Bottom + S(6), HeroesView.Width, S(40));

    void ShowPage()
    {
        var whole = Page && !HeroesAlone;
        _back.Visible = whole && (_phase != Phase.Data || _again is null);
        _next.Visible = whole;
        _share.Visible = whole && _phase == Phase.Sharing;
        _nameField.Visible = whole && _phase == Phase.Sharing && Shares;
        ShowHeroes();
    }

    void ShowHeroes()
    {
        if (_heroes is null)
            return;
        if (_sight == Sight.Settled && !_share.Checked && _blurred is null)
            BlurHeroes();
        _heroes.Visible = _phase == Phase.Sharing && (_sight != Sight.Settled || _share.Checked);
    }

    void PlayHeroes()
    {
        if (_heroes is not null)
            return;
        _sight = Sight.Playing;
        _heroes = new HeroCurve { Enabled = false, TabStop = false, Visible = false, Intro = true, Pace = HeroesPace, Bounds = HeroesWhole };
        _heroes.Show(WelcomeHeroes.Model());
        _heroes.IntroPlayed += () => BeginInvoke(ShrinkHeroes);
        Controls.Add(_heroes);
        _heroes.BringToFront();
    }

    void ShrinkHeroes()
    {
        if (IsDisposed || _sight != Sight.Playing)
            return;
        _sight = Sight.Shrinking;
        _heroes!.Pace = 1;
        _since = _shrinkAt = Now;
        ShowPage();
        PlaceButtons();
        _next.Focus();
    }

    void StepHeroes()
    {
        if (_sight != Sight.Shrinking)
            return;
        var t = Clamp((Now - _shrinkAt) / ShrinkSeconds);
        var k = t * t * (3 - 2 * t);
        var (from, to) = (HeroesWhole, HeroesView);
        int Between(int a, int b) => (int)Math.Round(a + (b - a) * k);
        _heroes!.Bounds = Rectangle.FromLTRB(Between(from.Left, to.Left), Between(from.Top, to.Top), Between(from.Right, to.Right), Between(from.Bottom, to.Bottom));
        if (t < 1)
            return;
        _sight = Sight.Settled;
        ShowHeroes();
    }

    void BlurHeroes()
    {
        var region = Rectangle.Union(HeroesView, HeroesCaption);
        using var layer = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(layer))
        {
            g.Clear(Kit.Body);
            using (var view = new Bitmap(HeroesView.Width, HeroesView.Height, PixelFormat.Format32bppArgb))
            {
                _heroes!.DrawToBitmap(view, new Rectangle(Point.Empty, view.Size));
                g.DrawImageUnscaled(view, HeroesView.X - region.X, HeroesView.Y - region.Y);
            }
            g.TranslateTransform(-region.X, -region.Y);
            Words(g, HeroesLine, _label, Kit.Text, HeroesCaption, 1, true);
        }
        _blurred = Blurred(Pixels(layer), layer.Width, layer.Height, Math.Max(1, S(4)));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (HeroesAlone)
            _heroes?.SkipIntro();
    }

    void Onward()
    {
        if (_config.Welcomed)
            Accept();
        else
            Begin(Phase.Data);
    }

    void Back()
    {
        switch (_phase)
        {
            case Phase.Data:
                Begin(Phase.Found);
                break;
            case Phase.Sharing:
                Begin(Phase.Data);
                break;
            case Phase.Choices:
                Begin(Phase.Sharing);
                break;
        }
    }

    void Next()
    {
        switch (_phase)
        {
            case Phase.Data:
                Begin(Phase.Sharing);
                break;
            case Phase.Sharing:
                Begin(Phase.Choices);
                break;
            case Phase.Choices:
                Finish();
                break;
        }
    }

    void Finish()
    {
        var share = Shares && _share.Checked;
        var updates = Updater.Channel is null ? _config.CheckForUpdates : _updates.Checked;
        if (_again is { } status)
        {
            if (status.On && !share && !SettingsView.ConfirmStopSharing(this))
            {
                _share.Checked = true;
                Begin(Phase.Sharing);
                return;
            }
            Chosen = new WelcomeChoices(share, _name.Text, updates, _autostart.Checked, _spoilers.Checked, _notices.Checked, _startMenu.Checked, _desktop.Checked);
            DialogResult = DialogResult.OK;
            Close();
            return;
        }
        _config.GlobalPlayData = share;
        _config.GlobalPlayDataName = _name.Text;
        _config.CheckForUpdates = updates;
        _config.StartWithWindows = _autostart.Checked;
        try
        {
            if (_autostart.Checked)
                Autostart.Take();
            else
                Autostart.Apply(false);
        }
        catch (Exception e)
        {
            _log.Write($"Could not update Start with Windows: {e.Message}");
        }
        _config.NoSpoilers = _spoilers.Checked;
        _config.TimelineNotices = _notices.Checked;
        _config.AmiiboNotices = _notices.Checked;
        _config.JukeboxNotices = _notices.Checked;
        var shortcuts = "";
        if (Installation.Installed)
        {
            _config.ShortcutStart = _startMenu.Checked;
            _config.ShortcutDesktop = _desktop.Checked;
            try
            {
                Shortcuts.Apply(_startMenu.Checked, _desktop.Checked);
            }
            catch (Exception e)
            {
                _log.Write($"Shortcuts: could not be made: {e.Message}");
            }
            shortcuts = $", Start menu {(_startMenu.Checked ? "on" : "off")}, Desktop {(_desktop.Checked ? "on" : "off")}";
        }
        _config.Welcomed = true;
        _log.Write($"Welcome: passed, sharing {(share ? "on" : "off")}, updates {(updates ? "on" : "off")}, start with Windows {(_autostart.Checked ? "on" : "off")}, no spoilers {(_spoilers.Checked ? "on" : "off")}, notifications {(_notices.Checked ? "on" : "off")}{shortcuts}");
        Accept();
    }

    void Tick()
    {
        if (_phase == Phase.Found && Age > 1.1 + 0.15 * _found.Count && !_accept.Visible)
        {
            _accept.Visible = true;
            _browse.Visible = Asks;
            _change.Visible = Asks && OwnHome;
            foreach (var (_, box) in _switches)
                box.Visible = Asks;
            PlaceButtons();
            _accept.Focus();
        }
        StepHeroes();
        Invalidate();
    }

    void PlaceButtons()
    {
        if (_accept is null || _browse is null)
            return;
        if (_back is null || _next is null)
            return;
        var row = _phase == Phase.Found ? (Asks ? new[] { _browse, _accept } : new[] { _accept })
            : Page ? (_back.Visible ? new[] { _back, _next } : new[] { _next })
            : new[] { _browse };
        var gap = S(16);
        foreach (var button in row)
        {
            var size = button.GetPreferredSize(Size.Empty);
            button.Size = new Size(Math.Max(size.Width, S(140)), size.Height);
        }
        var x = (ClientSize.Width - row.Sum(b => b.Width) - gap * (row.Length - 1)) / 2;
        foreach (var button in row)
        {
            button.Location = new Point(x, ClientSize.Height - button.Height - S(36));
            x += button.Width + gap;
        }
        foreach (var (port, box) in _switches)
            box.Location = new Point(S(PageLeft), RowTop(port) + (S(RowStep) - box.Height) / 2);
        _change.Size = _change.GetPreferredSize(Size.Empty);
        _change.Location = new Point(ClientSize.Width - S(PageLeft) - _change.Width, RowTop(null) + (S(HomeStep) - _change.Height) / 2);
        _share.Location = new Point(S(PageLeft), S(ShareTop));
        _nameField.Location = new Point(S(PageLeft) + NameLabelWidth, NameTopNow);
        _spoilers.Location = new Point(S(PageLeft), S(ChoicesTop));
        _notices.Location = new Point(S(PageLeft), S(ChoicesTop + ChoiceStep));
        var y = SeparatorTop + S(SeparatorGap);
        foreach (var box in Installation.Installed ? new[] { _updates, _desktop, _startMenu, _autostart } : new[] { _updates, _autostart })
        {
            box.Location = new Point(S(PageLeft), y);
            y += S(ShortStep);
        }
    }

    int RowTop(Port? port)
    {
        var y = S(RowsTop);
        foreach (var (shown, _) in _switches)
        {
            if (shown == port)
                return y;
            y += S(RowStep) + (_otherGames.ContainsKey(shown.Name) ? S(ReasonStep) : 0);
        }
        return y;
    }

    int SeparatorTop
    {
        get
        {
            var width = ClientSize.Width - 2 * S(PageLeft);
            var caption = _path is null ? S(CaptionHeight) : Kit.MeasureText(NoticesCaption, _path, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            return _notices.Bottom + S(2) + caption + S(SeparatorGap);
        }
    }

    int ShareLineTop => S(ShareTop) + _share.Height + S(8);

    int NameTopNow
    {
        get
        {
            if (_path is null)
                return S(540);
            var width = ClientSize.Width - 2 * S(PageLeft);
            var height = Kit.MeasureText(SharingLine(), _path, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            return Math.Max(S(500), ShareLineTop + height + S(14));
        }
    }

    int NameLabelWidth => _label is null ? 0 : Kit.MeasureText("Online name (optional)", _label, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + S(14);

    async void InstallAll()
    {
        if (_busy)
            return;
        _busy = true;
        _error = null;
        _accept.Enabled = false;
        Invalidate();
        var wanted = Asks ? Bridged() : _config.SetupPorts.Count > 0 ? _config.SetupPorts : _found.Keys.Where(n => !_otherGames.ContainsKey(n)).DefaultIfEmpty(Target.Name).ToList();
        var targets = Port.All.Where(p => _found.ContainsKey(p.Name) && wanted.Contains(p.Name)).Select(p => _found[p.Name]).ToList();
        var failures = await Task.Run(() => targets.Select(folder => _installer.Install(folder)).Where(o => !o.Ok).Select(o => o.Message).ToList());
        if (IsDisposed)
            return;
        if (failures.Count == 0)
        {
            _config.SetupPorts = new();
            Onward();
            return;
        }
        _busy = false;
        _error = string.Join(" ", failures);
        _accept.Text = "Try again";
        _accept.Enabled = true;
        PlaceButtons();
        Invalidate();
    }

    string AcceptText() => !Installation.Setup || _home is null || _found.Count == 0 ? "Install the bridge" : SetupFlow.ActionFor(_home) switch
    {
        SetupAction.Update => "Update Ocarina Notes",
        SetupAction.Open => "Open Ocarina Notes",
        _ => "Install Ocarina Notes"
    };

    async void SetupGo()
    {
        if (_busy || _home is not { } home || _found.Count == 0)
            return;
        _busy = true;
        _error = null;
        _accept.Enabled = false;
        Invalidate();
        var (own, found, bridged) = (OwnHome, new Dictionary<string, string>(_found), Bridged());
        var step = await Task.Run(() => _setup.Prepare(home, own, found, bridged));
        if (IsDisposed)
            return;
        var problem = step.Problem ?? _setup.HandOver(step);
        if (problem is null)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }
        _log.Write($"Setup: {problem}");
        _busy = false;
        _error = problem;
        _accept.Text = "Try again";
        _accept.Enabled = true;
        PlaceButtons();
        Invalidate();
    }

    async void Browse()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose your game's folder. For Longshot or Project ReLink, choose the folder that contains versions.",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(Installation.UserPrograms) ? Installation.UserPrograms : ""
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        var (port, folder) = Port.In(dialog.SelectedPath);
        if (port is null || folder is null)
        {
            _error = Port.NotFound;
            Invalidate();
            return;
        }
        await Reveal(new Dictionary<string, string>(_found, StringComparer.OrdinalIgnoreCase) { [port.Name] = folder });
    }

    void Accept()
    {
        foreach (var port in Port.All)
            if (_found.TryGetValue(port.Name, out var folder))
                _config.SetFolder(port, folder);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        _fallback?.Dispose();
        _portLogo?.Dispose();
        _blurred?.Dispose();
        foreach (var item in _items)
            item.Dispose();
        base.OnFormClosed(e);
    }

    Bitmap? Logo => Kit.Piece(Kit.Art, KitArt.Crest) ?? _fallback;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        switch (_phase)
        {
            case Phase.Scanning:
                PaintHalo(g, 1);
                PaintSpinner(g, Centre);
                Title(g, "Locating your game...", Kit.Muted, 1, ClientSize.Height < S(660) ? 235 : 305);
                break;
            case Phase.Loading:
                PaintHalo(g, 1);
                PaintSpinner(g, Centre);
                Title(g, "Locating your game...", Kit.Muted, 1, ClientSize.Height < S(660) ? 235 : 305);
                break;
            case Phase.Found:
                PaintBurst(g, Centre, Age);
                PaintFound(g);
                break;
            case Phase.Data:
                PaintData(g);
                break;
            case Phase.Sharing:
                PaintSharing(g);
                break;
            case Phase.Choices:
                PaintChoices(g);
                break;
            case Phase.Missing:
                var small = ClientSize.Height < S(660);
                Glow(g, Centre, S(210), S(160), 0.13);
                PaintLogo(g, Centre, small ? 0.55f : 0.75f, 0.35);
                Title(g, "Couldn't find your game", Kit.Text, EaseOut(Clamp(Age / 0.4)), small ? 215 : 305);
                Line(g, "Browse for your game's folder to continue.", Kit.Text, S(small ? 262 : 352), EaseOut(Clamp((Age - 0.2) / 0.4)), _label);
                if (_error is not null)
                    Line(g, "The game wasn't found in that folder.", Kit.Rim, S(small ? 300 : 390), 1, _label);
                Line(g, "Ocarina Notes works with these versions of the game:", Kit.Muted, S(small ? 338 : 428), EaseOut(Clamp((Age - 0.3) / 0.4)));
                Line(g, "Triforce, Longshot, Hookshot,", Kit.Gold, S(small ? 368 : 460), EaseOut(Clamp((Age - 0.4) / 0.4)), _files);
                Line(g, "HeyListen, Project ReLink, Ocarina Reborn", Kit.Gold, S(small ? 402 : 496), EaseOut(Clamp((Age - 0.5) / 0.4)), _files);
                break;
        }
    }

    void Title(Graphics g, string text, Color colour, double alpha, int top = 305) =>
        Kit.DrawText(g, text, _title, new Rectangle(0, S(top), ClientSize.Width, S(46)), Fade(colour, alpha),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

    void Words(Graphics g, string text, Font font, Color colour, Rectangle area, double alpha, bool centred = false) =>
        Kit.DrawText(g, text, font, area, Fade(colour, alpha),
            (centred ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left) | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

    double Appear(double delay) => EaseOut(Clamp((Age - delay) / 0.35));

    void PaintData(Graphics g)
    {
        Glow(g, new PointF(S(150), ClientSize.Height / 2f), S(230), S(250), 0.10 * Appear(0));
        PaintWatermark(g, Appear(0.2));
        Title(g, "How Ocarina Notes knows your adventure", Kit.Text, Appear(0), PageTitle);
        var icon = S(56);
        var left = S(PageLeft);
        var textLeft = left + icon + S(24);
        var width = ClientSize.Width - textLeft - S(PageLeft) + S(16);
        for (var i = 0; i < Sources.Length; i++)
        {
            var (name, label, text) = Sources[i];
            var a = Appear(0.12 + i * 0.12);
            var top = S(112) + i * S(148) + (int)((1 - a) * S(10));
            if (a > 0)
                DrawIcon(g, name, new Rectangle(left, top + S(4), icon, icon), a);
            Words(g, label, _label, Kit.Gold, new Rectangle(textLeft, top, width, S(28)), a);
            Words(g, text, _path, Kit.Muted, new Rectangle(textLeft, top + S(30), width, S(104)), a);
        }
    }

    void PaintSharing(Graphics g)
    {
        var arrived = _sight == Sight.Playing ? Appear(0) : 1;
        Glow(g, new PointF(ClientSize.Width / 2f, S(10)), S(340), S(HeroesTop - 10), 0.30 * arrived);
        Kit.DrawText(g, "Heroes of Time", _hero, new Rectangle(0, S(14), ClientSize.Width, S(HeroesTop - 14)), Fade(Kit.Text, arrived),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (HeroesAlone)
            return;
        var width = ClientSize.Width - 2 * S(PageLeft);
        if (_share.Checked || _blurred is null)
            Words(g, HeroesLine, _label, Kit.Text, HeroesCaption, Appear(0.2), true);
        else
        {
            var region = Rectangle.Union(HeroesView, HeroesCaption);
            Draw(g, _blurred, new RectangleF(region.X, region.Y, region.Width, region.Height), 1);
        }
        var below = new Rectangle(S(PageLeft), ShareLineTop, width, NameTopNow - ShareLineTop - S(8));
        Words(g, SharingLine(), _path, Kit.Faint, below, Appear(0.4));
        if (_nameField.Visible)
            Kit.DrawText(g, "Online name (optional)", _label, new Rectangle(S(PageLeft), NameTopNow, NameLabelWidth, _nameField.Height), Fade(Kit.Text, Appear(0.4)),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
    }

    string SharingLine()
    {
        if (_again is { } status && !status.On && (status.Withdrawing || status.ShareAgainAt is not null))
            return SettingsView.WorldLine(status);
        return _share.Checked
            ? "You gain access to Heroes of Time and Hall of Fallen Foes leaderboards. Your play data will be shared with Ocarina Notes' own service. Turn it off at any time in Settings."
            : "Your play data won't leave your machine, and you won't be able to see other players' data. You can enable it at any time in Settings.";
    }

    void PaintTopGlow(Graphics g, double alpha) =>
        Glow(g, new PointF(ClientSize.Width / 2f, S(10)), S(340), S(180), 0.30 * alpha);

    void PaintHalo(Graphics g, double alpha)
    {
        Glow(g, Centre, S(190), S(140), 0.14 * alpha);
        PaintLogo(g, Centre, 1.5f, 0.10f * (float)alpha);
    }

    void PaintWatermark(Graphics g, double alpha) =>
        PaintLogo(g, new PointF(ClientSize.Width - S(120), ClientSize.Height - S(110)), 1.7f, 0.07f * (float)alpha);

    void PaintChoices(Graphics g)
    {
        PaintTopGlow(g, Appear(0) * 0.7);
        PaintWatermark(g, Appear(0.2));
        Title(g, "A few choices", Kit.Text, Appear(0), PageTitle);
        var width = ClientSize.Width - 2 * S(PageLeft);
        if (Updater.Channel is null)
            Words(g, UpdatesFromSource, _path, Kit.Faint, new Rectangle(S(PageLeft), _updates.Top + (_updates.Height - S(24)) / 2, width, S(24)), Appear(0.1));
        Words(g, SpoilersCaption, _path, Kit.Faint, new Rectangle(S(PageLeft), _spoilers.Bottom + S(2), width, S(CaptionHeight)), Appear(0.1));
        Words(g, NoticesCaption, _path, Kit.Faint, new Rectangle(S(PageLeft), _notices.Bottom + S(2), width, S(CaptionHeight)), Appear(0.1));
        using var separator = new Pen(Fade(Kit.Frame, Appear(0.1)), Math.Max(1, S(1)));
        g.DrawLine(separator, S(PageLeft), SeparatorTop, ClientSize.Width - S(PageLeft), SeparatorTop);
    }

    void Line(Graphics g, string text, Color colour, int y, double alpha, Font? face = null) =>
        Kit.DrawText(g, text, face ?? _path, new Rectangle(S(40), y, ClientSize.Width - S(80), S(44)), Fade(colour, alpha),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

    void PaintSpinner(Graphics g, PointF centre)
    {
        const int dots = 12;
        var radius = S(42);
        var turn = Now * 1.4 % 1;
        for (var i = 0; i < dots; i++)
        {
            var angle = (i / (double)dots + turn) * Math.PI * 2;
            var lag = i / (double)dots;
            var size = S(4) + S(6) * (float)lag;
            using var brush = new SolidBrush(Alpha(Kit.Gold, 0.15 + 0.85 * lag));
            var x = centre.X + (float)(Math.Cos(angle) * radius);
            var y = centre.Y + (float)(Math.Sin(angle) * radius);
            g.FillEllipse(brush, x - size / 2, y - size / 2, size, size);
        }
    }

    void PaintBurst(Graphics g, PointF centre, double t)
    {
        var glow = Clamp(t / 0.5) * (0.75 + 0.25 * Math.Sin(t * 2.2));
        var glowRadius = S(130);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(centre.X - glowRadius, centre.Y - glowRadius, glowRadius * 2, glowRadius * 2);
            using var brush = new PathGradientBrush(path)
            {
                CenterColor = Alpha(Kit.Gold, 0.35 * glow),
                SurroundColors = new[] { Color.FromArgb(0, Kit.Gold) }
            };
            g.FillPath(brush, path);
        }

        for (var ring = 0; ring < 2; ring++)
        {
            var r = Clamp((t - ring * 0.25) / 1.1);
            if (r <= 0 || r >= 1)
                continue;
            var radius = S(55) + S(190) * (float)EaseOut(r);
            using var pen = new Pen(Alpha(ring == 0 ? Kit.Gold : Kit.Rim, (1 - r) * 0.8), S(3) * (float)(1 - r) + 1);
            g.DrawEllipse(pen, centre.X - radius, centre.Y - radius, radius * 2, radius * 2);
        }

        if (_items.Count > 0)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                var appear = Clamp((t - 0.3 - i * 0.06) / 0.5);
                if (appear <= 0)
                    continue;
                var angle = i * Math.PI * 2 / _items.Count - Math.PI / 2 + t * 0.3;
                var reach = S(40) + (S(112) - S(40)) * (float)EaseOut(appear) + S(5) * (float)Math.Sin(t * 2.4 + i);
                var bob = 1 + 0.08 * Math.Sin(t * 3.1 + i * 1.3);
                var size = S(38) * (float)(EaseBack(appear) * bob);
                var at = new PointF(centre.X + (float)Math.Cos(angle) * reach, centre.Y + (float)Math.Sin(angle) * reach);
                Draw(g, _items[i], new RectangleF(at.X - size / 2, at.Y - size / 2, size, size), appear);
            }
        }

        var scale = (float)EaseBack(Clamp(t / 0.7));
        PaintLogo(g, centre, scale, Clamp(t / 0.35), _portLogo);
    }

    void PaintFound(Graphics g)
    {
        var t = Age;
        Title(g, _found.Count == 1 ? "Game found" : "Games found", Kit.Text, EaseOut(Clamp((t - 0.45) / 0.4)));
        var index = 0;
        foreach (var (port, box) in _switches)
        {
            var folder = _found[port.Name];
            var a = EaseOut(Clamp((t - 0.7 - index * 0.15) / 0.4));
            var y = RowTop(port) + (int)((1 - a) * S(10));
            if (Asks)
            {
                var left = S(PageLeft) + box.Width + S(12);
                Kit.DrawText(g, folder, _path, new Rectangle(left, y, ClientSize.Width - S(PageLeft) - left, S(RowStep)), Fade(Kit.Text, a),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis);
            }
            else
                DetectedLine(g, $"{box.Text} detected at", folder, y, a);
            if (_otherGames.TryGetValue(port.Name, out var other))
                Line(g, other, Kit.Rim, y + S(RowStep), a);
            index++;
        }
        var below = RowTop(null);
        var shown = EaseOut(Clamp((t - 0.9 - index * 0.15) / 0.4));
        if (Asks && OwnHome)
        {
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            var width = Kit.MeasureText("Install in ", _label, Size.Empty, flags).Width;
            Kit.DrawText(g, "Install in", _label, new Rectangle(S(PageLeft), below, width, S(HomeStep)), Fade(Kit.Gold, shown), flags);
            Kit.DrawText(g, _home!, _path, new Rectangle(S(PageLeft) + width, below, _change.Left - S(12) - S(PageLeft) - width, S(HomeStep)), Fade(Kit.Text, shown), flags | TextFormatFlags.PathEllipsis);
            below += S(HomeStep);
        }
        Line(g, FoundLine(), Kit.Muted, below + S(14), shown);
        if (_busy)
            Line(g, Installation.Setup && _home is not null && SetupFlow.ActionFor(_home) is var action and not SetupAction.Install
                ? action == SetupAction.Update ? "Updating…" : "Opening…"
                : "Installing…", Kit.Gold, below + S(98), 1);
        else if (_error is not null)
            Line(g, _error, Kit.Rim, below + S(98), 1);
    }

    string FoundLine()
    {
        if (!Installation.Setup || _home is null)
            return "Ocarina Notes adds a small bridge beside the game's executable, a winmm.dll that lets the game reach this app. It changes nothing in the game, and Settings removes it any time.";
        var place = OwnHome ? $"in {_home}" : "in this Triforce";
        return SetupFlow.ActionFor(_home) switch
        {
            SetupAction.Open => $"Ocarina Notes is already installed {place}.",
            SetupAction.Update => $"An older Ocarina Notes is installed {place}. Updating it to {Updater.CurrentText} keeps everything it collected.",
            _ when OwnHome => "Ocarina Notes installs itself in this folder and adds a small bridge beside each game's executable that lets the game reach it. It changes nothing in the game.",
            _ => "Ocarina Notes installs itself in Triforce's folder, in a folder of its own, and adds a small bridge beside each game's executable that lets the game reach it. It changes nothing in the game."
        };
    }

    void DetectedLine(Graphics g, string label, string folder, int y, double alpha)
    {
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        var labelSize = Kit.MeasureText(label + " ", _label, Size.Empty, flags);
        var room = ClientSize.Width - S(80) - labelSize.Width;
        var pathWidth = Math.Min(room, Kit.MeasureText(folder, _path, Size.Empty, flags).Width);
        var x = (ClientSize.Width - labelSize.Width - pathWidth) / 2;
        var height = S(30);
        Kit.DrawText(g, label, _label, new Rectangle(x, y, labelSize.Width, height), Fade(Kit.Gold, alpha), flags);
        Kit.DrawText(g, folder, _path, new Rectangle(x + labelSize.Width, y, pathWidth, height), Fade(Kit.Text, alpha), flags | TextFormatFlags.PathEllipsis);
    }

    void PaintLogo(Graphics g, PointF centre, float scale, double alpha, Bitmap? logo = null)
    {
        logo ??= Logo;
        if (logo is null || scale <= 0 || alpha <= 0)
            return;
        var size = S(132) * scale;
        Draw(g, logo, new RectangleF(centre.X - size / 2, centre.Y - size / 2, size, size), alpha);
    }
}
