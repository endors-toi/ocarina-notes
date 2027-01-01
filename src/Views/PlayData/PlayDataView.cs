using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace OcarinaNotes;

public sealed class PlayDataView : JournalPageView
{
    const int Gap = 14;
    const string StoryLayer = "Story";
    const string FiguresLayer = "Figures";
    static readonly TimeSpan ProgressEvery = TimeSpan.FromSeconds(15);

    readonly MapSync _sync;
    readonly MessageNames _names;
    readonly HistoryNames _history;
    readonly PlayClock _play;
    readonly SaveTotals _totals;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly Logger _log;
    readonly MapCatalog _maps;
    readonly Action<JournalPage, string?> _navigate;
    readonly PlayDataBar _bar;
    readonly PlayDataLayers _layers;
    readonly PlayStoryView _story;
    readonly PlayFiguresView _figures;
    readonly KitLabel _infoLine;
    readonly KitPan _pan;
    IReadOnlyList<RecordEntry> _entries = Array.Empty<RecordEntry>();
    PlayPeriod _period;
    PlayLedgerModel? _shown;
    DateTime? _earliest;
    long? _progressShown;
    DateTime _built = DateTime.MinValue;
    long _version;
    bool _onFigures;

    public PlayDataView(StudioArt studio, MapSync sync, MessageNames names, HistoryNames history, PlayClock play, SaveTotals totals,
        MapCatalog maps, Config config, Action saveConfig, Logger log, Action<JournalPage, string?> navigate)
    {
        _pan = new KitPan(this);
        _maps = maps;
        _sync = sync;
        _names = names;
        _history = history;
        _play = play;
        _totals = totals;
        _config = config;
        _saveConfig = saveConfig;
        _log = log;
        _navigate = navigate;
        _period = PlayPeriod.Of(Enum.TryParse<PeriodKind>(config.PlayDataPeriod, out var kept) ? kept : PeriodKind.All, DateTime.Today);
        _onFigures = config.PlayDataLayer == FiguresLayer;
        _bar = new PlayDataBar();
        _bar.KindChosen += Choose;
        _bar.Step += Step;
        _bar.CompareChosen += Compare;
        _story = new PlayStoryView { Visible = !_onFigures };
        _figures = new PlayFiguresView(config.PlayDataFigures, OpenDay) { Visible = _onFigures };
        _figures.SectionChosen += KeepSection;
        _story.Door += door =>
        {
            Layer(true);
            _figures.Open(door.Section, door.Pin);
            KeepSection(door.Section);
        };
        _layers = new PlayDataLayers(_onFigures);
        _layers.LayerChosen += Layer;
        _layers.FindChanged += text => _figures.Find(text);
        _layers.CopyChosen += Copy;
        _layers.ExportChosen += Export;
        _infoLine = new KitLabel { Text = _bar.Info.Line, TextAlign = ContentAlignment.MiddleRight, ForeColor = Kit.Faint, BackColor = Kit.Body, AutoSize = false, Visible = false };
        _bar.Info.Toggled += () =>
        {
            _infoLine.Visible = _bar.Info.Open;
            PerformLayout();
        };
        Controls.Add(_infoLine);
        Controls.Add(_story);
        Controls.Add(_figures);
        Controls.Add(_layers);
        Controls.Add(_bar);
        _totals.Changed += TotalsChanged;
        ShowBar();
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
        _bar.Bounds = new Rectangle(0, 0, Width, _bar.Height);
        var below = _bar.Bottom;
        if (_infoLine.Visible)
        {
            _infoLine.Font = _bar.Info.LineFont;
            _infoLine.Bounds = new Rectangle(0, below + S(4), Width, _infoLine.Font.Height + S(4));
            below = _infoLine.Bottom;
        }
        _layers.Bounds = new Rectangle(0, below + S(Gap) / 2, Width, _layers.Height);
        var y = _layers.Bottom + S(Gap) / 2;
        var body = new Rectangle(0, y, Width, Math.Max(0, Height - y));
        if (!_pan.Lay(body))
        {
            _story.Bounds = body;
            _figures.Bounds = body;
        }
    }

    public override void Entering()
    {
        _totals.Refresh();
        Build();
    }

    public override void Leaving() => _bar.Info.Close();

    public override void Tick()
    {
        if (IsDisposed)
            return;
        var shown = _sync.Game.Version;
        if (shown == _progressShown || DateTime.Now - _built < ProgressEvery)
            return;
        Build();
    }

