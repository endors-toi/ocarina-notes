using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class MapView : JournalPageView
{
    const int TexturesKept = 4;
    const int Gap = 18;
    const int FollowSpace = 48;
    const double HalvedBelow = 0.3;
    const double HalfOverlap = 0.1;
    static readonly (string Name, string[] Labels)[] Groups =
    {
        ("Hyrule", new[] { "HyruleField", "Market", "HyruleCastle", "GanonCastle", "LonLonRanch" }),
        ("Forest", new[] { "KokiriForest", "LostWood", "SacredForestMeadow" }),
        ("Kakariko & Death Mountain", new[] { "KakarikoVillage", "Graveyard", "DeathMountainTrail", "GoronCity", "DeathMountainCrater" }),
        ("Zora & Lake Hylia", new[] { "ZoraRiver", "ZoraDomain", "ZoraFountain", "LakeHylia" }),
        ("Gerudo & Desert", new[] { "GerudoValley", "GerudoFortress", "HountedWasteland", "DesertColossus" }),
        ("Young Temples", new[] { "InsideTheDekuTree", "DodongoCavern", "InsideJabuJabuBelly" }),
        ("Adult Temples", new[] { "ForestTemple", "FireTemple", "WaterTemple", "ShadowTemple", "SpiritTemple" }),
        ("Other Dungeons", new[] { "BottomOfTheWell", "IceCavern", "GerudoTrainingGround", "InsideGanonCastle" })
    };

    readonly MapSync _sync;
    readonly MessageNames _names;
    readonly MapCatalog _maps;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly LinkWatch _watch;
    readonly MapTextures _textures;
    readonly MapCanvas _canvas;
    readonly MapFrame _frame;
    readonly MapTitle _title;
    readonly MapChooser _chooser;
    readonly MapTextRow _follow;
    readonly MapTextRow _floors;
    readonly KitCheckBox _hide;
    readonly MapLine _situation;
    readonly MissingLine _missing;
    readonly KitButton _popOutButton;
    (int Area, string Texture)? _zoomFor;
    bool _upperHalf;
    MapPopOut? _popOut;
    long _visitsLogged;
    int? _floorsFor;
    int? _chosen;
    string? _floor;
    int? _linkArea;
    bool _canFollow;
    bool _syncingHide;

    public MapView(MapSync sync, MessageNames names, SceneData scenes, MapCatalog maps, Config config, Action saveConfig)
    {
        _sync = sync;
        _names = names;
        _maps = maps;
        _config = config;
        _saveConfig = saveConfig;
        _watch = new LinkWatch(sync, names, scenes, maps);
        sync.Changed += SyncChanged;

        _canvas = new MapCanvas();
        _frame = new MapFrame(_canvas);
        _textures = new MapTextures(maps, TexturesKept, SynchronizationContext.Current!, ShowMap, art => _canvas.Showing(art));

        _title = new MapTitle();
        _title.Click += (_, _) => ToggleChooser();
        _title.Stepped += Step;
        _chooser = new MapChooser { Visible = false };
        _chooser.Chosen += Choose;
        _chooser.Dismissed += CloseChooser;
        _follow = new MapTextRow(Kit.Rim, Kit.Gold) { Visible = false };
        _follow.Show(new[] { ("", "Follow Link") }, null);
        _follow.Chosen += _ => Follow();

        _floors = new MapTextRow(Kit.Muted, Kit.Text) { Visible = false };
        _floors.Chosen += FloorChosen;

        _hide = new KitCheckBox { AutoSize = true, Text = "Hide places not visited", BackColor = Kit.Body };
        ShowHide();
        _hide.CheckedChanged += (_, _) =>
        {
            if (_syncingHide || (!_config.NoSpoilers && _config.HideUnvisited == _hide.Checked))
                return;
            if (_config.NoSpoilers && !_hide.Checked)
                _config.SetSpoilers(true);
            _config.HideUnvisited = _hide.Checked;
            _config.SpoilerChanged();
            _saveConfig();
            ShowMap();
        };

        _situation = new MapLine();
        _missing = new MissingLine();
        _popOutButton = new KitButton { Text = "Pop out", Glyph = KitGlyph.PopOut, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Kit.Body, Visible = false };
        _popOutButton.Click += (_, _) =>
        {
            if (PoppedOut)
                PopIn();
            else
                PopOut();
        };

        Controls.Add(_title);
        Controls.Add(_floors);
        Controls.Add(_follow);
        Controls.Add(_hide);
        Controls.Add(_situation);
        Controls.Add(_chooser);
        Controls.Add(_frame);
        Controls.Add(_missing);
        Controls.Add(_popOutButton);
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate(true);
        });
        Task.Run(() => names.Place("_"));
    }

    bool Browsing => _chosen is not null;

    public bool PoppedOut => _popOut is not null;

    void ShowHide()
    {
        _syncingHide = true;
        try
        {
            if (_hide.Checked != _config.SpoilerMap)
                _hide.Checked = _config.SpoilerMap;
        }
        finally
        {
            _syncingHide = false;
        }
    }

    public void ApplyDefaults()
    {
        ShowHide();
        ShowMap();
        _popOut?.SetPinned(_config.MapPopOutPinned);
    }

    public override bool Ticking => Visible || PoppedOut;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _textures.LoadLinkIcon(_canvas.SetLinkIcon);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var gap = S(Gap);
        var width = Width;
        var rowHeight = Math.Max(Math.Max(_title.PreferredHeight, _floors.PreferredHeight), _follow.PreferredHeight) + S(4);
        _hide.Location = new Point(Math.Max(0, width - _hide.Width), (rowHeight - _hide.Height) / 2);
        var followWidth = _follow.PreferredWidth;
        _follow.Bounds = new Rectangle(Math.Max(0, _hide.Left - gap - followWidth), 0, followWidth, rowHeight);
        _follow.Visible = _canFollow;
        var room = Math.Max(0, _follow.Left - S(FollowSpace));
        var floorsWidth = _floors.Visible ? Math.Min(_floors.PreferredWidth, room) : 0;
        var titleWidth = Math.Max(0, Math.Min(_title.PreferredWidth, room - (_floors.Visible ? floorsWidth + gap : 0)));
        _title.Bounds = new Rectangle(0, 0, titleWidth, rowHeight);
        if (_floors.Visible)
            _floors.Bounds = new Rectangle(_title.Right + gap, 0, floorsWidth, rowHeight);

        var lineHeight = _situation.PreferredHeight;
        _situation.Bounds = new Rectangle(0, rowHeight, width, lineHeight);
        var bottomHeight = Math.Max(_missing.PreferredHeight, _popOutButton.Height);
        var bottom = Height - bottomHeight;
        _popOutButton.Location = new Point(Math.Max(0, width - _popOutButton.Width), bottom + (bottomHeight - _popOutButton.Height) / 2);
        _missing.Bounds = new Rectangle(0, bottom, Math.Max(0, _popOutButton.Left - gap), bottomHeight);
        var mapTop = rowHeight + lineHeight + S(6);
        var map = new Rectangle(0, mapTop, width, Math.Max(0, bottom - S(8) - mapTop));
        _chooser.Bounds = map;
        _frame.Bounds = map;
        _frame.Visible = !_chooser.Visible;
    }

    public override void Entering()
    {
        _sync.Retry("the Map view opened");
        RefreshView();
    }

    public void Select(string select)
    {
        if (!int.TryParse(select, NumberStyles.None, CultureInfo.InvariantCulture, out var area) || _maps.Current is not { } data || area >= data.Areas.Count)
            return;
        if (_chooser.Visible)
            CloseChooser();
        Pick(area);
    }

    public override void Leaving()
    {
        base.Leaving();
        if (_chooser.Visible)
            CloseChooser();
    }

    public override void Tick()
    {
        if (IsDisposed)
            return;
        ShowHide();
        ShowPlace();
        ShowMap();
        ShowPresence();
    }

    void SyncChanged()
    {
        if (_popOut is not null && IsHandleCreated && !IsDisposed)
            BeginInvoke(ShowPresence);
    }

    void ShowPresence()
    {
        if (_popOut is not { } form)
            return;
        form.Absent = !Browsing && _sync.State == SyncState.Syncing
            && _sync.Last(MapSync.PlayerInfo) is { } report && !MapSync.IsPlace(LinkWatch.Field(report.Fields, "stage_id"));
    }

    public override void RefreshView() => Tick();

    public override void CatalogReady() => ShowMap();

    void ShowPlace()
    {
        var place = _watch.Place(_watch.OpenView());
        var title = _chosen is { } chosen && _maps.Current is { } data && chosen < data.Areas.Count ? _watch.AreaName(data.Areas[chosen]) : place.Name;
        if (_title.Text != title)
        {
            _title.Text = title;
            PerformLayout();
        }
        _title.Open = _chooser.Visible;
        _situation.Show(place.Situation);
    }

    public static IReadOnlyList<(string Name, IReadOnlyList<MapArea> Areas)> Grouped(MapCatalogData data)
    {
        var placed = new HashSet<int>();
        var groups = new List<(string, IReadOnlyList<MapArea>)>();
        foreach (var (name, labels) in Groups)
        {
            var areas = labels.Select(label => data.Areas.FirstOrDefault(a => a.Label == label)).OfType<MapArea>().ToList();
            placed.UnionWith(areas.Select(a => a.Index));
            if (areas.Count > 0)
                groups.Add((name, areas));
        }
        var rest = data.Areas.Where(a => !placed.Contains(a.Index)).ToList();
        if (rest.Count > 0)
            groups.Add(("Other", rest));
        return groups;
    }

    (MapCatalogData Data, FollowedArea? Followed, HashSet<int> Hidden)? Situation()
    {
        if (_maps.Current is not { } data || data.Areas.Count == 0)
            return null;
        var view = _watch.OpenView();
        var followed = _watch.Followed(data, view);
        return (data, followed, LinkWatch.HiddenAreas(data, _watch.Flags(view), followed?.Area, _hide.Checked));
    }

    void ToggleChooser()
    {
        if (_chooser.Visible)
        {
            CloseChooser();
            return;
        }
        if (Situation() is not { } situation)
            return;
        var (data, followed, hidden) = situation;
        _chooser.Show(Choices(data, followed, hidden), _chosen ?? followed?.Area.Index);
        _chooser.Visible = true;
        _chooser.BringToFront();
        _title.Open = true;
        PerformLayout();
        _chooser.Focus();
    }

    IReadOnlyList<(string Name, IReadOnlyList<MapChoice> Choices)> Choices(MapCatalogData data, FollowedArea? followed, HashSet<int> hidden) =>
        Grouped(data).Select(g => (g.Name, (IReadOnlyList<MapChoice>)g.Areas
            .Select(a => new MapChoice(a.Index, _watch.AreaName(a), hidden.Contains(a.Index), a.ListOnly, a.Index == followed?.Area.Index))
            .ToList())).ToList();

    void RefreshChooser()
    {
        if (!_chooser.Visible || Situation() is not { } situation)
            return;
        var (data, followed, hidden) = situation;
        _chooser.Update(Choices(data, followed, hidden), _chosen ?? followed?.Area.Index);
    }

    void CloseChooser()
    {
        _chooser.Visible = false;
        _title.Open = false;
        PerformLayout();
        ShowMap();
    }

    void Choose(int area)
    {
        Pick(area);
        CloseChooser();
    }

    void Step(int by)
    {
        if (Situation() is not { } situation)
            return;
        var (data, followed, _) = situation;
        var order = Grouped(data).SelectMany(g => g.Areas).Select(a => a.Index).ToList();
        var at = order.IndexOf(_chosen ?? followed?.Area.Index ?? order[0]);
        var next = order[Math.Clamp(at < 0 ? 0 : at + by, 0, order.Count - 1)];
        Pick(next);
        if (_chooser.Visible)
            CloseChooser();
    }

    void Pick(int area)
    {
        var followed = Situation()?.Followed?.Area.Index;
        _chosen = area == followed ? null : area;
        _floor = null;
        _floorsFor = null;
        ShowPlace();
        ShowMap();
        PerformLayout();
    }

    void Follow()
    {
        _chosen = null;
        _floor = null;
        _floorsFor = null;
        ShowPlace();
        ShowMap();
        PerformLayout();
        _title.Focus();
    }

    void ShowMap()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            ShowMapCore();
        }
        catch (Exception e)
        {
            _canvas.ShowMessage("The map could not be drawn", e.Message);
        }
        RefreshChooser();
        ShowPopButton();
    }

    void ShowPopButton()
    {
        var popped = PoppedOut;
        var text = popped ? "Pop in" : "Pop out";
        var glyph = popped ? KitGlyph.PopIn : KitGlyph.PopOut;
        var changed = _popOutButton.Text != text;
        _popOutButton.Text = text;
        if (_popOutButton.Glyph != glyph)
            _popOutButton.Glyph = glyph;
        _popOutButton.Visible = popped || _canvas.Art is not null;
        if (changed)
            PerformLayout();
    }

    void ShowMapCore()
    {
        var data = _maps.Current;
        if (data is null)
        {
            _canvas.ShowMessage("Reading the game's maps…");
            _missing.Show(PlaceCompletion.None);
            return;
        }
        var view = _watch.OpenView();
        _watch.TrackLink(view);
        var followed = _watch.Followed(data, view);
        var flags = _watch.Flags(view);
        CatchUp(followed);
        var hidden = LinkWatch.HiddenAreas(data, flags, followed?.Area, _hide.Checked);
        LogVisits(data, view);
        _textures.Preload(data, _watch.LinkAge(view) ?? followed?.Age ?? 0);
        MapArea area;
        int age;
        string? token;
        if (_chosen is { } chosen && chosen < data.Areas.Count)
        {
            area = data.Areas[chosen];
            age = _watch.LinkAge(view) ?? followed?.Age ?? 0;
            if (!area.Ages.ContainsKey(age) && area.Ages.Count > 0)
                age = area.Ages.Keys.Min();
            if (area.IsDungeon && (_floor is null || area.Floor(_floor) is null))
                _floor = StartFloor(area, followed);
            token = area.IsDungeon ? _floor : null;
        }
        else
        {
            if (followed is null)
            {
                ShowFloors(null, null);
                _canvas.ShowMessage(_watch.CurrentStage(view) is null ? "Link's place shows once the game connects" : "No map of this place");
                _missing.Show(PlaceCompletion.None);
                return;
            }
            (area, age, token) = followed.Value;
        }
        ShowFloors(area, token);
        _missing.Show(LinkWatch.Completion(area, flags, hidden));
        if (hidden.Contains(area.Index))
        {
            _canvas.ShowMessage(LinkWatch.Visited(area, flags) is null ? "Shown once the game says where Link has been" : "Not visited yet");
            return;
        }
        if (area.ListOnly)
        {
            _canvas.ShowList($"{_watch.AreaName(area)} — no map", area.Items
                .Select(item => (item.Kind, LinkWatch.State(item, flags), $"{LinkWatch.KindName(item.Kind)}{(item.Landmark ? "" : $" · {LinkWatch.StateText(LinkWatch.State(item, flags))}")}{LinkWatch.RoomText(item)}"))
                .ToList());
            return;
        }
        string? texture;
        if (area.IsDungeon)
        {
            if (token is null)
            {
                _canvas.ShowMessage("The floor shows once the game connects");
                return;
            }
            texture = area.Floor(token)?.Texture;
            if (texture is null)
            {
                _canvas.ShowMessage("No map of this floor");
                return;
            }
        }
        else if (!area.Ages.TryGetValue(age, out texture))
        {
            _canvas.ShowMessage(age == 0 ? "No map for young Link" : "No map for adult Link");
            return;
        }
        var slot = _textures.Texture(area.Folder, texture);
        if (slot.Failed)
        {
            _canvas.ShowMessage("Map art unavailable");
            return;
        }
        if (slot.Art is not { } art)
        {
            _canvas.ShowMessage("Reading the map…");
            return;
        }
        if (_zoomFor != (area.Index, texture))
        {
            _zoomFor = (area.Index, texture);
            _upperHalf = false;
            _canvas.ResetZoom();
        }
        var width = art.Bitmap.Width;
        var height = art.Bitmap.Height;
        var link = _watch.LinkMarker(followed, area, token, view, width, height);
        _canvas.ShowMap(art, _watch.Markers(area, token, flags, width, height, area.IsDungeon ? null : age), link, Half(art.Opaque, link?.Item2));
    }

    RectangleF? Half(Rectangle drawn, double? link)
    {
        if (drawn.Width >= drawn.Height * HalvedBelow)
            return null;
        var middle = drawn.Top + drawn.Height / 2.0;
        var dead = drawn.Height * HalfOverlap / 2;
        if (link < middle - dead)
            _upperHalf = true;
        else if (link > middle + dead)
            _upperHalf = false;
        var height = (float)(drawn.Height * (0.5 + HalfOverlap / 2));
        return new RectangleF(drawn.Left, _upperHalf ? drawn.Top : drawn.Bottom - height, drawn.Width, height);
    }

    void LogVisits(MapCatalogData data, SessionView? view)
    {
        if (_sync.Angel.Current is not { IsOpen: true } session || session.Id == _visitsLogged)
            return;
        var answers = data.VisitFlags.Select(flag => view is { ItemsAnswered: true } && MapSync.IsPlace(view.Stage) && view.BoolFlags.TryGetValue(flag, out var visited) ? visited : (bool?)null).ToList();
        if (answers.Any(a => a is null))
            return;
        _visitsLogged = session.Id;
        var locations = _sync.Progress()?.Lines.FirstOrDefault(l => l.Label == "Locations");
        var porter = locations is null ? "its Porter location list has not been heard yet" : $"its Porter location list has {locations.Set} of {locations.Capacity?.ToString(CultureInfo.InvariantCulture) ?? "?"} bits set";
        var unvisited = data.Areas.Where(a => view!.BoolFlags.GetValueOrDefault(a.VisitFlag) != true).Select(a => a.Label);
        _maps.Log($"Map: the game reports {answers.Count(a => a == true)} of {answers.Count} places visited; {porter}; not visited: {string.Join(", ", unvisited)}");
    }

    void CatchUp(FollowedArea? followed)
    {
        if (followed is not { } link)
        {
            SetCanFollow(false);
            return;
        }
        var at = link.Area.Index;
        var reached = _chosen == at && (_linkArea != at || (link.Area.IsDungeon && _floor is not null && link.Token == _floor));
        _linkArea = at;
        if (reached)
        {
            _chosen = null;
            _floor = null;
            _floorsFor = null;
            ShowPlace();
        }
        SetCanFollow(Browsing && _sync.State == SyncState.Syncing);
    }

    void SetCanFollow(bool can)
    {
        if (_canFollow == can)
            return;
        _canFollow = can;
        PerformLayout();
    }

    string? StartFloor(MapArea area, FollowedArea? followed)
    {
        var start = followed is { } link && link.Area.Index == area.Index ? link.Token
            : _watch.FollowFloor is { } kept && area.Stages.Contains(kept.Stage) ? kept.Token : null;
        return start is not null && area.Floor(start) is not null ? start : area.Floors.FirstOrDefault()?.Token;
    }

    void ShowFloors(MapArea? area, string? selected)
    {
        var visible = area is { IsDungeon: true, Floors.Count: > 0 };
        if (!visible)
            _floorsFor = null;
        else if (_floorsFor != area!.Index)
        {
            _floorsFor = area.Index;
            _floors.Show(area.Floors.Select(f => (f.Token, _names.Floor(f.FloorNum) ?? f.Token)).ToList(), selected);
            PerformLayout();
        }
        _floors.Selected = visible ? selected : null;
        if (_floors.Visible != visible)
        {
            _floors.Visible = visible;
            PerformLayout();
        }
    }

    void FloorChosen(string token)
    {
        if (Situation() is not { } situation)
            return;
        var (_, followed, _) = situation;
        var area = _chosen ?? followed?.Area.Index;
        if (area is null)
            return;
        if (followed is { } link && link.Area.Index == area && link.Token == token)
        {
            Follow();
            return;
        }
        _chosen = area;
        _floor = token;
        ShowPlace();
        ShowMap();
        PerformLayout();
    }

    void PopOut()
    {
        if (_popOut is not null)
        {
            _popOut.Activate();
            return;
        }
        var art = _canvas.Art?.Opaque;
        var aspect = art is { Width: > 0, Height: > 0 } opaque ? opaque.Width / (double)opaque.Height : 4 / 3.0;
        _frame.Controls.Remove(_canvas);
        _popOut = new MapPopOut(_canvas, _config, _saveConfig, aspect);
        _popOut.PopInRequested += PopIn;
        PerformLayout();
        ShowPresence();
        _popOut.Show();
        ShowPopButton();
    }

    public void PopIn() => PopIn(true);

    void PopIn(bool show)
    {
        if (_popOut is not { } form)
            return;
        _popOut = null;
        form.Release();
        _canvas.Dock = DockStyle.Fill;
        _frame.Controls.Add(_canvas);
        form.CloseQuietly();
        if (!show)
            return;
        ShowPopButton();
        PerformLayout();
        ShowMap();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sync.Changed -= SyncChanged;
            PopIn(false);
            _textures.Dispose();
        }
        base.Dispose(disposing);
    }
}

