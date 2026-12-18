using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class StudioGallery : ScrollableControl
{
    const int TileWidth = 256;
    const int TileHeight = 144;
    const int Gap = 14;
    const int HeaderGap = 10;
    const string Nothing = "No screenshots yet";

    readonly PhotoCache _cache;
    readonly List<(Rectangle Bounds, RecordEntry Entry)> _tiles = new();
    readonly List<(Rectangle Bounds, string Text)> _headers = new();
    IReadOnlyList<RecordEntry> _entries = Array.Empty<RecordEntry>();
    readonly KitStrip _strip;
    int _focus;
    RecordEntry? _growing;
    Bitmap? _growImage;
    Rectangle _growFrom;
    Rectangle _growTo;
    double _grown;

    public event Action<RecordEntry, Rectangle>? Opened;

    public StudioGallery(PhotoCache cache)
    {
        _cache = cache;
        _strip = new KitStrip(this, HitAt, Pick, () => _growing is null);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        AutoScroll = true;
        TabStop = true;
        Kit.Theme(this, "DarkMode_Explorer");
        KitScrollbar.Thin(this);
        cache.Ready += Repaint;
    }

    int S(int value) => LogicalToDeviceUnits(value);

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Waiting
    {
        get => _waiting;
        set
        {
            _waiting = value;
            Invalidate();
        }
    }

    string? _waiting;

    Font TextFont => Kit.Regular(Kit.BodySize, this);
    Font HeaderFont => Kit.Bold(Kit.BodySize * 1.15f, this);

    void Repaint()
    {
        if (Visible)
            Invalidate();
    }

    public void Show(IReadOnlyList<RecordEntry> entries)
    {
        var focused = _focus >= 0 && _focus < _entries.Count ? _entries[_focus].Key : null;
        _entries = entries;
        var again = focused is null ? -1 : entries.ToList().FindIndex(e => e.Key == focused);
        _focus = Math.Max(0, again);
        Relayout();
    }

    public void Relayout()
    {
        Lay();
        Invalidate();
    }

    void Lay()
    {
        _tiles.Clear();
        _headers.Clear();
        var width = ClientSize.Width;
        var gap = S(Gap);
        var tileWidth = S(TileWidth);
        var cell = tileWidth + gap;
        var columns = Math.Max(1, (width - gap) / cell);
        var y = gap;
        foreach (var day in _entries.GroupBy(e => e.Time.Date))
        {
            _headers.Add((new Rectangle(gap, y, Math.Max(0, width - gap * 2), HeaderFont.Height), When.Long(day.Key)));
            y += HeaderFont.Height + S(HeaderGap);
            var column = 0;
            foreach (var entry in day)
            {
                if (column == columns)
                {
                    column = 0;
                    y += CellHeight + gap;
                }
                _tiles.Add((new Rectangle(gap + column * cell, y, tileWidth, S(TileHeight)), entry));
                column++;
            }
            y += CellHeight + gap * 2;
        }
        AutoScrollMinSize = new Size(0, _entries.Count == 0 ? 0 : y);
    }

    int CellHeight => S(TileHeight) + S(6) + TextFont.Height;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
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

    public void BeginGrow(RecordEntry entry, Rectangle from, Rectangle to)
    {
        _growImage?.Dispose();
        var cached = _cache.Get(entry, S(TileWidth), out _);
        _growImage = cached is null ? null : new Bitmap(cached);
        _growing = entry;
        _growFrom = from;
        _growTo = to;
        _grown = 0;
        Invalidate();
    }

    public void GrowTo(double share)
    {
        _grown = share;
        Invalidate();
    }

    public void EndGrow()
    {
        _growing = null;
        _growImage?.Dispose();
        _growImage = null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        if (_entries.Count == 0)
        {
            Kit.DrawText(g, Nothing, TextFont, ClientRectangle, Kit.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        var offset = AutoScrollPosition.Y;
        var view = new Rectangle(0, -offset, ClientSize.Width, ClientSize.Height);
        var state = g.Save();
        g.TranslateTransform(0, offset);
        foreach (var (bounds, text) in _headers)
            if (bounds.IntersectsWith(view))
                Kit.DrawText(g, text, HeaderFont, bounds, Kit.Text, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        for (var i = 0; i < _tiles.Count; i++)
        {
            var (tile, entry) = _tiles[i];
            var cell = new Rectangle(tile.X, tile.Y, tile.Width, CellHeight);
            if (!cell.IntersectsWith(view))
                continue;
            PaintTile(g, tile, entry);
            var time = When.Time(entry.Time);
            var timeWidth = Kit.MeasureText(time, TextFont, Size.Empty, flags).Width + 1;
            var line = new Rectangle(tile.X, tile.Bottom + S(6), tile.Width, TextFont.Height);
            Kit.DrawText(g, entry.Text, TextFont, new Rectangle(line.X, line.Y, Math.Max(0, line.Width - timeWidth - S(8)), line.Height), Kit.Text, flags);
            Kit.DrawText(g, time, TextFont, new Rectangle(line.Right - timeWidth, line.Y, timeWidth, line.Height), Kit.Time, flags);
            if (i == _strip.Hover || (Focused && i == _focus))
            {
                using var ring = new Pen(Kit.Rim, S(2)) { DashStyle = i == _strip.Hover ? DashStyle.Solid : DashStyle.Dot };
                g.DrawRectangle(ring, tile.X - 1, tile.Y - 1, tile.Width + 1, tile.Height + 1);
            }
        }
        g.Restore(state);
        if (_growing is not null)
            PaintGrow(g);
    }

    void PaintTile(Graphics g, Rectangle tile, RecordEntry entry)
    {
        var shot = _cache.Get(entry, tile.Width, out var photo);
        if (shot is not null)
        {
            var scale = Math.Max(tile.Width / (float)shot.Width, tile.Height / (float)shot.Height);
            var w = tile.Width / scale;
            var h = tile.Height / scale;
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(shot, tile, new RectangleF((shot.Width - w) / 2, (shot.Height - h) / 2, w, h), GraphicsUnit.Pixel);
            g.Restore(state);
        }
        else
        {
            using (var fill = new SolidBrush(Kit.Raised))
                g.FillRectangle(fill, tile);
            if (photo == PhotoState.Missing)
                Kit.DrawText(g, "screenshot unavailable", TextFont, tile, Kit.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        if (entry.Key == _waiting)
        {
            using (var veil = new SolidBrush(Color.FromArgb(180, Kit.Body)))
                g.FillRectangle(veil, tile);
            Kit.DrawText(g, "Reading the game's art…", TextFont, tile, Kit.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    void PaintGrow(Graphics g)
    {
        var eased = (float)_grown;
        using (var fade = new SolidBrush(Color.FromArgb((int)Math.Round(255 * eased), Kit.Body)))
            g.FillRectangle(fade, ClientRectangle);
        var rect = new Rectangle(
            (int)Math.Round(_growFrom.X + (_growTo.X - _growFrom.X) * eased),
            (int)Math.Round(_growFrom.Y + (_growTo.Y - _growFrom.Y) * eased),
            (int)Math.Round(_growFrom.Width + (_growTo.Width - _growFrom.Width) * eased),
            (int)Math.Round(_growFrom.Height + (_growTo.Height - _growFrom.Height) * eased));
        if (_growImage is null || rect.Width <= 0 || rect.Height <= 0)
            return;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.DrawImage(_growImage, rect);
        g.Restore(state);
    }

    int HitAt(Point point)
    {
        var at = new Point(point.X, point.Y - AutoScrollPosition.Y);
        return _tiles.FindIndex(t => t.Bounds.Contains(at));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
    }

    void Pick(int hit)
    {
        _focus = hit;
        OpenTile(hit);
    }

    void OpenTile(int index)
    {
        var (bounds, entry) = _tiles[index];
        Opened?.Invoke(entry, new Rectangle(bounds.X, bounds.Y + AutoScrollPosition.Y, bounds.Width, bounds.Height));
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_tiles.Count == 0 || _growing is not null)
            return;
        var current = _tiles[Math.Clamp(_focus, 0, _tiles.Count - 1)].Bounds;
        int Nearest(Func<Rectangle, bool> test, Func<Rectangle, int> distance)
        {
            var best = -1;
            var bestDistance = int.MaxValue;
            for (var i = 0; i < _tiles.Count; i++)
            {
                if (!test(_tiles[i].Bounds))
                    continue;
                var d = distance(_tiles[i].Bounds);
                if (d < bestDistance)
                {
                    best = i;
                    bestDistance = d;
                }
            }
            return best;
        }
        var next = e.KeyCode switch
        {
            Keys.Left => Math.Max(0, _focus - 1),
            Keys.Right => Math.Min(_tiles.Count - 1, _focus + 1),
            Keys.Down => Nearest(b => b.Y > current.Y, b => (b.Y - current.Y) * 4 + Math.Abs(b.X - current.X)),
            Keys.Up => Nearest(b => b.Y < current.Y, b => (current.Y - b.Y) * 4 + Math.Abs(b.X - current.X)),
            _ => _focus
        };
        if (e.KeyCode == Keys.Enter)
        {
            OpenTile(Math.Clamp(_focus, 0, _tiles.Count - 1));
            return;
        }
        if (next < 0 || next == _focus)
            return;
        _focus = next;
        var tile = _tiles[next].Bounds;
        var top = -AutoScrollPosition.Y;
        if (tile.Y - S(Gap) < top)
            AutoScrollPosition = new Point(0, tile.Y - S(Gap) - HeaderFont.Height - S(HeaderGap));
        else if (tile.Bottom + CellHeight - tile.Height + S(Gap) > top + ClientSize.Height)
            AutoScrollPosition = new Point(0, tile.Y + CellHeight + S(Gap) - ClientSize.Height);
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cache.Ready -= Repaint;
            _growImage?.Dispose();
        }
        base.Dispose(disposing);
    }
}
