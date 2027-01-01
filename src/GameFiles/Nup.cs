using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public static class Nup
{
    public const int DirSize = 24;
    public const int FileSize = 80;
    public const int CodecOffset = 64;
    public const string CutShort = "The .nup is cut short: copy it again.";
    const uint FileMagic = 0x0150554E;
    const uint TableMagic = 0x01434F54;
    const uint NsoMagic = 0x304F534E;
    const ulong UpdateTitle = 0x0400486024DEC800;
    const int SizeOffset = 0x40;
    const int TableOffset = 0x80;
    const int TitlesOffset = 0xB0;
    const int TitleSize = 0x40;
    const int ModuleOffset = 0x40;
    const int ModuleSize = 32;
    const int MaxNodes = 1 << 24;

    public sealed record Index(uint Dirs, uint Files, long DirsAt, long FilesAt, long ChildrenAt, long NamesAt, uint Exefs, uint Romfs);

    public static byte[]? GameModule(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReadIndex(handle, out _) is { } index ? ModuleOf(handle, index) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public static Index? ReadIndex(SafeFileHandle handle, out string? problem)
    {
        var length = RandomAccess.GetLength(handle);
        problem = "This isn't a .nup of the game.";
        if (length < TitlesOffset)
            return null;
        var head = At(handle, 0, TitlesOffset);
        if (U32(head, 0) != FileMagic || U32(head, TableOffset) != TableMagic)
            return null;
        if (U64(head, SizeOffset) != (ulong)length)
        {
            problem = CutShort;
            return null;
        }
        var titles = U32(head, TableOffset + 4);
        var dirs = U64(head, TableOffset + 8);
        var files = U64(head, TableOffset + 16);
        var names = TableOffset + (long)U64(head, TableOffset + 24);
        if (titles > 64 || dirs > MaxNodes || files > MaxNodes || names < 0 || names > length)
            return null;
        var dirsAt = TitlesOffset + (long)titles * TitleSize;
        var filesAt = dirsAt + (long)dirs * DirSize;
        for (var t = 0; t < titles; t++)
        {
            var title = At(handle, TitlesOffset + t * TitleSize, TitleSize);
            if (U64(title, 0) != UpdateTitle || U32(title, 12) >= dirs || U32(title, 16) >= dirs)
                continue;
            problem = null;
            return new Index((uint)dirs, (uint)files, dirsAt, filesAt, filesAt + (long)files * FileSize, names, U32(title, 12), U32(title, 16));
        }
        problem = "This .nup holds the game without its update, which Ocarina Notes needs.";
        return null;
    }

    public static byte[]? ModuleOf(SafeFileHandle handle, Index index)
    {
        var dir = At(handle, index.DirsAt + (long)index.Exefs * DirSize, DirSize);
        var first = U32(dir, 8);
        var count = U32(dir, 12);
        if (count > 256)
            return null;
        var children = At(handle, index.ChildrenAt + (long)first * 4, (int)count * 4);
        for (var c = 0; c < count; c++)
        {
            var child = U32(children, c * 4);
            if (child < index.Dirs || child - index.Dirs >= index.Files)
                continue;
            var file = At(handle, index.FilesAt + (long)(child - index.Dirs) * FileSize, FileSize);
            if (U32(file, 4) != 4 || Encoding.ASCII.GetString(At(handle, index.NamesAt + U32(file, 0), 4)) != "main")
                continue;
            return file[CodecOffset] != 0
                ? Packed(At(handle, (long)U64(file, 16), checked((int)U64(file, 24))))
                : FromHead(At(handle, (long)U64(file, 16), ModuleOffset + ModuleSize));
        }
        return null;
    }

    static byte[]? Packed(byte[] frame)
    {
        using var unpacked = new ZstdSharp.DecompressionStream(new MemoryStream(frame, false));
        var head = new byte[ModuleOffset + ModuleSize];
        try
        {
            unpacked.ReadExactly(head);
        }
        catch (ZstdSharp.ZstdException)
        {
            return null;
        }
        return FromHead(head);
    }

    static byte[]? FromHead(byte[] head) => U32(head, 0) == NsoMagic ? head[ModuleOffset..] : null;

    public static byte[] At(SafeFileHandle handle, long offset, int count)
    {
        var buffer = new byte[count];
        for (var done = 0; done < count;)
        {
            var read = RandomAccess.Read(handle, buffer.AsSpan(done), offset + done);
            if (read == 0)
                throw new EndOfStreamException("the .nup ends before its table says");
            done += read;
        }
        return buffer;
    }

    static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));

    static ulong U64(byte[] data, int at) => BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at));
}
