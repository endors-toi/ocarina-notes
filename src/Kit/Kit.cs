using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public delegate bool KitRowPainter(DrawListViewSubItemEventArgs e, Rectangle bounds);

public static class Kit
{
    public static readonly Color Body = Color.FromArgb(0x16, 0x11, 0x10);
    public static readonly Color Raised = Color.FromArgb(0x24, 0x20, 0x1B);
    public static readonly Color Band = Color.FromArgb(0x40, 0x3C, 0x34);
    public static readonly Color Frame = Color.FromArgb(0x66, 0x5E, 0x52);
    public static readonly Color Track = Color.FromArgb(0x62, 0x5F, 0x52);
    public static readonly Color HeaderTop = Color.FromArgb(0x29, 0x1B, 0x10);
    public static readonly Color HeaderBottom = Color.FromArgb(0x57, 0x36, 0x1C);
    public static readonly Color Tab = Color.FromArgb(0x7A, 0x55, 0x32);
    public static readonly Color TabSelected = Color.FromArgb(0xA4, 0x72, 0x3D);
    public static readonly Color Button = Color.FromArgb(0x41, 0x36, 0x22);
    public static readonly Color Rim = Color.FromArgb(0xE4, 0xBC, 0x79);
    public static readonly Color Text = Color.FromArgb(0xFF, 0xFF, 0xF8);
    public static readonly Color Muted = Color.FromArgb(0xE7, 0xE4, 0xCD);
    public static readonly Color Time = Color.FromArgb(0xF5, 0xEF, 0xD4);
    public static readonly Color Faint = Color.FromArgb(0xC6, 0xB5, 0x97);
    public static readonly Color Gold = Color.FromArgb(0xFF, 0xDD, 0x38);
    public static readonly Color Plain = Color.FromArgb(0x90, 0x87, 0x78);
    public static readonly Color Off = Color.FromArgb(0x52, 0x4B, 0x42);
    public static Color OffRim => Band;
    public static readonly Color Leaf = Color.FromArgb(0x9C, 0xD0, 0x6A);
    public static readonly Color Alert = Color.FromArgb(0xF0, 0x6A, 0x3C);
    public static readonly Color Braid = Color.FromArgb(0x4B, 0x2F, 0x11);
    public static readonly Color Strip = Color.FromArgb(0x00, 0x00, 0x00);
    public static readonly Color Parchment = Color.FromArgb(0xD8, 0xC4, 0x89);
    public static readonly Color Ink = Color.FromArgb(0x16, 0x0F, 0x0A);
    public static readonly Color InkLine = Color.FromArgb(0x70, 0x4E, 0x23);

    const string BodyFallback = "Segoe UI";
    const string BoldFallback = "Segoe UI Semibold";
    const string NumberFallback = "Segoe UI Semibold";
    const string DisplayFallback = "Segoe UI Semibold";
    const int CaptionColour = 35;
    const int TitleColour = 36;
    const int DarkMode = 20;
    const int LastColumnMinimum = 60;

    const int BandsKept = 24;

    static readonly Dictionary<(string, float), Font> Fonts = new();
    static readonly HashSet<string> GameFaces = new();
    static readonly Dictionary<(KitPiece, int, bool), Bitmap> Tints = new();
    static readonly Dictionary<Bitmap, Bitmap> Trims = new();
    static readonly Dictionary<(KitAssets, Size), Bitmap> Bands = new();
    static Graphics? _measure;

    public static KitAssets? Art { get; private set; }

    public static event Action? Changed;

    public static float BodySize { get; } = SystemFonts.MessageBoxFont?.SizeInPoints ?? 9f;

    public static void Use(KitAssets? assets)
    {
        Art = assets;
        foreach (var tint in Tints.Values)
            tint.Dispose();
        Tints.Clear();
        foreach (var trim in Trims.Values)
            trim.Dispose();
        Trims.Clear();
        ForgetBands();
        Changed?.Invoke();
    }

    public static void Follow(Control control, Action apply)
    {
        void Changed() => apply();
        Kit.Changed += Changed;
        control.Disposed += (_, _) => Kit.Changed -= Changed;
    }

    public static KitAssets? ArtOf(Control? control) => Art;

    public static Font Regular(float size, Control? owner = null) => Face(ArtOf(owner)?.Body, BodyFallback, size);

    public static Font Bold(float size, Control? owner = null) => Face(ArtOf(owner)?.Bold, BoldFallback, size);

    public static Font Number(float size, Control? owner = null) => Face(ArtOf(owner)?.Number, NumberFallback, size);

