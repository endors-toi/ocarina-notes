using System.Collections.Concurrent;

namespace OcarinaNotes;

public enum UploadType
{
    Image,
    Song,
    Other
}

public static class UploadKind
{
    static readonly ConcurrentDictionary<string, UploadType> Known = new(StringComparer.Ordinal);

    public static UploadType Of(KeptUpload upload) => Known.GetOrAdd(upload.Id, _ => Read(upload.File));

    static UploadType Read(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var head = new byte[4];
            var read = stream.ReadAtLeast(head, head.Length, false);
            if (read >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
                return UploadType.Image;
            if (read >= 4 && (head[0] & 1) == 1 && head[1] == 0x80 && head[2] == 0x80)
                return UploadType.Song;
            return UploadType.Other;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return UploadType.Other;
        }
    }
}
