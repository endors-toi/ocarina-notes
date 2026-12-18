using System.Security.Cryptography;
using System.Text;

namespace OcarinaNotes;

public static class FigureFile
{
    public const int Size = 540;
    public const string Folder = "amiibo";
    const int IdAt = 0x54;
    static readonly byte[] Capability = { 0xF1, 0x10, 0xFF, 0xEE };

    public static string Name(int model) => $"ocarina-notes-{model}.bin";

    public static string Relative(int model) => $"{Folder}\\{Name(model)}";

    public static byte[] Uid(byte[] id)
    {
        var digest = SHA256.HashData(Encoding.ASCII.GetBytes("ocarina-notes-figure").Concat(id).ToArray());
        var uid = new byte[7];
        uid[0] = 0x04;
        for (var i = 0; i < 6; i++)
            uid[i + 1] = digest[i] == 0 ? (byte)0x5A : digest[i];
        return uid;
    }

    public static byte[] Image(byte[] id)
    {
        if (id.Length != 8 || id[7] != 0x02)
            throw new ArgumentException("A figure's id is 8 bytes ending in 02.", nameof(id));
        var uid = Uid(id);
        var tag = new byte[Size];
        tag[0] = uid[0];
        tag[1] = uid[1];
        tag[2] = uid[2];
        tag[3] = (byte)(0x88 ^ uid[0] ^ uid[1] ^ uid[2]);
        tag[4] = uid[3];
        tag[5] = uid[4];
        tag[6] = uid[5];
        tag[7] = uid[6];
        tag[8] = (byte)(uid[3] ^ uid[4] ^ uid[5] ^ uid[6]);
        Capability.CopyTo(tag, 0x0C);
        id.CopyTo(tag, IdAt);
        return tag;
    }
}
