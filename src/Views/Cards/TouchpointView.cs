using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class TouchpointView : JournalView
{
    public const float Blur = 21f;
    public const float Drop = CardMotion.ShadowDrop * 0.6f;
    public const int Inset = 12;
    const int Row = 40;
    const float Lift = 6f;
    const float Grow = 1.04f;

    readonly AmiiboView _view;
    readonly CardMotion _motion = new();
    readonly CardClock _clock;
    Rectangle _takeOff;
    Rectangle _figure;
    int? _shownModel;
    bool _over;
    bool _hoverTakeOff;
    bool _hoverFigure;
    bool _press;
    bool _dragged;
    Point _pressAt;
    PointF _cursor;
    string? _message;

    public TouchpointView(AmiiboView view)
    {
        _view = view;
        _clock = new CardClock(this, dt =>
        {
            _motion.Step(dt);
            return !_motion.Still;
        });
    }

    float D => DeviceDpi / 96f;

    Rectangle ReaderRect()
    {
        var pad = S(Inset);
        return new Rectangle(pad, pad, Math.Max(0, Width - pad * 2), Math.Max(0, Height - pad * 2 - S(Row) - S(8)));
    }

    Rectangle FigureRect()
    {
        var reader = ReaderRect();
        var height = Math.Max(0, reader.Height - S(14));
        var width = Math.Min(reader.Width, (int)Math.Round(height * CardArt.Width / CardArt.Height));
        height = (int)Math.Round(width * CardArt.Height / CardArt.Width);
        return new Rectangle(reader.X + (reader.Width - width) / 2, reader.Bottom - height - S(6), width, height);
    }

    internal float CardScale => FigureRect().Height / CardArt.Height;

    internal RectangleF FigureOnScreen()
    {
        var rect = FigureRect();
        return rect.Height <= 0 || !IsHandleCreated ? RectangleF.Empty : RectangleToScreen(rect);
    }

    internal CardStart? Launch(int model)
    {
        var rect = FigureRect();
        if (rect.Height <= 0 || !IsHandleCreated)
            return null;
        var mine = _shownModel == model;
        var scale = mine ? _motion.Scale : 1f;
        var pos = mine ? _motion.Pos : new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
        var w = rect.Width * scale;
        var h = rect.Height * scale;
        var origin = PointToScreen(Point.Empty);
        return new CardStart(new RectangleF(origin.X + pos.X - w / 2f, origin.Y + pos.Y - h / 2f, w, h), 0f, mine ? _motion.Tilt : PointF.Empty, CardMotion.ShadowAlpha);
    }

    internal void Hovering(bool over)
    {
        if (_over == over)
            return;
        _over = over;
        Invalidate();
    }

    internal void Say(string? message)
    {
        _message = message;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var notLive = _view.Watch.NotLive();
        var placed = _view.OnTouchpoint;
        var reader = ReaderRect();
        Reader(g, reader, notLive is null, _over);
        _figure = Rectangle.Empty;
        _takeOff = Rectangle.Empty;
        var line = new Rectangle(reader.X, reader.Bottom + S(8), reader.Width, S(Row));
        var bold = Kit.Bold(Kit.BodySize * 1.05f, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        if (placed is { } model && FigureTable.Find(model) is { } figure)
        {
            if (!_view.Aloft(model))
            {
                _figure = FigureRect();
                Aim(model);
                if (_figure.Height > 0)
                {
                    var scale = _figure.Height / CardArt.Height;
                    var size = new SizeF(CardArt.Width * scale, CardArt.Height * scale);
                    var rest = new PointF(_figure.X + _figure.Width / 2f, _figure.Y + _figure.Height / 2f);
                    var p = new PointF(_motion.Tilt.X / CardMotion.GridTilt, _motion.Tilt.Y / CardMotion.GridTilt);
                    CardDraw.Shadow(g, rest, size, _motion.Scale, Blur * scale, CardArt.Radius * scale, CardMotion.ShadowAlpha,
                        new PointF(-p.X * CardMotion.ParallaxX * scale, (Drop - p.Y * CardMotion.ParallaxY) * scale));
                    CardDraw.Warped(g, CardArt.Face(figure, scale, _view.Art), _motion.Pos, _motion.Scale, 0f, _motion.Tilt, 1f, CardMotion.TiltDistance * scale);
                }
                var font = Kit.Bold(Kit.BodySize, this);
                var text = "Take off";
                var pill = Kit.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + S(40);
                _takeOff = new Rectangle(line.X + (line.Width - pill) / 2, line.Y + (line.Height - S(30)) / 2, pill, S(30));
                KitButton.PaintPill(g, _takeOff, text, font, true, false, _hoverTakeOff, false);
            }
        }
        else
        {
            _shownModel = null;
            const TextFormatFlags centred = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            if (_message is not null)
                Kit.DrawText(g, _message, small, line, Kit.Gold, centred);
            else if (notLive is not null)
                Kit.DrawText(g, notLive, small, line, Kit.Muted, centred);
            else
                Kit.DrawText(g, "Drag a card here", bold, line, Kit.Text, centred);
        }
        if (!_motion.Still)
            _clock.Wake();
    }

    void Aim(int model)
    {
        var rest = new PointF(_figure.X + _figure.Width / 2f, _figure.Y + _figure.Height / 2f);
        var hovered = _hoverFigure && !_view.Dragging;
        var p = PointF.Empty;
        if (hovered && _figure.Width > 0)
            p = new PointF(Math.Clamp((_cursor.X - rest.X) / (_figure.Width / 2f), -1f, 1f), Math.Clamp((_cursor.Y - rest.Y) / (_figure.Height / 2f), -1f, 1f));
        _motion.PosTarget = hovered ? new PointF(rest.X, rest.Y - Lift * D) : rest;
        _motion.ScaleTarget = hovered ? Grow : 1f;
        _motion.TiltTarget = new PointF(p.X * CardMotion.GridTilt, p.Y * CardMotion.GridTilt);
        if (_shownModel != model)
        {
            _shownModel = model;
            _motion.Snap();
        }
    }

    void Reader(Graphics g, Rectangle r, bool live, bool over)
    {
        if (r.Width <= 0 || r.Height <= 0)
            return;
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = AmiiboView.Rounded(r, S(26)))
        {
            using (var fill = new LinearGradientBrush(r, Color.FromArgb(0x2E, 0x2A, 0x26), Color.FromArgb(0x16, 0x13, 0x11), 90f))
                g.FillPath(fill, path);
            using var edge = new Pen(over ? Kit.Gold : live ? Kit.Frame : Kit.Band, S(over ? 2 : 1));
            g.DrawPath(edge, path);
        }
        var size = Math.Max(0, Math.Min(r.Width, r.Height) - S(36));
        var ring = new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
        using (var face = new SolidBrush(Color.FromArgb(0x0C, 0x0A, 0x09)))
            g.FillEllipse(face, ring);
        var mark = live ? (over ? Kit.Gold : Kit.Rim) : Kit.Frame;
        using (var edge = new Pen(mark, S(2)))
            g.DrawEllipse(edge, ring);
        var c = new PointF(ring.X + ring.Width / 2f, ring.Y + ring.Height / 2f);
        using (var arc = new Pen(Color.FromArgb(live ? 200 : 90, mark), S(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            for (var i = 1; i <= 3; i++)
            {
                var radius = ring.Width * 0.11f * i;
                g.DrawArc(arc, c.X - radius - ring.Width * 0.12f, c.Y - radius, radius * 2, radius * 2, -45, 90);
            }
        using (var dot = new SolidBrush(Color.FromArgb(live ? 220 : 90, mark)))
            g.FillEllipse(dot, c.X - ring.Width * 0.12f - S(4), c.Y - S(4), S(8), S(8));
        g.SmoothingMode = smoothing;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragged = false;
        _press = e.Button == MouseButtons.Left && _figure.Contains(e.Location) && !_takeOff.Contains(e.Location);
        _pressAt = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_view.Dragging)
        {
            _view.DragTo(Cursor.Position);
            return;
        }
        base.OnMouseMove(e);
        _cursor = e.Location;
        var takeOff = _takeOff.Contains(e.Location);
        var figureHover = !takeOff && _figure.Contains(e.Location);
        if (takeOff != _hoverTakeOff || figureHover != _hoverFigure || figureHover)
        {
            _hoverTakeOff = takeOff;
            _hoverFigure = figureHover;
            if (_shownModel is { } shown)
                Aim(shown);
            _clock.Wake();
            Invalidate();
        }
        Cursor = takeOff || figureHover ? Cursors.Hand : Cursors.Default;
        if (!_press || e.Button != MouseButtons.Left)
            return;
        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _pressAt.X) < drag.Width && Math.Abs(e.Y - _pressAt.Y) < drag.Height)
            return;
        _press = false;
        if (_view.OnTouchpoint is not { } model)
            return;
        _dragged = true;
        _hoverFigure = false;
        _view.Grab(model, Cursor.Position);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _press = false;
        _view.Drop(Cursor.Position);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        _view.Drop(null);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_dragged)
        {
            _dragged = false;
            return;
        }
        if (e.Button == MouseButtons.Left && _takeOff.Contains(e.Location))
            _view.TakeOff();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Cursor = Cursors.Default;
        if (!_hoverTakeOff && !_hoverFigure)
            return;
        _hoverTakeOff = false;
        _hoverFigure = false;
        if (_shownModel is { } shown)
            Aim(shown);
        _clock.Wake();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _clock.Dispose();
        base.Dispose(disposing);
    }
}
