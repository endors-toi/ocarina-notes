namespace OcarinaNotes;

public abstract class GameSource
{
    public static readonly GameSource None = new NoGameFiles();

    public abstract string Id { get; }

    public abstract string Shown { get; }

    public abstract bool Present { get; }

    public abstract bool Has(string path);

    public abstract byte[] Read(string path);

    public abstract Stream Open(string path);

    public abstract IReadOnlyList<string> List(string folder, bool deep = false);

    public bool Same(GameSource other) => string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase);

    public string At(string path) => $"{Shown}: {Plain(path)}";

    protected static string Plain(string path) => path.Replace('\\', '/').Trim('/');

    public static string Join(params string[] parts) => string.Join('/', parts);

    public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    public static (GameSource? Source, string? Problem) Chosen(string path)
    {
        if (path.EndsWith(".nup", StringComparison.OrdinalIgnoreCase) || File.Exists(path))
            return NupFiles.Load(path);
        foreach (var folder in new[] { path, Path.Combine(path, "romfs") })
            if (new FolderFiles(folder).Present)
                return (new FolderFiles(folder), null);
        return (null, "That folder doesn't hold the game's files: a romfs folder, with Pack and UI inside, has to be there.");
    }

    public static GameSource? Of(GamePackage? package) => package switch
    {
        { Romfs: { } romfs } => new FolderFiles(romfs) is { Present: true } folder ? folder : null,
        { Nup: { } nup } => NupFiles.Load(nup).Source,
        _ => null
    };

    sealed class NoGameFiles : GameSource
    {
        public override string Id => "";

        public override string Shown => "no game files";

        public override bool Present => false;

        public override bool Has(string path) => false;

        public override byte[] Read(string path) => throw Missing(path);

        public override Stream Open(string path) => throw Missing(path);

        public override IReadOnlyList<string> List(string folder, bool deep = false) => Array.Empty<string>();

        static Exception Missing(string path) => new FileNotFoundException($"the game's files are not found, so {Plain(path)} is not read");
    }
}

public sealed class FolderFiles : GameSource
{
    readonly string _root;

    public FolderFiles(string root) => _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public override string Id => _root;

    public override string Shown => _root;

    public override bool Present => File.Exists(Path.Combine(_root, "Pack", "ZsDic.pack.zs"));

    string Full(string path) => Path.Combine(_root, Plain(path).Replace('/', '\\'));

    public override bool Has(string path) => File.Exists(Full(path));

    public override byte[] Read(string path)
    {
        using var stream = Open(path);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public override Stream Open(string path) => new FileStream(Full(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public override IReadOnlyList<string> List(string folder, bool deep = false)
    {
        var full = Full(folder);
        return Directory.Exists(full)
            ? Directory.EnumerateFiles(full, "*", deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Select(f => Path.GetRelativePath(_root, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToList()
            : Array.Empty<string>();
    }
}
