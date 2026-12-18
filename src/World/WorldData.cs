using System.Globalization;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record WorldIndex(DateTime? Published, int Installs, int Playthroughs, IReadOnlyDictionary<int, int> Heroes, IReadOnlyList<string> Hall);

public sealed record WorldEntry(string Name, long Time, string Date, RunMark Mark = RunMark.None, bool Verified = false);

public sealed record WorldBoard(string Row, int Count, IReadOnlyList<WorldEntry> Best, IReadOnlyList<long> Edges, IReadOnlyList<long> Counts)
{
    public int BinOf(long time)
    {
        for (var i = Edges.Count - 1; i >= 0; i--)
            if (time >= Edges[i])
                return i;
        return 0;
    }

    public (int Rank, int Of) Place(long time, bool counted)
    {
        int faster;
        if (Best.Count >= Count || (Best.Count > 0 && time <= Best[^1].Time))
            faster = Best.Count(e => e.Time < time);
        else
        {
            var bin = BinOf(time);
            faster = 0;
            for (var i = 0; i < bin && i < Counts.Count; i++)
                faster += (int)Counts[i];
            if (bin < Counts.Count)
                faster += (int)(Counts[bin] / 2);
        }
        var of = counted ? Math.Max(Count, faster + 1) : Count + 1;
        return (Math.Min(faster + 1, of), of);
    }
}

