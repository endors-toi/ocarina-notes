using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public sealed class Bfres
{
    public Bfres(byte[] data)
    {
        if (data.Length < 0x40 || Encoding.ASCII.GetString(data, 0, 4) != "FRES")
            throw new InvalidDataException("not a BFRES file");
        Data = data;
        var relocation = (int)U32(0x18);
        Expect(relocation, "_RLT");
        if (U32(relocation + 8) < 2)
            throw new InvalidDataException("the relocation table names no buffer section");
        Pool = (int)U32(relocation + 0x10 + 24 + 8);
    }

    public byte[] Data { get; }
    public int Pool { get; }

    public int Ptr(long at)
    {
        var value = BinaryPrimitives.ReadUInt64LittleEndian(Data.AsSpan((int)at));
        if (value > (ulong)Data.Length)
            throw new InvalidDataException($"a pointer at 0x{at:x} leaves the file");
        return (int)value;
    }

    public uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan((int)at));
    public int I32(long at) => BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan((int)at));
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan((int)at));
    public short I16(long at) => BinaryPrimitives.ReadInt16LittleEndian(Data.AsSpan((int)at));
    public byte U8(long at) => Data[(int)at];
    public float F32(long at) => BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan((int)at));
    public float Half(long at) => (float)BinaryPrimitives.ReadHalfLittleEndian(Data.AsSpan((int)at));

    public string Name(int at)
    {
        if (at <= 0 || at + 2 > Data.Length)
            return "";
        var length = U16(at);
        return at + 2 + length > Data.Length ? "" : Encoding.UTF8.GetString(Data, at + 2, length);
    }

    public string NameAt(long pointer) => Name(Ptr(pointer));

    public IReadOnlyList<string> Dict(int at)
    {
        if (at <= 0)
            return Array.Empty<string>();
        var count = (int)U32(at + 4);
        var names = new string[count];
        for (var i = 0; i < count; i++)
            names[i] = NameAt(at + 8 + 16 * (i + 1) + 8);
        return names;
    }

    public void Expect(long at, string magic)
    {
        if (at <= 0 || at + 4 > Data.Length || Encoding.ASCII.GetString(Data, (int)at, 4) != magic)
            throw new InvalidDataException($"no {magic} where the file points");
    }
}
