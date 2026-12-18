using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public enum TextureKind
{
    Astc,
    Rg8,
    Bc1,
    Bc4,
    Bc7
}

public sealed record BntxTexture(string Name, uint Format, int Width, int Height, int BlockHeightLog2, byte[] Image)
{
    public TextureKind Kind => Bntx.KindOf(Format) ?? throw new InvalidDataException($"format 0x{Format:x4}");

    public (int Width, int Height, int Bytes) Element => Bntx.ElementOf(Format) ?? throw new InvalidDataException($"format 0x{Format:x4}");
}

public sealed record DecodedTexture(string Name, int Width, int Height, byte[] Rgba, int ErrorBlocks);

public sealed record BntxEntry(string Name, uint Format, int Width, int Height, int BlockHeightLog2, long Image, int Size)
{
    public BntxTexture With(byte[] image) => new(Name, Format, Width, Height, BlockHeightLog2, image);
}

public static class Bntx
{
    const int GobBytes = 512;
    const int GobWidth = 64;
    const int GobRows = 8;
    const uint Srgb = 0x06;
    const uint Unorm = 0x01;
    const uint Rg8 = 0x09;
    const uint Bc1 = 0x1a;
    const uint Bc4 = 0x1d;
    const uint Bc7 = 0x20;
    static readonly Dictionary<uint, (int, int)> AstcBlocks = new()
    {
        [0x2d] = (4, 4), [0x2e] = (5, 4), [0x2f] = (5, 5), [0x30] = (6, 5), [0x31] = (6, 6), [0x32] = (8, 5), [0x33] = (8, 6),
        [0x34] = (8, 8), [0x35] = (10, 5), [0x36] = (10, 6), [0x37] = (10, 8), [0x38] = (10, 10), [0x39] = (12, 10), [0x3a] = (12, 12)
    };

    public static TextureKind? KindOf(uint format) =>
        AstcBlocks.ContainsKey(format >> 8) && (format & 0xFF) is Srgb or Unorm ? TextureKind.Astc
        : format == (Rg8 << 8 | Unorm) ? TextureKind.Rg8
        : format >> 8 == Bc1 && (format & 0xFF) is Srgb or Unorm ? TextureKind.Bc1
        : format == (Bc4 << 8 | Unorm) ? TextureKind.Bc4
        : format >> 8 == Bc7 && (format & 0xFF) is Srgb or Unorm ? TextureKind.Bc7
        : null;

    public static bool IsSrgb(uint format) => (format & 0xFF) == Srgb;

    public static (int Width, int Height, int Bytes)? ElementOf(uint format) => KindOf(format) switch
    {
        TextureKind.Astc => (AstcBlocks[format >> 8].Item1, AstcBlocks[format >> 8].Item2, 16),
        TextureKind.Rg8 => (1, 1, 2),
        TextureKind.Bc1 => (4, 4, 8),
        TextureKind.Bc4 => (4, 4, 8),
        TextureKind.Bc7 => (4, 4, 16),
        _ => null
    };

    public static BntxTexture Read(byte[] data)
    {
        var infos = Infos(data);
        if (infos.Count != 1)
            throw new InvalidDataException($"{infos.Count} textures, not one");
        return Texture(data, infos[0]);
    }

