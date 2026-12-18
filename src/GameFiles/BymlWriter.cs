using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public static class BymlWriter
{
    public static (ushort Version, bool BigEndian) Header(byte[] data) =>
        data.Length >= 4 && data[0] == 'B' && data[1] == 'Y'
            ? (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2)), true)
            : (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2)), false);

    public static byte[] Write(object? root, ushort version, bool bigEndian = false) => new Writer(bigEndian).Write(root, version);

    sealed class Writer
    {
        readonly bool _big;
        readonly List<byte> o = new(new byte[16]);

        public Writer(bool big) => _big = big;

        public byte[] Write(object? root, ushort version)
        {
            if (root is not (IReadOnlyList<object?> or IReadOnlyDictionary<string, object?>))
                throw new InvalidDataException("a BYML root must be a list or a map");
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            var strings = new SortedSet<string>(StringComparer.Ordinal);
            Collect(root, keys, strings);
            var keyList = keys.ToList();
            var stringList = strings.ToList();
            var keyIndex = keyList.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i, StringComparer.Ordinal);
            var stringIndex = stringList.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i, StringComparer.Ordinal);
            var keyAt = keyList.Count > 0 ? Table(keyList) : 0;
            var stringAt = stringList.Count > 0 ? Table(stringList) : 0;
            var written = new Dictionary<string, int>(StringComparer.Ordinal);
            var rootAt = Container(root!, keyIndex, stringIndex, written);
            o[0] = (byte)(_big ? 'B' : 'Y');
            o[1] = (byte)(_big ? 'Y' : 'B');
            if (_big)
            {
                o[2] = (byte)(version >> 8);
                o[3] = (byte)version;
            }
            else
            {
                o[2] = (byte)version;
                o[3] = (byte)(version >> 8);
            }
            Put32(4, (uint)keyAt);
            Put32(8, (uint)stringAt);
            Put32(12, (uint)rootAt);
            return o.ToArray();
        }

        static void Collect(object? node, SortedSet<string> keys, SortedSet<string> strings)
        {
            switch (node)
            {
                case string s:
                    strings.Add(s);
                    break;
                case IReadOnlyDictionary<string, object?> map:
                    foreach (var (k, v) in map)
                    {
                        keys.Add(k);
                        Collect(v, keys, strings);
                    }
                    break;
                case IReadOnlyList<object?> list:
                    foreach (var v in list)
                        Collect(v, keys, strings);
                    break;
                case bool or int or uint or float:
                    break;
                default:
                    throw new InvalidDataException($"a BYML value this writer does not write: {node?.GetType().Name ?? "null"}");
            }
        }

        void Align()
        {
            while (o.Count % 4 != 0)
                o.Add(0);
        }

        void U32(uint v)
        {
            o.AddRange(new byte[4]);
            Put32(o.Count - 4, v);
        }

        void Put32(int at, uint v)
        {
            for (var i = 0; i < 4; i++)
                o[at + i] = (byte)(v >> (8 * (_big ? 3 - i : i)));
        }

        void U24(int v)
        {
            if (_big)
            {
                o.Add((byte)(v >> 16));
                o.Add((byte)(v >> 8));
                o.Add((byte)v);
            }
            else
            {
                o.Add((byte)v);
                o.Add((byte)(v >> 8));
                o.Add((byte)(v >> 16));
            }
        }

        void Head(byte type, int count)
        {
            o.Add(type);
            U24(count);
        }

        int Table(List<string> items)
        {
            Align();
            var at = o.Count;
            Head(0xC2, items.Count);
            var offsets = o.Count;
            for (var i = 0; i <= items.Count; i++)
                U32(0);
            for (var i = 0; i < items.Count; i++)
            {
                Put32(offsets + 4 * i, (uint)(o.Count - at));
                o.AddRange(Encoding.UTF8.GetBytes(items[i]));
                o.Add(0);
            }
            Put32(offsets + 4 * items.Count, (uint)(o.Count - at));
            Align();
            return at;
        }

        static (byte Type, uint Raw) Scalar(object? v, Dictionary<string, int> strings) => v switch
        {
            string s => (0xA0, (uint)strings[s]),
            bool b => (0xD0, b ? 1u : 0u),
            int i => (0xD1, unchecked((uint)i)),
            float f => (0xD2, BitConverter.SingleToUInt32Bits(f)),
            uint u => (0xD3, u),
            _ => throw new InvalidDataException("not a scalar")
        };

        static string Identity(object? node) => node switch
        {
            IReadOnlyDictionary<string, object?> map => "{" + string.Join(",", map.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + Identity(p.Value))) + "}",
            IReadOnlyList<object?> list => "[" + string.Join(",", list.Select(Identity)) + "]",
            string s => "s" + s.Length + ":" + s,
            bool b => b ? "T" : "F",
            int i => "i" + i,
            uint u => "u" + u,
            float f => "f" + BitConverter.SingleToUInt32Bits(f),
            _ => "?"
        };

        int Container(object node, Dictionary<string, int> keys, Dictionary<string, int> strings, Dictionary<string, int> written)
        {
            Align();
            var at = o.Count;
            written[Identity(node)] = at;
            var pending = new List<(int Slot, object Child)>();
            if (node is IReadOnlyDictionary<string, object?> map)
            {
                var entries = map.OrderBy(p => keys[p.Key]).ToList();
                Head(0xC1, entries.Count);
                foreach (var (k, v) in entries)
                {
                    U24(keys[k]);
                    if (v is IReadOnlyList<object?> or IReadOnlyDictionary<string, object?>)
                    {
                        o.Add(v is IReadOnlyList<object?> ? (byte)0xC0 : (byte)0xC1);
                        pending.Add((o.Count, v!));
                        U32(0);
                    }
                    else
                    {
                        var (type, raw) = Scalar(v, strings);
                        o.Add(type);
                        U32(raw);
                    }
                }
            }
            else
            {
                var list = (IReadOnlyList<object?>)node;
                Head(0xC0, list.Count);
                foreach (var v in list)
                    o.Add(v is IReadOnlyList<object?> ? (byte)0xC0 : v is IReadOnlyDictionary<string, object?> ? (byte)0xC1 : Scalar(v, strings).Type);
                Align();
                foreach (var v in list)
                {
                    if (v is IReadOnlyList<object?> or IReadOnlyDictionary<string, object?>)
                    {
                        pending.Add((o.Count, v!));
                        U32(0);
                    }
                    else
                        U32(Scalar(v, strings).Raw);
                }
            }
            foreach (var (slot, child) in pending)
            {
                var id = Identity(child);
                var childAt = written.TryGetValue(id, out var known) ? known : Container(child, keys, strings, written);
                Put32(slot, (uint)childAt);
            }
            return at;
        }
    }
}
