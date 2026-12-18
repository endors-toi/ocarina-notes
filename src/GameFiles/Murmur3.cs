using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace OcarinaNotes;

public static class Murmur3
{
    public static uint Hash(string text)
    {
        const uint c1 = 0xCC9E2D51;
        const uint c2 = 0x1B873593;
        var data = Encoding.UTF8.GetBytes(text);
        uint h = 0;
        var blocks = data.Length / 4;
        for (var i = 0; i < blocks; i++)
        {
            var k = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4));
            k = BitOperations.RotateLeft(k * c1, 15) * c2;
            h ^= k;
            h = BitOperations.RotateLeft(h, 13) * 5 + 0xE6546B64;
        }
        uint tail = 0;
        for (var i = data.Length - 1; i >= blocks * 4; i--)
            tail = (tail << 8) | data[i];
        if (data.Length % 4 != 0)
            h ^= BitOperations.RotateLeft(tail * c1, 15) * c2;
        h ^= (uint)data.Length;
        h ^= h >> 16;
        h *= 0x85EBCA6B;
        h ^= h >> 13;
        h *= 0xC2B2AE35;
        h ^= h >> 16;
        return h;
    }
}
