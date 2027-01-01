using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class TimelineView : JournalPageView
{
    const string Nothing = "Nothing recorded yet";
    const string NoEvents = "Nothing from the game this day yet.";
    const int StatsWidth = 360;
    const int ColumnGap = 16;
    static readonly TimeSpan RingFor = TimeSpan.FromSeconds(2);

    readonly Uploads _uploads;
    readonly StudioArt _studio;
    readonly PhotoCache _cache;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly Logger _log;
    readonly Action<JournalPage, string?> _navigate;
    readonly TimelineBar _bar;
    readonly KitHeading _eventsTitle;
    readonly KitHeading _statsTitle;
    readonly KitInfo _info;
    readonly Panel _feed;
    readonly KitBreakdown _breakdown;
    readonly KitLabel _empty;
    readonly KitLabel _noEvents;
    readonly Dictionary<string, TimelineRow> _rows = new(StringComparer.Ordinal);
    readonly System.Windows.Forms.Timer _ringTimer;
    IReadOnlyList<RecordEntry> _entries = Array.Empty<RecordEntry>();
    List<TimelineRow> _order = new();
    List<DateTime> _days = new();
    DateTime? _day;
    bool _loaded;
    string? _select;
    TimelineRow? _ringed;

    public TimelineView(Uploads uploads, StudioArt studio, PhotoCache cache, Config config, Action saveConfig, Logger log, Action<JournalPage, string?> navigate)
    {
        _uploads = uploads;
        _studio = studio;
        _cache = cache;
        _config = config;
        _saveConfig = saveConfig;
        _log = log;
        _navigate = navigate;

        _bar = new TimelineBar();
        _bar.Step += Step;
        _eventsTitle = new KitHeading(1.15f) { Text = "Events", AutoSize = false, BackColor = Kit.Body };
        _statsTitle = new KitHeading(1.15f) { Text = "Stats", AutoSize = false, BackColor = Kit.Body };
        _feed = new Panel { AutoScroll = true, BackColor = Kit.Body };
        Kit.DoubleBuffer(_feed);
        Kit.Theme(_feed, "DarkMode_Explorer");
        KitScrollbar.Thin(_feed);
        _feed.Resize += (_, _) => LayRows();
        _breakdown = new KitBreakdown();
        _breakdown.UseIcons(key => ItemArt.Resolve(key, _studio.Current, Kit.ArtOf(_breakdown)));
        _empty = new KitLabel { TextAlign = ContentAlignment.MiddleCenter, ForeColor = Kit.Faint, BackColor = Kit.Body, Text = Nothing, Visible = false };
        _noEvents = new KitLabel { TextAlign = ContentAlignment.TopCenter, ForeColor = Kit.Faint, BackColor = Kit.Body, Text = NoEvents, Visible = false };
        Controls.Add(_feed);
        Controls.Add(_noEvents);
        Controls.Add(_breakdown);
        Controls.Add(_eventsTitle);
        Controls.Add(_statsTitle);
        _info = new KitInfo("Days come from what the game sent and from the log it keeps in its save.");
        Controls.Add(_info);
        _info.Beside(_eventsTitle);
        Controls.Add(_empty);
        Controls.Add(_bar);
        _cache.Ready += RepaintRows;
        _ringTimer = new System.Windows.Forms.Timer { Interval = (int)RingFor.TotalMilliseconds };
        _ringTimer.Tick += (_, _) =>
        {
            _ringTimer.Stop();
            if (_ringed is not null)
                _ringed.Ringed = false;
            _ringed = null;
        };
        Kit.Follow(this, () =>
        {
            PerformLayout();
            LayRows();
            Invalidate(true);
        });
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        _bar.Bounds = new Rectangle(0, 0, Width, _bar.Height);
        var top = _bar.Bottom;
        _empty.Bounds = new Rectangle(0, top, Width, Math.Max(0, Height - top));
        var stats = Math.Min(S(StatsWidth), Width / 2);
        var gap = S(ColumnGap);
        var left = Math.Max(0, Width - stats - gap);
        foreach (var heading in new[] { _eventsTitle, _statsTitle })
            heading.Padding = new Padding(S(4), S(10), 0, heading.Padding.Bottom);
        var title = _eventsTitle.Font.Height + _eventsTitle.Padding.Vertical;
        _eventsTitle.Bounds = new Rectangle(0, top, left, title);
        _statsTitle.Bounds = new Rectangle(left + gap, top, stats, title);
        var below = top + title;
        var height = Math.Max(0, Height - below);
        _feed.Bounds = new Rectangle(0, below, left, height);
        _noEvents.Bounds = new Rectangle(0, below + S(24), left, Math.Max(0, height - S(24)));
        _breakdown.Bounds = new Rectangle(left + gap, below, stats, height);
    }

    public override void Leaving() => _info.Close();

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_empty.Visible)
            return;
        var x = _statsTitle.Left - S(ColumnGap) / 2;
        using var rule = new Pen(Kit.Band);
        e.Graphics.DrawLine(rule, x, _bar.Bottom + S(8), x, Height - S(8));
    }

    void RepaintRows()
    {
        if (!Visible)
            return;
        foreach (var row in _rows.Values)
            if (row.Visible)
                row.Invalidate();
    }

    public void Select(string? select)
    {
        if (select is null)
            return;
        _select = select;
        if (_loaded)
            ApplySelect();
    }

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries)
    {
        var previous = _day;
        var newest = _days.Count == 0 ? (DateTime?)null : _days[^1];
        _entries = entries;
        _days = entries.Select(e => e.Time.Date).Distinct().Order().ToList();
        if (!_loaded || _day is null || !_days.Contains(_day.Value))
            _day = _days.Count == 0 ? null : _days.Contains(DateTime.Today) ? DateTime.Today : _days[^1];
        else if (_day == newest && _days[^1] > newest)
            _day = _days[^1];
        var first = !_loaded;
        _loaded = true;
        ShowDay(!first && _day == previous, first || _day != previous);
        if (_select is not null)
            ApplySelect();
    }

    void ApplySelect()
    {
        var select = _select;
        _select = null;
        if (select is not null && select.StartsWith("day:", StringComparison.Ordinal))
        {
            var day = _entries.FirstOrDefault(e => e.Kind == EntryKind.Day && e.Key == select);
            if (day is null)
                return;
            _day = day.Time.Date;
            ShowDay(false, true);
            return;
        }
        var entry = _entries.FirstOrDefault(e => e.Kind != EntryKind.Day && (e.Key == select || e.Upload == select));
        if (entry is null)
            return;
        _day = entry.Time.Date;
        ShowDay(false);
        if (!_rows.TryGetValue(entry.Key, out var row))
            return;
        _feed.ScrollControlIntoView(row);
        if (_ringed is not null)
            _ringed.Ringed = false;
        _ringed = row;
        row.Ringed = true;
        _ringTimer.Stop();
        _ringTimer.Start();
    }

    void Step(int direction)
    {
        if (_day is not { } day)
            return;
        var index = _days.IndexOf(day) + direction;
        if (index < 0 || index >= _days.Count)
            return;
        _day = _days[index];
        ShowDay(false, true);
    }

    void ShowDay(bool keepScroll, bool toBottom = false)
    {
        var any = _entries.Count > 0;
        _empty.Visible = !any;
        _empty.BringToFront();
        foreach (var part in new Control[] { _eventsTitle, _statsTitle, _feed, _breakdown, _info })
            part.Visible = any;
        Invalidate();
        var day = _day;
        var events = day is null ? new List<RecordEntry>() : _entries
            .Where(e => e.Kind != EntryKind.Day && e.Time.Date == day)
            .OrderBy(e => e.Time)
            .ThenBy(e => e.Key, StringComparer.Ordinal)
            .ToList();
        var record = day is null ? null : _entries.FirstOrDefault(e => e.Kind == EntryKind.Day && e.Time.Date == day)?.Record;
        var index = day is null ? -1 : _days.IndexOf(day.Value);
        _bar.Show(day, index > 0, index >= 0 && index < _days.Count - 1);
        _breakdown.Show(record);
        _noEvents.Visible = any && events.Count == 0;
        if (_noEvents.Visible)
            _noEvents.BringToFront();
        var atBottom = AtBottom();
        var scroll = -_feed.AutoScrollPosition.Y;
        var keys = events.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        _feed.SuspendLayout();
        foreach (var (key, stale) in _rows.Where(r => !keys.Contains(r.Key)).ToList())
        {
            _rows.Remove(key);
            _feed.Controls.Remove(stale);
            if (ReferenceEquals(stale, _ringed))
                _ringed = null;
            stale.Dispose();
        }
        foreach (var entry in events)
        {
            if (!_rows.TryGetValue(entry.Key, out var row))
            {
                row = new TimelineRow(_cache, id => _studio.Current?.Medal(id)?.Bitmap);
                row.SaveRequested += Save;
                row.EditRequested += Edit;
                row.CopyRequested += Copy;
                _rows[entry.Key] = row;
                _feed.Controls.Add(row);
            }
            row.Show(entry, _studio.Current is not null);
        }
        _order = events.Select(e => _rows[e.Key]).ToList();
        _feed.ResumeLayout(false);
        LayRows();
        if (keepScroll && !toBottom && !atBottom)
            _feed.AutoScrollPosition = new Point(0, scroll);
        else
            ScrollToBottom();
    }

    bool AtBottom() => -_feed.AutoScrollPosition.Y + _feed.ClientSize.Height >= _feed.DisplayRectangle.Height - S(4);

    void ScrollToBottom()
    {
        if (_order.Count > 0)
            _feed.AutoScrollPosition = new Point(0, _feed.DisplayRectangle.Height);
    }

    void LayRows()
    {
        if (_order.Count == 0)
            return;
        var width = Math.Max(0, _feed.Width - SystemInformation.VerticalScrollBarWidth);
        var y = 0;
        var offset = _feed.AutoScrollPosition.Y;
        _feed.SuspendLayout();
        foreach (var row in _order)
        {
            var height = row.Measure(width);
            row.Phase = y;
            row.Bounds = new Rectangle(0, y + offset, width, height);
            y += height;
        }
        _feed.AutoScrollMinSize = new Size(0, y);
        _feed.ResumeLayout(true);
    }

    public override void ArtChanged()
    {
        var ready = _studio.Current is not null;
        foreach (var row in _rows.Values)
            row.ArtReady(ready);
    }

    Bitmap? Shot(RecordEntry entry, TimelineRow row)
    {
        var file = entry.Upload is { } id ? _uploads.Find(id)?.File : null;
        var shot = file is null || !File.Exists(file) ? null : RecordPhoto.Decode(file);
        if (shot is null)
            row.Say("screenshot unavailable");
        return shot;
    }

    void Save(TimelineRow row, RecordEntry entry)
    {
        using var shot = Shot(entry, row);
        if (shot is null)
            return;
        var said = PhotoExport.Save(FindForm(), shot, entry, PhotoExport.Saved(entry, shot.Size, _log), _studio.Current, _config, _saveConfig, _log);
        if (said is not null && !row.IsDisposed)
            row.Say(said);
    }

    void Edit(TimelineRow row, RecordEntry entry) => _navigate(JournalPage.Studio, entry.Upload);

    void Copy(TimelineRow row, RecordEntry entry)
    {
        using var shot = Shot(entry, row);
        if (shot is null)
            return;
        row.Say(PhotoExport.Copy(shot, entry, PhotoExport.Saved(entry, shot.Size, _log), _studio.Current, _log));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cache.Ready -= RepaintRows;
            _ringTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}

