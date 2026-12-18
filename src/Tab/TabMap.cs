using System.Globalization;

namespace OcarinaNotes;

public sealed class TabMap
{
    const int TextureWidth = 2000;
    const int TextureHeight = 1440;
    const float MapX = -600;
    const float MapY = -130;
    const float MapWidth = 2000;
    const float MapHeight = 1440;
    const float Faded = 0.5f;
    const float ArtScale = 0.5f;
    const float IconScale = 0.28f;
    const float ButtonArtScale = 0.45f;
    const float ButtonIconScale = 0.26f;
    const string StoneIcon = "Armor_Child_Mask_Truth";
    const string HoleIcon = "Item_AgonyStone";
    const string ScrubIcon = "Item_ScrubBusinessSeed";
    const string TokenIcon = "Item_Token_Gold";
    const string BeanIcon = "Item_MagicBean";

    readonly Logger _log;
    readonly Config _config;
    readonly MapCatalog _maps;
    readonly MessageNames _names;
    readonly SceneData _scenes;
    readonly Func<LinkWatch?> _where;
    int? _area;
    string? _floor;
    bool _found;

    public TabMap(Logger log, Config config, MapCatalog maps, MessageNames names, SceneData scenes, Func<LinkWatch?> where)
    {
        _log = log;
        _config = config;
        _maps = maps;
        _names = names;
        _scenes = scenes;
        _where = where;
    }

    public static string Ring => TabLayout.MapRings[0];

    sealed record Shown(MapItem Item, ItemState State, bool Locked, float X, float Y);

    sealed record Place(MapCatalogData Data, MapArea? Area, int Age, string? Token, FollowedArea? Followed, ItemFlags? Flags, HashSet<int> Hidden, SessionView? View, LinkWatch? Watch);

    static string Text(string part, string pane) => $"{part}/{pane}";

    static void Words(List<TabOp> ops, string part, string pane, string text) => ops.Add(TabOp.Words(Text(part, pane), text));

    static string Count(int n) => n.ToString("#,0", CultureInfo.CurrentCulture);

    string AreaName(MapArea area) => _names.Location(area.Label) ?? _names.Place(area.Stages.FirstOrDefault() ?? area.Label) ?? area.Label;

    string FloorName(MapFloor floor) => _names.Floor(floor.FloorNum) ?? floor.Token;

    Place? Situation()
    {
        if (_maps.Current is not { } data || data.Areas.Count == 0)
            return null;
        var watch = _where();
        var view = watch?.OpenView();
        var flags = watch?.Flags(view);
        var followed = watch?.Followed(data, view);
        var hidden = LinkWatch.HiddenAreas(data, flags, followed?.Area, _config.SpoilerMap);
        var area = _area is { } chosen && chosen < data.Areas.Count ? data.Areas[chosen] : followed?.Area;
        var age = watch?.LinkAge(view) ?? followed?.Age ?? 0;
        string? token = null;
        if (area is not null)
        {
            if (!area.IsDungeon && !area.Ages.ContainsKey(age) && area.Ages.Count > 0)
                age = area.Ages.Keys.Min();
            if (area.IsDungeon)
            {
                var floors = FloorsWithItems(area);
                token = _floor is { } kept && area.Floor(kept) is not null ? kept
                    : followed is { } link && link.Area.Index == area.Index && link.Token is { } here && area.Floor(here) is not null ? here
                    : floors.FirstOrDefault()?.Token ?? area.Floors.FirstOrDefault()?.Token;
            }
        }
        return new Place(data, area, age, token, followed, flags, hidden, view, watch);
    }

    static List<MapFloor> FloorsWithItems(MapArea area) =>
        area.Floors.Where(f => f.Texture is not null && area.Items.Any(i => i.Floors is null || i.Floors.Contains(f.Token))).ToList();

