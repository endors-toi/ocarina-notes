using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public sealed class OverviewView : JournalPageView
{
    const int Gap = 18;
    const int LeftShare = 58;
    const int WideShare = 66;
    const int WideFrom = 1200;
    const int PhotoLeast = 90;
    const string Breakdown = "Breakdown";
    const string Actionable = "Actionable";
    const string NoFlags = "What is next shows once the game connects";
    internal const string NoPlace = "Link's place shows once the game connects";
    const string NothingLeft = "Everything found in the places visited";

    readonly MapSync _sync;
    readonly GossipQuests _gossip;
    readonly MessageNames _names;
    readonly MapCatalog _maps;
    readonly Config _config;
    readonly StudioArt _studio;
    readonly PlayClock _play;
    readonly SaveTotals _totals;
    readonly QuizRecord _quiz;
    readonly Figures _figures;
    readonly Logger _log;
    readonly LinkWatch _watch;
    readonly KitCard _progressCard;
    readonly ProgressPanel _progress;
    readonly KitCard _photoCard;
    readonly PhotoPanel _photo;
    readonly KitCard _notesCard;
    readonly NotesPanel _notes;
    readonly KitCard _todayCard;
    readonly TodayPanel _today;
    readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    IReadOnlyList<RecordEntry> _entries = Array.Empty<RecordEntry>();
    object? _progressShown;
    object? _nextShown;
    (int, object)? _medalsShown;
    bool _summarised;

    public OverviewView(MapSync sync, GossipQuests gossip, MessageNames names, SceneData scenes, MapCatalog maps, Config config, Action saveConfig, StudioArt studio,
        PhotoCache cache, PlayClock play, SaveTotals totals, QuizRecord quiz, Figures figures, Logger log, Action<JournalPage, string?> navigate)
    {
        _sync = sync;
        _gossip = gossip;
        _names = names;
        _maps = maps;
        _config = config;
        _studio = studio;
        _play = play;
        _totals = totals;
        _quiz = quiz;
        _figures = figures;
        _log = log;
        _watch = new LinkWatch(sync, names, scenes, maps);

        _progress = new ProgressPanel(studio, log, navigate, config.OverviewTab == Breakdown, breakdown =>
        {
            config.OverviewTab = breakdown ? Breakdown : Actionable;
            saveConfig();
        });
        _progressCard = new KitCard("Adventure Progress", _progress);
        _photo = new PhotoPanel(cache, log, entry => navigate(JournalPage.Studio, entry.Upload));
        _photoCard = new KitCard("Latest photo", _photo);
        _notes = new NotesPanel(log, page => navigate(page, null));
        _notesCard = new KitCard("Companion Records", _notes);
        _today = new TodayPanel(log, opens => navigate(JournalPage.Timeline, opens));
        _todayCard = new KitCard("Today", _today);

        Controls.Add(_progressCard);
        Controls.Add(_photoCard);
        Controls.Add(_notesCard);
        Controls.Add(_todayCard);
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
        var share = Width >= S(WideFrom) ? WideShare : LeftShare;
        var left = Math.Max(0, (Width - gap) * share / 100);
        var right = Math.Max(0, Width - left - gap);
        _progressCard.Bounds = new Rectangle(0, 0, left, Height);
        var x = left + gap;
        int Inner(KitCard card) => Math.Max(1, right - card.Padding.Horizontal);
        var notesWant = _notesCard.Chrome + _notes.PreferredHeight(Inner(_notesCard));
        var notes = Math.Min(Height, notesWant);
        var todayFull = _todayCard.Chrome + _today.PreferredHeight(Inner(_todayCard));
        var todayRow = _todayCard.Chrome + _today.CompactHeight;
        var photoLeast = _photoCard.Chrome + S(PhotoLeast);
        var photoWant = _photoCard.Chrome + Inner(_photoCard) * 9 / 16;
        var room = Math.Max(0, Height - notes - gap * 2);
        var photo = Math.Min(photoWant, Math.Max(photoLeast, room - todayFull));
        if (room - photo < todayFull)
            photo = Math.Min(photoWant, Math.Max(photoLeast, room - todayRow));
        photo = Math.Clamp(photo, Math.Min(photoLeast, room), Math.Max(0, Math.Min(photoWant, room)));
        var today = Math.Max(0, Height - notes - photo - gap * 2);
        if (today < todayRow)
        {
            notes = Math.Max(0, Height - photo - todayRow - gap * 2);
            today = Math.Max(0, Height - photo - notes - gap * 2);
        }
        _photoCard.Bounds = new Rectangle(x, 0, right, photo);
        var y = photo + gap;
        _notesCard.Bounds = new Rectangle(x, y, right, notes);
        y += notes + gap;
        _today.Compact(today < todayFull);
        _todayCard.Bounds = new Rectangle(x, y, right, today);
    }

    public override void Entering() => Tick();

    public override void Tick()
    {
        if (IsDisposed)
            return;
        ShowMap();
        Guard(_today, "Today", () =>
        {
            _today.ShowPlayed(PlayedToday());
            ShowMedals();
        });
        ShowCompletion();
        ShowObjectives(false);
        ShowNotes();
    }

    public override void RefreshView() => ShowMap();

    public override void CatalogReady()
    {
        ShowMap();
        ShowObjectives(true);
    }

    void Guard(OverviewPanel panel, string name, Action show)
    {
        try
        {
            show();
            panel.Failed(null);
        }
        catch (Exception e)
        {
            var line = $"Overview: the {name} panel could not be shown: {e.GetType().Name}: {e.Message}";
            if (_logged.Add(line))
                _log.Write(line);
            panel.Failed($"This could not be shown: {e.Message}");
        }
    }

    void ShowMap() => Guard(_progress, "Adventure Progress", () =>
    {
        var data = _maps.Current;
        if (data is null)
        {
            _progress.ShowPlace(null, null, PlaceCompletion.None, Array.Empty<KindCount>(), "Reading the game's maps…", false);
            return;
        }
        var view = _watch.OpenView();
        _watch.TrackLink(view);
        var followed = _watch.Followed(data, view);
        var flags = _watch.Flags(view);
        var hidden = LinkWatch.HiddenAreas(data, flags, followed?.Area, _config.SpoilerMap);
        var completion = LinkWatch.Completion(followed?.Area, flags, hidden);
        var live = _sync.State == SyncState.Syncing;
        if (followed is not { } at)
        {
            _progress.ShowPlace(null, null, completion, Array.Empty<KindCount>(), _watch.CurrentStage(view) is null ? NoPlace : "Nothing to track here", live);
            return;
        }
        var counts = LinkWatch.Counts(at.Area, flags);
        _progress.ShowPlace(_watch.AreaName(at.Area), at.Area.Index, completion, counts, counts.Count == 0 ? "Nothing to find here" : null, live);
    });

    void ShowCompletion() => Guard(_progress, "Adventure Progress", () =>
    {
        var version = GameProgress.Version(_sync);
        if (Equals(version, _progressShown))
            return;
        _progressShown = version;
        _progress.ShowReading(GameProgress.Read(_sync));
    });

    void ShowObjectives(bool force) => Guard(_progress, "Adventure Progress", () =>
    {
        var view = _watch.OpenView();
        var flags = _watch.Flags(view);
        var data = _maps.Current;
        var followed = data is null ? null : _watch.Followed(data, view);
        var offered = _gossip.Offer(_watch);
        var version = (_gossip.Version, GameProgress.Version(_sync), data is not null, flags?.Kept, flags?.Bools.Count, flags?.Bools.Count(b => b.Value),
            flags?.Keys.Count(k => k.Value), followed?.Area.Index, offered);
        if (!force && Equals(version, _nextShown))
            return;
        _nextShown = version;
        IReadOnlyList<QuestState>? story = null;
        if (GameProgress.Lists(_sync)?.List(Quests.List) is { } episode && episode.Length == MapSync.ListBytes(Quests.List))
            story = Quests.Read(episode, _names, _log);
        var objectives = Objectives.Build(_gossip.State(), offered, story, data, flags, followed?.Area.Index, _watch.AreaName);
        if (!_summarised && data is not null)
        {
            _summarised = true;
            _log.Write($"Overview: {Objectives.Summary(objectives)}");
        }
        _progress.ShowObjectives(objectives, flags is null ? NoFlags : NothingLeft);
    });

    void ShowNotes() => Guard(_notes, "Ocarina Notes", () =>
    {
        var state = _gossip.State();
        var levels = new[] { QuizLevel.Egg, QuizLevel.Cucco, QuizLevel.Master }
            .Select(level => new QuizTile(level, _quiz.Unlocked(level), _quiz.Best(level)?.Score))
            .ToList();
        _notes.Show(new NotesFigures(_figures.Owned().Count, FigureTable.All.Length, state.Done.Count, GossipTable.Quests.Length, state.Points, levels));
    });

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries)
    {
        _entries = entries;
        var today = DateTime.Today;
        Guard(_photo, "Latest photo", () => _photo.Show(entries
            .Where(e => e.Upload is not null && e.Kind is EntryKind.Photo or EntryKind.Milestone or EntryKind.Screenshot or EntryKind.Quest)
            .OrderByDescending(e => e.Time)
            .ThenByDescending(e => e.Key, StringComparer.Ordinal)
            .ToList()));
        Guard(_today, "Today", () =>
        {
            var record = entries.FirstOrDefault(e => e.Kind == EntryKind.Day && e.Time.Date == today)?.Record;
            long Total(string heading) => record?.Sections.FirstOrDefault(s => s.Heading == heading)?.Total ?? 0;
            var places = record?.Sections.FirstOrDefault(s => s.Heading == "Places visited")?.Lines.Count ?? 0;
            var spoke = entries.Any(e => e.Time.Date == today);
            var last = entries.Where(e => e.Time.Date < today).Select(e => e.Time.Date).DefaultIfEmpty().Max();
            DateTime? lastDay = last == default ? null : last;
            var newest = lastDay is { } day
                ? entries.Where(e => e.Kind != EntryKind.Day && e.Time.Date == day).OrderByDescending(e => e.Time).ThenByDescending(e => e.Key, StringComparer.Ordinal).FirstOrDefault()?.Key
                : null;
            _today.ShowDay(Total("Enemies defeated"), Total("Rupees collected"), places, Total("Deaths"), spoke, _sync.Updated(), newest);
            _today.ShowPlayed(PlayedToday());
            _medalsShown = null;
            ShowMedals();
        });
        ShowNotes();
        ShowObjectives(true);
        PerformLayout();
    }

    public override void ArtChanged()
    {
        Guard(_today, "Today", ShowMedals);
        _progress.Invalidate();
        _photo.Invalidate();
        _notes.Invalidate();
        _today.Invalidate();
    }

    TimeSpan PlayedToday()
    {
        var today = DateTime.Today;
        return TimeSpan.FromSeconds(PlayFigures.Played(_totals.Log(), _play.Days(), _play.Sessions(), today, today.AddDays(1), _sync.Game.LoadedAt));
    }

    void ShowMedals()
    {
        var log = _totals.Log();
        if (_studio.Current is not { } art)
            return;
        var shown = (log.Count, (object)(_entries, art, DateTime.Today));
        if (_medalsShown is { } was && was.Item1 == shown.Item1 && Equals(was.Item2, shown.Item2))
            return;
        _medalsShown = shown;
        var medals = new List<Bitmap>();
        var today = DateTime.Today;
        foreach (var earned in PlayFigures.Medals(log, PlayFigures.Written(_entries)).Dated.Where(m => m.Time.Date == today).OrderByDescending(m => m.Time))
            if (art.Medal($"{earned.Counter}_{earned.Threshold}") is { } medal)
                medals.Add(medal.Bitmap);
        _today.ShowMedals(medals);
    }
}

