using System.Text.Json;

namespace OcarinaNotes;

public static class PhotoPlaces
{
    static readonly object Lock = new();
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static Dictionary<string, string>? _places;

    static readonly string[] Verbs =
    {
        "Hanging out in", "Adventuring in", "Exploring", "Wandering through", "Passing through",
        "Roaming", "Taking in the sights of", "Spending time in", "Looking around", "Off on a trip to",
        "Making memories in", "Out and about in"
    };

    static string File => DataDir.Places;

    public static string? Of(string upload)
    {
        lock (Lock)
            return Loaded().GetValueOrDefault(upload);
    }

    public static void Keep(string upload, string place, Logger log)
    {
        lock (Lock)
        {
            var places = Loaded();
            if (places.ContainsKey(upload))
                return;
            places[upload] = place;
            try
            {
                System.IO.File.WriteAllText(File, JsonSerializer.Serialize(places, Options));
            }
            catch (Exception e)
            {
                log.Write($"Places: could not keep where {upload} was taken: {e.GetType().Name}: {e.Message}");
            }
        }
    }

    public static string? Text(string upload) =>
        Of(upload) is { } place ? $"{Verbs[Crc32.Hash(upload) % (uint)Verbs.Length]} {place}" : null;

    static Dictionary<string, string> Loaded()
    {
        if (_places is not null)
            return _places;
        try
        {
            _places = System.IO.File.Exists(File)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(System.IO.File.ReadAllText(File)) ?? new()
                : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            _places = new();
        }
        return _places;
    }
}
