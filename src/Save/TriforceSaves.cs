namespace OcarinaNotes;

public sealed class TriforceSaves : ISavePort
{
    static readonly TimeSpan LockWait = TimeSpan.FromSeconds(3);

    readonly Installer _installer;

    public TriforceSaves(Installer installer, string folder, string root)
    {
        _installer = installer;
        Folder = folder;
        Root = root;
    }

    public string Name => "Triforce";

    public string Folder { get; }

    public string Root { get; }

    public bool CanTake => Port.Triforce.Matches(Folder);

    string Lock => Path.Combine(Root, "save.lock");

    public static string ImportOf(string root, string profile) => Path.Combine(root, "save-tx", profile, "import");

    public string? Live() => SaveSet.ProfileIn(Path.Combine(Root, "save"));

    public string? TargetProfile(LibrarySave save) =>
        Live() is { } live ? Path.GetFileName(live) : TriforceFiles.ProfileOf(Folder, save.Profile);

    public bool Running()
    {
        if (_installer.GameRunningAt(Folder))
            return true;
        if (!File.Exists(Lock))
            return false;
        try
        {
            using var held = new FileStream(Lock, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    public static IReadOnlyList<SaveSlot> Unlisted(SaveSet set) => set.Slots.Where(s => s.Index >= SaveSet.Shown).ToList();

    public static string? UnlistedLine(SaveSet set, Func<string, string?> placeName)
    {
        var beyond = Unlisted(set);
        if (beyond.Count == 0)
            return null;
        string Told(SaveSlot slot) => $"slot {slot.Index}{(slot.Caption.Place is { } place ? $" ({placeName(place) ?? place}{(slot.Saved is { } at ? $", {When.Short(at)}" : "")})" : "")}";
        var newest = beyond.FirstOrDefault(s => ReferenceEquals(s, set.Newest));
        var others = beyond.Where(s => !ReferenceEquals(s, newest)).Select(Told).ToList();
        var list = others.Count < 2 ? string.Concat(others) : $"{string.Join(", ", others.SkipLast(1))} and {others[^1]}";
        return "Triforce's Load list shows six slots. "
            + (newest is null ? $"It won't show {list}." : $"It won't show this save's newest, {Told(newest)}{(others.Count == 0 ? "" : $", nor {list}")}.")
            + " The whole save goes in all the same.";
    }

    static string? Unfinished(string tx) =>
        !Directory.Exists(tx)
            ? null
            : Directory.EnumerateDirectories(tx).Select(Path.GetFileName).OfType<string>()
                .FirstOrDefault(n => n is "new" or "old" || n.StartsWith("ready-", StringComparison.OrdinalIgnoreCase));

    public string? Put(LibrarySave save, Action<int, int, string?>? progress = null)
    {
        if (!save.HasCopy || save.Files is not { } files)
            return "This save has no files in the library.";
        if (TargetProfile(save) is not { } profile || !SaveSet.IsProfileName(profile))
            return "Triforce has no save folder yet: start the game once, then put the save in.";
        if (Running())
            return "Close the game to load a save to Triforce.";
        var tx = Path.Combine(Root, "save-tx", profile);
        if (Unfinished(tx) is { } left)
            return $"Triforce left a save it had not finished writing in this file ({left}). Start the game in this file once, then try again.";
        if (Hold() is not { } held)
            return "The game, or another program, holds the save: close it and try again.";
        var target = Path.Combine(Root, "save", profile);
        var staged = Path.Combine(tx, "place-new");
        var old = Path.Combine(tx, "place-old");
        using (held)
        {
            if (_installer.GameRunningAt(Folder))
                return "Close the game to load a save to Triforce.";
            var moved = false;
            try
            {
                if (Directory.Exists(old))
                {
                    if (Directory.Exists(target))
                        Directory.Delete(old, true);
                    else
                        Move(old, target);
                }
                if (Directory.Exists(staged))
                    Directory.Delete(staged, true);
                Directory.CreateDirectory(staged);
                var done = 0;
                foreach (var (name, hash) in files)
                {
                    progress?.Invoke(done, files.Count, name);
                    var bytes = SaveFile.Load(Path.Combine(save.Copy, name));
                    if (SaveLibrary.Sha256(bytes) != hash)
                        throw new InvalidDataException($"the library's {name} is not the file it recorded");
                    var path = Path.Combine(staged, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes);
                        stream.Flush(true);
                    }
                    if (SaveLibrary.Sha256(File.ReadAllBytes(path)) != hash)
                        throw new IOException($"{name} did not read back as written");
                    done++;
                    progress?.Invoke(done, files.Count, name);
                }
                foreach (var marker in RunJudge.Markers)
                    if (File.Exists(Path.Combine(save.Copy, marker)))
                        File.Copy(Path.Combine(save.Copy, marker), Path.Combine(staged, marker));
                if (!SaveSet.IsSave(staged))
                    throw new InvalidDataException("the staged files do not make a save");
                if (Directory.Exists(target))
                {
                    progress?.Invoke(0, 0, "Keeping the save it replaces…");
                    Backup(target, profile, "import");
                    Move(target, old);
                    moved = true;
                }
                else
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                try
                {
                    Move(staged, target);
                }
                catch (Exception)
                {
                    if (!Directory.Exists(target) && Directory.Exists(old))
                        Move(old, target);
                    throw;
                }
                TryDelete(old);
                var import = ImportOf(Root, profile);
                if (Directory.Exists(import))
                    Directory.Delete(import, true);
                var card = Path.Combine(Root, TriforceFiles.CardName);
                var kept = Path.Combine(save.Copy, TriforceFiles.CardName);
                if (File.Exists(kept))
                    File.Copy(kept, card, true);
                else if (File.Exists(card))
                    File.Delete(card);
                return null;
            }
            catch (Exception e)
            {
                TryDelete(staged);
                return moved && !Directory.Exists(target)
                    ? $"The save was not put in, and the file's own save could not be put back: {e.Message}. It is kept in save-backup."
                    : $"The save was not put in: {e.Message}";
            }
        }
    }

    public (int Switched, string? Problem) ZeldaNotesOff()
    {
        var on = OptionSaves().Where(ZeldaNotesOn).ToList();
        if (on.Count == 0)
            return (0, null);
        if (_installer.GameRunningAt(Folder))
            return (0, "the game is running");
        if (Hold() is not { } held)
            return (0, "the game, or another program, holds the save");
        using (held)
        {
            if (_installer.GameRunningAt(Folder))
                return (0, "the game is running");
            var switched = 0;
            try
            {
                foreach (var profile in Profiles(Path.Combine(Root, "save")))
                {
                    var target = Path.Combine(Root, "save", profile);
                    if (on.Any(p => string.Equals(Path.GetDirectoryName(p), target, StringComparison.OrdinalIgnoreCase)))
                        Backup(target, profile, "zeldanotes-off");
                }
                foreach (var path in on)
                {
                    if (ZeldaNotesSwitch.Off(path))
                        switched++;
                }
                return (switched, null);
            }
            catch (Exception e)
            {
                return (switched, e.Message);
            }
        }
    }

    public IEnumerable<string> OptionSaves()
    {
        foreach (var profile in Profiles(Path.Combine(Root, "save")))
        {
            var path = Path.Combine(Root, "save", profile, "option.sav");
            if (File.Exists(path))
                yield return path;
        }
        foreach (var profile in Profiles(Path.Combine(Root, "save-tx")))
            foreach (var path in Directory.EnumerateFiles(Path.Combine(Root, "save-tx", profile), "option.sav", SearchOption.AllDirectories))
                yield return path;
    }

    static bool ZeldaNotesOn(string path)
    {
        try
        {
            return ZeldaNotesSwitch.On(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    static IEnumerable<string> Profiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder).Select(Path.GetFileName).OfType<string>().Where(SaveSet.IsProfileName).ToList()
            : Enumerable.Empty<string>();

    FileStream? Hold()
    {
        Directory.CreateDirectory(Root);
        var started = DateTime.UtcNow;
        while (true)
        {
            try
            {
                return new FileStream(Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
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

    void Backup(string target, string profile, string kind)
    {
        var folder = Path.Combine(Root, "save-backup", profile);
        var stamp = $"{kind}-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        var kept = Path.Combine(folder, stamp);
        for (var n = 2; Directory.Exists(kept); n++)
            kept = Path.Combine(folder, $"{stamp}-{n}");
        var staged = Path.Combine(folder, $"{kind}-new");
        TryDelete(staged);
        foreach (var file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
        {
            var path = Path.Combine(staged, Path.GetRelativePath(target, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
        Directory.CreateDirectory(staged);
        Move(staged, kept);
    }

    static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    static void Move(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(50);
            }
        }
    }
}
