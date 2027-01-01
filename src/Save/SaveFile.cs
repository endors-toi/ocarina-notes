using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace OcarinaNotes;

public sealed class SaveFile
{
    public const int Limit = 4 * 1024 * 1024;
    const uint Magic = 0x01020304;
    const uint KeySection = 0xA3DB7114;

    readonly Dictionary<uint, uint> _entries;
    readonly HashSet<ulong> _keys;

    SaveFile(string path, byte[] bytes, GameDataTable? table, Dictionary<uint, uint> entries, HashSet<ulong> keys)
    {
        Path = path;
        Bytes = bytes;
        Table = table;
        _entries = entries;
        _keys = keys;
    }

    public string Path { get; }

    public byte[] Bytes { get; }

    public GameDataTable? Table { get; }

    public IReadOnlyCollection<uint> Hashes => _entries.Keys;

    public IReadOnlySet<ulong> Keys => _keys;

    public static byte[] Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > Limit)
            throw new InvalidDataException($"{Shown(path)} is larger than a save");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public static SaveFile Read(string path, GameDataTable? table) => Parse(path, Load(path), table);

    public static SaveFile Parse(string path, byte[] bytes, GameDataTable? table)
    {
        if (bytes.Length < 0x20 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic)
            throw new InvalidDataException($"{Shown(path)} is not a save the companion reads");
        var data = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8));
        if (data < 0x20 || data > bytes.Length)
            throw new InvalidDataException($"{Shown(path)}'s data offset lies outside the file");
        var entries = new Dictionary<uint, uint>();
        var keys = new HashSet<ulong>();
        for (var o = 0x20; o + 8 <= data; o += 8)
        {
            var hash = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(o));
            if (hash == 0)
                continue;
            var value = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(o + 4));
            if (hash == KeySection && table?.Kind(hash) is null or GameDataKind.Unknown)
            {
                if (value < data || value > bytes.Length)
                    throw new InvalidDataException($"{Shown(path)}'s keyed flags lie outside the file");
                for (var k = (int)value; k + 8 <= bytes.Length; k += 8)
                {
                    var key = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(k));
                    if (key != 0)
                        keys.Add(key);
                }
                continue;
            }
            entries.TryAdd(hash, value);
        }
        return new SaveFile(path, bytes, table, entries, keys);
    }

    public string Sha256() => Convert.ToHexString(SHA256.HashData(Bytes)).ToLowerInvariant();

    public bool Has(uint hash) => _entries.ContainsKey(hash);

    public int? ValueAt(uint hash)
    {
        var data = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(8));
        int? at = null;
        for (var o = 0x20; o + 8 <= data; o += 8)
            if (BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(o)) == hash)
            {
                if (at is not null)
                    return null;
                at = o + 4;
            }
        return at;
    }

    public GameDataKind Kind(uint hash) => Table?.Kind(hash) ?? GameDataKind.Unknown;

    public uint? Raw(uint hash) => _entries.TryGetValue(hash, out var value) ? value : null;

    public bool Key(ulong key) => _keys.Contains(key);

    public bool? Bool(uint hash) => Raw(hash) is { } value ? value != 0 : null;

    public int? Int(uint hash) => Raw(hash) is { } value ? unchecked((int)value) : null;

    public uint? UInt(uint hash) => Raw(hash);

    public float? Float(uint hash) => Raw(hash) is { } value ? BitConverter.UInt32BitsToSingle(value) : null;

    public long? Int64(uint hash) => Wide(hash, 8) is { } at ? BinaryPrimitives.ReadInt64LittleEndian(Bytes.AsSpan(at)) : null;

    public ulong? UInt64(uint hash) => Wide(hash, 8) is { } at ? BinaryPrimitives.ReadUInt64LittleEndian(Bytes.AsSpan(at)) : null;

    public byte[]? Binary(uint hash) =>
        Counted(hash, 1) is { } at ? Bytes.AsSpan(at.Start, at.Count).ToArray() : null;

    public int[]? IntArray(uint hash) =>
        Counted(hash, 4) is { } at ? Enumerable.Range(0, at.Count).Select(i => BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(at.Start + i * 4))).ToArray() : null;

    public long[]? Int64Array(uint hash) =>
        Counted(hash, 8) is { } at ? Enumerable.Range(0, at.Count).Select(i => BinaryPrimitives.ReadInt64LittleEndian(Bytes.AsSpan(at.Start + i * 8))).ToArray() : null;

    public string? Text(uint hash, int chars, bool wide = false)
    {
        var size = wide ? chars * 2 : chars;
        return Wide(hash, size) is { } at ? Decode(at, size, wide) : null;
    }

    public string[]? Texts(uint hash, int chars, bool wide = false)
    {
        var size = wide ? chars * 2 : chars;
        if (Counted(hash, size) is not { } at)
            return null;
        return Enumerable.Range(0, at.Count).Select(i => Decode(at.Start + i * size, size, wide)).ToArray();
    }

    public object? Value(uint hash)
    {
        if (!Has(hash))
            return null;
        return Kind(hash) switch
        {
            GameDataKind.Bool => Bool(hash),
            GameDataKind.Int => Int(hash),
            GameDataKind.UInt or GameDataKind.Enum => UInt(hash),
            GameDataKind.Float => Float(hash),
            GameDataKind.Int64 => Int64(hash),
            GameDataKind.UInt64 => UInt64(hash),
            GameDataKind.Binary => Binary(hash),
            GameDataKind.IntArray or GameDataKind.UIntArray or GameDataKind.EnumArray or GameDataKind.BoolArray => IntArray(hash),
            GameDataKind.Int64Array or GameDataKind.UInt64Array => Int64Array(hash),
            GameDataKind.String16 => Text(hash, 16),
            GameDataKind.String32 => Text(hash, 32),
            GameDataKind.String64 => Text(hash, 64),
            GameDataKind.WString16 => Text(hash, 16, true),
            GameDataKind.String64Array => Texts(hash, 64),
            GameDataKind.WString16Array => Texts(hash, 16, true),
            _ => Raw(hash)
        };
    }

    int? Wide(uint hash, int size) =>
        Raw(hash) is { } offset && (long)offset + size <= Bytes.Length && offset >= 0x20 ? (int)offset : null;

    (int Start, int Count)? Counted(uint hash, int size)
    {
        if (Wide(hash, 4) is not { } at)
            return null;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(at));
        if ((long)at + 4 + (long)count * size > Bytes.Length)
            return null;
        return (at + 4, (int)count);
    }

    string Decode(int at, int size, bool wide)
    {
        var raw = Bytes.AsSpan(at, size);
        var text = wide ? Encoding.Unicode.GetString(raw) : Encoding.UTF8.GetString(raw);
        var end = text.IndexOf('\0');
        return end < 0 ? text : text[..end];
    }

    static string Shown(string path) => System.IO.Path.Combine(System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? ""), System.IO.Path.GetFileName(path));
}