public sealed class WorldBucket
{
    public int N { get; private set; }
    public Dictionary<string, long[]> Bits { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> Sums { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long[]> TotalBins { get; } = new(StringComparer.Ordinal);
    public long[] Played { get; private set; } = Array.Empty<long>();
    public long[] PlayedFine { get; private set; } = Array.Empty<long>();
    public long[] FineEdges { get; private set; } = Array.Empty<long>();

    public static WorldBucket Parse(JsonObject node)
    {
        var bucket = new WorldBucket { N = node["n"]?.GetValue<int>() ?? 0 };
        foreach (var (list, counts) in node["bits"]?.AsObject() ?? new JsonObject())
            if (counts is JsonArray array)
                bucket.Bits[list] = array.Select(c => c?.GetValue<long>() ?? 0).ToArray();
        foreach (var (key, total) in node["totals"]?.AsObject() ?? new JsonObject())
        {
            if (total?["sum"]?.GetValue<long>() is { } sum)
                bucket.Sums[key] = sum;
            if (total?["bins"] is JsonArray bins)
                bucket.TotalBins[key] = bins.Select(c => c?.GetValue<long>() ?? 0).ToArray();
        }
        if (node["played"]?["counts"] is JsonArray played)
            bucket.Played = played.Select(c => c?.GetValue<long>() ?? 0).ToArray();
        if (node["played_fine"]?["counts"] is JsonArray fine && node["played_fine"]?["edges_minutes"] is JsonArray edges && fine.Count == edges.Count)
        {
            bucket.PlayedFine = fine.Select(c => c?.GetValue<long>() ?? 0).ToArray();
            bucket.FineEdges = edges.Select(c => c?.GetValue<long>() ?? 0).ToArray();
        }
        return bucket;
    }

    static void Merge(Dictionary<string, long[]> into, Dictionary<string, long[]> from)
    {
        foreach (var (key, counts) in from)
        {
            if (!into.TryGetValue(key, out var mine) || mine.Length < counts.Length)
            {
                var grown = new long[counts.Length];
                mine?.CopyTo(grown, 0);
                into[key] = mine = grown;
            }
            for (var i = 0; i < counts.Length; i++)
                mine[i] += counts[i];
        }
    }

    public void Add(WorldBucket other)
    {
        N += other.N;
        Merge(Bits, other.Bits);
        Merge(TotalBins, other.TotalBins);
        foreach (var (key, sum) in other.Sums)
            Sums[key] = Sums.GetValueOrDefault(key) + sum;
        if (Played.Length < other.Played.Length)
        {
            var grown = new long[other.Played.Length];
            Played.CopyTo(grown, 0);
            Played = grown;
        }
        for (var i = 0; i < other.Played.Length; i++)
            Played[i] += other.Played[i];
        if (other.PlayedFine.Length > 0 && (PlayedFine.Length == 0 || other.FineEdges.SequenceEqual(FineEdges)))
        {
            if (PlayedFine.Length == 0)
            {
                PlayedFine = new long[other.PlayedFine.Length];
                FineEdges = other.FineEdges;
            }
            for (var i = 0; i < other.PlayedFine.Length; i++)
                PlayedFine[i] += other.PlayedFine[i];
        }
    }

    public double Share(string list, int bit) =>
        N > 0 && Bits.TryGetValue(list, out var counts) && bit < counts.Length ? counts[bit] / (double)N : 0;

    public double? Average(string key) => N > 0 && Sums.TryGetValue(key, out var sum) ? sum / (double)N : null;

}

public sealed record WorldCohort(int Percent, int Low, int High, WorldBucket Bucket);

public sealed record WorldTime(int N, long Sum, IReadOnlyList<long> Counts)
{
    public double Average => N > 0 ? Sum / (double)N : 0;
}

public sealed class WorldTimes
{
    public static readonly WorldTimes None = new(Array.Empty<long>(), new Dictionary<string, WorldTime>(StringComparer.Ordinal));

    WorldTimes(IReadOnlyList<long> edges, IReadOnlyDictionary<string, WorldTime> times)
    {
        Edges = edges;
        Times = times;
    }

    public IReadOnlyList<long> Edges { get; }

    public IReadOnlyDictionary<string, WorldTime> Times { get; }

    public WorldTime? Of(string list, int bit) => Times.GetValueOrDefault($"{list}:{bit.ToString(CultureInfo.InvariantCulture)}");

    public static WorldTimes Parse(JsonNode? node)
    {
        if (node?["edges_minutes"] is not JsonArray edges || node["times"] is not JsonObject times)
            return None;
        var edgeList = edges.Select(e => e?.GetValue<long>() ?? 0).ToArray();
        var parsed = new Dictionary<string, WorldTime>(StringComparer.Ordinal);
        foreach (var (key, value) in times)
            if (value?["n"]?.GetValue<int>() is > 0 and var n && value["counts"] is JsonArray counts && counts.Count == edgeList.Length)
                parsed[key] = new WorldTime(n, value["sum"]?.GetValue<long>() ?? 0, counts.Select(c => c?.GetValue<long>() ?? 0).ToArray());
        return new WorldTimes(edgeList, parsed);
    }
}

public sealed record ProfileFind(string List, int Bit, double Share);

public sealed record ProfileTotal(string Key, long Value, double Average);

public sealed record ProfileTime(string List, int Bit, long Seconds, long Average);

public enum RunMark
{
    None,
    Seeded,
    Modded
}

public static class RunMarks
{
    public static RunMark Parse(string? text) => text switch
    {
        "seeded" => RunMark.Seeded,
        "modded" => RunMark.Modded,
        _ => RunMark.None
    };

    public static string? Tag(RunMark mark) => mark switch
    {
        RunMark.Seeded => "SEEDED",
        RunMark.Modded => "MODDED",
        _ => null
    };
}

public sealed record WorldProfile(int Percent, long PlayedMinutes, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<ProfileFind> Rare, IReadOnlyList<ProfileTotal> Standout, IReadOnlyList<ProfileTime> Fast)
{
    public RunMark Mark { get; init; }

    public static IReadOnlyList<WorldProfile> Parse(JsonNode? node, RunMark mark = RunMark.None)
    {
        var profiles = new List<WorldProfile>();
        foreach (var item in node?["profiles"]?.AsArray() ?? new JsonArray())
        {
            if (item?["percent"]?.GetValue<int>() is not (>= 0 and <= 100 and var percent))
                continue;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (key, value) in item["counts"]?.AsObject() ?? new JsonObject())
                if (value?.GetValue<int>() is { } count)
                    counts[key] = count;
            var rare = (item["rare"]?.AsArray() ?? new JsonArray())
                .Select(r => new ProfileFind(r?["list"]?.GetValue<string>() ?? "", r?["bit"]?.GetValue<int>() ?? -1, r?["share"]?.GetValue<double>() ?? 1))
                .Where(r => r.List.Length > 0 && r.Bit >= 0).ToList();
            var standout = (item["standout"]?.AsArray() ?? new JsonArray())
                .Select(t => new ProfileTotal(t?["key"]?.GetValue<string>() ?? "", t?["value"]?.GetValue<long>() ?? 0, t?["average"]?.GetValue<double>() ?? 0))
                .Where(t => t.Key.Length > 0 && t.Average > 0).ToList();
            var fast = (item["fast"]?.AsArray() ?? new JsonArray())
                .Select(f => new ProfileTime(f?["list"]?.GetValue<string>() ?? "", f?["bit"]?.GetValue<int>() ?? -1, f?["seconds"]?.GetValue<long>() ?? 0, f?["average"]?.GetValue<long>() ?? 0))
                .Where(f => f.List.Length > 0 && f.Bit >= 0 && f.Seconds > 0 && f.Average > 0).ToList();
            profiles.Add(new WorldProfile(percent, Math.Max(0, item["played_minutes"]?.GetValue<long>() ?? 0), counts, rare, standout, fast) { Mark = mark });
        }
        return profiles;
    }
}

public static class ProfileDeviation
{
    const int Neighbours = 6;
    const int Fewest = 3;
    const double Clip = 3;
    const double Floor = 0.2;
    const double Typical = 0.5;

