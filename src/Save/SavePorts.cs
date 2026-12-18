namespace OcarinaNotes;

public interface ISavePort
{
    string Name { get; }

    string Folder { get; }

    string Root { get; }

    string? Live();

    string? TargetProfile(LibrarySave save);

    bool Running();

    bool CanTake { get; }

    string? Put(LibrarySave save, Action<int, int, string?>? progress = null);
}

public sealed record TriforceFile(int Number, string Root, string Name, bool Current, bool Exists, string? Place, DateTime? Saved);

public static class FolderSaves
{
    public static string? Find(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        if (SaveSet.IsSave(folder))
            return folder;
        var inside = Directory.EnumerateDirectories(folder).Where(SaveSet.IsSave).ToList();
        if (inside.Count == 1)
            return inside[0];
        var profiles = inside.Where(d => SaveSet.IsProfileName(Path.GetFileName(d))).ToList();
        if (profiles.Count == 1)
            return profiles[0];
        if (inside.Count > 0)
            return null;
        var nested = new List<string>();
        foreach (var named in Directory.EnumerateDirectories(folder))
        {
            try
            {
                nested.AddRange(Directory.EnumerateDirectories(named).Where(SaveSet.IsSave));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            if (nested.Count > 1)
                break;
        }
        return nested.Count == 1 ? nested[0] : null;
    }

    static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    static string FolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = string.Concat(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '-' : c)).Trim().TrimEnd('.', ' ');
        if (cleaned.Length > 80)
            cleaned = cleaned[..80].TrimEnd('.', ' ');
        if (cleaned.Length == 0)
            return "";
        return Reserved.Contains(cleaned.Split('.')[0].ToUpperInvariant()) ? $"{cleaned}-save" : cleaned;
    }

    public static string? Export(LibrarySave save, string shown, string chosen, out string? written, Action<int, int, string?>? progress = null)
    {
        written = null;
        if (!save.HasCopy || save.Files is not { } files)
            return "This save has no files in the library.";
        var folder = FolderName(shown);
        if (folder.Length == 0)
            folder = FolderName(save.Profile ?? "save");
        if (folder.Length == 0)
            folder = "save";
        var profile = save.Profile ?? "save";
        var parent = Path.Combine(chosen, folder);
        var target = Path.Combine(parent, profile);
        for (var suffix = 2; File.Exists(parent) || File.Exists(target) || (Directory.Exists(target) && SaveSet.IsSave(target)); suffix++)
        {
            parent = Path.Combine(chosen, $"{folder} ({suffix})");
            target = Path.Combine(parent, profile);
        }
        try
        {
            var done = 0;
            foreach (var (name, hash) in files)
            {
                progress?.Invoke(done, files.Count, name);
                var bytes = SaveFile.Load(Path.Combine(save.Copy, name));
                if (SaveLibrary.Sha256(bytes) != hash)
                    throw new InvalidDataException($"the library's {name} is not the file it recorded");
                var path = Path.Combine(target, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
                if (SaveLibrary.Sha256(File.ReadAllBytes(path)) != hash)
                    throw new IOException($"{name} did not read back as written");
                done++;
                progress?.Invoke(done, files.Count, name);
            }
            written = target;
            return null;
        }
        catch (Exception e)
        {
            return $"The save could not be exported: {e.Message}";
        }
    }
}
