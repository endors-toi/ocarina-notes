namespace OcarinaNotes;

public sealed record PlayCounter(string Id, uint Leaf, int Factor, IReadOnlyList<int> Ladder, string Unit);

public static class PlayTotals
{
    static readonly int[] Tens = Steps(10, 100, 10).Concat(new[] { 200, 300, 400, 500, 999 }).ToArray();
    static readonly int[] Hundreds = Steps(100, 1000, 100).Concat(new[] { 2000, 3000, 4000, 5000, 9999 }).ToArray();
    static readonly int[] HundredsHalf = Steps(100, 1000, 100).Concat(new[] { 1500, 2000, 3000, 4000, 5000, 9999 }).ToArray();

    public static IReadOnlyList<PlayCounter> All { get; } = new PlayCounter[]
    {
        new("playtime_total", 0xce97845e, 3600, Steps(10, 100, 10).Concat(new[] { 150, 200, 300, 400, 500, 999 }).ToArray(), "hours"),
        new("defeat_total", 0xf7cb0ee2, 1, HundredsHalf, ""),
        new("used_item_total", 0x1957b8c5, 1, HundredsHalf, ""),
        new("used_special_item_total", 0x55eef6bb, 1, HundredsHalf, ""),
        new("used_magic_power_total", 0xf5f1954d, 30, Tens, ""),
        new("death_times", 0x8bc1257a, 1, Tens, ""),
        new("rupee_total", 0x0b7f5726, 1, new[] { 500 }.Concat(Steps(1000, 9000, 1000)).Append(9999).ToArray(), "rupees"),
        new("travel_distance_total", 0x3eeafadd, 1000, Steps(20, 100, 20).Concat(Steps(150, 500, 50)).Append(999).ToArray(), ""),
        new("treasure_box_count", 0x4766a777, 1, Steps(10, 100, 10).Concat(new[] { 120, 140, 160, 179 }).ToArray(), ""),
        new("gold_skulltula_count", 0x15ea6aa2, 1, Steps(10, 100, 10).ToArray(), ""),
        new("npc_talked_count", 0x64b98a4e, 1, Steps(10, 150, 10).ToArray(), ""),
        new("virtual_amiibo_used_total", 0xfd680ada, 1, Tens, ""),
        new("pandemonium_play_total", 0x9004bd5a, 1, Tens, ""),
        new("fishing_total", 0xcaa00e60, 1, Tens, ""),
        new("mini_game_play_total", 0x3f31ad53, 1, Tens, ""),
        new("ocarina_play_total", 0xd457ee3a, 1, Tens, ""),
        new("grass_cut_count_total", 0x824b47b1, 1, Hundreds, ""),
        new("pots_broken_total", 0xcb183657, 1, Tens, ""),
        new("cucco_flight_distance_total", 0xe8c057bc, 1, new[] { 10, 50, 100, 200, 300, 400, 500, 999 }, ""),
        new("z_targeting_total", 0x578ad591, 1, Hundreds, ""),
        new("jump_count_total", 0xa6454431, 1, Hundreds, ""),
        new("roll_count_total", 0x4ac3ff5d, 1, Hundreds, ""),
        new("gossip_stone_access_total", 0x70d7014b, 1, Tens, ""),
        new("underwater_time_total", 0x392c7b86, 60, Tens, "minutes"),
        new("stones_lifted_total", 0x30bbe1d8, 1, Tens, ""),
        new("sword_swing_count_total", 0x2a24450a, 1, Hundreds, ""),
        new("navi_talk_count_total", 0xc0be46bc, 1, Tens, ""),
    };

    static readonly Dictionary<string, PlayCounter> ById = All.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static PlayCounter? Find(string id) => ById.GetValueOrDefault(id);

    static IEnumerable<int> Steps(int from, int to, int by)
    {
        for (var value = from; value <= to; value += by)
            yield return value;
    }
}
