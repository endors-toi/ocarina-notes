using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class JournalForm : Form
{
    const int CurlRoom = 36;
    const int Side = 28;
    const int BottomGap = 18;
    const int PillDiamond = 14;
    const int TitleDrop = 22;
    const int RuleGap = 8;
    const int Rule = 3;
    const int RuleReach = 72;
    const int RuleRoom = 6;
    static readonly TimeSpan HistoryEvery = TimeSpan.FromSeconds(10);

    readonly AppServices _app;
    readonly StudioArt _studio;
    readonly Func<SettingsView> _settings;
    readonly LinkWatch _watch;
    readonly PhotoCache _cache;
    readonly string? _switched;
    readonly JournalRail _rail;
    readonly Panel _body;
    readonly Dictionary<JournalPage, JournalPageView> _views = new();
    readonly ToolStripStatusLabel _stateLabel;
    readonly ToolStripStatusLabel _saveLabel;
    readonly System.Windows.Forms.Timer _clock;
    readonly System.Windows.Forms.Timer _historyTimer;
    IReadOnlyList<RecordEntry>? _entries;
    JournalPage _page = JournalPage.Overview;
    JournalPage _beforePlayground = JournalPage.Overview;
    Rectangle? _balanceLink;
    Connection _connection;
    GameSetting? _setting;
    string _date = "";
    string _pillShown = "";
    long _balance;
    bool _historyDirty;
    bool _sliding;
    long _version;

    public JournalForm(AppServices app, StudioArt studio, Connection connection, Func<SettingsView> settings, string? switched, JournalPage first)
    {
        _app = app;
        _studio = studio;
        _settings = settings;
        _switched = switched;
        _connection = connection;
        _watch = new LinkWatch(app.Sync, app.Names, app.Scenes, app.Maps);
        Text = "Ocarina Notes";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        Kit.Apply(this);
        ClientSize = LogicalToDeviceUnits(new Size(1280, 800));
        MinimumSize = LogicalToDeviceUnits(new Size(1024, 700));
        _cache = new PhotoCache(app.Uploads, studio, app.Log, this);

        _body = new Panel { Dock = DockStyle.Fill, BackColor = Kit.Body };
        Kit.DoubleBuffer(_body);
        _body.Paint += (_, e) => PaintHeader(e.Graphics);
        _body.Layout += (_, _) => PlaceView();
        _body.Resize += (_, _) =>
        {
            if (_sliding)
                InvalidateHeader();
            else
                _body.Invalidate();
        };
        _body.MouseMove += (_, e) => _body.Cursor = OnBalance(e.Location) ? Cursors.Hand : Cursors.Default;
        _body.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || !OnBalance(e.Location))
                return;
            if (Wallet.Read(_app.Store) is { DepositedAt: not null })
                Navigate(JournalPage.Playground);
            else
                _app.Notice(new Notice("ZELDA NOTES Co.", "Make your first deposit", FirstDeposit(), Kit.Gold, false));
        };

        _rail = new JournalRail(page => Navigate(page), _app.Config.RailNarrow, narrow =>
        {
            _app.Config.RailNarrow = narrow;
            _app.SaveConfig();
        }, sliding =>
        {
            if (sliding)
            {
                if (!_sliding)
                {
                    _sliding = true;
                    _body.SuspendLayout();
                    PrewarmBand();
                }
            }
            else if (_sliding)
            {
                _sliding = false;
                _body.ResumeLayout(true);
                _body.Invalidate(true);
            }
        }) { Dock = DockStyle.Left };
        _rail.Hide(JournalPage.Hall, HallHidden);
        _rail.Hide(JournalPage.Ocarina, OcarinaHidden);

        _stateLabel = new ToolStripStatusLabel(connection.Title) { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        _saveLabel = new ToolStripStatusLabel { TextAlign = ContentAlignment.MiddleRight };
        var strip = new StatusStrip { SizingGrip = true };
        strip.Items.Add(_stateLabel);
        strip.Items.Add(_saveLabel);
        KitStripRenderer.Style(strip, this);

        Controls.Add(_body);
        Controls.Add(_rail);
        Controls.Add(strip);

        _clock = new System.Windows.Forms.Timer { Interval = 1000 };
        _clock.Tick += (_, _) => Tick();
        _historyTimer = new System.Windows.Forms.Timer { Interval = (int)HistoryEvery.TotalMilliseconds };
        _historyTimer.Tick += (_, _) =>
        {
            _historyTimer.Stop();
            if (!_historyDirty)
                return;
            _historyDirty = false;
            Rebuild();
            _historyTimer.Start();
        };
        Load += (_, _) => Tick();
        Kit.Follow(this, () =>
        {
            PlaceView();
            _body.Invalidate(true);
            _rail.Invalidate();
        });
        var ui = SynchronizationContext.Current;
        _studio.Ready += () => ui?.Post(_ =>
        {
            if (!IsDisposed)
                ArtChanged();
        }, null);
        Navigate(first);
        _clock.Start();
        Rebuild();
    }

    int S(int value) => LogicalToDeviceUnits(value);

    public JournalPage Page => _page;

    internal StudioArt Studio => _studio;

    internal AppServices App => _app;

    internal PhotoCache Cache => _cache;

    internal LinkWatch Watch => _watch;

    internal string? Switched => _switched;

    internal SettingsView Settings() => _settings();

    bool HallHidden => _app.Config.SpoilerHall && !HallRecords.Entered(_app.Sync.Game.Records());

    bool OcarinaHidden => MelodyBook.Obtained(_app.Sync.Game) != true;

    string FirstDeposit()
    {
        var kept = _app.Quiz.Pending;
        return kept > 0
            ? $"{kept.ToString("#,0", CultureInfo.CurrentCulture)} rupees from the ZELDA Quiz are kept for you. Visit any shop in the game to make your first deposit with {Wallet.Holder} and claim them."
            : $"Visit any shop in the game to make your first deposit with {Wallet.Holder}.";
    }

    public void SpoilersChanged()
    {
        GateHall();
        RefreshView();
    }

    void GateHall()
    {
        var hidden = HallHidden;
        _rail.Hide(JournalPage.Hall, hidden);
        if (hidden && _views.Remove(JournalPage.Hall, out var hall))
        {
            if (_page == JournalPage.Hall)
                Navigate(JournalPage.Overview);
            hall.Dispose();
        }
    }

    void GateOcarina()
    {
        var hidden = OcarinaHidden;
        _rail.Hide(JournalPage.Ocarina, hidden);
        if (hidden && _views.Remove(JournalPage.Ocarina, out var ocarina))
        {
            if (_page == JournalPage.Ocarina)
                Navigate(JournalPage.Overview);
            ocarina.Leaving();
            ocarina.Dispose();
        }
    }

    public void Navigate(JournalPage page, string? select = null)
    {
        if (IsDisposed)
            return;
        if (page == JournalPage.Hall && HallHidden)
            page = JournalPage.Overview;
        if (page == JournalPage.Ocarina && OcarinaHidden)
            page = JournalPage.Overview;
        if (page != _page && _views.TryGetValue(_page, out var leaving))
            leaving.Leaving();
        var view = View(page);
        if (view is null)
        {
            if (page != JournalPage.Overview)
                Navigate(JournalPage.Overview);
            return;
        }
        var changed = page != _page || !view.Visible;
        if (page == JournalPage.Playground && _page != JournalPage.Playground)
            _beforePlayground = _page;
        _page = page;
        foreach (var (other, shown) in _views)
            if (other != page && shown.Visible)
                shown.Visible = false;
        PlaceView();
        view.Visible = true;
        view.BringToFront();
        _rail.Select(page);
        InvalidateHeader();
        RefreshView();
        if (changed)
            view.Entering();
        if (select is not null && view is TimelineView timeline)
            timeline.Select(select);
        if (select is not null && view is MapView map)
            map.Select(select);
        if (select is not null && view is StudioView studio)
            studio.Select(select);
        if (select is not null && view is AmiiboView amiibo && int.TryParse(select, NumberStyles.None, CultureInfo.InvariantCulture, out var model))
            amiibo.Select(model);
    }

    JournalPageView? View(JournalPage page)
    {
        if (_views.TryGetValue(page, out var known))
            return known;
        JournalPageView view;
        try
        {
            view = JournalViews.Of(page).Make(this);
        }
        catch (Exception e)
        {
            _app.Log.Write($"Journal: the {JournalViews.Title(page)} view could not be built: {e.GetType().Name}: {e.Message}");
            return null;
        }
        view.Visible = false;
        _views[page] = view;
        _body.Controls.Add(view);
        if (_entries is not null)
            view.EntriesChanged(_entries);
        return view;
    }

    public void ShowSetting(GameSetting setting)
    {
        _setting = setting;
        RefreshFooter();
    }

    public void ShowStatus(Connection connection)
    {
        _connection = connection;
        RefreshFooter();
        RefreshPill();
    }

    void RefreshFooter()
    {
        var left = _app.Sync.Freshness(_connection.Kind is ConnectionKind.GameRunning or ConnectionKind.Connected) ?? "";
        if (_stateLabel.Text != left)
            _stateLabel.Text = left;
        var right = $"Active save: {_app.Saves.Library.Active?.Shown(_app.Names) ?? "none"}";
        if (_setting?.Now(_app.Sync.Game.Save?.Option) is { } state and not SettingState.Unheard)
            right += state == SettingState.On ? " · ZELDA NOTES: ON" : " · ZELDA NOTES: OFF";
        if (_saveLabel.Text != right)
            _saveLabel.Text = right;
    }

    public void RefreshView()
    {
        if (IsDisposed)
            return;
        RefreshFooter();
        RefreshPill();
        foreach (var view in _views.Values)
            if (view.Ticking)
                view.RefreshView();
    }

    public void CatalogReady()
    {
        foreach (var view in _views.Values)
            view.CatalogReady();
    }

    public void RecordChanged() => Rebuild();

    public void HistoryChanged()
    {
        if (_historyTimer.Enabled)
        {
            _historyDirty = true;
            return;
        }
        Rebuild();
        _historyTimer.Start();
    }

    public void StudioSource(GameSource source)
    {
        if (_studio.SetSource(source))
            ArtChanged();
    }

    void ArtChanged()
    {
        InvalidateHeader();
        foreach (var view in _views.Values)
            view.ArtChanged();
    }

    void Tick()
    {
        if (IsDisposed)
            return;
        var date = When.Long(DateTime.Now);
        if (date != _date)
        {
            var rolled = _date.Length > 0;
            _date = date;
            InvalidateHeader();
            if (rolled)
                Rebuild();
        }
        GateHall();
        GateOcarina();
        _app.Quiz.ClaimPending();
        RefreshView();
        foreach (var view in _views.Values)
            if (view.Ticking)
                view.Tick();
    }

    void Rebuild()
    {
        var version = ++_version;
        var quests = _app.Gossip.State();
        Task.Run(() => TodaysRecord.Build(_app.Store, _app.Uploads, _app.Names, _app.History, quests, _app.Totals.Log(), _app.Played, _app.Log)).ContinueWith(built =>
        {
            if (IsDisposed || version != _version)
                return;
            if (!built.IsCompletedSuccessfully)
            {
                _app.Log.Write($"Journal: the entries could not be read: {built.Exception?.GetBaseException().Message}");
                return;
            }
            _entries = built.Result;
            foreach (var view in _views.Values)
            {
                try
                {
                    view.EntriesChanged(built.Result);
                }
                catch (Exception e)
                {
                    _app.Log.Write($"Journal: a view could not show the entries: {e.GetType().Name}: {e.Message}");
                }
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void PlaceView()
    {
        if (_body.Width <= 0 || _body.Height <= 0 || !_views.TryGetValue(_page, out var view))
            return;
        var width = _body.ClientSize.Width;
        var top = Header(width).Bottom;
        view.Bounds = new Rectangle(S(Side), top, Math.Max(0, width - S(Side) * 2), Math.Max(0, _body.ClientSize.Height - top - S(BottomGap)));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel)
            return;
        foreach (var view in _views.Values)
            view.Leaving();
        if (_views.GetValueOrDefault(JournalPage.Map) is MapView map)
            map.PopIn();
        var last = (_page == JournalPage.Playground ? _beforePlayground : _page).ToString();
        if (_app.Config.LastView != last)
        {
            _app.Config.LastView = last;
            _app.SaveConfig();
        }
    }

    public void MapDefaultsChanged()
    {
        if (_views.GetValueOrDefault(JournalPage.Map) is MapView map)
            map.ApplyDefaults();
        RefreshView();
    }

    Font TitleFont => Kit.Display(Kit.BodySize * 2.1f, this);

    (int Band, int Title, int Bottom) Header(int width)
    {
        var art = Kit.ArtOf(this);
        var band = Math.Max(0, S(JournalRail.HeadHeight) - Kit.BandSide(art, width));
        var title = band + S(TitleDrop);
        var rule = title + TitleFont.Height + S(RuleGap) + S(Rule);
        return (band, title, Math.Max(band + Math.Max(S(CurlRoom), Kit.BandEdge(art, width)), rule + S(RuleRoom)));
    }

    void InvalidateHeader() => _body.Invalidate(new Rectangle(0, 0, _body.Width, Header(_body.ClientSize.Width).Bottom));

    void PrewarmBand()
    {
        var art = Kit.ArtOf(this);
        if (art is null)
            return;
        var range = S(184);
        var target = _app.Config.RailNarrow ? _body.Width - range : _body.Width + range;
        var seen = new HashSet<(int, int)>();
        var step = target >= _body.Width ? 32 : -32;
        for (var w = _body.Width; step > 0 ? w <= target : w >= target; w += step)
        {
            var h = Header(w).Band + Kit.BandEdge(art, w);
            var size = (Math.Max(32, w / 32 * 32), Math.Max(4, h / 4 * 4));
            if (!seen.Add(size))
                continue;
            using var tmp = new Bitmap(size.Item1, size.Item2);
            using var tg = Graphics.FromImage(tmp);
            Kit.PaintBand(tg, new Rectangle(0, 0, size.Item1, size.Item2), art);
        }
        if (target > 0)
        {
            var h = Header(target).Band + Kit.BandEdge(art, target);
            if (h > 0 && seen.Add((target, h)))
            {
                using var tmp = new Bitmap(target, h);
                using var tg = Graphics.FromImage(tmp);
                Kit.PaintBand(tg, new Rectangle(0, 0, target, h), art);
            }
        }
    }

    void PaintHeader(Graphics g)
    {
        var art = Kit.ArtOf(this);
        var width = _body.ClientSize.Width;
        var (band, top, _) = Header(width);
        Kit.PaintBand(g, new Rectangle(0, 0, width, band + Kit.BandEdge(art, width)), art, _sliding ? 32 : 0);
        var large = TitleFont;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var title = JournalViews.Title(_page);
        var titleWidth = Math.Min(Kit.MeasureText(title, large, Size.Empty, flags).Width, Math.Max(0, width - S(Side) * 2));
        Kit.DrawText(g, title, large, new Rectangle((width - titleWidth) / 2, top, titleWidth, large.Height), Kit.Text, flags | TextFormatFlags.EndEllipsis);
        var ruleWidth = Math.Min(titleWidth + S(RuleReach) * 2, Math.Max(0, width - S(Side) * 2));
        using (var rule = new SolidBrush(Color.FromArgb(210, Kit.Rim)))
            g.FillRectangle(rule, (width - ruleWidth) / 2, top + large.Height + S(RuleGap), ruleWidth, S(Rule));
        var room = Math.Max(0, (width - ruleWidth) / 2 - S(Side) - S(16));
        PaintStatus(g, room);
        PaintBalance(g, width);
    }

    (string Title, string? Detail, Color? Fill, Color Rim, bool Half) Pill() => _connection.Kind switch
    {
        ConnectionKind.Connected => (_connection.Title, null, Kit.Gold, Kit.Braid, false),
        ConnectionKind.GameRunning => (_connection.Title, null, null, Kit.Gold, true),
        ConnectionKind.Attention => (_connection.Title, _connection.Problem, Kit.Alert, Kit.Alert, false),
        _ => (_connection.Title, null, null, Kit.Gold, false)
    };

    void RefreshPill()
    {
        var (title, detail, _, _, _) = Pill();
        _balance = Wallet.Read(_app.Store)?.Balance ?? 0;
        var shown = $"{title}|{detail}|{_balance}";
        if (shown == _pillShown)
            return;
        _pillShown = shown;
        InvalidateHeader();
    }

    bool OnBalance(Point point) => _balanceLink is { } link && link.Contains(point);

    static readonly TextFormatFlags PillFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    Font PillFont => Kit.Bold(Kit.BodySize * 1.05f, this);

    Rectangle PillAt(int x, int width, int height) => new(x, (S(JournalRail.HeadHeight) - height) / 2, width, height);

    void PillBack(Graphics g, Rectangle pill)
    {
        using var path = Kit.Pill(pill);
        using (var back = new SolidBrush(Color.FromArgb(170, 0x10, 0x0A, 0x06)))
            g.FillPath(back, path);
        using var edge = new Pen(Kit.Rim);
        g.DrawPath(edge, path);
    }

    void PaintStatus(Graphics g, int room)
    {
        var (title, detail, fill, rim, half) = Pill();
        var bold = PillFont;
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var titleSize = Kit.MeasureText(title, bold, Size.Empty, PillFlags);
        var detailSize = detail is null ? Size.Empty : Kit.MeasureText(detail, small, Size.Empty, PillFlags);
        var pad = S(14);
        var diamond = S(PillDiamond);
        var textWidth = Math.Max(0, Math.Min(Math.Max(titleSize.Width, detailSize.Width), room - pad * 2 - diamond - S(10)));
        var textHeight = titleSize.Height + (detail is null ? 0 : S(2) + detailSize.Height);
        var pill = PillAt(S(Side), pad + diamond + S(10) + textWidth + pad, textHeight + S(16));
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PillBack(g, pill);
        var centre = new PointF(pill.X + pad + diamond / 2f, pill.Y + pill.Height / 2f);
        var r = diamond / 2f;
        var points = new[] { new PointF(centre.X, centre.Y - r), new PointF(centre.X + r, centre.Y), new PointF(centre.X, centre.Y + r), new PointF(centre.X - r, centre.Y) };
        if (fill is { } solid)
            using (var brush = new SolidBrush(solid))
                g.FillPolygon(brush, points);
        else if (half)
        {
            var clip = g.Clip;
            g.SetClip(new RectangleF(centre.X - r, centre.Y, diamond, r), CombineMode.Intersect);
            using (var brush = new SolidBrush(rim))
                g.FillPolygon(brush, points);
            g.Clip = clip;
        }
        using (var outline = new Pen(rim, S(2) * 0.75f))
            g.DrawPolygon(outline, points);
        g.Restore(state);
        var textX = pill.X + pad + diamond + S(10);
        var textY = pill.Y + S(8);
        Kit.DrawText(g, title, bold, new Rectangle(textX, textY, textWidth, titleSize.Height), Kit.Text, PillFlags | TextFormatFlags.EndEllipsis);
        if (detail is not null)
            Kit.DrawText(g, detail, small, new Rectangle(textX, textY + titleSize.Height + S(2), textWidth, detailSize.Height), Kit.Faint, PillFlags | TextFormatFlags.EndEllipsis);
    }

    void PaintBalance(Graphics g, int width)
    {
        var numeral = Kit.Number(Kit.BodySize * 1.5f, this);
        var pad = S(14);
        var coin = S(22);
        var balanceText = _balance.ToString("#,0", CultureInfo.CurrentCulture);
        var numberWidth = Kit.MeasureText(balanceText, numeral, Size.Empty, PillFlags).Width;
        var inner = pad + coin + S(6) + numberWidth + pad;
        var pill = PillAt(width - S(Side) - inner, inner, PillFont.Height + S(16));
        _balanceLink = pill;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PillBack(g, pill);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        RupeeBox.Coin(g, _balance, new RectangleF(pill.X + pad, pill.Y + (pill.Height - coin) / 2f, coin, coin), _studio.Current);
        g.Restore(state);
        var numberX = pill.X + pad + coin + S(6);
        var ink = Kit.InkBounds(g, balanceText, numeral);
        var numberY = ink.Height > 0 ? (int)Math.Round(pill.Y + pill.Height / 2f - ink.Y - ink.Height / 2f) : pill.Y + (pill.Height - numeral.Height) / 2;
        Kit.DrawText(g, balanceText, numeral, new Rectangle(numberX, numberY, numberWidth + S(2), numeral.Height), Kit.Text, PillFlags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _historyTimer.Dispose();
            _cache.Dispose();
            _studio.Dispose();
        }
        base.Dispose(disposing);
    }
}