    public static (double[] Profiles, double Own) Of(IReadOnlyList<WorldProfile> profiles, WorldProfile? own)
    {
        var vanilla = new List<WorldProfile>();
        var self = new int[profiles.Count];
        for (var i = 0; i < profiles.Count; i++)
        {
            self[i] = profiles[i].Mark == RunMark.None ? vanilla.Count : -1;
            if (self[i] >= 0)
                vanilla.Add(profiles[i]);
        }
        var features = vanilla.Select(Features).ToArray();
        var scored = new (double Size, double Lean)[profiles.Count];
        for (var i = 0; i < profiles.Count; i++)
            scored[i] = Score(profiles[i], self[i] >= 0 ? features[self[i]] : Features(profiles[i]), vanilla, features, self[i]);
        var mine = own is null ? ((double Size, double Lean)?)null : Score(own, Features(own), vanilla, features, -1);
        var sizes = scored.Where((_, i) => profiles[i].Mark == RunMark.None).Select(s => s.Size).Where(s => s > 0).OrderBy(s => s).ToArray();
        var median = sizes.Length == 0 ? 0 : sizes[sizes.Length / 2];
        double Place((double Size, double Lean) s)
        {
            var away = Math.Max(0, s.Size - Typical * median);
            return s.Lean < 0 ? -away : away;
        }
        return (scored.Select(Place).ToArray(), mine is { } m ? Place(m) : 0);
    }

    static Dictionary<string, double> Features(WorldProfile profile)
    {
        var features = new Dictionary<string, double>(StringComparer.Ordinal);
        if (profile.PlayedMinutes > 0)
            features[""] = -Math.Log(profile.PlayedMinutes + 10);
        foreach (var (list, count) in profile.Counts)
            features[list] = Math.Log(count + 2);
        return features;
    }

