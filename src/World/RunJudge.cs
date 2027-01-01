namespace OcarinaNotes;

public sealed record RunState(SaveSlot Slot, IReadOnlySet<int> Files);

public sealed record RunEvidence(
    IReadOnlyList<RunState> States,
    IReadOnlyList<GameSession> Sessions,
    bool Played,
    bool Multiworld,
    IReadOnlyList<ModFolder> Mods,
    Func<ModFolder, SeedFacts?> Facts,
    Func<ModFolder, IReadOnlySet<uint>> Rows,
    IReadOnlyDictionary<ulong, string?> VanillaChests,
    GameDataTable Table)
{
    public bool PacksUnread { get; init; }
}

public sealed record ChestVerdict(int Opened, int Disagree);

public static class RunJudge
{
    public const int Shuffled = 3;
    const string SeedName = "Randomizer ";
    const string MultiworldName = "Archipelia";
    public static readonly string[] Markers = { "archipelia-bound.txt", "archipelia-slots.txt" };
    static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(1);
    static readonly string[] Uncounted = { "Bundle", "Rupee", "MagicJar", "Dungeon_" };
    static readonly string[] Prefixes = { "Obj_Armor_", "TBox_", "Item_" };
    static readonly HashSet<uint> OneWay = OneWayFlags.Hashes.ToHashSet();

    public static uint? Owned(string? actor)
    {
        if (string.IsNullOrEmpty(actor) || Uncounted.Any(actor.Contains))
            return null;
        var rest = actor;
        foreach (var prefix in Prefixes)
            if (actor.StartsWith(prefix, StringComparison.Ordinal))
            {
                rest = actor[prefix.Length..];
                break;
            }
        foreach (var name in new[] { actor, $"Weapon_{rest}", $"Armor_{rest}", $"Armor_Adult_{rest}", $"Armor_Child_{rest}" })
        {
            var hash = Murmur3.Hash($"IsGet.{name}");
            if (OneWay.Contains(hash))
                return hash;
        }
        return null;
    }

    public static uint Opened(ulong key) => Murmur3.Hash($"IsTreasureBoxOpen.{key}");

    public static ChestVerdict Chests(SaveSlot save, IReadOnlyList<ChestChange> chests)
    {
        int opened = 0, disagree = 0;
        foreach (var chest in chests)
        {
            if (chest.Progressive || !save.Flag(Opened(chest.Key)))
                continue;
            opened++;
            if (Owned(chest.Seeded) is { } mine && mine != Owned(chest.Vanilla) && !save.Flag(mine))
                disagree++;
        }
        return new ChestVerdict(opened, disagree);
    }

    public static int VanillaDisagreements(SaveSlot save, IReadOnlyDictionary<ulong, string?> vanilla) =>
        vanilla.Count(c => Owned(c.Value) is { } flag && save.Flag(Opened(c.Key)) && !save.Flag(flag));

    public static (RunInfo? Run, IReadOnlyList<string> Lines) Decide(RunEvidence evidence, DateTime now)
    {
        var lines = new List<string>();
        var states = evidence.States.Where(s => s.Slot.Saved is not null).ToList();
        var newest = states.OrderByDescending(s => s.Slot.Saved).FirstOrDefault()?.Slot;
        var loaded = Loaded(evidence, states);
        var refused = loaded.Where(m => m.Verdict == ModVerdict.NotAllowed).ToList();
        if (refused.Count > 0)
            return (new RunInfo(RunKind.Modded, RunReason.ModNotAllowed, now) { Mods = refused.Select(m => m.Shown).ToArray() }, lines);
        if (evidence.Sessions.Any(s => s.Cheats && states.Any(s.Wrote)))
            return (new RunInfo(RunKind.Modded, RunReason.CheatsOn, now), lines);
        if (evidence.PacksUnread && Unread(evidence, states, now) is { Count: > 0 } packed)
            return (new RunInfo(RunKind.Modded, RunReason.ModNotAllowed, now) { Mods = packed }, lines);
        if (evidence.Multiworld)
            return (new RunInfo(RunKind.Seeded, RunReason.Multiworld, now), lines);
        if (newest is null)
            return (null, lines);
        if (Played(evidence, states, now) is { } played)
            return (played, lines);
        var earliest = states.Min(s => s.Slot.Saved!.Value).ToUniversalTime();
        var unknown = newest.Progress.Hashes.Where(h => evidence.Table.Kind(h) == GameDataKind.Unknown).ToHashSet();
        var explained = new HashSet<uint>();
        foreach (var mod in evidence.Mods.Where(m => m.Verdict is ModVerdict.Allowed or ModVerdict.Ours))
            explained.UnionWith(evidence.Rows(mod));
        var possible = new List<ModFolder>();
        foreach (var mod in evidence.Mods.Where(m => m.Seed is not null))
        {
            var seed = mod.Seed!;
            if (seed.Made - earliest > Tolerance)
            {
                lines.Add($"{mod.Name}: made {seed.Made:yyyy-MM-dd HH:mm} UTC, after the run began");
                continue;
            }
            if (evidence.Facts(mod) is not { } facts)
            {
                lines.Add($"{mod.Name}: not readable, so it cannot be ruled out");
                possible.Add(mod);
                continue;
            }
            var missing = facts.Rows.Count(h => !newest.Progress.Has(h));
            var extra = unknown.Count(h => !facts.Rows.Contains(h) && !explained.Contains(h));
            if (missing > 0 || extra > 0)
            {
                lines.Add($"{mod.Name}: rows, {missing} of its own missing, {extra} unexplained");
                continue;
            }
            var chests = Chests(newest, facts.Chests);
            lines.Add($"{mod.Name}: {chests.Opened} changed chest(s) opened, {chests.Disagree} disagree");
            if (chests.Disagree == 0)
                possible.Add(mod);
        }
        var vanilla = VanillaDisagreements(newest, evidence.VanillaChests);
        lines.Add($"{vanilla} vanilla disagreement(s), {unknown.Count} hash(es) outside the game's table");
        if (vanilla >= Shuffled)
            return (new RunInfo(RunKind.Seeded, RunReason.SeedUnknown, now), lines);
        if (possible.Count > 0 || vanilla > 0)
        {
            lines.Add($"undecided until a session or a chest settles it ({(possible.Count > 0 ? string.Join(", ", possible.Select(m => m.Name)) : "its chests")})");
            return (null, lines);
        }
        if (unknown.Any(h => !explained.Contains(h)))
            return (new RunInfo(RunKind.Modded, RunReason.RowsUnexplained, now), lines);
        return (new RunInfo(RunKind.Vanilla, loaded.Any(m => m.Verdict == ModVerdict.Allowed) ? RunReason.AllowedMods : RunReason.NoMods, now), lines);
    }

