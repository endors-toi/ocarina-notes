namespace OcarinaNotes;

public sealed record Port(string Name, string BinFolder, string ExeName, string RendererName, bool Recursive, string VersionFile, string Exefs)
{
    public static readonly Port[] All =
    {
        new("Triforce", "", "Triforce.exe", "triforce_vk.dll", false, "triforce_version.txt", ".triforce_exefs")
    };

    public static readonly byte[] GameModule = Convert.FromHexString("e0f3ccfaf50065ae4ea01eb5aeb13b1a45da3348000000000000000000000000");

    const int ModuleOffset = 0x40;
    const uint NsoMagic = 0x304F534E;

    public string Bin(string folder) => BinFolder == "" ? folder : Path.Combine(folder, BinFolder);

    public string Exe(string folder) => Path.Combine(Bin(folder), ExeName);

    public string ProcessName => Path.GetFileNameWithoutExtension(ExeName);

    public string Relative(string name) => BinFolder == "" ? name : $"{BinFolder}\\{name}";

    public bool Matches(string folder) =>
        folder != ""
        && File.Exists(Exe(folder))
        && File.Exists(Path.Combine(Bin(folder), RendererName));

    public string? FolderOf(string exe)
    {
        if (!string.Equals(Path.GetFileName(exe), ExeName, StringComparison.OrdinalIgnoreCase))
            return null;
        var dir = Path.GetDirectoryName(exe);
        for (var i = 0; dir is not null && i < 2; i++, dir = Path.GetDirectoryName(dir))
            if (Matches(dir))
                return dir.TrimEnd('\\');
        return null;
    }

    public string? Version(string folder)
    {
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(folder, VersionFile)))
                if (line.StartsWith("version=", StringComparison.Ordinal) && line[8..].Trim() is { Length: > 0 } version)
                    return version;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
        return null;
    }

    public string? OtherGame(string folder) =>
        SameGame(Path.Combine(folder, Exefs, "main")) ? null : $"This {Name} was built from a game version Ocarina Notes doesn't support.";

    static bool SameGame(string main)
    {
        try
        {
            using var stream = new FileStream(main, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> magic = stackalloc byte[4];
            Span<byte> module = stackalloc byte[32];
            if (stream.Read(magic) != magic.Length || BitConverter.ToUInt32(magic) != NsoMagic)
                return false;
            stream.Seek(ModuleOffset, SeekOrigin.Begin);
            return stream.Read(module) == module.Length && module.SequenceEqual(GameModule);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static Port? Detect(string folder) => All.FirstOrDefault(p => p.Matches(folder));

    public static Port ByName(string name) => All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