public sealed class PhotoPanel : OverviewPanel
{
    readonly PhotoCache _cache;
    readonly Action<RecordEntry> _open;
    IReadOnlyList<RecordEntry> _candidates = Array.Empty<RecordEntry>();

    public PhotoPanel(PhotoCache cache, Logger log, Action<RecordEntry> open) : base("Latest photo", log)
    {
        _cache = cache;
        _open = open;
        cache.Ready += Invalidate;
    }

    public void Show(IReadOnlyList<RecordEntry> candidates)
    {
        _candidates = candidates;
        Invalidate();
    }

    (Bitmap? Image, RecordEntry? Entry, bool Loading) Photo(int width)
    {
        foreach (var entry in _candidates)
        {
            var image = _cache.Get(entry, width, out var state);
            if (state == PhotoState.Ready)
                return (image, entry, false);
            if (state == PhotoState.Loading)
                return (null, null, true);
        }
        return (null, null, false);
    }

    protected override void PaintPanel(Graphics g)
    {
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var height = Math.Min(Height, Width * 9 / 16);
        var photo = new Rectangle(0, 0, Width, height);
        if (photo.Width <= 0 || photo.Height <= 0)
            return;
        var (shot, entry, loading) = Photo(photo.Width);
        if (shot is null || entry is null)
        {
            if (!loading)
                Message(g, "No picture from the game yet.", ClientRectangle, Kit.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var scale = Math.Max(photo.Width / (float)shot.Width, photo.Height / (float)shot.Height);
        var w = photo.Width / scale;
        var h = photo.Height / scale;
        var source = new RectangleF((shot.Width - w) / 2, (shot.Height - h) / 2, w, h);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(shot, photo, source, GraphicsUnit.Pixel);
        g.Restore(state);
        var hovered = Hovered(photo);
        var band = Math.Min(photo.Height, bold.Height + S(14));
        var foot = new Rectangle(photo.X, photo.Bottom - band, photo.Width, band);
        using (var shade = new LinearGradientBrush(new Rectangle(foot.X, foot.Y - 1, foot.Width, foot.Height + 2), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0x10, 0x0A, 0x06), LinearGradientMode.Vertical))
            g.FillRectangle(shade, foot);
        using (var edge = new Pen(hovered ? Kit.Rim : Kit.Band))
            g.DrawRectangle(edge, photo.X, photo.Y, photo.Width - 1, photo.Height - 1);
        var when = entry.Time.Date == DateTime.Today
            ? When.Time(entry.Time)
            : When.Long(entry.Time);
        var pad = S(10);
        if (entry.Time.Date != DateTime.Today && Measure(when, small) > Width / 2 - pad)
            when = When.Short(entry.Time);
        var whenWidth = Measure(when, small);
        var place = (entry.Upload is { } upload ? PhotoPlaces.Of(upload) : null) ?? entry.Text;
        var textWidth = Math.Max(0, Width - whenWidth - pad * 3);
        Fitted(g, place, bold, new Rectangle(pad, foot.Y + (band - bold.Height) / 2, textWidth, bold.Height), hovered ? Kit.Gold : Kit.Text);
        if (whenWidth + pad * 2 <= Width)
            Kit.DrawText(g, when, small, new Rectangle(Width - pad - whenWidth, foot.Y + (band - small.Height) / 2, whenWidth, small.Height), Kit.Muted, Plain);
        Act(photo, () => _open(entry));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _cache.Ready -= Invalidate;
        base.Dispose(disposing);
    }
}

public sealed record QuizTile(QuizLevel Level, bool Unlocked, int? Best);

public sealed record NotesFigures(int Cards, int CardsTotal, int Quests, int QuestsTotal, long Points, IReadOnlyList<QuizTile> Quiz)
{
    public bool Equals(NotesFigures? other) => other is not null && Cards == other.Cards && CardsTotal == other.CardsTotal && Quests == other.Quests
        && QuestsTotal == other.QuestsTotal && Points == other.Points && Quiz.SequenceEqual(other.Quiz);

