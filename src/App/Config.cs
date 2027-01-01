using System.Text.Json;
using System.Text.Json.Serialization;

namespace OcarinaNotes;

public sealed class Config
{
    public string TriforceFolder { get; set; } = "";
    public string OtherPort { get; set; } = "";
    public Dictionary<string, string> PortFolders { get; set; } = new();

    public Dictionary<string, string> PortUsers { get; set; } = new();
    public string LastPort { get; set; } = "";
    public List<string> SetupPorts { get; set; } = new();
    public string GameFiles { get; set; } = "";

    Followed? _followed;

    [JsonIgnore]
    public Port Selected => _followed?.Port ?? Port.Triforce;

    [JsonIgnore]
    public string GameFolder => _followed is { } followed ? followed.Folder : Triforce;

    [JsonIgnore]
    public PortPlace Place => PortPlace.Of(Selected, GameFolder);

    [JsonIgnore]
    public bool OnTriforce => Selected == Port.Triforce;

    [JsonIgnore]
    public string Triforce
    {
        get => Installation.GameFolder ?? TriforceFolder;
        set => TriforceFolder = Installation.GameFolder is null ? value : "";
    }

    [JsonIgnore]
    public bool HasTriforce => Port.Triforce.Matches(Triforce);

    [JsonIgnore]
    public GameSource Files => _files ??= GameFilesOf().Source;

    [JsonIgnore]
    public string? FilesProblem { get; private set; }

    [JsonIgnore]
    public string? FilesFrom { get; private set; }

    public void FilesChanged() => _files = null;

    GameSource? _files;

    (GameSource Source, string? Problem) GameFilesOf()
    {
        FilesProblem = null;
        FilesFrom = null;
        var own = KnownPorts().OrderByDescending(k => k.Port == Selected);
        foreach (var known in own)
            if (known.Port.Matches(known.Folder) && (known.Port == Selected || known.Port.OtherGame(known.Folder) is null)
                && GameSource.Of(known.Port.PackageIn(known.Folder)) is { } found)
            {
                FilesFrom = known.Port.Name;
                return (found, null);
            }
        if (GameFiles.Length > 0)
        {
            var (chosen, problem) = GameSource.Chosen(GameFiles);
            FilesProblem = problem;
            if (chosen is not null)
                return (chosen, null);
        }
        return (GameSource.None, FilesProblem);
    }

    public void Follow(Followed followed)
    {
        _followed = followed;
        _files = null;
    }

    public string FolderOf(Port port) => port == Port.Triforce ? Triforce : PortFolders.GetValueOrDefault(port.Name, "");

    public void SetFolder(Port port, string folder)
    {
        if (port == Port.Triforce)
            Triforce = folder;
        else
            PortFolders = new Dictionary<string, string>(PortFolders) { [port.Name] = folder };
    }

    public void SetUser(Port port, string? user)
    {
        var users = new Dictionary<string, string>(PortUsers);
        if (user is null)
            users.Remove(port.Name);
        else
            users[port.Name] = user;
        PortUsers = users;
        PortPlace.Users = users;
    }

    public IReadOnlyList<Followed> KnownPorts() =>
        Port.All.Select(p => new Followed(p, FolderOf(p))).Where(k => k.Folder.Length > 0).ToList();

    public bool ShortcutStart { get; set; } = false;
    public bool ShortcutDesktop { get; set; } = false;

