using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

static class JukeboxNames
{
    public static string Place(MessageNames names, MapCatalog maps, JukeboxPlace place, JukeboxAge age)
    {
        var at = place.At(age) ?? place.Child ?? place.Adult;
        if (at is null)
            return place.Button;
        var area = maps.Current?.Areas.FirstOrDefault(a => a.Label == at.Location && !a.ListOnly);
        return names.Location(at.Location) ?? (area?.Stages.FirstOrDefault() is { } stage ? names.Place(stage) : null) ?? at.Location;
    }

    public static string Of(JukeboxAge age) => age == JukeboxAge.Child ? "Child" : "Adult";

    public static string Of(JukeboxLink link) => link switch
    {
        JukeboxLink.StandingStill => "Standing still",
        JukeboxLink.EnemiesNear => "Enemies near",
        _ => "Running"
    };

    public static (string Title, string Detail, JukeboxAlbum? Cover) Now(JukeboxState state, int seconds, MessageNames names, MapCatalog maps)
    {
        if (state.Mode == JukeboxMode.Track)
            return state.TrackOf is { } track ? (Clean(track.Title), track.AlbumOf.Title, track.AlbumOf) : ("Nothing chosen", "", null);
        if (state.PlaceOf is not { } place)
            return ("Nowhere", "", null);
        var title = Place(names, maps, place, state.Age);
        var spot = state.SpotOf is { } s ? Clean(s.Title) : "Outdoors";
        return (title, $"{spot} · {Of(state.Age)} · {JukeboxClock.Text(seconds)}", JukeboxArt.PlaceCover(place, state.Age, title));
    }

    public static string Clean(string title) => title.Replace(" ⚠", "");
}

public sealed class JukeboxView : JournalPageView
{
    const int WideAt = 780;
    const int Gap = 16;
    const int CompactHeight = 132;

    readonly Jukebox _jukebox;
    readonly JukeboxArt _art;
    readonly GameAudio _game;
    readonly Config _config;
    readonly MessageNames _names;
    readonly Logger _log;
    readonly JukeboxTabs _tabs;
    readonly JukeboxWorld _world;
    readonly JukeboxLibrary _library;
    readonly JukeboxNow _now;
    readonly JukeboxLive _panel;
    readonly JukeboxLive _live;
    readonly System.Windows.Forms.Timer _frame = new() { Interval = 33 };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    TimeSpan _last;
    bool _player;
    bool _wide = true;
    int _tab;
    string? _bookFolder;

    public JukeboxView(Jukebox jukebox, JukeboxArt art, GameAudio game, MapCatalog maps, MessageNames names, StudioArt studio, Config config, Action saveConfig, Logger log)
    {
        _jukebox = jukebox;
        _art = art;
        _game = game;
        _config = config;
        _names = names;
        _log = log;
        _tabs = new JukeboxTabs();
        _tabs.Chosen += ChooseTab;
        _world = new JukeboxWorld(jukebox, maps, names, log);
        _library = new JukeboxLibrary(jukebox, art);
        _now = new JukeboxNow(jukebox, art, maps, names);
        _panel = new JukeboxLive(jukebox, game, studio, config, saveConfig);
        _live = new JukeboxLive(jukebox, game, studio, config, saveConfig);
        Controls.Add(_tabs);
        Controls.Add(_world);
        Controls.Add(_library);
        Controls.Add(_now);
        Controls.Add(_panel);
        Controls.Add(_live);
        _jukebox.Changed += Changed;
        _jukebox.FrontChanged += FrontChanged;
        _game.StateChanged += GameChanged;
        _art.Ready += ArtReady;
        _frame.Tick += (_, _) => Frame();
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate(true);
        });
        _player = config.JukeboxView == "MusicPlayer";
        Arrange();
    }

    public override bool Ticking => Visible;

    public override void Entering()
    {
        var player = _config.JukeboxView == "MusicPlayer";
        if (player != _player)
        {
            _player = player;
            _tab = 0;
            Arrange();
        }
        if (!_player)
            _world.Load();
        ReadSunSong();
        _last = _clock.Elapsed;
        _frame.Start();
        Changed();
    }

    public override void Leaving() => _frame.Stop();

    void ReadSunSong()
    {
        var source = _config.Files;
        if (source.Id == _bookFolder)
            return;
        _bookFolder = source.Id;
        Task.Run(() => MelodyBook.Read(source, _names, _log).FirstOrDefault(m => m.ItemId == JukeboxLive.SunSongItem)?.Icon ?? -1).ContinueWith(read =>
        {
            if (!read.IsCompletedSuccessfully || IsDisposed || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(() =>
                {
                    _panel.SunIcon = read.Result;
                    _live.SunIcon = read.Result;
                });
            }
            catch (InvalidOperationException)
            {
            }
        }, TaskScheduler.Default);
    }

    public override void Tick()
    {
        _panel.ShowGame();
        _live.ShowGame();
    }

    public override void CatalogReady()
    {
        if (!_player && Visible)
            _world.Load();
        Invalidate(true);
    }

    public override void ArtChanged() => Invalidate(true);

    void ArtReady()
    {
        if (IsHandleCreated && !IsDisposed)
            BeginInvoke(() => Invalidate(true));
    }

    void GameChanged()
    {
        if (IsHandleCreated && !IsDisposed)
            BeginInvoke(() =>
            {
                _panel.ShowGame();
                _live.ShowGame();
            });
    }

    void Changed()
    {
        _now.Refresh();
        _panel.Refresh();
        _live.Refresh();
        _library.Refresh();
        _world.Invalidate();
    }

    void FrontChanged()
    {
        _panel.Rebuild();
        _live.Rebuild();
    }

    void ChooseTab(int tab)
    {
        _tab = tab;
        PerformLayout();
    }

    void Frame()
    {
        if (!Visible)
            return;
        var now = _clock.Elapsed;
        var step = (float)(now - _last).TotalSeconds;
        _last = now;
        _now.Advance(step);
        if (_player)
            _library.Advance(step);
        else
            _world.Advance(step);
        _panel.Frame();
        _live.Frame();
    }

    void Arrange()
    {
        PerformLayout();
        _panel.Rebuild();
        _live.Rebuild();
    }

    string[] Tabs => _player ? new[] { "Library", "Live" } : new[] { "Map", "Here", "Live" };

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var width = ClientSize.Width;
        var height = ClientSize.Height;
        _wide = width >= S(WideAt);
        var map = _player ? _library : (Control)_world;
        var other = _player ? (Control)_world : _library;
        other.Visible = false;
        if (_wide)
        {
            _tabs.Visible = false;
            var share = _player ? 0.6 : 0.62;
            var leftMin = S(_player ? 320 : 360);
            var rightMin = S(_player ? 280 : 300);
            var right = Math.Max(rightMin, (int)(width * (1 - share)));
            var left = Math.Max(leftMin, width - right - S(Gap));
            right = Math.Max(0, width - left - S(Gap));
            map.Bounds = new Rectangle(0, 0, left, height);
            map.Visible = true;
            _now.Compact = false;
            var nowHeight = Math.Min(_now.PreferredHeight(right), height / 2);
            _now.Bounds = new Rectangle(left + S(Gap), 0, right, nowHeight);
            _panel.Sections = _player ? JukeboxSections.Player : JukeboxSections.All;
            _panel.Bounds = new Rectangle(left + S(Gap), nowHeight, right, Math.Max(0, height - nowHeight));
            _panel.Visible = true;
            _live.Visible = false;
        }
        else
        {
            var tabs = Tabs;
            _tab = Math.Min(_tab, tabs.Length - 1);
            _tabs.Show(tabs, _tab);
            _tabs.Visible = true;
            _now.Compact = true;
            _now.Bounds = new Rectangle(0, 0, width, S(CompactHeight));
            _tabs.Bounds = new Rectangle(0, _now.Bottom + S(4), width, _tabs.Height);
            var paneTop = _tabs.Bottom + S(4);
            var pane = new Rectangle(0, paneTop, width, Math.Max(0, height - paneTop));
            map.Bounds = pane;
            _panel.Bounds = pane;
            _live.Bounds = pane;
            map.Visible = _tab == 0;
            if (_player)
            {
                _panel.Visible = false;
                _live.Sections = JukeboxSections.Player;
                _live.Visible = _tab == 1;
            }
            else
            {
                _panel.Sections = JukeboxSections.Conditions | JukeboxSections.Here;
                _panel.Visible = _tab == 1;
                _live.Sections = JukeboxSections.Live | JukeboxSections.Volume;
                _live.Visible = _tab == 2;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _jukebox.Changed -= Changed;
            _jukebox.FrontChanged -= FrontChanged;
            _game.StateChanged -= GameChanged;
            _art.Ready -= ArtReady;
            _frame.Dispose();
        }
        base.Dispose(disposing);
    }

    internal static string Clock(double seconds)
    {
        var total = (int)Math.Max(0, seconds);
        return total >= 3600 ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}" : $"{total / 60}:{total % 60:00}";
    }
}

