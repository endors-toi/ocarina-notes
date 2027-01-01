using ZstdSharp;

namespace OcarinaNotes;

public static class Zs
{
    public const string Common = "zs.zsdic";
    public const string Placements = "bcett.byml.zsdic";

    static readonly Dictionary<string, byte[][]> Dictionaries = new(StringComparer.OrdinalIgnoreCase);

    public static byte[] Plain(byte[] frame)
    {
        using var plain = new Decompressor();
        return plain.Unwrap(frame).ToArray();
    }

    public static byte[] Read(GameSource source, string path) => Plain(source.Read(path));

    const string PackPath = "Pack/ZsDic.pack.zs";

    public static Dictionary<string, byte[]> Pack(GameSource source) => Sarc.Map(Read(source, PackPath));

    public static byte[]? Dictionary(GameSource source, string name) =>
        source.Has(PackPath) ? Pack(source).GetValueOrDefault(name) : null;

    public static Decompressor With(byte[] dictionary)
    {
        var decompressor = new Decompressor();
        try
        {
            decompressor.LoadDictionary(dictionary);
            return decompressor;
        }
        catch (Exception)
        {
            decompressor.Dispose();
            throw;
        }
    }

    public static Decompressor Reader(GameSource source, string name) =>
        With(Dictionary(source, name) ?? throw new InvalidDataException($"ZsDic.pack.zs holds no {name}"));

    public static byte[]? Unwrap(GameSource source, byte[] raw)
    {
        if (raw.Length < 4 || BitConverter.ToUInt32(raw, 0) != 0xFD2FB528)
            return raw;
        byte[][] dictionaries;
        lock (Dictionaries)
        {
            if (!Dictionaries.TryGetValue(source.Id, out dictionaries!))
            {
                dictionaries = source.Has(PackPath) ? Pack(source).Values.ToArray() : Array.Empty<byte[]>();
                Dictionaries[source.Id] = dictionaries;
            }
        }
        foreach (var dictionary in new byte[]?[] { null }.Concat(dictionaries))
        {
            try
            {
                using var decompressor = new Decompressor();
                if (dictionary is not null)
                    decompressor.LoadDictionary(dictionary);
                return decompressor.Unwrap(raw).ToArray();
            }
            catch (ZstdException)
            {
            }
        }
        return null;
    }
}
