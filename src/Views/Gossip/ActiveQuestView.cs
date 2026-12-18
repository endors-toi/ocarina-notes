using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class ActiveQuestView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    const int Pad = 6;
    const int IconSize = 36;
    const int ButtonHeight = 34;
    const int TextShare = 46;
    const int ColumnGap = 24;
    const int SlotGap = 12;
    const int SlotLeast = 110;
    const int SideLeast = 260;
    const int FirstShare = 45;
    const int AnswerGap = 14;
    static readonly float[] Scales = { 1f, 0.95f, 0.9f, 0.85f, 0.8f };
    static readonly int[] Blurs = { 9, 22 };
    const int Pip = 14;
    const float Ring = 0.06f;
    const double AreaRadius = 12.5;
    const double AreaShift = 0.55;
    static readonly TimeSpan RevealFor = TimeSpan.FromMilliseconds(1300);
    static readonly TimeSpan SweepFor = TimeSpan.FromMilliseconds(2600);
    static readonly string[] PriceRupees = { "Obj_Rupee_Red", "Obj_Rupee_Purple" };
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    readonly StudioArt _studio;
    readonly MapCatalog _maps;
    readonly LinkWatch _watch;
    readonly PhotoCache _cache;
    readonly DocumentStore _store;
    readonly Func<int, bool> _buy;
    readonly MapTextures _textures;
    readonly System.Windows.Forms.Timer _timer;
    readonly Dictionary<(int, int, Size), Bitmap> _blurred = new();
    readonly DateTime?[] _boughtAt = new DateTime?[GossipQuests.HintCount];
    GossipState? _state;
    IReadOnlySet<string> _gone = new HashSet<string>();
    long? _balance;
    int? _age;
    int? _shownQuest;
    int? _offer;
    readonly SpendArm _arm;
    readonly Config _config;
    DateTime? _sweepAt;
    int? _sweepQuest;
    MapArt? _shownArt;

    public ActiveQuestView(StudioArt studio, MapCatalog maps, LinkWatch watch, PhotoCache cache, DocumentStore store, Config config, Func<int, bool> buy)
    {
        _config = config;
        _arm = new SpendArm(config);
        _studio = studio;
        _maps = maps;
        _watch = watch;
        _cache = cache;
        _store = store;
        _buy = buy;
        _textures = new MapTextures(maps, 3, SynchronizationContext.Current!, Relayout, art => ReferenceEquals(art, _shownArt));
        _timer = new System.Windows.Forms.Timer { Interval = 30 };
        _timer.Tick += (_, _) => Animate();
        _cache.Ready += Invalidate;
        _arm.Changed += Invalidate;
    }

    public int Wanted(int width)
    {
        if (_state is not { } state)
            return S(Pad) * 2;
        if (state.Active is not null)
            return int.MaxValue / 4;
        var inner = Math.Max(1, width - S(Pad) * 2);
        if (state.Done.Count < GossipTable.Quests.Length && _offer is { } number && GossipQuests.Quest(number) is { } quest)
            return Header(null, quest, state, S(Pad), S(Pad), inner, 1f) + S(Pad);
        return S(Pad) * 2 + Kit.Regular(Kit.BodySize * 1.1f, this).Height;
    }

    public void Show(GossipState state, IReadOnlySet<string> gone, long? balance, int? age, int? offer)
    {
        _offer = offer;
        if (state.Active != _shownQuest)
        {
            _shownQuest = state.Active;
            _arm.Disarm();
            Array.Fill(_boughtAt, null);
            _sweepAt = null;
            ForgetBlur();
        }
        _state = state;
        _gone = gone;
        _balance = balance;
        _age = age;
        Relayout();
    }

    public void Sweep(int number)
    {
        _sweepAt = DateTime.UtcNow;
        _sweepQuest = number;
        _timer.Start();
        Relayout();
    }

    public void CatalogReady() => Relayout();

    public void ArtChanged()
    {
        ForgetBlur();
        Invalidate();
    }

    void ForgetBlur()
    {
        foreach (var bitmap in _blurred.Values)
            bitmap.Dispose();
        _blurred.Clear();
    }

    void Animate()
    {
        var now = DateTime.UtcNow;
        var busy = false;
        for (var i = 0; i < _boughtAt.Length; i++)
            if (_boughtAt[i] is { } at)
            {
                if (now - at > RevealFor)
                    _boughtAt[i] = null;
                else
                    busy = true;
            }
        if (_sweepAt is { } sweep)
        {
            if (now - sweep > SweepFor)
            {
                _sweepAt = null;
                Relayout();
            }
            else
                busy = true;
        }
        if (!busy)
            _timer.Stop();
        Invalidate();
    }

    void Choose(int number, int slot)
    {
        if (!_arm.Press(slot))
            return;
        if (_buy(number))
        {
            _boughtAt[slot] = DateTime.UtcNow;
            _timer.Start();
        }
        Invalidate();
    }

    int Wrapped(Graphics? g, string text, Font font, int x, int y, int width, Color colour)
    {
        var height = Kit.MeasureText(text, font, new Size(Math.Max(1, width), 0), Wrap).Height;
        if (g is not null)
            Kit.DrawText(g, text, font, new Rectangle(x, y, width, height), colour, Wrap);
        return height;
    }

    protected override int Lay(Graphics? g, int width)
    {
        var x = S(Pad);
        var inner = Math.Max(1, width - S(Pad) * 2);
        if (_state is not { } state)
            return 0;
        if (state.Active is not { } number || GossipQuests.Quest(number) is not { } quest)
        {
            if (state.Done.Count < GossipTable.Quests.Length && _offer is { } offered && GossipQuests.Quest(offered) is { } offer)
            {
                var space = Math.Max(0, ClientSize.Height - S(Pad) * 2);
                var fit = Scales.FirstOrDefault(s => Header(null, offer, state, x, S(Pad), inner, s) - S(Pad) <= space, Scales[^1]);
                return Header(g, offer, state, x, S(Pad), inner, fit) + S(Pad);
            }
            var text = state.Done.Count == GossipTable.Quests.Length ? "Every quest completed" : "No active quest";
            return S(Pad) + Wrapped(g, text, Kit.Regular(Kit.BodySize * 1.1f, this), x, S(Pad), inner, Kit.Faint) + S(Pad);
        }
        var gap = S(ColumnGap);
        var left = Math.Max(1, (inner - gap) * TextShare / 100);
        var rx = x + left + gap;
        var right = Math.Max(1, inner - left - gap);
        var y = S(Pad);
        var room = Math.Max(0, ClientSize.Height - S(Pad) * 2);
        var done = state.Done.TryGetValue(number, out var when);
        var scale = Fit(quest, state, x, y, left, room, done);
        if (!done)
            return y + Math.Max(Header(g, quest, state, x, y, left, scale) - y, Hints(g, quest, state, rx, y, right, room, true)) + S(Pad);
        var upload = Upload(quest, state);
        var hasPhoto = upload is not null || state.Awaiting == number;
        if (_sweepAt is not { } start || _sweepQuest != number)
        {
            var told = Told(g, quest, state, x, y, left, scale) - y;
            return y + Math.Max(told, Reveal(g, quest, when, upload, hasPhoto, rx, y, right, room)) + S(Pad);
        }
        var header = Header(g, quest, state, x, y, left, scale);
        var textHeight = Told(null, quest, state, x, y, left, scale) - y;
        var hintsHeight = Hints(null, quest, state, rx, y, right, room, false);
        var revealHeight = Reveal(null, quest, when, upload, hasPhoto, rx, y, right, room);
        var height = Math.Max(textHeight, Math.Max(hintsHeight, revealHeight));
        if (g is not null)
        {
            var progress = Math.Clamp((DateTime.UtcNow - start).TotalMilliseconds / SweepFor.TotalMilliseconds, 0, 1);
            var eased = progress * progress * (3 - 2 * progress);
            var centre = new PointF(x + inner / 2f, y + Math.Min(height, Math.Max(S(120), ClientSize.Height - AutoScrollPosition.Y - y)) / 2f);
            var reach = (float)Math.Sqrt(Math.Pow(inner / 2f + S(30), 2) + Math.Pow(Math.Max(centre.Y - y, y + height - centre.Y) + S(30), 2));
            var r = (float)(eased * reach);
            using var circle = new GraphicsPath();
            circle.AddEllipse(centre.X - r, centre.Y - r, r * 2, r * 2);
            var saved = g.Save();
            g.SetClip(circle, CombineMode.Exclude);
            Hints(g, quest, state, rx, y, right, room, false);
            g.Restore(saved);
            saved = g.Save();
            g.SetClip(circle, CombineMode.Intersect);
            Answer(g, quest, x, header + S(AnswerGap), left, scale);
            Reveal(g, quest, when, upload, hasPhoto, rx, y, right, room);
            g.Restore(saved);
            Burn(g, centre, r, progress);
        }
        return y + height + S(Pad);
    }

    (bool Side, int First, int Second) Slots(GossipQuest quest, int width, int room)
    {
        var pad = S(14);
        var label = Kit.Bold(Kit.BodySize, this);
        var font = Kit.Regular(Kit.BodySize * 1.25f, this);
        int Clue(int w) => label.Height + S(8) + Kit.MeasureText(quest.Clue, font, new Size(Math.Max(1, w - pad * 2), 0), Wrap).Height + pad * 2;
        var balance = Kit.Regular(Kit.BodySize * 0.95f, this).Height;
        var slots = Math.Max(0, room - balance - S(SlotGap) * 2);
        var first = Math.Max(Math.Max(S(SlotLeast), Clue(width)), slots * FirstShare / 100);
        var second = Math.Max(S(SlotLeast), slots - first);
        var half = (width - S(SlotGap)) / 2;
        if (half >= S(SideLeast))
            return (true, Math.Max(Math.Max(S(SlotLeast), Clue(half)), room - balance - S(SlotGap)), Math.Max(Math.Max(S(SlotLeast), Clue(half)), room - balance - S(SlotGap)));
        if (first + second <= slots || half < S(SlotLeast))
            return (false, first, second);
        var both = Math.Max(Math.Max(S(SlotLeast), Clue(half)), room - balance - S(SlotGap));
        return both < first + second + S(SlotGap) ? (true, both, both) : (false, first, second);
    }

    void Burn(Graphics g, PointF centre, float r, double progress)
    {
        if (r <= 0)
            return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var fade = (int)(255 * (1 - Math.Pow(progress, 4)));
        foreach (var (width, alpha, colour) in new[] { (S(22), 30, Kit.Gold), (S(12), 70, Kit.Gold), (S(5), 160, Kit.Rim), (S(2), 255, Color.FromArgb(0xFF, 0xF4, 0xD6)) })
            using (var pen = new Pen(Color.FromArgb(alpha * fade / 255, colour), width))
                g.DrawEllipse(pen, centre.X - r, centre.Y - r, r * 2, r * 2);
        for (var i = 0; i < 36; i++)
        {
            var angle = i * Math.PI * 2 / 36 + (i % 3) * 0.07;
            var spread = r + S(6) + (float)((i * 7919 % 23) * S(1));
            var size = S(2) + i % 3;
            var px = centre.X + (float)Math.Cos(angle) * spread;
            var py = centre.Y + (float)Math.Sin(angle) * spread;
            using var ember = new SolidBrush(Color.FromArgb(Math.Max(0, fade - (i % 4) * 40), i % 2 == 0 ? Kit.Gold : Kit.Rim));
            g.FillEllipse(ember, px - size / 2f, py - size / 2f, size, size);
        }
        g.Restore(state);
    }

    int Header(Graphics? g, GossipQuest quest, GossipState state, int x, int y, int inner, float scale)
    {
        var title = Kit.Display(Kit.BodySize * 2.3f * scale, this);
        var rumor = Kit.Regular(Kit.BodySize * 1.4f * scale, this);
        var small = Kit.Regular(Kit.BodySize * 0.95f, this);
        var done = state.Done.ContainsKey(quest.Number);
        y += Wrapped(g, quest.Title, title, x, y, inner, done ? Kit.Rim : Kit.Text) + S(6);
        var icon = new Rectangle(x, y, S(IconSize), S(IconSize));
        QuestListView.DrawIcon(g, _studio.Current, quest, icon);
        var status = QuestListView.Status(quest, state, _gone);
        var meta = done ? QuestListView.Kind(quest) : $"{QuestListView.Kind(quest)} · {quest.Points} points{(status == "Stone gone" ? $" · {status}" : "")}";
        Draw(g, meta, small, new Rectangle(icon.Right + S(10), y + (icon.Height - small.Height) / 2, Math.Max(0, inner - icon.Width - S(10)), small.Height),
            done ? Kit.Rim : status == "Stone gone" ? Kit.Plain : Kit.Faint);
        if (!done && !quest.IsStone && state.Active == quest.Number)
            Dwell(g, state.Dwell, x + inner, y + icon.Height / 2);
        y = icon.Bottom + S(14);
        return y + Wrapped(g, quest.Rumor, rumor, x, y, inner, Kit.Text);
    }

    int Told(Graphics? g, GossipQuest quest, GossipState state, int x, int y, int inner, float scale)
    {
        var bottom = Header(g, quest, state, x, y, inner, scale) + S(AnswerGap);
        return bottom + Answer(g, quest, x, bottom, inner, scale);
    }

    int Answer(Graphics? g, GossipQuest quest, int x, int y, int inner, float scale) =>
        Wrapped(g, quest.Answer, Kit.Regular(Kit.BodySize * 1.25f * scale, this), x, y, inner, Kit.Muted);

    float Fit(GossipQuest quest, GossipState state, int x, int y, int left, int room, bool done)
    {
        foreach (var scale in Scales)
            if ((done ? Told(null, quest, state, x, y, left, scale) : Header(null, quest, state, x, y, left, scale)) - y <= room)
                return scale;
        return Scales[^1];
    }

    void Dwell(Graphics? g, int dwell, int right, int middle)
    {
        var size = S(Pip);
        var step = size + S(8);
        var left = right - GossipQuests.DwellReports * step + S(8);
        if (g is null)
            return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (var i = 0; i < GossipQuests.DwellReports; i++)
        {
            var cx = left + i * step + size / 2f;
            var cy = (float)middle;
            var r = size / 2f;
            var points = new[] { new PointF(cx, cy - r), new PointF(cx + r, cy), new PointF(cx, cy + r), new PointF(cx - r, cy) };
            if (i < dwell)
                using (var fill = new SolidBrush(Kit.Gold))
                    g.FillPolygon(fill, points);
            using var edge = new Pen(i < dwell ? Kit.Gold : Kit.Frame, S(2) * 0.75f);
            g.DrawPolygon(edge, points);
        }
        g.Restore(state);
    }

    int Hints(Graphics? g, GossipQuest quest, GossipState state, int x, int y, int inner, int room, bool interactive)
    {
        var top = y;
        var bought = state.Hints.GetValueOrDefault(quest.Number);
        var small = Kit.Regular(Kit.BodySize * 0.95f, this);
        var clueFont = Kit.Regular(Kit.BodySize * 1.25f, this);
        var pad = S(14);
        var label = Kit.Bold(Kit.BodySize, this);
        var (side, firstHeight, secondHeight) = Slots(quest, inner, room);
        var slotWidth = side ? (inner - S(SlotGap)) / 2 : inner;
        var first = new Rectangle(x, y, slotWidth, firstHeight);
        Slot(g, quest, 0, bought, first, interactive, (gg, box, _) =>
        {
            if (gg is not null)
                Kit.DrawText(gg, quest.Clue, clueFont, new Rectangle(box.X + pad, box.Y + label.Height + S(8) + pad, box.Width - pad * 2, box.Height - label.Height - S(8) - pad * 2), Kit.Text, Wrap);
        });
        var second = side
            ? new Rectangle(first.Right + S(SlotGap), y, inner - slotWidth - S(SlotGap), secondHeight)
            : new Rectangle(x, first.Bottom + S(SlotGap), inner, secondHeight);
        var mapHeight = Math.Max(1, secondHeight - label.Height - S(8) - pad * 2);
        Slot(g, quest, 1, bought, second, interactive, (gg, box, shown) =>
            MapInto(gg, quest, new Rectangle(box.X + pad, box.Y + label.Height + S(8) + pad, box.Width - pad * 2, mapHeight), shown ? MapMark.Area : MapMark.None));
        y = second.Bottom + S(SlotGap);
        var holds = _balance ?? 0;
        Draw(g, $"Current balance: {holds.ToString("#,0", CultureInfo.CurrentCulture)} {(holds == 1 ? "rupee" : "rupees")}", small, new Rectangle(x, y, inner, small.Height), Kit.Muted);
        y += small.Height;
        return y - top;
    }

    void Slot(Graphics? g, GossipQuest quest, int slot, int bought, Rectangle box, bool interactive, Action<Graphics?, Rectangle, bool> content)
    {
        var label = Kit.Bold(Kit.BodySize, this);
        var pad = S(14);
        Tile(g, box);
        Draw(g, $"Hint {slot + 1}", label, new Rectangle(box.X + pad, box.Y + pad, box.Width - pad * 2, label.Height), Kit.Muted);
        if (g is null)
            return;
        var owned = bought > slot;
        var revealing = owned && _boughtAt[slot] is { } at ? Math.Clamp((DateTime.UtcNow - at).TotalMilliseconds / RevealFor.TotalMilliseconds, 0, 1) : (double?)null;
        var inside = Rectangle.FromLTRB(box.X + 1, box.Y + label.Height + S(8) + pad - S(4), box.Right - 1, box.Bottom - 1);
        if (owned && revealing is null)
        {
            content(g, box, true);
            return;
        }
        if (Blurred(quest, slot, box, content) is { } blurred)
        {
            var clip = g.Save();
            g.SetClip(inside, CombineMode.Intersect);
            g.DrawImage(blurred, box.X, box.Y);
            g.Restore(clip);
        }
        if (revealing is { } p)
        {
            var saved = g.Save();
            var r = (float)(Math.Sqrt(inside.Width * inside.Width + inside.Height * inside.Height) / 2 * Math.Min(1, p * 1.6));
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(inside.X + inside.Width / 2f - r, inside.Y + inside.Height / 2f - r, r * 2, r * 2);
                g.SetClip(path, CombineMode.Intersect);
                g.SetClip(inside, CombineMode.Intersect);
                using (var back = new SolidBrush(Color.FromArgb(0x12, 0x0E, 0x0C)))
                    g.FillRectangle(back, inside);
                content(g, box, true);
            }
            g.Restore(saved);
            Burst(g, new PointF(inside.X + inside.Width / 2f, inside.Y + inside.Height / 2f), p, slot);
            return;
        }
        var offered = slot == bought;
        var cost = GossipQuests.HintCost(slot);
        var free = _config.CheatMode;
        var affordable = free || _balance is { } balance && balance >= cost;
        var live = offered && affordable;
        using (var veil = new SolidBrush(Color.FromArgb(live ? 90 : 170, 0x0C, 0x09, 0x07)))
            g.FillRectangle(veil, inside);
        var numeral = free ? Kit.Bold(Kit.BodySize * 1.8f, this) : Kit.Number(26f, this);
        var price = free ? Prices.FreeWord : cost.ToString(CultureInfo.CurrentCulture);
        var priceWidth = Kit.MeasureText(price, numeral, Size.Empty, Line).Width + S(2);
        var rupee = free ? 0 : S(34);
        var row = free ? numeral.Height : rupee;
        var font = Kit.Bold(Kit.BodySize, this);
        var asking = _arm.Armed(slot);
        var offers = asking ? new[] { SpendArm.Asking(cost, free) } : new[] { SpendArm.Rest("Reveal", cost, free), "Reveal" };
        var text = offers.FirstOrDefault(t => Kit.MeasureText(t, font, Size.Empty, Line).Width + S(48) <= inside.Width - S(16), offers[^1]);
        var buttonWidth = Math.Min(inside.Width - S(16), Kit.MeasureText(text, font, Size.Empty, Line).Width + S(48));
        var block = row + (live ? S(12) + S(ButtonHeight) : 0);
        var top = inside.Y + (inside.Height - block) / 2;
        var gap = free ? 0 : S(6);
        var rowWidth = rupee + gap + priceWidth;
        var left = inside.X + (inside.Width - rowWidth) / 2;
        var colour = live ? Kit.Rim : Kit.Faint;
        var saved2 = g.Save();
        if (!free && !live)
        {
            var matrix = new System.Drawing.Imaging.ColorMatrix(new[]
            {
                new[] { 0.3f, 0.3f, 0.3f, 0f, 0f },
                new[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                new[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                new[] { 0f, 0f, 0f, 0.55f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f }
            });
            Rupee(g, slot, new Rectangle(left, top, rupee, rupee), matrix);
        }
        else if (!free)
            Rupee(g, slot, new Rectangle(left, top, rupee, rupee), null);
        g.Restore(saved2);
        Kit.DrawText(g, price, numeral, new Rectangle(left + rupee + gap, top + (row - numeral.Height) / 2, priceWidth, numeral.Height), colour, Line);
        if (!live)
            return;
        var button = new Rectangle(inside.X + (inside.Width - buttonWidth) / 2, top + row + S(12), buttonWidth, S(ButtonHeight));
        KitButton.PaintPill(g, button, text, font, true, asking, interactive && Hovered(button), false);
        if (!interactive)
            return;
        var number = quest.Number;
        Act(g, button, () => Choose(number, slot));
    }

    void Rupee(Graphics g, int slot, Rectangle box, System.Drawing.Imaging.ColorMatrix? grey)
    {
        if (_studio.Current?.Stamp(StudioArt.RupeeFamily, PriceRupees[Math.Clamp(slot, 0, PriceRupees.Length - 1)])?.Bitmap is not { } bitmap)
        {
            JournalArt.PlainDiamond(g, new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f), grey is null ? Kit.Rim : Kit.Faint);
            return;
        }
        var scale = Math.Min(box.Width / (float)bitmap.Width, box.Height / (float)bitmap.Height);
        var w = (int)Math.Round(bitmap.Width * scale);
        var h = (int)Math.Round(bitmap.Height * scale);
        var target = new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (grey is null)
        {
            g.DrawImage(bitmap, target);
            return;
        }
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetColorMatrix(grey);
        g.DrawImage(bitmap, target, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, attributes);
    }

    void Burst(Graphics g, PointF centre, double p, int slot)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var fade = (int)(255 * (1 - p));
        var ring = (float)(S(16) + p * S(110));
        using (var pen = new Pen(Color.FromArgb(fade, Kit.Gold), S(3) * (float)(1 - p) + 1))
            g.DrawEllipse(pen, centre.X - ring, centre.Y - ring, ring * 2, ring * 2);
        for (var i = 0; i < 12; i++)
        {
            var angle = i * Math.PI / 6 + p * 0.8;
            var spread = (float)(S(20) + p * S(120));
            var r = S(5) * (float)(1 - p * 0.6);
            var cx = centre.X + (float)Math.Cos(angle) * spread;
            var cy = centre.Y + (float)Math.Sin(angle) * spread;
            var points = new[] { new PointF(cx, cy - r), new PointF(cx + r * 0.6f, cy), new PointF(cx, cy + r), new PointF(cx - r * 0.6f, cy) };
            using var spark = new SolidBrush(Color.FromArgb(fade, i % 2 == 0 ? Kit.Gold : Color.FromArgb(0xFF, 0xF4, 0xD6)));
            g.FillPolygon(spark, points);
        }
        var rise = (float)(p * S(36));
        var font = Kit.Display(Kit.BodySize * 1.6f, this);
        var text = $"Hint {slot + 1} unlocked";
        var size = Kit.MeasureText(text, font, Size.Empty, Line);
        var alpha = p < 0.7 ? 255 : (int)(255 * (1 - (p - 0.7) / 0.3));
        using (var shade = new SolidBrush(Color.FromArgb(alpha * 3 / 4, 0x10, 0x0A, 0x06)))
            g.FillRectangle(shade, centre.X - size.Width / 2f - S(10), centre.Y - size.Height / 2f - rise - S(4), size.Width + S(20), size.Height + S(8));
        g.Restore(state);
        Kit.DrawText(g, text, font, new Rectangle((int)(centre.X - size.Width / 2f), (int)(centre.Y - size.Height / 2f - rise), size.Width + S(2), size.Height), Color.FromArgb(alpha, Kit.Gold), Line);
    }

    Bitmap? Blurred(GossipQuest quest, int slot, Rectangle box, Action<Graphics?, Rectangle, bool> content)
    {
        if (box.Width <= 0 || box.Height <= 0)
            return null;
        if (slot == 1 && (MapOf(quest) is not { Texture: { } texture } map || _textures.Texture(map.Area.Folder, texture).Art is null))
            return null;
        var key = (quest.Number, slot, box.Size);
        if (_blurred.TryGetValue(key, out var known))
            return known;
        foreach (var stale in _blurred.Keys.Where(k => k.Item1 == quest.Number && k.Item2 == slot).ToList())
        {
            _blurred[stale].Dispose();
            _blurred.Remove(stale);
        }
        var factor = S(Blurs[Math.Clamp(slot, 0, Blurs.Length - 1)]);
        var origin = new Rectangle(0, 0, box.Width, box.Height);
        using var small = new Bitmap(Math.Max(1, box.Width / factor), Math.Max(1, box.Height / factor));
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.FromArgb(0x12, 0x0E, 0x0C));
            g.ScaleTransform(small.Width / (float)box.Width, small.Height / (float)box.Height);
            content(g, origin, false);
        }
        var blurred = new Bitmap(box.Width, box.Height);
        using (var g = Graphics.FromImage(blurred))
        {
            g.Clear(Color.FromArgb(0x12, 0x0E, 0x0C));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(small, new Rectangle(1, 1, box.Width - 2, box.Height - 2));
            using var edge = new Pen(Kit.Frame);
            g.DrawRectangle(edge, 0, 0, box.Width - 1, box.Height - 1);
        }
        _blurred[key] = blurred;
        return blurred;
    }

    int Reveal(Graphics? g, GossipQuest quest, DateTime when, string? upload, bool hasPhoto, int x, int y, int inner, int room)
    {
        var pad = S(14);
        var gap = S(14);
        var numeral = Kit.Number(26f, this);
        var body = Kit.Regular(Kit.BodySize * 1.05f, this);
        var points = $"+{quest.Points}";
        var found = $"points · completed {LinkWatch.AsOf(when)}";
        var pointsWidth = Kit.MeasureText(points, numeral, Size.Empty, Line).Width + S(2);
        var foundWidth = Math.Min(Kit.MeasureText(found, body, Size.Empty, Line).Width + S(2), Math.Max(0, inner - pointsWidth - S(8)));
        var lineLeft = x + inner - foundWidth - S(8) - pointsWidth;
        Draw(g, points, numeral, new Rectangle(lineLeft, y, pointsWidth, numeral.Height), Kit.Gold);
        Draw(g, found, body, new Rectangle(lineLeft + pointsWidth + S(8), y + numeral.Height - body.Height - S(4), foundWidth, body.Height), Kit.Muted);
        var top = y + numeral.Height + S(12);
        var label = PlaceFont.Height + S(6);
        var aspect = MapAspect(quest);
        var space = Math.Max(S(SlotLeast), room - (top - y));
        Rectangle? photo = null;
        Rectangle tile;
        if (hasPhoto)
        {
            var row = (inner - gap - pad * 2 + (pad * 2 + label) * aspect) / (16f / 9f + aspect);
            var height = (int)Math.Min(row, space);
            if (height >= S(SlotLeast))
            {
                var photoWidth = height * 16 / 9;
                photo = new Rectangle(x, top, photoWidth, height);
                var tileWidth = Math.Min(inner - photoWidth - gap, (int)Math.Ceiling((height - pad * 2 - label) * aspect) + pad * 2);
                tile = new Rectangle(x + photoWidth + gap, top, tileWidth, height);
            }
            else
            {
                photo = new Rectangle(x, top, inner, inner * 9 / 16);
                var below = photo.Value.Bottom + gap;
                tile = new Rectangle(x, below, inner, pad * 2 + label + Math.Max(S(SlotLeast), (int)((inner - pad * 2) / aspect)));
            }
        }
        else
        {
            var mapHeight = Math.Max(S(SlotLeast), Math.Min(space - pad * 2 - label, (int)((inner - pad * 2) / aspect)));
            tile = new Rectangle(x, top, Math.Min(inner, (int)Math.Ceiling(mapHeight * aspect) + pad * 2), pad * 2 + label + mapHeight);
        }
        if (g is not null && photo is { } shot)
            Photo(g, quest, when, upload, shot);
        Tile(g, tile);
        MapInto(g, quest, Rectangle.Inflate(tile, -pad, -pad), MapMark.Spot, PlaceFont);
        return Math.Max(tile.Bottom, photo?.Bottom ?? 0) - y;
    }

    Font PlaceFont => Kit.Display(Kit.BodySize * 1.4f, this);

    float MapAspect(GossipQuest quest)
    {
        if (MapOf(quest) is { Texture: { } texture } hint && _textures.Texture(hint.Area.Folder, texture).Art is { } art && art.Opaque.Height > 0)
            return Math.Clamp(art.Opaque.Width / (float)art.Opaque.Height, 0.25f, 4f);
        return 1f;
    }

    string? Upload(GossipQuest quest, GossipState state) =>
        state.Photos.TryGetValue(quest.Number, out var document) ? _store.Recorded(document)?.Upload : null;

    void Photo(Graphics g, GossipQuest quest, DateTime when, string? upload, Rectangle box)
    {
        using (var back = new SolidBrush(Kit.Body))
            g.FillRectangle(back, box);
        if (upload is null)
        {
            Kit.DrawText(g, "The game's photo is on its way…", Kit.Regular(Kit.BodySize, this), box, Kit.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return;
        }
        var entry = new RecordEntry($"quest:{quest.Number}", when, quest.Title, EntryKind.Quest, upload, "");
        if (_cache.Get(entry, box.Width, out _) is not { } shot)
            return;
        var scale = Math.Max(box.Width / (float)shot.Width, box.Height / (float)shot.Height);
        var w = box.Width / scale;
        var h = box.Height / scale;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(shot, box, new RectangleF((shot.Width - w) / 2, (shot.Height - h) / 2, w, h), GraphicsUnit.Pixel);
        g.Restore(state);
        using var edge = new Pen(Kit.Rim);
        g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
    }

    int MapInto(Graphics? g, GossipQuest quest, Rectangle box, MapMark mark, Font? name = null)
    {
        var small = Kit.Regular(Kit.BodySize * 0.95f, this);
        if (_maps.Current is null)
            return Wrapped(g, "Reading the game's maps…", small, box.X, box.Y, box.Width, Kit.Faint);
        if (MapOf(quest) is not { } hint)
            return Wrapped(g, "The game has no map of the place this target stands in.", small, box.X, box.Y, box.Width, Kit.Faint);
        var area = hint.Area;
        var top = box.Y;
        var y = box.Y;
        var heading = name ?? small;
        Draw(g, _watch.AreaName(area), heading, new Rectangle(box.X, y, box.Width, heading.Height), name is null ? Kit.Muted : Kit.Rim);
        y += heading.Height + S(6);
        if (hint.Texture is not { } texture)
            return y - top + Wrapped(g, "The game has no map art for this place.", small, box.X, y, box.Width, Kit.Faint);
        var slot = _textures.Texture(area.Folder, texture);
        if (slot.Art is not { } art)
            return y - top + Wrapped(g, slot.Failed ? "The map could not be read from the install." : "Reading the map…", small, box.X, y, box.Width, Kit.Faint);
        _shownArt = art;
        var source = art.Opaque;
        var room = Math.Max(1, box.Height - (y - top));
        var scale = Math.Min(box.Width / (float)source.Width, room / (float)source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        var shown = new RectangleF(box.X + (box.Width - w) / 2, y, w, h);
        if (g is not null)
        {
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(art.Bitmap, shown, source, GraphicsUnit.Pixel);
            PointF At(double worldX, double worldZ)
            {
                var (u, v) = area.ToTexture(worldX, worldZ, art.Bitmap.Width, art.Bitmap.Height);
                return new PointF(shown.X + (float)(u - source.X) * scale, shown.Y + (float)(v - source.Y) * scale);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (mark == MapMark.Spot)
            {
                var at = At(hint.Spot.X, hint.Spot.Z);
                var r = Math.Max(S(14), Math.Min(w, h) * Ring);
                using (var shade = new Pen(Color.FromArgb(200, 0x16, 0x0F, 0x0A), S(6)))
                    g.DrawEllipse(shade, at.X - r, at.Y - r, r * 2, r * 2);
                using (var pen = new Pen(Kit.Gold, S(3)))
                    g.DrawEllipse(pen, at.X - r, at.Y - r, r * 2, r * 2);
            }
            else if (mark == MapMark.Area)
            {
                var angle = quest.Number * 2.399963229728653;
                var centre = At(hint.Spot.X + Math.Cos(angle) * AreaRadius * AreaShift, hint.Spot.Z + Math.Sin(angle) * AreaRadius * AreaShift);
                var edge = At(hint.Spot.X + AreaRadius, hint.Spot.Z);
                var r = Math.Max(S(18), Math.Abs(edge.X - At(hint.Spot.X, hint.Spot.Z).X));
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(centre.X - r, centre.Y - r, r * 2, r * 2);
                    using var fill = new PathGradientBrush(path)
                    {
                        CenterPoint = centre,
                        CenterColor = Color.FromArgb(120, Kit.Gold),
                        SurroundColors = new[] { Color.FromArgb(40, Kit.Gold) }
                    };
                    g.FillPath(fill, path);
                }
                using (var rim = new Pen(Color.FromArgb(170, Kit.Gold), S(2)) { DashStyle = DashStyle.Dash })
                    g.DrawEllipse(rim, centre.X - r, centre.Y - r, r * 2, r * 2);
            }
            g.Restore(state);
        }
        return (int)Math.Ceiling(y + h - top);
    }

    (MapArea Area, string? Texture, GossipSpot Spot)? MapOf(GossipQuest quest)
    {
        return _maps.Current is { } data ? GossipQuests.MapOf(data, quest.Spots.OrderBy(s => Matches(s.Stage) ? 0 : 1)) : null;
    }

    bool Matches(string stage) => _age switch
    {
        0 => stage.Contains("_Child", StringComparison.Ordinal),
        1 => stage.Contains("_Adult", StringComparison.Ordinal),
        _ => false
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cache.Ready -= Invalidate;
            _timer.Dispose();
            _arm.Dispose();
            _textures.Dispose();
            ForgetBlur();
        }
        base.Dispose(disposing);
    }
}
