using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public enum CardPlace { Deck, Card, Touch }

public sealed class AmiiboView : JournalPageView
{
    const int Gap = 18;
    const int DetailWidth = 340;
    const int TouchHeight = 240;
    const int TouchLeast = 180;
    const int NarrowWidth = 280;
    const int RevealMs = 1100;
    const float FlipStartMs = 300f;
    const float FlipMs = 500f;

    static readonly CardRest Lifted = new(CardMotion.ShadowAlpha, DeckView.GridBlur / CardArt.Width, CardMotion.ShadowDrop / CardArt.Height, 1f);

    readonly AmiiboWatch _watch;
    readonly Figures _figures;
    readonly DocumentStore _store;
    readonly StudioArt _studio;
    readonly Logger _log;
    readonly DeckView _deck;
    readonly BigCardView _card;
    readonly TouchpointView _touch;
    readonly KitCard _deckCard;
    readonly KitCard _cardCard;
    readonly KitCard _touchCard;
    readonly KitButton _stackAll;
    readonly Dictionary<int, long> _reveals = new();
    readonly Dictionary<int, CardFlight> _flights = new();
    readonly System.Windows.Forms.Timer _animation = new() { Interval = 15 };
    readonly SpendArm _arm;
    int? _selected;
    int? _dragging;
    CardPlace _dragFrom;
    object? _shown;
    readonly Config _config;

    internal SpendArm Arm => _arm;

    internal bool Free => _config.CheatMode;

    internal bool Veiled(Figure figure) => _config.NoSpoilers && figure.Gain == FigureGain.Story;

    public AmiiboView(AmiiboWatch watch, Figures figures, DocumentStore store, StudioArt studio, Config config, Action saveConfig, Logger log)
    {
        _watch = watch;
        _figures = figures;
        _store = store;
        _studio = studio;
        _log = log;
        _config = config;
        _arm = new SpendArm(config);
        _deck = new DeckView(this, config, saveConfig);
        _card = new BigCardView(this);
        _arm.Changed += _card.Changed;
        _touch = new TouchpointView(this);
        _deckCard = new KitCard("Deck", _deck);
        _stackAll = _deckCard.HeaderAction(StackAllText, () => _deck.StackAll(!_deck.AllStacked));
        _deck.StacksChanged += () =>
        {
            _stackAll.Text = StackAllText;
            _stackAll.Width = _stackAll.GetPreferredSize(Size.Empty).Width;
        };
        _cardCard = new KitCard("", _card) { Bare = true };
        _touchCard = new KitCard("", _touch) { Headless = true };
        Controls.Add(_deckCard);
        Controls.Add(_cardCard);
        Controls.Add(_touchCard);
        _animation.Tick += (_, _) => Animate();
        var ui = SynchronizationContext.Current;
        void Changed() => ui?.Post(_ =>
        {
            if (!IsDisposed)
                ShowFigures();
        }, null);
        figures.Changed += Changed;
        watch.Changed += Changed;
        Disposed += (_, _) =>
        {
            figures.Changed -= Changed;
            watch.Changed -= Changed;
            _animation.Dispose();
        };
        Kit.Follow(this, () =>
        {
            CardArt.Forget();
            PerformLayout();
            Invalidate(true);
        });
        ShowFigures();
    }

    internal AmiiboWatch Watch => _watch;
    internal int? Selected => _selected;
    internal IReadOnlyDictionary<int, OwnedFigure> Owned { get; private set; } = new Dictionary<int, OwnedFigure>();
    internal DocumentStore Store => _store;
    internal StudioAssets? Art => _studio.Current;
    internal bool Revealing => _reveals.Count > 0;
    internal bool Dragging => _dragging is not null;
    internal bool Locked => !_watch.Unlocked;
    internal bool Claimable(int model) => Owned.TryGetValue(model, out var figure) && !figure.Claimed;
    internal int? OnTouchpoint => _watch.NotLive() is null ? _watch.OnTouchpoint : null;

    float D => DeviceDpi / 96f;

    string StackAllText => _deck.AllStacked ? "Expand All" : "Collapse All";

    internal bool Aloft(int model) => _flights.ContainsKey(model);

    internal CardPlace Where(int model) => OnTouchpoint == model ? CardPlace.Touch : _selected == model ? CardPlace.Card : CardPlace.Deck;

