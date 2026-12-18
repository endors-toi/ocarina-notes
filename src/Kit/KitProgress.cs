using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.ExceptionServices;

namespace OcarinaNotes;

public sealed class KitProgress : KitModal
{
    const int BarHeight = 16;

    readonly Track _bar;
    readonly KitLabel _status;
    readonly System.Windows.Forms.Timer _march = new() { Interval = 50 };
    Func<Action<int, int, string?>, object?>? _work;
    object? _result;
    Exception? _failure;
    bool _running;

    KitProgress(string heading, string text)
    {
        ControlBox = false;
        var band = Band(heading, Wrap);
        var body = Body(text, Wrap, new Padding(16, 12, 16, 4));

        _bar = new Track
        {
            Size = new Size(Wrap, BarHeight),
            Margin = new Padding(16, 10, 16, 4),
            Indeterminate = true
        };
        _status = new KitLabel
        {
            Text = "Starting…",
            AutoSize = true,
            MaximumSize = new Size(Wrap, 0),
            ForeColor = Kit.Faint,
            Margin = new Padding(16, 4, 16, 14)
        };

        Stack(band, body, _bar, _status);

        _march.Tick += (_, _) =>
        {
            _bar.Phase += 0.015f;
            if (_bar.Phase >= 1)
                _bar.Phase -= 1;
            _bar.Invalidate();
        };
        Shown += (_, _) =>
        {
            _march.Start();
            _running = true;
            Task.Run(() =>
            {
                try
                {
                    _result = _work!(ReportFromWorker);
                }
                catch (Exception e)
                {
                    _failure = e;
                }
                _running = false;
                try
                {
                    BeginInvoke(Close);
                }
                catch (InvalidOperationException)
                {
                }
            });
        };
    }

    public static T Run<T>(IWin32Window? owner, string heading, string text, Func<Action<int, int, string?>, T> work)
    {
        using var dialog = new KitProgress(heading, text);
        dialog._work = report => work(report);
        dialog.ShowModal(owner);
        if (dialog._failure is { } failure)
            ExceptionDispatchInfo.Capture(failure).Throw();
        return (T)dialog._result!;
    }

    void ReportFromWorker(int done, int total, string? detail)
    {
        if (IsDisposed)
            return;
        try
        {
            BeginInvoke(() => Report(done, total, detail));
        }
        catch (InvalidOperationException)
        {
        }
    }

    void Report(int done, int total, string? detail)
    {
        if (total > 0)
        {
            _march.Stop();
            _bar.Indeterminate = false;
            var fraction = Math.Clamp(done / (float)total, 0, 1);
            _bar.Fraction = fraction;
            var percent = $"{Math.Round(fraction * 100)}%";
            _status.Text = detail is null ? percent : $"{percent} · {detail}";
        }
        else
        {
            _bar.Indeterminate = true;
            _march.Start();
            _status.Text = detail ?? "Working…";
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_running)
            e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _march.Stop();
        _march.Dispose();
        base.OnFormClosed(e);
    }

    sealed class Track : Control
    {
        float _fraction;
        bool _indeterminate;

        public Track()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Kit.Body;
            AccessibleRole = AccessibleRole.ProgressBar;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Indeterminate
        {
            get => _indeterminate;
            set
            {
                if (_indeterminate == value)
                    return;
                _indeterminate = value;
                Invalidate();
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float Phase { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float Fraction
        {
            get => _fraction;
            set
            {
                var clamped = Math.Clamp(value, 0, 1);
                if (Math.Abs(clamped - _fraction) < 1e-4f)
                    return;
                _fraction = clamped;
                AccessibleDescription = $"{Math.Round(_fraction * 100)} %";
                Invalidate();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(Kit.Body);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new RectangleF(0, 0, Width, Height);
            using (var path = Kit.Pill(track))
            using (var fill = new SolidBrush(Kit.Band))
                g.FillPath(fill, path);
            var filled = track;
            if (Indeterminate)
            {
                var segment = track.Width / 3;
                var x = Phase * (track.Width - segment);
                filled = new RectangleF(x, 0, segment, Height);
            }
            else
            {
                if (_fraction <= 0)
                    return;
                filled = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * _fraction), track.Height);
            }
            using (var path = Kit.Pill(filled))
            using (var fill = new SolidBrush(Kit.TabSelected))
                g.FillPath(fill, path);
        }
    }
}
