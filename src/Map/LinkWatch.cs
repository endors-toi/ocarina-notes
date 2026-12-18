using System.Buffers.Binary;
using System.Globalization;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record LinkPlace(string Name, string Situation, string Position, DateTime? Reported, bool Placed);

public readonly record struct FollowedArea(MapArea Area, int Age, string? Token);

public sealed record KindCount(ItemKind Kind, int Done, int Total, int Unknown);

public enum ItemState
{
    Missed,
    Done,
    Unknown,
    Shown
}

public sealed record MapMarker(ItemKind Kind, ItemState State, bool FloorUnknown, double U, double V, int? Age, bool Locked);

public sealed record PlaceCompletion(int Done, int Missed, int Unknown, IReadOnlyDictionary<ItemKind, int> MissedByKind, bool Applies)
{
    public static readonly PlaceCompletion None = new(0, 0, 0, new Dictionary<ItemKind, int>(), false);

    public string Text => !Applies
        ? ""
        : Done + Missed + Unknown == 0
            ? "Nothing to find here"
            : Done + Missed == 0
                ? "Completion here: not known yet"
                : $"{Done * 100 / (Done + Missed)}% complete here";
}

public sealed class LinkWatch
{
    const long Loading = -99;
    static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(20);
    const double HoleDepth = 8;
    static readonly TimeSpan FrozenAfter = TimeSpan.FromSeconds(2);
    const double FrozenApart = 3;
    const double WalkedAtLeast = 0.5;
    const double WalkedAtMost = 20;

    readonly MapSync _sync;
    readonly MessageNames _names;
    readonly SceneData _scenes;
    readonly MapCatalog _maps;
    (string Stage, string Floor)? _floor;
    (string Stage, string Token)? _followFloor;
    double[]? _concierge;
    DateTime _conciergeSince;
    double[]? _walkedFrom;
    (double X, double Z)? _walking;

    public LinkWatch(MapSync sync, MessageNames names, SceneData scenes, MapCatalog maps)
    {
        _sync = sync;
        _names = names;
        _scenes = scenes;
        _maps = maps;
    }

    public (string Stage, string Token)? FollowFloor => _followFloor;

    public SessionView? OpenView() => _sync.Angel.Current is { IsOpen: true } session ? session.View() : null;

    public ItemFlags? Flags(SessionView? view) => view is { ItemsAnswered: true } && MapSync.IsPlace(view.Stage)
        ? new ItemFlags(view.BoolFlags, view.KeyFlags, null)
        : _sync.Game.Flags();

    public LinkPlace Place(SessionView? view)
    {
        var heard = _sync.Last(MapSync.PlayerInfo);
        var report = heard ?? _sync.LastPlaced();
        if (report is null)
            return new LinkPlace("Where Link is", "No report from the game yet.", "", null, false);
        var fields = report.Fields;
        var live = heard is not null && MapSync.IsPlace(Field(fields, "stage_id"));
        string name;
        string situation;
        var placedKnown = false;
        if ((live ? report : _sync.LastPlaced()) is { } placed)
        {
            placedKnown = true;
            var at = placed.Fields;
            name = PlaceName(Field(at, "stage_id")!, view);
            situation = string.Join(" · ", new[]
            {
                Flag(at, "is_indoor") switch { true => "Indoors", false => "Outdoors", null => null },
                Flag(at, "is_child") switch { true => "Young Link", false => "Adult Link", null => null }
            }.Where(s => s is not null));
        }
        else
        {
            name = "No place reported";
            situation = "The game has not placed Link in the world yet.";
        }
        return new LinkPlace(name, situation, Numbers(fields, "player_pos") ?? "", report.Time, placedKnown);
    }

    public string? Where()
    {
        var report = _sync.Last(MapSync.PlayerInfo);
        if (report is null)
            return null;
        var placed = MapSync.IsPlace(Field(report.Fields, "stage_id")) ? report : _sync.LastPlaced();
        if (placed is null || DateTime.Now - placed.Time >= StaleAfter || Field(placed.Fields, "stage_id") is not { } stage)
            return null;
        var view = OpenView();
        if (ToldPlace(stage, view) is { } told)
            return told;
        if (ZoneName(view) is { } zone)
            return zone;
        var scene = view?.Stage == stage ? _scenes.Find(stage) : null;
        if (scene is not null && Position(view!.Player, "PlayerPos") is { } at && scene.BoxAt(at[0], at[1], at[2]) is { } box && _names.Location(box.Label) is { } location)
            return location;
        return _names.Place(stage);
    }

