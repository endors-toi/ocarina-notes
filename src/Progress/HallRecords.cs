using System.Globalization;

namespace OcarinaNotes;

public static class HallRecords
{
    public enum Kind { Bool, Int, Float, Plate }

    public const string TimeTrial = "DreamWorld_TimeTrial";
    public const string Defeated = "DreamWorld_DefeatedEnemyNum";
    public const string Total = "DreamWorld_TotalEnemyNum";
    const string Unopened = "DreamWorld_UnopendEnemyNum";
    const string Opened = "DreamWorld_Open";
    const string HaveRecorded = ".HaveRecordedTime (" + KeptRecords.BoolList + ")";
    const long Limit = 216000000;
    const string LimitName = "DreamWorld_BossRushTimeLimit";

    static readonly (string Name, Kind Kind, uint Hash)[] Anchors =
    {
        ("DreamWorld_Open", Kind.Bool, 0x655d0f9c),
        ("DreamWorld_EnterFirst", Kind.Bool, 0xd7abf514),
        ("DreamWorld_BossRush", Kind.Bool, 0x34c4d703),
        ("DreamWorld_BossRush_Full", Kind.Bool, 0x95e751d2),
        ("DreamBossStage_HaveRecordedTime_BossRush", Kind.Bool, 0x6f2aac8f),
        ("DreamBossStage_HaveRecordedTime_BossRush_01", Kind.Bool, 0x760d7d87),
        ("DreamBossStage_HaveRecordedTime_BossRush_02", Kind.Bool, 0x90842d14),
        ("DreamWorld_DefeatedEnemyNum", Kind.Int, 0xdcfcac54),
        ("DreamWorld_TotalEnemyNum", Kind.Int, 0xaa79a3d6),
        ("DreamWorld_UnopendEnemyNum", Kind.Int, 0x45a18f7e),
        ("DreamWorld_BossRushBossCount", Kind.Int, 0xe69beb54),
        ("DreamWorld_BossRush_Mode", Kind.Int, 0x5b227a8b),
        ("DreamWorld_ResultMinute", Kind.Int, 0xab5f5356),
        ("DreamWorld_ResultSecond", Kind.Int, 0x48bc9a17),
        ("DreamWorld_ResultMilliSecond", Kind.Int, 0x073a5e85),
        ("DreamWorld_BossRushResultMinute", Kind.Int, 0x510ef34c),
        ("DreamWorld_BossRushResultSecond", Kind.Int, 0x9a518377),
        ("DreamWorld_BossRushResultMilliSecond", Kind.Int, 0x0801f5ce),
        ("DreamWorld_BossrushResultMinute_01", Kind.Int, 0x1ddb9201),
        ("DreamWorld_BossrushResultSecond_01", Kind.Int, 0xe2bdbcae),
        ("DreamWorld_BossrushResultMilliSecond_01", Kind.Int, 0xd4ad2489),
        ("DreamWorld_BossrushResultMinute_02", Kind.Int, 0x891b65e7),
        ("DreamWorld_BossrushResultSecond_02", Kind.Int, 0x17b38a50),
        ("DreamWorld_BossrushResultMilliSecond_02", Kind.Int, 0x7233d268),
        ("DreamWorld_BossRushBestTime", Kind.Float, 0xe90af37b),
        ("DreamWorld_BossrushBestTime_01", Kind.Float, 0x09b4c038),
        ("DreamWorld_BossrushBestTime_02", Kind.Float, 0x7a61a9fe),
        ("DreamWorld_BossRushTimeLimit", Kind.Float, 0x2ab51076),
        ("DreamWorldPlate_Enemy_Amos", Kind.Plate, 0xa0338d9c),
        ("DreamWorldPlate_Enemy_Keese", Kind.Plate, 0x976284ef),
        ("DreamWorldPlate_Enemy_Octorok", Kind.Plate, 0x23bff5fc),
    };

    public static readonly string[] Foes =
    {
        "EnemyTeam_IronKnuckle", "EnemyTeam_Twinrova", "Enemy_DeadHand", "Enemy_Dinolfos",
        "Enemy_DungeonBoss_Barinade", "Enemy_DungeonBoss_BongoBongo", "Enemy_DungeonBoss_Dodongo",
        "Enemy_DungeonBoss_Ganon", "Enemy_DungeonBoss_Ganondorf", "Enemy_DungeonBoss_Gohma",
        "Enemy_DungeonBoss_Morpha", "Enemy_DungeonBoss_PhantomGanon", "Enemy_DungeonBoss_Volvagia",
        "Enemy_IronKnuckle_Silver", "Enemy_MiddleBoss_BigOcto", "Enemy_MiddleBoss_DarkLink",
        "Enemy_MiddleBoss_FlareDancer", "Enemy_MiddleBoss_GerudoThief", "Enemy_MiddleBoss_IronKnuckle_Nabooru",
        "Enemy_MiddleBoss_Lizalfos", "Enemy_MiddleBoss_Poe_Meg", "Enemy_Stalfos", "Enemy_Stalfos_Weak",
        "Enemy_Wolfos", "Enemy_Wolfos_White",
    };

