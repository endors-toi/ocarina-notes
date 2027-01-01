using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public enum WorldSection
{
    Heroes,
    Hall
}

public enum HeroGroup
{
    Story,
    Places,
    Route
}

public sealed record MilestoneRow(Milestone Milestone, double Share, bool Have, int? Typical);

public sealed record CountRow(string Label, double? Total, double? You, double? Average);

public sealed record HeroesPageModel(int? Percent, WorldCohort? Cohort, string? Twin, IReadOnlyList<MilestoneRow> Rows, IReadOnlyList<CountRow> Collectibles, IReadOnlyList<CountRow> Habits, IReadOnlyList<HeroFact> Facts, bool Widen, int Distance, HeroGroup Group, bool Veiled,
    RunMark Mark = RunMark.None, string? MarkLine = null);

public sealed record PlayedBins(IReadOnlyList<(string Label, long Count)> Bins, int You, int Peak);

public sealed record BoardRow(string Row, string Name, string Group, WorldBoard? Board, long? You, bool Witnessed, Bitmap? Card);

public sealed record WorldGateText(string Badge, string Title, string Body, string? Action, Action? Act)
{
    public IReadOnlyList<string> Items { get; init; } = Array.Empty<string>();

    public string? After { get; init; }
}

public sealed class WorldView : JournalPageView
{
    const int Gap = 18;
    const int StandingHeight = 300;
    const int GateWidth = 720;
    const int GateHeight = 330;
    const string Bosses = "Bosses";
    const string Foes = "Foes";
    const string Rush = "Boss rush";
    public const string Title = "Heroes of Time";
    static readonly string[] CountLists = { "Treasure chests opened", "Pieces of Heart found", "Gold Skulltulas defeated", "Dungeon rooms explored", "Kinds of enemies defeated" };
    static readonly string[] CountTotals = { "defeat_total", "death_times", "rupee_total", "pots_broken_total", "roll_count_total", "sword_swing_count_total" };
    public const string HeroesInfo = "Heroes of Time are the playthroughs shared from around your percent, anonymous and never ranked. Published nightly at 06:17 UTC.";
    public const string HallInfo = "Published nightly at 06:17 UTC from shared playthroughs. Leaderboards rank witnessed records.";

    readonly WorldService _world;
    readonly MessageNames _names;
    readonly MapSync _sync;
    readonly StudioArt _studio;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly Action<JournalPage> _navigate;
    readonly Logger _log;
    readonly WorldBar _bar;
    readonly bool _own;
    readonly WorldSection _section;
    readonly KitLabel _infoLine;
    readonly WorldAlert _problem;
    readonly WorldGate _gate;
    readonly KitCard _gateCard;
    readonly HeroesPage _page;
    readonly HeroCurve _curve;
    readonly BoardTilesView _tiles;
    readonly KitCard _tilesCard;
    readonly StandingView _standing;
    readonly KitCard _standingCard;
    readonly BoardTilesView _rush;
    readonly KitCard _rushCard;
    readonly KitPan _pan;
    WorldPublished? _published;
    string _root = DataDir.WorldPublished;
#if DEBUG
    Form? _shapes;
#endif
    IReadOnlyList<Milestone>? _milestones;
    long _stamp = -1;
    bool _loading;
    bool _gated = true;
    string _signature = "";
    HeroGroup _group = HeroGroup.Story;
    string? _selected;
    int _heroTab;
    bool _constellation;