    string PlaceName(string stage, SessionView? view)
    {
        var name = _names.Place(stage) ?? stage;
        var scene = view?.Stage == stage ? _scenes.Find(stage) : null;
        if (ToldPlace(stage, view) is { } told)
            name = told;
        else if (ZoneName(view) is { } zone)
            name = zone;
        else if (scene is not null && Position(view!.Player, "PlayerPos") is { } at && scene.BoxAt(at[0], at[1], at[2]) is { } box)
            name = _names.Location(box.Label) ?? box.Label;
        var parts = new List<string> { name };
        if (scene is { IsDungeon: true })
        {
            if (Floor(stage, view!) is { } floor)
                parts.Add(floor);
            if (Integer(view!.Player, "RoomID") is { } room && room >= 0)
                parts.Add($"Room {room}");
        }
        return string.Join(" · ", parts);
    }

    string? ToldPlace(string stage, SessionView? view) => view is { Place: { } label } && view.Stage == stage ? _names.Location(label) : null;

    string? ZoneName(SessionView? view)
    {
        if (_maps.Current is not { } data || CurrentStage(view) is not { } stage || data.AreaOf(stage, CurrentZone(view)) is not { } zoned
            || data.AreaOf(stage)?.Area.Index == zoned.Area.Index)
            return null;
        return AreaName(zoned.Area);
    }

    string? Floor(string stage, SessionView view)
    {
        if (Integer(view.Player, "FloorNum") is { } number && number != Loading)
            _floor = (stage, _names.Floor(number) ?? $"floor {number}");
        return _floor is { } kept && kept.Stage == stage ? kept.Floor : null;
    }

    public FollowedArea? Followed(MapCatalogData data, SessionView? view)
    {
        var stage = CurrentStage(view);
        if (data.AreaOf(stage, CurrentZone(view)) is not { } found)
            return null;
        string? token = null;
        if (found.Area.IsDungeon)
        {
            if (view is not null && view.Stage == stage && Integer(view.Player, "FloorNum") is { } number && number != Loading)
                _followFloor = (stage!, MapCatalog.Token(number));
            token = _followFloor is { } kept && kept.Stage == stage ? kept.Token : null;
        }
        return new FollowedArea(found.Area, found.Age, token);
    }

    public string? CurrentStage(SessionView? view)
    {
        if (MapSync.IsPlace(view?.Stage))
            return view!.Stage;
        if (_sync.Last(MapSync.PlayerInfo) is { } report && Field(report.Fields, "stage_id") is { } stage && MapSync.IsPlace(stage))
            return stage;
        return _sync.LastPlaced() is { } placed ? Field(placed.Fields, "stage_id") : null;
    }

    public string? CurrentZone(SessionView? view)
    {
        if (MapSync.IsPlace(view?.Stage))
            return view!.Zone;
        var report = _sync.Last(MapSync.PlayerInfo) is { } heard && MapSync.IsPlace(Field(heard.Fields, "stage_id")) ? heard : _sync.LastPlaced();
        return report is not null && Field(report.Fields, "zone_id") is { Length: > 0 } zone ? zone : null;
    }

    public (double X, double Z, double FX, double FZ)? LinkAt(SessionView? view, MapArea area)
    {
        var report = (_sync.Last(MapSync.PlayerInfo) ?? _sync.LastPlaced())?.Fields;
        var position = (view is not null ? Position(view.Player, "PlayerPos") : null) ?? (report is not null ? Position(report.Fields, "player_pos") : null);
        if (position is null)
            return null;
        var front = (view is not null ? Position(view.Player, "PlayerFrontForConcierge") : null) ?? (report is not null ? Position(report.Fields, "player_front") : null);
        if (view is not null && MapSync.IsPlace(view.Stage) && Position(view.Player, "PlayerPos") is { } at && Position(view.Player, "PlayerPosForConcierge") is { } mouth)
        {
            var (fx, fz) = _walking ?? (front?[0] ?? 0, front?[2] ?? 0);
            if (!area.IsDungeon && mouth[1] - at[1] > HoleDepth)
                return (mouth[0], mouth[2], fx, fz);
            if (DateTime.Now - _conciergeSince >= FrozenAfter && Math.Sqrt(Math.Pow(mouth[0] - at[0], 2) + Math.Pow(mouth[2] - at[2], 2)) > FrozenApart)
                return (at[0], at[2], fx, fz);
        }
        return (position[0], position[2], front?[0] ?? 0, front?[2] ?? 0);
    }

    public void TrackLink(SessionView? view)
    {
        if (view is null || !MapSync.IsPlace(view.Stage))
            return;
        if (Position(view.Player, "PlayerPosForConcierge") is { } mouth && (_concierge is null || !mouth.SequenceEqual(_concierge)))
        {
            _concierge = mouth;
            _conciergeSince = DateTime.Now;
        }
        if (Position(view.Player, "PlayerPos") is not { } at)
            return;
        if (_walkedFrom is null)
        {
            _walkedFrom = at;
            return;
        }
        var dx = at[0] - _walkedFrom[0];
        var dz = at[2] - _walkedFrom[2];
        var walked = Math.Sqrt(dx * dx + dz * dz);
        if (walked < WalkedAtLeast)
            return;
        _walking = walked <= WalkedAtMost ? (dx / walked, dz / walked) : null;
        _walkedFrom = at;
    }

