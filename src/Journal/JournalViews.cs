namespace OcarinaNotes;

public sealed record JournalPageInfo(JournalPage Page, string Title, string? Row, string? Icon, Func<JournalForm, JournalPageView> Make)
{
    public bool Offered { get; init; } = true;
    public bool Starts { get; init; }
    public bool Muted { get; init; }
}

public static class JournalViews
{
    public static IReadOnlyList<JournalPageInfo> All { get; } = new JournalPageInfo[]
    {
        new(JournalPage.Overview, "Overview", "Overview", KitArt.OverviewIcon, j => new OverviewView(j.App.Sync, j.App.Gossip, j.App.Names, j.App.Scenes, j.App.Maps, j.App.Config, j.App.SaveConfig, j.Studio, j.Cache, j.App.Play, j.App.Totals, j.App.Quiz, j.App.Figures, j.App.Log, (p, s) => j.Navigate(p, s))) { Starts = true },
        new(JournalPage.Map, "Map", "Map", KitArt.MapIcon, j => new MapView(j.App.Sync, j.App.Names, j.App.Scenes, j.App.Maps, j.App.Config, j.App.SaveConfig)) { Starts = true },
        new(JournalPage.Timeline, "Timeline", "Timeline", KitArt.RecordIcon, j => new TimelineView(j.App.Uploads, j.Studio, j.Cache, j.App.Config, j.App.SaveConfig, j.App.Log, (p, s) => j.Navigate(p, s))) { Starts = true },
        new(JournalPage.PlayData, "My Play Data", "My Play Data", KitArt.PlayDataIcon, j => new PlayDataView(j.Studio, j.App.Sync, j.App.Names, j.App.History, j.App.Play, j.App.Totals, j.App.Maps, j.App.Config, j.App.SaveConfig, j.App.Log, (p, s) => j.Navigate(p, s))) { Starts = true },
        new(JournalPage.World, WorldView.Title, WorldView.Title, KitArt.GlobalIcon, j => new WorldView(WorldSection.Heroes, null, j.App.World, j.App.Names, j.App.Sync, j.Studio, j.App.Config, j.App.SaveConfig, p => j.Navigate(p), j.App.Log)),
        new(JournalPage.Hall, "Hall of Fallen Foes", "Hall of Fallen Foes", KitArt.FoesIcon, j => new HallView(j.App.Sync, j.App.World, j.App.Names, j.Studio, j.App.Config, j.App.SaveConfig, p => j.Navigate(p), j.App.Log)) { Starts = true },
        new(JournalPage.Threads, "Threads of Time", "Threads of Time", KitArt.ThreadsIcon, j => new ThreadsView(j.App.Sync, j.App.Names, j.App.Config, j.App.Log)) { Starts = true },
        new(JournalPage.Studio, "Photo Studio", "Photo Studio", KitArt.StudioIcon, j => new StudioView(j.App.Uploads, j.Studio, j.Cache, j.App.Config, j.App.SaveConfig, j.App.Log)) { Starts = true },
        new(JournalPage.Gossip, "Gossip Quests", "Gossip Quests", KitArt.GossipIcon, j => new GossipView(j.App.Sync, j.App.Gossip, j.App.Store, j.App.Maps, j.Studio, j.Cache, j.Watch, j.App.Config, j.App.Log)) { Starts = true },
        new(JournalPage.Ocarina, "Play Ocarina", "Play Ocarina", KitArt.OcarinaIcon, j => new OcarinaView(j.App.Sync, j.App.Store, j.App.Uploads, j.App.Names, j.Studio, j.App.Config, j.App.SaveConfig, j.App.Sound, j.App.Compositions, j.App.Log, j.App.Jukebox)) { Starts = true },
        new(JournalPage.Jukebox, "Jukebox", "Jukebox", KitArt.JukeboxIcon, j => new JukeboxView(Offered(j.App.Jukebox), Offered(j.App.JukeboxArt), j.App.GameAudio, j.App.Maps, j.App.Names, j.Studio, j.App.Config, j.App.SaveConfig, j.App.Log)) { Offered = Features.Jukebox, Starts = true },
        new(JournalPage.Quiz, "ZELDA Quiz", "ZELDA Quiz", KitArt.QuizIcon, j => new QuizView(j.App.Quiz, j.App.Store, j.Studio, j.App.Maps, j.App.Uploads, j.App.Config)) { Starts = true },
        new(JournalPage.Amiibo, "Amiibo Cards", "amiibo", KitArt.AmiiboIcon, j => new AmiiboView(j.App.Amiibo, j.App.Figures, j.App.Store, j.Studio, j.App.Config, j.App.SaveConfig, j.App.Log)) { Starts = true },
#if DEBUG
        new(JournalPage.Bench, "Bench", "Bench", KitArt.JukeboxIcon, j => new BenchView(Offered(j.App.Jukebox), j.App.Log)) { Offered = Features.Jukebox, Muted = true },
#endif
        new(JournalPage.Saves, "Saves", "Saves", KitArt.SavesIcon, j => new SavesView(j.App.Saves, j.App.Data, j.App.Names, j.Studio, j.Switched,
            () => PlayFigures.PlayedAll(j.App.Sync.Game.Totals, j.App.Totals.Log(), j.App.Play.Days(), j.App.Play.Sessions(), j.App.Sync.Game.LoadedAt), j.App.Log, j.App.Notice)),
        new(JournalPage.Playground, Wallet.Holder, null, null, j => new PlaygroundView(j.App.Store, j.Studio, j.App.Names, j.App.Config, j.App.SaveConfig, p => j.Navigate(p), j.App.Log)),
        new(JournalPage.Settings, "Settings", "Settings", null, j => j.Settings()),
    };

    static readonly Dictionary<JournalPage, JournalPageInfo> ByPage = All.ToDictionary(v => v.Page);

    public static JournalPageInfo Of(JournalPage page) => ByPage[page];

    public static string Title(JournalPage page) => ByPage.TryGetValue(page, out var view) ? view.Title : "Overview";

    public static bool Offered(JournalPage page) => ByPage.TryGetValue(page, out var view) && view.Offered;

    static T Offered<T>(T? part) where T : class => part ?? throw new InvalidOperationException("the Jukebox is not offered");
}