public sealed class MapTitle : JournalView
{
    const int Chevron = 10;
    const int ChevronGap = 10;
    const int Pad = 4;

    bool _hover;
    bool _open;
    int _wheel;

    public event Action<int>? Stepped;

    public MapTitle()
    {
        SetStyle(ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.ButtonDropDown;
    }

    Font TitleFont => Kit.Bold(Kit.BodySize * 1.6f, this);

    public int PreferredHeight => TitleFont.Height;

    public int PreferredWidth => Kit.MeasureText(Text, TitleFont, Size.Empty, Line).Width + S(ChevronGap) + S(Chevron) + S(Pad) * 2;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Open
    {
        get => _open;
        set
        {
            if (_open == value)
                return;
            _open = value;
            Invalidate();
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var colour = _hover || _open || Focused ? Kit.Gold : Kit.Text;
        var font = TitleFont;
        var chevron = S(Chevron);
        var textWidth = Math.Max(0, Width - S(ChevronGap) - chevron - S(Pad));
        Draw(g, Text, font, new Rectangle(0, 0, textWidth, Height), colour, TextFormatFlags.VerticalCenter);
        var shown = Math.Min(textWidth, Kit.MeasureText(Text, font, Size.Empty, Line).Width);
        var x = shown + S(ChevronGap);
        var y = Height / 2f;
        var half = chevron / 2f;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(colour, Math.Max(1.5f, S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var tip = _open ? y - half * 0.5f : y + half * 0.5f;
        var back = _open ? y + half * 0.5f : y - half * 0.5f;
        g.DrawLines(pen, new[] { new PointF(x, back), new PointF(x + half, tip), new PointF(x + chevron, back) });
        g.Restore(state);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _wheel += e.Delta;
        while (Math.Abs(_wheel) >= SystemInformation.MouseWheelScrollDelta)
        {
            var step = _wheel > 0 ? -1 : 1;
            _wheel += step * SystemInformation.MouseWheelScrollDelta;
            Stepped?.Invoke(step);
        }
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Up:
                Stepped?.Invoke(-1);
                break;
            case Keys.Down:
                Stepped?.Invoke(1);
                break;
            case Keys.Enter or Keys.Space:
                OnClick(EventArgs.Empty);
                break;
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        _wheel = 0;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}

public sealed record MapChoice(int Area, string Name, bool Hidden, bool ListOnly, bool Link);

public sealed class MapLine : JournalView
{
    string _situation = "";

    public MapLine() => BackColor = Kit.Body;

    public int PreferredHeight => Kit.Regular(Kit.BodySize, this).Height + S(4);

    public void Show(string situation)
    {
        if (situation == _situation)
            return;
        _situation = situation;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var font = Kit.Regular(Kit.BodySize, this);
        var width = Kit.MeasureText(_situation, font, Size.Empty, Line).Width;
        Draw(g, _situation, font, new Rectangle(0, 0, Math.Min(width + 1, Width), Height), Kit.Muted, TextFormatFlags.VerticalCenter);
    }
}

public sealed class MissingLine : JournalView
{
    const int Icon = 22;

    PlaceCompletion _completion = PlaceCompletion.None;

    public MissingLine()
    {
        BackColor = Kit.Body;
    }

    public int PreferredHeight => Math.Max(Kit.Bold(Kit.BodySize, this).Height, S(Icon)) + S(6);

    public void Show(PlaceCompletion completion)
    {
        if (completion.Text == _completion.Text && completion.Unknown == _completion.Unknown
            && completion.MissedByKind.OrderBy(k => k.Key).SequenceEqual(_completion.MissedByKind.OrderBy(k => k.Key)))
            return;
        _completion = completion;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (!_completion.Applies)
            return;
        var bold = Kit.Bold(Kit.BodySize, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var x = 0;
        void Text(string text, Font font, Color colour)
        {
            var width = Kit.MeasureText(text, font, Size.Empty, Line).Width;
            Draw(g, text, font, new Rectangle(x, 0, Math.Max(0, Math.Min(width + 1, Width - x)), Height), colour, TextFormatFlags.VerticalCenter);
            x += width;
        }
        Text(_completion.Text, bold, Kit.Text);
        var missed = _completion.MissedByKind.Where(k => k.Value > 0).OrderBy(k => Array.IndexOf(LinkWatch.Counted, k.Key)).ToList();
        if (missed.Count > 0)
        {
            x += S(18);
            Text("Missing:", body, Kit.Muted);
            var icon = S(Icon);
            foreach (var (kind, count) in missed)
            {
                x += S(10);
                Text(count.ToString(CultureInfo.CurrentCulture), bold, Kit.Text);
                x += S(3);
                if (x + icon > Width)
                    break;
                g.DrawImage(MapCanvas.KindIcon(kind, icon), new Rectangle(x, (Height - icon) / 2, icon, icon));
                x += icon;
            }
        }
        if (_completion.Unknown > 0 && x < Width)
        {
            x += S(10);
            Text($"· {_completion.Unknown} not known", body, Kit.Faint);
        }
    }
}
