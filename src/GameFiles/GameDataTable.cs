using System.Diagnostics;

namespace OcarinaNotes;

public enum GameDataKind : byte
{
    Unknown,
    Bool,
    Bool64bitKey,
    BoolArray,
    BoolExp,
    Int,
    IntArray,
    Int64,
    Int64Array,
    UInt,
    UIntArray,
    UInt64,
    UInt64Array,
    Float,
    FloatArray,
    Vector3,
    Enum,
    EnumArray,
    Struct,
    String16,
    String32,
    String64,
    String64Array,
    WString16,
    WString16Array,
    Binary,
    BinaryArray
}

public readonly record struct BoolExpStep(byte Op, uint Operand);

public sealed class GameDataTable
{
    const string TablePath = "GameData/GameDataList.Product.110.byml.zs";

    readonly Dictionary<uint, GameDataKind> _kinds;
    readonly Dictionary<uint, uint> _defaults;
    readonly Dictionary<uint, BoolExpStep[]> _programs;
    readonly Dictionary<uint, uint[]> _enums;

    GameDataTable(Dictionary<uint, GameDataKind> kinds, Dictionary<uint, uint> defaults, Dictionary<uint, BoolExpStep[]> programs, Dictionary<uint, uint[]> enums)
    {
        _kinds = kinds;
        _defaults = defaults;
        _programs = programs;
        _enums = enums;
    }

    public int Count => _kinds.Count;

    public GameDataKind Kind(uint hash) => _kinds.GetValueOrDefault(hash);

    public uint Default(uint hash) => _defaults.GetValueOrDefault(hash);

    public BoolExpStep[]? Program(uint hash) => _programs.GetValueOrDefault(hash);

    public int? EnumIndex(uint hash, uint value)
    {
        if (!_enums.TryGetValue(hash, out var values))
            return null;
        var index = Array.IndexOf(values, value);
        return index < 0 ? null : index;
    }

    public static GameDataTable Read(string folder)
    {
        byte[] plain;
        using (var decompressor = Zs.Reader(folder, Zs.Common))
            plain = decompressor.Unwrap(File.ReadAllBytes(Path.Combine(folder, "romfs", TablePath))).ToArray();
        var root = Byml.Map(Byml.Read(plain));
        var data = Byml.Map(root?.GetValueOrDefault("Data")) ?? throw new InvalidDataException("the GameData table has no Data");
        var kinds = new Dictionary<uint, GameDataKind>();
        var defaults = new Dictionary<uint, uint>();
        var programs = new Dictionary<uint, BoolExpStep[]>();
        var enums = new Dictionary<uint, uint[]>();
        foreach (var (name, list) in data)
        {
            if (!Enum.TryParse<GameDataKind>(name, false, out var kind))
                continue;
            foreach (var item in Byml.List(list) ?? Array.Empty<object?>())
            {
                if (Byml.Map(item) is not { } entry || Unsigned(entry.GetValueOrDefault("Hash")) is not { } wide)
                    continue;
                if (kind == GameDataKind.Bool64bitKey)
                    continue;
                var hash = unchecked((uint)wide);
                kinds[hash] = kind;
                switch (kind)
                {
                    case GameDataKind.Bool or GameDataKind.Int or GameDataKind.UInt or GameDataKind.Enum or GameDataKind.Float:
                        if (Inline(entry.GetValueOrDefault("DefaultValue")) is { } initial && initial != 0)
                            defaults[hash] = initial;
                        break;
                    case GameDataKind.BoolExp:
                        programs[hash] = Steps(entry.GetValueOrDefault("Values"));
                        break;
                }
                if (kind == GameDataKind.Enum && Byml.List(entry.GetValueOrDefault("Values")) is { } values)
                    enums[hash] = values.Select(v => Unsigned(v) is { } u ? unchecked((uint)u) : 0u).ToArray();
            }
        }
        return new GameDataTable(kinds, defaults, programs, enums);
    }

    static BoolExpStep[] Steps(object? node)
    {
        var steps = new List<BoolExpStep>();
        foreach (var item in Byml.List(node) ?? Array.Empty<object?>())
        {
            if (Byml.List(item) is not { Count: > 0 } pair || Unsigned(pair[0]) is not { } op)
                continue;
            var operand = pair.Count > 1 && Inline(pair[1]) is { } value ? value : 0u;
            steps.Add(new BoolExpStep((byte)op, operand));
        }
        return steps.ToArray();
    }

    static uint? Inline(object? value) => value switch
    {
        bool b => b ? 1u : 0u,
        int i => unchecked((uint)i),
        uint u => u,
        float f => BitConverter.SingleToUInt32Bits(f),
        long l => unchecked((uint)l),
        ulong ul => unchecked((uint)ul),
        _ => null
    };

    static ulong? Unsigned(object? value) => value switch
    {
        uint u => u,
        int i => unchecked((uint)i),
        ulong ul => ul,
        long l => unchecked((ulong)l),
        _ => null
    };
}

public sealed class GameData
{
    readonly Logger _log;
    readonly InstallLoad<GameDataTable> _table;

    public event Action? Ready
    {
        add => _table.Ready += value;
        remove => _table.Ready -= value;
    }

    public GameData(Logger log, string folder)
    {
        _log = log;
        _table = new(folder, Load, e => _log.Write($"Save: using the GameData table failed: {e.GetType().Name}: {e.Message}"));
    }

    public GameDataTable? Current => _table.Current;

    public Task<GameDataTable?> Loading => _table.Loading;

    public void SetFolder(string folder) => _table.SetFolder(folder);

    GameDataTable? Load(string folder)
    {
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(Path.Combine(folder, "romfs")))
            {
                _log.Write($"Save: no romfs in {folder}; the saves are read without the game's table");
                return null;
            }
            var watch = Stopwatch.StartNew();
            var table = GameDataTable.Read(folder);
            _log.Write($"Save: the GameData table read in {watch.ElapsedMilliseconds} ms ({table.Count} entries)");
            return table;
        }
        catch (Exception e)
        {
            _log.Write($"Save: the GameData table could not be read: {e.GetType().Name}: {e.Message}");
            return null;
        }
        finally
        {
            MemoryTrim.Soon();
        }
    }
}