sealed class JukeboxTabs : Control
{
    const int StripHeight = 40;

    string[] _names = Array.Empty<string>();
    Rectangle[] _bounds = Array.Empty<Rectangle>();
    int _selected;
    int _hover = -1;

    public event Action<int>? Chosen;

    public JukeboxTabs()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        Height = LogicalToDeviceUnits(StripHeight);
        Kit.Follow(this, () =>
        {
            Height = LogicalToDeviceUnits(StripHeight);
            Invalidate();
        });
    }

    int S(int value) => LogicalToDeviceUnits(value);

    Font TabFont => Kit.Bold(Kit.BodySize, this);

    public void Show(string[] names, int selected)
    {
        _names = names;
        _selected = selected;
        Measure();
        Invalidate();
    }

    void Measure()
    {
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        _bounds = new Rectangle[_names.Length];
        var x = 0;
        for (var i = 0; i < _names.Length; i++)
        {
            var w = Kit.MeasureText(_names[i], TabFont, Size.Empty, flags).Width + S(14) * 2;
            _bounds[i] = new Rectangle(x, 0, w, Height);
            x += w;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Measure();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var rule = new Pen(Kit.Band))
            g.DrawLine(rule, 0, Height - 1, Width, Height - 1);
        for (var i = 0; i < _bounds.Length; i++)
        {
            var selected = i == _selected;
            Kit.DrawText(g, _names[i], TabFont, _bounds[i], selected || _hover == i ? Kit.Text : Kit.Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (selected)
                using (var fill = new SolidBrush(Kit.Rim))
                    g.FillRectangle(fill, _bounds[i].X + S(6), Height - S(3), _bounds[i].Width - S(12), S(3));
        }
    }

    int Hit(Point p) => Array.FindIndex(_bounds, b => b.Contains(p));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = Hit(e.Location);
        if (hit == _hover)
            return;
        _hover = hit;
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && Hit(e.Location) is >= 0 and var hit)
        {
            _selected = hit;
            Invalidate();
            Chosen?.Invoke(hit);
        }
    }
}

sealed class JukeboxLibrary : Control
{
    const int CaseWidth = 156;
    const int CaseHeight = 136;
    const int RowGap = 12;
    const int Peek = 24;
    const float PeekSpeed = 160f;
    const float SeatedSpin = 30f;

    readonly Jukebox _jukebox;
    readonly JukeboxArt _art;
    readonly JukeboxShelf _shelf;
    readonly float[] _peek = new float[JukeboxTable.Albums.Length];
    int _selected;
    int _hover = -1;
    int _focus = -1;
    int _trackHover = -1;
    int _trackSelected = -1;
    float _angle;
    Rectangle _seat;
    Rectangle _tracks;