    List<MapArea> Offered(Place place) => MapView.Grouped(place.Data).SelectMany(g => g.Areas)
        .Where(a => !a.ListOnly && !place.Hidden.Contains(a.Index) && LinkWatch.Completion(a, place.Flags, place.Hidden).Missed > 0)
        .ToList();

    static (float X, float Y) OnMap(double u, double v) =>
        ((float)(MapX - MapWidth / 2 + u * MapWidth / TextureWidth), (float)(MapY + MapHeight / 2 - v * MapHeight / TextureHeight));

    static (string Part, string Picture)? Palette(ItemKind kind, ItemState state)
    {
        var p = TabLayout.MapPalette;
        var index = (kind, state) switch
        {
            (ItemKind.Chest, ItemState.Done) => 1,
            (ItemKind.Chest, _) => 0,
            (ItemKind.HeartPiece, ItemState.Done) => 2,
            (ItemKind.GoldSkulltula, ItemState.Done) => 3,
            (ItemKind.HeartPiece, _) => 4,
            (ItemKind.GoldSkulltula, _) => 5,
            _ => -1
        };
        return index < 0 ? null : (p[index].Part, p[index].Picture);
    }

    static string? ItemIcon(ItemKind kind) => kind switch
    {
        ItemKind.GossipStone => StoneIcon,
        ItemKind.HiddenHole => HoleIcon,
        ItemKind.DekuScrub => ScrubIcon,
        ItemKind.SoftSoil => BeanIcon,
        _ => null
    };

    static string? ButtonIcon(ItemKind kind) => kind switch
    {
        ItemKind.GoldSkulltula => TokenIcon,
        ItemKind.SoftSoil => BeanIcon,
        _ => null
    };

    static int Order(ItemState state) => state switch
    {
        ItemState.Missed => 0,
        ItemState.Unknown => 1,
        ItemState.Shown => 2,
        _ => 3
    };

    string Within(MapArea area, MapItem item)
    {
        if (area.IsDungeon)
        {
            var floor = item.Floors?.Count == 1 ? area.Floor(item.Floors[0]) : null;
            var parts = new List<string>();
            if (floor is not null)
                parts.Add(FloorName(floor));
            if (item.Room is { } room && room >= 0)
                parts.Add($"room {room}");
            return string.Join(", ", parts);
        }
        if (_scenes.Find(item.Stage)?.BoxOver(item.X, item.Z) is { } box && _names.Location(box.Label) is { } name && name != AreaName(area))
            return name;
        return "";
    }

