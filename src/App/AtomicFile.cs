namespace OcarinaNotes;

public static class AtomicFile
{
    public static void Write(string path, string text) => Replace(path, path + ".tmp", temp => File.WriteAllText(temp, text));

    public static void Write(string path, byte[] bytes) => Replace(path, path + ".tmp", temp => File.WriteAllBytes(temp, bytes));

    public static void WriteUnique(string path, string text) =>
        Replace(path, Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp"), temp => File.WriteAllText(temp, text));

    public static async Task WriteAsync(string path, byte[] bytes)
    {
        Folder(path);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes);
        File.Move(temp, path, true);
    }

    static void Replace(string path, string temp, Action<string> write)
    {
        Folder(path);
        write(temp);
        File.Move(temp, path, true);
    }

    static void Folder(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
            Directory.CreateDirectory(folder);
    }
}