    void TotalsChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed && Visible)
                    Build();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    void Layer(bool figures)
    {
        _onFigures = figures;
        _config.PlayDataLayer = figures ? FiguresLayer : StoryLayer;
        _saveConfig();
        _layers.Show(figures);
        _pan.Go(figures ? _story : _figures, figures ? _figures : _story, figures);
        PerformLayout();
    }

    void KeepSection(string section)
    {
        if (_config.PlayDataFigures == section)
            return;
        _config.PlayDataFigures = section;
        _saveConfig();
    }

    void OpenDay(DateTime day) => _navigate(JournalPage.Timeline, $"day:{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");

    void Choose(PeriodKind kind)
    {
        if (kind == _period.Kind)
            return;
        _period = PlayPeriod.Of(kind, DateTime.Today);
        _config.PlayDataPeriod = kind.ToString();
        _saveConfig();
        ShowBar();
        Build();
    }

    void Step(int direction)
    {
        if ((direction < 0 ? _period.Previous() : _period.Next()) is not { } period)
            return;
        _period = period;
        ShowBar();
        Build();
    }

    void Compare()
    {
        _config.PlayDataCompare = !_config.PlayDataCompare;
        _saveConfig();
        ShowBar();
        Build();
    }

    void ShowBar()
    {
        var all = _period.Kind == PeriodKind.All;
        var earlier = !all && _earliest is { } earliest && _period.Start > earliest.Date;
        var later = !all && _period.End <= DateTime.Today;
        _bar.Show(_period.Kind, _period.Label, earlier, later, Comparable(_period, _earliest), _config.PlayDataCompare);
        PerformLayout();
    }

    void Build()
    {
        if (IsDisposed)
            return;
        var version = ++_version;
        if (_period.Kind == PeriodKind.All)
            _period = PlayPeriod.AllTime();
        var period = _period;
        var compare = _config.PlayDataCompare;
        var entries = _entries;
        _built = DateTime.Now;
        _progressShown = _sync.Game.Version;
        Task.Run(() =>
        {
            var sources = ReportSources.Gather(_history, _log, _play, _totals, _sync, entries, _maps.Current);
            var earliest = Earliest(sources);
            return (Earliest: earliest, Report: PlayReport.Build(period, sources, compare && Comparable(period, earliest)));
        }).ContinueWith(done =>
        {
            if (IsDisposed || version != _version)
                return;
            if (!done.IsCompletedSuccessfully)
            {
                _log.Write($"My Play Data: the report could not be built: {done.Exception?.GetBaseException().Message}");
                return;
            }
            _earliest = done.Result.Earliest;
            var veiled = _config.SpoilerHall && !HallRecords.Entered(_sync.Game.Records());
            var days = entries.Where(e => e.Kind == EntryKind.Day).Select(e => e.Time.Date).ToHashSet();
            try
            {
                _shown = PlayLedger.Of(done.Result.Report, _names, _log, veiled, days);
            }
            catch (Exception e)
            {
                _log.Write($"My Play Data: the figures could not be laid out: {e.GetType().Name}: {e.Message}");
                return;
            }
            ShowBar();
            _story.Show(_shown.Story);
            _figures.Show(_shown);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static bool Comparable(PlayPeriod period, DateTime? earliest) =>
        period.Previous() is { } previous && earliest is { } first && first.Date <= previous.Start;

    static DateTime? Earliest(ReportSources sources)
    {
        var days = sources.Tallies.Select(t => t.Day)
            .Concat(sources.Days.Keys)
            .Concat(sources.TotalsLog.Select(r => r.Saved))
            .Concat(sources.Medals.Select(m => m.Time))
            .ToList();
        return days.Count == 0 ? null : days.Min();
    }

    void Copy()
    {
        if (_figures.Table() is not { } table)
            return;
        var text = new StringBuilder();
        text.AppendLine(string.Join('\t', table.Header));
        foreach (var row in table.Rows)
            text.AppendLine(string.Join('\t', row.Select(c => c.Replace('\t', ' '))));
        try
        {
            Clipboard.SetText(text.ToString());
            _layers.Copied();
        }
        catch (Exception e)
        {
            _log.Write($"My Play Data: the table could not be copied: {e.Message}");
        }
    }

    static string Cell(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    void Export()
    {
        if (_figures.Table() is not { } table || _shown is not { } shown)
            return;
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV file (*.csv)|*.csv",
            DefaultExt = "csv",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            FileName = $"my-play-data-{shown.Slug}-{_figures.Section}.csv"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var text = new StringBuilder();
        text.AppendLine(string.Join(',', table.Header.Select(Cell)));
        foreach (var row in table.Rows)
            text.AppendLine(string.Join(',', row.Select(Cell)));
        try
        {
            File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(true));
            _log.Write($"My Play Data: exported {table.Rows.Count} rows of {table.Name} to {dialog.FileName}");
        }
        catch (Exception e)
        {
            _log.Write($"My Play Data: could not export to {dialog.FileName}: {e.GetType().Name}: {e.Message}");
        }
    }

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries)
    {
        _entries = entries;
        if (Visible)
            Build();
    }

    public override void ArtChanged()
    {
        _story.Invalidate();
        _figures.Invalidate(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _totals.Changed -= TotalsChanged;
        base.Dispose(disposing);
    }
}

public sealed class PlayDataBar : Control
{
    const int BarHeight = 48;
    const string CompareTab = "Compare";
    const string Window = "Window:";
    static readonly (PeriodKind Kind, string Text)[] Kinds = { (PeriodKind.All, "All time"), (PeriodKind.Month, "Month"), (PeriodKind.Week, "Week") };

    readonly KitIconButton _previous;
    readonly KitIconButton _next;
    readonly Rectangle[] _kindBounds = new Rectangle[Kinds.Length];
    Rectangle _compareBounds;
    PeriodKind _kind;
    string _label = "";
    bool _comparable;
    bool _compare;
    int _windowX;
    readonly KitStrip _strip;

    public event Action<PeriodKind>? KindChosen;
    public event Action<int>? Step;
    public event Action? CompareChosen;

    public PlayDataBar()
    {
        _strip = new KitStrip(this, HitAt, Pick);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        Info = new KitInfo("Totals are the game's own. Details come from what the game sent and from the log it keeps in its save.", false);
        _previous = new KitIconButton(KitGlyph.Previous, "Earlier period") { BackColor = Kit.Body, Enabled = false };
        _previous.Click += (_, _) => Step?.Invoke(-1);
        _next = new KitIconButton(KitGlyph.Next, "Later period") { BackColor = Kit.Body, Enabled = false };
        _next.Click += (_, _) => Step?.Invoke(1);
        Controls.Add(_previous);
        Controls.Add(_next);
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

    Font LabelFont => Kit.Bold(Kit.BodySize * 1.25f, this);
    Font TabFont => Kit.Bold(Kit.BodySize * 0.9f, this);
    Font WindowFont => Kit.Regular(Kit.BodySize, this);

    public void Show(PeriodKind kind, string label, bool earlier, bool later, bool comparable, bool compare)
    {
        _kind = kind;
        _label = label;
        _comparable = comparable;
        _compare = compare;
        _previous.Enabled = earlier;
        _next.Enabled = later;
        PerformLayout();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var tabHeight = TabFont.Height + S(10);
        var top = (Height - tabHeight) / 2;
        int Pill(string text) => Kit.MeasureText(text, TabFont, Size.Empty, flags).Width + S(18) + tabHeight / 2;
        var all = _kind == PeriodKind.All;
        Info.Place(Width - Info.Width, Height / 2, Info.Width);
        var x = Info.Left - S(12);
        if (all || !_comparable)
            _compareBounds = Rectangle.Empty;
        else
        {
            var compareWidth = Pill(CompareTab);
            x -= compareWidth;
            _compareBounds = new Rectangle(x, top, compareWidth, tabHeight);
            x -= S(12);
        }
        _previous.Visible = !all;
        _next.Visible = !all;
        if (!all)
        {
            x -= _next.Width;
            _next.Location = new Point(x, (Height - _next.Height) / 2);
            x -= S(2) + _previous.Width;
            _previous.Location = new Point(x, (Height - _previous.Height) / 2);
            x -= S(12);
        }
        for (var i = Kinds.Length - 1; i >= 0; i--)
        {
            var w = Pill(Kinds[i].Text);
            x -= w;
            _kindBounds[i] = new Rectangle(x, top, w, tabHeight);
            x -= S(6);
        }
        x -= S(4) + Kit.MeasureText(Window, WindowFont, Size.Empty, flags).Width;
        _windowX = x;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        Kit.DrawText(g, Window, WindowFont, new Rectangle(_windowX, 0, Math.Max(0, _kindBounds[0].Left - _windowX), Height), Kit.Faint, flags);
        for (var i = 0; i < Kinds.Length; i++)
            KitStrip.Tab(g, _kindBounds[i], Kinds[i].Text, TabFont, Kinds[i].Kind == _kind, _strip.Hover == i);
        if (!_compareBounds.IsEmpty)
            KitStrip.Tab(g, _compareBounds, CompareTab, TabFont, _compare, _strip.Hover == Kinds.Length);
        Kit.DrawText(g, _label, LabelFont, new Rectangle(0, 0, Math.Max(0, _windowX - S(16)), Height), Kit.Text, flags);
        using var rule = new Pen(Kit.Band);
        g.DrawLine(rule, 0, Height - 1, Width, Height - 1);
    }

    int HitAt(Point point)
    {
        for (var i = 0; i < Kinds.Length; i++)
            if (_kindBounds[i].Contains(point))
                return i;
        return !_compareBounds.IsEmpty && _compareBounds.Contains(point) ? Kinds.Length : -1;
    }

    void Pick(int hit)
    {
        if (hit == Kinds.Length)
            CompareChosen?.Invoke();
        else if (hit < Kinds.Length && Kinds[hit].Kind != _kind)
            KindChosen?.Invoke(Kinds[hit].Kind);
    }
}

public sealed class PlayDataLayers : Control
{
    const int StripHeight = 44;
    const int FindWidth = 240;
    const string CopyText = "Copy table";
    static readonly (string Text, bool Figures)[] Layers = { ("Story", false), ("All figures", true) };

    readonly TextBox _box;
    readonly KitField _find;
    readonly KitButton _copy;
    readonly KitButton _export;
    readonly System.Windows.Forms.Timer _reset = new() { Interval = 1600 };
    readonly Rectangle[] _bounds = new Rectangle[Layers.Length];
    bool _figures;
    readonly KitStrip _strip;

    public event Action<bool>? LayerChosen;
    public event Action<string>? FindChanged;
    public event Action? CopyChosen;
    public event Action? ExportChosen;

    public PlayDataLayers(bool figures)
    {
        _figures = figures;
        _strip = new KitStrip(this, point => Array.FindIndex(_bounds, b => b.Contains(point)), Pick);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _box = new TextBox { PlaceholderText = "Find a figure" };
        _box.TextChanged += (_, _) => FindChanged?.Invoke(_box.Text);
        _find = new KitField(_box);
        _copy = new KitButton { Text = CopyText };
        _copy.Click += (_, _) => CopyChosen?.Invoke();
        _export = new KitButton { Text = "Export…" };
        _export.Click += (_, _) => ExportChosen?.Invoke();
        _reset.Tick += (_, _) =>
        {
            _reset.Stop();
            _copy.Text = CopyText;
        };
        Controls.Add(_find);
        Controls.Add(_copy);
        Controls.Add(_export);
        Height = LogicalToDeviceUnits(StripHeight);
        Tools();
        Kit.Follow(this, () =>
        {
            Height = LogicalToDeviceUnits(StripHeight);
            PerformLayout();
            Invalidate();
        });
    }

    int S(int value) => LogicalToDeviceUnits(value);

    Font TabFont => Kit.Bold(Kit.BodySize * 0.95f, this);

    public void Show(bool figures)
    {
        _figures = figures;
        Tools();
        Invalidate();
    }

    public void Copied()
    {
        _copy.Text = "Copied";
        _reset.Stop();
        _reset.Start();
    }

    void Tools()
    {
        _find.Visible = _figures;
        _copy.Visible = _figures;
        _export.Visible = _figures;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var tabHeight = TabFont.Height + S(12);
        var x = 0;
        for (var i = 0; i < Layers.Length; i++)
        {
            var w = Kit.MeasureText(Layers[i].Text, TabFont, Size.Empty, flags).Width + S(28) + tabHeight / 2;
            _bounds[i] = new Rectangle(x, (Height - tabHeight) / 2, w, tabHeight);
            x += w + S(6);
        }
        var right = Width;
        foreach (var (button, widest) in new[] { (_export, "Export…"), (_copy, CopyText) })
        {
            var width = Kit.MeasureText(widest, button.Font, Size.Empty, flags).Width + S(36);
            var height = button.Font.Height + S(12);
            right -= width;
            button.Bounds = new Rectangle(right, (Height - height) / 2, width, height);
            right -= S(8);
        }
        var findWidth = Math.Max(S(80), Math.Min(S(FindWidth), right - x - S(16)));
        _find.Width = findWidth;
        _find.Location = new Point(right - S(4) - findWidth, (Height - _find.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        for (var i = 0; i < Layers.Length; i++)
            KitStrip.Tab(g, _bounds[i], Layers[i].Text, TabFont, Layers[i].Figures == _figures, _strip.Hover == i);
    }

    void Pick(int hit)
    {
        if (Layers[hit].Figures != _figures)
            LayerChosen?.Invoke(Layers[hit].Figures);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _reset.Dispose();
        base.Dispose(disposing);
    }
}