    public override int GetHashCode() => HashCode.Combine(Cards, Quests, Points);
}

public sealed class NotesPanel : OverviewPanel
{
    const int RowGap = 14;
    const int TileGap = 8;

    static readonly Color Cojiro = Color.FromArgb(0x7A, 0xA8, 0xE8);

    readonly Action<JournalPage> _open;
    NotesFigures? _figures;

    public NotesPanel(Logger log, Action<JournalPage> open) : base("Companion Records", log)
    {
        _open = open;
    }

    public void Show(NotesFigures figures)
    {
        if (figures.Equals(_figures))
            return;
        _figures = figures;
        Invalidate();
    }

    int RowHeight => Kit.Bold(Kit.BodySize, this).Height + S(6) + S(6);

    int TileHeight => S(8) * 2 + Kit.Bold(Kit.BodySize * 0.85f, this).Height + Kit.Number(Kit.BodySize * 1.3f, this).Height;

    int QuizLine => Kit.Bold(Kit.BodySize, this).Height;

    public int PreferredHeight(int width) => RowHeight * 2 + S(RowGap) * 2 + QuizLine + S(8) + TileHeight;

    protected override void PaintPanel(Graphics g)
    {
        if (_figures is not { } figures)
            return;
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var y = 0;
        y = Row(g, y, "Amiibo Cards collected", $"{figures.Cards} / {figures.CardsTotal} cards", null, figures.CardsTotal == 0 ? 0 : figures.Cards / (double)figures.CardsTotal, JournalPage.Amiibo, bold, small);
        y += S(RowGap);
        y = Row(g, y, "Gossip Quests completed", $"{figures.Quests} / {figures.QuestsTotal} quests", $"{figures.Points.ToString("#,0", CultureInfo.CurrentCulture)} points", figures.QuestsTotal == 0 ? 0 : figures.Quests / (double)figures.QuestsTotal, JournalPage.Gossip, bold, small);
        y += S(RowGap);
        var line = QuizLine;
        Fitted(g, "Quiz best streaks", bold, new Rectangle(0, y, Width, bold.Height), Kit.Text);
        y += line + S(8);
        var gap = S(TileGap);
        var count = figures.Quiz.Count;
        var width = (Width - gap * (count - 1)) / Math.Max(1, count);
        var height = Math.Min(TileHeight, Math.Max(0, Height - y));
        var name = Kit.Bold(Kit.BodySize * 0.85f, this);
        var numeral = Kit.Number(Kit.BodySize * 1.3f, this);
        var centred = TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        for (var i = 0; i < count; i++)
        {
            var tile = figures.Quiz[i];
            var bounds = new Rectangle(i * (width + gap), y, width, height);
            var hovered = Hovered(bounds);
            Tile(g, bounds, hovered);
            var tier = tile.Level switch { QuizLevel.Egg => Kit.Leaf, QuizLevel.Cucco => Kit.Rim, _ => Cojiro };
            var block = name.Height + numeral.Height;
            var top = bounds.Y + (bounds.Height - block) / 2;
            var x = bounds.X + S(4);
            var room = Math.Max(0, bounds.Width - S(8));
            Kit.DrawText(g, QuizRecord.Name(tile.Level), name, new Rectangle(x, top, room, name.Height), tile.Unlocked ? Kit.Muted : Kit.Plain, centred);
            var streak = tile.Unlocked && tile.Best is { } best ? best.ToString(CultureInfo.CurrentCulture) : "–";
            Kit.DrawText(g, streak, numeral, new Rectangle(x, top + name.Height, room, numeral.Height), !tile.Unlocked ? Kit.Plain : hovered ? Kit.Gold : tier, centred);
            Act(bounds, () => _open(JournalPage.Quiz));
        }
    }

    int Row(Graphics g, int y, string label, string value, string? extra, double share, JournalPage page, Font bold, Font small)
    {
        var bounds = new Rectangle(0, y, Width, RowHeight);
        var hovered = Hovered(bounds);
        var valueWidth = Measure(value, bold);
        Kit.DrawText(g, value, bold, new Rectangle(Width - valueWidth, y, valueWidth, bold.Height), hovered ? Kit.Gold : Kit.Rim, Plain);
        var room = Math.Max(0, Width - valueWidth - S(10));
        var labelWidth = Measure(label, bold);
        Fitted(g, label, bold, new Rectangle(0, y, room, bold.Height), Kit.Text);
        if (extra is not null)
        {
            var extraWidth = Measure(extra, small);
            var at = Width - valueWidth - S(10) - extraWidth;
            if (at >= labelWidth + S(10))
                Kit.DrawText(g, extra, small, new Rectangle(at, y + (bold.Height - small.Height) / 2, extraWidth, small.Height), Kit.Muted, Plain);
        }
        Bar(g, new Rectangle(0, y + bold.Height + S(6), Width - S(2), S(6)), share, Kit.Rim);
        Act(bounds, () => _open(page));
        return y + RowHeight;
    }
}
