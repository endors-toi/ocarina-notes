using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public enum MapMark { None, Area, Spot }

public sealed record StoneLine(string Stone, bool? Played, bool? Gone);

public sealed class GossipView : JournalPageView
{
    const int Gap = 18;
    const int HeroShare = 50;
    const int OfferShare = 40;

    readonly MapSync _sync;
    readonly GossipQuests _quests;
    readonly DocumentStore _store;
    readonly MapCatalog _maps;
    readonly LinkWatch _watch;
    readonly Logger _log;
    readonly KitCard _activeCard;
    readonly KitInfo _info;
    readonly KitCard _allCard;
    readonly KitCheckBox _hide;
    readonly KitButton _setActive;
    readonly KitButton _clear;
    readonly QuestStats _stats;
    readonly QuestFilters _filters;
    readonly QuestListView _list;
    readonly ActiveQuestView _active;
    readonly HashSet<string> _unanswered = new(StringComparer.Ordinal);
    HashSet<int>? _baseline;
    object? _shown;
    long? _balance;
    int? _suggested;
    bool _toldAnswered;

    public GossipView(MapSync sync, GossipQuests quests, DocumentStore store, MapCatalog maps, StudioArt studio, PhotoCache cache, LinkWatch watch, Config config, Logger log)
    {
        _sync = sync;
        _quests = quests;
        _store = store;
        _maps = maps;
        _watch = watch;
        _log = log;
        _list = new QuestListView(studio, Pick) { Dock = DockStyle.Fill };
        _stats = new QuestStats();
        _hide = new KitCheckBox { AutoSize = true, Text = "Hide completed", BackColor = Kit.Body };
        _hide.CheckedChanged += (_, _) => _list.HideCompleted = _hide.Checked;
        _filters = new QuestFilters();
        var box = new TextBox { PlaceholderText = "Search quests" };
        var search = new KitField(box);
        void Narrow() => _list.Narrow(_filters.Filter, box.Text.Trim());
        _filters.Changed += Narrow;
        box.TextChanged += (_, _) => Narrow();
        var statsRow = new Panel { Dock = DockStyle.Top, BackColor = Kit.Body };
        statsRow.Controls.Add(_stats);
        statsRow.Controls.Add(_filters);
        var findRow = new Panel { Dock = DockStyle.Top, BackColor = Kit.Body };
        findRow.Controls.Add(search);
        findRow.Controls.Add(_hide);
        void FitStats()
        {
            var width = statsRow.Width;
            var stats = _stats.Wanted;
            var line = Math.Max(_stats.PreferredHeight, _filters.PillHeight);
            var beside = stats + S(24) + _filters.Wanted <= width;
            var height = beside ? line + S(8) : _stats.PreferredHeight + S(6) + _filters.PillHeight + S(8);
            if (statsRow.Height != height)
                statsRow.Height = height;
            _stats.Bounds = new Rectangle(0, beside ? (line - _stats.PreferredHeight) / 2 : 0, Math.Min(width, stats), _stats.PreferredHeight);
            var pills = Math.Min(width, _filters.Wanted);
            _filters.Bounds = new Rectangle(width - pills, beside ? (line - _filters.PillHeight) / 2 : _stats.PreferredHeight + S(6), pills, _filters.PillHeight);
        }
        void FitFind()
        {
            var width = findRow.Width;
            var hide = _hide.GetPreferredSize(Size.Empty);
            var line = Math.Max(search.Height, hide.Height);
            var height = line + S(QuestFilters.RowGap) + S(4);
            if (findRow.Height != height)
                findRow.Height = height;
            _hide.Bounds = new Rectangle(Math.Max(0, width - hide.Width), (line - hide.Height) / 2, hide.Width, hide.Height);
            var searchWidth = Math.Max(0, Math.Min(S(QuestFilters.SearchWidth), _hide.Left - S(16)));
            search.Bounds = new Rectangle(Math.Max(0, _hide.Left - S(16) - searchWidth), (line - search.Height) / 2, searchWidth, search.Height);
        }
        statsRow.Layout += (_, _) => FitStats();
        findRow.Layout += (_, _) => FitFind();
        var allBody = new Panel { BackColor = Kit.Body };
        allBody.Controls.Add(_list);
        allBody.Controls.Add(findRow);
        allBody.Controls.Add(statsRow);
        _active = new ActiveQuestView(studio, maps, watch, cache, store, config, Buy);
        _activeCard = new KitCard("Active Quest", _active);
        _info = new KitInfo("Quests count when completed while Ocarina Notes runs.");
        _activeCard.HeadingInfo(_info);
        _clear = _activeCard.HeaderAction("Clear", Clear);
        _clear.Glyph = KitGlyph.Close;
        _clear.Visible = false;
        _setActive = _activeCard.HeaderAction("Set as Active", () =>
        {
            if (_suggested is { } number)
                Pick(number);
        });
        _setActive.Visible = false;
        _allCard = new KitCard("All Quests", allBody);
        Controls.Add(_activeCard);
        Controls.Add(_allCard);
        Kit.Follow(this, () =>
        {
            statsRow.PerformLayout();
            findRow.PerformLayout();
            PerformLayout();
            Invalidate(true);
        });
        ReadWallet();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var gap = S(Gap);
        var most = Math.Max(0, (Height - gap) * (_quests.State().Active is null ? OfferShare : HeroShare) / 100);
        var inner = Math.Max(1, Width - _activeCard.Padding.Horizontal);
        var hero = Math.Min(most, _activeCard.Chrome + _active.Wanted(inner));
        _activeCard.Bounds = new Rectangle(0, 0, Width, hero);
        var top = hero + gap;
        var lower = Math.Max(0, Height - top);
        _allCard.Bounds = new Rectangle(0, top, Width, lower);
    }

