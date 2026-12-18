using System.Globalization;

namespace OcarinaNotes;

public static class RecordPhoto
{
    public static Bitmap? Decorated(RecordEntry entry, Bitmap shot, StudioAssets? art, Logger log)
    {
        if (entry.Upload is not { } id || art is null)
            return null;
        if (StudioEdit.Load(id, shot.Size, log) is not { } edit)
            return null;
        try
        {
            return StudioRender.Export(shot, edit, art, DateLine(entry));
        }
        catch (Exception e)
        {
            log.Write($"Studio: {id} could not be drawn decorated: {e.GetType().Name}: {e.Message}; shown bare");
            return null;
        }
    }

    public static string DateLine(RecordEntry entry) => $"{When.Dated(entry.Time)} · {When.Time(entry.Time)}";

    public static Bitmap? Decode(string file)
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(file));
            using var decoded = Image.FromStream(stream);
            return new Bitmap(decoded);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }
}