    public JukeboxLibrary(Jukebox jukebox, JukeboxArt art)
    {
        _jukebox = jukebox;
        _art = art;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _shelf = new JukeboxShelf(this);
        Controls.Add(_shelf);
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate(true);
        });
        var state = jukebox.State;
        if (state.Mode == JukeboxMode.Track && state.TrackOf is { } track)
            _selected = track.Album;
    }

    int S(int value) => LogicalToDeviceUnits(value);

    public int CaseW => S(CaseWidth);

    public int CaseH => S(CaseHeight);

    public int RowH => CaseH + S(RowGap);

    public static IReadOnlyList<int> AlbumTracks(int album) => Enumerable.Range(0, JukeboxTable.Tracks.Length).Where(i => JukeboxTable.Tracks[i].Album == album).ToList();

    public new void Refresh()
    {
        Invalidate();
        _shelf.Invalidate();
    }

    public void Advance(float step)
    {
        var moved = false;
        for (var i = 0; i < _peek.Length; i++)
        {
            var target = i != _selected && (i == _hover || i == _focus) ? Peek : 0f;
            if (Math.Abs(_peek[i] - target) < 0.01f)
                continue;
            _peek[i] = target > _peek[i] ? Math.Min(target, _peek[i] + PeekSpeed * step) : Math.Max(target, _peek[i] - PeekSpeed * step);
            moved = true;
        }
        if (moved)
            _shelf.Invalidate();
        if (_selected >= 0 && Visible)
        {
            _angle = (_angle + SeatedSpin * step) % 360;
            Invalidate(_seat);
        }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var shelfWidth = Math.Min(Width / 2, CaseW + S(Peek) + S(150));
        _shelf.Bounds = new Rectangle(0, 0, shelfWidth, Height);
        _shelf.Relayout();
        var left = shelfWidth + S(16);
        var width = Math.Max(0, Width - left - S(4));
        var seat = Math.Min(width, S(180));
        _seat = new Rectangle(left + (width - seat) / 2, S(12), seat, seat);
        var title = Kit.Display(Kit.BodySize * 1.5f, this);
        var y = _seat.Bottom + S(10) + title.Height + S(4) + Kit.Regular(Kit.BodySize, this).Height + S(12);
        _tracks = new Rectangle(left, y, width, Math.Max(0, Height - y - S(4)));
    }

    public void Select(int album)
    {
        if (album < 0 || album >= JukeboxTable.Albums.Length)
            return;
        _selected = album;
        _trackSelected = -1;
        PerformLayout();
        Refresh();
    }

    public int Selected => _selected;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Hover
    {
        get => _hover;
        set => _hover = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Peeking
    {
        get => _focus;
        set => _focus = value;
    }

    public float PeekOf(int album) => S((int)Math.Round(_peek[album]));

    public JukeboxArt Art => _art;

    IReadOnlyList<int> Tracks => AlbumTracks(_selected);

    int Playing
    {
        get
        {
            var state = _jukebox.State;
            return state.Mode == JukeboxMode.Track ? state.Track : -1;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        if (_selected < 0)
            return;
        var album = JukeboxTable.Albums[_selected];
        _art.PaintDisc(g, _selected, _seat, _angle);
        var title = Kit.Display(Kit.BodySize * 1.5f, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var x = _shelf.Right + S(16);
        var width = Width - x - S(4);
        var y = _seat.Bottom + S(10);
        Kit.DrawText(g, album.Title, title, new Rectangle(x, y, width, title.Height), Kit.Rim, TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        y += title.Height + S(4);
        var tracks = Tracks;
        Kit.DrawText(g, tracks.Count == 1 ? "1 track" : $"{tracks.Count} tracks", body, new Rectangle(x, y, width, body.Height), Kit.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (_tracks.Height <= 0)
            return;
        using (var back = new SolidBrush(Kit.Raised))
        using (var path = Kit.Rounded(_tracks, S(6)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(back, path);
            using var edge = new Pen(Kit.Band);
            g.DrawPath(edge, path);
        }
        var row = body.Height + S(10);
        var playingTrack = Playing;
        var state = g.Save();
        g.SetClip(_tracks);
        for (var i = 0; i < tracks.Count; i++)
        {
            var r = new Rectangle(_tracks.X + S(10), _tracks.Y + S(6) + i * row, _tracks.Width - S(20), row);
            if (r.Top > _tracks.Bottom)
                break;
            var track = JukeboxTable.Tracks[tracks[i]];
            var playing = tracks[i] == playingTrack;
            if (i == _trackSelected || playing)
                using (var fill = new SolidBrush(playing ? Kit.Tab : Kit.Band))
                    g.FillRectangle(fill, r.X - S(4), r.Y, r.Width + S(8), r.Height);
            var colour = playing ? Kit.Rim : i == _trackHover ? Kit.Text : Kit.Muted;
            var number = (i + 1).ToString(CultureInfo.CurrentCulture);
            Kit.DrawText(g, number, body, new Rectangle(r.X, r.Y, S(28), r.Height), Kit.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            var hint = i == _trackSelected && !playing ? S(90) : 0;
            Kit.DrawText(g, track.Title, body, new Rectangle(r.X + S(28), r.Y, r.Width - S(28) - hint, r.Height), colour, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (hint > 0)
                Kit.DrawText(g, "› play now", Kit.Bold(Kit.BodySize, this), new Rectangle(r.Right - hint, r.Y, hint, r.Height), Kit.Rim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
        }
        g.Restore(state);
    }

    int TrackAt(Point p)
    {
        if (!_tracks.Contains(p))
            return -1;
        var row = Kit.Regular(Kit.BodySize, this).Height + S(10);
        var i = (p.Y - _tracks.Y - S(6)) / row;
        return i >= 0 && i < Tracks.Count ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = TrackAt(e.Location);
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        if (hit == _trackHover)
            return;
        _trackHover = hit;
        Invalidate(_tracks);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _trackHover = -1;
        Invalidate(_tracks);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left || TrackAt(e.Location) is not (>= 0 and var hit))
            return;
        if (hit == _trackSelected && Tracks[hit] != Playing)
        {
            _trackSelected = -1;
            _jukebox.PlayTrack(Tracks[hit]);
        }
        else
            _trackSelected = hit;
        Invalidate(_tracks);
    }
}

sealed class JukeboxShelf : ScrollableControl
{
    const int Peek = 24;

    readonly JukeboxLibrary _library;

    public JukeboxShelf(JukeboxLibrary library)
    {
        _library = library;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        AutoScroll = true;
        TabStop = true;
        Kit.Theme(this, "DarkMode_Explorer");
        KitScrollbar.Thin(this);
    }

    int S(int value) => LogicalToDeviceUnits(value);

    public void Relayout()
    {
        AutoScrollMinSize = new Size(0, JukeboxTable.Albums.Length * _library.RowH + S(12));
        Invalidate();
    }

    Rectangle CaseOf(int album) => new(S(8), S(6) + album * _library.RowH, _library.CaseW, _library.CaseH);

    int At(Point p)
    {
        var y = p.Y - AutoScrollPosition.Y - S(6);
        var i = y / _library.RowH;
        return y >= 0 && i < JukeboxTable.Albums.Length && y - i * _library.RowH < _library.CaseH ? i : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        g.TranslateTransform(0, AutoScrollPosition.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var title = Kit.Bold(Kit.BodySize, this);
        var detail = Kit.Regular(Kit.BodySize * 0.9f, this);
        for (var i = 0; i < JukeboxTable.Albums.Length; i++)
        {
            var box = CaseOf(i);
            if (box.Bottom + AutoScrollPosition.Y < 0 || box.Top + AutoScrollPosition.Y > Height)
                continue;
            var selected = i == _library.Selected;
            var album = i;
            if (!selected)
            {
                var discSide = box.Height * 0.9f;
                var peek = _library.PeekOf(i);
                var disc = new RectangleF(box.Right - discSide - S(4) + peek, box.Y + (box.Height - discSide) / 2, discSide, discSide);
                _library.Art.PaintDisc(g, i, disc, 0);
            }
            JukeboxArt.PaintCase(g, box, r => _library.Art.PaintCover(g, album, r), selected, i == _library.Hover);
            var textX = box.Right + S(Peek) + S(8);
            var textWidth = Width - textX - S(4);
            if (textWidth <= S(20))
                continue;
            Kit.DrawText(g, JukeboxTable.Albums[i].Title, title, new Rectangle(textX, box.Y + box.Height / 2 - title.Height * 2, textWidth, title.Height * 2),
                selected ? Kit.Rim : Kit.Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
            var count = JukeboxLibrary.AlbumTracks(i).Count;
            Kit.DrawText(g, count == 1 ? "1 track" : $"{count} tracks", detail, new Rectangle(textX, box.Y + box.Height / 2 + S(4), textWidth, detail.Height), Kit.Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = At(e.Location);
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        _library.Hover = hit;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _library.Hover = -1;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && At(e.Location) is >= 0 and var hit)
        {
            Focus();
            _library.Peeking = hit;
            _library.Select(hit);
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_library.Peeking < 0)
            _library.Peeking = Math.Max(0, _library.Selected);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _library.Peeking = -1;
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var count = JukeboxTable.Albums.Length;
        var focus = Math.Max(0, _library.Peeking);
        switch (e.KeyCode)
        {
            case Keys.Up:
                focus = Math.Max(0, focus - 1);
                break;
            case Keys.Down:
                focus = Math.Min(count - 1, focus + 1);
                break;
            case Keys.Enter or Keys.Space:
                _library.Select(focus);
                break;
            default:
                return;
        }
        e.Handled = true;
        _library.Peeking = focus;
        var top = CaseOf(focus).Top;
        if (top < -AutoScrollPosition.Y)
            AutoScrollPosition = new Point(0, top - S(6));
        else if (top + _library.RowH > -AutoScrollPosition.Y + Height)
            AutoScrollPosition = new Point(0, top + _library.RowH - Height);
        Invalidate();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }
}

sealed class JukeboxNow : Control
{
    const float Spin = 30f;
    const int Transport = 26;
    const int ScrubHeight = 22;

    readonly Jukebox _jukebox;
    readonly JukeboxArt _art;
    readonly MapCatalog _maps;
    readonly MessageNames _names;
    readonly KitIconButton _rewind;
    readonly KitIconButton _play;
    readonly KitIconButton _forward;
    float _angle;
    bool _compact;
    int _minute = -1;
    Rectangle _disc;
    Rectangle _text;
    Rectangle _scrub;
    Rectangle _bar;
    bool _scrubbing;
    double _scrubAt;

    public JukeboxNow(Jukebox jukebox, JukeboxArt art, MapCatalog maps, MessageNames names)
    {
        _jukebox = jukebox;
        _art = art;
        _maps = maps;
        _names = names;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _rewind = new KitIconButton(KitGlyph.Rewind, "Rewind", null, Transport) { BackColor = Kit.Body };
        _play = new KitIconButton(KitGlyph.Play, "Play", null, Transport + 10) { BackColor = Kit.Body };
        _forward = new KitIconButton(KitGlyph.FastForward, "Fast forward", null, Transport) { BackColor = Kit.Body };
        _rewind.Click += (_, _) => _jukebox.Rewind();
        _play.Click += (_, _) => _jukebox.PlayPause();
        _forward.Click += (_, _) => _jukebox.FastForward();
        Controls.AddRange(new Control[] { _rewind, _play, _forward });
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate();
        });
    }

    int S(int value) => LogicalToDeviceUnits(value);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value)
                return;
            _compact = value;
            PerformLayout();
            Invalidate();
        }
    }

    Font TitleFont => Kit.Display(Kit.BodySize * (_compact ? 1.3f : 1.7f), this);
    Font DetailFont => Kit.Regular(Kit.BodySize, this);
    Font TimeFont => Kit.Number(Kit.BodySize * 1.05f, this);

    public int PreferredHeight(int width)
    {
        var disc = Math.Min(width - S(40), S(200));
        return S(12) + disc + S(12) + TitleFont.Height + DetailFont.Height + S(12) + _play.Height + S(10) + S(ScrubHeight) + S(12);
    }

    public new void Refresh()
    {
        _play.Glyph = _jukebox.Playing ? KitGlyph.Pause : KitGlyph.Play;
        _play.AccessibleName = _jukebox.Playing ? "Pause" : "Play";
        var started = _jukebox.Started;
        _rewind.Enabled = started;
        _forward.Enabled = started;
        Invalidate();
    }

    public void Advance(float step)
    {
        if (_jukebox.Playing && !_jukebox.Loading)
        {
            _angle = (_angle + Spin * step) % 360;
            Invalidate(_disc);
        }
        Invalidate(_scrub);
        if (_jukebox.Seconds / 60 is var minute && minute != _minute)
        {
            _minute = minute;
            Invalidate(_text);
        }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_compact)
        {
            var side = Math.Min(S(72), Height - S(16) - S(ScrubHeight));
            _disc = new Rectangle(S(8), S(8), side, side);
            var transport = _rewind.Width + _play.Width + _forward.Width + S(8);
            var tx = Width - transport - S(8);
            var mid = _disc.Y + side / 2;
            _rewind.Location = new Point(tx, mid - _rewind.Height / 2);
            _play.Location = new Point(_rewind.Right + S(4), mid - _play.Height / 2);
            _forward.Location = new Point(_play.Right + S(4), mid - _forward.Height / 2);
            _text = new Rectangle(_disc.Right + S(12), _disc.Y, Math.Max(0, tx - _disc.Right - S(20)), side);
            _scrub = new Rectangle(S(8), _disc.Bottom + S(6), Width - S(16), S(ScrubHeight));
        }
        else
        {
            var disc = Math.Min(Width - S(40), S(200));
            _disc = new Rectangle((Width - disc) / 2, S(12), disc, disc);
            var y = _disc.Bottom + S(12);
            _text = new Rectangle(S(8), y, Width - S(16), TitleFont.Height + DetailFont.Height);
            y = _text.Bottom + S(12);
            var row = _rewind.Width + _play.Width + _forward.Width + S(24);
            var x = (Width - row) / 2;
            _rewind.Location = new Point(x, y + (_play.Height - _rewind.Height) / 2);
            _play.Location = new Point(_rewind.Right + S(12), y);
            _forward.Location = new Point(_play.Right + S(12), y + (_play.Height - _forward.Height) / 2);
            y = _play.Bottom + S(10);
            _scrub = new Rectangle(S(12), y, Width - S(24), S(ScrubHeight));
        }
        var clockWidth = Kit.MeasureText("00:00", TimeFont, Size.Empty, TextFormatFlags.SingleLine).Width + S(8);
        _bar = new Rectangle(_scrub.X + clockWidth, _scrub.Y + _scrub.Height / 2 - S(3), Math.Max(0, _scrub.Width - clockWidth * 2), S(6));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var (title, detail, cover) = JukeboxNames.Now(_jukebox.State, _jukebox.Seconds, _names, _maps);
        _art.PaintDisc(g, cover, _disc, _angle);
        var flags = (_compact ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        var y = _compact ? _text.Y + (_text.Height - TitleFont.Height - DetailFont.Height) / 2 : _text.Y;
        Kit.DrawText(g, title, TitleFont, new Rectangle(_text.X, y, _text.Width, TitleFont.Height), Kit.Rim, flags);
        Kit.DrawText(g, detail, DetailFont, new Rectangle(_text.X, y + TitleFont.Height, _text.Width, DetailFont.Height), Kit.Muted, flags);
        Scrubber(g);
    }

    void Scrubber(Graphics g)
    {
        var end = _jukebox.End;
        var now = _scrubbing ? _scrubAt : _jukebox.Clock;
        var number = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        Kit.DrawText(g, _jukebox.Loading && !_scrubbing ? "…" : JukeboxView.Clock(now), TimeFont, new Rectangle(_scrub.X, _scrub.Y, _bar.X - _scrub.X - S(6), _scrub.Height), Kit.Time, number | TextFormatFlags.Right);
        Kit.DrawText(g, JukeboxView.Clock(end), TimeFont, new Rectangle(_bar.Right + S(6), _scrub.Y, _scrub.Right - _bar.Right - S(6), _scrub.Height), Kit.Faint, number | TextFormatFlags.Left);
        if (_bar.Width <= 0)
            return;
        using (var back = new SolidBrush(Kit.Band))
        using (var path = Kit.Pill(_bar))
            g.FillPath(back, path);
        if (end <= 0)
            return;
        var at = _bar.X + (float)(Math.Clamp(now / end, 0, 1) * _bar.Width);
        var played = new RectangleF(_bar.X, _bar.Y, Math.Max(0, at - _bar.X), _bar.Height);
        if (played.Width > 0)
            using (var fill = new SolidBrush(Kit.TabSelected))
            using (var path = Kit.Pill(played))
                g.FillPath(fill, path);
        if (at < _bar.Right)
            using (var ahead = new SolidBrush(Color.FromArgb(0x60, Kit.Frame)))
                g.FillRectangle(ahead, at, _bar.Y + S(1), _bar.Right - at, _bar.Height - S(2));
        using (var tick = new Pen(Kit.Rim, 1.2f))
            foreach (var mark in _jukebox.Marks)
            {
                var x = _bar.X + (float)(Math.Clamp(mark / end, 0, 1) * _bar.Width);
                g.DrawLine(tick, x, _bar.Y - S(4), x, _bar.Bottom + S(4));
            }
        var knob = S(12);
        using (var head = new SolidBrush(Kit.Rim))
            g.FillEllipse(head, at - knob / 2f, _bar.Y + _bar.Height / 2f - knob / 2f, knob, knob);
        using (var edge = new Pen(Kit.Body, 1.5f))
            g.DrawEllipse(edge, at - knob / 2f, _bar.Y + _bar.Height / 2f - knob / 2f, knob, knob);
    }

    double SecondsAt(int x) => _bar.Width <= 0 ? 0 : Math.Clamp((x - _bar.X) / (double)_bar.Width, 0, 1) * _jukebox.End;

    Rectangle ScrubHit => Rectangle.Inflate(new Rectangle(_bar.X, _scrub.Y, _bar.Width, _scrub.Height), S(6), 0);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !_jukebox.Started || _jukebox.End <= 0 || !ScrubHit.Contains(e.Location))
            return;
        _scrubbing = true;
        _scrubAt = SecondsAt(e.X);
        Capture = true;
        Invalidate(_scrub);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _scrubbing || _jukebox.Started && ScrubHit.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        if (!_scrubbing)
            return;
        _scrubAt = SecondsAt(e.X);
        Invalidate(_scrub);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_scrubbing)
            return;
        _scrubbing = false;
        Capture = false;
        _jukebox.SeekTo(SecondsAt(e.X));
        Invalidate(_scrub);
    }
}

[Flags]
enum JukeboxSections
{
    None = 0,
    Conditions = 1,
    Age = 2,
    Here = 4,
    Live = 8,
    Volume = 16,
    All = Conditions | Age | Here | Live | Volume,
    Player = Conditions | Live | Volume
}

sealed class JukeboxLive : ScrollableControl
{
    const int Side = 12;
    const int AgeGroup = -1;
    const int LinkGroup = -3;
    public const string SunSongItem = "Item_Melody_SunSong";
    static readonly int[] Hours = { 0, 6, 12, 18, 24 };

    sealed record Chip(int Group, int Option, string Label, Rectangle Bounds);

    sealed record Row(int Spot, string Title, string? Note, Rectangle Bounds);

    readonly Jukebox _jukebox;
    readonly GameAudio _game;
    readonly StudioArt _studio;
    readonly Config _config;
    readonly KitSlider _volume;
    readonly List<(int Control, KitSlider Slider)> _faders = new();
    readonly List<(int Control, KitButton Button)> _steps = new();
    readonly List<Chip> _chips = new();
    readonly List<Row> _rows = new();
    readonly List<(string Text, int Y)> _headings = new();
    readonly Dictionary<int, int> _labelsAt = new();
    readonly List<(string Text, int Y)> _groupLabels = new();
    JukeboxSections _sections = JukeboxSections.All;
    int _volumeTop = -1;
    int _soundingTop = -1;
    int _hoverChip = -1;
    int _hoverRow = -1;
    string _gameLine = "";
    string _sounding = "";
    JukeboxTrack? _built;
    bool _ever;
    Rectangle _clockText = Rectangle.Empty;
    Rectangle _strip = Rectangle.Empty;
    Rectangle _sun = Rectangle.Empty;
    bool _hoverSun;
    bool _dragging;
    int _dragSeconds;
    int _shownMinute = -1;
    int _sunIcon = -1;

    public JukeboxLive(Jukebox jukebox, GameAudio game, StudioArt studio, Config config, Action saveConfig)
    {
        _jukebox = jukebox;
        _game = game;
        _studio = studio;
        _config = config;
        _volume = new KitSlider { Value = Math.Clamp(config.JukeboxVolume, 0, 100) / 100f };
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        AutoScroll = true;
        Kit.Theme(this, "DarkMode_Explorer");
        KitScrollbar.Thin(this);
        _volume.Moved += v =>
        {
            _config.JukeboxVolume = (int)Math.Round(v * 100);
            Invalidate();
        };
        _volume.Released += saveConfig;
        _volume.AccessibleName = "Volume";
        Controls.Add(_volume);
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate();
        });
    }

    int S(int value) => LogicalToDeviceUnits(value);

    Font Heading => Kit.Bold(Kit.BodySize, this);
    Font Body => Kit.Regular(Kit.BodySize, this);
    Font ClockFont => Kit.Number(Kit.BodySize * 1.7f, this);
    Font HourFont => Kit.Number(Kit.BodySize * 0.8f, this);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SunIcon
    {
        get => _sunIcon;
        set
        {
            if (_sunIcon == value)
                return;
            _sunIcon = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public JukeboxSections Sections
    {
        get => _sections;
        set
        {
            if (_sections == value)
                return;
            _sections = value;
            _ever = false;
            Rebuild();
        }
    }

    bool Has(JukeboxSections section) => (_sections & section) != 0;

    public void Rebuild()
    {
        var track = Has(JukeboxSections.Live) ? _jukebox.FrontTrack : null;
        if (_ever && ReferenceEquals(track, _built))
        {
            Refresh();
            return;
        }
        _ever = true;
        _built = track;
        foreach (var (_, slider) in _faders)
        {
            Controls.Remove(slider);
            slider.Dispose();
        }
        foreach (var (_, button) in _steps)
        {
            Controls.Remove(button);
            button.Dispose();
        }
        _faders.Clear();
        _steps.Clear();
        if (track is not null)
            for (var i = 0; i < track.Controls.Count; i++)
            {
                var index = i;
                var c = track.Controls[i];
                if (c.Kind == JukeboxControlKind.Fader)
                {
                    var slider = new KitSlider { AccessibleName = c.Label };
                    slider.Moved += v => _jukebox.Fade(index, v);
                    _faders.Add((i, slider));
                    Controls.Add(slider);
                }
                else if (c.Kind == JukeboxControlKind.Step)
                {
                    var button = new KitButton { Text = c.Stages.Count == 1 ? JukeboxNames.Clean(c.Label) : "Next cue" };
                    button.Size = button.GetPreferredSize(Size.Empty);
                    button.Click += (_, _) => _jukebox.Advance(index);
                    _steps.Add((i, button));
                    Controls.Add(button);
                }
            }
        _volume.Visible = Has(JukeboxSections.Volume);
        Refresh();
    }

    public new void Refresh()
    {
        if (!ReferenceEquals(Has(JukeboxSections.Live) ? _jukebox.FrontTrack : null, _built))
        {
            Rebuild();
            return;
        }
        foreach (var (control, slider) in _faders)
            if (!slider.Dragging)
                slider.Value = _jukebox.FaderValue(control) is var v && !float.IsNaN(v) ? v : 0;
        if (_built is { } track)
            foreach (var (control, button) in _steps)
                button.Enabled = _jukebox.StepsTaken(control) < track.Controls[control].Stages.Count;
        PerformLayout();
        Invalidate();
    }

    public void ShowGame()
    {
        var line = _game.State switch
        {
            GameMuteState.MutedByPlayer => "Game muted by you",
            GameMuteState.NotRunning => "",
            _ => _config.JukeboxMuteGame ? "Game muted while the Jukebox plays" : ""
        };
        if (line == _gameLine)
            return;
        _gameLine = line;
        Invalidate();
    }

    public void Frame()
    {
        if (!Visible)
            return;
        if (Has(JukeboxSections.Conditions) && !_dragging && _jukebox.Seconds / 60 is var minute && minute != _shownMinute)
        {
            _shownMinute = minute;
            Invalidate(ClockArea);
        }
        if (!Has(JukeboxSections.Live))
            return;
        var sounding = string.Join("|", _jukebox.Sounding().Select(s => $"{s.Key}{s.Tail}{Math.Round(s.Level, 2)}"));
        if (sounding == _sounding)
            return;
        _sounding = sounding;
        PerformLayout();
        Invalidate();
    }

    Rectangle ClockArea
    {
        get
        {
            if (_strip.IsEmpty)
                return Rectangle.Empty;
            var area = Rectangle.Union(Rectangle.Union(_clockText, _sun), Rectangle.Inflate(_strip, S(8), S(8) + HourFont.Height));
            area.Offset(0, AutoScrollPosition.Y);
            return area;
        }
    }

    void ClockRow(ref int y, int x, int width)
    {
        _groupLabels.Add(("Time of day", y - AutoScrollPosition.Y));
        y += Body.Height + S(4);
        var icon = S(22);
        var label = Kit.MeasureText("Sun's Song", Body, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        var button = new Size(S(8) + icon + S(6) + label + S(12), Math.Max(icon, Body.Height) + S(10));
        var row = Math.Max(ClockFont.Height, button.Height);
        var top = y - AutoScrollPosition.Y;
        _clockText = new Rectangle(x, top + (row - ClockFont.Height) / 2, Kit.MeasureText("00:00", ClockFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(6), ClockFont.Height);
        _sun = new Rectangle(x + width - button.Width, top + (row - button.Height) / 2, button.Width, button.Height);
        y += row + S(12);
        _strip = new Rectangle(x + S(2), y - AutoScrollPosition.Y, Math.Max(S(40), width - S(4)), S(12));
        y += _strip.Height + S(4) + HourFont.Height + S(12);
    }

    int SecondsAt(int x)
    {
        var at = Math.Clamp((x - _strip.X) / (double)Math.Max(1, _strip.Width), 0, 1);
        return (int)Math.Round(at * JukeboxClock.DaySeconds / 60) * 60 % JukeboxClock.DaySeconds;
    }

    bool OnStrip(Point p) => !_strip.IsEmpty && Rectangle.Inflate(_strip, S(4), S(8)).Contains(Local(p));

    bool OnSun(Point p) => !_sun.IsEmpty && _sun.Contains(Local(p));

    void PaintClock(Graphics g)
    {
        if (_strip.IsEmpty)
            return;
        var faint = ClockFaint;
        var seconds = _dragging ? _dragSeconds : _jukebox.Seconds;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        Kit.DrawText(g, JukeboxClock.Text(seconds), ClockFont, _clockText, faint ? Kit.Faint : Kit.Text, flags);
        Color Dim(Color c) => faint ? Color.FromArgb(0x70, c) : c;
        float At(int s) => _strip.X + _strip.Width * (s / (float)JukeboxClock.DaySeconds);
        using (var path = Kit.Rounded(_strip, _strip.Height / 2))
        {
            var state = g.Save();
            g.SetClip(path);
            using (var night = new SolidBrush(Dim(Kit.Band)))
                g.FillRectangle(night, _strip);
            using (var day = new SolidBrush(Dim(Color.FromArgb(0xB0, Kit.Gold))))
                g.FillRectangle(day, At(JukeboxClock.DayStart), _strip.Y, At(JukeboxClock.NightStart) - At(JukeboxClock.DayStart), _strip.Height);
            g.Restore(state);
            using var edge = new Pen(Dim(Kit.Frame));
            g.DrawPath(edge, path);
        }
        foreach (var hour in Hours)
        {
            var hx = At(hour * 3600);
            var text = $"{hour:00}";
            var w = Kit.MeasureText(text, HourFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            var lx = (int)Math.Clamp(hx - w / 2f, _strip.X, _strip.Right - w);
            Kit.DrawText(g, text, HourFont, new Rectangle(lx, _strip.Bottom + S(4), w, HourFont.Height), Kit.Faint, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        var mx = At(seconds);
        using (var marker = new Pen(Dim(Kit.Rim), S(2)))
            g.DrawLine(marker, mx, _strip.Y - S(4), mx, _strip.Bottom + S(2));
        using (var knob = new SolidBrush(Dim(Kit.Rim)))
            g.FillEllipse(knob, mx - S(4), _strip.Y - S(8), S(8), S(8));
        using (var pill = Kit.Pill(new RectangleF(_sun.X + 0.5f, _sun.Y + 0.5f, _sun.Width - 1, _sun.Height - 1)))
        {
            using (var fill = new SolidBrush(_hoverSun ? Kit.HeaderBottom : Kit.Button))
                g.FillPath(fill, pill);
            using var edge = new Pen(Kit.Frame);
            g.DrawPath(edge, pill);
        }
        var icon = new Rectangle(_sun.X + S(8), _sun.Y + (_sun.Height - S(22)) / 2, S(22), S(22));
        if (_sunIcon >= 0 && _studio.Current?.Stamp(StudioArt.SongFamily, $"OcarinaMelodyIcon_{_sunIcon:00}") is { } stamp)
        {
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(stamp.Bitmap, icon);
            g.Restore(state);
        }
        else
            KitGlyphs.Paint(g, KitGlyph.Sun, icon, Kit.Gold);
        Kit.DrawText(g, "Sun's Song", Body, new Rectangle(icon.Right + S(6), _sun.Y, _sun.Right - icon.Right - S(6), _sun.Height), Kit.Text, flags);
    }

    void Group(int group, string label, string[] options, int selected, bool[]? open, ref int y, int x, int width)
    {
        _groupLabels.Add((label, y - AutoScrollPosition.Y));
        y += Body.Height + S(4);
        var cx = x;
        var chipHeight = Body.Height + S(10);
        for (var o = 0; o < options.Length; o++)
        {
            var w = Kit.MeasureText(options[o], Body, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(24);
            if (cx + w > x + width && cx > x)
            {
                cx = x;
                y += chipHeight + S(6);
            }
            if (open is null || open[o])
                _chips.Add(new Chip(group, o, options[o], new Rectangle(cx, y - AutoScrollPosition.Y, w, chipHeight)));
            else
                _chips.Add(new Chip(group, -100 - o, options[o], new Rectangle(cx, y - AutoScrollPosition.Y, w, chipHeight)));
            cx += w + S(6);
        }
        y += chipHeight + S(12);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var width = ClientSize.Width - S(Side) * 2;
        var x = S(Side);
        var y = S(8) + AutoScrollPosition.Y;
        _chips.Clear();
        _rows.Clear();
        _headings.Clear();
        _labelsAt.Clear();
        _groupLabels.Clear();
        _volumeTop = -1;
        _soundingTop = -1;
        _clockText = _strip = _sun = Rectangle.Empty;
        var state = _jukebox.State;
        var place = state.Mode == JukeboxMode.Place;
        if (Has(JukeboxSections.Conditions))
        {
            _headings.Add(("Conditions", y - AutoScrollPosition.Y));
            y += Heading.Height + S(8);
            if (Has(JukeboxSections.Age) && place)
            {
                var offers = state.PlaceOf is { } p ? new[] { p.Offers(JukeboxAge.Child), p.Offers(JukeboxAge.Adult) } : null;
                Group(AgeGroup, "Age", new[] { "Child", "Adult" }, (int)state.Age, offers, ref y, x, width);
            }
            ClockRow(ref y, x, width);
            Group(LinkGroup, "Link", Enum.GetValues<JukeboxLink>().Select(JukeboxNames.Of).ToArray(), (int)state.Link, null, ref y, x, width);
        }
        if (Has(JukeboxSections.Here) && place && state.Here is { } here)
        {
            _headings.Add(("Here", y - AutoScrollPosition.Y));
            y += Heading.Height + S(8);
            var row = Body.Height + S(12);
            _rows.Add(new Row(-1, "Outdoors", here.Music is null ? "No music plays here" : null, new Rectangle(x, y - AutoScrollPosition.Y, width, row)));
            y += row + S(2);
            for (var i = 0; i < here.Spots.Count; i++)
            {
                var spot = here.Spots[i];
                var note = spot.Kind switch
                {
                    JukeboxSpotKind.Battle => "Battle",
                    JukeboxSpotKind.Moment => "Moment",
                    _ => null
                };
                _rows.Add(new Row(i, JukeboxNames.Clean(spot.Title), note, new Rectangle(x, y - AutoScrollPosition.Y, width, row)));
                y += row + S(2);
            }
            y += S(10);
        }
        if (Has(JukeboxSections.Live))
        {
            if (_built is { } track && track.Controls.Count > 0)
            {
                _headings.Add(("Live", y - AutoScrollPosition.Y));
                y += Heading.Height + S(8);
                for (var i = 0; i < track.Controls.Count; i++)
                {
                    var c = track.Controls[i];
                    switch (c.Kind)
                    {
                        case JukeboxControlKind.Choice:
                            Group(i, c.Label, c.Options.Select(o => o.Label).ToArray(), _jukebox.Choice(i), null, ref y, x, width);
                            break;
                        case JukeboxControlKind.Fader:
                        {
                            _labelsAt[i] = y - AutoScrollPosition.Y;
                            y += Body.Height + S(4);
                            if (_faders.FirstOrDefault(f => f.Control == i).Slider is { } slider)
                            {
                                slider.Bounds = new Rectangle(x, y, width - S(52), slider.Height);
                                y += slider.Height + S(14);
                            }
                            break;
                        }
                        case JukeboxControlKind.Step:
                        {
                            _labelsAt[i] = y - AutoScrollPosition.Y;
                            y += Body.Height + S(4);
                            if (_steps.FirstOrDefault(s => s.Control == i).Button is { } button)
                            {
                                button.Location = new Point(x, y);
                                y += button.Height + S(14);
                            }
                            break;
                        }
                    }
                }
            }
            _soundingTop = y - AutoScrollPosition.Y;
            var rows = Math.Max(1, _jukebox.Sounding().Count);
            y += Heading.Height + S(8) + rows * (Body.Height + S(6)) + S(12);
        }
        if (Has(JukeboxSections.Volume))
        {
            _volumeTop = y - AutoScrollPosition.Y;
            y += Heading.Height + S(4);
            _volume.Bounds = new Rectangle(x, y, width, _volume.Height);
            y += _volume.Height + S(4) + Body.Height + S(12);
        }
        var size = new Size(0, y - AutoScrollPosition.Y);
        if (size != AutoScrollMinSize)
            AutoScrollMinSize = size;
    }

    int Selected(int group)
    {
        var state = _jukebox.State;
        return group switch
        {
            AgeGroup => (int)state.Age,
            LinkGroup => (int)state.Link,
            _ => _jukebox.Choice(group)
        };
    }

    bool ClockFaint => _jukebox.Started && !BgmPlayer.ClockGlobals.Any(_jukebox.Reads);

    bool Faint(int group)
    {
        if (!_jukebox.Started)
            return false;
        return group == LinkGroup && _jukebox.State.Mode == JukeboxMode.Track && !_jukebox.Reads(1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        g.TranslateTransform(0, AutoScrollPosition.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var x = S(Side);
        var width = ClientSize.Width - S(Side) * 2;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        foreach (var (text, y) in _headings)
            Rule(g, text, x, y, width);
        foreach (var (text, y) in _groupLabels)
            Kit.DrawText(g, JukeboxNames.Clean(text), Body, new Rectangle(x, y, width, Body.Height), Kit.Faint, flags);
        PaintClock(g);
        for (var i = 0; i < _chips.Count; i++)
        {
            var chip = _chips[i];
            var closed = chip.Option <= -100;
            var selected = !closed && Selected(chip.Group) == chip.Option;
            var faint = closed || Faint(chip.Group);
            var hover = i == _hoverChip && !closed;
            using var path = Kit.Pill(new RectangleF(chip.Bounds.X + 0.5f, chip.Bounds.Y + 0.5f, chip.Bounds.Width - 1, chip.Bounds.Height - 1));
            var fill = selected ? Kit.TabSelected : hover ? Kit.HeaderBottom : Kit.Button;
            using (var brush = new SolidBrush(faint ? Color.FromArgb(0x70, fill) : fill))
                g.FillPath(brush, path);
            using (var edge = new Pen(faint ? Color.FromArgb(0x70, selected ? Kit.Rim : Kit.Frame) : selected ? Kit.Rim : Kit.Frame, selected ? 1.5f : 1f))
                g.DrawPath(edge, path);
            Kit.DrawText(g, chip.Label, Body, chip.Bounds, faint ? Kit.Faint : selected ? Kit.Text : Kit.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        var state = _jukebox.State;
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var here = state.Spot == row.Spot;
            var fill = here ? Kit.Tab : i == _hoverRow ? Kit.Band : i % 2 == 0 ? Kit.Raised : Color.FromArgb(0x1F, 0x1B, 0x17);
            using (var brush = new SolidBrush(fill))
            using (var path = Kit.Rounded(row.Bounds, S(4)))
                g.FillPath(brush, path);
            var inner = Rectangle.Inflate(row.Bounds, -S(10), 0);
            var noteWidth = row.Note is null ? 0 : Kit.MeasureText(row.Note, Body, Size.Empty, flags).Width + S(8);
            Kit.DrawText(g, row.Title, Body, new Rectangle(inner.X, inner.Y, inner.Width - noteWidth, inner.Height), here ? Kit.Rim : Kit.Text, flags | TextFormatFlags.VerticalCenter);
            if (row.Note is { } note)
                Kit.DrawText(g, note, Body, inner, row.Spot < 0 ? Kit.Faint : here ? Kit.Rim : Kit.Faint, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
        if (_built is { } track)
            foreach (var (i, at) in _labelsAt)
            {
                var c = track.Controls[i];
                Kit.DrawText(g, JukeboxNames.Clean(c.Label), Body, new Rectangle(x, at, width, Body.Height), Kit.Faint, flags);
                if (c.Kind == JukeboxControlKind.Fader && _faders.FirstOrDefault(f => f.Control == i).Slider is { } slider)
                    Kit.DrawText(g, $"{Math.Round(slider.Value * 100)} %", Body, new Rectangle(slider.Right + S(6), slider.Top - AutoScrollPosition.Y, S(46), slider.Height), Kit.Muted,
                        flags | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                if (c.Kind == JukeboxControlKind.Step && _steps.FirstOrDefault(s => s.Control == i).Button is { } button)
                    Kit.DrawText(g, $"{_jukebox.StepsTaken(i)} / {c.Stages.Count}", Kit.Number(Kit.BodySize, this),
                        new Rectangle(button.Right + S(10), button.Top - AutoScrollPosition.Y, S(80), button.Height), Kit.Time, flags | TextFormatFlags.VerticalCenter);
            }
        if (_soundingTop >= 0)
            Sounding(g, x, width, flags);
        if (_volumeTop >= 0)
        {
            Kit.DrawText(g, "Volume", Heading, new Rectangle(x, _volumeTop, width, Heading.Height), Kit.Faint, flags);
            Kit.DrawText(g, $"{Math.Clamp(_config.JukeboxVolume, 0, 100)} %", Body, new Rectangle(x, _volumeTop, width, Heading.Height), Kit.Muted, flags | TextFormatFlags.Right);
            if (_gameLine.Length > 0)
                Kit.DrawText(g, _gameLine, Body, new Rectangle(x, _volume.Bottom - AutoScrollPosition.Y + S(4), width, Body.Height), Kit.Muted, flags);
        }
    }

    void Sounding(Graphics g, int x, int width, TextFormatFlags flags)
    {
        var top = _soundingTop;
        Rule(g, "Now sounding", x, top, width);
        top += Heading.Height + S(8);
        var sounds = _jukebox.Sounding();
        if (sounds.Count == 0)
        {
            Kit.DrawText(g, _jukebox.Playing ? "…" : "—", Body, new Rectangle(x, top, width, Body.Height), Kit.Faint, flags);
            return;
        }
        var piece = _jukebox.FrontPiece ?? "";
        foreach (var sound in sounds)
        {
            var name = SoundName(sound.Key, piece);
            var colour = sound.Tail ? Kit.Faint : Kit.Text;
            var bar = sound.Layer >= 0 ? S(80) : 0;
            Kit.DrawText(g, name, Body, new Rectangle(x, top, width - bar - (bar > 0 ? S(8) : 0), Body.Height), colour, flags);
            if (bar > 0)
            {
                var lane = new Rectangle(x + width - bar, top + Body.Height / 2 - S(3), bar, S(6));
                using (var back = new SolidBrush(Kit.Band))
                    g.FillRectangle(back, lane);
                using (var fill = new SolidBrush(sound.Tail ? Kit.Frame : Kit.TabSelected))
                    g.FillRectangle(fill, lane.X, lane.Y, (int)(lane.Width * Math.Clamp(sound.Level, 0, 1)), lane.Height);
            }
            top += Body.Height + S(6);
        }
    }

    void Rule(Graphics g, string text, int x, int y, int width)
    {
        var size = Kit.MeasureText(text, Heading, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        Kit.DrawText(g, text, Heading, new Point(x, y), Kit.Rim, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        using var pen = new Pen(Kit.Band);
        var mid = y + Heading.Height / 2;
        g.DrawLine(pen, x + size.Width + S(8), mid, x + width, mid);
    }

    internal static string SoundName(string key, string piece)
    {
        var name = piece.Length > 0 && key.StartsWith(piece + "_", StringComparison.Ordinal) ? key[(piece.Length + 1)..] : key.StartsWith("BGM_", StringComparison.Ordinal) ? key[4..] : key;
        return name.Replace('_', ' ');
    }

    Point Local(Point p) => new(p.X, p.Y - AutoScrollPosition.Y);

    int ChipAt(Point p)
    {
        var at = Local(p);
        return _chips.FindIndex(c => c.Bounds.Contains(at) && c.Option > -100);
    }

    int RowAt(Point p)
    {
        var at = Local(p);
        return _rows.FindIndex(r => r.Bounds.Contains(at));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !OnStrip(e.Location))
            return;
        _dragging = true;
        _dragSeconds = SecondsAt(e.X);
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging)
            return;
        _dragging = false;
        Capture = false;
        _dragSeconds = SecondsAt(e.X);
        _jukebox.SetClock(_dragSeconds);
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!_dragging || Capture)
            return;
        _dragging = false;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            _dragSeconds = SecondsAt(e.X);
            Invalidate();
            return;
        }
        var chip = ChipAt(e.Location);
        var row = chip < 0 ? RowAt(e.Location) : -1;
        var sun = OnSun(e.Location);
        Cursor = chip >= 0 || row >= 0 || sun || OnStrip(e.Location) ? Cursors.Hand : Cursors.Default;
        if (chip == _hoverChip && row == _hoverRow && sun == _hoverSun)
            return;
        _hoverChip = chip;
        _hoverRow = row;
        _hoverSun = sun;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverChip = -1;
        _hoverRow = -1;
        _hoverSun = false;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        if (OnSun(e.Location))
        {
            _jukebox.SunSong();
            return;
        }
        if (ChipAt(e.Location) is >= 0 and var hit)
        {
            var chip = _chips[hit];
            switch (chip.Group)
            {
                case AgeGroup:
                    _jukebox.SetAge((JukeboxAge)chip.Option);
                    break;
                case LinkGroup:
                    _jukebox.SetLink((JukeboxLink)chip.Option);
                    break;
                default:
                    _jukebox.Choose(chip.Group, chip.Option);
                    break;
            }
            return;
        }
        if (RowAt(e.Location) is >= 0 and var at)
        {
            var state = _jukebox.State;
            var spot = _rows[at].Spot;
            if (state.Spot != spot)
                _jukebox.Move(state.Place, spot, state.Age);
        }
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        PerformLayout();
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        PerformLayout();
        Invalidate();
    }
}