    public override void Entering()
    {
        _baseline = null;
        Tick();
    }

    public override void Leaving() => _info.Close();

    public override void ArtChanged()
    {
        _list.Invalidate();
        _active.ArtChanged();
    }

    public override void CatalogReady() => _active.CatalogReady();

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries)
    {
        ReadWallet();
        _shown = null;
        Tick();
    }

    void ReadWallet()
    {
        try
        {
            _balance = Wallet.Read(_store)?.Balance;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            _balance = null;
        }
    }

    void Pick(int number)
    {
        _quests.Pick(number);
        _shown = null;
        Tick();
    }

    void Clear()
    {
        _quests.Pick(null);
        _shown = null;
        Tick();
    }

    bool Buy(int number)
    {
        var bought = _quests.BuyHint(number);
        ReadWallet();
        _shown = null;
        Tick();
        return bought;
    }

    public override void Tick()
    {
        if (IsDisposed)
            return;
        try
        {
            var view = _watch.OpenView();
            var flags = _watch.Flags(view);
            var state = _quests.State();
            var placed = _sync.LastPlaced();
            var stage = LinkWatch.Field(placed?.Fields ?? new(), "stage_id");
            var version = (_quests.Version, flags?.Kept, flags is null ? 0 : flags.Bools.Count, flags?.Bools.Count(b => b.Value), _balance, stage, _watch.LinkAge(view), _maps.Current);
            if (Equals(version, _shown))
                return;
            _shown = version;
            var stones = Stones(flags);
            var gone = stones.Where(s => s.Gone == true).Select(s => s.Stone).ToHashSet(StringComparer.Ordinal);
            var position = placed is null ? null : LinkWatch.PositionOf(placed.Fields, "player_pos");
            var suggestion = _quests.Offer(gone, stage, position);
            _suggested = suggestion;
            var near = suggestion is { } offered && GossipQuests.Quest(offered) is { } quest && MapSync.IsPlace(stage) && quest.Spots.Any(s => s.Stage == stage);
            _list.Show(state, gone, suggestion, near, Visited(flags, stage));
            var visible = _list.VisibleCounts();
            _stats.Show(visible.Points, visible.TotalPoints, visible.Completed, visible.Total);
            var idle = state.Active is null;
            _activeCard.Heading = !idle ? "Active Quest"
                : state.Done.Count == GossipTable.Quests.Length || suggestion is null ? "No Active Quest"
                : "Suggested quest";
            _setActive.Visible = idle && suggestion is not null;
            _clear.Visible = !idle;
            _active.Show(state, gone, _balance, _watch.LinkAge(view), suggestion);
            if (_baseline is not null && state.Active is { } active && state.Done.ContainsKey(active) && !_baseline.Contains(active))
                _active.Sweep(active);
            _baseline = state.Done.Keys.ToHashSet();
            PerformLayout();
        }
        catch (Exception e)
        {
            _log.Write($"Gossip Quests: could not show the quests: {e.GetType().Name}: {e.Message}");
        }
    }

    List<StoneLine> Stones(ItemFlags? flags)
    {
        var lines = new List<StoneLine>();
        foreach (var stone in GossipQuests.Stones)
        {
            bool? played = flags is not null && flags.Bools.TryGetValue(Murmur3.Hash(GossipQuests.BlewPrefix + stone), out var p) ? p : null;
            bool? gone = flags is not null && flags.Bools.TryGetValue(Murmur3.Hash(GossipQuests.GonePrefix + stone), out var g) ? g : null;
            lines.Add(new StoneLine(stone, played, gone));
        }
        if (flags is { Kept: null } && !_toldAnswered && lines.Any(l => l.Played is not null))
        {
            _toldAnswered = true;
            foreach (var line in lines)
            {
                if (line.Played is null && _unanswered.Add(GossipQuests.BlewPrefix + line.Stone))
                    _log.Write($"Gossip Quests: the game did not answer {GossipQuests.BlewPrefix}{line.Stone}; it is left out");
                if (line.Gone is null && _unanswered.Add(GossipQuests.GonePrefix + line.Stone))
                    _log.Write($"Gossip Quests: the game did not answer {GossipQuests.GonePrefix}{line.Stone}; it is left out");
            }
            _log.Write($"Gossip Quests: the game answers {lines.Count(l => l.Played is not null)} of {lines.Count} stones' played-to flags; {lines.Count(l => l.Played == true)} played to, {lines.Count(l => l.Gone == true)} gone");
        }
        return lines;
    }

    HashSet<int> Visited(ItemFlags? flags, string? stage)
    {
        var visited = new HashSet<int>();
        if (_maps.Current is not { } maps)
            return visited;
        var areas = flags is null
            ? new HashSet<int>()
            : maps.Areas.Where(a => LinkWatch.Visited(a, flags) == true).Select(a => a.Index).ToHashSet();
        if (maps.AreaOf(stage) is { } here)
            areas.Add(here.Area.Index);
        if (areas.Count == 0)
            return visited;
        foreach (var quest in GossipTable.Quests)
            if (quest.Spots.Any(s => maps.AreaAt(s.Stage, s.X, s.Z) is { } at && areas.Contains(at.Area.Index))
                || maps.Areas.Any(a => a.Label == quest.Area && areas.Contains(a.Index)))
                visited.Add(quest.Number);
        return visited;
    }

}