    static (double Size, double Lean) Score(WorldProfile subject, Dictionary<string, double> mine, IReadOnlyList<WorldProfile> profiles, Dictionary<string, double>[] features, int self)
    {
        var near = new List<int>();
        for (var reach = 2; reach <= 100 && near.Count < Neighbours; reach += 2)
        {
            near.Clear();
            for (var j = 0; j < profiles.Count; j++)
                if (j != self && Math.Abs(profiles[j].Percent - subject.Percent) <= reach)
                    near.Add(j);
        }
        var signed = new List<double>();
        foreach (var (key, value) in mine)
        {
            var theirs = near.Where(j => features[j].ContainsKey(key)).Select(j => features[j][key]).ToArray();
            if (theirs.Length < Fewest)
                continue;
            var mean = theirs.Average();
            var spread = Math.Max(Floor, Math.Sqrt(theirs.Average(v => (v - mean) * (v - mean))));
            signed.Add(Math.Clamp((value - mean) / spread, -Clip, Clip));
        }
        var lifts = subject.Fast.Select(f => Math.Log(f.Average / (double)f.Seconds))
            .Concat(subject.Rare.Select(r => 0.5 * Math.Log(1 / Math.Max(0.02, r.Share))))
            .Concat(subject.Standout.Select(s => Math.Log(s.Value / s.Average)))
            .Select(x => Math.Clamp(x, 0, Clip))
            .ToList();
        var all = signed.Concat(lifts).ToList();
        if (all.Count == 0)
            return (0, 0);
        return (Math.Sqrt(all.Average(x => x * x)), signed.Count == 0 ? 0 : signed.Average());
    }
}

public sealed class WorldPublished
{
    public const int Enough = 10;
    const double Typical = 0.5;
    static readonly (string Key, RunMark Mark)[] MarkedSets = { ("seeded", RunMark.Seeded), ("modded", RunMark.Modded) };

    readonly Dictionary<(string, int), int?> _typical = new();

    WorldPublished(WorldIndex index, IReadOnlyDictionary<int, WorldBucket> buckets, IReadOnlyDictionary<string, WorldBoard> boards, WorldTimes times, IReadOnlyList<WorldProfile> profiles)
    {
        Index = index;
        Buckets = buckets;
        Boards = boards;
        Times = times;
        Profiles = profiles;
    }

    public static string ProfilesPath(string root) => Path.Combine(root, "v1", "profiles.json");

    public WorldIndex Index { get; }
    public IReadOnlyDictionary<int, WorldBucket> Buckets { get; }
    public IReadOnlyDictionary<string, WorldBoard> Boards { get; }
    public WorldTimes Times { get; }
    public IReadOnlyList<WorldProfile> Profiles { get; }
    public int ProfileCount { get; private init; }

    public static string IndexPath(string root) => Path.Combine(root, "v1", "index.json");

