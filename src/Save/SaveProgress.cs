using System.Globalization;

namespace OcarinaNotes;

public enum SaveBitKind : byte
{
    Flag,
    NotFlag,
    Key,
    Bit,
    List
}

public readonly record struct SaveBitSource(SaveBitKind Kind, ulong Value, int Bit = 0, string? List = null);

public sealed record SaveList(string Name, int Bits, SaveBitSource[]?[] Sources);

public sealed record SlotLists(IReadOnlyDictionary<string, byte[]> Lists, IReadOnlyDictionary<string, byte[]> Known)
{
    public int Differences(Func<string, byte[]?> report)
    {
        var differences = 0;
        foreach (var (key, mine) in Lists)
        {
            if (report(key) is not { } theirs || !Known.TryGetValue(key, out var known))
                continue;
            for (var i = 0; i < mine.Length && i < theirs.Length; i++)
                differences += System.Numerics.BitOperations.PopCount((uint)((mine[i] ^ theirs[i]) & known[i]));
        }
        return differences;
    }

    public bool Lacks(string key, Func<string, byte[]?> report)
    {
        if (!Lists.TryGetValue(key, out var mine) || !Known.TryGetValue(key, out var known) || report(key) is not { } theirs)
            return false;
        for (var i = 0; i < mine.Length && i < theirs.Length; i++)
            if ((mine[i] & known[i] & ~theirs[i]) != 0)
                return true;
        return false;
    }

    public bool IsEmpty(Func<string, byte[]?> report) => Lists.Keys.All(key => report(key) is not { } bytes || bytes.All(b => b == 0));
}

public sealed class SaveFlags
{
    const int Depth = 16;

    readonly SaveSlot _slot;
    readonly GameDataTable _table;
    readonly Dictionary<uint, bool> _evaluated = new();

    public SaveFlags(SaveSlot slot, GameDataTable table)
    {
        _slot = slot;
        _table = table;
    }

    public uint Raw(uint hash) => _slot.Progress.Raw(hash) ?? _table.Default(hash);

    public bool? Flag(uint hash) => Flag(hash, 0);

    public long? Number(uint hash) => _table.Kind(hash) switch
    {
        GameDataKind.Int => unchecked((int)Raw(hash)),
        GameDataKind.UInt => Raw(hash),
        GameDataKind.Float => (long)Math.Truncate(BitConverter.UInt32BitsToSingle(Raw(hash)) * 1000.0),
        GameDataKind.UInt64 => _slot.Progress.UInt64(hash) is { } wide ? unchecked((long)wide) : 0,
        GameDataKind.Int64 => _slot.Progress.Int64(hash) ?? 0,
        _ => null
    };

    bool? Flag(uint hash, int depth) => _table.Kind(hash) switch
    {
        GameDataKind.Bool => Raw(hash) != 0,
        GameDataKind.Int or GameDataKind.UInt => Raw(hash) != 0,
        GameDataKind.BoolExp => Evaluate(hash, depth),
        _ => null
    };

    bool? Evaluate(uint hash, int depth)
    {
        if (_evaluated.TryGetValue(hash, out var known))
            return known;
        if (depth > Depth || _table.Program(hash) is not { Length: > 0 } program)
            return null;
        var stack = new Stack<bool>();
        for (var i = 0; i < program.Length; i++)
        {
            var step = program[i];
            switch (step.Op)
            {
                case 0:
                    if (Flag(step.Operand, depth + 1) is not { } flag)
                        return null;
                    stack.Push(flag);
                    break;
                case 10:
                    if (Evaluate(step.Operand, depth + 1) is not { } inner)
                        return null;
                    stack.Push(inner);
                    break;
                case 1 or 11 or 12:
                {
                    if (i + 1 >= program.Length || program[i + 1].Op != 2)
                        return null;
                    var reference = program[++i].Operand;
                    if (_table.EnumIndex(step.Operand, Raw(step.Operand)) is not { } current || _table.EnumIndex(step.Operand, reference) is not { } against)
                        return null;
                    stack.Push(step.Op switch
                    {
                        1 => current == against,
                        11 => current < against,
                        _ => current > against
                    });
                    break;
                }
                case 15 or 18 or 19:
                {
                    if (i + 1 >= program.Length || program[i + 1].Op != 16)
                        return null;
                    var against = unchecked((int)program[++i].Operand);
                    var current = unchecked((int)Raw(step.Operand));
                    stack.Push(step.Op switch
                    {
                        15 => current == against,
                        18 => current < against,
                        _ => current > against
                    });
                    break;
                }
                case 3 or 4:
                {
                    if (stack.Count < 2)
                        return null;
                    var right = stack.Pop();
                    var left = stack.Pop();
                    stack.Push(step.Op == 3 ? left && right : left || right);
                    break;
                }
                case 5:
                    if (stack.Count < 1)
                        return null;
                    stack.Push(!stack.Pop());
                    break;
                default:
                    return null;
            }
        }
        if (stack.Count != 1)
            return null;
        var result = stack.Pop();
        _evaluated[hash] = result;
        return result;
    }
}

