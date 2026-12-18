namespace OcarinaNotes;

public static class DataDir
{
    public static string Root { get; private set; } = AppContext.BaseDirectory;

    public static void Use(string root) => Root = root;

    public static IReadOnlyList<string> Entries =>
        new[] { Config, Log, PreviousLog, Manifests, Ca, Captures, Proxy, Standin, Notes, Recordings, World }.Select(p => Path.GetFileName(p)!).ToArray();

    public static string Config => Path.Combine(Root, "OcarinaNotes.json");
    public static string Log => Path.Combine(Root, "OcarinaNotes.log");
    public static string PreviousLog => Path.Combine(Root, "OcarinaNotes.1.log");
    public static string Manifests => Path.Combine(Root, "manifests");
    public static string Ca => Path.Combine(Root, "ca");
    public static string CaDer => Path.Combine(Ca, "ca.der");
    public static string CaPfx => Path.Combine(Ca, "ca.pfx");
    public static string Captures => Path.Combine(Root, "captures");
    public static string Proxy => Path.Combine(Root, "proxy");
    public static string ProxyLog => Path.Combine(Proxy, "winhttp.log");
    public static string TabLayoutDocument => Path.Combine(Proxy, "tab-layout.json");
    public static string Standin => Path.Combine(Root, "standin");
    public static string Identity => Path.Combine(Standin, "identity.json");
    public static string SigningKey => Path.Combine(Standin, "token-signing.key");
    public static string Setting => Path.Combine(Standin, "setting.json");
    public static string Notes => Path.Combine(Root, "notes");
    public static string SaveNotes { get; private set; } = Notes;
    public static string Places => Path.Combine(SaveNotes, "places.json");
    public static string Uploads => Path.Combine(SaveNotes, "uploads");
    public static string Documents => Path.Combine(SaveNotes, "documents");
    public static string History => Path.Combine(SaveNotes, "history");
    public static string Studio => Path.Combine(SaveNotes, "studio");
    public static string PlayTime => Path.Combine(SaveNotes, "playtime.json");
    public static string State => Path.Combine(SaveNotes, "state.json");
    public static string Deposits => Path.Combine(SaveNotes, "deposits.jsonl");
    public static string Totals => Path.Combine(SaveNotes, "totals.jsonl");
    public static string ProgressLog => Path.Combine(SaveNotes, "progress.jsonl");
    public static string RecordsLog => Path.Combine(SaveNotes, "records.jsonl");
    public static string Sessions => Path.Combine(SaveNotes, "sessions.json");
    public static string Gossip => Path.Combine(SaveNotes, "gossip.json");
    public static string Quiz => Path.Combine(SaveNotes, "quiz.json");
    public static string Jukebox => Path.Combine(Notes, "jukebox.json");
    public static string Amiibo => Path.Combine(SaveNotes, "amiibo.json");
    public static string Recordings => Path.Combine(Root, "recordings");
    public static string World => Path.Combine(Root, "world");
    public static string WorldIdentity => Path.Combine(World, "identity.json");
    public static string WorldState => Path.Combine(World, "state.json");
    public static string WorldPublished => Path.Combine(World, "published");
    public static string WorldOutbox => Path.Combine(SaveNotes, "world.json");

    public static void Create()
    {
        foreach (var dir in new[] { Manifests, Ca, Captures, Proxy, Standin, Notes })
            Directory.CreateDirectory(dir);
    }

    public static void Pair(string folder)
    {
        SaveNotes = folder;
        foreach (var dir in new[] { SaveNotes, Uploads, Documents, Studio })
            Directory.CreateDirectory(dir);
    }
}
