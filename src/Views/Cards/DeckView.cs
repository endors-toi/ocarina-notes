using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class DeckView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    public const float GridBlur = 21f;
    const int PitchWidth = 140;
    const int PitchHeight = 188;
    const int Side = 14;
    const float DealSeconds = 1.5f;
    const float DealSettle = 0.4f;
    const float DealScale = 0.7f;
    const float DealRotation = 12f;
    const float DealOrigin = 640f;
    const bool Drifting = true;
    const int StackDepth = 4;
    const float StackStepX = 10f;
    const float StackStepY = 7.5f;
    const float StackTurn = 1.5f;
    const float StackShrink = 0.03f;
    const float StackFan = 1.6f;
    const float StackLift = 8f;

    readonly AmiiboView _view;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly CardClock _clock;
    readonly Figure[] _order = FigureTable.Suits.SelectMany(FigureTable.InSuit).ToArray();
    readonly Dictionary<int, CardMotion> _cards = new();
    readonly Dictionary<int, CardMotion> _shadows = new();
    readonly Dictionary<int, RectangleF> _slots = new();
    readonly Dictionary<int, int> _depths = new();
    readonly Dictionary<CardSuit, RectangleF> _stacks = new();
    readonly HashSet<CardSuit> _stacked;
    readonly Dictionary<int, PointF> _aims = new();
    readonly HashSet<int> _released = new();
    readonly Random _random = new();
    double? _dealt;
    bool _laid;
    bool _moving = true;
    int? _hover;
    CardSuit? _hoverStack;
    PointF _cursor;
    int? _press;
    Point _pressAt;
    bool _dragged;

    public DeckView(AmiiboView view, Config config, Action saveConfig)
    {
        _view = view;
        _config = config;
        _saveConfig = saveConfig;
        _stacked = config.StackedSuits.Select(name => Enum.TryParse<CardSuit>(name, out var suit) ? (CardSuit?)suit : null).OfType<CardSuit>().ToHashSet();
        _clock = new CardClock(this, Step);
        for (var i = 0; i < _order.Length; i++)
        {
            _cards[_order[i].Model] = new CardMotion { Index = i, Drift = Drifting };
            _shadows[_order[i].Model] = new CardMotion { Alpha = 0f, AlphaTarget = 0f };
        }
    }

    float D => DeviceDpi / 96f;

    public void Changed() => Relayout();

    public event Action? StacksChanged;

    public bool AllStacked => FigureTable.Suits.All(_stacked.Contains);

    public void StackAll(bool stacked)
    {
        foreach (var suit in FigureTable.Suits)
            if (stacked)
                _stacked.Add(suit);
            else
                _stacked.Remove(suit);
        Restack();
    }

    void Unstack(CardSuit suit)
    {
        if (_stacked.Remove(suit))
            Restack();
    }

    void Restack()
    {
        _config.StackedSuits = FigureTable.Suits.Where(_stacked.Contains).Select(s => s.ToString()).ToList();
        _saveConfig();
        _hoverStack = null;
        Relayout();
        StacksChanged?.Invoke();
    }

    bool Here(int model) => _view.Where(model) == CardPlace.Deck && !_view.Aloft(model);

    public void Deal()
    {
        Relayout();
        var origin = new PointF(ClientSize.Width / 2f, -AutoScrollPosition.Y + ClientSize.Height / 2f + DealOrigin * D);
        foreach (var figure in _order)
        {
            var card = _cards[figure.Model];
            card.PosTarget = origin;
            card.ScaleTarget = DealScale;
            card.RotTarget = (float)(_random.NextDouble() * 2 - 1) * DealRotation;
            card.AlphaTarget = 0f;
            card.TiltTarget = PointF.Empty;
            card.Hovered = false;
            card.Snap();
            var shadow = _shadows[figure.Model];
            shadow.PosTarget = origin;
            shadow.ScaleTarget = DealScale;
            shadow.AlphaTarget = 0f;
            shadow.Snap();
        }
        _released.Clear();
        _laid = true;
        _dealt = _clock.Now;
        _moving = true;
        _clock.Wake();
        Invalidate();
    }

    internal CardStart? Launch(int model)
    {
        if (!IsHandleCreated || !_cards.TryGetValue(model, out var card) || !_slots.ContainsKey(model))
            return null;
        var origin = PointToScreen(Point.Empty);
        var w = CardArt.Width * D * card.Scale;
        var h = CardArt.Height * D * card.Scale;
        var centre = new PointF(origin.X + card.Pos.X, origin.Y + card.Pos.Y + AutoScrollPosition.Y);
        return new CardStart(new RectangleF(centre.X - w / 2f, centre.Y - h / 2f, w, h), card.AppliedRot, card.Tilt, _shadows[model].Alpha * card.Alpha);
    }

    internal (RectangleF Bounds, bool Shown) Slot(int model)
    {
        if (!IsHandleCreated || !_slots.TryGetValue(model, out var slot))
            return (RectangleF.Empty, false);
        var client = new RectangleF(slot.X, slot.Y + AutoScrollPosition.Y, slot.Width, slot.Height);
        var centre = client.Y + client.Height / 2f;
        var shown = centre >= 0f && centre <= ClientSize.Height;
        if (!shown)
            client.Y = Math.Clamp(centre, 0f, ClientSize.Height) - client.Height / 2f;
        var origin = PointToScreen(Point.Empty);
        client.Offset(origin.X, origin.Y);
        return (client, shown);
    }

    internal void Rest(int model)
    {
        if (!_slots.TryGetValue(model, out var slot))
            return;
        var centre = new PointF(slot.X + slot.Width / 2f, slot.Y + slot.Height / 2f);
        var card = _cards[model];
        card.PosTarget = centre;
        card.ScaleTarget = 1f;
        card.RotTarget = 0f;
        card.TiltTarget = PointF.Empty;
        card.AlphaTarget = 1f;
        card.Hovered = false;
        card.Sheen = 0f;
        card.Snap();
        var shadow = _shadows[model];
        shadow.PosTarget = centre;
        shadow.ScaleTarget = 1f;
        shadow.AlphaTarget = 0f;
        shadow.Snap();
        _released.Add(model);
        Aim(model);
        _moving = true;
        _clock.Wake();
    }

    protected override int Lay(Graphics? g, int width)
    {
        var tag = Kit.Regular(Kit.BodySize * 0.8f, this);
        var side = S(Side);
        var pitchWidth = S(PitchWidth);
        var pitchHeight = S(PitchHeight);
        var cardWidth = CardArt.Width * D;
        var cardHeight = CardArt.Height * D;
        var columns = Math.Max(1, (width - side * 2) / pitchWidth);
        var x0 = Math.Max(0, (width - columns * pitchWidth) / 2);
        var owned = _view.Owned;
        var touched = _view.OnTouchpoint;
        var slots = new Dictionary<int, RectangleF>();
        var depths = new Dictionary<int, int>();
        var stacks = new Dictionary<CardSuit, RectangleF>();
        var d = D;
        int Steps(CardSuit suit) => Math.Clamp(FigureTable.InSuit(suit).Count(), 1, StackDepth) - 1;
        int Spread(CardSuit suit) => (int)Math.Ceiling(StackStepX * Steps(suit) * d);
        int Lift(CardSuit suit) => (int)Math.Ceiling(StackStepY * Steps(suit) * d);
        var rows = new List<List<(CardSuit Suit, Figure? Figure)>>();
        var x = x0;
        foreach (var suit in FigureTable.Suits)
            foreach (var figure in _stacked.Contains(suit) ? new Figure?[] { null } : FigureTable.InSuit(suit).Select(f => (Figure?)f))
            {
                var span = figure is null ? pitchWidth + Spread(suit) : pitchWidth;
                if (rows.Count == 0 || x > x0 && x + span > x0 + columns * pitchWidth)
                {
                    rows.Add(new());
                    x = x0;
                }
                rows[^1].Add((suit, figure));
                x += span;
            }
        var y = S(10);
        if (_view.Locked)
        {
            var note = Kit.Regular(Kit.BodySize, this);
            var banner = new Rectangle(x0, y, columns * pitchWidth, note.Height * 2 + S(6));
            if (g is not null)
                Kit.DrawText(g, "Cards unlock when Link first steps into Hyrule Field", note, banner, Kit.Gold,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            y = banner.Bottom + S(12);
        }
        foreach (var row in rows)
        {
            var top = y + row.Where(e => e.Figure is null).Select(e => Lift(e.Suit)).DefaultIfEmpty(0).Max();
            x = x0;
            foreach (var (suit, figure) in row)
            {
                if (figure is null)
                {
                    var front = new RectangleF(x + (pitchWidth - cardWidth) / 2f, top + S(4), cardWidth, cardHeight);
                    var placed = 0;
                    foreach (var member in FigureTable.InSuit(suit))
                    {
                        var depth = _view.Where(member.Model) == CardPlace.Deck ? placed++ : 0;
                        var step = Math.Min(depth, StackDepth);
                        slots[member.Model] = new RectangleF(front.X + step * StackStepX * d, front.Y - step * StackStepY * d, cardWidth, cardHeight);
                        depths[member.Model] = depth;
                    }
                    var deepest = Math.Clamp(placed - 1, 0, StackDepth - 1);
                    var area = RectangleF.Union(front, new RectangleF(front.X + deepest * StackStepX * d, front.Y - deepest * StackStepY * d, cardWidth, cardHeight));
                    stacks[suit] = area;
                    if (placed == 0 && g is not null)
                        AmiiboView.Placeholder(g, front, CardArt.Radius * d, Kit.Frame, Math.Max(1f, 1.5f * d));
                    Act(g, Rectangle.Round(area), () => Unstack(suit));
                    x += pitchWidth + Spread(suit);
                    continue;
                }
                var model = figure.Model;
                var cell = new Rectangle(x, top, pitchWidth, pitchHeight);
                var card = new RectangleF(cell.X + (pitchWidth - cardWidth) / 2f, cell.Y + S(4), cardWidth, cardHeight);
                slots[model] = card;
                var line = new Rectangle(cell.X, (int)Math.Ceiling(card.Bottom) + S(4), cell.Width, tag.Height);
                if (!owned.ContainsKey(model) && _view.Veiled(figure))
                {
                    if (g is not null)
                        JournalArt.StruckEye(g, new PointF(line.X + line.Width / 2f, line.Y + line.Height / 2f), Math.Min(line.Height * 1.6f, S(22)), Kit.Faint);
                }
                else if (!owned.ContainsKey(model))
                    Draw(g, figure.HowToGet(_view.Free), tag, line, figure.Gain == FigureGain.Price ? Kit.Rim : Kit.Faint, TextFormatFlags.HorizontalCenter);
                else if (touched == model)
                    Draw(g, "On the touchpoint", tag, line, Kit.Gold, TextFormatFlags.HorizontalCenter);
                x += pitchWidth;
            }
            y = top + pitchHeight;
        }
        y += S(10);
        _stacks.Clear();
        foreach (var (suit, area) in stacks)
            _stacks[suit] = area;
        if (!Same(slots, _slots) || !Same(depths, _depths))
        {
            _slots.Clear();
            foreach (var (model, slot) in slots)
                _slots[model] = slot;
            _depths.Clear();
            foreach (var (model, depth) in depths)
                _depths[model] = depth;
            Retarget();
        }
        if (g is not null)
            PaintCards(g);
        return y;
    }

    static bool Same<T>(Dictionary<int, T> a, Dictionary<int, T> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && EqualityComparer<T>.Default.Equals(v, p.Value));

    void Retarget()
    {
        foreach (var model in _slots.Keys)
            Aim(model);
        if (!_laid && _dealt is null)
        {
            foreach (var model in _slots.Keys)
            {
                _cards[model].Snap();
                _shadows[model].Snap();
            }
            _laid = true;
        }
        _moving = true;
        _clock.Wake();
    }

    void Aim(int model)
    {
        if (!_slots.TryGetValue(model, out var slot) || _dealt is not null && !_released.Contains(model))
            return;
        var card = _cards[model];
        var shadow = _shadows[model];
        var d = D;
        var centre = new PointF(slot.X + slot.Width / 2f, slot.Y + slot.Height / 2f);
        if (_depths.TryGetValue(model, out var depth))
        {
            var step = Math.Min(depth, StackDepth);
            var fanned = _hoverStack == FigureTable.Find(model)?.Suit;
            var fan = fanned ? StackFan - 1f : 0f;
            var at = new PointF(centre.X + step * StackStepX * d * fan, centre.Y - step * StackStepY * d * fan - (fanned ? StackLift * d : 0f));
            card.Hovered = false;
            card.PosTarget = at;
            card.ScaleTarget = 1f - StackShrink * step;
            card.RotTarget = StackTurn * step;
            card.AlphaTarget = depth < StackDepth ? 1f : 0f;
            card.TiltTarget = PointF.Empty;
            shadow.PosTarget = new PointF(at.X, at.Y + CardMotion.ShadowDrop * d);
            shadow.ScaleTarget = card.ScaleTarget;
            shadow.AlphaTarget = fanned && depth < StackDepth ? CardMotion.ShadowAlpha : 0f;
            return;
        }
        var hovered = _hover == model && Here(model);
        var owned = _view.Owned.ContainsKey(model) && _view.Ownership(model) >= 1f;
        var p = PointF.Empty;
        if (hovered && owned)
        {
            var half = new SizeF(slot.Width / 2f * CardMotion.HoverScale, slot.Height / 2f * CardMotion.HoverScale);
            var lifted = new PointF(centre.X, centre.Y - CardMotion.HoverLift * d);
            p = new PointF(Math.Clamp((_cursor.X - lifted.X) / half.Width, -1f, 1f), Math.Clamp((_cursor.Y - lifted.Y) / half.Height, -1f, 1f));
            _aims[model] = p;
        }
        card.Hovered = hovered && owned;
        card.PosTarget = hovered ? new PointF(centre.X, centre.Y - CardMotion.HoverLift * d) : centre;
        card.ScaleTarget = hovered ? CardMotion.HoverScale : 1f;
        card.RotTarget = 0f;
        card.AlphaTarget = 1f;
        card.TiltTarget = new PointF(p.X * CardMotion.GridTilt, p.Y * CardMotion.GridTilt);
        shadow.PosTarget = hovered ? new PointF(centre.X - p.X * CardMotion.ParallaxX * d, centre.Y + (CardMotion.ShadowDrop - p.Y * CardMotion.ParallaxY) * d) : centre;
        shadow.ScaleTarget = card.ScaleTarget;
        shadow.AlphaTarget = hovered ? CardMotion.ShadowAlpha : 0f;
    }

    bool Step(float dt)
    {
        if (_dealt is { } dealt)
        {
            var elapsed = _clock.Now - dealt;
            var gap = (DealSeconds - DealSettle) / Math.Max(1, _order.Length - 1);
            for (var i = 0; i < _order.Length; i++)
                if (elapsed >= i * gap && _released.Add(_order[i].Model))
                    Aim(_order[i].Model);
            if (_released.Count >= _order.Length)
                _dealt = null;
        }
        var still = _dealt is null && !_view.Revealing;
        foreach (var card in _cards.Values)
        {
            card.Step(dt);
            still &= card.Still;
        }
        foreach (var shadow in _shadows.Values)
        {
            shadow.Step(dt);
            still &= shadow.Still;
        }
        _moving = !still;
        return _moving;
    }

    void PaintCards(Graphics g)
    {
        var art = _view.Art;
        var d = D;
        foreach (var figure in _order.OrderBy(f => f.Suit).ThenByDescending(f => _depths.GetValueOrDefault(f.Model)))
        {
            if (!Here(figure.Model))
            {
                if (!_depths.ContainsKey(figure.Model) && _slots.TryGetValue(figure.Model, out var slot))
                    AmiiboView.Placeholder(g, slot, CardArt.Radius * d, Kit.Frame, Math.Max(1f, 1.5f * d));
                continue;
            }
            if (_cards[figure.Model].Alpha <= 0.004f)
                continue;
            if (figure.Model != _hover)
                PaintCard(g, figure, art);
        }
        if (_hover is { } hovered && Here(hovered) && FigureTable.Find(hovered) is { } top)
            PaintCard(g, top, art);
    }

    void PaintCard(Graphics g, Figure figure, StudioAssets? art)
    {
        var model = figure.Model;
        var card = _cards[model];
        var shadow = _shadows[model];
        var d = D;
        var size = new SizeF(CardArt.Width * d, CardArt.Height * d);
        CardDraw.Shadow(g, shadow.Pos, size, shadow.Scale, GridBlur * d, CardArt.Radius * d, shadow.Alpha * card.Alpha, PointF.Empty);
        var owned = _view.Owned.ContainsKey(model);
        var t = _view.Ownership(model);
        if (owned && t < 1f)
        {
            var area = Rectangle.Round(new RectangleF(card.Pos.X - size.Width / 2f, card.Pos.Y - size.Height / 2f, size.Width, size.Height));
            AmiiboView.Burst(g, area, t, S(1));
            CardDraw.Flip(g, CardArt.Face(figure, d, art, _view.Claimable(model)), CardArt.Back(figure, d), AmiiboView.FlipAt(t), card.Pos, card.Scale, card.AppliedRot, card.Alpha);
            AmiiboView.Sparkles(g, area, t, S(1));
            return;
        }
        if (!owned)
        {
            CardDraw.Draw(g, CardArt.Back(figure, d), card.Pos, card.Scale, card.AppliedRot, card.Alpha);
            return;
        }
        var face = CardArt.Face(figure, d, art, _view.Claimable(model));
        if (card.Sheen > 0.004f)
            face = CardDraw.Sheened(face, _aims.GetValueOrDefault(model), card.Sheen, CardArt.Radius * d);
        CardDraw.Warped(g, face, card.Pos, card.Scale, card.AppliedRot, card.Tilt, card.Alpha, CardMotion.TiltDistance * d);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_moving)
            _clock.Wake();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
            _clock.Wake();
    }

    int? SlotAt(PointF at) => _slots.Where(s => !_depths.ContainsKey(s.Key) && s.Value.Contains(at)).Select(s => (int?)s.Key).LastOrDefault();

    int? CardAt(PointF at) => SlotAt(at) is { } model && Here(model) ? model : null;

    CardSuit? StackAt(PointF at) => _stacks.Where(s => s.Value.Contains(at)).Select(s => (CardSuit?)s.Key).FirstOrDefault();

    void HoverStack(CardSuit? suit)
    {
        if (suit == _hoverStack)
            return;
        var before = _hoverStack;
        _hoverStack = suit;
        foreach (var figure in _order.Where(f => f.Suit == before || f.Suit == suit))
            Aim(figure.Model);
        _moving = true;
        _clock.Wake();
    }

    PointF Content(Point client) => new(client.X, client.Y - AutoScrollPosition.Y);

    void Hover(int? model)
    {
        if (model != _hover)
        {
            var before = _hover;
            _hover = model;
            if (before is { } left)
                Aim(left);
            if (model is { } entered)
                _cards[entered].Kick(CardMotion.HoverKick);
        }
        if (_hover is { } hovered)
            Aim(hovered);
        _moving = true;
        _clock.Wake();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragged = false;
        _press = e.Button == MouseButtons.Left ? CardAt(Content(e.Location)) : null;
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
        _cursor = Content(e.Location);
        HoverStack(StackAt(_cursor));
        var over = CardAt(_cursor);
        if (over != _hover || over is not null)
            Hover(over);
        if (over is not null)
            Cursor = Cursors.Hand;
        if (_press is not { } model || e.Button != MouseButtons.Left)
            return;
        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _pressAt.X) < drag.Width && Math.Abs(e.Y - _pressAt.Y) < drag.Height)
            return;
        _press = null;
        _dragged = true;
        _view.Grab(model, Cursor.Position);
        Hover(null);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _press = null;
        _view.Drop(Cursor.Position);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        _view.Drop(null);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (_dragged)
        {
            _dragged = false;
            return;
        }
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && CardAt(Content(e.Location)) is { } model)
        {
            Hover(null);
            if (_view.Claimable(model))
                _view.ClaimCard(model);
            else
                _view.Present(model);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(null);
        HoverStack(null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _clock.Dispose();
        base.Dispose(disposing);
    }
}