public sealed class QuestStats : Control
{
    const float Numeral = 20f;
    int _points = -1;
    int _totalPoints = -1;
    int _completed = -1;
    int _total = -1;

    public QuestStats()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        Kit.Follow(this, Invalidate);
    }

    int S(int value) => LogicalToDeviceUnits(value);

    public int PreferredHeight => Kit.Number(Numeral, this).Height;

    public int Wanted
    {
        get
        {
            var (points, completed) = Labels();
            return Figure(null, Math.Max(0, _completed), completed, Figure(null, Math.Max(0, _points), points, 0) + S(24)) + S(2);
        }
    }

    (string Points, string Completed) Labels() =>
        ($"of {Math.Max(0, _totalPoints).ToString("#,0", CultureInfo.CurrentCulture)} points", $"of {Math.Max(0, _total).ToString("#,0", CultureInfo.CurrentCulture)} completed");

    public void Show(int points, int totalPoints, int completed, int total)
    {
        if (points == _points && totalPoints == _totalPoints && completed == _completed && total == _total)
            return;
        _points = points;
        _totalPoints = totalPoints;
        _completed = completed;
        _total = total;
        Parent?.PerformLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var (points, completed) = Labels();
        var x = Figure(g, Math.Max(0, _points), points, 0);
        Figure(g, Math.Max(0, _completed), completed, x + S(24));
    }

    int Figure(Graphics? g, int value, string label, int x)
    {
        var numeral = Kit.Number(Numeral, this);
        var body = Kit.Regular(Kit.BodySize, this);
        const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        var text = value.ToString("#,0", CultureInfo.CurrentCulture);
        var width = Kit.MeasureText(text, numeral, Size.Empty, line).Width;
        var labelWidth = Kit.MeasureText(label, body, Size.Empty, line).Width;
        if (g is null)
            return x + width + S(8) + labelWidth;
        Kit.DrawText(g, text, numeral, new Rectangle(x, 0, width + S(2), numeral.Height), Kit.Rim, line);
        Kit.DrawText(g, label, body, new Rectangle(x + width + S(8), numeral.Height - body.Height - S(4), Math.Max(0, Math.Min(labelWidth + S(2), Width - x - width - S(8))), body.Height), Kit.Muted, line);
        return x + width + S(8) + labelWidth;
    }
}

public sealed class QuestFilters : Control
{
    public const int SearchWidth = 200;
    public const int RowGap = 8;
    static readonly (string? Filter, string Text)[] Kinds =
    {
        (null, "All"), (QuestListView.Landmark, "Landmark"), ("Shoot", "Shoot"), ("Hit", "Hit"), ("Fire", "Fire"), ("Bomb", "Bomb"), ("Hammer", "Hammer")
    };

    readonly Rectangle[] _bounds = new Rectangle[Kinds.Length];
    readonly KitStrip _strip;

    public event Action? Changed;

    public QuestFilters()
    {
        _strip = new KitStrip(this, point => Array.FindIndex(_bounds, b => b.Contains(point)), Pick);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate();
        });
    }

    public string? Filter { get; private set; }

    int S(int value) => LogicalToDeviceUnits(value);

    Font PillFont => Kit.Bold(Kit.BodySize * 0.85f, this);

    public int PillHeight => PillFont.Height + S(8);

    public int Wanted => Widths().Sum() + S(6) * (Kinds.Length - 1);

    int[] Widths()
    {
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        return Kinds.Select(k => Kit.MeasureText(k.Text, PillFont, Size.Empty, flags).Width + S(16) + PillHeight / 2).ToArray();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var widths = Widths();
        var x = Width;
        for (var i = Kinds.Length - 1; i >= 0; i--)
        {
            x -= widths[i];
            _bounds[i] = new Rectangle(x, 0, widths[i], PillHeight);
            x -= S(6);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        for (var i = 0; i < Kinds.Length; i++)
        {
            var selected = Kinds[i].Filter == Filter;
            KitStrip.Tab(g, _bounds[i], Kinds[i].Text, PillFont, selected, !selected && _strip.Hover == i);
        }
    }

    void Pick(int hit)
    {
        if (Kinds[hit].Filter == Filter)
            return;
        Filter = Kinds[hit].Filter;
        Invalidate();
        Changed?.Invoke();
    }
}