    static IEnumerable<string> Named(RunEvidence evidence, IReadOnlyList<RunState> states) =>
        evidence.Sessions.Where(s => (s.Live && evidence.Played) || states.Any(s.Wrote)).SelectMany(s => s.Mods);

    static List<string> Unread(RunEvidence evidence, IReadOnlyList<RunState> states, DateTime now) =>
        Named(evidence, states).Where(n => !evidence.Mods.Any(m => Is(m, Bare(n))) && SeedNamed(n, evidence.Mods, now) is null)
            .Select(Bare).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static bool Is(ModFolder mod, string bare) =>
        string.Equals(Bare(mod.Name), bare, StringComparison.OrdinalIgnoreCase) || (mod.Id is { } id && string.Equals(Bare(id), bare, StringComparison.OrdinalIgnoreCase));

    static List<ModFolder> Loaded(RunEvidence evidence, IReadOnlyList<RunState> states)
    {
        var names = Named(evidence, states)
            .Select(Bare)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return evidence.Mods.Where(m => names.Any(n => Is(m, n))).DistinctBy(m => Bare(m.Name), StringComparer.OrdinalIgnoreCase).ToList();
    }

    static RunInfo? Played(RunEvidence evidence, IReadOnlyList<RunState> states, DateTime now)
    {
        foreach (var session in evidence.Sessions.OrderByDescending(s => s.Start))
        {
            if (!states.Any(session.Wrote))
                continue;
            foreach (var name in session.Mods)
                if (SeedNamed(name, evidence.Mods, now) is { } run)
                    return run;
        }
        return null;
    }

    static string Bare(string name) => name[(name.LastIndexOf('/') + 1)..].TrimStart('-', '_', '~');

    static RunInfo? SeedNamed(string loaded, IReadOnlyList<ModFolder> mods, DateTime now)
    {
        var bare = Bare(loaded);
        if (mods.FirstOrDefault(m => m.Seed is not null && Is(m, bare)) is { Seed: { } seed } mod)
            return new RunInfo(RunKind.Seeded, seed.Multiworld ? RunReason.Multiworld : RunReason.SeedPlayed, now)
            {
                Seed = seed.Seed,
                Settings = seed.Settings,
                Preset = seed.Preset,
                Ootrr = seed.Ootrr,
                SeedFolder = mod.Name
            };
        if (bare.StartsWith(MultiworldName, StringComparison.OrdinalIgnoreCase))
            return new RunInfo(RunKind.Seeded, RunReason.Multiworld, now) { SeedFolder = loaded };
        if (bare.StartsWith(SeedName, StringComparison.OrdinalIgnoreCase))
            return new RunInfo(RunKind.Seeded, RunReason.SeedPlayed, now) { Seed = bare[SeedName.Length..], SeedFolder = loaded };
        return null;
    }

    public static RunInfo? Settle(RunInfo? kept, RunInfo? fresh)
    {
        if (kept is null || fresh is null)
            return fresh ?? kept;
        if (fresh.ForGood && !kept.ForGood)
            return fresh;
        if (kept.Why == RunReason.SeedPlayed && fresh.Why == RunReason.SeedPlayed)
            return fresh;
        return kept.Settled || (kept.Kind == RunKind.Seeded && fresh.Kind == RunKind.Vanilla) ? kept : fresh;
    }
}
