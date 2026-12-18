using System.Globalization;

namespace OcarinaNotes;

public sealed record RupeeOffer(int[] Counts)
{
    public int Total => Counts.Sum();
}

public static class PlaygroundRupees
{
    public const int Most = 1000;
    public static readonly string[] Stamps = { "Obj_Rupee_Gold", "Obj_Rupee_Purple", "Obj_Rupee_Red", "Obj_Rupee_Blue", "Obj_Rupee_Green" };
    public static readonly int[] Values = { 200, 50, 20, 5, 1 };
    public static readonly string[] Names = { "gold", "purple", "red", "blue", "green" };
    public static readonly Color[] Plain =
    {
        Color.FromArgb(0xE8, 0xB8, 0x30), Color.FromArgb(0xA0, 0x40, 0xD0), Color.FromArgb(0xD0, 0x30, 0x30),
        Color.FromArgb(0x30, 0x70, 0xE0), Color.FromArgb(0x30, 0xB0, 0x40)
    };

    public static int[] Fewest(long value, int from = 0)
    {
        var counts = new int[Values.Length];
        var left = Math.Max(0, value);
        for (var i = from; i < Values.Length; i++)
        {
            counts[i] = (int)Math.Min(int.MaxValue, left / Values[i]);
            left -= (long)counts[i] * Values[i];
        }
        return counts;
    }

    public static long Value(int[] counts)
    {
        var total = 0L;
        for (var i = 0; i < Values.Length; i++)
            total += (long)counts[i] * Values[i];
        return total;
    }

    public static (IReadOnlyList<RupeeOffer> Offers, bool Overflowed) Offers(int[] casket, int inPlay, bool packed)
    {
        var value = Value(casket);
        var offers = new List<RupeeOffer>();
        var overflowed = false;
        for (var d = 0; d < Values.Length; d++)
        {
            if (Values[d] > value)
                continue;
            var counts = new int[Values.Length];
            counts[d] = (int)(value / Values[d]);
            var rest = Fewest(value % Values[d], d + 1);
            for (var i = d + 1; i < Values.Length; i++)
                counts[i] += rest[i];
            if ((!packed && counts.SequenceEqual(casket)) || offers.Any(o => o.Counts.SequenceEqual(counts)))
                continue;
            if (inPlay - casket.Sum() + counts.Sum() > Most)
            {
                overflowed = true;
                continue;
            }
            offers.Add(new RupeeOffer(counts));
        }
        return (offers, overflowed);
    }

    public static string Describe(int[] counts) =>
        string.Join(" + ", Enumerable.Range(0, Values.Length).Where(i => counts[i] > 0).Select(i => $"{counts[i].ToString(CultureInfo.InvariantCulture)} {Names[i]}"));

    public static List<int> Shuffled(int[] counts, Random random)
    {
        var list = new List<int>();
        for (var i = 0; i < counts.Length; i++)
            for (var n = 0; n < counts[i]; n++)
                list.Add(i);
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}