    public int? LinkAge(SessionView? view)
    {
        if (view is not null && view.Player.TryGetValue("PlayerIsChild", out var child) && child.ValueTypeCase == Value.ValueTypeOneofCase.BooleanValue)
            return child.BooleanValue ? 0 : 1;
        var report = (_sync.Last(MapSync.PlayerInfo) ?? _sync.LastPlaced())?.Fields;
        return report is not null && Flag(report, "is_child") is { } young ? young ? 0 : 1 : null;
    }

    public static HashSet<int> HiddenAreas(MapCatalogData data, ItemFlags? flags, MapArea? link, bool hide)
    {
        var hidden = new HashSet<int>();
        if (!hide)
            return hidden;
        foreach (var area in data.Areas)
            if (area.Index != link?.Index && Visited(area, flags) != true)
                hidden.Add(area.Index);
        return hidden;
    }

    public static bool? Visited(MapArea area, ItemFlags? flags) =>
        flags is not null && flags.Bools.TryGetValue(area.VisitFlag, out var visited) ? visited : null;

    public List<MapMarker> Markers(MapArea area, string? token, ItemFlags? flags, int width, int height, int? age)
    {
        var markers = new List<MapMarker>();
        foreach (var item in area.Items)
        {
            if (area.IsDungeon && item.Floors is not null && !item.Floors.Contains(token!))
                continue;
            var (u, v) = area.ToTexture(item.X, item.Z, width, height);
            var state = State(item, flags);
            markers.Add(new MapMarker(item.Kind, state, area.IsDungeon && item.Floors is null, u, v, item.Age, age is { } shown && item.Age is { } only && only != shown));
        }
        return markers;
    }

    public (double, double, double, double)? LinkMarker(FollowedArea? followed, MapArea area, string? token, SessionView? view, int width, int height)
    {
        if (followed is { } at && at.Area.Index == area.Index && (!area.IsDungeon || at.Token == token) && LinkAt(view, area) is { } where)
        {
            var (u, v) = area.ToTexture(where.X, where.Z, width, height);
            return (u, v, where.FX, where.FZ);
        }
        return null;
    }

    public static readonly ItemKind[] Counted = { ItemKind.Chest, ItemKind.HeartPiece, ItemKind.GoldSkulltula };

    public static PlaceCompletion Completion(MapArea? area, ItemFlags? flags, HashSet<int> hidden)
    {
        if (area is null || hidden.Contains(area.Index))
            return PlaceCompletion.None;
        int done = 0, missed = 0, unknown = 0;
        var byKind = Counted.ToDictionary(kind => kind, _ => 0);
        foreach (var item in area.Items)
        {
            if (!Counted.Contains(item.Kind) || item.Landmark)
                continue;
            switch (State(item, flags))
            {
                case ItemState.Done:
                    done++;
                    break;
                case ItemState.Missed:
                    missed++;
                    byKind[item.Kind]++;
                    break;
                default:
                    unknown++;
                    break;
            }
        }
        return new PlaceCompletion(done, missed, unknown, byKind, true);
    }

    public static IReadOnlyList<KindCount> Counts(MapArea area, ItemFlags? flags) => Counted
        .Select(kind =>
        {
            var items = area.Items.Where(i => i.Kind == kind && !i.Landmark).Select(i => State(i, flags)).ToList();
            return new KindCount(kind, items.Count(s => s == ItemState.Done), items.Count, items.Count(s => s == ItemState.Unknown));
        })
        .Where(c => c.Total > 0)
        .ToList();

    public static string KindOne(ItemKind kind) => kind == ItemKind.Chest ? "chest" : KindName(kind);

    public static string KindPlural(ItemKind kind) => kind switch
    {
        ItemKind.Chest => "chests",
        ItemKind.HeartPiece => "Pieces of Heart",
        ItemKind.DekuScrub => "Deku Scrubs",
        ItemKind.GossipStone => "Gossip Stones",
        ItemKind.HiddenHole => "Hidden holes",
        ItemKind.SoftSoil => "Soft soil patches",
        _ => "Gold Skulltulas"
    };

    public static ItemState State(MapItem item, ItemFlags? flags)
    {
        if (item.Landmark)
            return ItemState.Shown;
        if (flags is null)
            return ItemState.Unknown;
        if (item.BoolFlag is { } hash)
            return flags.Bools.TryGetValue(hash, out var set) ? set ? ItemState.Done : ItemState.Missed : ItemState.Unknown;
        if (item.KeyFlag is { } key)
        {
            var answers = item.OtherKeys.Prepend(key).Where(flags.Keys.ContainsKey).Select(k => flags.Keys[k]).ToList();
            return answers.Count == 0 ? ItemState.Unknown : answers.Any(set => set) ? ItemState.Done : ItemState.Missed;
        }
        return ItemState.Unknown;
    }

