namespace OcarinaNotes;

public static class TriforceFiles
{
    public const int Count = 3;
    public const string CardName = "triforce_card.txt";

    static string FilesName(string folder) => Path.Combine(folder, "triforce_files.txt");

    public static string RootOf(string folder, int number) =>
        number <= 1 ? Path.Combine(folder, "user") : Path.Combine(folder, $"user-{number}");

    public static bool SameRoot(string a, string b) =>
        a.Length > 0 && b.Length > 0
        && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public static string? CardBeside(string profileFolder)
    {
        var save = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(profileFolder));
        if (save is null || !string.Equals(Path.GetFileName(save), "save", StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(save) is not { } root)
            return null;
        var card = Path.Combine(root, CardName);
        return File.Exists(card) ? card : null;
    }

    public static string? CardSlot(string profileFolder)
    {
        var inside = Path.Combine(profileFolder, CardName);
        if ((CardBeside(profileFolder) ?? (File.Exists(inside) ? inside : null)) is not { } card)
            return null;
        try
        {
            foreach (var line in File.ReadLines(card))
                if (line.IndexOf('=') is var cut and > 0 && line[..cut].Trim() == "slot"
                    && int.TryParse(line[(cut + 1)..].Trim(), out var slot) && slot >= 0 && slot < SaveSet.SlotCount)
                    return SaveSet.SlotName(slot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    public static string? SetCurrent(string folder, int number)
    {
        if (number < 1 || number > Count)
            return "Triforce has no such file.";
        try
        {
            var path = FilesName(folder);
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var at = lines.FindIndex(l => l.IndexOf('=') is var cut and > 0 && l[..cut].Trim() == "current");
            var line = $"current={number}";
            if (at >= 0)
                lines[at] = line;
            else
                lines.Insert(lines.TakeWhile(l => l.TrimStart().StartsWith('#')).Count(), line);
            AtomicFile.Write(path, string.Join("\n", lines) + "\n");
            return null;
        }
        catch (Exception e)
        {
            return $"Triforce's list of files could not be written: {e.Message}";
        }
    }

    public static int Current(string folder)
    {
        var (current, _) = Read(folder);
        return current;
    }

    public static string CurrentRoot(string folder) =>
        string.IsNullOrEmpty(folder) ? "" : RootOf(folder, Current(folder));

    static readonly object PlayingLock = new();
    static (string Folder, int File)? _playing;

    public static bool Playing(string folder, int? file)
    {
        lock (PlayingLock)
        {
            (string, int)? next = file is { } number && number >= 1 && number <= Count ? (folder, number) : null;
            if (Nullable.Equals(next, _playing))
                return false;
            _playing = next;
            return true;
        }
    }

    public static int PlayedFile(string folder)
    {
        lock (PlayingLock)
            if (_playing is { } playing && string.Equals(playing.Folder, folder, StringComparison.OrdinalIgnoreCase))
                return playing.File;
        return Current(folder);
    }

    public static string EffectiveRoot(string folder) =>
        string.IsNullOrEmpty(folder) ? "" : RootOf(folder, PlayedFile(folder));

    public static string? TemporarySave(string folder)
    {
        var root = EffectiveRoot(folder);
        var temporary = root.Length == 0 ? "" : Path.Combine(root, "temp");
        return Directory.Exists(temporary) ? Directory.EnumerateFiles(temporary, "TemporaryGame.sav", SearchOption.AllDirectories).FirstOrDefault() : null;
    }

    public static IReadOnlyList<TriforceFile> All(string folder)
    {
        var (current, names) = Read(folder);
        var files = new List<TriforceFile>();
        for (var number = 1; number <= Count; number++)
        {
            var root = RootOf(folder, number);
            var (place, saved) = Card(root);
            files.Add(new TriforceFile(number, root, names[number], number == current, HasProfile(root), place, saved));
        }
        return files;
    }

    public static bool HasProfile(string root)
    {
        var save = Path.Combine(root, "save");
        return Directory.Exists(save) && Directory.EnumerateDirectories(save).Any(d => SaveSet.IsProfileName(Path.GetFileName(d)));
    }

    public static string? ProfileOf(string folder, string? fallback)
    {
        var current = Current(folder);
        var seen = new HashSet<int>();
        foreach (var number in new[] { current, 1, 2, 3 })
        {
            if (!seen.Add(number))
                continue;
            var save = Path.Combine(RootOf(folder, number), "save");
            if (!Directory.Exists(save))
                continue;
            var profile = Directory.EnumerateDirectories(save)
                .Select(Path.GetFileName)
                .FirstOrDefault(name => name is not null && SaveSet.IsProfileName(name));
            if (profile is not null)
                return profile;
        }
        return fallback is not null && SaveSet.IsProfileName(fallback) ? fallback : null;
    }

    static (int Current, string[] Names) Read(string folder)
    {
        var names = new string[Count + 1];
        for (var number = 1; number <= Count; number++)
            names[number] = $"File {number}";
        var current = 1;
        try
        {
            var path = FilesName(folder);
            if (!File.Exists(path))
                return (current, names);
            foreach (var line in File.ReadLines(path))
            {
                var cut = line.IndexOf('=');
                if (cut < 0)
                    continue;
                var key = line[..cut].Trim();
                var value = line[(cut + 1)..].Trim();
                if (key == "current")
                {
                    if (int.TryParse(value, out var number) && number >= 1 && number <= Count)
                        current = number;
                }
                else if (int.TryParse(key, out var slot) && slot >= 1 && slot <= Count && value.Length > 0)
                    names[slot] = value;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return (current, names);
    }

    static (string? Place, DateTime? Saved) Card(string root)
    {
        string? place = null;
        DateTime? saved = null;
        try
        {
            var path = Path.Combine(root, CardName);
            if (!File.Exists(path))
                return (null, null);
            foreach (var line in File.ReadLines(path))
            {
                var cut = line.IndexOf('=');
                if (cut < 0)
                    continue;
                var key = line[..cut].Trim();
                var value = line[(cut + 1)..].Trim();
                if (key == "place" && value.Length > 0)
                    place = value;
                else if (key == "saved" && long.TryParse(value, out var seconds))
                    saved = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return (null, null);
        }
        return (place, saved);
    }
}
