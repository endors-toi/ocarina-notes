using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class QuestListView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    const int Pad = 12;
    const int Gap = 12;
    const int IconSize = 34;
    const int TileLeast = 300;
    const int ButtonHeight = 30;

    public const string Landmark = "Landmark";

    readonly StudioArt _studio;
    readonly Action<int> _pick;
    GossipState? _state;
    IReadOnlySet<string> _gone = new HashSet<string>();
    IReadOnlySet<int> _visited = new HashSet<int>();
    bool _hideCompleted;
    int? _offer;
    bool _near;
    string? _filter;
    string _search = "";

    public QuestListView(StudioArt studio, Action<int> pick)
    {
        _studio = studio;
        _pick = pick;
    }

    public void Show(GossipState state, IReadOnlySet<string> gone, int? offer, bool near, IReadOnlySet<int> visited)
    {
        _state = state;
        _gone = gone;
        _offer = offer;
        _near = near;
        _visited = visited;
        Relayout();
    }

    public (int Points, int TotalPoints, int Completed, int Total) VisibleCounts()
    {
        if (_state is not { } state)
            return (0, 0, 0, 0);
        var offered = state.Active is not null ? _offer : null;
        var visible = GossipTable.Quests.Where(q => IsVisible(q, state, offered)).ToList();
        var completed = visible.Where(q => state.Done.ContainsKey(q.Number)).ToList();
        return (completed.Sum(q => q.Points), visible.Sum(q => q.Points), completed.Count, visible.Count);
    }

    public void Narrow(string? filter, string search)
    {
        if (filter == _filter && search == _search)
            return;
        _filter = filter;
        _search = search;
        AutoScrollPosition = Point.Empty;
        Relayout();
    }

    bool Passes(GossipQuest quest) =>
        (_filter is null || (_filter == Landmark ? !quest.IsStone : quest.IsStone && quest.Action == _filter))
        && (_search.Length == 0 || quest.Title.Contains(_search, StringComparison.CurrentCultureIgnoreCase) || quest.Rumor.Contains(_search, StringComparison.CurrentCultureIgnoreCase));

    bool IsVisible(GossipQuest quest, GossipState state, int? offered) =>
        _visited.Contains(quest.Number) || quest.Number == offered || state.Active == quest.Number || state.Done.ContainsKey(quest.Number);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HideCompleted
    {
        get => _hideCompleted;
        set
        {
            if (_hideCompleted == value)
                return;
            _hideCompleted = value;
            AutoScrollPosition = Point.Empty;
            Relayout();
        }
    }

    public static string? ActionIcon(string? action) => action switch
    {
        "Shoot" => "Weapon_Range_SlingShot",
        "Hit" => "Weapon_Sword_Kokiri",
        "Fire" => "Item_DinFire",
        "Bomb" => "Item_Bomb",
        "Hammer" => "Item_Hammer",
        _ => null
    };

    public static string Status(GossipQuest quest, GossipState state, IReadOnlySet<string> gone) =>
        state.Done.ContainsKey(quest.Number) ? "Completed"
        : quest.Stone is { } stone && gone.Contains(stone) ? "Stone gone"
        : state.Active == quest.Number ? "Active"
        : InProgress(quest, state) ? HintsBought
        : "";

    public const string HintsBought = "Hinted";

    public static bool InProgress(GossipQuest quest, GossipState state) =>
        !state.Done.ContainsKey(quest.Number) && state.Hints.GetValueOrDefault(quest.Number) > 0;

    public static string Kind(GossipQuest quest) => quest.IsStone ? $"Gossip Stone · {quest.Action}" : "Landmark";

    public static void DrawIcon(Graphics? g, StudioAssets? art, GossipQuest quest, Rectangle box)
    {
        if (g is null)
            return;
        var name = quest.IsStone ? ActionIcon(quest.Action) : "Armor_GlassTruth";
        if (name is not null && art?.Stamp(StudioArt.ItemFamily, name)?.Bitmap is { } bitmap)
        {
            var scale = Math.Min(box.Width / (float)bitmap.Width, box.Height / (float)bitmap.Height);
            var w = bitmap.Width * scale;
            var h = bitmap.Height * scale;
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(bitmap, new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
            g.Restore(state);
        }
        else
            JournalArt.PlainDiamond(g, new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f), Kit.Plain);
    }

    protected override int Lay(Graphics? g, int width)
    {
        if (_state is not { } state)
            return 0;
        var bold = Kit.Bold(Kit.BodySize * 1.05f, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var button = Kit.Bold(Kit.BodySize, this);
        var gap = S(Gap);
        var columns = width - S(2) >= S(TileLeast) * 2 + gap ? 2 : 1;
        var tileWidth = Math.Max(1, (width - S(2) - gap * (columns - 1)) / columns);
        var art = _studio.Current;
        var pad = S(Pad);
        var inner = Math.Max(1, tileWidth - pad * 2 - S(IconSize) - S(10));
        var foot = Math.Max(small.Height, S(ButtonHeight));
        const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var offered = state.Active is not null ? _offer : null;
        var quests = GossipTable.Quests
            .Where(q => !_hideCompleted || !state.Done.ContainsKey(q.Number))
            .Where(Passes)
            .Where(q => IsVisible(q, state, offered))
            .OrderBy(q => InProgress(q, state) ? 0 : 1)
            .ThenBy(q => q.Number == offered ? 0 : 1)
            .ThenBy(q => state.Done.ContainsKey(q.Number) ? 1 : 0)
            .ThenBy(q => q.Points)
            .ThenBy(q => q.Number)
            .ToList();
        var y = S(4);
        if (quests.Count == 0)
        {
            var empty = _filter is not null || _search.Length > 0 ? "No quest matches."
                : state.Done.Count == GossipTable.Quests.Length ? "Every quest is completed."
                : "Quests appear as Link visits their places.";
            Draw(g, empty, small, new Rectangle(0, y, width, small.Height), Kit.Faint);
            return y + small.Height;
        }
        for (var row = 0; row < quests.Count; row += columns)
        {
            var slice = quests.Skip(row).Take(columns).ToList();
            var height = slice.Max(q => pad + bold.Height + S(4) + Kit.MeasureText(q.Rumor, small, new Size(inner, 0), wrap).Height + S(10) + foot + pad);
            for (var i = 0; i < slice.Count; i++)
            {
                var quest = slice[i];
                var tile = new Rectangle(i * (tileWidth + gap), y, tileWidth, height);
                var active = state.Active == quest.Number;
                var isDone = state.Done.ContainsKey(quest.Number);
                if (g is not null)
                {
                    using (var fill = new SolidBrush(active ? Color.FromArgb(0x2C, 0x22, 0x16) : isDone && Hovered(tile) ? Color.FromArgb(0x1C, 0x16, 0x11) : Color.FromArgb(0x12, 0x0E, 0x0C)))
                        g.FillRectangle(fill, tile);
                    using var edge = new Pen(active ? Kit.Rim : Kit.Frame, active ? S(2) : 1);
                    g.DrawRectangle(edge, tile.X, tile.Y, tile.Width - 1, tile.Height - 1);
                }
                var number = quest.Number;
                if (isDone)
                    Act(g, tile, () => _pick(number));
                var icon = new Rectangle(tile.X + pad, tile.Y + pad, S(IconSize), S(IconSize));
                DrawIcon(g, art, quest, icon);
                var x = icon.Right + S(10);
                var status = Status(quest, state, _gone);
                var tag = $"{quest.Points} pts";
                var tagWidth = Kit.MeasureText(tag, small, Size.Empty, Line).Width + S(2);
                var nearby = quest.Number == offered ? _near ? "Near Link" : "Suggested" : null;
                var nearWidth = nearby is null ? 0 : Kit.MeasureText(nearby, small, Size.Empty, Line).Width + S(2);
                var titleRoom = Math.Max(0, inner - tagWidth - S(6) - (nearby is null ? 0 : nearWidth + S(10)));
                Draw(g, quest.Title, bold, new Rectangle(x, tile.Y + pad, titleRoom, bold.Height), Kit.Text);
                Draw(g, tag, small, new Rectangle(tile.Right - pad - tagWidth, tile.Y + pad + (bold.Height - small.Height) / 2, tagWidth, small.Height), Kit.Faint);
                if (nearby is not null)
                    Draw(g, nearby, small, new Rectangle(tile.Right - pad - tagWidth - S(10) - nearWidth, tile.Y + pad + (bold.Height - small.Height) / 2, nearWidth, small.Height), Kit.Gold);
                var line = tile.Y + pad + bold.Height + S(4);
                var rumorHeight = Kit.MeasureText(quest.Rumor, small, new Size(inner, 0), wrap).Height;
                if (g is not null)
                    Kit.DrawText(g, quest.Rumor, small, new Rectangle(x, line, inner, rumorHeight), Kit.Muted, wrap);
                var footTop = tile.Bottom - pad - foot;
                var right = tile.Right - pad;
                var kindWidth = inner;
                var pickable = status.Length == 0 || status == HintsBought;
                if (pickable)
                {
                    const string label = "Set as Active";
                    var pill = new Rectangle(0, footTop + (foot - S(ButtonHeight)) / 2, Kit.MeasureText(label, button, Size.Empty, Line).Width + S(40), S(ButtonHeight));
                    pill.X = right - pill.Width;
                    if (g is not null)
                        KitButton.PaintPill(g, pill, label, button, true, false, Hovered(pill), false);
                    Act(g, pill, () => _pick(number));
                    right = pill.X - S(10);
                    kindWidth = Math.Max(0, right - x);
                }
                if (status.Length > 0)
                {
                    var statusWidth = Kit.MeasureText(status, bold, Size.Empty, Line).Width + S(2);
                    Draw(g, status, bold, new Rectangle(right - statusWidth, footTop + (foot - bold.Height) / 2, statusWidth, bold.Height),
                        isDone ? Kit.Leaf : status == "Stone gone" ? Kit.Plain : Kit.Gold);
                    kindWidth = Math.Max(0, right - statusWidth - S(10) - x);
                }
                Draw(g, Kind(quest), small, new Rectangle(x, footTop + (foot - small.Height) / 2, kindWidth, small.Height), Kit.Faint);
            }
            y += height + gap;
        }
        return y;
    }
}
