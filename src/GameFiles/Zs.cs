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

    public static byte[] Read(string path) => Plain(File.ReadAllBytes(path));

    static string PackPath(string folder) => Path.Combine(folder, "romfs", "Pack", "ZsDic.pack.zs");

    public static Dictionary<string, byte[]> Pack(string folder) => Sarc.Map(Read(PackPath(folder)));

    public static byte[]? Dictionary(string folder, string name) =>
        File.Exists(PackPath(folder)) ? Pack(folder).GetValueOrDefault(name) : null;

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

    public static Decompressor Reader(string folder, string name) =>
        With(Dictionary(folder, name) ?? throw new InvalidDataException($"ZsDic.pack.zs holds no {name}"));

    public static byte[]? Unwrap(string game, byte[] raw)
    {
        if (raw.Length < 4 || BitConverter.ToUInt32(raw, 0) != 0xFD2FB528)
            return raw;
        byte[][] dictionaries;
        lock (Dictionaries)
        {
            if (!Dictionaries.TryGetValue(game, out dictionaries!))
            {
                dictionaries = File.Exists(PackPath(game)) ? Pack(game).Values.ToArray() : Array.Empty<byte[]>();
                Dictionaries[game] = dictionaries;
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