    public static Font Display(float size, Control? owner = null) => Face(ArtOf(owner)?.Display, DisplayFallback, size);

    public static Font Glyphs(float size, Control? owner = null) => ArtOf(owner)?.Glyphs is { } glyph ? Face(glyph, DisplayFallback, size) : Display(size, owner);

    public static Font Of(FontFamily? family, float size) => family is null ? Bold(size) : Face(family, BoldFallback, size);

    static Font Face(FontFamily? family, string fallback, float size)
    {
        var name = family?.Name ?? fallback;
        var key = (name, (float)Math.Round(size, 2));
        if (Fonts.TryGetValue(key, out var font))
            return font;
        try
        {
            font = family is not null ? new Font(family, key.Item2, FontStyle.Regular, GraphicsUnit.Point) : new Font(fallback, key.Item2, FontStyle.Regular, GraphicsUnit.Point);
        }
        catch (ArgumentException)
        {
            font = new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, key.Item2, FontStyle.Regular, GraphicsUnit.Point);
            family = null;
        }
        Fonts[key] = font;
        if (family is not null)
            GameFaces.Add(font.Name);
        return font;
    }

    public static Font SystemBody => Face(null, BodyFallback, BodySize);

    public static bool IsGameFace(Font? font) => font is not null && GameFaces.Contains(font.Name);

    public static void DrawText(Graphics g, string? text, Font font, Rectangle bounds, Color colour, TextFormatFlags flags)
    {
        if (!IsGameFace(font))
        {
            TextRenderer.DrawText(g, text, font, bounds, colour, flags | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
            return;
        }
        using var format = Format(flags);
        using var brush = new SolidBrush(colour);
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString(text, font, brush, bounds, format);
        g.TextRenderingHint = hint;
    }

    public static void DrawText(Graphics g, string? text, Font font, Point at, Color colour, TextFormatFlags flags = TextFormatFlags.Default)
    {
        if (!IsGameFace(font))
        {
            TextRenderer.DrawText(g, text, font, at, colour, flags | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
            return;
        }
        using var format = Format(flags & ~(TextFormatFlags.HorizontalCenter | TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.Bottom));
        using var brush = new SolidBrush(colour);
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString(text, font, brush, at, format);
        g.TextRenderingHint = hint;
    }

    public static Size MeasureText(string text, Font font, Size proposed, TextFormatFlags flags)
    {
        if (!IsGameFace(font))
            return TextRenderer.MeasureText(text, font, proposed, flags);
        _measure ??= Graphics.FromHwnd(IntPtr.Zero);
        _measure.TextRenderingHint = TextRenderingHint.AntiAlias;
        if (text.Length == 0)
            return new Size(0, (int)Math.Ceiling(font.GetHeight(_measure)));
        using var format = Format(flags);
        var size = (flags & TextFormatFlags.WordBreak) != 0 && proposed.Width > 0
            ? _measure.MeasureString(text, font, proposed.Width, format)
            : _measure.MeasureString(text, font, PointF.Empty, format);
        return new Size((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
    }

    public static RectangleF InkBounds(Graphics g, string text, Font font)
    {
        if (text.Length == 0)
            return RectangleF.Empty;
        using var path = new GraphicsPath();
        using var format = Format(TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        path.AddString(text, font.FontFamily, (int)font.Style, font.SizeInPoints * g.DpiY / 72f, PointF.Empty, format);
        return path.GetBounds();
    }

    static StringFormat Format(TextFormatFlags flags)
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags = (format.FormatFlags | StringFormatFlags.MeasureTrailingSpaces) & ~(StringFormatFlags.NoClip | StringFormatFlags.LineLimit);
        if ((flags & TextFormatFlags.WordBreak) == 0)
            format.FormatFlags |= StringFormatFlags.NoWrap;
        format.Trimming = (flags & TextFormatFlags.PathEllipsis) != 0 ? StringTrimming.EllipsisPath
            : (flags & TextFormatFlags.EndEllipsis) != 0 ? StringTrimming.EllipsisCharacter : StringTrimming.None;
        format.Alignment = (flags & TextFormatFlags.HorizontalCenter) != 0 ? StringAlignment.Center : (flags & TextFormatFlags.Right) != 0 ? StringAlignment.Far : StringAlignment.Near;
        format.LineAlignment = (flags & TextFormatFlags.VerticalCenter) != 0 ? StringAlignment.Center : (flags & TextFormatFlags.Bottom) != 0 ? StringAlignment.Far : StringAlignment.Near;
        format.HotkeyPrefix = (flags & TextFormatFlags.NoPrefix) != 0 ? HotkeyPrefix.None : HotkeyPrefix.Show;
        return format;
    }

    static void Smooth(Control control)
    {
        switch (control)
        {
            case Label label:
                label.UseCompatibleTextRendering = true;
                break;
            case ButtonBase button:
                button.UseCompatibleTextRendering = true;
                break;
        }
        control.ControlAdded += (_, e) =>
        {
            if (e.Control is { } child)
                Smooth(child);
        };
        foreach (Control child in control.Controls)
            Smooth(child);
    }

    public static Bitmap? Piece(KitAssets? art, string name) => art?.Piece(name)?.Bitmap;

    public static Rectangle Opaque(KitAssets? art, string name) => art?.Piece(name)?.Opaque ?? Rectangle.Empty;

    public static Bitmap? Tinted(KitAssets? art, string name, Color colour)
    {
        if (art?.Piece(name) is not { } piece)
            return null;
        var multiply = piece.Mask is null;
        var key = (piece, colour.ToArgb(), multiply);
        if (Tints.TryGetValue(key, out var known))
            return known;
        var source = piece.Bitmap;
        var width = source.Width;
        var height = source.Height;
        var pixels = new byte[width * height * 4];
        var read = source.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(read.Scan0 + y * read.Stride, pixels, y * width * 4, width * 4);
        }
        finally
        {
            source.UnlockBits(read);
        }
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (multiply)
            {
                pixels[i] = (byte)(pixels[i] * colour.B / 255);
                pixels[i + 1] = (byte)(pixels[i + 1] * colour.G / 255);
                pixels[i + 2] = (byte)(pixels[i + 2] * colour.R / 255);
            }
            else
            {
                pixels[i] = colour.B;
                pixels[i + 1] = colour.G;
                pixels[i + 2] = colour.R;
            }
            pixels[i + 3] = (byte)(pixels[i + 3] * colour.A / 255);
        }
        var tinted = KitArt.ToBitmap(pixels, width, height);
        Tints[key] = tinted;
        return tinted;
    }

    public static Bitmap? Trimmed(KitAssets? art, string name, Color colour)
    {
        if (Tinted(art, name, colour) is not { } tinted)
            return null;
        if (Trims.TryGetValue(tinted, out var known))
            return known;
        var opaque = Opaque(art, name);
        var trimmed = opaque.Width > 0 && opaque.Height > 0 ? tinted.Clone(opaque, tinted.PixelFormat) : tinted;
        Trims[tinted] = trimmed;
        return trimmed;
    }

    public static void Apply(Form form)
    {
        form.BackColor = Body;
        form.ForeColor = Text;
        form.Font = Regular(BodySize, form);
        Smooth(form);
        if (form.IsHandleCreated)
            TitleBar(form);
        form.HandleCreated += (_, _) => TitleBar(form);
    }

    static void TitleBar(Form form)
    {
        try
        {
            var on = 1;
            DwmSetWindowAttribute(form.Handle, DarkMode, ref on, sizeof(int));
            var caption = ColorTranslator.ToWin32(HeaderTop);
            DwmSetWindowAttribute(form.Handle, CaptionColour, ref caption, sizeof(int));
            var text = ColorTranslator.ToWin32(Text);
            DwmSetWindowAttribute(form.Handle, TitleColour, ref text, sizeof(int));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    public static void Theme(Control control, string theme)
    {
        void Set()
        {
            try
            {
                SetWindowTheme(control.Handle, theme, null);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
            }
        }
        if (control.IsHandleCreated)
            Set();
        control.HandleCreated += (_, _) => Set();
    }

    public static void PaintBand(Graphics g, Rectangle r, KitAssets? art, int step = 0)
    {
        if (r.Width <= 0 || r.Height <= 0)
            return;
        var header = Piece(art, KitArt.Header);
        if (header is null || art!.HeaderRow < 0)
        {
            using var gradient = new LinearGradientBrush(new Rectangle(r.X, r.Y - 1, r.Width, r.Height + 2), HeaderTop, HeaderBottom, LinearGradientMode.Vertical);
            g.FillRectangle(gradient, r);
            return;
        }
        var size = step > 0 ? new Size(Math.Max(step, r.Width / step * step), Math.Max(4, r.Height / 4 * 4)) : r.Size;
        var band = BandImage(art, header, size);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(band, r, 0, 0, band.Width, band.Height, GraphicsUnit.Pixel);
        g.Restore(state);
    }

    static Bitmap BandImage(KitAssets art, Bitmap header, Size size)
    {
        if (Bands.TryGetValue((art, size), out var known))
            return known;
        if (Bands.Count >= BandsKept)
        {
            (KitAssets, Size) oldest = default;
            var found = false;
            foreach (var key in Bands.Keys)
            {
                oldest = key;
                found = true;
                break;
            }
            if (found)
            {
                Bands[oldest].Dispose();
                Bands.Remove(oldest);
            }
        }
        var band = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(band))
        {
            g.Clear(Body);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var scale = size.Width / (float)header.Width;
            var top = size.Height - (art.HeaderRow + 1) * scale;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            if (top > 0)
            {
                if (art.HeaderStrip is { } strip)
                    g.DrawImage(strip, new Rectangle(0, 0, size.Width, (int)Math.Ceiling(top) + 1), 0, 0, strip.Width, strip.Height, GraphicsUnit.Pixel, attributes);
                else
                    using (var fill = new SolidBrush(HeaderTop))
                        g.FillRectangle(fill, 0, 0, size.Width, top + 1);
            }
            g.DrawImage(header, new RectangleF(0, top, size.Width, header.Height * scale));
        }
        Bands[(art, size)] = band;
        return band;
    }

    static void ForgetBands()
    {
        foreach (var band in Bands.Values)
            band.Dispose();
        Bands.Clear();
    }

    public static int BandEdge(KitAssets? art, int width)
    {
        if (Piece(art, KitArt.Header) is not { } header || art!.HeaderRow < 0 || art.HeaderEdge < 0 || width <= 0)
            return 0;
        return (int)Math.Ceiling((art.HeaderRow + 1 - art.HeaderEdge) * width / (float)header.Width);
    }

    public static int BandSide(KitAssets? art, int width)
    {
        if (Piece(art, KitArt.Header) is not { } header || art!.HeaderEdge < 0 || art.HeaderSide < art.HeaderEdge || width <= 0)
            return 0;
        return (int)Math.Round((art.HeaderSide - art.HeaderEdge) * width / (float)header.Width);
    }

    public static void Banded(Control container)
    {
        var padding = container.Padding;
        void Reserve()
        {
            var bottom = padding.Bottom + BandEdge(ArtOf(container), container.ClientSize.Width);
            if (container.Padding.Bottom != bottom)
                container.Padding = new Padding(padding.Left, padding.Top, padding.Right, bottom);
        }
        void Watch(Control child)
        {
            DoubleBuffer(child);
            child.LocationChanged += (_, _) => child.Invalidate(true);
            child.SizeChanged += (_, _) => child.Invalidate(true);
        }
        container.Paint += (_, e) => PaintBand(e.Graphics, container.ClientRectangle, ArtOf(container));
        container.Resize += (_, _) =>
        {
            Reserve();
            container.Invalidate(true);
        };
        container.ControlAdded += (_, e) =>
        {
            if (e.Control is { } child)
                Watch(child);
        };
        foreach (Control child in container.Controls)
            Watch(child);
        Follow(container, () =>
        {
            Reserve();
            container.Invalidate(true);
        });
        DoubleBuffer(container);
        Reserve();
    }

    public static void DoubleBuffer(Control control)
    {
        typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(control, true);
    }

    public static void Style(ListView list, KitRowPainter? painter = null)
    {
        list.OwnerDraw = true;
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Body;
        list.ForeColor = Text;
        DoubleBuffer(list);
        Theme(list, "DarkMode_Explorer");
        KitScrollbar.Thin(list);
        list.Font = SystemBody;
        void Rows()
        {
            var height = Math.Min(256, ListFont(list).Height + 10);
            if (list.SmallImageList is { } current && current.ImageSize.Height == height)
                return;
            list.SmallImageList = new ImageList { ImageSize = new Size(1, height) };
            list.Invalidate();
        }
        Rows();
        list.ParentChanged += (_, _) => Rows();
        Follow(list, Rows);
        void Fill()
        {
            if (list.Columns.Count == 0 || !list.IsHandleCreated)
                return;
            var others = 0;
            for (var i = 0; i < list.Columns.Count - 1; i++)
                others += list.Columns[i].Width;
            var width = Math.Max(LastColumnMinimum, list.ClientSize.Width - others);
            if (list.Columns[^1].Width != width)
                list.Columns[^1].Width = width;
        }
        list.ClientSizeChanged += (_, _) => Fill();
        list.HandleCreated += (_, _) => Fill();
        list.DrawColumnHeader += (_, e) =>
        {
            using (var fill = new SolidBrush(Tab))
                e.Graphics.FillRectangle(fill, e.Bounds);
            using (var edge = new Pen(Body))
                e.Graphics.DrawLine(edge, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
            var text = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 10), e.Bounds.Height);
            DrawText(e.Graphics, e.Header?.Text ?? "", Bold(BodySize, list), text, Faint,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        list.DrawItem += (_, e) => e.DrawDefault = false;
        list.DrawSubItem += (_, e) =>
        {
            if (e.Item is null)
                return;
            var x = e.Item.Bounds.X;
            for (var i = 0; i < e.ColumnIndex && i < list.Columns.Count; i++)
                x += list.Columns[i].Width;
            var width = e.ColumnIndex < list.Columns.Count ? list.Columns[e.ColumnIndex].Width : e.Bounds.Width;
            var bounds = new Rectangle(x, e.Bounds.Y, width, e.Bounds.Height);
            if (painter is not null && painter(e, bounds))
                return;
            PaintCell(e.Graphics, bounds, e.Item.Selected, e.ColumnIndex == 0 ? Text : Muted, e.SubItem?.Text ?? "", ListFont(list));
        };
    }

    public static Font ListFont(ListView list) => Regular(BodySize, list);

    public static void PaintCell(Graphics g, Rectangle bounds, bool selected, Color colour, string text, Font font)
    {
        using (var fill = new SolidBrush(selected ? HeaderBottom : Body))
            g.FillRectangle(fill, bounds);
        var inner = new Rectangle(bounds.X + 6, bounds.Y, Math.Max(0, bounds.Width - 10), bounds.Height);
        DrawText(g, text, font, inner, colour,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    public static void Style(ToolTip tip, Control? owner = null)
    {
        const int pad = 6;
        tip.OwnerDraw = true;
        tip.BackColor = Raised;
        tip.ForeColor = Text;
        tip.Popup += (_, e) =>
        {
            var text = e.AssociatedControl is { } c ? tip.GetToolTip(c) ?? "" : "";
            if (text.Length == 0 && Shown.TryGetValue(tip, out var shown))
                text = shown;
            var size = MeasureText(text, Regular(BodySize, owner), new Size(600, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            e.ToolTipSize = new Size(size.Width + pad * 2 + 2, size.Height + pad * 2 + 2);
        };
        tip.Draw += (_, e) =>
        {
            using (var fill = new SolidBrush(Raised))
                e.Graphics.FillRectangle(fill, e.Bounds);
            using (var edge = new Pen(Frame))
                e.Graphics.DrawRectangle(edge, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            var inner = new Rectangle(e.Bounds.X + pad + 1, e.Bounds.Y + pad + 1, e.Bounds.Width - pad * 2 - 2, e.Bounds.Height - pad * 2 - 2);
            DrawText(e.Graphics, e.ToolTipText, Regular(BodySize, owner), inner, Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        };
    }

    static readonly Dictionary<ToolTip, string> Shown = new();

    public static void ShowTip(ToolTip tip, string text, IWin32Window window, int x, int y)
    {
        Shown[tip] = text;
        tip.Show(text, window, x, y);
    }

    public static void Forget(ToolTip tip) => Shown.Remove(tip);

    public static GraphicsPath Pill(RectangleF r)
    {
        var path = new GraphicsPath();
        var d = Math.Min(r.Height, r.Width);
        path.AddArc(r.Left, r.Top, d, d, 90, 180);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 180);
        path.CloseFigure();
        return path;
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Control? FocusedIn(IWin32Window? owner)
    {
        Control? at = owner as Control;
        while (at is ContainerControl { ActiveControl: { } inner })
            at = inner;
        return at is Form ? null : at;
    }

    public static void GiveBack(Control? opener)
    {
        if (opener is { IsDisposed: false, Enabled: true, Visible: true, CanFocus: true } && opener is not TextBoxBase)
            opener.Focus();
    }

    public static void PaintCheck(Graphics g, RectangleF box, Color? colour = null)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(colour ?? Gold, Math.Max(1.5f, box.Width * 0.13f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(box.Left + box.Width * 0.22f, box.Top + box.Height * 0.52f),
            new PointF(box.Left + box.Width * 0.42f, box.Top + box.Height * 0.72f),
            new PointF(box.Left + box.Width * 0.78f, box.Top + box.Height * 0.30f)
        });
        g.SmoothingMode = smoothing;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);
}
