using System.Globalization;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public abstract class PortPlace
{
    public const int OlderLogs = 4;
    static volatile IReadOnlyDictionary<string, string> _users = new Dictionary<string, string>();

    protected PortPlace(Port port, string folder)
    {
        Port = port;
        Folder = folder;
    }

    public static IReadOnlyDictionary<string, string> Users
    {
        get => _users;
        set => _users = value;
    }

    public Port Port { get; }

    public string Folder { get; }

    public abstract string UserRoot { get; }

    public string SaveRoot => Folder.Length == 0 ? "" : Path.Combine(UserRoot, "save");

    public abstract IReadOnlyList<string> SaveRoots { get; }

    public abstract string TemporaryFolder { get; }

    public abstract IReadOnlyList<string> Backups { get; }

    public abstract string LogFolder { get; }

    public abstract IReadOnlyList<string> Mods { get; }

    public abstract string Options { get; }

    public abstract IReadOnlyList<string> OptionRoots { get; }

    public abstract string? Language { get; }

    public virtual (string Folder, string Names, bool Written)? Mover => null;

    public GamePackage? Package => Port.PackageIn(Folder);

    public string Log(int number) =>
        Path.Combine(LogFolder, number == 0 ? $"{Port.Stem}_log.txt" : $"{Port.Stem}_log.{number.ToString(CultureInfo.InvariantCulture)}.txt");

    public string? TemporarySave()
    {
        try
        {
            return Directory.Exists(TemporaryFolder) ? Directory.EnumerateFiles(TemporaryFolder, "TemporaryGame.sav", SearchOption.AllDirectories).FirstOrDefault() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public IReadOnlyDictionary<string, string> Settings()
    {
        try
        {
            return PortOptions.Read(Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new Dictionary<string, string>();
        }
    }

    public static PortPlace Of(Port port, string folder) => port.Family switch
    {
        PortFamily.Triforce => new TriforcePlace(port, folder),
        PortFamily.Profile => new ProfilePlace(port, folder),
        _ => new UserPlace(port, folder)
    };

    protected static string Data(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name);

    protected static string LocalData(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);

    protected static IReadOnlyList<string> Whole(IEnumerable<string> roots) =>
        roots.Select(r => Path.TrimEndingDirectorySeparator(Path.GetFullPath(r))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    protected static string Freshest(IReadOnlyList<string> users)
    {
        var there = users.Where(u => SaveSet.ProfileIn(Path.Combine(u, "save")) is not null).ToList();
        return there.Count switch
        {
            0 => users.FirstOrDefault(u => Directory.Exists(Path.Combine(u, "save"))) ?? users[0],
            1 => there[0],
            _ => there.MaxBy(u => SaveSet.NewestIn(Path.Combine(u, "save")) ?? DateTime.MinValue)!
        };
    }

    protected static string? LanguageFile(string folder)
    {
        try
        {
            return File.ReadLines(Path.Combine(folder, "language.txt")).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

public sealed class TriforcePlace : PortPlace
{
    public TriforcePlace(Port port, string folder) : base(port, folder)
    {
    }

    public override string UserRoot => TriforceFiles.EffectiveRoot(Folder);

    public override IReadOnlyList<string> SaveRoots => Users.Select(u => Path.Combine(u, "save")).ToList();

    public override (string Folder, string Names, bool Written)? Mover => Folder.Length == 0 ? null : (Folder, TriforceFiles.ListName, true);

    new IEnumerable<string> Users => Enumerable.Range(1, TriforceFiles.Count).Select(n => TriforceFiles.RootOf(Folder, n));

    public override string TemporaryFolder => Path.Combine(UserRoot, "temp");

    public override IReadOnlyList<string> Backups => Users.Select(u => Path.Combine(u, "save-backup")).ToList();

    public override string LogFolder => Folder;

    public override IReadOnlyList<string> Mods => new[] { Path.Combine(Folder, "mods") };

    public override string Options => Path.Combine(Folder, $"{Port.Stem}_options.ini");

    public override IReadOnlyList<string> OptionRoots => Users.ToList();

    public override string? Language => LanguageFile(Folder);
}

public sealed class UserPlace : PortPlace
{
    public UserPlace(Port port, string folder) : base(port, folder)
    {
    }

    string? Moved => Users.TryGetValue(Port.Name, out var user) && user.Length > 0 ? Path.GetFullPath(user, Path.GetFullPath(Folder)) : null;

    IReadOnlyList<string> Everywhere
    {
        get
        {
            var users = new List<string> { Path.Combine(Folder, "user") };
            if (Port.Name == "HeyListen")
            {
                users.Add(Path.Combine(Folder, "recompdata"));
                if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Folder))) is { } above)
                    users.Add(Path.Combine(above, "recompdata"));
            }
            return users;
        }
    }

    public override string UserRoot => Moved ?? Freshest(Everywhere);

    IEnumerable<string> All => Moved is { } moved ? Everywhere.Prepend(moved) : Everywhere;

    public override IReadOnlyList<string> SaveRoots => Whole(All.Select(u => Path.Combine(u, "save")));

    public override string TemporaryFolder => Path.Combine(UserRoot, "temp");

    public override IReadOnlyList<string> Backups => Port.Name switch
    {
        "Hookshot" => new[] { Path.Combine(LocalData("Hookshot"), "save-backups") },
        "Ocarina Reborn" => new[] { Path.Combine(LocalData("Ocarina Reborn"), "GameSaveBackups") },
        _ => Array.Empty<string>()
    };

    public override string LogFolder => Folder;

    public override IReadOnlyList<string> Mods => Whole(new[] { Path.Combine(Folder, "mods"), Path.Combine(Port.Bin(Folder), "mods") });

    public override string Options => Path.Combine(Folder, $"{Port.Stem}_options.ini");

    public override IReadOnlyList<string> OptionRoots => Whole(All);

    public override string? Language => LanguageFile(Folder);
}

public sealed partial class ProfilePlace : PortPlace
{
    const int HeadLines = 200;
    static readonly object Lock = new();
    static readonly Dictionary<string, (DateTime Created, string? Saves)> Named = new(StringComparer.OrdinalIgnoreCase);

    public ProfilePlace(Port port, string folder) : base(port, folder)
    {
    }

    IReadOnlyList<string> Everywhere
    {
        get
        {
            var game = Path.GetFullPath(Folder);
            var saves = new List<string>();
            for (var dir = game; dir is not null; dir = Path.GetDirectoryName(dir))
            {
                var profiles = Path.Combine(dir, "profiles");
                if (!Directory.Exists(Path.Combine(dir, "versions")) || !Directory.Exists(profiles))
                    continue;
                try
                {
                    saves.AddRange(Directory.EnumerateDirectories(profiles).Select(p => Path.Combine(p, "saves")));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
                break;
            }
            saves.Add(Path.GetFullPath(Path.Combine(game, "..", "..", "profile", "saves")));
            saves.Add(Path.Combine(game, "user"));
            saves.Add(Data(Port.Launcher!));
            return Whole(saves);
        }
    }

    public override string UserRoot => NamedByLog() ?? Freshest(Everywhere);

    string? Profile =>
        string.Equals(Path.GetFileName(UserRoot), "saves", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(UserRoot) : null;

    public override IReadOnlyList<string> SaveRoots =>
        Whole((NamedByLog() is { } named ? Everywhere.Prepend(named) : Everywhere).Select(s => Path.Combine(s, "save")));

    public override string TemporaryFolder =>
        Port.Name == "Project ReLink" || Profile is null ? Path.Combine(Data(Port.Launcher!), "temp") : Path.Combine(Profile, "user", "temp");

    public override IReadOnlyList<string> Backups => Array.Empty<string>();

    public override string LogFolder => Path.Combine(Folder, "diagnostics", "logs");

    public override (string Folder, string Names, bool Written)? Mover => (LogFolder, $"{Port.Stem}_log*.txt", false);

    public override IReadOnlyList<string> Mods => Profile is { } profile ? new[] { Path.Combine(profile, "mods") } : Array.Empty<string>();

    public override string Options => Path.Combine(Profile ?? Folder, "settings", "settings.toml");

    public override IReadOnlyList<string> OptionRoots => SaveRoots.Select(s => Path.GetDirectoryName(s)!).ToList();

    public override string? Language =>
        Settings().TryGetValue("system/interface/game_language", out var code) && code.Length > 0 ? code : LanguageFile(Folder);

    string? NamedByLog()
    {
        for (var number = 0; number <= OlderLogs; number++)
            if (SavesIn(Log(number)) is { } saves && Directory.Exists(saves))
                return saves;
        return null;
    }

    static string? SavesIn(string log)
    {
        try
        {
            if (!File.Exists(log))
                return null;
            var created = File.GetCreationTimeUtc(log);
            lock (Lock)
                if (Named.TryGetValue(log, out var known) && known.Created == created && known.Saves is not null)
                    return known.Saves;
            string? saves = null;
            using (var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                for (var n = 0; n < HeadLines && saves is null && reader.ReadLine() is { } line; n++)
                    if (Kept().Match(line) is { Success: true } kept && kept.Groups[2].Value != "a mod's save profile")
                        saves = Path.TrimEndingDirectorySeparator(Port.Plain(kept.Groups[1].Value));
            lock (Lock)
                Named[log] = (created, saves);
            return saves;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^\[[^\]]*\] fs: the saves are kept in (.+) \(([^()]*)\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Kept();
}