    public bool Revival { get; set; } = true;
    public int StandinPort { get; set; } = 47443;
    public int PollSeconds { get; set; } = 2;
    public bool Welcomed { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool CheckForUpdates { get; set; } = true;
    public string UpdateFeed { get; set; } = "";
    public bool HideUnvisited { get; set; } = false;
    public bool NoSpoilers { get; set; } = false;
    public bool HideHallUntilEntered { get; set; } = false;
    public bool HideNextSteps { get; set; } = false;
    public bool HideUnlearnedSongs { get; set; } = false;
    public bool QuizReachedOnly { get; set; } = false;

    [JsonIgnore]
    public bool SpoilerMap => NoSpoilers || HideUnvisited;

    [JsonIgnore]
    public bool SpoilerHall => NoSpoilers || HideHallUntilEntered;

    [JsonIgnore]
    public bool SpoilerSteps => NoSpoilers || HideNextSteps;

    [JsonIgnore]
    public bool SpoilerSongs => NoSpoilers || HideUnlearnedSongs;

    [JsonIgnore]
    public bool SpoilerQuiz => NoSpoilers || QuizReachedOnly;

    [JsonIgnore]
    public bool AllSpoilers => HideUnvisited && HideHallUntilEntered && HideNextSteps && HideUnlearnedSongs && QuizReachedOnly;

    public void SetSpoilers(bool on)
    {
        HideUnvisited = on;
        HideHallUntilEntered = on;
        HideNextSteps = on;
        HideUnlearnedSongs = on;
        QuizReachedOnly = on;
        NoSpoilers = on;
    }

    public void SpoilerChanged() => NoSpoilers = AllSpoilers;

    public bool RecordsProbe { get; set; } = false;
    public string StudioFolder { get; set; } = "";
    public bool AutoDecorateMilestones { get; set; } = true;
    public bool AutoDecorateNpcs { get; set; } = true;
    public bool CheatMode { get; set; } = false;
    public bool ConfirmSpending { get; set; } = true;
    public bool GlobalPlayData { get; set; } = false;
    public string GlobalPlayDataName { get; set; } = "";
    public string WorldPages { get; set; } = "";
    public string WorldSubmit { get; set; } = "";

#if DEBUG
    public const string ServicePages = "http://127.0.0.1:8788";
    public const string ServiceSubmit = "http://127.0.0.1:8787";
#else
    public const string ServicePages = "https://ocarina-notes-world.pages.dev";
    public const string ServiceSubmit = "https://ocarina-notes-world.ocarina-notes-world.workers.dev";
#endif

    [JsonIgnore]
    public string WorldPagesAddress => WorldPages.Trim() is { Length: > 0 } pages ? pages : ServicePages;

    [JsonIgnore]
    public string WorldSubmitAddress => WorldSubmit.Trim() is { Length: > 0 } submit ? submit : ServiceSubmit;
    public bool WorldWiden { get; set; } = true;
    public bool HeroesIntroSeen { get; set; } = false;
    public bool PlaygroundBanned { get; set; } = false;
    public int WorldDistance { get; set; } = 10;

    [JsonIgnore]
    public bool WorldOn => GlobalPlayData;
    public string PauseTabScreen { get; set; } = Off;

    public const string Off = "Off";

    [JsonIgnore]
    public TabScreen TabScreen => Features.PauseTab && Enum.TryParse<TabScreen>(PauseTabScreen, out var screen) && Enum.IsDefined(screen) && !int.TryParse(PauseTabScreen, out _) ? screen : TabScreen.None;

    [JsonIgnore]
    public bool PauseTab => TabScreen != TabScreen.None;
    public bool TestControls { get; set; } = false;
    public List<string> TestMods { get; set; } = new();
    public string TestScan { get; set; } = "";
    public string TestTabEnvSet { get; set; } = "";
    public int CapturesDays { get; set; } = 0;
    public int CapturesMegabytes { get; set; } = 5120;
    public string MapPopOutBounds { get; set; } = "";
    public bool MapPopOutPinned { get; set; } = false;
    public bool TimelineNotices { get; set; } = true;
    public bool AmiiboNotices { get; set; } = true;
    public bool JukeboxNotices { get; set; } = true;
    public bool JukeboxMuteGame { get; set; } = true;
    public int JukeboxVolume { get; set; } = 80;
    public string JukeboxView { get; set; } = "WorldMap";
    public string JukeboxPlace { get; set; } = "KokiriForest";
    public string JukeboxSpot { get; set; } = "";
    public string JukeboxAge { get; set; } = "Child";
    public int JukeboxClock { get; set; } = 36000;
    public string JukeboxLink { get; set; } = "Running";
    public int NoticeSeconds { get; set; } = 8;
    public string StartView { get; set; } = nameof(JournalPage.Overview);
    public string LastView { get; set; } = nameof(JournalPage.Overview);
    public string PlayDataPeriod { get; set; } = nameof(PeriodKind.All);
    public bool PlayDataCompare { get; set; } = false;
    public string PlayDataLayer { get; set; } = "Story";
    public string PlayDataFigures { get; set; } = PlayLedger.Days;
    public string OverviewTab { get; set; } = "Actionable";
    public bool RailNarrow { get; set; } = false;
    public bool RecognizeCompositions { get; set; } = false;
    public string RecordingsFolder { get; set; } = "";
    public bool N64Mode { get; set; } = false;
    public List<string> StackedSuits { get; set; } = new();

    public const string LastShown = "Last";

    [JsonIgnore]
    public JournalPage StartPage => PageNamed(StartView == LastShown ? LastView : StartView);

    public static JournalPage PageNamed(string name) =>
        Enum.TryParse<JournalPage>(name, out var page) && Enum.IsDefined(page) && !int.TryParse(name, out _) && JournalViews.Offered(page) ? page : JournalPage.Overview;

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Config Load(string path)
    {
        if (!File.Exists(path))
        {
            var fresh = new Config();
            fresh.Save(path);
            return fresh;
        }
        var text = File.ReadAllText(path);
        var config = JsonSerializer.Deserialize<Config>(text) ?? new Config();
        if (Installation.GameFolder is not null)
            config.TriforceFolder = "";
        PortPlace.Users = config.PortUsers;
        if (JsonSerializer.Serialize(config, Options) != text)
            config.Save(path);
        return config;
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
}