    public void Select(int model)
    {
        if (FigureTable.Find(model) is null)
            return;
        LandAll();
        if (OnTouchpoint != model)
            _selected = model;
        ShowFigures();
    }

    internal void Present(int model)
    {
        if (Aloft(model) || Where(model) != CardPlace.Deck)
            return;
        var shown = _selected;
        _selected = model;
        if (shown is { } previous && previous != model)
            Send(previous, CardPlace.Card, CardPlace.Deck);
        Send(model, CardPlace.Deck, CardPlace.Card);
        ShowFigures();
    }

    internal void Grab(int model, PointF cursor)
    {
        if (_dragging is not null || Aloft(model))
            return;
        var from = Where(model);
        if (Launch(model, from) is not { } flight)
            return;
        _dragging = model;
        _dragFrom = from;
        var look = LookFor(model, CardPlace.Deck);
        flight.Drag(cursor, CardArt.Width * D * CardMotion.HoverScale, look.Key, look.Make, Lifted);
    }

    internal void DragTo(PointF cursor)
    {
        if (_dragging is not { } model || !_flights.TryGetValue(model, out var flight))
            return;
        flight.Follow(cursor);
        var zone = ZoneAt(Point.Round(cursor));
        _touch.Hovering(zone == CardPlace.Touch && _dragFrom != CardPlace.Touch);
        _card.Hovering(zone == CardPlace.Card && _dragFrom != CardPlace.Card);
    }

    internal void Drop(PointF? cursor)
    {
        if (_dragging is not { } model)
            return;
        _dragging = null;
        _touch.Hovering(false);
        _card.Hovering(false);
        var from = _dragFrom;
        var to = from;
        switch (cursor is { } at ? ZoneAt(Point.Round(at)) : null)
        {
            case CardPlace.Touch when from != CardPlace.Touch:
                var placed = OnTouchpoint;
                var why = _watch.Put(model);
                _touch.Say(why);
                if (why is null)
                {
                    to = CardPlace.Touch;
                    if (_selected == model)
                        _selected = null;
                    if (placed is { } previous && previous != model)
                        Send(previous, CardPlace.Touch, CardPlace.Deck);
                }
                break;
            case CardPlace.Card when from != CardPlace.Card:
                if (from == CardPlace.Touch)
                    _watch.TakeOff();
                var shown = _selected;
                _selected = model;
                to = CardPlace.Card;
                if (shown is { } looked && looked != model)
                    Send(looked, CardPlace.Card, CardPlace.Deck);
                break;
            case CardPlace.Deck when from != CardPlace.Deck:
                if (from == CardPlace.Touch)
                    _watch.TakeOff();
                if (_selected == model)
                    _selected = null;
                to = CardPlace.Deck;
                break;
        }
        Send(model, from, to);
        ShowFigures();
    }

    internal void TakeOff()
    {
        if (OnTouchpoint is not { } model)
            return;
        Send(model, CardPlace.Touch, CardPlace.Deck);
        _watch.TakeOff();
        _touch.Say(null);
        ShowFigures();
    }

    CardPlace? ZoneAt(Point screen)
    {
        if (Zone(_touchCard).Contains(screen))
            return CardPlace.Touch;
        if (Zone(_cardCard).Contains(screen))
            return CardPlace.Card;
        if (Zone(_deckCard).Contains(screen))
            return CardPlace.Deck;
        return null;
    }

    static Rectangle Zone(Control control) => control.Visible && control.IsHandleCreated ? control.RectangleToScreen(control.ClientRectangle) : Rectangle.Empty;

    CardFlight? Launch(int model, CardPlace from)
    {
        if (FindForm() is not { } form || !Visible || !IsHandleCreated)
            return null;
        CardStart? start = from switch
        {
            CardPlace.Card => _card.Launch(model),
            CardPlace.Touch => _touch.Launch(model),
            _ => _deck.Launch(model)
        };
        if (start is not { } begun || begun.Bounds.Width <= 0f)
            return null;
        var look = LookFor(model, from);
        var flight = new CardFlight(begun, RestFor(model, from), look.Key, look.Make());
        _flights[model] = flight;
        flight.Fly(form);
        Panel(from).Invalidate();
        return flight;
    }

