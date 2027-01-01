using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public sealed partial class SaveSet
{
    public const string OptionFile = "option.sav";
    public const string AccountFile = "account.sav";
    public const int Shown = 6;
    public const int SlotLimit = 100;

    SaveSet(string folder, IReadOnlyList<SaveSlot> slots, SaveFile? option, SaveFile? account, IReadOnlyDictionary<string, string> files, IReadOnlyList<string> problems)
    {
        Folder = folder;
        Slots = slots;
        Option = option;
        Account = account;
        Files = files;
        Problems = problems;
        Newest = slots.Where(s => s.Saved is not null).OrderByDescending(s => s.Saved).FirstOrDefault();
    }

    public string Folder { get; }

    public string Profile => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder));

    public IReadOnlyList<SaveSlot> Slots { get; }

    public SaveFile? Option { get; }

    public SaveFile? Account { get; }

    public SaveSlot? Newest { get; }

    public IReadOnlyDictionary<string, string> Files { get; }

    public IReadOnlyList<string> Problems { get; }

    public SaveSlot? Slot(string name) => Slots.FirstOrDefault(s => s.Name == name);

    public static string SlotName(int index) => $"slot_{index:00}";

    public static IReadOnlyList<string> SlotFolders(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder, "slot_*").Where(d => SlotFolder().IsMatch(Path.GetFileName(d))).Order(StringComparer.Ordinal).ToList()
            : Array.Empty<string>();

    public static DateTime? NewestIn(string saveRoot)
    {
        if (!Directory.Exists(saveRoot))
            return null;
        DateTime? newest = null;
        foreach (var profile in Directory.EnumerateDirectories(saveRoot).Where(p => IsProfileName(Path.GetFileName(p))))
            foreach (var slot in SlotFolders(profile))
            {
                try
                {
                    if (File.Exists(Path.Combine(slot, SaveSlot.ProgressFile)) && SaveSlot.SavedIn(slot) is { } saved && (newest is null || saved > newest))
                        newest = saved;
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                }
            }
        return newest;
    }

    public static bool IsSave(string folder) =>
        File.Exists(Path.Combine(folder, AccountFile)) || File.Exists(Path.Combine(folder, OptionFile))
        || SlotFolders(folder).Any(s => File.Exists(Path.Combine(s, SaveSlot.ProgressFile)));

    public static bool IsProfileName(string name) => ProfileName().IsMatch(name);

    public static SaveSet Read(string folder, GameDataTable? table)
    {
        var slots = new List<SaveSlot>();
        var problems = new List<string>();
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in SlotFolders(folder))
        {
            var name = Path.GetFileName(slot);
            if (!File.Exists(Path.Combine(slot, SaveSlot.ProgressFile)))
                continue;
            try
            {
                var read = SaveSlot.Read(slot, table);
                slots.Add(read);
                files[Path.Combine(name, SaveSlot.ProgressFile)] = read.Hash;
                if (read.CaptionData is { } caption)
                    files[Path.Combine(name, SaveSlot.CaptionFile)] = caption.Sha256();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {e.Message}");
            }
        }
        var option = Optional(folder, OptionFile, table, files, problems);
        var account = Optional(folder, AccountFile, table, files, problems);
        return new SaveSet(folder, slots, option, account, files, problems);
    }

    static SaveFile? Optional(string folder, string name, GameDataTable? table, Dictionary<string, string> files, List<string> problems)
    {
        var path = Path.Combine(folder, name);
        if (!File.Exists(path))
            return null;
        try
        {
            var file = SaveFile.Read(path, table);
            files[name] = file.Sha256();
            return file;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            problems.Add($"{name}: {e.Message}");
            return null;
        }
    }

    public static bool SameFiles(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(f => b.TryGetValue(f.Key, out var other) && other == f.Value);

    public static string? ProfileIn(string saveRoot)
    {
        if (!Directory.Exists(saveRoot))
            return null;
        string? chosen = null;
        DateTime newest = DateTime.MinValue;
        foreach (var profile in Directory.EnumerateDirectories(saveRoot))
        {
            if (!IsProfileName(Path.GetFileName(profile)) || !IsSave(profile))
                continue;
            var written = Directory.EnumerateFiles(profile, "*.sav", SearchOption.AllDirectories).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
            if (chosen is null || written > newest)
                (chosen, newest) = (profile, written);
        }
        return chosen;
    }

    [GeneratedRegex("^[0-9a-fA-F]{32}$")]
    private static partial Regex ProfileName();

    [GeneratedRegex("^slot_[0-9]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlotFolder();
}
