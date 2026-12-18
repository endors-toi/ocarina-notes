using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public sealed class MelodyGallery : KitScrollView
{
    const int CardLeast = 250;
    const int CardGap = 12;
    const int TabPad = 14;
    const int Inset = 10;
    const int IconSize = 30;
    const int LinkGap = 16;
    static readonly string[] EditableLinks = { "Play along", "Rename", "Export", "Delete" };

    readonly StudioArt _studio;
    readonly Dictionary<string, int> _pages = new(StringComparer.Ordinal);
    IReadOnlyList<GallerySection> _sections = Array.Empty<GallerySection>();
    string _unopened = Quests.Unopened;
    int _tab;

    readonly Action<Melody> _listen;
    readonly Action<Melody> _along;
    readonly Action<Melody> _rename;
    readonly Action<Melody> _export;
    readonly Action<Melody> _delete;

    public MelodyGallery(StudioArt studio, Action<Melody> listen, Action<Melody> along, Action<Melody> rename, Action<Melody> export, Action<Melody> delete)
    {
        _studio = studio;
        _listen = listen;
        _along = along;
        _rename = rename;
        _export = export;
        _delete = delete;
    }

    public void Show(IReadOnlyList<GallerySection> sections, string unopened)
    {
        _sections = sections;
        _unopened = unopened;
        Relayout();
    }

    void Page(string key, int direction, int count)
    {
        var shown = SheetPainter.Shown;
        var page = Math.Clamp(_pages.GetValueOrDefault(key) + direction * shown, 0, Math.Max(0, count - shown));
        _pages[key] = page;
        Invalidate();
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_sections.Count == 0)
            return 0;
        var body = Kit.Regular(Kit.BodySize, this);
        var tabFont = Kit.Bold(Kit.BodySize, this);
        var tabHeight = tabFont.Height + S(10);
        var x = 0;
        _tab = Math.Clamp(_tab, 0, _sections.Count - 1);
        for (var i = 0; i < _sections.Count; i++)
        {
            var title = _sections[i].Title;
            var tab = new Rectangle(x, 0, Kit.MeasureText(title, tabFont, Size.Empty, Line).Width + S(TabPad) * 2, tabHeight);
            if (g is not null)
            {
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Kit.Rounded(tab, S(6)))
                using (var fill = new SolidBrush(i == _tab ? Kit.TabSelected : Hovered(tab) ? Kit.Tab : Kit.Button))
                    g.FillPath(fill, path);
                g.SmoothingMode = smoothing;
                Kit.DrawText(g, title, tabFont, tab, Kit.Text, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            var index = i;
            Act(g, tab, () =>
            {
                _tab = index;
                Relayout();
            });
            x = tab.Right + S(6);
        }
        var section = _sections[_tab];
        var right = width;
        foreach (var (text, act) in (section.Actions ?? Array.Empty<(string, Action)>()).Reverse())
        {
            var size = Kit.MeasureText(text, tabFont, Size.Empty, Line);
            var bounds = new Rectangle(right - size.Width - S(2), (tabHeight - tabFont.Height) / 2, size.Width + S(2), tabFont.Height);
            Draw(g, text, tabFont, bounds, Hovered(bounds) ? Kit.Gold : Kit.Rim);
            Act(g, bounds, act);
            right = bounds.Left - S(LinkGap);
        }
        if (section.Note.Length > 0)
            Draw(g, section.Note, body, new Rectangle(x + S(12), (tabHeight - body.Height) / 2, Math.Max(0, right - x - S(12)), body.Height), Kit.Faint);
        var y = tabHeight + S(14);
        if (section.Items.Count == 0)
        {
            Draw(g, section.Empty, body, new Rectangle(0, y, width, body.Height), Kit.Faint);
            return y + body.Height;
        }
        return Cards(g, section.Items, y, width);
    }

    int Cards(Graphics? g, IReadOnlyList<GalleryItem> items, int top, int width)
    {
        var gap = S(CardGap);
        var inset = S(Inset);
        var columns = Math.Max(1, (width + gap) / (S(CardLeast) + gap));
        var cardWidth = Math.Max(1, (width - gap * (columns - 1)) / columns);
        var sheetHeight = SheetPainter.HeightFor(Math.Max(1, cardWidth - inset * 2));
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var icon = S(IconSize);
        var head = Math.Max(icon, bold.Height + S(2) + small.Height);
        var captionHeight = small.Height * 2;
        var linkWidth = (string[] texts) => texts.Sum(t => Kit.MeasureText(t, bold, Size.Empty, Line).Width + S(2)) + S(LinkGap) * (texts.Length - 1);
        var linkRows = items.Any(e => e.Editable) && linkWidth(EditableLinks) > cardWidth - inset * 2 ? 2 : 1;
        var linkLine = bold.Height + S(4);
        var cardHeight = inset + sheetHeight + S(8) + head + S(6) + captionHeight + S(8) + bold.Height + linkLine * (linkRows - 1) + inset;
        var art = _studio.Current;
        var bottom = top;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var melody = item.Melody;
            var card = new Rectangle(i % columns * (cardWidth + gap), top + i / columns * (cardHeight + gap), cardWidth, cardHeight);
            bottom = card.Bottom;
            Tile(g, card);
            var y = card.Y + inset;
            var sheet = new Rectangle(card.X + inset, y, cardWidth - inset * 2, sheetHeight);
            if (g is not null)
            {
                var offset = Math.Clamp(_pages.GetValueOrDefault(melody.Key), 0, Math.Max(0, melody.Notes.Count - SheetPainter.Shown));
                var state = new SheetState
                {
                    Notes = melody.Sequence,
                    Bends = melody.Bends,
                    Offset = offset,
                    Title = item.Hidden ? _unopened : $"{MessageNames.Highlight}{melody.Title}{MessageNames.Highlight}",
                    Hidden = item.Hidden,
                    Paged = true
                };
                var hits = SheetPainter.Paint(g, sheet, state, art);
                var key = melody.Key;
                var count = melody.Notes.Count;
                if (!hits.Previous.IsEmpty)
                    Act(g, hits.Previous, () => Page(key, -1, count));
                if (!hits.Next.IsEmpty)
                    Act(g, hits.Next, () => Page(key, 1, count));
            }
            y += sheetHeight + S(8);
            var iconBox = new Rectangle(card.X + inset, y + (head - icon) / 2, icon, icon);
            if (g is not null)
            {
                if (melody.Icon >= 0 && art?.Stamp(StudioArt.SongFamily, $"OcarinaMelodyIcon_{melody.Icon:00}") is { } stamp)
                    Fit(g, stamp.Bitmap, iconBox, !item.Hidden && (melody.Kind != MelodyKind.ScoreBook || item.Learned || item.Status.Length == 0));
                else
                    JournalArt.PlainDiamond(g, new PointF(iconBox.X + iconBox.Width / 2f, iconBox.Y + iconBox.Height / 2f), item.Playable ? Kit.Rim : Kit.Plain);
            }
            var textX = iconBox.Right + S(10);
            var textWidth = Math.Max(0, card.Right - inset - textX);
            if (item.Playable)
            {
                var play = new Rectangle(card.Right - inset - head, y, head, head);
                PlayButton(g, play);
                Act(g, play, () => _listen(melody));
                textWidth = Math.Max(0, play.Left - S(8) - textX);
            }
            var nameTop = y + (head - bold.Height - S(2) - small.Height) / 2;
            Draw(g, item.Hidden ? _unopened : melody.Title, bold, new Rectangle(textX, nameTop, textWidth, bold.Height), item.Hidden ? Kit.Plain : Kit.Text);
            if (item.Status.Length > 0)
                Draw(g, item.Status, small, new Rectangle(textX, nameTop + bold.Height + S(2), textWidth, small.Height), item.Learned ? Kit.Rim : Kit.Faint);
            y += head + S(6);
            if (!item.Hidden && melody.Caption is { Length: > 0 } caption && g is not null)
                Kit.DrawText(g, caption, small, new Rectangle(card.X + inset, y, cardWidth - inset * 2, captionHeight), Kit.Muted,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            y += captionHeight + S(8);
            var x = card.X + inset;
            void Link(string text, Action act)
            {
                var size = Kit.MeasureText(text, bold, Size.Empty, Line);
                if (x > card.X + inset && x + size.Width + S(2) > card.Right - inset)
                {
                    x = card.X + inset;
                    y += linkLine;
                }
                var bounds = new Rectangle(x, y, size.Width + S(2), bold.Height);
                Draw(g, text, bold, bounds, Hovered(bounds) ? Kit.Gold : Kit.Rim);
                Act(g, bounds, act);
                x = bounds.Right + S(LinkGap);
            }
            if (item.Playable)
                Link("Play along", () => _along(melody));
            if (item.Editable)
            {
                Link("Rename", () => _rename(melody));
                Link("Export", () => _export(melody));
                Link("Delete", () => _delete(melody));
            }
        }
        return bottom;
    }

    void PlayButton(Graphics? g, Rectangle bounds)
    {
        if (g is null)
            return;
        var hover = Hovered(bounds);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var disc = new RectangleF(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2);
        using (var fill = new SolidBrush(hover ? Kit.HeaderBottom : Kit.Button))
            g.FillEllipse(fill, disc);
        using (var rim = new Pen(hover ? Kit.Gold : Kit.Rim, Math.Max(1.5f, S(2) * 0.75f)))
            g.DrawEllipse(rim, disc);
        var cx = disc.X + disc.Width / 2f + disc.Width * 0.05f;
        var cy = disc.Y + disc.Height / 2f;
        var r = disc.Width * 0.24f;
        using (var arrow = new SolidBrush(hover ? Kit.Gold : Kit.Text))
            g.FillPolygon(arrow, new[] { new PointF(cx - r * 0.8f, cy - r), new PointF(cx + r, cy), new PointF(cx - r * 0.8f, cy + r) });
        g.Restore(state);
    }

    static void Fit(Graphics g, Bitmap bitmap, Rectangle box, bool bright)
    {
        var scale = Math.Min(box.Width / (float)bitmap.Width, box.Height / (float)bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var target = new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        if (bright)
            g.DrawImage(bitmap, target);
        else
        {
            using var dim = new ImageAttributes();
            dim.SetColorMatrix(new ColorMatrix(new[]
            {
                new[] { 0.3f, 0.3f, 0.3f, 0f, 0f },
                new[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                new[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                new[] { 0f, 0f, 0f, 0.35f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f }
            }));
            g.DrawImage(bitmap, Rectangle.Round(target), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, dim);
        }
        g.Restore(state);
    }
}