    void Send(int model, CardPlace from, CardPlace to)
    {
        if (!_flights.TryGetValue(model, out var flight))
        {
            flight = Launch(model, from);
            if (flight is null)
            {
                Panel(from).Invalidate();
                Panel(to).Invalidate();
                return;
            }
        }
        var look = LookFor(model, to);
        flight.Glide(() => TargetFor(model, to), look.Key, look.Make, RestFor(model, to), () => Landed(model, to));
    }

    void Landed(int model, CardPlace to)
    {
        if (!_flights.Remove(model, out var flight))
            return;
        if (to == CardPlace.Deck)
            _deck.Rest(model);
        var panel = Panel(to);
        panel.Invalidate();
        panel.Update();
        flight.Close();
    }

    void LandAll()
    {
        if (_dragging is { } model)
        {
            _dragging = null;
            _touch.Hovering(false);
            _card.Hovering(false);
            Send(model, _dragFrom, _dragFrom);
        }
        foreach (var flight in _flights.Values.ToList())
            flight.Land();
        foreach (var flight in _flights.Values.ToList())
            flight.Close();
        _flights.Clear();
    }

    Control Panel(CardPlace place) => place switch
    {
        CardPlace.Card => _card,
        CardPlace.Touch => _touch,
        _ => _deck
    };

    (object Key, Func<Bitmap> Make) LookFor(int model, CardPlace place)
    {
        var figure = FigureTable.Find(model)!;
        if (place == CardPlace.Card && _card.Look(model) is { } reveal)
            return reveal;
        var scale = place == CardPlace.Touch && _touch.CardScale > 0f ? _touch.CardScale : D;
        var size = (int)MathF.Round(scale * 1000);
        var art = Art;
        if (Owned.ContainsKey(model))
            return (("face", model, size), () => CardArt.Face(figure, scale, art));
        return (("back", model, size), () => CardArt.Back(figure, scale));
    }

    RectangleF TargetFor(int model, CardPlace place) => place switch
    {
        CardPlace.Card => _card.CardOnScreen(),
        CardPlace.Touch => _touch.FigureOnScreen(),
        _ => _deck.Slot(model).Bounds
    };

    CardRest RestFor(int model, CardPlace place) => place switch
    {
        CardPlace.Card => new(CardMotion.ShadowAlpha, BigCardView.RevealBlur / CardArt.RevealWidth, BigCardView.RevealOffset / CardArt.RevealHeight, 1f),
        CardPlace.Touch => new(CardMotion.ShadowAlpha, TouchpointView.Blur / CardArt.Width, TouchpointView.Drop / CardArt.Height, 1f),
        _ => Lifted with { Shadow = 0f, Fade = _deck.Slot(model).Shown ? 1f : 0f }
    };

    internal void Buy(int model)
    {
        if (!_arm.Press(model))
            return;
        if (_figures.Buy(model))
        {
            _reveals[model] = Environment.TickCount64;
            _animation.Start();
        }
        ShowFigures();
    }

    internal void ClaimCard(int model)
    {
        if (!_figures.Claim(model))
            return;
        _reveals[model] = Environment.TickCount64;
        _animation.Start();
        ShowFigures();
    }

    internal void ClaimBonus(int model)
    {
        FigureRecord.ClaimBonus(_store, model, _log);
        ShowFigures();
    }

    internal float Ownership(int model)
    {
        if (!Owned.ContainsKey(model))
            return 0f;
        return _reveals.TryGetValue(model, out var start) ? Math.Clamp((Environment.TickCount64 - start) / (float)RevealMs, 0f, 1f) : 1f;
    }

    internal static float FlipAt(float owned) => Math.Clamp((owned * RevealMs - FlipStartMs) / FlipMs, 0f, 1f);

    void Animate()
    {
        var now = Environment.TickCount64;
        foreach (var model in _reveals.Where(r => now - r.Value >= RevealMs).Select(r => r.Key).ToList())
            _reveals.Remove(model);
        if (_reveals.Count == 0)
            _animation.Stop();
        _deck.Invalidate();
        _card.Invalidate();
    }

    internal void ShowFigures()
    {
        Owned = _figures.Owned();
        _shown = (_figures.Version, OnTouchpoint, _watch.NotLive(), Free, _selected);
        _deck.Changed();
        _card.Changed();
        _touch.Invalidate();
    }

    public override void Entering() => _deck.Deal();

    public override void Leaving()
    {
        _arm.Disarm();
        LandAll();
    }

