using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class BigCardView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    public const float RevealBlur = 36f;
    public const float RevealOffset = 16f;
    const float Growth = 1.04f;
    const int Edge = 6;
    const float Above = RevealBlur - RevealOffset + CardMotion.ParallaxY;
    const float Below = RevealBlur + RevealOffset + CardMotion.ParallaxY;

    readonly AmiiboView _view;
    readonly CardMotion _motion = new();
    readonly CardClock _clock;
    FigureRecord? _record;
    long? _balance;
    RectangleF _card;
    Rectangle _button;
    bool _inside;
    PointF _cursor;
    bool _press;
    bool _dragged;
    bool _over;
    Point _pressAt;

    public BigCardView(AmiiboView view)
    {
        _view = view;
        AutoScroll = false;
        _clock = new CardClock(this, dt =>
        {
            _motion.Step(dt);
            return !_motion.Still;
        });
    }

    float D => DeviceDpi / 96f;

    public void Changed()
    {
        _record = _view.Selected is { } model ? Record(model) : null;
        try
        {
            _balance = Wallet.Read(_view.Store)?.Balance;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            _balance = null;
        }
        Relayout();
    }

    FigureRecord? Record(int model)
    {
        try
        {
            return FigureRecord.Read(_view.Store, model);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    internal void Hovering(bool over)
    {
        if (_over == over)
            return;
        _over = over;
        Invalidate();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Side { get; set; }

    internal int WidthFor(int height)
    {
        var s = Math.Max(0f, (height - S(Edge) * 2) / (CardArt.RevealHeight * Growth + Above + Below));
        return (int)Math.Ceiling(s * CardArt.RevealWidth) + Side * 2;
    }

    internal int HeightFor(int width)
    {
        var s = Math.Max(0f, (width - Side * 2) / CardArt.RevealWidth);
        return (int)Math.Ceiling(s * (CardArt.RevealHeight * Growth + Above + Below)) + S(Edge) * 2;
    }

    RectangleF Fit()
    {
        var width = (float)(ClientSize.Width - Side * 2);
        var height = (float)(ClientSize.Height - S(Edge) * 2);
        var s = Math.Min(width / CardArt.RevealWidth, height / (CardArt.RevealHeight * Growth + Above + Below));
        if (s <= 0f)
            return RectangleF.Empty;
        var w = CardArt.RevealWidth * s;
        var h = CardArt.RevealHeight * s;
        var x = (ClientSize.Width - w) / 2f;
        var y = (ClientSize.Height - h - (Above + Below) * s) / 2f + Above * s;
        return new RectangleF(MathF.Round(x), MathF.Round(y), w, h);
    }

    internal RectangleF CardOnScreen()
    {
        var fit = Fit();
        if (fit.IsEmpty || !IsHandleCreated)
            return RectangleF.Empty;
        var origin = PointToScreen(Point.Empty);
        fit.Offset(origin.X, origin.Y);
        return fit;
    }

    internal CardStart? Launch(int model)
    {
        var at = CardOnScreen();
        if (at.IsEmpty)
            return null;
        return new CardStart(at, 0f, _view.Selected == model ? _motion.Tilt : PointF.Empty, CardMotion.ShadowAlpha);
    }

    internal (object Key, Func<Bitmap> Make)? Look(int model)
    {
        var fit = Fit();
        if (fit.IsEmpty || FigureTable.Find(model) is not { } figure)
            return null;
        var scale = fit.Width / CardArt.RevealWidth;
        var face = _view.Owned.ContainsKey(model) ? Front(figure, model == _view.Selected ? _record : Record(model), false) : Back(figure, false, false);
        var art = _view.Art;
        return ((face, (int)MathF.Round(scale * 1000)), () => CardArt.Reveal(face, scale, art).Bitmap);
    }

    static string Day(DateTime time) => When.Long(time);

    static string Unlocked(DateTime time) => $"Unlocked {When.Long(time)}";

    RevealFace Front(Figure figure, FigureRecord? record, bool hover)
    {
        var lines = new List<string>();
        var unclaimed = false;
        if (_view.Owned.TryGetValue(figure.Model, out var mine))
        {
            lines.Add(Unlocked(mine.At));
            unclaimed = !mine.Claimed;
        }
        int? days = null;
        long? scans = null;
        string? button = null;
        var ready = false;
        if (record is not null)
        {
            if (record.LastScan is { } last)
                lines.Add($"Last scan: {Day(last)}");
            if (figure.Limited)
                days = (int)Math.Min(record.UsageCount, FigureRecord.BonusDays);
            scans = record.TotalUsageCount;
            if (record.BonusChecked && figure.Limited)
            {
                lines.Add("Bonus ready");
                ready = true;
            }
            else if (record.BonusOffered(figure))
                button = "Claim the bonus";
        }
        else
            lines.Add("Not scanned with Ocarina Notes yet");
        if (unclaimed)
            button = "Claim";
        return new RevealFace(figure.Model, false, string.Join('\n', lines), ready, days, scans, button, true, hover, null);
    }

    RevealFace Back(Figure figure, bool hover, bool bare)
    {
        if (bare || figure.Gain != FigureGain.Price)
            return new RevealFace(figure.Model, true, figure.HowToGet(_view.Free), false, null, null, null, false, false, null, !bare && _view.Veiled(figure));
        if (_view.Locked)
            return new RevealFace(figure.Model, true, figure.HowToGet(_view.Free), false, null, null, "Locked", false, false, "Cards unlock when Link first steps into Hyrule Field");
        var free = _view.Free;
        var affordable = free || _balance is { } balance && balance >= figure.Amount;
        var text = _view.Arm.Label(figure.Model, "Buy", figure.Amount);
        var under = affordable || _balance is null ? null
            : $"{Wallet.Holder} holds {_balance.Value.ToString("#,0", CultureInfo.CurrentCulture)} rupees";
        return new RevealFace(figure.Model, true, figure.HowToGet(free), false, null, null, text, affordable, hover, under);
    }

    void Empty(Graphics g, RectangleF fit, bool holding)
    {
        var d = D;
        var radius = CardArt.RevealRadius * fit.Width / CardArt.RevealWidth;
        AmiiboView.Placeholder(g, fit, radius, _over ? Kit.Gold : Kit.Frame, Math.Max(1f, (_over ? 2f : 1.5f) * d));
        if (holding)
            return;
        var font = Kit.Regular(Kit.BodySize * 0.95f, this);
        var text = new Rectangle((int)(fit.X + S(20)), (int)fit.Y, Math.Max(0, (int)fit.Width - S(40)), (int)fit.Height);
        var words = _view.Locked ? "Cards unlock when Link first steps into Hyrule Field"
            : _over ? "Drop it here to look at it" : "Click a card to look at it here";
        Kit.DrawText(g, words, font, text, _over ? Kit.Gold : Kit.Faint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    protected override int Lay(Graphics? g, int width)
    {
        _card = RectangleF.Empty;
        _button = Rectangle.Empty;
        if (g is null)
            return 0;
        var fit = Fit();
        if (fit.IsEmpty)
            return 0;
        if (_view.Selected is not { } selected || FigureTable.Find(selected) is not { } figure)
        {
            Empty(g, fit, false);
            return 0;
        }
        if (_view.Aloft(selected))
        {
            Empty(g, fit, true);
            return 0;
        }
        _card = fit;
        var scale = fit.Width / CardArt.RevealWidth;
        var art = _view.Art;
        var owned = _view.Owned.ContainsKey(figure.Model);
        var t = _view.Ownership(figure.Model);
        var revealing = owned && t < 1f;
        var face = owned ? Front(figure, _record, false) : Back(figure, false, false);
        var (bitmap, layout) = CardArt.Reveal(face, scale, art);
        var offset = new PointF(_card.X, _card.Y);
        if (!layout.Button.IsEmpty && !revealing)
        {
            _button = new Rectangle((int)Math.Round(offset.X) + layout.Button.X, (int)Math.Round(offset.Y) + layout.Button.Y, layout.Button.Width, layout.Button.Height);
            if (Hovered(_button))
                (bitmap, layout) = CardArt.Reveal(face with { ButtonHover = true }, scale, art);
        }
        var centre = new PointF(_card.X + _card.Width / 2f, _card.Y + _card.Height / 2f);
        var p = new PointF(_motion.Tilt.X / CardMotion.RevealTilt, _motion.Tilt.Y / CardMotion.RevealTilt);
        CardDraw.Shadow(g, centre, _card.Size, 1f, RevealBlur * scale, CardArt.RevealRadius * scale, CardMotion.ShadowAlpha,
            new PointF(-p.X * CardMotion.ParallaxX * scale, (RevealOffset - p.Y * CardMotion.ParallaxY) * scale));
        if (revealing)
        {
            var area = Rectangle.Round(_card);
            AmiiboView.Burst(g, area, t, S(1));
            var front = CardArt.Reveal(Front(figure, _record, false), scale, art).Bitmap;
            var back = CardArt.Reveal(Back(figure, false, true), scale, art).Bitmap;
            CardDraw.Flip(g, front, back, AmiiboView.FlipAt(t), centre, 1f, 0f, 1f);
            AmiiboView.Sparkles(g, area, t, S(1));
            return 0;
        }
        CardDraw.Warped(g, bitmap, centre, 1f, 0f, _motion.Tilt, 1f, CardMotion.TiltDistance * scale);
        if (!_button.IsEmpty)
        {
            var model = figure.Model;
            if (owned && _view.Claimable(model))
                Act(g, _button, () => _view.ClaimCard(model));
            else if (owned)
                Act(g, _button, () => _view.ClaimBonus(model));
            else if (face.ButtonEnabled)
                Act(g, _button, () => _view.Buy(model));
        }
        if (_over)
            AmiiboView.Placeholder(g, RectangleF.Inflate(_card, S(5), S(5)), CardArt.RevealRadius * scale + S(5), Kit.Gold, Math.Max(1f, 2f * D));
        return 0;
    }

    void Aim()
    {
        var p = PointF.Empty;
        if (_inside && !_button.Contains(Point.Round(_cursor)) && _card.Width > 0)
        {
            var centre = new PointF(_card.X + _card.Width / 2f, _card.Y + _card.Height / 2f);
            p = new PointF(Math.Clamp((_cursor.X - centre.X) / (_card.Width / 2f), -1f, 1f), Math.Clamp((_cursor.Y - centre.Y) / (_card.Height / 2f), -1f, 1f));
        }
        _motion.TiltTarget = new PointF(p.X * CardMotion.RevealTilt, p.Y * CardMotion.RevealTilt);
        _clock.Wake();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragged = false;
        _press = e.Button == MouseButtons.Left && _card.Contains(e.Location) && !_button.Contains(e.Location) && _view.Selected is not null;
        _pressAt = e.Location;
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

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_view.Dragging)
        {
            _view.DragTo(Cursor.Position);
            return;
        }
        base.OnMouseMove(e);
        _cursor = e.Location;
        _inside = _card.Contains(e.Location);
        Aim();
        if (!_press || e.Button != MouseButtons.Left)
            return;
        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _pressAt.X) < drag.Width && Math.Abs(e.Y - _pressAt.Y) < drag.Height)
            return;
        _press = false;
        if (_view.Selected is not { } model)
            return;
        _dragged = true;
        _view.Grab(model, Cursor.Position);
        _inside = false;
        Aim();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (_dragged)
        {
            _dragged = false;
            return;
        }
        base.OnMouseClick(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _inside = false;
        Aim();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _clock.Dispose();
        base.Dispose(disposing);
    }
}