    public static string KindName(ItemKind kind) => kind switch
    {
        ItemKind.Chest => "Chest",
        ItemKind.HeartPiece => "Piece of Heart",
        ItemKind.DekuScrub => "Deku Scrub",
        ItemKind.GossipStone => "Gossip Stone",
        ItemKind.HiddenHole => "Hidden hole",
        ItemKind.SoftSoil => "Soft soil",
        _ => "Gold Skulltula"
    };

    public static string Legend(ItemKind kind, ItemState state) => (kind, state) switch
    {
        (ItemKind.Chest, ItemState.Done) => "Chest (open)",
        (ItemKind.HeartPiece, ItemState.Done) => "Piece of Heart (gained)",
        (ItemKind.GoldSkulltula, ItemState.Done) => "Gold Skulltula (caught)",
        (ItemKind.Chest, _) => "Chest",
        (ItemKind.HeartPiece, _) => "Piece of Heart",
        (ItemKind.GoldSkulltula, _) => "Gold Skulltula",
        (ItemKind.DekuScrub, _) => "Deku Scrub",
        (ItemKind.GossipStone, _) => "Gossip Stone",
        (ItemKind.SoftSoil, ItemState.Done) => "Soft soil (bean planted)",
        (ItemKind.SoftSoil, _) => "Soft soil (plant a magic bean)",
        _ => "Hole"
    };

    public static string AgeText(int? age) => age switch
    {
        0 => " · Young Link only",
        1 => " · Adult Link only",
        _ => ""
    };

    public static string StateText(ItemState state) => state switch
    {
        ItemState.Missed => "still missed",
        ItemState.Done => "done",
        _ => "not known"
    };

    public static string RoomText(MapItem item) => item.Room is { } room && room >= 0 ? $" · room {room}" : "";

    public string AreaName(MapArea area) => _names.Location(area.Label) ?? _names.Place(area.Stages.FirstOrDefault() ?? area.Label) ?? area.Label;

    static long? AsInteger(Value value) => value.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? value.IntegerValue : null;

    static long? Integer(IReadOnlyDictionary<string, Value> fields, string key) =>
        fields.TryGetValue(key, out var value) ? AsInteger(value) : null;

    static double[]? Position(IReadOnlyDictionary<string, Value> fields, string key) =>
        fields.TryGetValue(key, out var value) ? AsPosition(value) : null;

    public static double[]? PositionOf(MapValue fields, string key) =>
        fields.Fields.TryGetValue(key, out var value) ? AsPosition(value) : null;

    static double[]? AsPosition(Value value)
    {
        if (value.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue || value.ArrayValue.Values.Count != 3)
            return null;
        var position = new double[3];
        for (var i = 0; i < 3; i++)
        {
            var item = value.ArrayValue.Values[i];
            double? number = item.ValueTypeCase switch
            {
                Value.ValueTypeOneofCase.FloatValue => item.FloatValue,
                Value.ValueTypeOneofCase.DoubleValue => item.DoubleValue,
                Value.ValueTypeOneofCase.IntegerValue => item.IntegerValue,
                _ => null
            };
            if (number is null)
                return null;
            position[i] = number.Value;
        }
        return position;
    }

    public static string? Field(MapValue fields, string key) =>
        fields.Fields.TryGetValue(key, out var value) && value.ValueTypeCase == Value.ValueTypeOneofCase.StringValue ? value.StringValue : null;

    static bool? Flag(MapValue fields, string key) =>
        fields.Fields.TryGetValue(key, out var value) && value.ValueTypeCase == Value.ValueTypeOneofCase.BooleanValue ? value.BooleanValue : null;

    static string? Numbers(MapValue fields, string key)
    {
        if (!fields.Fields.TryGetValue(key, out var value) || value.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue)
            return null;
        var numbers = new List<string>();
        foreach (var item in value.ArrayValue.Values)
        {
            double? number = item.ValueTypeCase switch
            {
                Value.ValueTypeOneofCase.DoubleValue => item.DoubleValue,
                Value.ValueTypeOneofCase.FloatValue => item.FloatValue,
                Value.ValueTypeOneofCase.IntegerValue => item.IntegerValue,
                _ => null
            };
            if (number is null)
                return null;
            numbers.Add(Math.Round(number.Value).ToString("0", CultureInfo.CurrentCulture));
        }
        return numbers.Count == 0 ? null : string.Join(", ", numbers);
    }

    public static string AsOf(DateTime time) => When.Relative(time);

    public static string Plural(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}