    public WorldView(WorldSection section, WorldBar? bar, WorldService world, MessageNames names, MapSync sync, StudioArt studio, Config config, Action saveConfig, Action<JournalPage> navigate, Logger log)
    {
        _section = section;
        _pan = new KitPan(this);
        _own = bar is null;
        _world = world;
        _names = names;
        _sync = sync;
        _studio = studio;
        _config = config;
        _saveConfig = saveConfig;
        _navigate = navigate;
        _log = log;
        _bar = bar ?? new WorldBar(new[] { "Constellation", "Stats" }, HeroesInfo, true);
        _infoLine = new KitLabel { Text = _bar.Info.Line, TextAlign = ContentAlignment.MiddleRight, ForeColor = Kit.Faint, BackColor = Kit.Body, AutoSize = false, Visible = false };
        if (_own)
        {
            _bar.Info.Toggled += () =>
            {
                _infoLine.Visible = _bar.Info.Open;
                PerformLayout();
            };
            _bar.SectionChosen += ChooseTab;
        }
        _curve = new HeroCurve { Visible = false, Intro = !config.HeroesIntroSeen };
        _curve.IntroPlayed += () =>
        {
            _config.HeroesIntroSeen = true;
            _saveConfig();
        };
        _problem = new WorldAlert { Visible = false };
        _gate = new WorldGate();
        _gateCard = new KitCard(Title, _gate);
        _page = new HeroesPage();
        _page.WidenChosen += widen =>
        {
            if (_config.WorldWiden == widen)
                return;
            _config.WorldWiden = widen;
            _saveConfig();
            Reload(true);
        };
        _page.GroupChosen += group =>
        {
            _group = group;
            Reload(true);
        };
        _tiles = new BoardTilesView();
        _rush = new BoardTilesView();
        _tiles.Chosen += Open;
        _rush.Chosen += Open;
        _tilesCard = new KitCard("Rematch boards", _tiles);
        _standing = new StandingView();
        _standingCard = new KitCard("Your standing", _standing);
        _rushCard = new KitCard("Boss rush", _rush);
        if (_own)
            Controls.Add(_infoLine);
        Controls.Add(_problem);
        Controls.Add(_gateCard);
        Controls.Add(_page);
        Controls.Add(_curve);
        Controls.Add(_tilesCard);
        Controls.Add(_standingCard);
        Controls.Add(_rushCard);
        if (_own)
            Controls.Add(_bar);
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate(true);
        });
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var gap = S(Gap);
        var below = 0;
        if (_own)
        {
            _bar.Bounds = new Rectangle(0, 0, Width, _bar.Height);
            below = _bar.Bottom;
        }
        if (_own && _infoLine.Visible)
        {
            _infoLine.Font = _bar.Info.LineFont;
            _infoLine.Bounds = new Rectangle(0, below + S(4), Width, _infoLine.Font.Height + S(4));
            below = _infoLine.Bottom;
        }
        if (_problem.Visible)
        {
            _problem.Bounds = new Rectangle(0, below + S(10), Width, _problem.Fit(Width));
            below = _problem.Bottom;
        }
        var top = below > 0 ? below + gap : 0;
        var height2 = Math.Max(0, Height - top);
        if (_gated)
        {
            var w = Math.Min(Width, S(GateWidth));
            _gateCard.Bounds = new Rectangle((Width - w) / 2, top, w, Math.Min(height2, S(GateHeight)));
            return;
        }
        if (_section == WorldSection.Heroes)
        {
            var body = new Rectangle(0, top, Width, height2);
            if (!_pan.Lay(body))
            {
                _page.Bounds = body;
                _curve.Bounds = body;
            }
        }
        else
        {
            var side = Math.Clamp((Width - gap) * HallView.SideShare / 100, S(HallView.SideLeast), S(HallView.SideMost));
            var left = Math.Max(0, Width - side - gap);
            var standing = Math.Min(S(StandingHeight), Math.Max(0, (height2 - gap) / 2));
            _tilesCard.Bounds = new Rectangle(0, top, left, height2);
            _standingCard.Bounds = new Rectangle(left + gap, top, side, standing);
            _rushCard.Bounds = new Rectangle(left + gap, top + standing + gap, side, Math.Max(0, height2 - standing - gap));
        }
    }

    void ChooseTab(int tab)
    {
        var from = _heroTab;
        var leaving = _pan.Coming ?? (_curve.Visible ? _curve : _page.Visible ? (Control)_page : null);
        _heroTab = tab;
        _bar.Select(tab);
        Arrange();
        var coming = _heroTab == 0 && _curve.Visible ? _curve : _page.Visible ? (Control)_page : null;
        if (leaving is not null && coming is not null && leaving != coming)
            _pan.Go(leaving, coming, tab > from);
        PerformLayout();
    }

    void Open(string? row)
    {
        _selected = row;
        Reload(true);
    }

    public override void Entering() => Reload(true);

    public override void Leaving()
    {
        if (_own)
            _bar.Info.Close();
    }

    public override void RefreshView() => Reload();

#if DEBUG
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!_own || _section != WorldSection.Heroes)
            return;
        if (!Visible)
        {
            _shapes?.Hide();
            return;
        }
        if (FindForm() is not { } owner)
            return;
        if (_shapes is null)
        {
            if (typeof(WorldView).Assembly.GetType("OcarinaNotes.ShapesPanel") is not { } type || Activator.CreateInstance(type) is not Form panel)
                return;
            type.GetEvent("Chosen")?.AddEventHandler(panel, new Action<string?, bool>((root, replay) =>
            {
                _root = root ?? DataDir.WorldPublished;
                if (replay)
                    _curve.Intro = true;
                _stamp = -1;
                _published = null;
                Reload(true);
            }));
            _shapes = panel;
        }
        _shapes.Location = new Point(owner.Right, owner.Top);
        if (!_shapes.Visible)
            _shapes.Show(owner);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _shapes?.Dispose();
        base.Dispose(disposing);
    }
