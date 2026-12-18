namespace OcarinaNotes;

public sealed record ProgressLists(DateTime Time, Func<string, byte[]?> List, bool Kept);

public sealed record ProgressCategory(string Label, int Done, int Total);

public sealed record ProgressReading(DateTime Time, IReadOnlyList<ProgressCategory> Categories, double Completion)
{
    public int Percent => (int)Math.Floor(Completion * 100 + 1e-9);
}

public static class GameProgress
{
    static readonly (string Label, string List, (int First, int Last)[] Bits)[] Categories =
    {
        ("Places discovered", "location", new[] { (0, 33) }),
        ("Story quests completed", "episode", new[] { (199, 217) }),
        ("Songs learned", "ocarina_score", new[] { (0, 11) }),
        ("Treasure chests opened", "treasure_box", new[] { (0, 185) }),
        ("Pieces of Heart found", "heart_pieces", new[] { (0, 35) }),
        ("Gold Skulltulas defeated", "gold_skulltula", new[] { (0, 99) }),
        ("Dungeon rooms explored", "room", new[] { (0, 274) }),
        ("Dungeon floors explored", "floor", new[] { (0, 43) }),
        ("Kinds of enemies defeated", "defeated_enemy", new[] { (0, 98), (100, 119) }),
        ("Business Scrubs met", "business_scrub", new[] { (0, 17) }),
        ("Magic beans planted", "soft_soil", new[] { (0, 9) }),
        ("Shops, games and fountains found", "icon", new[] { (0, 34) })
    };

    public static IReadOnlyList<string> Labels { get; } = Categories.Select(c => c.Label).ToArray();

    public static IReadOnlyList<(string Label, string List, (int First, int Last)[] Bits)> Ranges => Categories;

    internal static int CategoryOf(string list, int bit)
    {
        for (var i = 0; i < Categories.Length; i++)
            if (Categories[i].List == list && Categories[i].Bits.Any(b => bit >= b.First && bit <= b.Last))
                return i;
        return -1;
    }

    public static ProgressReading? Read(MapSync sync) =>
        Lists(sync) is { } lists ? Of(lists.Time, lists.List) : null;

    public static ProgressLists? Lists(MapSync sync) => sync.Game.Lists(sync.State == SyncState.Syncing);

    public static object Version(MapSync sync) => (sync.Game.Version, sync.State == SyncState.Syncing);

    public static bool Bit(byte[] data, int bit) => (bit >> 3) < data.Length && ((data[bit >> 3] >> (bit & 7)) & 1) == 1;

    public static ProgressReading Of(DateTime time, Func<string, byte[]?> list)
    {
        var categories = new List<ProgressCategory>();
        foreach (var (label, key, bits) in Categories)
        {
            var total = bits.Sum(b => b.Last - b.First + 1);
            var data = list(key);
            if (data is null || data.Length != MapSync.ListBytes(key))
            {
                categories.Add(new ProgressCategory(label, 0, total));
                continue;
            }
            var done = 0;
            foreach (var (first, last) in bits)
                for (var i = first; i <= last; i++)
                    if (((data[i >> 3] >> (i & 7)) & 1) == 1)
                        done++;
            categories.Add(new ProgressCategory(label, done, total));
        }
        var completion = categories.Average(c => c.Done / (double)c.Total);
        return new ProgressReading(time, categories, completion);
    }
}
