using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public sealed class ProgressPanel : OverviewPanel
{
    const float NumeralMost = 40f;
    const float NumeralLeast = 26f;
    const int SwitchSide = 28;
    const int SwitchWidth = 42;
    const int SwitchGap = 4;
    const int Spacing = 14;
    const int BarHeight = 6;
    const int CardPad = 12;
    const int CountIcon = 30;
    const int TileIcon = 26;
    const int TileGap = 8;
    const int CategoryLeast = 150;
    const string Of = "of the adventure";
    const string More = "Show more";
    const string Less = "Show less";


    static readonly ObjectiveKind[] Order = { ObjectiveKind.Story, ObjectiveKind.Sidequest, ObjectiveKind.Gossip, ObjectiveKind.Area };

    static readonly Dictionary<string, string> Short = new(StringComparer.Ordinal)
    {
        ["Places discovered"] = "Places",
        ["Story quests completed"] = "Story",
        ["Songs learned"] = "Songs",
        ["Treasure chests opened"] = "Chests",
        ["Pieces of Heart found"] = "Hearts",
        ["Gold Skulltulas defeated"] = "Skulltulas",
        ["Dungeon rooms explored"] = "Rooms",
        ["Dungeon floors explored"] = "Floors",
        ["Kinds of enemies defeated"] = "Enemies",
        ["Business Scrubs met"] = "Scrubs",
        ["Magic beans planted"] = "Beans",
        ["Shops, games and fountains found"] = "Shops"
    };

    static readonly Dictionary<string, JournalPage> Opens = new(StringComparer.Ordinal)
    {
        ["Places discovered"] = JournalPage.Map,
        ["Story quests completed"] = JournalPage.Threads,
        ["Songs learned"] = JournalPage.Ocarina,
        ["Treasure chests opened"] = JournalPage.Map,
        ["Pieces of Heart found"] = JournalPage.Map,
        ["Gold Skulltulas defeated"] = JournalPage.Map
    };

    readonly StudioArt _studio;
    readonly Action<JournalPage, string?> _navigate;
    readonly Action<bool> _tabChanged;
    ProgressReading? _reading;
    string? _area;
    int? _areaIndex;
    PlaceCompletion _completion = PlaceCompletion.None;
    IReadOnlyList<KindCount> _counts = Array.Empty<KindCount>();
    string? _message = OverviewView.NoPlace;
    bool _live;
    IReadOnlyList<Objective> _objectives = Array.Empty<Objective>();
    string _empty = "";
    bool _breakdown;
    bool _expanded;

    public ProgressPanel(StudioArt studio, Logger log, Action<JournalPage, string?> navigate, bool breakdown, Action<bool> tabChanged) : base("Adventure Progress", log)
    {
        _studio = studio;
        _navigate = navigate;
        _breakdown = breakdown;
        _tabChanged = tabChanged;
    }

    public void ShowReading(ProgressReading? reading)
    {
        _reading = reading;
        Invalidate();
    }

    public void ShowPlace(string? area, int? index, PlaceCompletion completion, IReadOnlyList<KindCount> counts, string? message, bool live)
    {
        if (area == _area && index == _areaIndex && message == _message && live == _live && counts.SequenceEqual(_counts) && completion.Text == _completion.Text
            && completion.MissedByKind.OrderBy(k => k.Key).SequenceEqual(_completion.MissedByKind.OrderBy(k => k.Key)))
            return;
        _area = area;
        _areaIndex = index;
        _completion = completion;
        _counts = counts;
        _message = message;
        _live = live;
        Invalidate();
    }

    public void ShowObjectives(IReadOnlyList<Objective> objectives, string empty)
    {
        if (objectives.SequenceEqual(_objectives) && empty == _empty)
            return;
        _objectives = objectives;
        _empty = empty;
        Invalidate();
    }

    IReadOnlyList<Objective> Shown() =>
        Order.SelectMany(kind => _objectives.Where(o => o.Kind == kind).Take(_expanded ? Objectives.PerKind : 1)).ToList();

    bool Expandable => Order.Any(kind => _objectives.Count(o => o.Kind == kind) > 1);

    static string KindTag(ObjectiveKind kind) => kind switch
    {
        ObjectiveKind.Story => "Story",
        ObjectiveKind.Sidequest => "Sidequest",
        ObjectiveKind.Gossip => "Gossip",
        _ => "Area"
    };

    void Switch(bool breakdown)
    {
        if (breakdown == _breakdown)
            return;
        _breakdown = breakdown;
        _tabChanged(_breakdown);
        Invalidate();
    }

    int SwitchesWidth => S(SwitchWidth) * 2 + S(SwitchGap);

    void OpenMap(int? area) => _navigate(JournalPage.Map, area?.ToString(CultureInfo.InvariantCulture));

    protected override void PaintPanel(Graphics g)
    {
        var y = PaintHero(g);
        PaintSwitch(g);
        var area = new Rectangle(0, y, Width, Math.Max(0, Height - y));
        if (_breakdown)
            PaintBreakdown(g, area);
        else
            PaintObjectives(g, area);
    }

    void PaintSwitch(Graphics g)
    {
        var side = S(SwitchSide);
        var width = S(SwitchWidth);
        var x = Width - SwitchesWidth;
        Selector(g, new Rectangle(x, 0, width, side), KitGlyph.Target, !_breakdown, () => Switch(false));
        Selector(g, new Rectangle(x + width + S(SwitchGap), 0, width, side), KitGlyph.Chart, _breakdown, () => Switch(true));
    }

    int PaintHero(Graphics g)
    {
        var body = Kit.Regular(Kit.BodySize, this);
        if (_reading is not { } reading)
        {
            Kit.DrawText(g, "Progress shows once the game saves or connects", body, new Rectangle(0, 0, Math.Max(0, Width - SwitchesWidth - S(8)), body.Height), Kit.Faint, Plain);
            return body.Height + S(Spacing);
        }
        var numeral = Kit.Number(Height < S(420) ? NumeralLeast : NumeralMost, this);
        var y = numeral.Height + S(4);
        var bounds = new Rectangle(0, 0, Width, y + S(BarHeight));
        var hovered = Hovered(bounds);
        var percent = $"{reading.Percent}%";
        var width = Measure(percent, numeral);
        Kit.DrawText(g, percent, numeral, new Rectangle(0, 0, width, numeral.Height), hovered ? Kit.Gold : Kit.Rim, Plain);
        if (width + S(8) + Measure(Of, body) <= Width - SwitchesWidth - S(8))
            Kit.DrawText(g, Of, body, new Rectangle(width + S(8), Math.Max(0, numeral.Height - body.Height - S(4)), Measure(Of, body), body.Height), hovered ? Kit.Text : Kit.Muted, Plain);
        Bar(g, new Rectangle(0, y, Width - S(2), S(BarHeight)), reading.Completion, hovered ? Kit.Gold : Kit.Rim);
        Act(bounds, () => _navigate(JournalPage.PlayData, null));
        return bounds.Bottom + S(Spacing);
    }

    int? PercentHere() => _completion.Applies && _completion.Done + _completion.Missed > 0 ? _completion.Done * 100 / (_completion.Done + _completion.Missed) : null;

    int PositionHeight(bool labels)
    {
        var caps = Kit.Bold(Kit.BodySize * 0.8f, this);
        var name = Kit.Bold(Kit.BodySize * 1.3f, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var tiles = S(8) * 2 + Math.Max(S(CountIcon), Kit.Number(Kit.BodySize * 1.4f, this).Height + (labels ? S(2) + small.Height : 0));
        return S(CardPad) * 2 + caps.Height + S(6) + name.Height + S(12) + tiles;
    }

    int TileHeight(Font bold, Font small) => S(10) * 2 + Math.Max(S(TileIcon), bold.Height + S(4) + small.Height);

    int UpNextHeight(int count, int columns, bool toggle)
    {
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var heading = Kit.Bold(Kit.BodySize * 1.1f, this);
        var rows = Math.Max(1, (count + columns - 1) / columns);
        var height = heading.Height + S(10) + rows * TileHeight(bold, small) + (rows - 1) * S(TileGap);
        return toggle ? height + S(10) + PillSize(More, small).Height : height;
    }

    void PaintObjectives(Graphics g, Rectangle area)
    {
        var shown = Shown();
        var columns = _expanded ? 2 : 1;
        var toggle = _expanded || Expandable;
        var want = UpNextHeight(shown.Count, columns, toggle) + S(Spacing);
        int? position = PositionHeight(true) + want <= area.Height ? PositionHeight(true)
            : PositionHeight(false) + want <= area.Height || !_expanded ? PositionHeight(false)
            : null;
        var y = area.Y;
        if (position is { } height)
        {
            PaintPosition(g, new Rectangle(area.X, y, area.Width, height), height == PositionHeight(true));
            y += height + S(Spacing);
        }
        PaintUpNext(g, new Rectangle(area.X, y, area.Width, Math.Max(0, area.Bottom - y)), shown, columns, toggle);
    }

    void PaintPosition(Graphics g, Rectangle card, bool labels)
    {
        var hovered = Hovered(card);
        Tile(g, card, hovered);
        var pad = S(CardPad);
        var caps = Kit.Bold(Kit.BodySize * 0.8f, this);
        var nameFont = Kit.Bold(Kit.BodySize * 1.3f, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var x = card.X + pad;
        var inner = card.Width - pad * 2;
        var y = card.Y + pad;
        KitGlyphs.Paint(g, KitGlyph.Pin, new RectangleF(x, y, caps.Height, caps.Height), Kit.Rim);
        Kit.DrawText(g, _live ? "CURRENT POSITION" : "LATEST POSITION", caps, new Rectangle(x + caps.Height + S(6), y, Math.Max(0, inner - caps.Height - S(6)), caps.Height), Kit.Rim, Plain);
        y += caps.Height + S(6);
        var line = nameFont.Height;
        var room = inner;
        if (_area is { } name)
        {
            var badge = PercentHere() is { } percent ? $"{percent}% complete" : null;
            var badgeSize = badge is null ? Size.Empty : BadgeSize(badge, small);
            var nameRoom = badge is null ? room : Math.Max(0, room - badgeSize.Width - S(10));
            var shown = Trimmed(name, nameFont, nameRoom);
            Kit.DrawText(g, shown, nameFont, new Rectangle(x, y, nameRoom + 2, nameFont.Height), hovered ? Kit.Gold : Kit.Text, Plain);
            if (badge is not null && Measure(shown, nameFont) + S(10) + badgeSize.Width <= room)
                Badge(g, new Rectangle(x + Measure(shown, nameFont) + S(10), y + (line - badgeSize.Height) / 2, badgeSize.Width, badgeSize.Height), badge, small, PercentHere() == 100 ? Kit.Leaf : Kit.Rim);
        }
        else if (_message is { } message)
            Fitted(g, message, body, new Rectangle(x, y + (line - body.Height) / 2, room, body.Height), Kit.Faint);
        y += line + S(12);
        var tileHeight = Math.Max(0, card.Bottom - pad - y);
        var area = _areaIndex;
        Act(card, () => OpenMap(area));
        if (_area is not null && _counts.Count == 0 && _message is { } nothing)
        {
            Message(g, nothing, new Rectangle(x, y, inner, tileHeight), Kit.Faint, TextFormatFlags.VerticalCenter);
            return;
        }
        if (_counts.Count == 0)
            return;
        var gap = S(TileGap);
        var width = (inner - gap * (_counts.Count - 1)) / _counts.Count;
        var numeral = Kit.Number(Kit.BodySize * 1.4f, this);
        var icon = Math.Min(S(CountIcon), Math.Max(0, tileHeight - S(8)));
        for (var i = 0; i < _counts.Count; i++)
        {
            var count = _counts[i];
            var bounds = new Rectangle(x + i * (width + gap), y, width, tileHeight);
            Tile(g, bounds, false);
            var complete = count.Done == count.Total;
            if (icon > 0)
            {
                var drawn = icon * 128 / 80;
                var bitmap = complete ? MapCanvas.MarkerIcon(count.Kind, ItemState.Done, drawn) : MapCanvas.KindIcon(count.Kind, drawn);
                var clip = g.Save();
                g.SetClip(bounds);
                g.DrawImageUnscaled(bitmap, bounds.X + S(8) + (icon - drawn) / 2, bounds.Y + (bounds.Height - drawn) / 2);
                g.Restore(clip);
            }
            var textX = bounds.X + S(8) + icon + S(8);
            var textRoom = Math.Max(0, bounds.Right - S(6) - textX);
            var value = count.Unknown == count.Total ? $"–/{count.Total}" : $"{count.Done}/{count.Total}";
            var label = LinkWatch.KindPlural(count.Kind);
            label = char.ToUpper(label[0], CultureInfo.CurrentCulture) + label[1..];
            var block = numeral.Height + (labels ? S(2) + small.Height : 0);
            var top = bounds.Y + (bounds.Height - block) / 2;
            Fitted(g, value, numeral, new Rectangle(textX, top, textRoom, numeral.Height), complete ? Kit.Leaf : Kit.Rim);
            if (labels)
                Fitted(g, label, small, new Rectangle(textX, top + numeral.Height + S(2), textRoom, small.Height), Kit.Muted);
        }
    }

    void PaintUpNext(Graphics g, Rectangle area, IReadOnlyList<Objective> list, int columns, bool toggle)
    {
        if (area.Height <= 0)
            return;
        var bold = Kit.Bold(Kit.BodySize, this);
        var heading = Kit.Bold(Kit.BodySize * 1.1f, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var y = area.Y;
        var headingWidth = Measure("Up next", heading);
        Kit.DrawText(g, "Up next", heading, new Rectangle(area.X, y, headingWidth, heading.Height), Kit.Text, Plain);
        y += heading.Height + S(10);
        if (list.Count == 0)
        {
            Message(g, _empty, new Rectangle(area.X, y, area.Width, Math.Max(0, area.Bottom - y)), Kit.Faint);
            return;
        }
        var gap = S(TileGap);
        var tileHeight = TileHeight(bold, small);
        var tileWidth = (area.Width - gap * (columns - 1)) / columns;
        var pill = PillSize(_expanded ? Less : More, small);
        var below = toggle ? S(10) + pill.Height : 0;
        var rows = Math.Max(0, (area.Bottom - y - below + gap) / (tileHeight + gap));
        var shown = Math.Min(list.Count, rows * columns);
        for (var i = 0; i < shown; i++)
            PaintObjective(g, list[i], new Rectangle(area.X + i % columns * (tileWidth + gap), y + i / columns * (tileHeight + gap), tileWidth, tileHeight), bold, small);
        if (!toggle)
            return;
        var used = (shown + columns - 1) / columns;
        var py = y + used * tileHeight + Math.Max(0, used - 1) * gap + S(10);
        if (py + pill.Height > area.Bottom)
            return;
        Pill(g, new Rectangle(area.X + (area.Width - pill.Width) / 2, py, pill.Width, pill.Height), _expanded ? Less : More, small, () =>
        {
            _expanded = !_expanded;
            Invalidate();
        });
    }

    void PaintObjective(Graphics g, Objective objective, Rectangle bounds, Font bold, Font small)
    {
        var hovered = Hovered(bounds);
        Tile(g, bounds, hovered);
        var icon = S(TileIcon);
        var pad = S(10);
        DrawIcon(g, objective, new Rectangle(bounds.X + pad, bounds.Y + (bounds.Height - icon) / 2, icon, icon));
        var x = bounds.X + pad + icon + S(10);
        var room = Math.Max(0, bounds.Right - pad - x);
        var tagFont = Kit.Regular(Kit.BodySize * 0.8f, this);
        var tag = KindTag(objective.Kind);
        var tagSize = BadgeSize(tag, tagFont);
        var block = objective.Detail.Length == 0 ? bold.Height : bold.Height + S(4) + small.Height;
        var top = bounds.Y + (bounds.Height - block) / 2;
        var showTag = room >= S(100) + tagSize.Width;
        var textRoom = showTag ? room - tagSize.Width - S(8) : room;
        Fitted(g, objective.Text, bold, new Rectangle(x, top, textRoom, bold.Height), hovered || objective.Prompt ? Kit.Gold : Kit.Text);
        if (showTag)
            Badge(g, new Rectangle(bounds.Right - pad - tagSize.Width, top + (bold.Height - tagSize.Height) / 2, tagSize.Width, tagSize.Height), tag, tagFont, Kit.Faint);
        if (objective.Detail.Length > 0)
            Fitted(g, objective.Detail, small, new Rectangle(x, top + bold.Height + S(4), room, small.Height), Kit.Muted);
        Act(bounds, () => _navigate(objective.Kind switch
        {
            ObjectiveKind.Gossip => JournalPage.Gossip,
            ObjectiveKind.Area => JournalPage.Map,
            _ => JournalPage.Threads
        }, objective.Kind == ObjectiveKind.Area ? objective.Area?.ToString(CultureInfo.InvariantCulture) : null));
    }

    void DrawIcon(Graphics g, Objective objective, Rectangle box)
    {
        if (objective.Kind == ObjectiveKind.Gossip && objective.Quest is { } number && GossipQuests.Quest(number) is { } quest)
        {
            QuestListView.DrawIcon(g, _studio.Current, quest, box);
            return;
        }
        var icon = objective.Kind switch
        {
            ObjectiveKind.Gossip => KitArt.GossipIcon,
            ObjectiveKind.Area => KitArt.MapIcon,
            _ => KitArt.ThreadsIcon
        };
        JournalArt.DrawIcon(g, Kit.ArtOf(this), icon, Kit.Text, box, false, Kit.Plain);
    }

    void PaintBreakdown(Graphics g, Rectangle area)
    {
        if (_reading is not { } reading)
        {
            Message(g, "Progress shows once the game saves or connects", area, Kit.Faint);
            return;
        }
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var bold = Kit.Bold(Kit.BodySize * 1.05f, this);
        var tagFont = Kit.Regular(Kit.BodySize * 0.8f, this);
        var gap = S(TileGap);
        var columns = area.Width >= S(CategoryLeast) * 3 + gap * 2 ? 3 : area.Width >= S(CategoryLeast) * 2 + gap ? 2 : 1;
        var count = reading.Categories.Count;
        var rows = (count + columns - 1) / columns;
        var full = S(10) * 2 + small.Height + S(4) + bold.Height + S(6) + S(4);
        var compact = S(8) * 2 + Math.Max(small.Height, bold.Height) + S(6) + S(4);
        var roomy = rows * full + (rows - 1) * gap <= area.Height;
        var height = roomy ? full : Math.Min(compact, Math.Max(0, (area.Height - (rows - 1) * gap) / Math.Max(1, rows)));
        var width = (area.Width - gap * (columns - 1)) / columns;
        for (var i = 0; i < count; i++)
        {
            var category = reading.Categories[i];
            var bounds = new Rectangle(area.X + i % columns * (width + gap), area.Y + i / columns * (height + gap), width, height);
            var opens = Opens.TryGetValue(category.Label, out var page) ? page : (JournalPage?)null;
            var hovered = opens is not null && Hovered(bounds);
            Tile(g, bounds, hovered);
            var complete = category.Total > 0 && category.Done >= category.Total;
            var colour = complete ? Kit.Leaf : Kit.Gold;
            var pad = roomy ? S(10) : S(8);
            var x = bounds.X + pad;
            var inner = Math.Max(0, bounds.Width - pad * 2);
            var value = $"{category.Done}/{category.Total}";
            var tag = complete ? BadgeSize("100%", tagFont) : Size.Empty;
            if (roomy)
            {
                var labelRoom = complete ? inner - tag.Width - S(6) : inner;
                var label = Measure(category.Label, small) <= labelRoom ? category.Label : Short.GetValueOrDefault(category.Label, category.Label);
                Fitted(g, label, small, new Rectangle(x, bounds.Y + pad, labelRoom, small.Height), Kit.Muted);
                if (complete)
                    Badge(g, new Rectangle(bounds.Right - pad - tag.Width, bounds.Y + pad + (small.Height - tag.Height) / 2, tag.Width, tag.Height), "100%", tagFont, Kit.Leaf);
                var vy = bounds.Y + pad + small.Height + S(4);
                Kit.DrawText(g, value, bold, new Rectangle(x, vy, inner, bold.Height), hovered ? Kit.Text : colour, Plain);
                Bar(g, new Rectangle(x, vy + bold.Height + S(6), inner, S(4)), category.Total == 0 ? 0 : category.Done / (double)category.Total, colour);
            }
            else
            {
                var valueWidth = Measure(value, bold);
                var top = bounds.Y + pad;
                Kit.DrawText(g, value, bold, new Rectangle(bounds.Right - pad - valueWidth, top, valueWidth, bold.Height), hovered ? Kit.Text : colour, Plain);
                var room = Math.Max(0, inner - valueWidth - S(8));
                var label = Measure(category.Label, small) <= room ? category.Label : Short.GetValueOrDefault(category.Label, category.Label);
                Fitted(g, label, small, new Rectangle(x, top + (bold.Height - small.Height) / 2, room, small.Height), Kit.Muted);
                Bar(g, new Rectangle(x, top + Math.Max(small.Height, bold.Height) + S(6), inner, S(4)), category.Total == 0 ? 0 : category.Done / (double)category.Total, colour);
            }
            if (opens is { } target)
                Act(bounds, () => _navigate(target, null));
        }
    }
}
