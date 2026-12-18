using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public static class SheetPainter
{
    public const int Width = 1880;
    public const int Height = 800;
    public const int Shown = 8;
    public static readonly RectangleF StaffClip = new(-690, -202, 1380, 440);
    public static readonly Color TitleColour = Color.FromArgb(0x4B, 0x37, 0x2D);
    public static readonly Color NameColour = Color.FromArgb(0xC0, 0x13, 0x0B);
    static readonly int[] StaffLines = { -104, -44, 16, 76, 136 };
    const int FirstSlot = -362;
    const int SlotStep = 130;
    const int NoteSize = 98;
    const int ShadowDrop = 4;
    const int BurstSize = 140;
    const int FailureSize = 220;
    const int TitleY = -203;
    const float TitleEm = 58;
    const float TitleRoom = 1500;
    const float PageEm = 34;
    const float CountEm = 56;
    const float PlainLetterEm = 50;
    const int StaffLeft = -670;
    const int StaffRight = 668;
    const int PageY = 258;
    const int PageX = 540;
    const int ArrowSize = 26;
    const int CountRight = 700;
    const int CountY = -232;
    const float PendingAlpha = 0.35f;
    const float MissAlpha = 0.22f;
    public const int StreamHeight = 100;
    static readonly RectangleF ClefCell = RectangleF.FromLTRB(-680, -196, -440, 228);
    const int TileRight = 560;
    const int StreamPad = 16;
    const int ClefFade = 40;
    const int TailFade = 180;
    const float GlowAlpha = 0.3f;
    const float BendHalf = 18;
    const float BendRise = 11;
    const float BendGap = 6;
    const float BendStep = 13;
    const float BendStroke = 7;
    const float BendFull = 0.9f;

    public static float SlotX(float slot) => FirstSlot + SlotStep * slot;

    public static Rectangle StreamStrip(Rectangle bounds, int height)
    {
        var h = Math.Min(bounds.Height, height);
        return new Rectangle(bounds.X, bounds.Y + (bounds.Height - h) / 2, bounds.Width, Math.Max(0, h));
    }

    public static int StreamSlots(Rectangle strip)
    {
        if (strip.Height <= 0)
            return 1;
        var k = strip.Height / ClefCell.Height;
        var room = strip.Width / k - ClefCell.Width - StreamPad - TailFade / 2f;
        return Math.Max(1, (int)Math.Floor(room / SlotStep));
    }

    public static void PaintStream(Graphics g, Rectangle strip, SheetState state, StudioAssets? assets, Color back)
    {
        if (strip.Width <= 0 || strip.Height <= 0)
            return;
        var art = assets?.Sheet;
        var k = strip.Height / ClefCell.Height;
        var clef = new Rectangle(strip.X, strip.Y, (int)Math.Round(ClefCell.Width * k), strip.Height);
        var band = Rectangle.FromLTRB(clef.Right, strip.Y, strip.Right, strip.Bottom);
        if (band.Width <= 0)
            return;
        var saved = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var size = new Size((int)Math.Round(Width * k), (int)Math.Round(Height * k));
        if (art?.Base(size) is { } basis)
        {
            var bk = basis.Width / (float)Width;
            RectangleF Source(float left, float top, float right, float bottom) =>
                RectangleF.FromLTRB((left + Width / 2f) * bk, (top + Height / 2f) * bk, (right + Width / 2f) * bk, (bottom + Height / 2f) * bk);
            using var wrap = new ImageAttributes();
            wrap.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(basis, new PointF[] { clef.Location, new(clef.Right, clef.Top), new(clef.Left, clef.Bottom) },
                Source(ClefCell.Left, ClefCell.Top, ClefCell.Right, ClefCell.Bottom), GraphicsUnit.Pixel, wrap);
            var tile = Source(ClefCell.Right, ClefCell.Top, TileRight, ClefCell.Bottom);
            var tileWidth = Math.Max(1, (int)Math.Round((TileRight - ClefCell.Right) * k));
            using (var pair = new Bitmap(tileWidth * 2, band.Height, PixelFormat.Format32bppPArgb))
            {
                using (var pg = Graphics.FromImage(pair))
                {
                    pg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    pg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    pg.DrawImage(basis, new PointF[] { new(0, 0), new(tileWidth, 0), new(0, band.Height) }, tile, GraphicsUnit.Pixel, wrap);
                    pg.DrawImage(basis, new PointF[] { new(tileWidth * 2, 0), new(tileWidth, 0), new(tileWidth * 2, band.Height) }, tile, GraphicsUnit.Pixel, wrap);
                }
                using var paper = new TextureBrush(pair, WrapMode.Tile);
                paper.TranslateTransform(band.X, band.Y);
                g.FillRectangle(paper, band);
            }
        }
        else
        {
            using (var paper = new SolidBrush(Kit.Parchment))
            {
                g.FillRectangle(paper, clef);
                g.FillRectangle(paper, band);
            }
            using var pen = new Pen(Color.FromArgb(170, Kit.InkLine), Math.Max(1, 5 * k));
            foreach (var line in StaffLines)
            {
                var y = strip.Y + (line - ClefCell.Top) * k;
                g.DrawLine(pen, clef.X + (StaffLeft - ClefCell.Left) * k, y, band.Right, y);
            }
        }
        Fade(g, new RectangleF(clef.X, clef.Y, ClefFade * k, clef.Height), back, true);
        if (state.Miss > 0)
            using (var flash = new SolidBrush(Color.FromArgb((int)(state.Miss * MissAlpha * 255), SheetArt.MissColour)))
                g.FillRectangle(flash, band);
        if (state.Glow > 0)
            using (var light = new SolidBrush(Color.FromArgb((int)(state.Glow * GlowAlpha * 255), SheetArt.GlowColour)))
                g.FillRectangle(light, band);
        var shown = StreamSlots(strip);
        for (var i = 0; i < state.Notes.Count; i++)
        {
            var slot = i - state.Offset;
            if (slot <= -1 || slot >= shown)
                continue;
            var alpha = slot < 0 ? Math.Max(0, 1 + slot * 2) : slot > shown - 1 ? shown - slot : 1f;
            var mark = state.Marks is { } marks && i < marks.Count ? marks[i] : NoteMark.Idle;
            if (mark == NoteMark.Pending)
                alpha *= PendingAlpha;
            if (alpha <= 0.01f)
                continue;
            var note = state.Notes[i];
            var cx = band.X + (StreamPad + SlotStep / 2f + slot * SlotStep) * k;
            var cy = strip.Y + (NoteTable.StaffY(note) - ClefCell.Top) * k;
            if (mark == NoteMark.Lit)
            {
                var burst = BurstSize * k;
                var box = new RectangleF(cx - burst / 2, cy - burst / 2, burst, burst);
                if (art?.Burst is { } glow)
                    Faded(g, glow, box, alpha);
                else
                    using (var ring = new Pen(Color.FromArgb((int)(alpha * 200), SheetArt.BurstColour), Math.Max(1, 12 * k)))
                        g.DrawEllipse(ring, box.X + burst * 0.2f, box.Y + burst * 0.2f, burst * 0.6f, burst * 0.6f);
            }
            Disc(g, art, note, mark == NoteMark.Lit, cx, cy, NoteSize * k, alpha);
            Bend(g, state.Bends, i, cx, cy, k, alpha);
            if (mark == NoteMark.Missed)
            {
                var failureSize = FailureSize * k;
                var box = new RectangleF(cx - failureSize / 2, cy - failureSize / 2, failureSize, failureSize);
                if (art?.Failure is { } failure)
                    Faded(g, failure, box, alpha);
                else
                    using (var cross = new Pen(Color.FromArgb((int)(alpha * 220), SheetArt.MissColour), Math.Max(1, 10 * k)))
                    {
                        g.DrawLine(cross, cx - failureSize / 4, cy - failureSize / 4, cx + failureSize / 4, cy + failureSize / 4);
                        g.DrawLine(cross, cx + failureSize / 4, cy - failureSize / 4, cx - failureSize / 4, cy + failureSize / 4);
                    }
            }
        }
        Fade(g, new RectangleF(band.Right - TailFade * k, band.Y, TailFade * k, band.Height), back, false);
        g.Restore(saved);
    }

    static void Fade(Graphics g, RectangleF area, Color back, bool fromLeft)
    {
        if (area.Width <= 0 || area.Height <= 0)
            return;
        var edge = Color.FromArgb(255, back);
        var clear = Color.FromArgb(0, back);
        var brushArea = RectangleF.Inflate(area, 1, 0);
        using var brush = new LinearGradientBrush(brushArea, fromLeft ? edge : clear, fromLeft ? clear : edge, LinearGradientMode.Horizontal);
        g.FillRectangle(brush, area);
    }

    public static Rectangle Fit(Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return Rectangle.Empty;
        var scale = Math.Min(bounds.Width / (float)Width, bounds.Height / (float)Height);
        var w = (int)Math.Floor(Width * scale);
        var h = (int)Math.Floor(Height * scale);
        return new Rectangle(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
    }

    public static int HeightFor(int width) => (int)Math.Round(width * Height / (float)Width);

    public static SheetHits Paint(Graphics g, Rectangle bounds, SheetState state, StudioAssets? assets)
    {
        var sheet = Fit(bounds);
        if (sheet.IsEmpty)
            return new SheetHits(sheet, Rectangle.Empty, Rectangle.Empty);
        var art = assets?.Sheet;
        var k = sheet.Width / (float)Width;
        float X(float u) => sheet.X + (u + Width / 2f) * k;
        float Y(float v) => sheet.Y + (v + Height / 2f) * k;
        var saved = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (art?.Base(sheet.Size) is { } back)
            g.DrawImageUnscaled(back, sheet.Location);
        else
        {
            PlainPaper(g, sheet);
            PlainStaff(g, sheet);
        }
        if (state.Miss > 0)
        {
            if (art?.Miss is { } miss)
                Faded(g, miss, sheet, state.Miss * MissAlpha);
            else
                using (var flash = new SolidBrush(Color.FromArgb((int)(state.Miss * MissAlpha * 120), SheetArt.MissColour)))
                    g.FillRectangle(flash, sheet);
        }
        if (!state.Hidden)
            for (var i = 0; i < state.Notes.Count; i++)
            {
                var slot = i - state.Offset;
                if (slot <= -1 || slot >= Shown)
                    continue;
                var alpha = slot < 0 ? Math.Max(0, 1 + slot * 2) : slot > Shown - 1 ? Shown - slot : 1f;
                var mark = state.Marks is { } marks && i < marks.Count ? marks[i] : NoteMark.Idle;
                if (mark == NoteMark.Pending)
                    alpha *= PendingAlpha;
                if (alpha <= 0.01f)
                    continue;
                var note = state.Notes[i];
                var cx = X(SlotX(slot));
                var cy = Y(NoteTable.StaffY(note));
                if (mark == NoteMark.Lit)
                {
                    var burst = BurstSize * k;
                    var box = new RectangleF(cx - burst / 2, cy - burst / 2, burst, burst);
                    if (art?.Burst is { } glow)
                        Faded(g, glow, box, alpha);
                    else
                        using (var ring = new Pen(Color.FromArgb((int)(alpha * 200), SheetArt.BurstColour), Math.Max(1, 12 * k)))
                            g.DrawEllipse(ring, box.X + burst * 0.2f, box.Y + burst * 0.2f, burst * 0.6f, burst * 0.6f);
                }
                Disc(g, art, note, mark == NoteMark.Lit, cx, cy, NoteSize * k, alpha);
                Bend(g, state.Bends, i, cx, cy, k, alpha);
                if (mark == NoteMark.Missed)
                {
                    var size = FailureSize * k;
                    var box = new RectangleF(cx - size / 2, cy - size / 2, size, size);
                    if (art?.Failure is { } failure)
                        Faded(g, failure, box, alpha);
                    else
                        using (var cross = new Pen(Color.FromArgb((int)(alpha * 220), SheetArt.MissColour), Math.Max(1, 10 * k)))
                        {
                            g.DrawLine(cross, cx - size / 4, cy - size / 4, cx + size / 4, cy + size / 4);
                            g.DrawLine(cross, cx + size / 4, cy - size / 4, cx - size / 4, cy + size / 4);
                        }
                }
            }
        if (state.Glow > 0)
        {
            if (art?.Glow is { } glow)
                Faded(g, glow, sheet, state.Glow);
            else
                using (var edge = new Pen(Color.FromArgb((int)(state.Glow * 200), SheetArt.GlowColour), Math.Max(2, 14 * k)))
                    g.DrawRectangle(edge, X(StaffClip.Left), Y(StaffClip.Top), StaffClip.Width * k, StaffClip.Height * k);
        }
        Title(g, state.Hidden ? state.Title.Replace(MessageNames.Highlight.ToString(), "") : state.Title, X(0), Y(TitleY), TitleRoom * k, TitleEm * k);
        if (state.Count is { Length: > 0 } count)
        {
            var font = Kit.Number(Points(g, CountEm * k));
            var size = Kit.MeasureText(count, font, Size.Empty, Flags);
            Kit.DrawText(g, count, font, new Point((int)(X(CountRight) - size.Width), (int)(Y(CountY) - size.Height / 2f)), TitleColour, Flags);
        }
        var previous = Rectangle.Empty;
        var next = Rectangle.Empty;
        if (state.Paged && !state.Hidden && state.Notes.Count > Shown)
        {
            var first = Math.Clamp((int)Math.Round(state.Offset), 0, Math.Max(0, state.Notes.Count - 1));
            var last = Math.Min(state.Notes.Count, first + Shown);
            var text = $"{first + 1}–{last} of {state.Notes.Count}";
            var font = Kit.Bold(Points(g, PageEm * k));
            var size = Kit.MeasureText(text, font, Size.Empty, Flags);
            var cx = X(PageX);
            var cy = Y(PageY);
            Kit.DrawText(g, text, font, new Point((int)(cx - size.Width / 2f), (int)(cy - size.Height / 2f)), TitleColour, Flags);
            var arrow = ArrowSize * k;
            var gap = 24 * k;
            var left = new PointF(cx - size.Width / 2f - gap - arrow / 2, cy);
            var right = new PointF(cx + size.Width / 2f + gap + arrow / 2, cy);
            var pad = (int)Math.Ceiling(arrow);
            if (first > 0)
            {
                Arrow(g, left, arrow, true);
                previous = Rectangle.Round(new RectangleF(left.X - pad, left.Y - pad, pad * 2, pad * 2));
            }
            if (last < state.Notes.Count)
            {
                Arrow(g, right, arrow, false);
                next = Rectangle.Round(new RectangleF(right.X - pad, right.Y - pad, pad * 2, pad * 2));
            }
        }
        g.Restore(saved);
        return new SheetHits(sheet, previous, next);
    }

    const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    static float Points(Graphics g, float pixels) => Math.Max(5f, (float)Math.Round(pixels * 72f / g.DpiY * 2, MidpointRounding.AwayFromZero) / 2f);

    static void Title(Graphics g, string title, float cx, float cy, float room, float em)
    {
        if (title.Length == 0)
            return;
        var runs = new List<(string Text, bool Marked)>();
        var marked = false;
        foreach (var part in title.Split(MessageNames.Highlight))
        {
            if (part.Length > 0)
                runs.Add((part, marked));
            marked = !marked;
        }
        var pt = Points(g, em);
        Font font;
        List<int> widths;
        while (true)
        {
            font = Kit.Bold(pt);
            widths = runs.Select(r => Kit.MeasureText(r.Text, font, Size.Empty, Flags).Width).ToList();
            if (widths.Sum() <= room || pt <= 6f)
                break;
            pt -= 0.5f;
        }
        var x = cx - widths.Sum() / 2f;
        var y = cy - font.GetHeight(g) / 2f;
        for (var i = 0; i < runs.Count; i++)
        {
            Kit.DrawText(g, runs[i].Text, font, new Point((int)Math.Round(x), (int)Math.Round(y)), runs[i].Marked ? NameColour : TitleColour, Flags);
            x += widths[i];
        }
    }

    static void Disc(Graphics g, SheetArt? art, OcarinaNote note, bool lit, float cx, float cy, float size, float alpha)
    {
        var box = new RectangleF(cx - size / 2, cy - size / 2, size, size);
        if (ButtonFaces.Style != FaceStyle.Game)
        {
            Faded(g, ButtonFaces.Face(note, lit), box, alpha);
            return;
        }
        var keycap = note is OcarinaNote.L or OcarinaNote.R;
        var shadow = keycap ? art?.KeyShadow : art?.DiscShadow;
        var disc = lit ? art?.LitDiscs.GetValueOrDefault(note) : art?.Discs.GetValueOrDefault(note);
        if (disc is not null)
        {
            if (shadow is not null)
                Faded(g, shadow, new RectangleF(box.X, box.Y + ShadowDrop * size / NoteSize, box.Width, box.Height), alpha);
            Faded(g, disc, box, alpha);
            return;
        }
        var fill = Color.FromArgb((int)(alpha * 255), lit ? SheetArt.LitColour : SheetArt.DiscColour);
        using (var brush = new SolidBrush(fill))
        {
            var inner = RectangleF.Inflate(box, -size * 0.1f, -size * 0.1f);
            if (keycap)
                using (var path = Kit.Rounded(inner, size * 0.18f))
                    g.FillPath(brush, path);
            else
                g.FillEllipse(brush, inner);
        }
        var font = Kit.Bold(Points(g, PlainLetterEm * size / NoteSize));
        var letter = NoteTable.Letter(note);
        var measured = Kit.MeasureText(letter, font, Size.Empty, Flags);
        Kit.DrawText(g, letter, font, new Point((int)(cx - measured.Width / 2f), (int)(cy - measured.Height / 2f)), Color.FromArgb((int)(alpha * 255), SheetArt.LetterColour), Flags);
    }

    static void Bend(Graphics g, IReadOnlyList<float>? bends, int index, float cx, float cy, float k, float alpha)
    {
        if (bends is null || index >= bends.Count || bends[index] == 0)
            return;
        var peak = bends[index];
        var up = peak > 0 ? -1 : 1;
        var count = Math.Abs(peak) >= OcarinaInput.BendMost * BendFull ? 2 : 1;
        using var pen = new Pen(Color.FromArgb((int)(alpha * 255), TitleColour), Math.Max(1, BendStroke * k))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        for (var n = 0; n < count; n++)
        {
            var foot = cy + up * (NoteSize / 2f + BendGap + n * BendStep) * k;
            var tip = foot + up * BendRise * k;
            g.DrawLines(pen, new[] { new PointF(cx - BendHalf * k, foot), new PointF(cx, tip), new PointF(cx + BendHalf * k, foot) });
        }
    }

    static void Arrow(Graphics g, PointF centre, float size, bool left)
    {
        var half = size / 2;
        var points = left
            ? new[] { new PointF(centre.X + half * 0.6f, centre.Y - half), new PointF(centre.X - half * 0.6f, centre.Y), new PointF(centre.X + half * 0.6f, centre.Y + half) }
            : new[] { new PointF(centre.X - half * 0.6f, centre.Y - half), new PointF(centre.X + half * 0.6f, centre.Y), new PointF(centre.X - half * 0.6f, centre.Y + half) };
        using var brush = new SolidBrush(TitleColour);
        g.FillPolygon(brush, points);
    }

    static void Faded(Graphics g, Bitmap bitmap, RectangleF box, float alpha)
    {
        if (alpha >= 0.995f)
        {
            g.DrawImage(bitmap, box);
            return;
        }
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(alpha, 0, 1) });
        var points = new[] { box.Location, new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom) };
        g.DrawImage(bitmap, points, new RectangleF(0, 0, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel, attributes);
    }

    public static void PlainPaper(Graphics g, Rectangle rect)
    {
        var k = rect.Width / (float)Width;
        var paper = RectangleF.Inflate(rect, -40 * k, -40 * k);
        using (var path = Kit.Rounded(paper, 30 * k))
        {
            using (var fill = new SolidBrush(Kit.Parchment))
                g.FillPath(fill, path);
            using var edge = new Pen(Kit.InkLine, Math.Max(1, 8 * k));
            g.DrawPath(edge, path);
        }
    }

    public static void PlainStaff(Graphics g, Rectangle rect)
    {
        var k = rect.Width / (float)Width;
        using var pen = new Pen(Color.FromArgb(170, Kit.InkLine), Math.Max(1, 5 * k));
        foreach (var line in StaffLines)
        {
            var y = rect.Y + (line + Height / 2f) * k;
            g.DrawLine(pen, rect.X + (StaffLeft + Width / 2f) * k, y, rect.X + (StaffRight + Width / 2f) * k, y);
        }
    }
}
