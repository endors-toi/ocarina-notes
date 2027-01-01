using System.Buffers.Binary;

namespace OcarinaNotes;

public static class ZeldaNotesSwitch
{
    const string OptionFile = SaveSet.OptionFile;
    const int SharingViolation = 32;
    const int LockViolation = 33;
    static readonly TimeSpan LockWait = TimeSpan.FromSeconds(3);

    public static string Kept => Path.Combine(DataDir.Notes, "zeldanotes-off");

    public static bool On(string path)
    {
        var bytes = SaveFile.Load(path);
        return StateAt(path, bytes) is { } at && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) == GameSetting.Use;
    }

    static int? StateAt(string path, byte[] bytes) => SaveFile.Parse(path, bytes, null).ValueAt(GameSetting.ZeldaNoteState);

    public static bool Off(string path)
    {
        var bytes = SaveFile.Load(path);
        if (StateAt(path, bytes) is not { } at || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) != GameSetting.Use)
            return false;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), GameSetting.NotUse);
        var temp = path + ".zeldanotes-off";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(true);
        }
        if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(bytes))
        {
            File.Delete(temp);
            throw new IOException($"{Path.GetFileName(path)} did not read back as written");
        }
        File.Move(temp, path, true);
        return true;
    }

    public static (int Switched, string? Problem) OffIn(Port port, string folder, Func<string?> blocked)
    {
        var switched = 0;
        var held = new List<FileStream>();
        try
        {
            var on = new List<(string Root, string Path)>();
            foreach (var root in PortPlace.Of(port, folder).OptionRoots)
                foreach (var path in OptionSaves(root))
                    if (IsOn(path))
                        on.Add((root, path));
            if (on.Count == 0)
                return (0, null);
            if (blocked() is { } reason)
                return (0, reason);
            foreach (var path in on.SelectMany(o => LocksOf(o.Root, o.Path)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Hold(path) is not { } stream)
                    return (0, "the game, or another program, holds the save");
                held.Add(stream);
            }
            Keep(port, on);
            foreach (var (_, path) in on)
            {
                if (blocked() is { } started)
                    return (switched, started);
                if (Off(path))
                    switched++;
            }
            return (switched, null);
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is SharingViolation or LockViolation)
        {
            return (switched, "the game, or another program, holds the save");
        }
        catch (Exception e)
        {
            return (switched, e.Message.TrimEnd('.'));
        }
        finally
        {
            foreach (var stream in held)
                stream.Dispose();
        }
    }

    static bool IsOn(string path)
    {
        try
        {
            return On(path);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    static IEnumerable<string> OptionSaves(string root) =>
        Directory.Exists(root)
            ? Directory.EnumerateFiles(root, OptionFile, SearchOption.AllDirectories)
                .Where(p => !Path.GetRelativePath(root, p).Split('\\').Any(part => part.Contains("backup", StringComparison.OrdinalIgnoreCase)))
                .ToList()
            : Enumerable.Empty<string>();

    static IEnumerable<string> LocksOf(string root, string option)
    {
        var locks = new List<string> { Path.Combine(root, "save.lock") };
        for (var dir = Path.GetDirectoryName(option); dir is not null && dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
            locks.Add(dir + ".lock");
        if (Path.GetDirectoryName(root) is { } above)
        {
            locks.Add(Path.Combine(above, ".longshot.lock"));
            locks.Add(Path.Combine(above, ".relink.lock"));
        }
        var profile = Path.GetFileName(Path.GetDirectoryName(option));
        locks.Add(Path.Combine(root, "save-work", profile + ".lock"));
        return locks.Where(File.Exists);
    }

    static FileStream? Hold(string path)
    {
        var started = DateTime.UtcNow;
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow - started < LockWait)
            {
                Thread.Sleep(100);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    static void Keep(Port port, List<(string Root, string Path)> on)
    {
        var stamp = Path.Combine(Kept, $"{port.Name}-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
        var folder = stamp;
        for (var n = 2; Directory.Exists(folder); n++)
            folder = $"{stamp}-{n}";
        var number = 0;
        foreach (var profile in on.GroupBy(o => (o.Root, Profile: Path.GetDirectoryName(o.Path)!)))
        {
            var target = Path.Combine(folder, $"{++number}", Path.GetRelativePath(profile.Key.Root, profile.Key.Profile));
            foreach (var file in Directory.EnumerateFiles(profile.Key.Profile, "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(target, Path.GetRelativePath(profile.Key.Profile, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
                if (!File.ReadAllBytes(copy).AsSpan().SequenceEqual(File.ReadAllBytes(file)))
                    throw new IOException($"{Path.GetFileName(file)} could not be kept");
            }
        }
    }
}
