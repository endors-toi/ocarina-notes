using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public sealed class TodayPanel : OverviewPanel
{
    const int CellLeast = 92;
    const int TileGap = 8;
    const int MedalHeight = 40;
    const int MedalGap = 6;

    readonly Action<string?> _open;
    (long Enemies, long Rupees, long Places, long Deaths) _counts;
    TimeSpan _played;
    bool _spoke;
    bool _compact;
    DateTime? _last;
    string? _lastEntry;
    IReadOnlyList<Bitmap> _medals = Array.Empty<Bitmap>();

    public TodayPanel(Logger log, Action<string?> open) : base("Today", log) => _open = open;

    string? Opens => Quieted ? _lastEntry : null;

    public void ShowDay(long enemies, long rupees, long places, long deaths, bool spoke, DateTime? last, string? lastEntry)
    {
        _counts = (enemies, rupees, places, deaths);
        _spoke = spoke;
        _last = last;
        _lastEntry = lastEntry;
        Invalidate();
    }

    public void ShowPlayed(TimeSpan played)
    {
        if (PlayClock.Text(played) == PlayClock.Text(_played) && (played > TimeSpan.Zero) == (_played > TimeSpan.Zero))
            return;
        _played = played;
        Invalidate();
    }

    public void ShowMedals(IReadOnlyList<Bitmap> medals)
    {
        _medals = medals;
        Invalidate();
    }

    bool Quieted => !_spoke && _played <= TimeSpan.Zero;

    (string Value, string Long, string Brief, bool Some)[] Figures()
    {
        static string Count(long n) => n.ToString("#,0", CultureInfo.CurrentCulture);
        var (enemies, rupees, places, deaths) = _counts;
        return new[]
        {
            (PlayClock.Text(_played), "played", "played", _played > TimeSpan.Zero),
            (Count(places), places == 1 ? "place visited" : "places visited", places == 1 ? "place" : "places", places > 0),
            (Count(rupees), rupees == 1 ? "rupee collected" : "rupees collected", rupees == 1 ? "rupee" : "rupees", rupees > 0),
            (Count(enemies), enemies == 1 ? "enemy defeated" : "enemies defeated", enemies == 1 ? "enemy" : "enemies", enemies > 0),
            (Count(deaths), deaths == 1 ? "death" : "deaths", deaths == 1 ? "death" : "deaths", deaths > 0)
        };
    }

    Font Numeral => Kit.Number(Kit.BodySize * 1.3f, this);

    Font Label => Kit.Regular(Kit.BodySize * 0.85f, this);

    Font Date => Kit.Bold(Kit.BodySize, this);

    int Columns(int width) => width >= S(CellLeast) * 5 + S(TileGap) * 4 ? 5 : width >= S(CellLeast) * 3 + S(TileGap) * 2 ? 3 : 2;

    int TileHeight => S(8) * 2 + Numeral.Height + Label.Height;

    int GridHeight(int width)
    {
        var rows = (5 + Columns(width) - 1) / Columns(width);
        return rows * TileHeight + (rows - 1) * S(TileGap);
    }

    string LastText => Quieted && _last is { } time ? $"Last played {When.Relative(time)}" : "";

    public int PreferredHeight(int width)
    {
        var body = Kit.Regular(Kit.BodySize, this);
        return Date.Height + S(10) + GridHeight(width) + (LastText.Length > 0 ? S(8) + body.Height : 0) + (_medals.Count > 0 ? S(10) + S(MedalHeight) : 0);
    }

    public int CompactHeight => Kit.Regular(Kit.BodySize, this).Height;

    public void Compact(bool compact)
    {
        if (_compact == compact)
            return;
        _compact = compact;
        Invalidate();
    }

    protected override void PaintPanel(Graphics g)
    {
        var figures = Figures();
        var opens = Opens;
        if (_compact)
        {
            var font = Kit.Regular(Kit.BodySize, this);
            var date = When.Short(DateTime.Now);
            var parts = figures.Where(f => f.Some).Select(f => $"{f.Value} {f.Brief}").ToList();
            var line = parts.Count == 0 ? "Nothing from the game today yet" : $"{date} · {string.Join(" · ", parts)}";
            if (parts.Count == 0 && LastText.Length > 0)
                line = $"{line} · {LastText}";
            Fitted(g, line, font, new Rectangle(0, Math.Max(0, (Height - font.Height) / 2), Width, font.Height), Kit.Muted);
            Act(new Rectangle(0, 0, Width, Height), () => _open(opens));
            return;
        }
        var day = When.Long(DateTime.Now);
        if (Measure(day, Date) > Width)
            day = When.Short(DateTime.Now);
        Kit.DrawText(g, day, Date, new Rectangle(0, 0, Width, Date.Height), Kit.Text, Plain);
        var y = Date.Height + S(10);
        PaintFigures(g, figures, opens, y, Columns(Width));
        y += GridHeight(Width);
        if (LastText.Length > 0)
        {
            var body = Kit.Regular(Kit.BodySize, this);
            y += S(8);
            Fitted(g, LastText, body, new Rectangle(0, y, Width, body.Height), Kit.Muted);
            y += body.Height;
        }
        y += S(10);
        var medal = S(MedalHeight);
        if (_medals.Count == 0 || y + medal > Height)
            return;
        var mx = 0;
        foreach (var bitmap in _medals)
        {
            var w = (int)Math.Round(bitmap.Width * medal / (float)bitmap.Height);
            if (mx + w > Width)
                break;
            DrawFit(g, bitmap, new Rectangle(mx, y, w, medal));
            mx += w + S(MedalGap);
        }
    }

    void PaintFigures(Graphics g, (string Value, string Long, string Brief, bool Some)[] figures, string? opens, int y, int columns)
    {
        var gap = S(TileGap);
        var width = (Width - gap * (columns - 1)) / columns;
        var height = TileHeight;
        var numeral = Numeral;
        var label = Label;
        for (var i = 0; i < figures.Length; i++)
        {
            var (value, longLabel, brief, some) = figures[i];
            var bounds = new Rectangle(i % columns * (width + gap), y + i / columns * (height + gap), width, height);
            var hovered = Hovered(bounds);
            Tile(g, bounds, hovered);
            var x = bounds.X + S(10);
            var room = Math.Max(0, bounds.Right - S(6) - x);
            var top = bounds.Y + (bounds.Height - numeral.Height - label.Height) / 2;
            Fitted(g, value, numeral, new Rectangle(x, top, room, numeral.Height), hovered ? Kit.Gold : some ? Kit.Rim : Kit.Plain);
            Fitted(g, Measure(longLabel, label) <= room ? longLabel : brief, label, new Rectangle(x, top + numeral.Height, room, label.Height), Kit.Muted);
            Act(bounds, () => _open(opens));
        }
    }
}
