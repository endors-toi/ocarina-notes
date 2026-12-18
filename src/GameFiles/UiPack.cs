using ZstdSharp;

namespace OcarinaNotes;

public sealed class PackTextures
{
    readonly IReadOnlyDictionary<string, BntxTexture> _found;
    readonly IReadOnlyDictionary<string, string> _failed;

    public PackTextures(IReadOnlyDictionary<string, BntxTexture> found, IReadOnlyDictionary<string, string> failed)
    {
        _found = found;
        _failed = failed;
    }

    public BntxTexture Find(string name) =>
        _found.TryGetValue(name, out var texture)
            ? texture
            : throw new InvalidDataException(_failed.GetValueOrDefault(name) ?? $"no texture named {name}");
}

public static class UiPack
{
    public const string Common = "UI/Layout2Archive/Common.Product.100.Nin_Ounce_NVN2.bntx.zs";
    const int FirstHead = 1 << 20;
    const int Chunk = 1 << 20;

    public static IReadOnlyList<string> Names(string romfs)
    {
        using var file = File.OpenRead(Path.Combine(romfs, Common));
        using var stream = new DecompressionStream(file);
        return Parse(stream, table => Bntx.Infos(table).Select(at => Bntx.NameOf(table, at)).ToList(), out _);
    }

    public static PackTextures Textures(string romfs, IEnumerable<string> names)
    {
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, BntxTexture>(StringComparer.Ordinal);
        if (wanted.Count == 0)
            return new PackTextures(found, new Dictionary<string, string>());
        using var file = File.OpenRead(Path.Combine(romfs, Common));
        using var stream = new DecompressionStream(file);
        var (entries, failed) = Parse(stream, table => Locate(table, wanted), out var head);
        long position = head.Length;
        var ended = false;
        var scratch = new byte[Chunk];
        foreach (var entry in entries.OrderBy(e => e.Image))
        {
            if (ended || entry.Image < 0)
            {
                failed[entry.Name] = $"{entry.Name}: the image runs past the file";
                continue;
            }
            var image = new byte[entry.Size];
            var copied = entry.Image < head.Length ? (int)Math.Min(entry.Size, head.Length - entry.Image) : 0;
            if (copied > 0)
                Buffer.BlockCopy(head, (int)entry.Image, image, 0, copied);
            if (copied < entry.Size)
            {
                var start = entry.Image + copied;
                if (start < position)
                {
                    failed[entry.Name] = $"{entry.Name}: its image overlaps another texture's";
                    continue;
                }
                try
                {
                    Skip(stream, start - position, scratch);
                    stream.ReadExactly(image, copied, entry.Size - copied);
                    position = start + entry.Size - copied;
                }
                catch (EndOfStreamException)
                {
                    failed[entry.Name] = $"{entry.Name}: the image runs past the file";
                    ended = true;
                    continue;
                }
            }
            found[entry.Name] = entry.With(image);
        }
        return new PackTextures(found, failed);
    }

    static (List<BntxEntry> Entries, Dictionary<string, string> Failed) Locate(byte[] head, IReadOnlySet<string> wanted)
    {
        var entries = new List<BntxEntry>();
        var failed = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var at in Bntx.Infos(head))
        {
            var name = Bntx.NameOf(head, at);
            if (!wanted.Contains(name) || !seen.Add(name))
                continue;
            try
            {
                entries.Add(Bntx.Entry(head, at));
            }
            catch (InvalidDataException e)
            {
                failed[name] = e.Message;
            }
        }
        return (entries, failed);
    }

    static T Parse<T>(Stream stream, Func<byte[], T> parse, out byte[] head)
    {
        var length = FirstHead;
        head = Read(stream, Array.Empty<byte>(), length);
        while (true)
        {
            try
            {
                return parse(head);
            }
            catch (ArgumentException) when (head.Length == length)
            {
                length *= 2;
                head = Read(stream, head, length);
            }
            catch (ArgumentException)
            {
                throw new InvalidDataException("the pack's texture table runs past the file");
            }
        }
    }

    static byte[] Read(Stream stream, byte[] have, int length)
    {
        var buffer = new byte[length];
        Buffer.BlockCopy(have, 0, buffer, 0, have.Length);
        var filled = have.Length + stream.ReadAtLeast(buffer.AsSpan(have.Length), length - have.Length, false);
        return filled == length ? buffer : buffer[..filled];
    }

    static void Skip(Stream stream, long count, byte[] scratch)
    {
        while (count > 0)
        {
            var read = stream.Read(scratch, 0, (int)Math.Min(count, scratch.Length));
            if (read == 0)
                throw new EndOfStreamException();
            count -= read;
        }
    }
}
