namespace OcarinaNotes;

public static class HistoryWords
{
    internal const string Unnamed = "Unknown";
    internal const string ShopPrefix = "Shop_";
    internal const string External = "external";
    internal const string Internal = "internal";

    internal static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal) { ["Obj_Token_Gold"] = "Gold Token" };
    internal static readonly HashSet<string> ItemSources = new(StringComparer.Ordinal) { "Obj", "Item", "TBox" };
    internal static readonly string[] ItemForms = { "Obj", "Item", "Weapon", "Armor_Child" };

    internal static readonly string[] ItemKinds =
    {
        "Deku Nut", "Deku Stick", "Business Scrub's Deku Nut", "Bomb", "Bombchu", "Fairy Slingshot", "Fairy Bow", "Boomerang",
        "Hookshot", "Megaton Hammer", "Red Potion", "Blue Potion", "Green Potion", "Fairy", "Lon Lon Milk", "Poe", "Big Poe"
    };

    internal static readonly string[] MagicKinds = { "Din's Fire", "Farore's Wind", "Nayru's Love", "Fire Arrow", "Ice Arrow", "Light Arrow", "Lens of Truth" };

    internal static readonly string[] DeathReasons =
    {
        "defeated", "burned", "drowned", "eaten", "picked up", "blown up", "burned", "unequipped", "fell", "crushed",
        "lost all hearts", "lost all hearts", "crushed from above", "crushed", "froze", "removed"
    };

    internal static readonly string?[] SubDeathReasons =
    {
        null, "lost all hearts", "lost all hearts", "burned", "lost all hearts", "fell into lava", "drowned", "struck by lightning",
        "caught in an explosion", "fell", "froze", "crushed from above", "crushed", "struck by light", "pulled into a whirlpool",
        "poisoned", "fell", "sank in quicksand", "scorched", "struck down"
    };

    internal static readonly string[] AttackKinds =
    {
        "Undefined", "Body", "SmallWeapon", "LargeWeapon", "ThrustWeapon", "Shield", "Arrow", "Bomb", "Impulse", "Shockwave",
        "Fire", "Durability", "Beam", "Spike", "SlingshotBullet", "Boomerang", "Hookshot", "Hammer", "Bottle"
    };

    internal static readonly string[] AttackLabels =
    {
        "an unknown attack", "a body blow", "a small weapon", "a large weapon", "a thrusting weapon", "a shield", "an arrow", "a bomb",
        "an impact", "a shockwave", "fire", "a worn-out weapon", "a beam", "spikes", "a slingshot seed", "a boomerang", "a hookshot",
        "a hammer", "a bottle"
    };

    static readonly Dictionary<uint, string> CauseKeys = BuildCauseKeys();
    static readonly Dictionary<string, string> CauseLabels = BuildCauseLabels();
    static readonly HashSet<string> Told = new(StringComparer.Ordinal);

    internal static string Raw(uint hash) => $"0x{hash:x8}";

    internal static bool IsRaw(string key) => key.StartsWith("0x", StringComparison.Ordinal);

    internal static string ActorKey(uint hash, HistoryNames history) => history.Actor(hash) ?? Raw(hash);

    internal static string Name(string key, MessageNames names) => IsRaw(key) ? key : Named(key, names);

    internal static string Named(string id, MessageNames names) =>
        Display(id, names) is var shown && shown != id ? shown : names.Nickname(id) ?? id;

    internal const string BossRushRoom = "BossRushIntervalRoom";

    internal static readonly Dictionary<string, string> RematchStages = new(StringComparer.Ordinal)
    {
        ["GohmaStage"] = "Enemy_DungeonBoss_Gohma",
        ["DodongoStage"] = "Enemy_DungeonBoss_Dodongo",
        ["BarinadeStage"] = "Enemy_DungeonBoss_Barinade",
        ["PhantomGanonStage"] = "Enemy_DungeonBoss_PhantomGanon",
        ["VolvagiaStage"] = "Enemy_DungeonBoss_Volvagia",
        ["MorphaStage"] = "Enemy_DungeonBoss_Morpha",
        ["BongoBongoStage"] = "Enemy_DungeonBoss_BongoBongo",
        ["TwinrovaStage"] = "EnemyTeam_Twinrova",
        ["GanondorfStage"] = "Enemy_DungeonBoss_Ganondorf",
        ["GanonStage"] = "Enemy_DungeonBoss_Ganon",
        ["DarkLinkStage"] = "Enemy_MiddleBoss_DarkLink",
        ["DeadHandStage"] = "Enemy_DeadHand",
        ["DinolfosStage"] = "Enemy_Dinolfos",
        ["FlareDancerStage"] = "Enemy_MiddleBoss_FlareDancer",
        ["GerudoThiefStage"] = "Enemy_MiddleBoss_GerudoThief",
        ["IronKnuckleBlackStage"] = "Enemy_IronKnuckle_Black",
        ["IronKnuckleWhiteStage"] = "Enemy_IronKnuckle_Silver",
        ["NaboruStage"] = "Enemy_MiddleBoss_IronKnuckle_Nabooru",
        ["LizalfosStage"] = "Enemy_MiddleBoss_Lizalfos",
        ["MegStage"] = "Enemy_MiddleBoss_Poe_Meg",
        ["BigOctoStage"] = "Enemy_MiddleBoss_BigOcto",
        ["StalfosStage"] = "Enemy_Stalfos",
        ["StalfosWeakStage"] = "Enemy_Stalfos_Weak",
        ["WolfosStage"] = "Enemy_Wolfos",
        ["WolfosWhiteStage"] = "Enemy_Wolfos_White"
    };

    internal static string PlaceName(string key, MessageNames names)
    {
        if (IsRaw(key))
            return key;
        if (RematchStages.TryGetValue(key, out var foe))
            return $"Rematch Stage: {FoeName(foe, names)}";
        if (key == BossRushRoom)
            return "Boss Rush";
        return names.Place(key) ?? key;
    }

    internal static string FoeName(string foe, MessageNames names)
    {
        for (var id = foe; id.IndexOf('_') > 0; id = id[..id.LastIndexOf('_')])
            if (names.Find(id) is { } name)
                return name;
        return foe;
    }

    internal static IReadOnlyList<string> Counted(IEnumerable<string> names) => names
        .GroupBy(n => n)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCulture)
        .Select(g => $"{g.Key} × {g.Count()}")
        .ToList();

    internal static IReadOnlyList<string> Counted(IEnumerable<(string Name, long Count)> names) => names
        .GroupBy(n => n.Name)
        .Select(g => (Name: g.Key, Count: g.Sum(n => n.Count)))
        .OrderByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.CurrentCulture)
        .Select(g => $"{g.Name} × {g.Count}")
        .ToList();

    internal static string Kind(string[] table, long index, string what, Logger log)
    {
        if (index >= 0 && index < table.Length)
            return table[index];
        Tell(log, $"{what}-{index}", $"History: {what} kind {index} is outside the game's table; shown raw");
        return $"{what} {index}";
    }

    internal static string ItemKind(long index, Logger log) => Kind(ItemKinds, index, "item", log);

    internal static string MagicKind(long index, Logger log) => Kind(MagicKinds, index, "magic", log);

    internal static string CauseKey(uint hash, HistoryNames history)
    {
        if (history.Actor(hash) is { } id)
            return id;
        return CauseKeys.TryGetValue(hash, out var cause) ? cause : Raw(hash);
    }

    internal static string Cause(string key, MessageNames names)
    {
        if (CauseLabels.TryGetValue(key, out var label))
            return label;
        return IsRaw(key) ? key : Display(key, names);
    }

    internal static string Display(string id, MessageNames names)
    {
        if (Labels.TryGetValue(id, out var label))
            return label;
        if (id.StartsWith(ShopPrefix, StringComparison.Ordinal) && id.Length > ShopPrefix.Length)
        {
            if (names.Find(id) is { } own)
                return own;
            var item = id[ShopPrefix.Length..];
            foreach (var form in ItemForms.Select(f => $"{f}_{item}").Prepend(item))
                if (Display(form, names) is var name && name != form)
                    return name;
            return id;
        }
        var parts = id.Split('_');
        var forms = ItemSources.Contains(parts[0]) ? ItemForms.Prepend(parts[0]).Distinct().ToArray() : new[] { parts[0] };
        for (var n = parts.Length - 1; n >= 1; n--)
        {
            var tail = string.Join('_', parts, 1, n);
            foreach (var form in forms)
                if (names.Find($"{form}_{tail}") is { } name)
                    return name;
        }
        return id;
    }

    internal static string Reason(long death, long sub, Logger log)
    {
        if (sub > 0 && sub < SubDeathReasons.Length && SubDeathReasons[sub] is { } words)
            return words;
        if (sub < 0 || sub >= SubDeathReasons.Length)
            Tell(log, $"sub-{sub}", $"History: SubDeathReason {sub} is outside the game's table; the DeathReason is shown");
        if (death >= 0 && death < DeathReasons.Length)
            return DeathReasons[death];
        Tell(log, $"death-{death}", $"History: DeathReason {death} is outside the game's table; shown raw");
        return $"reason {death}";
    }

    static Dictionary<uint, string> BuildCauseKeys()
    {
        var causes = new Dictionary<uint, string>
        {
            [Crc32.Hash(External)] = External,
            [Crc32.Hash(Internal)] = Internal
        };
        foreach (var kind in AttackKinds)
            causes.TryAdd(Crc32.Hash(kind), kind);
        return causes;
    }

    static Dictionary<string, string> BuildCauseLabels()
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [External] = "an unknown attacker",
            [Internal] = "internal damage"
        };
        for (var i = 0; i < AttackKinds.Length; i++)
            labels.TryAdd(AttackKinds[i], AttackLabels[i]);
        return labels;
    }

    internal static void Tell(Logger log, string key, string what)
    {
        lock (Told)
            if (!Told.Add(key))
                return;
        log.Write(what);
    }
}
