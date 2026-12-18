using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed class SplashForm : Form
{
    const int LayeredStyle = 0x80000;
    const int ToolWindowStyle = 0x80;
    const int Alpha = 2;
    const double FadeIn = 0.45;
    const double Hold = 1.0;
    const double FadeOut = 0.35;

    readonly Bitmap _logo;
    readonly bool _ownsLogo;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Stopwatch _clock = new();
    readonly int _side;

    public SplashForm(Bitmap? crest)
    {
        _ownsLogo = crest is null;
        _logo = crest ?? Icon.ExtractIcon(Environment.ProcessPath!, 0, 256)?.ToBitmap() ?? SystemIcons.Application.ToBitmap();
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        _side = (int)Math.Round(260 * DeviceDpi / 96.0);
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(screen.Left + (screen.Width - _side) / 2, screen.Top + (screen.Height - _side) / 2, _side, _side);
        _timer.Tick += (_, _) => Frame();
        Shown += (_, _) =>
        {
            _clock.Start();
            _timer.Start();
            Frame();
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= LayeredStyle | ToolWindowStyle;
            return parameters;
        }
    }

    static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);

    void Frame()
    {
        var t = _clock.Elapsed.TotalSeconds;
        if (t >= FadeIn + Hold + FadeOut)
        {
            _timer.Stop();
            Close();
            return;
        }
        var opacity = t < FadeIn ? EaseOut(t / FadeIn) : t > FadeIn + Hold ? 1 - EaseOut((t - FadeIn - Hold) / FadeOut) : 1;
        var scale = 0.94 + 0.06 * EaseOut(Clamp(t / (FadeIn + 0.25)));
        var glow = Clamp(t / FadeIn) * (0.8 + 0.2 * Math.Sin(t * 3));

        using var frame = new Bitmap(_side, _side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            var centre = _side / 2f;
            var radius = _side * 0.46f;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(centre - radius, centre - radius, radius * 2, radius * 2);
                using var brush = new PathGradientBrush(path)
                {
                    CenterColor = Color.FromArgb((int)(70 * glow), Kit.Gold),
                    SurroundColors = new[] { Color.FromArgb(0, Kit.Gold) }
                };
                g.FillPath(brush, path);
            }
            var size = _side * 0.6f * (float)scale;
            var fit = Math.Min(size / _logo.Width, size / _logo.Height);
            var w = _logo.Width * fit;
            var h = _logo.Height * fit;
            g.DrawImage(_logo, centre - w / 2, centre - h / 2, w, h);
        }
        Present(frame, (byte)(255 * Clamp(opacity)));
    }

    void Present(Bitmap frame, byte opacity)
    {
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = frame.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(memory, bitmap);
        try
        {
            var size = new Size(frame.Width, frame.Height);
            var source = Point.Empty;
            var target = Location;
            var blend = new Blend { Op = 0, Flags = 0, Constant = opacity, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref target, ref size, memory, ref source, 0, ref blend, Alpha);
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        if (_ownsLogo)
            _logo.Dispose();
        base.OnFormClosed(e);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend
    {
        public byte Op;
        public byte Flags;
        public byte Constant;
        public byte Format;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point pptDst, ref Size psize, IntPtr hdcSrc, ref Point pptSrc, int crKey, ref Blend pblend, int dwFlags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);
}