#endif

    public override void ArtChanged() => Reload(true);

    async void TurnOn()
    {
        if (_config.GlobalPlayData || !_world.Status().CanTurnOn)
            return;
        _config.GlobalPlayData = true;
        _saveConfig();
        Reload(true);
        await _world.TurnOnAsync();
        Reload(true);
    }

    long FilesStamp()
    {
        var files = new List<string> { WorldPublished.IndexPath(_root), Path.Combine(_root, "v1", "milestones.json"), WorldPublished.ProfilesPath(_root) };
        if (!File.Exists(files[0]))
            return 0;
        return files.Where(File.Exists).Select(f => File.GetLastWriteTimeUtc(f).Ticks).Aggregate(17L, (a, t) => unchecked(a * 31 + t));
    }

    void Load(long stamp)
    {
        _loading = true;
        var root = _root;
        Task.Run(() => WorldPublished.Read(root)).ContinueWith(done =>
        {
            _loading = false;
            if (IsDisposed)
                return;
            _stamp = stamp;
            if (done.IsCompletedSuccessfully)
                _published = done.Result;
            else
            {
                _published = null;
                _log.Write($"World: the published files could not be read: {done.Exception?.GetBaseException().Message}");
            }
            Reload(true);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Reload(bool force = false)
    {
        if (IsDisposed)
            return;
        var status = _world.Status();
        var run = _world.Run;
        var stamp = FilesStamp();
        if (stamp != _stamp && !_loading)
        {
            if (stamp == 0)
            {
                _stamp = 0;
                _published = null;
            }
            else
                Load(stamp);
        }
        var records = _sync.Game.Records();
        var signature = string.Join("|", status.On, status.Withdrawing, status.ShareAgainAt?.Ticks, status.LastFetch?.Ticks, status.Problem, _stamp, _loading, _published is null,
            GameProgress.Version(_sync), _sync.Game.Totals?.Saved.Ticks, _sync.Game.Slot?.Hash, records?.Time.Ticks, records?.Values.Count, _config.WorldWiden, _config.WorldDistance, _config.NoSpoilers, _config.SpoilerHall,
            _section, _group, _selected, run?.Told());
        if (!force && signature == _signature)
            return;
        _signature = signature;
        Show(status, records);
    }

    WorldGateText? Gate(WorldStatus status)
    {
        if (status.Withdrawing)
            return new WorldGateText("Sharing off", "Deleting everything this install sent.",
                "Contributions older than 90 days remain only inside the anonymous Heroes of Time totals. Your own data on this computer stays. Heroes of Time and the Leaderboards open again once you share again.", null, null);
        if (!status.On && status.ShareAgainAt is not null)
            return new WorldGateText("Sharing paused", "Everything this install sent has been deleted.",
                $"Contributions older than 90 days remain only inside the anonymous Heroes of Time totals. Your own data on this computer stays. {SettingsView.WorldLine(status)}.", null, null);
        if (!status.On)
            return new WorldGateText("Sharing is off", "See what other players at your point in the adventure had done, and in what order.",
                "Heroes of Time sets your adventure beside the anonymous heroes at your game completion, and the Leaderboards place your Hall of Fallen Foes times. Ocarina Notes sends your progress and Hall records to its own service once a day. Nothing goes to Nintendo.",
                "Share my play data", TurnOn);
        if (_published is null && !_loading)
            return new WorldGateText("Sharing is on", "Waiting for the first nightly publish.",
                "Ocarina Notes sends your play at 00:00 UTC, its service publishes at 06:17 UTC, and the companion fetches it once a day. Heroes of Time and the Leaderboards show here once it has.",
                null, null);
        return null;
    }

    void Show(WorldStatus status, KeptRecords? records)
    {
        var gate = Gate(status);
        _gated = gate is not null || _published is null;
        var published = _published;
        if (_own || Visible)
            _bar.Show(Summary(published), true);
        _problem.Text = !_gated && status.Problem is { Length: > 0 } text
            ? $"The last check had a problem: {text}. The figures shown are from {Stamp(published?.Index.Published) ?? "the last fetch"}."
            : "";
        _problem.Visible = _problem.Text.Length > 0;
        _gateCard.Visible = _gated;
        _tilesCard.Visible = !_gated && _section == WorldSection.Hall;
        _standingCard.Visible = _tilesCard.Visible;
        _rushCard.Visible = _tilesCard.Visible;
        if (gate is not null)
        {
            _gateCard.Heading = Title;
            _gate.Show(gate);
        }
        else if (published is null)
        {
            _gate.Show(new WorldGateText("Sharing is on", "Reading the published files…", "The fetched files are being read.", null, null));
        }
        else if (_section == WorldSection.Heroes)
            ShowHeroes(published);
        else
            ShowHall(published, records);
        Arrange();
        PerformLayout();
    }

    void Arrange()
    {
        if (_section != WorldSection.Heroes)
        {
            _page.Visible = false;
            _curve.Visible = false;
            return;
        }
        var constellation = !_gated && _constellation;
        _bar.ShowTabs(constellation);
        if (!constellation)
            _pan.Stop();
        _curve.Visible = constellation && _heroTab == 0;
        _page.Visible = !_gated && !_curve.Visible;
        _pan.Hold();
    }

    static string? Stamp(DateTime? utc) => utc is { } at ? When.Long(at.ToLocalTime()) : null;

    static IReadOnlyList<string> Summary(WorldPublished? published) =>
        Stamp(published?.Index.Published) is { } stamp ? new[] { $"Published {stamp}" } : Array.Empty<string>();

    static (RunMark Mark, string? Line) MarkOf(RunInfo? run) => run switch
    {
        { Kind: RunKind.Seeded } => (RunMark.Seeded, "Your run is seeded. The heroes here played the unshuffled game, so expect to stand apart."),
        { Kind: RunKind.Modded, Why: RunReason.ModNotAllowed, Mods.Count: > 0 } modded => (RunMark.Modded,
            $"Your run is played with mods that change the game ({string.Join(", ", modded.Mods)}). The heroes here played it unmodded, so expect to stand apart."),
        { Kind: RunKind.Modded, Why: RunReason.CheatsOn } => (RunMark.Modded, "Your run was played with the port's cheats on. The heroes here played without them, so expect to stand apart."),
        { Kind: RunKind.Modded } => (RunMark.Modded, "Your run carries changes no installed mod explains. The heroes here played the game unchanged, so expect to stand apart."),
        _ => (RunMark.None, null)
    };

    void ShowHeroes(WorldPublished published)
    {
        var run = _world.Run;
        var (mark, markLine) = MarkOf(run);
        var lists = GameProgress.Lists(_sync);
        var reading = lists is null ? null : GameProgress.Of(lists.Time, lists.List);
        var percent = reading is { } r && r.Categories.Any(c => c.Done > 0) ? r.Percent : (int?)null;
        var cohort = percent is { } p ? published.Cohort(p, _config.WorldWiden, Math.Clamp(_config.WorldDistance, 1, 50)) : null;
        _milestones ??= Milestones.All(_names);
        if (_milestones.Count == 0)
            _milestones = null;
        var rows = new List<MilestoneRow>();
        if (cohort is { Bucket.N: > 0 } c)
        {
            foreach (var m in _milestones ?? Array.Empty<Milestone>())
            {
                var have = lists?.List(m.List) is { } bytes && GameProgress.Bit(bytes, m.Bit);
                rows.Add(new MilestoneRow(m, c.Bucket.Share(m.List, m.Bit), have, published.TypicalPercent(m.List, m.Bit)));
            }
        }
        IEnumerable<MilestoneRow> chosen = _group switch
        {
            HeroGroup.Story => rows.Where(x => x.Milestone.Kind is MilestoneKind.Story or MilestoneKind.Song && (x.Share > 0 || x.Have)).OrderByDescending(x => x.Share).ThenBy(x => x.Milestone.Name, StringComparer.CurrentCulture),
            HeroGroup.Places => rows.Where(x => x.Milestone.Kind == MilestoneKind.Place && (x.Share > 0 || x.Have)).OrderByDescending(x => x.Share).ThenBy(x => x.Milestone.Name, StringComparer.CurrentCulture),
            _ => rows.Where(x => x.Typical is not null).OrderBy(x => x.Typical).ThenByDescending(x => x.Share)
        };
        var n = cohort?.Bucket.N ?? 0;
        var collectibles = n > 0 ? Collectibles(reading, cohort!.Bucket) : Array.Empty<CountRow>();
        var habits = n > 0 ? Habits(cohort!.Bucket) : Array.Empty<CountRow>();
        var facts = percent is { } at ? HeroFacts.Of(at, cohort, published, _sync.Game.Totals?.Values, rows, _config.NoSpoilers, OwnTimes(), _milestones, mark == RunMark.Seeded) : Array.Empty<HeroFact>();
        _constellation = published.Profiles.Count > 0;
        if (_constellation)
        {
            var own = percent is { } mine ? OwnProfile(mine, reading, cohort, rows, published) : null;
            var (deviations, ownDeviation) = ProfileDeviation.Of(published.Profiles, own);
            _curve.Show(new HeroCurveModel(published.Profiles, Math.Max(published.Profiles.Count, published.ProfileCount), percent, cohort?.Low ?? 0, cohort?.High ?? 100, own,
                (profile, self) => Describe(profile, lists, self), deviations, ownDeviation));
        }
        _page.Show(new HeroesPageModel(percent, cohort, ProgressTwin.Title(rows, collectibles), chosen.ToList(), collectibles, habits, facts,
            _config.WorldWiden, Math.Clamp(_config.WorldDistance, 1, 50), _group, _config.NoSpoilers,
            mark, markLine));
    }

    (string Key, IReadOnlyDictionary<string, long> Times)? _ownTimes;

    const double RareShare = 0.35;
    const double StandoutRatio = 1.5;
    const double FastRatio = 0.75;
    const int Judged = 5;
    const int Kept = 4;
    static readonly (string List, string Marker, string Noun)[] ProfileCounts =
    {
        ("treasure_box", KitArt.ChestMarker, "chests"),
        ("heart_pieces", KitArt.HeartPieceMarker, "Pieces of Heart"),
        ("gold_skulltula", KitArt.SkulltulaMarker, "Gold Skulltulas")
    };

    WorldProfile OwnProfile(int percent, ProgressReading? reading, WorldCohort? cohort, IReadOnlyList<MilestoneRow> rows, WorldPublished published)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (label, list, _) in GameProgress.Ranges)
            if (reading?.Categories.FirstOrDefault(c => c.Label == label) is { } category)
                counts[list] = category.Done;
        var bucket = cohort?.Bucket;
        var judged = bucket is { N: >= Judged };
        var rare = judged
            ? rows.Where(r => r.Have && r.Share <= RareShare).OrderBy(r => r.Share).Take(Kept).Select(r => new ProfileFind(r.Milestone.List, r.Milestone.Bit, r.Share)).ToList()
            : new List<ProfileFind>();
        var totals = _sync.Game.Totals?.Values;
        var standout = new List<ProfileTotal>();
        if (judged && totals is not null)
            foreach (var counter in PlayTotals.All)
                if (counter.Id != "playtime_total" && totals.TryGetValue(counter.Id, out var value) && bucket!.Average(counter.Id) is > 0 and var average && value >= StandoutRatio * average)
                    standout.Add(new ProfileTotal(counter.Id, value, average));
        var fast = new List<ProfileTime>();
        foreach (var (key, seconds) in OwnTimes())
        {
            var split = key.LastIndexOf(':');
            if (split <= 0 || !int.TryParse(key[(split + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bit))
                continue;
            if (published.Times.Of(key[..split], bit) is { N: >= Judged } theirs && seconds > 0 && seconds <= FastRatio * theirs.Average)
                fast.Add(new ProfileTime(key[..split], bit, seconds, (long)theirs.Average));
        }
        var played = totals?.GetValueOrDefault("playtime_total") is { } total ? total / 60 : 0;
        return new WorldProfile(percent, played, counts, rare,
            standout.OrderByDescending(s => s.Value / s.Average).Take(Kept).ToList(),
            fast.OrderBy(f => f.Seconds / (double)f.Average).Take(Kept).ToList());
    }

    ProfileCard Describe(WorldProfile profile, ProgressLists? lists, bool self)
    {
        var milestones = _milestones ?? Array.Empty<Milestone>();
        string? Named(string list, int bit, out MilestoneKind kind)
        {
            var found = milestones.FirstOrDefault(m => m.List == list && m.Bit == bit);
            kind = found?.Kind ?? MilestoneKind.Story;
            if (found is null)
                return null;
            var have = lists?.List(list) is { } bytes && GameProgress.Bit(bytes, bit);
            return _config.NoSpoilers && !have ? "a milestone you haven't reached" : found.Name;
        }
        var fast = new List<IReadOnlyList<(string, bool)>>();
        foreach (var time in profile.Fast)
            if (Named(time.List, time.Bit, out _) is { } name)
                fast.Add(new[] { ("Reached ", false), (name, true), (" at ", false), (PlayedText(time.Seconds / 60), true), (" of play, where heroes take ", false), (PlayedText(time.Average / 60), true), (" on average.", false) });
        var rare = new List<IReadOnlyList<(string, bool)>>();
        foreach (var find in profile.Rare)
            if (Named(find.List, find.Bit, out var kind) is { } name)
            {
                var verb = kind switch { MilestoneKind.Song => "Learned ", MilestoneKind.Place => "Visited ", _ => "Completed " };
                var share = Math.Max(1, (int)Math.Round(find.Share * 100));
                rare.Add(new[] { (verb, false), (name, true), (", which only ", false), ($"{share}%", true), ($" of heroes at {profile.Percent}% had.", false) });
            }
        var standout = new List<IReadOnlyList<(string, bool)>>();
        foreach (var total in profile.Standout)
        {
            if (TodaysRecord.CounterLabel(total.Key) is not { Length: > 0 } label)
                continue;
            var factor = Math.Max(1, PlayTotals.Find(total.Key)?.Factor ?? 1);
            var ratio = total.Value / total.Average;
            var beside = ratio >= 2
                ? $"{(ratio >= 10 ? Math.Round(ratio).ToString("0", CultureInfo.CurrentCulture) : ratio.ToString("0.#", CultureInfo.CurrentCulture))}×"
                : $"{Math.Round((ratio - 1) * 100).ToString("0", CultureInfo.CurrentCulture)}% above";
            standout.Add(new[] { ($"{char.ToUpper(label[0], CultureInfo.CurrentCulture)}{label[1..]}: ", false), ((total.Value / (double)factor).ToString("#,0", CultureInfo.CurrentCulture), true), (", ", false), (beside, true), (" the heroes' average.", false) });
        }
        var said = new List<IReadOnlyList<(string, bool)>>();
        var longest = Math.Max(fast.Count, Math.Max(rare.Count, standout.Count));
        for (var i = 0; said.Count < 3 && i < longest; i++)
            foreach (var group in new[] { fast, rare, standout })
                if (i < group.Count && said.Count < 3)
                    said.Add(group[i]);
        var counts = ProfileCounts
            .Where(c => profile.Counts.ContainsKey(c.List))
            .Select(c => new ProfileCount(c.Marker, profile.Counts[c.List], c.Noun))
            .ToList();
        var who = profile.Mark switch { RunMark.Seeded => "A seeded hero", RunMark.Modded => "A modded hero", _ => "A hero" };
        return new ProfileCard(self ? $"You at {profile.Percent}%" : $"{who} at {profile.Percent}%", $"{PlayedText(profile.PlayedMinutes)} played", said, counts);
    }

    static string PlayedText(long minutes)
    {
        if (minutes < 60)
            return minutes < 10 ? "Under 10 min" : $"{minutes} min";
        var hours = (minutes / 60).ToString("#,0", CultureInfo.CurrentCulture);
        var rest = minutes % 60;
        return rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }

    IReadOnlyDictionary<string, long> OwnTimes()
    {
        var states = _world.Capture.States();
        var totals = _world.TotalsLog?.Invoke();
        var key = string.Join("|", _world.SaveId, states.Count, states.Select(s => s.Hash).DefaultIfEmpty("").Max(), totals?.Count, _sync.Game.ProgressLog.First()?.Ticks);
        if (_ownTimes is { } kept && kept.Key == key)
            return kept.Times;
        IReadOnlyDictionary<string, long> times;
        try
        {
            times = MilestoneTimes.Own(states, _sync.Game.Table, totals, _sync.Game.ProgressLog);
        }
        catch (Exception e)
        {
            _log.Write($"World: the save's own milestone times could not be worked out: {e.GetType().Name}: {e.Message}");
            times = new Dictionary<string, long>();
        }
        _ownTimes = (key, times);
        return times;
    }

    static IReadOnlyList<CountRow> Collectibles(ProgressReading? reading, WorldBucket bucket)
    {
        var rows = new List<CountRow>();
        foreach (var label in CountLists)
        {
            var range = GameProgress.Ranges.FirstOrDefault(c => c.Label == label);
            if (range.List is not { } list)
                continue;
            var total = range.Bits.Sum(b => b.Last - b.First + 1);
            double? average = null;
            if (bucket.N > 0 && bucket.Bits.TryGetValue(list, out var bits))
            {
                long sum = 0;
                foreach (var (first, last) in range.Bits)
                    for (var i = first; i <= last && i < bits.Length; i++)
                        sum += bits[i];
                average = sum / (double)bucket.N;
            }
            double? you = reading?.Categories.FirstOrDefault(c => c.Label == label)?.Done;
            rows.Add(new CountRow(label, total, you, average));
        }
        return rows;
    }

    IReadOnlyList<CountRow> Habits(WorldBucket bucket)
    {
        var rows = new List<CountRow>();
        foreach (var id in CountTotals)
        {
            var factor = Math.Max(1, PlayTotals.Find(id)?.Factor ?? 1);
            double? you = _sync.Game.Totals?.Values.TryGetValue(id, out var raw) == true ? raw / (double)factor : null;
            rows.Add(new CountRow(TodaysRecord.CounterLabel(id) ?? id, null, you, bucket.Average(id) / factor));
        }
        return rows;
    }

    void ShowHall(WorldPublished published, KeptRecords? records)
    {
        var hidden = _config.SpoilerHall && !HallRecords.Entered(records);
        var own = records is null ? new Dictionary<string, long>() : HallRows.Of(records.Values);
        IReadOnlyDictionary<string, long> session;
        try
        {
            session = _world.Capture.Outbox.SessionRows();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            session = new Dictionary<string, long>();
        }
        var order = HallRecords.Order.Select(f => HallRows.FoePrefix + f)
            .Concat(HallRecords.Slots.Select((_, i) => HallRows.RushPrefix + (i + 1).ToString(CultureInfo.InvariantCulture)))
            .ToList();
        var keys = order.Concat(published.Boards.Keys.Where(k => !order.Contains(k)).Order(StringComparer.Ordinal)).ToList();
        var art = _studio.Current;
        var rows = keys.Select(key =>
        {
            long? you = own.TryGetValue(key, out var mine) ? mine : null;
            var witnessed = you is { } t && session.TryGetValue(key, out var seen) && seen <= t;
            Bitmap? card = null;
            if (key.StartsWith(HallRows.FoePrefix, StringComparison.Ordinal))
                card = art?.Bosses.GetValueOrDefault(FoeTimesView.BossCard(key[HallRows.FoePrefix.Length..]))?.Bitmap;
            return new BoardRow(key, BoardName(key), GroupOf(key), published.Boards.GetValueOrDefault(key), you, witnessed, card);
        }).ToList();
        if (rows.All(r => r.Row != _selected))
            _selected = null;
        var matches = rows.Where(r => r.Group != Rush).ToList();
        _tiles.Show(new[] { new BoardGroup(null, matches.Where(r => r.Group == Bosses).ToList()), new BoardGroup(Foes, matches.Where(r => r.Group == Foes).ToList()) }, _selected, hidden);
        _standing.Show(rows, hidden);
        _rush.Show(new[] { new BoardGroup(null, rows.Where(r => r.Group == Rush).ToList()) }, _selected, hidden);
    }

    static string GroupOf(string row) =>
        row.StartsWith(HallRows.RushPrefix, StringComparison.Ordinal) ? Rush
        : HallRecords.Bosses.Contains(row.StartsWith(HallRows.FoePrefix, StringComparison.Ordinal) ? row[HallRows.FoePrefix.Length..] : row) ? Bosses
        : Foes;

    string BoardName(string row)
    {
        if (row.StartsWith(HallRows.FoePrefix, StringComparison.Ordinal))
        {
            var foe = row[HallRows.FoePrefix.Length..];
            for (var id = foe; id.IndexOf('_') > 0; id = id[..id.LastIndexOf('_')])
                if (_names.Find(id) is { } name)
                    return name;
            return foe;
        }
        if (row.StartsWith(HallRows.RushPrefix, StringComparison.Ordinal))
            return $"Boss rush · slot {row[HallRows.RushPrefix.Length..]}";
        return row;
    }
}

public static class ProgressTwin
{
    const double Near = 0.15;

    public static string? Title(IReadOnlyList<MilestoneRow> rows, IReadOnlyList<CountRow> collectibles)
    {
        var judged = rows.Where(r => r.Share > 0 || r.Have).ToList();
        if (judged.Count == 0)
            return null;
        var resonance = (int)Math.Round(100 * judged.Average(r => r.Have ? r.Share : 1 - r.Share));
        var story = judged.Where(r => r.Milestone.Kind is MilestoneKind.Story or MilestoneKind.Song).ToList();
        var lead = story.Count(r => r.Have) - story.Sum(r => r.Share);
        var gathered = collectibles.Where(c => c.You is { } && c.Average is > 0).Select(c => c.You!.Value / c.Average!.Value).ToList();
        var collect = gathered.Count > 0 ? gathered.Average() : 1;
        var noun = lead >= 1 && collect >= 1 + Near / 1.5 ? "Completionist"
            : lead >= 1 ? "Trailblazer"
            : collect >= 1 + Near / 1.5 ? "Collector"
            : lead <= -1 ? "Wanderer"
            : collect <= 1 - Near / 1.5 ? "Swift traveler"
            : "Traveler";
        var adjective = resonance >= 85 ? "Kindred" : resonance >= 70 ? "Like-minded" : "Free-spirited";
        return $"{adjective} {noun}";
    }
}

public sealed class WorldBar : Control
{
    const int BarHeight = 48;

    readonly string[] _sections;
    readonly Rectangle[] _tabs;
    readonly bool _trailing;
    int _section;
    bool _tabsShown = true;
    IReadOnlyList<string> _chips = Array.Empty<string>();
    int _summaryX;
    int _summaryRight;
    readonly KitStrip _strip;

    public event Action<int>? SectionChosen;

    public WorldBar(string[] sections, string info, bool trailing = false)
    {
        _trailing = trailing;
        _strip = new KitStrip(this, HitAt, Pick);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _sections = sections;
        _tabs = new Rectangle[sections.Length];
        Info = new KitInfo(info, false);
        Controls.Add(Info);
        Height = LogicalToDeviceUnits(BarHeight);
        Kit.Follow(this, () =>
        {
            Height = LogicalToDeviceUnits(BarHeight);
            PerformLayout();
            Invalidate();
        });
    }

    public KitInfo Info { get; }

    int S(int value) => LogicalToDeviceUnits(value);

    Font TabFont => Kit.Bold(Kit.BodySize * 1.05f, this);

    Font ChipFont => Kit.Regular(Kit.BodySize * 0.92f, this);

    public void Select(int section)
    {
        _section = section;
        Invalidate();
    }

    public void ShowTabs(bool shown)
    {
        if (_tabsShown == shown)
            return;
        _tabsShown = shown;
        _strip.Forget();
        PerformLayout();
        Invalidate();
    }

    int Shown => _tabsShown ? _sections.Length : 0;

    public void Show(IReadOnlyList<string> chips, bool info)
    {
        _chips = chips;
        if (!info)
            Info.Close();
        Info.Visible = info;
        PerformLayout();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var tabHeight = TabFont.Height + S(12);
        var top = (Height - tabHeight) / 2;
        Info.Place(Width - Info.Width, Height / 2, Info.Width);
        var widths = _sections.Select(t => Kit.MeasureText(t, TabFont, Size.Empty, flags).Width + S(24) + tabHeight / 2).ToArray();
        var x = _trailing ? (Info.Visible ? Info.Left - S(14) : Width) - widths.Take(Shown).Sum() - S(8) * Math.Max(0, Shown - 1) : 0;
        for (var i = 0; i < _sections.Length; i++)
        {
            _tabs[i] = i < Shown ? new Rectangle(x, top, widths[i], tabHeight) : Rectangle.Empty;
            if (i < Shown)
                x += widths[i] + S(8);
        }
        _summaryX = _trailing || Shown == 0 ? 0 : x + S(10);
        _summaryRight = _trailing && Shown > 0 ? _tabs[0].Left - S(14) : Info.Visible ? Info.Left - S(14) : Width;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        for (var i = 0; i < Shown; i++)
            KitStrip.Tab(g, _tabs[i], _sections[i], TabFont, i == _section, _strip.Hover == i);
        var right = _summaryRight;
        var font = ChipFont;
        var height = font.Height + S(8);
        var x = _summaryX;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        if (_chips.Count > 0 && right - x > S(24))
            Kit.DrawText(g, string.Join("  ·  ", _chips), font, new Rectangle(x, (Height - height) / 2, right - x, height), Kit.Faint, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        using var rule = new Pen(Kit.Band);
        g.DrawLine(rule, 0, Height - 1, Width, Height - 1);
    }

    int HitAt(Point point)
    {
        for (var i = 0; i < Shown; i++)
            if (_tabs[i].Contains(point))
                return i;
        return -1;
    }

    void Pick(int hit)
    {
        if (hit != _section)
            SectionChosen?.Invoke(hit);
    }
}

public sealed class WorldAlert : Control
{
    const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    public WorldAlert()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        Kit.Follow(this, Invalidate);
    }

    int S(int value) => LogicalToDeviceUnits(value);

    Font TextFont => Kit.Bold(Kit.BodySize * 0.95f, this);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    public int Fit(int width) => Kit.MeasureText(Text, TextFont, new Size(Math.Max(1, width - S(52)), 0), Flags).Height + S(24);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(8)))
        {
            using (var fill = new SolidBrush(Kit.Raised))
                g.FillPath(fill, path);
            using var edge = new Pen(Kit.Alert);
            g.DrawPath(edge, path);
        }
        var dot = S(10);
        using (var brush = new SolidBrush(Kit.Alert))
            g.FillEllipse(brush, S(16), (Height - dot) / 2f, dot, dot);
        g.Restore(state);
        Kit.DrawText(g, Text, TextFont, new Rectangle(S(36), S(12), Math.Max(1, Width - S(52)), Math.Max(1, Height - S(24))), Kit.Alert, Flags | TextFormatFlags.VerticalCenter);
    }
}