    public static BntxTexture FirstMip(byte[] data)
    {
        var infos = Infos(data);
        if (infos.Count != 1)
            throw new InvalidDataException($"{infos.Count} textures, not one");
        var info = data.AsSpan(infos[0]);
        var format = BinaryPrimitives.ReadUInt32LittleEndian(info[0x1C..]);
        var width = BinaryPrimitives.ReadInt32LittleEndian(info[0x24..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(info[0x28..]);
        var log2 = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x34..]);
        var mipTable = (int)BinaryPrimitives.ReadUInt64LittleEndian(info[0x70..]);
        var name = NameOf(data, infos[0]);
        if (ElementOf(format) is not { } element)
            throw new InvalidDataException($"{name}: format 0x{format:x4} is not one the companion reads");
        if (width <= 0 || height <= 0 || log2 is < 0 or > 5)
            throw new InvalidDataException($"{name}: {width} × {height}, block height 2^{log2}");
        var size = SwizzledSize(width, height, element, log2);
        var image = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(mipTable));
        if (image < 0 || image + size > data.Length)
            throw new InvalidDataException($"{name}: the first mip runs past the file");
        return new BntxTexture(name, format, width, height, log2, data[(int)image..(int)(image + size)]);
    }

    public static BntxTexture Find(byte[] data, string name)
    {
        foreach (var at in Infos(data))
            if (NameOf(data, at) == name)
                return Texture(data, at);
        throw new InvalidDataException($"no texture named {name}");
    }

    public static IReadOnlyList<string> Names(byte[] data) => Infos(data).Select(at => NameOf(data, at)).ToList();

    internal static List<int> Infos(byte[] data)
    {
        if (data.Length < 0x30 || Encoding.ASCII.GetString(data, 0, 4) != "BNTX")
            throw new InvalidDataException("not a BNTX file");
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x24));
        var table = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(0x28));
        var infos = new List<int>(count);
        for (var i = 0; i < count; i++)
        {
            var at = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(table + i * 8));
            if (Encoding.ASCII.GetString(data, at, 4) != "BRTI")
                throw new InvalidDataException("no texture info");
            infos.Add(at);
        }
        return infos;
    }

    internal static string NameOf(byte[] data, int at)
    {
        var nameAt = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at + 0x60));
        return Encoding.UTF8.GetString(data, nameAt + 2, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(nameAt)));
    }

    static BntxTexture Texture(byte[] data, int at)
    {
        var entry = Entry(data, at);
        if (entry.Image < 0 || entry.Image + entry.Size > data.Length)
            throw new InvalidDataException($"{entry.Name}: the image runs past the file");
        return entry.With(data[(int)entry.Image..(int)(entry.Image + entry.Size)]);
    }

    internal static BntxEntry Entry(byte[] data, int at)
    {
        var info = data.AsSpan(at);
        var mips = BinaryPrimitives.ReadUInt16LittleEndian(info[0x16..]);
        var format = BinaryPrimitives.ReadUInt32LittleEndian(info[0x1C..]);
        var width = BinaryPrimitives.ReadInt32LittleEndian(info[0x24..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(info[0x28..]);
        var log2 = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x34..]);
        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x50..]);
        var mipTable = (int)BinaryPrimitives.ReadUInt64LittleEndian(info[0x70..]);
        var name = NameOf(data, at);
        if (mips != 1)
            throw new InvalidDataException($"{name}: {mips} mips, not one");
        if (ElementOf(format) is not { } element)
            throw new InvalidDataException($"{name}: format 0x{format:x4} is not one the maps use");
        if (width <= 0 || height <= 0 || log2 is < 0 or > 5)
            throw new InvalidDataException($"{name}: {width} × {height}, block height 2^{log2}");
        var expected = SwizzledSize(width, height, element, log2);
        if (expected != size)
            throw new InvalidDataException($"{name}: the image holds {size} bytes, the block-linear layout {expected}");
        var image = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(mipTable));
        return new BntxEntry(name, format, width, height, log2, image, size);
    }

    static long SwizzledSize(int width, int height, (int Width, int Height, int Bytes) element, int log2)
    {
        var (wb, hb) = Elements(width, height, element);
        var gobHeight = 1 << log2;
        var gobsPerRow = (wb * element.Bytes + GobWidth - 1) / GobWidth;
        var rows = (hb + GobRows * gobHeight - 1) / (GobRows * gobHeight);
        return (long)gobsPerRow * GobBytes * gobHeight * rows;
    }

    static (int, int) Elements(int width, int height, (int Width, int Height, int Bytes) element) =>
        ((width + element.Width - 1) / element.Width, (height + element.Height - 1) / element.Height);

    public static byte[] Deswizzle(BntxTexture texture)
    {
        var element = texture.Element;
        var bpp = element.Bytes;
        var (wb, hb) = Elements(texture.Width, texture.Height, element);
        var gobHeight = 1 << texture.BlockHeightLog2;
        var gobsPerRow = (wb * bpp + GobWidth - 1) / GobWidth;
        var source = texture.Image;
        var linear = new byte[wb * hb * bpp];
        for (var y = 0; y < hb; y++)
        {
            var rowBase = y / (GobRows * gobHeight) * GobBytes * gobHeight * gobsPerRow
                + y % (GobRows * gobHeight) / GobRows * GobBytes
                + y % GobRows / 4 * 128
                + y % 4 / 2 * 32
                + y % 2 * 16;
            var target = y * wb * bpp;
            for (var x = 0; x < wb; x++)
            {
                var xb = x * bpp;
                var offset = rowBase + xb / GobWidth * GobBytes * gobHeight + xb % 64 / 32 * 256 + xb % 32 / 16 * 64 + xb % 16;
                Buffer.BlockCopy(source, offset, linear, target + xb, bpp);
            }
        }
        return linear;
    }

    public static byte[] Mask(BntxTexture texture) => texture.Kind == TextureKind.Rg8
        ? Deswizzle(texture)
        : throw new InvalidDataException($"{texture.Name} is not a room mask");

    public static byte[] DecodeMask(BntxTexture texture)
    {
        if (texture.Kind != TextureKind.Bc4)
            throw new InvalidDataException($"{texture.Name} is not BC4");
        var linear = Deswizzle(texture);
        var (wb, hb) = Elements(texture.Width, texture.Height, texture.Element);
        var width = texture.Width;
        var height = texture.Height;
        var mask = new byte[width * height];
        Span<int> palette = stackalloc int[8];
        for (var by = 0; by < hb; by++)
            for (var bx = 0; bx < wb; bx++)
            {
                var block = linear.AsSpan((by * wb + bx) * 8, 8);
                int r0 = block[0], r1 = block[1];
                palette[0] = r0;
                palette[1] = r1;
                if (r0 > r1)
                    for (var i = 2; i < 8; i++)
                        palette[i] = ((8 - i) * r0 + (i - 1) * r1) / 7;
                else
                {
                    for (var i = 2; i < 6; i++)
                        palette[i] = ((6 - i) * r0 + (i - 1) * r1) / 5;
                    palette[6] = 0;
                    palette[7] = 255;
                }
                ulong bits = 0;
                for (var i = 0; i < 6; i++)
                    bits |= (ulong)block[2 + i] << (8 * i);
                for (var i = 0; i < 16; i++)
                {
                    var x = bx * 4 + i % 4;
                    var y = by * 4 + i / 4;
                    if (x < width && y < height)
                        mask[y * width + x] = (byte)palette[(int)(bits >> (3 * i) & 7)];
                }
            }
        return mask;
    }

    public static byte[] DecodeBc1(BntxTexture texture)
    {
        if (texture.Kind != TextureKind.Bc1)
            throw new InvalidDataException($"{texture.Name} is not BC1");
        var blocks = Deswizzle(texture);
        var (wb, hb) = Elements(texture.Width, texture.Height, texture.Element);
        var rgba = new byte[texture.Width * texture.Height * 4];
        Span<byte> colours = stackalloc byte[16];
        for (var by = 0; by < hb; by++)
            for (var bx = 0; bx < wb; bx++)
            {
                var at = (by * wb + bx) * 8;
                var c0 = BinaryPrimitives.ReadUInt16LittleEndian(blocks.AsSpan(at));
                var c1 = BinaryPrimitives.ReadUInt16LittleEndian(blocks.AsSpan(at + 2));
                var bits = BinaryPrimitives.ReadUInt32LittleEndian(blocks.AsSpan(at + 4));
                Expand(c0, colours[..4]);
                Expand(c1, colours[4..8]);
                for (var k = 0; k < 3; k++)
                {
                    int a = colours[k], b = colours[4 + k];
                    colours[8 + k] = (byte)(c0 > c1 ? (2 * a + b) / 3 : (a + b) / 2);
                    colours[12 + k] = (byte)(c0 > c1 ? (a + 2 * b) / 3 : 0);
                }
                colours[11] = 255;
                colours[15] = (byte)(c0 > c1 ? 255 : 0);
                for (var py = 0; py < 4; py++)
                    for (var px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px, y = by * 4 + py;
                        if (x >= texture.Width || y >= texture.Height)
                            continue;
                        var index = (int)(bits >> (2 * (py * 4 + px))) & 3;
                        colours.Slice(index * 4, 4).CopyTo(rgba.AsSpan((y * texture.Width + x) * 4));
                    }
            }
        return rgba;
    }

    static void Expand(ushort colour, Span<byte> into)
    {
        into[0] = (byte)((colour >> 11 & 31) * 255 / 31);
        into[1] = (byte)((colour >> 5 & 63) * 255 / 63);
        into[2] = (byte)((colour & 31) * 255 / 31);
        into[3] = 255;
    }

    public static DecodedTexture Decode(BntxTexture texture)
    {
        if (texture.Kind != TextureKind.Astc)
            throw new InvalidDataException($"{texture.Name} is not ASTC");
        var linear = Deswizzle(texture);
        var (bw, bh, _) = texture.Element;
        var rgba = Astc.Decode(linear, texture.Width, texture.Height, bw, bh, out var errors);
        return new DecodedTexture(texture.Name, texture.Width, texture.Height, rgba, errors);
    }
}
