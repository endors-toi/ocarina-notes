using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed class NoticeForm : Form
{
    const int NoActivateStyle = 0x08000000;
    const int ToolWindowStyle = 0x80;
    const int TopMostStyle = 0x8;
    const int CornerPreference = 33;
    const int BorderColour = 34;
    const int RoundCorners = 2;
    const int Wide = 380;
    const int Lane = 42;
    const int DiamondX = 21;
    const int Pad = 14;
    const int ThumbWidth = 112;
    const int ThumbGap = 12;
    const int ThumbCorner = 4;
    const double FadeIn = 0.18;
    const double FadeOut = 0.3;

    readonly Notice _notice;
    readonly TimeSpan? _linger;
    readonly KitIconButton _close;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Stopwatch _clock = new();
    Bitmap? _picture;
    TimeSpan _lingered;
    TimeSpan _last;
    TimeSpan? _leaving;
    bool _hover;

    public NoticeForm(Notice notice, TimeSpan? linger)
    {
        _notice = notice;
        _linger = linger;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Kit.Raised;
        ForeColor = Kit.Text;
        DoubleBuffered = true;
        Opacity = 0;
        Text = notice.Title;
        Cursor = notice.Open is null ? Cursors.Default : Cursors.Hand;
        _close = new KitIconButton(KitGlyph.Close, "Dismiss") { BackColor = Kit.Raised, Visible = false };
        _close.Click += (_, _) => Dismiss();
        Controls.Add(_close);
        Fit();
        Kit.Follow(this, () =>
        {
            Fit();
            Invalidate();
        });
        _timer.Tick += (_, _) => Frame();
        Shown += (_, _) =>
        {
            _clock.Start();
            _timer.Start();
        };
        if (notice.Picture is { } picture)
            LoadPicture(picture);
    }

    public int S(int value) => LogicalToDeviceUnits(value);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= NoActivateStyle | ToolWindowStyle | TopMostStyle;
            return parameters;
        }
    }

    Font KickerFont => Kit.Regular(Kit.BodySize * 0.9f, this);
    Font TitleFont => Kit.Bold(Kit.BodySize * 1.1f, this);
    Font DetailFont => Kit.Regular(Kit.BodySize, this);

    bool HasThumb => _notice.Picture is not null;

    int ThumbHeight => S(ThumbWidth) * 9 / 16;

    int TextLeft => S(Lane);

    int TextRight => Width - S(Pad) - (HasThumb ? S(ThumbWidth) + S(ThumbGap) : 0);

    static TextFormatFlags Wrapped => TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

    static TextFormatFlags Single => TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

    (int Title, int Detail) TextHeights(int width)
    {
        var title = Math.Min(Kit.MeasureText(_notice.Title, TitleFont, new Size(width, 0), Wrapped).Height, TitleFont.Height * 2);
        var detail = _notice.Detail is { } text ? Math.Min(Kit.MeasureText(text, DetailFont, new Size(width, 0), Wrapped).Height, DetailFont.Height * 3) : 0;
        return (title, detail);
    }

    void Fit()
    {
        var width = S(Wide);
        var textWidth = width - S(Lane) - S(Pad) - (HasThumb ? S(ThumbWidth) + S(ThumbGap) : 0);
        var (title, detail) = TextHeights(textWidth);
        var text = KickerFont.Height + S(4) + title + (detail > 0 ? S(3) + detail : 0);
        var content = Math.Max(text, HasThumb ? ThumbHeight : 0);
        Size = new Size(width, content + S(Pad) * 2);
        _close.Location = new Point(Width - _close.Width - S(6), S(6));
    }

    void LoadPicture(Func<Bitmap?> picture)
    {
        var size = new Size(S(ThumbWidth), ThumbHeight);
        Task.Run(() =>
        {
            using var full = picture();
            return full is null ? null : Shrink(full, size);
        }).ContinueWith(made =>
        {
            var bitmap = made.IsCompletedSuccessfully ? made.Result : null;
            if (bitmap is null)
                return;
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed)
                    {
                        bitmap.Dispose();
                        return;
                    }
                    _picture = bitmap;
                    Invalidate();
                });
            }
            catch (InvalidOperationException)
            {
                bitmap.Dispose();
            }
        });
    }

    static Bitmap Shrink(Bitmap full, Size size)
    {
        var bitmap = new Bitmap(size.Width, size.Height);
        using var g = Graphics.FromImage(bitmap);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var scale = Math.Max(size.Width / (float)full.Width, size.Height / (float)full.Height);
        var w = size.Width / scale;
        var h = size.Height / scale;
        g.DrawImage(full, new Rectangle(Point.Empty, size), new RectangleF((full.Width - w) / 2, (full.Height - h) / 2, w, h), GraphicsUnit.Pixel);
        return bitmap;
    }

    void Dismiss()
    {
        _leaving ??= _clock.Elapsed;
    }

    void Frame()
    {
        if (IsDisposed)
            return;
        var now = _clock.Elapsed;
        var step = now - _last;
        _last = now;
        Hover(Bounds.Contains(Cursor.Position));
        if (!_hover && _leaving is null && _linger is { } linger)
        {
            _lingered += step;
            if (_lingered >= linger)
                Dismiss();
        }
        double opacity;
        if (_leaving is { } left)
        {
            var t = (now - left).TotalSeconds / FadeOut;
            if (t >= 1)
            {
                _timer.Stop();
                Close();
                return;
            }
            opacity = Math.Min(Opacity, 1 - t);
        }
        else
            opacity = Math.Min(1, now.TotalSeconds / FadeIn);
        Opacity = Math.Max(0, opacity);
    }

    void Hover(bool hover)
    {
        if (hover == _hover)
            return;
        _hover = hover;
        _close.Visible = hover;
        Border();
    }

    void Border()
    {
        if (!IsHandleCreated)
            return;
        try
        {
            var colour = ColorTranslator.ToWin32(_hover ? Kit.Rim : Kit.Band);
            DwmSetWindowAttribute(Handle, BorderColour, ref colour, sizeof(int));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            var round = RoundCorners;
            DwmSetWindowAttribute(Handle, CornerPreference, ref round, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        Border();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_leaving is not null)
            return;
        if (e.Button == MouseButtons.Left)
            _notice.Open?.Invoke();
        Dismiss();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Raised);
        var art = Kit.ArtOf(this);
        var top = S(Pad);
        var width = TextRight - TextLeft;
        var (title, detail) = TextHeights(width);
        var titleTop = top + KickerFont.Height + S(4);

        KitTimeline.PaintBraidCell(g, new Rectangle(0, 0, S(Lane), Height), 0, this);
        KitTimeline.PaintDiamond(g, new PointF(DiamondX, titleTop + Math.Min(title, TitleFont.Height) / 2f), _notice.Core, art);

        Kit.DrawText(g, _notice.Kicker, KickerFont, new Rectangle(TextLeft, top, width, KickerFont.Height), Kit.Faint, Single);
        Kit.DrawText(g, _notice.Title, TitleFont, new Rectangle(TextLeft, titleTop, width, title), _notice.Gold ? Kit.Gold : Kit.Text, Wrapped);
        if (_notice.Detail is { } text && detail > 0)
            Kit.DrawText(g, text, DetailFont, new Rectangle(TextLeft, titleTop + title + S(3), width, detail), Kit.Muted, Wrapped);

        if (!HasThumb)
            return;
        var thumb = new Rectangle(Width - S(Pad) - S(ThumbWidth), (Height - ThumbHeight) / 2, S(ThumbWidth), ThumbHeight);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(thumb, S(ThumbCorner)))
        {
            if (_picture is { } picture)
            {
                g.SetClip(path);
                g.DrawImage(picture, thumb);
                g.ResetClip();
            }
            else
                using (var fill = new SolidBrush(Kit.Body))
                    g.FillPath(fill, path);
            using var edge = new Pen(Kit.Band);
            g.DrawPath(edge, path);
        }
        g.Restore(state);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        _picture?.Dispose();
        _picture = null;
        base.OnFormClosed(e);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
