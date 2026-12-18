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

    const string Triforce = "Triforce";
    const string SpoilersCaption = "All content that the current save has not reached will be hidden";
    const string NoticesCaption = "A note above the tray for each new Timeline item and each card read, never taking focus from the game";
    const string UpdatesFromSource = "Updates are off: this copy was built from source.";
    const int PageLeft = 64;
    const int PageTitle = 34;
    const int ShareTop = 400;
    const int ChoicesTop = 120;
    const int ChoiceStep = 96;
    const int ShortStep = 52;
    const int ScanSeconds = 30;
    const int CaptionHeight = 52;

    static readonly (string Icon, string Label, string Text)[] Sources =
    {
        (KitArt.SavesIcon, "Your save", "Everything the game has saved: your progress, your quests, your records and your totals, from the very start of your adventure. Ocarina Notes reads it even with the game closed."),
        (KitArt.Crest, "ZELDA NOTES, live", "While you play, the game tells Ocarina Notes where Link is, what you find and every photo it takes, just as it would tell the ZELDA NOTES app."),
        (KitArt.RecordIcon, "Kept by Ocarina Notes", "Ocarina Notes keeps what the game tells it, day by day: your Timeline, your sessions, your records as they fall. These begin today, so your totals cover your whole adventure while the details fill in as you play.")
    };

    readonly Config _config;
    readonly Logger _log;
    readonly Bitmap? _fallback;
    Bitmap? _triforceLogo;
    Bitmap? _blurred;
    byte[]? _blurredSource;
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
    readonly WelcomeExamples _examples;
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
        _setup = new SetupFlow(log, _installer, Port.ByName(Triforce));
        _examples = new WelcomeExamples(S, Appear, () => Age);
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
        _back = new KitButton { Text = "Back", AutoSize = true, Visible = false };
        _back.Click += (_, _) => Back();
        _next = new KitButton { Text = "Next", AutoSize = true, Visible = false };
        _next.Click += (_, _) => Next();
        _share = Switch("Share my play data", again?.On ?? true);
        _share.CheckedChanged += (_, _) =>
        {
            ShareColour();
            Invalidate();
        };
        ShareColour();
        _updates = Switch("Check for updates", config.CheckForUpdates);
        _autostart = Switch("Start Ocarina Notes with Windows", config.StartWithWindows);
        _spoilers = Switch("No spoilers mode", config.NoSpoilers);
        _notices = Switch("Show notifications", config.TimelineNotices || config.AmiiboNotices);
        _startMenu = Switch(SettingsView.StartMenuSwitch, again is null || config.ShortcutStart);
        _desktop = Switch(SettingsView.DesktopSwitch, again is not null && config.ShortcutDesktop);
        _name = new TextBox { MaxLength = 32, Width = S(260), Text = config.GlobalPlayDataName };
        _nameField = new KitField(_name) { Visible = false };
        Controls.Add(_accept);
        Controls.Add(_browse);
        Controls.Add(_back);
        Controls.Add(_next);
        Controls.Add(_share);
        Controls.Add(_updates);
        Controls.Add(_autostart);
        Controls.Add(_spoilers);
        Controls.Add(_notices);
        Controls.Add(_startMenu);
        Controls.Add(_desktop);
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
            else if (Installation.GameFolder is { } home)
            {
                _timer.Start();
                await Reveal(new Dictionary<string, string> { [Triforce] = home });
                if (!IsDisposed)
                    InstallAll();
            }
            else if (Installation.Setup && SetupFlow.OlderInstall() is { } older)
            {
                _timer.Start();
                await Reveal(new Dictionary<string, string> { [Triforce] = older });
            }
            else
                await Scan();
        };
        Resize += (_, _) => PlaceButtons();
    }

    static KitCheckBox Switch(string text, bool on) => new() { Text = text, AutoSize = true, Checked = on, Visible = false, BackColor = Color.Transparent };

    bool Page => _phase is Phase.Data or Phase.Sharing or Phase.Choices;

    bool Shares => _again is not null || _found.ContainsKey(Triforce);

    bool ShareLocked => _again is { } status && !status.On && !status.CanTurnOn;

    void ShareColour() => _share.ForeColor = _share.Checked ? Kit.Gold : Kit.Text;

    void Refonts()
    {
        _title = Kit.Bold(Kit.BodySize * 1.7f, this);
        _label = Kit.Bold(Kit.BodySize * 1.15f, this);
        _path = Kit.Regular(Kit.BodySize * 1.15f, this);
        _files = Kit.Bold(Kit.BodySize * 1.45f, this);
        _hero = Kit.Bold(Kit.BodySize * 2.1f, this);
        if (_share is null)
            return;
        foreach (var box in new[] { _share, _updates, _autostart, _spoilers, _notices, _startMenu, _desktop })
        {
            box.Font = _label;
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
                return PortScan.Find(Port.All, stop.Token);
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
            _log.Write($"Scan: no game found within {ScanSeconds} s; asking the player to browse");
            Begin(Phase.Missing);
            return;
        }
        await minimum;
        if (IsDisposed)
            return;
        if (scan.Result.Count > 0)
            await Reveal(scan.Result);
        else
            Begin(Phase.Missing);
    }

    Port Target => Port.ByName(Triforce);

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
        LoadTriforceLogo(_found[Target.Name]);
        Begin(Phase.Loading);
        await Prepare(_found[Target.Name], 8);
        if (!IsDisposed && attempt == _attempt)
            Begin(Phase.Found);
    }

    void LoadTriforceLogo(string folder)
    {
        _triforceLogo?.Dispose();
        _triforceLogo = null;
        try
        {
            var exe = Target.Exe(folder);
            if (File.Exists(exe))
                _triforceLogo = Icon.ExtractIcon(exe, 0, 256)?.ToBitmap();
        }
        catch (Exception e)
        {
            _log.Write($"Scan: could not read Triforce's logo: {e.Message}");
        }
    }

    async Task Prepare(string folder, int items)
    {
        if (Art is null)
            Art = new KitArt(_log, folder);
        else
            Art.SetFolder(folder);
        var art = Art;
        var picked = Task.Run(() =>
        {
            try
            {
                return KitArt.RandomItems(folder, items);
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

    void ResizeFor(Phase phase)
    {
        var size = phase is Phase.Scanning or Phase.Missing ? new Size(S(560), S(540)) : new Size(S(780), S(660));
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
        _accept.Enabled = true;
        _busy = false;
        _back.Visible = phase is Phase.Sharing or Phase.Choices || (phase == Phase.Data && _again is null);
        _next.Visible = Page;
        _next.Text = phase != Phase.Choices ? "Next" : _again is null ? "Start" : "Done";
        _share.Enabled = Shares && !ShareLocked;
        if (!Shares)
            _share.Checked = false;
        ShareColour();
        _share.Visible = phase == Phase.Sharing;
        _nameField.Visible = phase == Phase.Sharing && Shares;
        _updates.Visible = phase == Phase.Choices && Updater.Channel is not null;
        _updates.Enabled = Updater.Channel is not null;
        _autostart.Visible = phase == Phase.Choices;
        _spoilers.Visible = phase == Phase.Choices;
        _notices.Visible = phase == Phase.Choices;
        _startMenu.Visible = phase == Phase.Choices && Installation.Installed;
        _desktop.Visible = phase == Phase.Choices && Installation.Installed;
        AcceptButton = Page ? _next : _accept;
        PlaceButtons();
        if (Page)
            _next.Focus();
        Invalidate();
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
            _accept.Focus();
        }
        Invalidate();
    }

    void PlaceButtons()
    {
        if (_accept is null || _browse is null)
            return;
        if (_back is null || _next is null)
            return;
        var row = _phase == Phase.Found ? new[] { _accept }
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
        _share.Location = new Point(S(PageLeft), S(ShareTop));
        _nameField.Location = new Point(S(PageLeft) + NameLabelWidth, NameTopNow);
        var y = S(ChoicesTop);
        var step = Installation.Installed ? S(ShortStep) : S(ChoiceStep);
        _updates.Location = new Point(S(PageLeft), y);
        y += step;
        _autostart.Location = new Point(S(PageLeft), y);
        y += step;
        if (Installation.Installed)
        {
            _startMenu.Location = new Point(S(PageLeft), y);
            y += step;
            _desktop.Location = new Point(S(PageLeft), y);
            y += step;
        }
        _spoilers.Location = new Point(S(PageLeft), y);
        _notices.Location = new Point(S(PageLeft), y + S(ChoiceStep));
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
        var targets = Port.All.Where(p => _found.ContainsKey(p.Name)).Select(p => _found[p.Name]).ToList();
        var failures = await Task.Run(() => targets.Select(folder => _installer.Install(folder)).Where(o => !o.Ok).Select(o => o.Message).ToList());
        if (IsDisposed)
            return;
        if (failures.Count == 0)
        {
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

    string? SetupFolder => _found.TryGetValue(Target.Name, out var folder) ? folder : null;

    string AcceptText() => !Installation.Setup || SetupFolder is not { } folder ? "Install the bridge" : SetupFlow.ActionFor(folder) switch
    {
        SetupAction.Update => "Update Ocarina Notes",
        SetupAction.Open => "Open Ocarina Notes",
        _ => "Install Ocarina Notes"
    };

    async void SetupGo()
    {
        if (_busy || SetupFolder is not { } folder)
            return;
        _busy = true;
        _error = null;
        _accept.Enabled = false;
        Invalidate();
        var step = await Task.Run(() => _setup.Prepare(folder));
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
            Description = "Choose your Triforce install folder",
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        var folder = dialog.SelectedPath.TrimEnd('\\');
        var parent = Path.GetDirectoryName(folder);
        var port = Port.Detect(folder);
        if (port is null && parent is not null && Port.Detect(parent) is { } above)
        {
            port = above;
            folder = parent.TrimEnd('\\');
        }
        if (port is null)
        {
            _error = Installer.NotAPort;
            Invalidate();
            return;
        }
        await Reveal(new Dictionary<string, string> { [port.Name] = folder });
    }

    void Accept()
    {
        foreach (var port in Port.All)
            if (_found.TryGetValue(port.Name, out var folder))
                _config.GameFolder = folder;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        _fallback?.Dispose();
        _triforceLogo?.Dispose();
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
                Line(g, "Browse for your Triforce install folder to continue.", Kit.Text, S(small ? 262 : 352), EaseOut(Clamp((Age - 0.2) / 0.4)), _label);
                if (_error is not null)
                    Line(g, "That folder isn't a Triforce install.", Kit.Rim, S(small ? 300 : 390), 1, _label);
                Line(g, "We're looking for these two files together in one folder:", Kit.Muted, S(small ? 338 : 428), EaseOut(Clamp((Age - 0.3) / 0.4)));
                Line(g, "Triforce.exe", Kit.Gold, S(small ? 368 : 460), EaseOut(Clamp((Age - 0.4) / 0.4)), _files);
                Line(g, "triforce_vk.dll", Kit.Gold, S(small ? 402 : 496), EaseOut(Clamp((Age - 0.5) / 0.4)), _files);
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
        PaintTopGlow(g, Appear(0));
        Kit.DrawText(g, "Heroes of Time", _hero, new Rectangle(0, S(PageTitle), ClientSize.Width, S(56)), Fade(Kit.Text, Appear(0)),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        var width = ClientSize.Width - 2 * S(PageLeft);
        var heroes = new Rectangle(S(PageLeft), S(102), width, S(118));
        var facts = new Rectangle(S(PageLeft), heroes.Bottom + S(6), width, S(116));
        var caption = new Rectangle(S(PageLeft), facts.Bottom + S(6), width, S(40));
        var description = "See what other heroes at your point in the adventure had done, and how you compare";
        if (_share.Checked)
        {
            _examples.Heroes(g, heroes, Appear(0.1), _label, _path);
            _examples.Facts(g, facts, Appear(0.28), _label, _path);
            Words(g, description, _label, Kit.Text, caption, Appear(0.2), true);
        }
        else
        {
            var region = Rectangle.Union(heroes, caption);
            region.Inflate(S(4), S(4));
            region.Intersect(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            using var layer = new Bitmap(region.Width, region.Height);
            using (var lg = Graphics.FromImage(layer))
            {
                lg.Clear(Kit.Body);
                lg.TranslateTransform(-region.X, -region.Y);
                _examples.Heroes(lg, heroes, Appear(0.1), _label, _path);
                _examples.Facts(lg, facts, Appear(0.28), _label, _path);
                Words(lg, description, _label, Kit.Text, caption, Appear(0.2), true);
            }
            DrawBlurred(g, layer, region);
        }
        var below = new Rectangle(S(PageLeft), ShareLineTop, width, NameTopNow - ShareLineTop - S(8));
        Words(g, SharingLine(), _path, Kit.Faint, below, Appear(0.4));
        if (_nameField.Visible)
            Kit.DrawText(g, "Online name (optional)", _label, new Rectangle(S(PageLeft), NameTopNow, NameLabelWidth, _nameField.Height), Fade(Kit.Text, Appear(0.4)),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
    }

    void DrawBlurred(Graphics g, Bitmap layer, Rectangle region)
    {
        var pixels = Pixels(layer);
        if (_blurred is null || _blurred.Width != layer.Width || _blurred.Height != layer.Height || _blurredSource is null || !pixels.SequenceEqual(_blurredSource))
        {
            _blurred?.Dispose();
            _blurred = Blurred(pixels, layer.Width, layer.Height, Math.Max(1, S(4)));
            _blurredSource = pixels;
        }
        Draw(g, _blurred, new RectangleF(region.X, region.Y, region.Width, region.Height), 1);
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
        PaintLogo(g, centre, scale, Clamp(t / 0.35), _triforceLogo);
    }

    void PaintFound(Graphics g)
    {
        var t = Age;
        Title(g, "Game found", Kit.Text, EaseOut(Clamp((t - 0.45) / 0.4)));
        var y = S(362);
        var index = 0;
        foreach (var port in Port.All)
        {
            if (!_found.TryGetValue(port.Name, out var folder))
                continue;
            var a = EaseOut(Clamp((t - 0.7 - index * 0.15) / 0.4));
            var named = _versions.TryGetValue(port.Name, out var version) ? $"{port.Name} {version}" : port.Name;
            DetectedLine(g, $"{named} detected at", folder, y + (int)((1 - a) * S(10)), a);
            y += S(34);
            if (_otherGames.TryGetValue(port.Name, out var other))
            {
                Line(g, other, Kit.Rim, y - S(4), a);
                y += S(30);
            }
            index++;
        }
        var shown = EaseOut(Clamp((t - 0.9 - index * 0.15) / 0.4));
        Line(g, FoundLine(), Kit.Muted, y + S(14), shown);
        if (_busy)
            Line(g, Installation.Setup && SetupFolder is { } folder && SetupFlow.ActionFor(folder) != SetupAction.Install
                ? SetupFlow.ActionFor(folder) == SetupAction.Update ? "Updating…" : "Opening…"
                : "Installing…", Kit.Gold, y + S(98), 1);
        else if (_error is not null)
            Line(g, _error, Kit.Rim, y + S(98), 1);
    }

    string FoundLine()
    {
        if (!Installation.Setup || SetupFolder is not { } folder)
            return "Ocarina Notes adds a small bridge beside the game's executable, a winhttp.dll that lets the game reach this app. It changes nothing in the game, and Settings removes it any time.";
        return SetupFlow.ActionFor(folder) switch
        {
            SetupAction.Open => "Ocarina Notes is already installed in this Triforce.",
            SetupAction.Update => $"An older Ocarina Notes is installed in this Triforce. Updating it to {Updater.CurrentText} keeps everything it collected.",
            _ => "Ocarina Notes installs itself in Triforce's folder, in a folder of its own, and adds a small bridge beside the game's executable that lets the game reach it. It changes nothing in the game."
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
