using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public enum RunKind
{
    Vanilla,
    Seeded,
    Modded
}

public enum RunReason
{
    NoMods,
    AllowedMods,
    SeedPlayed,
    SeedUnknown,
    Multiworld,
    ModNotAllowed,
    RowsUnexplained,
    CheatsOn
}

public sealed record RunInfo(RunKind Kind, RunReason Why, DateTime Decided)
{
    public uint? PlayId { get; init; }

    public string? Seed { get; init; }

    public string? Settings { get; init; }

    public string? Preset { get; init; }

    public string? Ootrr { get; init; }

    public string? SeedFolder { get; init; }

    public IReadOnlyList<string> Mods { get; init; } = Array.Empty<string>();

    public string? SettingsId => Kind == RunKind.Seeded && Settings is { Length: > 0 } settings ? Id(settings) : null;

    public string? SeedId => Kind == RunKind.Seeded && Settings is { Length: > 0 } settings && Seed is { Length: > 0 } seed ? Id(settings + "\n" + seed) : null;

    public bool Settled => Why is RunReason.ModNotAllowed or RunReason.CheatsOn or RunReason.SeedPlayed;

    public bool ForGood => Why is RunReason.ModNotAllowed or RunReason.CheatsOn;

    public bool SameSeed(RunInfo other) => string.Equals(Seed, other.Seed, StringComparison.Ordinal) && string.Equals(Settings, other.Settings, StringComparison.Ordinal);

    public static string Id(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();

    public string Told()
    {
        var what = Why switch
        {
            RunReason.SeedPlayed => $", seed {SeedFolder ?? Seed}",
            RunReason.ModNotAllowed => $", mods {string.Join(", ", Mods)}",
            _ => ""
        };
        return $"{Kind.ToString().ToLowerInvariant()} ({Why}{what})";
    }

    public JsonObject ToJson()
    {
        var node = new JsonObject
        {
            ["kind"] = Kind.ToString(),
            ["why"] = Why.ToString(),
            ["decided"] = Decided.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture)
        };
        if (PlayId is { } play)
            node["play_id"] = play;
        if (Seed is not null)
            node["seed"] = Seed;
        if (Settings is not null)
            node["settings"] = Settings;
        if (Preset is not null)
            node["preset"] = Preset;
        if (Ootrr is not null)
            node["ootrr"] = Ootrr;
        if (SeedFolder is not null)
            node["seed_folder"] = SeedFolder;
        if (Mods.Count > 0)
            node["mods"] = new JsonArray(Mods.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray());
        return node;
    }

    public static RunInfo? FromJson(JsonNode? node)
    {
        if (node?.AsObject() is not { } o
            || !Enum.TryParse<RunKind>(o["kind"]?.GetValue<string>(), out var kind)
            || !Enum.TryParse<RunReason>(o["why"]?.GetValue<string>(), out var why))
            return null;
        var decided = o["decided"]?.GetValue<string>() is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? time.ToLocalTime()
            : DateTime.Now;
        return new RunInfo(kind, why, decided)
        {
            PlayId = o["play_id"]?.GetValue<uint>(),
            Seed = o["seed"]?.GetValue<string>(),
            Settings = o["settings"]?.GetValue<string>(),
            Preset = o["preset"]?.GetValue<string>(),
            Ootrr = o["ootrr"]?.GetValue<string>(),
            SeedFolder = o["seed_folder"]?.GetValue<string>(),
            Mods = o["mods"]?.AsArray().Select(m => m?.GetValue<string>()).OfType<string>().ToArray() ?? Array.Empty<string>()
        };
    }
}