    public override void ArtChanged()
    {
        CardArt.Forget();
        _deck.Invalidate();
        _card.Invalidate();
        _touch.Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
            LandAll();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var gap = S(Gap);
        var full = Math.Min(S(TouchHeight), Height / 2);
        var least = Math.Min(S(DetailWidth), Width / 3);
        var most = Math.Max(least, Width * 9 / 20);
        var tuck = _touchCard.Padding.Bottom;
        _card.Side = _touchCard.Padding.Left + S(TouchpointView.Inset);
        var right = Math.Clamp(_card.WidthFor(Math.Max(0, Height - full + tuck)), least, most);
        var touch = Math.Clamp(Height + tuck - _card.HeightFor(right), Math.Min(S(TouchLeast), full), full);
        right = Math.Clamp(_card.WidthFor(Math.Max(0, Height - touch + tuck)), Math.Min(S(NarrowWidth), least), right);
        var left = Math.Max(0, Width - right - gap);
        _deckCard.Bounds = new Rectangle(0, 0, left, Height);
        _touchCard.Bounds = new Rectangle(left + gap, 0, right, touch);
        _cardCard.Bounds = new Rectangle(left + gap, touch - tuck, right, Math.Max(0, Height - touch + tuck));
    }

    public override void Tick()
    {
        if (!Equals(_shown, (_figures.Version, OnTouchpoint, _watch.NotLive(), Free, _selected)))
            ShowFigures();
    }

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries) => _card.Changed();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            LandAll();
            _arm.Dispose();
        }
        base.Dispose(disposing);
    }

    static Color Fade(Color c, float alpha) => Color.FromArgb((int)Math.Round(c.A * Math.Clamp(alpha, 0f, 1f)), c);

    internal static void Placeholder(Graphics g, RectangleF r, float radius, Color colour, float width)
    {
        if (r.Width <= width * 2 || r.Height <= width * 2)
            return;
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(RectangleF.Inflate(r, -width, -width), Math.Max(1f, radius - width)))
        using (var pen = new Pen(colour, width) { DashStyle = DashStyle.Dash })
            g.DrawPath(pen, path);
        g.SmoothingMode = smoothing;
    }

    internal static void Burst(Graphics g, Rectangle area, float t, int s)
    {
        var strength = (float)Math.Sin(Math.PI * t);
        if (strength <= 0f)
            return;
        var radius = Math.Max(area.Width, area.Height) * (0.35f + 0.3f * t);
        var c = new PointF(area.X + area.Width / 2f, area.Y + area.Height * 0.55f);
        using var path = new GraphicsPath();
        path.AddEllipse(c.X - radius, c.Y - radius, radius * 2, radius * 2);
        using var glow = new PathGradientBrush(path) { CenterColor = Fade(Kit.Gold, 0.75f * strength), SurroundColors = new[] { Color.FromArgb(0, Kit.Gold) } };
        g.FillPath(glow, path);
    }

    internal static void Sparkles(Graphics g, Rectangle area, float t, int s)
    {
        if (t < 0.08f)
            return;
        var p = (t - 0.08f) / 0.92f;
        var c = new PointF(area.X + area.Width / 2f, area.Y + area.Height * 0.5f);
        var reach = Math.Max(area.Width, area.Height) * 0.5f;
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Fade(Color.FromArgb(0xFF, 0xF4, 0xC0), (float)Math.Pow(1f - p, 1.3)));
        for (var i = 0; i < 10; i++)
        {
            var angle = (i * 36 + 18 * p + (i % 2) * 11) * Math.PI / 180;
            var distance = reach * (0.25f + 0.75f * p) * (i % 2 == 0 ? 1f : 0.72f);
            var at = new PointF(c.X + (float)Math.Cos(angle) * distance, c.Y + (float)Math.Sin(angle) * distance);
            var size = (1.5f + 4.5f * (1f - p)) * s;
            var thin = size * 0.28f;
            g.FillPolygon(brush, new[]
            {
                new PointF(at.X, at.Y - size), new PointF(at.X + thin, at.Y - thin), new PointF(at.X + size, at.Y),
                new PointF(at.X + thin, at.Y + thin), new PointF(at.X, at.Y + size), new PointF(at.X - thin, at.Y + thin),
                new PointF(at.X - size, at.Y), new PointF(at.X - thin, at.Y - thin)
            });
        }
        g.SmoothingMode = smoothing;
    }

    internal static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
