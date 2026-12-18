using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public sealed record SarcFile(string Name, byte[] Data);

public static class Sarc
{
    const uint Key = 0x65;

    public static List<SarcFile> Read(byte[] data)
    {
        var files = new List<SarcFile>();
        Walk(data, true, (name, bytes) => files.Add(new(name, bytes)));
        return files;
    }

    public static Dictionary<string, byte[]> Map(byte[] data)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Walk(data, false, (name, bytes) => files[name] = bytes);
        return files;
    }

    static void Walk(byte[] data, bool named, Action<string, byte[]> take)
    {
        if (data.Length < 0x14 || Encoding.ASCII.GetString(data, 0, 4) != "SARC")
            throw new InvalidDataException("not a SARC");
        var header = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        var start = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0xC));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(header + 6));
        var nodes = header + 0xC;
        var names = nodes + count * 16 + 8;
        for (var i = 0; i < count; i++)
        {
            var node = data.AsSpan(nodes + i * 16, 16);
            var attr = BinaryPrimitives.ReadUInt32LittleEndian(node[4..]);
            var from = (int)BinaryPrimitives.ReadUInt32LittleEndian(node[8..]);
            var to = (int)BinaryPrimitives.ReadUInt32LittleEndian(node[12..]);
            if (named && attr >> 24 == 0)
                throw new InvalidDataException("a SARC node carries no name");
            var nameAt = names + (int)(attr & 0xFFFF) * 4;
            var nameEnd = Array.IndexOf(data, (byte)0, nameAt);
            take(Encoding.UTF8.GetString(data, nameAt, nameEnd - nameAt), data[(start + from)..(start + to)]);
        }
    }

    public static uint Hash(string name)
    {
        var h = 0u;
        foreach (var c in Encoding.UTF8.GetBytes(name))
            h = unchecked(h * Key + (uint)(sbyte)c);
        return h;
    }

    public static byte[] Write(IReadOnlyList<SarcFile> files, int align = 0x10)
    {
        var nodes = files.Select((f, i) => (Hash: Hash(f.Name), Index: i, File: f)).OrderBy(n => n.Hash).ThenBy(n => n.Index).ToList();
        var names = new List<byte>();
        var offsets = new List<int>();
        foreach (var n in nodes)
        {
            offsets.Add(names.Count / 4);
            names.AddRange(Encoding.UTF8.GetBytes(n.File.Name));
            names.Add(0);
            while (names.Count % 4 != 0)
                names.Add(0);
        }
        var head = 0x14 + 0xC + 16 * nodes.Count + 8 + names.Count;
        var dataAt = (head + align - 1) & ~(align - 1);
        var data = new List<byte>();
        var table = new byte[16 * nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            while ((dataAt + data.Count) % align != 0)
                data.Add(0);
            var from = data.Count;
            data.AddRange(nodes[i].File.Data);
            var row = table.AsSpan(16 * i);
            BinaryPrimitives.WriteUInt32LittleEndian(row, nodes[i].Hash);
            BinaryPrimitives.WriteUInt32LittleEndian(row[4..], 0x01000000u | (uint)offsets[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(row[8..], (uint)from);
            BinaryPrimitives.WriteUInt32LittleEndian(row[12..], (uint)data.Count);
        }
        var o = new byte[dataAt + data.Count];
        var s = o.AsSpan();
        Encoding.ASCII.GetBytes("SARC").CopyTo(s);
        BinaryPrimitives.WriteUInt16LittleEndian(s[4..], 0x14);
        BinaryPrimitives.WriteUInt16LittleEndian(s[6..], 0xFEFF);
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], (uint)o.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], (uint)dataAt);
        BinaryPrimitives.WriteUInt16LittleEndian(s[16..], 0x100);
        Encoding.ASCII.GetBytes("SFAT").CopyTo(s[0x14..]);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x18..], 0xC);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x1A..], (ushort)nodes.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x1C..], Key);
        table.CopyTo(s[0x20..]);
        var sfnt = 0x20 + table.Length;
        Encoding.ASCII.GetBytes("SFNT").CopyTo(s[sfnt..]);
        BinaryPrimitives.WriteUInt16LittleEndian(s[(sfnt + 4)..], 8);
        names.ToArray().CopyTo(s[(sfnt + 8)..]);
        data.ToArray().CopyTo(s[dataAt..]);
        return o;
    }
}