    public static WorldPublished? Read(string root)
    {
        var indexPath = IndexPath(root);
        if (!File.Exists(indexPath))
            return null;
        var node = JsonNode.Parse(File.ReadAllText(indexPath))?.AsObject();
        if (node is null)
            return null;
        DateTime? published = DateTime.TryParse(node["published"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at) ? at : null;
        var counts = node["counts"]?.AsObject();
        var heroes = new Dictionary<int, int>();
        foreach (var (key, value) in counts?["heroes"]?.AsObject() ?? new JsonObject())
            if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent) && value?.GetValue<int>() is { } n)
                heroes[percent] = n;
        var hall = (node["hall"]?.AsArray() ?? new JsonArray()).Select(r => r?.GetValue<string>()).OfType<string>().ToList();
        var index = new WorldIndex(published, counts?["installs"]?.GetValue<int>() ?? 0, counts?["playthroughs"]?.GetValue<int>() ?? 0, heroes, hall);
        var buckets = new Dictionary<int, WorldBucket>();
        foreach (var entry in node["heroes"]?.AsArray() ?? new JsonArray())
        {
            if (entry?.GetValue<int>() is not (>= 0 and <= 100 and var percent))
                continue;
            var path = Path.Combine(root, "v1", "heroes", $"{percent.ToString(CultureInfo.InvariantCulture)}.json");
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject bucket)
                buckets[percent] = WorldBucket.Parse(bucket);
        }
        var boards = new Dictionary<string, WorldBoard>(StringComparer.Ordinal);
        foreach (var row in hall)
        {
            var path = Path.Combine(root, "v1", "hall", $"{row.Replace(':', '-')}.json");
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject board)
                continue;
            var best = (board["best"]?.AsArray() ?? new JsonArray())
                .Select(e => new WorldEntry(e?["name"]?.GetValue<string>() ?? "", e?["time"]?.GetValue<long>() ?? 0, e?["date"]?.GetValue<string>() ?? "",
                    RunMarks.Parse(e?["mark"]?.GetValue<string>()), e?["verified"]?.GetValue<bool>() == true))
                .ToList();
            var edges = (board["histogram"]?["edges_hundredths"]?.AsArray() ?? new JsonArray()).Select(e => e?.GetValue<long>() ?? 0).ToList();
            var bins = (board["histogram"]?["counts"]?.AsArray() ?? new JsonArray()).Select(e => e?.GetValue<long>() ?? 0).ToList();
            boards[row] = new WorldBoard(row, board["count"]?.GetValue<int>() ?? best.Count, best, edges, bins);
        }
        var timesPath = Path.Combine(root, "v1", "milestones.json");
        var times = File.Exists(timesPath) ? WorldTimes.Parse(JsonNode.Parse(File.ReadAllText(timesPath))) : WorldTimes.None;
        var profilesPath = ProfilesPath(root);
        var profilesNode = File.Exists(profilesPath) ? JsonNode.Parse(File.ReadAllText(profilesPath)) : null;
        var profiles = WorldProfile.Parse(profilesNode).ToList();
        foreach (var (key, mark) in MarkedSets)
            profiles.AddRange(WorldProfile.Parse(profilesNode?[key], mark));
        return new WorldPublished(index, buckets, boards, times, profiles)
        {
            ProfileCount = profilesNode?["n"]?.GetValue<int>() ?? 0
        };
    }

    public WorldCohort Cohort(int percent, bool widen, int distance)
    {
        var reach = widen ? Math.Max(0, distance) : 0;
        WorldCohort cohort = new(percent, percent, percent, new WorldBucket());
        for (var d = 0; d <= reach; d++)
        {
            var low = Math.Max(0, percent - d);
            var high = Math.Min(100, percent + d);
            var merged = new WorldBucket();
            for (var p = low; p <= high; p++)
                if (Buckets.TryGetValue(p, out var bucket))
                    merged.Add(bucket);
            cohort = new WorldCohort(percent, low, high, merged);
            if (merged.N >= Enough)
                break;
        }
        return cohort;
    }

    public int? TypicalPercent(string list, int bit)
    {
        if (_typical.TryGetValue((list, bit), out var known))
            return known;
        int? found = null;
        foreach (var (percent, bucket) in Buckets.OrderBy(b => b.Key))
            if (bucket.Share(list, bit) >= Typical)
            {
                found = percent;
                break;
            }
        _typical[(list, bit)] = found;
        return found;
    }
}

public enum MilestoneKind
{
    Story,
    Song,
    Place
}

public sealed record Milestone(MilestoneKind Kind, string List, int Bit, string Name);

public static class Milestones
{
    public static IReadOnlyList<Milestone> All(MessageNames names)
    {
        var all = new List<Milestone>();
        foreach (var (id, bit) in Quests.Completions)
            if (names.Quest(id)?.Title is { Length: > 0 } title)
                all.Add(new Milestone(MilestoneKind.Story, Quests.List, bit, title));
        foreach (var (bit, id) in ProgressNames.OcarinaScore)
            if (names.Find(id) is { Length: > 0 } song)
                all.Add(new Milestone(MilestoneKind.Song, Quests.SongList, bit, song));
        if (SaveLists.All.FirstOrDefault(l => l.Name == PlaceList) is { } places)
            for (var i = 0; i < places.Sources.Length; i++)
                if (places.Sources[i] is [{ Kind: SaveBitKind.Flag } source] && names.VisitedPlace((uint)source.Value) is { Length: > 0 } place)
                    all.Add(new Milestone(MilestoneKind.Place, PlaceList, i, place));
        return all;
    }

    public const string PlaceList = "location";
}