public static class SaveProgress
{
    public static SlotLists Of(SaveSlot slot, GameDataTable table)
    {
        var flags = new SaveFlags(slot, table);
        var lists = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var known = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var list in SaveLists.All)
        {
            var bytes = new byte[MapSync.ListBytes(list.Name) ?? (list.Bits + 7) / 8];
            var mask = new byte[bytes.Length];
            for (var bit = 0; bit < list.Bits && bit < list.Sources.Length && (bit >> 3) < bytes.Length; bit++)
            {
                if (list.Sources[bit] is not { } sources)
                    continue;
                var value = false;
                var answered = true;
                foreach (var source in sources)
                {
                    if (Bit(source, slot, flags, lists) is not { } one)
                    {
                        answered = false;
                        break;
                    }
                    value |= one;
                }
                if (!answered)
                    continue;
                mask[bit >> 3] |= (byte)(1 << (bit & 7));
                if (value)
                    bytes[bit >> 3] |= (byte)(1 << (bit & 7));
            }
            lists[list.Name] = bytes;
            known[list.Name] = mask;
        }
        return new SlotLists(lists, known);
    }

    static bool? Bit(SaveBitSource source, SaveSlot slot, SaveFlags flags, Dictionary<string, byte[]> lists) => source.Kind switch
    {
        SaveBitKind.Flag => flags.Flag((uint)source.Value),
        SaveBitKind.NotFlag => flags.Flag((uint)source.Value) is { } flag ? !flag : null,
        SaveBitKind.Key => slot.Key(source.Value),
        SaveBitKind.Bit => flags.Number((uint)source.Value) is { } number ? ((ulong)number >> source.Bit & 1) == 1 : null,
        SaveBitKind.List => source.List is { } name && lists.TryGetValue(name, out var bytes) ? bytes.Any(b => b != 0) : null,
        _ => null
    };

    public static ItemFlags Items(SaveSlot slot, GameDataTable table, IReadOnlyList<uint> bools, IReadOnlyList<ulong> keys)
    {
        var flags = new SaveFlags(slot, table);
        var named = new Dictionary<uint, bool>();
        foreach (var hash in bools)
            if (flags.Flag(hash) is { } value)
                named[hash] = value;
        var keyed = new Dictionary<ulong, bool>();
        foreach (var key in keys)
            keyed[key] = slot.Key(key);
        return new ItemFlags(named, keyed, slot.Saved);
    }

    public static IReadOnlyDictionary<string, string> Records(SaveSlot slot, GameDataTable table)
    {
        var flags = new SaveFlags(slot, table);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (hash, name, kind) in HallRecords.Entries)
        {
            if (kind is HallRecords.Kind.Bool or HallRecords.Kind.Plate)
            {
                if (flags.Flag(hash) is { } flag)
                    values[$"{name} ({KeptRecords.BoolList})"] = flag ? "true" : "false";
            }
            else if (flags.Number(hash) is { } number)
                values[$"{name} ({KeptRecords.NumberList})"] = number.ToString(CultureInfo.InvariantCulture);
        }
        var total = values.GetValueOrDefault($"{HallRecords.Total} ({KeptRecords.NumberList})");
        if (total is not null && long.TryParse(total, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0)
            values[$"{HallRecords.Total} ({KeptRecords.CountedList})"] = total;
        return values;
    }
}