    public static readonly string[] Bosses =
    {
        "Enemy_DungeonBoss_Gohma", "Enemy_DungeonBoss_Dodongo", "Enemy_DungeonBoss_Barinade",
        "Enemy_DungeonBoss_PhantomGanon", "Enemy_DungeonBoss_Volvagia", "Enemy_DungeonBoss_Morpha",
        "Enemy_DungeonBoss_BongoBongo", "EnemyTeam_Twinrova", "Enemy_DungeonBoss_Ganondorf", "Enemy_DungeonBoss_Ganon",
    };

    public static readonly string[] Order = Bosses.Where(Foes.Contains).Concat(Foes.Except(Bosses)).ToArray();

    public static readonly (string Label, string Best, string Have, string Minute, string Second, string Hundredths)[] Slots =
    {
        ("Best time · slot 1", "DreamWorld_BossRushBestTime", "DreamBossStage_HaveRecordedTime_BossRush", "DreamWorld_BossRushResultMinute", "DreamWorld_BossRushResultSecond", "DreamWorld_BossRushResultMilliSecond"),
        ("Best time · slot 2", "DreamWorld_BossrushBestTime_01", "DreamBossStage_HaveRecordedTime_BossRush_01", "DreamWorld_BossrushResultMinute_01", "DreamWorld_BossrushResultSecond_01", "DreamWorld_BossrushResultMilliSecond_01"),
        ("Best time · slot 3", "DreamWorld_BossrushBestTime_02", "DreamBossStage_HaveRecordedTime_BossRush_02", "DreamWorld_BossrushResultMinute_02", "DreamWorld_BossrushResultSecond_02", "DreamWorld_BossrushResultMilliSecond_02"),
    };

    static readonly (string Member, Kind Kind)[] TimeTrialMembers =
    {
        ("HaveRecordedTime", Kind.Bool), ("BestTimeFrame", Kind.Float), ("TimeLimitFrame", Kind.Float),
    };

    static readonly (uint Hash, string Name, Kind Kind)[] All = Build();
    static readonly Dictionary<uint, string> Names = All.ToDictionary(e => e.Hash, e => e.Name);
    static readonly Dictionary<uint, Kind> Kinds = All.ToDictionary(e => e.Hash, e => e.Kind);

    public static IReadOnlyList<(uint Hash, string Name, Kind Kind)> Entries => All;

    public static IReadOnlyList<uint> Bools { get; } = All.Where(e => e.Kind is Kind.Bool or Kind.Plate).Select(e => e.Hash).ToList();
    public static IReadOnlyList<uint> Numbers { get; } = All.Where(e => e.Kind is Kind.Int or Kind.Float).Select(e => e.Hash).ToList();

    static (uint, string, Kind)[] Build()
    {
        var entries = Anchors.Select(a => (Murmur3.Hash(a.Name), a.Name, a.Kind)).ToList();
        foreach (var foe in Foes)
            foreach (var (member, kind) in TimeTrialMembers)
            {
                var name = $"{TimeTrial}.{foe}.{member}";
                entries.Add((Murmur3.Hash(name), name, kind));
            }
        return entries.ToArray();
    }

    public static bool Has(uint hash) => Names.ContainsKey(hash);

    public static bool TryName(uint hash, out string name) => Names.TryGetValue(hash, out name!);

    public static string NameOf(uint hash) => Names[hash];

    public static Kind KindOf(uint hash) => Kinds[hash];

    public static void Check(Logger log)
    {
        var wrong = Anchors.Where(a => Murmur3.Hash(a.Name) != a.Hash).ToList();
        foreach (var (name, _, hash) in wrong)
            log.Write($"Probe: finding: {name} hashes to 0x{Murmur3.Hash(name):x8}, not the anchors' 0x{hash:x8}; it is asked by its computed hash");
        var counts = string.Join(", ", All.GroupBy(e => e.Kind).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"));
        log.Write($"Probe: {All.Length} Hall of Fallen Foes names ({counts}) join the reads, {wrong.Count} off the anchors' hashes; "
            + $"the Bools and plates in BoolFlagNameHashes, the Ints and Floats in S32FlagNameHashes and SPEIntGameDataHashes");
    }

    public static (long Defeated, long Total, bool Visit)? Count(KeptRecords? records)
    {
        if (records is null)
            return null;
        if (records.Number(Defeated) is { } defeated && records.Number(Total) is { } total && total > 0)
            return (defeated, total, false);
        if (long.TryParse(records.Text(Total, KeptRecords.CountedList), NumberStyles.Integer, CultureInfo.InvariantCulture, out var counted) && counted > 0
            && records.Number(Unopened) is { } unopened && unopened >= 0 && unopened <= counted)
            return (counted - unopened, counted, true);
        return null;
    }

    public static bool Entered(KeptRecords? records) =>
        records is not null && (records.Flag(Opened) == true || records.Values.Any(v => v.Key.EndsWith(HaveRecorded, StringComparison.Ordinal) && v.Value == "true"));

    public static bool? Recorded(KeptRecords records, string best, string have)
    {
        if (records.Flag(have) is { } flag)
            return flag;
        return records.Number(best) is { } frames ? frames < (records.Number(LimitName) is > 0 and var limit ? limit : Limit) : null;
    }

    public static string Time(long hundredths) =>
        $"{hundredths / 6000}:{hundredths / 100 % 60:00}.{hundredths % 100:00}";
}