    static string Joined(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));

    public string Compose(List<TabOp> ops, List<TabFocus> focus)
    {
        var line = TabLayout.MapLine;
        var place = Situation();
        var area = place?.Area;
        var markers = TabLayout.MapMarkers;
        var drawn = new List<Shown>();
        var notDrawn = 0;
        string? texture = null;
        var why = "";
        if (place is null)
            why = "Reading the game's maps…";
        else if (area is null)
            why = place.Watch?.CurrentStage(place.View) is null ? "Link's place shows once the game connects" : "No map of this place";
        else if (area.ListOnly)
            why = "This place has no map";
        else if (area.IsDungeon)
            texture = place.Token is { } token ? area.Floor(token)?.Texture : null;
        else
            area.Ages.TryGetValue(place.Age, out texture);
        if (area is not null && !area.ListOnly && texture is null && why.Length == 0)
            why = area.IsDungeon ? "No map of this floor" : place!.Age == 0 ? "No map for young Link" : "No map for adult Link";

        foreach (var palette in TabLayout.MapPalette)
        {
            ops.Add(TabOp.Shown(Text(palette.Part, "RootPane"), true));
            ops.Add(TabOp.Opacity(Text(palette.Part, palette.Inner), 1));
        }
        ops.Add(TabOp.Shown(TabLayout.MapPicture, texture is not null));
        ops.Add(TabOp.Shown(Text(TabLayout.MapPicture, "N_Invalid_01"), false));
        if (texture is not null)
            ops.Add(TabOp.Picture(Text(TabLayout.MapPicture, TabLayout.PictureIcon), area!.IsDungeon ? TabIcon.Dungeon : TabIcon.Field, texture));

        if (place is not null && area is not null && texture is not null)
        {
            var all = new List<Shown>();
            foreach (var item in area.Items)
            {
                if (area.IsDungeon && item.Floors is not null && !item.Floors.Contains(place.Token!))
                    continue;
                var state = LinkWatch.State(item, place.Flags);
                if (state == ItemState.Done && !_found)
                    continue;
                var (u, v) = area.ToTexture(item.X, item.Z, TextureWidth, TextureHeight);
                var (x, y) = OnMap(u, v);
                var locked = !area.IsDungeon && item.Age is { } only && only != place.Age;
                all.Add(new Shown(item, state, locked, x, y));
            }
            var ordered = all.OrderBy(s => Order(s.State)).ToList();
            drawn = ordered.Take(markers.Length).ToList();
            notDrawn = ordered.Count - drawn.Count;
        }
        for (var i = 0; i < markers.Length; i++)
        {
            var marker = markers[i];
            var picture = Text(marker, TabLayout.PictureIcon);
            if (i >= drawn.Count)
            {
                ops.Add(TabOp.Shown(marker, false));
                continue;
            }
            var s = drawn[i];
            ops.Add(TabOp.At(marker, s.X, s.Y));
            ops.Add(TabOp.Shown(Text(marker, "N_Invalid_01"), false));
            if (Palette(s.Item.Kind, s.State) is { } from)
            {
                ops.Add(TabOp.Sized(marker, ArtScale, ArtScale));
                ops.Add(TabOp.Copied(picture, Text(from.Part, from.Picture)));
            }
            else if (ItemIcon(s.Item.Kind) is { } icon)
            {
                ops.Add(TabOp.Sized(marker, IconScale, IconScale));
                ops.Add(TabOp.Picture(picture, TabIcon.Item, icon));
            }
            ops.Add(TabOp.Opacity(marker, s.State == ItemState.Unknown || s.Locked || (s.Item.Kind == ItemKind.SoftSoil && s.State == ItemState.Done) ? Faded : 1));
            ops.Add(TabOp.Shown(marker, true));
        }

        var link = place is not null && area is not null && texture is not null && place.Watch is { } watch
            ? watch.LinkMarker(place.Followed, area, place.Token, place.View, TextureWidth, TextureHeight)
            : null;
        ops.Add(TabOp.Shown(TabLayout.MapPlayer, link is not null));
        if (link is { } at)
        {
            var (x, y) = OnMap(at.Item1, at.Item2);
            ops.Add(TabOp.At(TabLayout.MapPlayer, x, y));
            ops.Add(TabOp.Turned(TabLayout.MapPlayer, at.Item3 == 0 && at.Item4 == 0 ? 0 : (float)Math.Atan2(-at.Item3, -at.Item4)));
            ops.Add(TabOp.Shown(Text(TabLayout.MapPlayer, "RootPane"), true));
            ops.Add(TabOp.Opacity(Text(TabLayout.MapPlayer, "N_InOut_00"), 1));
            ops.Add(TabOp.Shown(Text(TabLayout.MapPlayer, "N_IsCurrentLayer_01"), false));
        }

        foreach (var ring in TabLayout.MapRings)
            ops.Add(TabOp.Shown(ring, false));
        var r = TabLayout.MapRings[0];
        ops.Add(TabOp.Shown(Text(r, "N_BtnBase_00"), false));
        ops.Add(TabOp.Shown(Text(r, "N_Item_00"), false));
        foreach (var pane in new[] { "N_Cursor_00", "P_CursorGlowAttention_00" })
        {
            ops.Add(TabOp.Shown(Text(r, pane), true));
            ops.Add(TabOp.Opacity(Text(r, pane), 1));
        }

        var name = area is null ? "Where Link is" : AreaName(area);
        ops.Add(TabOp.Shown(Text(TabLayout.MapLabel, "RootPane"), true));
        ops.Add(TabOp.Shown(Text(TabLayout.MapLabel, "N_All_00"), true));
        Words(ops, TabLayout.MapLabel, TabLayout.MapLabelName, name);
        ops.Add(TabOp.Shown(Text(TabLayout.MapLabel, "N_MelodyIcon_00"), false));
        ops.Add(TabOp.Shown(Text(TabLayout.MapLabel, "N_NaviWidthAdjust_00"), false));
        ops.Add(TabOp.Shown(Text(TabLayout.MapLabel, "A_Collect_00"), false));
        var counts = area is null || place is null ? new List<KindCount>() : LinkWatch.Counts(area, place.Flags).ToList();
        var countKinds = new[] { ItemKind.GoldSkulltula, ItemKind.HeartPiece };
        for (var i = 0; i < 2; i++)
        {
            var part = TabLayout.MapCounts[i];
            var count = counts.FirstOrDefault(c => c.Kind == countKinds[i]);
            ops.Add(TabOp.Shown(part, count is not null));
            if (count is null)
                continue;
            ops.Add(TabOp.Shown(Text(part, "RootPane"), true));
            ops.Add(TabOp.Opacity(Text(part, "N_Collect_00"), 1));
            Words(ops, part, "T_Num_00", $"{Count(count.Done)}/{Count(count.Total)}");
            Words(ops, part, "T_NumTotal_00", "");
            Words(ops, part, "T_Slash_00", "");
        }

        var completion = area is null || place is null ? PlaceCompletion.None : LinkWatch.Completion(area, place.Flags, place.Hidden);
        var offered = place is null ? new List<MapArea>() : Offered(place);
        var dungeon = area?.IsDungeon == true && texture is not null;
        var notDrawnText = notDrawn > 0 ? $"{Count(notDrawn)} more not drawn" : "";
        var linkWhere = place?.Followed is { } followed ? $"Link is in {AreaName(followed.Area)}" : "Link's place is not known yet";

        TabScreens.Button(ops, TabLayout.MapNext, "Next place", offered.Count == 0);
        var left = offered.Count == 0 ? "no place has finds left" : offered.Count == 1 ? "1 place has finds left" : $"{Count(offered.Count)} places have finds left";
        focus.Add(new TabFocus(TabLayout.MapNext, "", Joined(linkWhere, left, notDrawnText), offered.Count == 0 ? "" : "Next place"));

        ops.Add(TabOp.Shown(TabLayout.MapFloor, dungeon));
        var floors = area is null ? new List<MapFloor>() : FloorsWithItems(area);
        if (dungeon)
        {
            var current = area!.Floor(place!.Token!);
            TabScreens.Button(ops, TabLayout.MapFloor, $"Floor · {(current is null ? place.Token : FloorName(current))}", floors.Count < 2);
            focus.Add(new TabFocus(TabLayout.MapFloor, "", Joined($"Floors with finds: {string.Join(", ", floors.Select(FloorName))}", notDrawnText), floors.Count < 2 ? "" : "Next floor"));
        }

        var switcher = TabLayout.MapSwitches[dungeon ? 1 : 0];
        ops.Add(TabOp.Shown(TabLayout.MapSwitches[dungeon ? 0 : 1], false));
        ops.Add(TabOp.Shown(switcher, true));
        TabScreens.Button(ops, switcher, _found ? "Missed and found" : "Missed only", false);
        focus.Add(new TabFocus(switcher, "", Joined("Found items show with a check mark", notDrawnText), _found ? "Missed only" : "Show found"));

        ops.Add(TabOp.Shown(TabLayout.MapCaption, true));
        ops.Add(TabOp.At(TabLayout.MapCaption, 1280, dungeon ? 2 : 192));
        Words(ops, TabLayout.MapCaption, TabLayout.CaptionText, area is null || !completion.Applies ? why : $"{Count(completion.Missed)} still to find · {Count(completion.Done)} found");

        var linkAt = link is { } l ? OnMap(l.Item1, l.Item2) : ((float, float)?)null;
        var missed = drawn.Where(s => s.State == ItemState.Missed && LinkWatch.Counted.Contains(s.Item.Kind) && !s.Item.Landmark).ToList();
        if (linkAt is { } me)
            missed = missed.OrderBy(s => Math.Pow(s.X - me.Item1, 2) + Math.Pow(s.Y - me.Item2, 2)).ToList();
        var first = dungeon ? 1 : 0;
        for (var i = 0; i < TabLayout.MapItems.Length; i++)
        {
            var part = TabLayout.MapItems[i];
            var icon = TabLayout.MapItemIcons[i];
            var s = i >= first && i - first < missed.Count ? missed[i - first] : null;
            ops.Add(TabOp.Shown(part, s is not null));
            ops.Add(TabOp.Shown(icon, s is not null));
            if (s is null)
                continue;
            ops.Add(TabOp.Shown(Text(icon, "N_Invalid_01"), false));
            var kind = LinkWatch.KindName(s.Item.Kind);
            TabScreens.Button(ops, part, kind, false);
            var iconPicture = Text(icon, TabLayout.PictureIcon);
            if (ButtonIcon(s.Item.Kind) is { } named)
            {
                ops.Add(TabOp.Sized(icon, ButtonIconScale, ButtonIconScale));
                ops.Add(TabOp.Picture(iconPicture, TabIcon.Item, named));
            }
            else if (Palette(s.Item.Kind, s.State) is { } from)
            {
                ops.Add(TabOp.Sized(icon, ButtonArtScale, ButtonArtScale));
                ops.Add(TabOp.Copied(iconPicture, Text(from.Part, from.Picture)));
            }
            focus.Add(new TabFocus(part, "", Joined(kind, Within(area!, s.Item), notDrawnText), "", (s.X, s.Y)));
        }

        Words(ops, line, TabLayout.CaptionText, area is null || texture is null ? Joined(why, linkWhere) : Joined(name, dungeon && place!.Token is { } t && area.Floor(t) is { } f ? FloorName(f) : "", notDrawnText));
        return line;
    }

    public void Press(string path)
    {
        if (Situation() is not { } place)
            return;
        if (path == TabLayout.MapNext)
        {
            var offered = Offered(place);
            if (offered.Count == 0)
                return;
            var order = MapView.Grouped(place.Data).SelectMany(g => g.Areas).Select(a => a.Index).ToList();
            var at = place.Area is null ? -1 : order.IndexOf(place.Area.Index);
            var next = offered.Select(a => a.Index).OrderBy(i => (order.IndexOf(i) - at - 1 + order.Count) % order.Count).First();
            _area = next == place.Followed?.Area.Index ? null : next;
            _floor = null;
            _log.Write($"Pause tab: the Map screen steps to {place.Data.Areas[next].Label}");
            return;
        }
        if (path == TabLayout.MapFloor && place.Area is { IsDungeon: true } dungeon)
        {
            var floors = FloorsWithItems(dungeon);
            if (floors.Count < 2)
                return;
            var at = floors.FindIndex(f => f.Token == place.Token);
            _area = dungeon.Index;
            _floor = floors[(at + 1) % floors.Count].Token;
            _log.Write($"Pause tab: the Map screen shows {dungeon.Label}'s {_floor}");
            return;
        }
        if (TabLayout.MapSwitches.Contains(path))
        {
            _found = !_found;
            _log.Write($"Pause tab: the Map screen shows {(_found ? "missed and found" : "missed only")}");
        }
    }

    public void Opened()
    {
        _area = null;
        _floor = null;
    }
}