public sealed class WorldGate : WorldBody
{
    WorldGateText? _text;

    public void Show(WorldGateText text)
    {
        _text = text;
        Relayout();
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_text is not { } text)
            return 0;
        var inner = Math.Max(1, width - S(40));
        var x = (width - inner) / 2;
        var y = S(12);
        var badge = PillWidth(text.Badge);
        var badgeHeight = PillFont.Height + S(10);
        var badgeBox = new Rectangle((width - badge) / 2, y, badge, badgeHeight);
        if (g is not null)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Kit.Pill(new RectangleF(badgeBox.X + 0.75f, badgeBox.Y + 0.75f, badgeBox.Width - 2f, badgeBox.Height - 2f)))
            {
                using (var fill = new SolidBrush(Kit.Button))
                    g.FillPath(fill, path);
                using var edge = new Pen(Kit.Frame, 1.5f);
                g.DrawPath(edge, path);
            }
            g.Restore(state);
        }
        Draw(g, text.Badge.ToUpperInvariant(), PillFont, badgeBox, Kit.Rim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        y += badgeHeight + S(16);
        y += Wrap(g, text.Title, Kit.Display(Kit.BodySize * 1.45f, this), x, y, inner, Kit.Text, TextFormatFlags.HorizontalCenter) + S(10);
        y += Wrap(g, text.Body, Body, x, y, inner, Kit.Muted, TextFormatFlags.HorizontalCenter) + S(20);
        if (text.Items.Count > 0)
        {
            var lines = text.Items.Select(i => "–  " + i).ToList();
            var block = Math.Min(inner, lines.Max(l => TextWidth(l, Strong)) + S(8));
            var left = (width - block) / 2;
            y -= S(10);
            foreach (var line in lines)
                y += Wrap(g, line, Strong, left, y, block, Kit.Text, TextFormatFlags.Left) + S(4);
            y += S(16);
        }
        if (text.After is { } after)
            y += Wrap(g, after, Body, x, y, inner, Kit.Muted, TextFormatFlags.HorizontalCenter) + S(20);
        if (text.Action is { } action)
        {
            var font = Strong;
            var height = font.Height + S(14);
            var w = TextWidth(action, font) + S(36) + height / 2;
            var button = new Rectangle((width - w) / 2, y, w, height);
            if (g is not null)
                KitButton.PaintPill(g, button, action, font, text.Act is not null, false, text.Act is not null && Hovered(button), false);
            if (text.Act is { } act)
                Act(g, button, act);
            y += height;
        }
        return y + S(12);
    }
}
