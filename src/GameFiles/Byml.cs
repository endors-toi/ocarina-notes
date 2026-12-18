using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public static class Byml
{
    public static object? Read(byte[] data)
    {
        if (data.Length < 16)
            throw new InvalidDataException("not a BYML");
        var magic = Encoding.ASCII.GetString(data, 0, 2);
        var big = magic switch
        {
            "BY" => true,
            "YB" => false,
            _ => throw new InvalidDataException("not a BYML")
        };
        var reader = new Reader(data, big);
        var keys = reader.U32(4);
        var strings = reader.U32(8);
        var root = reader.U32(12);
        reader.Keys = keys == 0 ? Array.Empty<string>() : reader.Table((int)keys);
        reader.Strings = strings == 0 ? Array.Empty<string>() : reader.Table((int)strings);
        return root == 0 ? null : reader.Node(data[root], (int)root);
    }

    public static IReadOnlyDictionary<string, object?>? Map(object? node) => node as IReadOnlyDictionary<string, object?>;

    public static IReadOnlyList<object?>? List(object? node) => node as IReadOnlyList<object?>;

    public static double? Number(object? node) => node switch
    {
        float f => f,
        double d => d,
        int i => i,
        uint u => u,
        long l => l,
        ulong ul => ul,
        _ => null
    };

    sealed class Reader
    {
        readonly byte[] _data;
        readonly bool _big;

        public Reader(byte[] data, bool big)
        {
            _data = data;
            _big = big;
        }

        public string[] Keys { get; set; } = Array.Empty<string>();
        public string[] Strings { get; set; } = Array.Empty<string>();

        public uint U32(int at) => _big
            ? BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(at))
            : BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(at));

        int U24(int at) => _big
            ? _data[at] << 16 | _data[at + 1] << 8 | _data[at + 2]
            : _data[at + 2] << 16 | _data[at + 1] << 8 | _data[at];

        ulong U64(int at) => _big
            ? BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(at))
            : BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(at));

        public string[] Table(int at)
        {
            var count = U24(at + 1);
            var table = new string[count];
            for (var i = 0; i < count; i++)
            {
                var from = at + (int)U32(at + 4 + i * 4);
                var end = Array.IndexOf(_data, (byte)0, from);
                table[i] = Encoding.UTF8.GetString(_data, from, end - from);
            }
            return table;
        }

        public object? Node(byte type, int at)
        {
            var count = U24(at + 1);
            switch (type)
            {
                case 0xC0:
                {
                    var values = at + 4 + ((count + 3) & ~3);
                    var list = new List<object?>(count);
                    for (var i = 0; i < count; i++)
                        list.Add(Value(_data[at + 4 + i], values + i * 4));
                    return list;
                }
                case 0xC1:
                {
                    var map = new Dictionary<string, object?>(count, StringComparer.Ordinal);
                    for (var i = 0; i < count; i++)
                    {
                        var entry = at + 4 + i * 8;
                        map[Keys[U24(entry)]] = Value(_data[entry + 3], entry + 4);
                    }
                    return map;
                }
                default:
                    return null;
            }
        }

        object? Value(byte type, int at)
        {
            var raw = U32(at);
            return type switch
            {
                0xA0 => Strings[raw],
                0xA1 => _data.AsSpan((int)raw + 4, (int)U32((int)raw)).ToArray(),
                0xC0 or 0xC1 => Node(type, (int)raw),
                0xD0 => raw != 0,
                0xD1 => unchecked((int)raw),
                0xD2 => BitConverter.UInt32BitsToSingle(raw),
                0xD3 => raw,
                0xD4 => unchecked((long)U64((int)raw)),
                0xD5 => U64((int)raw),
                0xD6 => BitConverter.UInt64BitsToDouble(U64((int)raw)),
                _ => null
            };
        }
    }
}