public sealed class TimelineBar : Control
{
    const int BarHeight = 48;

    readonly KitIconButton _previous;
    readonly KitIconButton _next;
    string _date = "";

    public event Action<int>? Step;

    public TimelineBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _previous = new KitIconButton(KitGlyph.Previous, "Earlier day") { BackColor = Kit.Body, Enabled = false };
        _previous.Click += (_, _) => Step?.Invoke(-1);
        _next = new KitIconButton(KitGlyph.Next, "Later day") { BackColor = Kit.Body, Enabled = false };
        _next.Click += (_, _) => Step?.Invoke(1);
        Controls.Add(_previous);
        Controls.Add(_next);
        Height = LogicalToDeviceUnits(BarHeight);
        Kit.Follow(this, () =>
        {
            Height = LogicalToDeviceUnits(BarHeight);
            PerformLayout();
            Invalidate();
        });
    }

    int S(int value) => LogicalToDeviceUnits(value);

    Font DateFont => Kit.Bold(Kit.BodySize * 1.25f, this);

    public void Show(DateTime? day, bool earlier, bool later)
    {
        _date = day is { } shown ? When.Long(shown) : "";
        _previous.Enabled = earlier;
        _next.Enabled = later;
        PerformLayout();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        _previous.Location = new Point(0, (Height - _previous.Height) / 2);
        _next.Location = new Point(_previous.Right + S(2), (Height - _next.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        var x = _next.Right + S(12);
        var room = Math.Max(0, Width - S(8) - x);
        var dateWidth = Math.Min(room, Kit.MeasureText(_date, DateFont, Size.Empty, flags).Width + 1);
        Kit.DrawText(g, _date, DateFont, new Rectangle(x, 0, dateWidth, Height), Kit.Text, flags);
        if (_date.Length == 0)
            return;
        using var rule = new Pen(Kit.Band);
        g.DrawLine(rule, 0, Height - 1, Width, Height - 1);
    }
}
