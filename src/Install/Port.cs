using System.Collections.Concurrent;
using System.Text.Json;

namespace OcarinaNotes;

public enum PortFamily
{
    Triforce,
    User,
    Profile
}

public sealed record GamePackage(string? Nup, string? Romfs, string? Exefs);

public sealed record Port(string Name, PortFamily Family, string Stem, string BinFolder, string ExeName, string RendererName, string Exefs, string? BuildFile = null, string? Launcher = null)
{
    public static readonly Port[] All =
    {
        new("Triforce", PortFamily.Triforce, "triforce", "", "Triforce.exe", "triforce_vk.dll", ".triforce_exefs"),
        new("Hookshot", PortFamily.User, "hookshot", "bin", "hookshot.exe", "hookshot_vk.dll", ".hookshot_exefs"),
        new("HeyListen", PortFamily.User, "hookshot", "", "HeyListen.exe", "hookshot_vk.dll", ".hookshot_exefs"),
        new("Project ReLink", PortFamily.Profile, "relink", "", "relink-game.exe", "relink_vk.dll", "", "relink_build.json", "ReLink"),
        new("Longshot", PortFamily.Profile, "longshot", "", "longshot-game.exe", "longshot_vk.dll", "", "longshot_build.json", "Longshot"),
        new("Ocarina Reborn", PortFamily.User, "ocarina_reborn", "", "ocarina_reborn.exe", "ocarina_reborn_vk.dll", ".ocarina_reborn_exefs")
    };

    public static readonly Port Triforce = All[0];

    static readonly ConcurrentDictionary<string, (DateTime Written, byte[]? Module)> Built = new(StringComparer.OrdinalIgnoreCase);

    public static readonly byte[] GameModule = Convert.FromHexString("e0f3ccfaf50065ae4ea01eb5aeb13b1a45da3348000000000000000000000000");

    const int ModuleOffset = 0x40;
    const uint NsoMagic = 0x304F534E;

    public string VersionFile => $"{Stem}_version.txt";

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

    public string? OtherGame(string folder)
    {
        var built = BuiltFrom(folder);
        if (BuildFile is not null && built is null)
            return $"The game file this {Name} was built from couldn't be read, so its version isn't known.";
        if (built is not null ? built.AsSpan().SequenceEqual(GameModule) : ModuleIn(Path.Combine(folder, Exefs, "main")) is { } own && own.AsSpan().SequenceEqual(GameModule))
            return null;
        return $"This {Name} was built from a game version Ocarina Notes doesn't support.";
    }

    public GamePackage? PackageIn(string folder)
    {
        if (BuildFile is null)
            return new GamePackage(null, Path.Combine(folder, "romfs"), Path.Combine(folder, Exefs));
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Bin(folder), BuildFile)));
            if (!document.RootElement.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object)
                return null;
            if (Text(game, "nup") is { } nup)
                return new GamePackage(Plain(nup), null, null);
            return game.TryGetProperty("folder", out var dump) && dump.ValueKind == JsonValueKind.Object && Text(dump, "romfs") is { } romfs
                ? new GamePackage(null, Plain(romfs), Text(dump, "exefs") is { } exefs ? Plain(exefs) : null)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    static string? Text(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    public static string Plain(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) && path.Length > 6 && path[5] == ':' ? path[4..] : path;

    public byte[]? BuiltFrom(string folder)
    {
        if (BuildFile is null)
            return null;
        try
        {
            var path = Path.Combine(Bin(folder), BuildFile);
            var written = File.GetLastWriteTimeUtc(path);
            if (Built.TryGetValue(path, out var known) && known.Written == written && known.Module is not null)
                return known.Module;
            var package = PackageIn(folder);
            var module = package?.Nup is { } nup ? Nup.GameModule(nup) : package?.Exefs is { } exefs ? ModuleIn(Path.Combine(exefs, "main")) : null;
            Built[path] = (written, module);
            return module;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? FolderIn(string chosen)
    {
        if (chosen.Length == 0)
            return null;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen));
        if (Matches(full))
            return full;
        if (Path.GetDirectoryName(full) is { } above && Matches(above))
            return above;
        if (Launcher is null)
            return null;
        try
        {
            foreach (var versions in new[] { Path.Combine(full, "versions"), full, Path.GetDirectoryName(full) ?? full })
                if (Directory.Exists(versions) && NewestBuild(versions) is { } build)
                    return build;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    string? NewestBuild(string versions) =>
        Directory.EnumerateDirectories(versions).Append(versions)
            .Select(v => Path.Combine(v, "builds"))
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateDirectories)
            .Where(Matches)
            .MaxBy(b => File.GetLastWriteTimeUtc(Exe(b)));

    public string Newest(string folder)
    {
        if (Launcher is null)
            return folder;
        try
        {
            for (var dir = Path.GetDirectoryName(folder); dir is not null; dir = Path.GetDirectoryName(dir))
                if (string.Equals(Path.GetFileName(dir), "versions", StringComparison.OrdinalIgnoreCase))
                    return NewestBuild(dir) ?? folder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return folder;
    }

    static byte[]? ModuleIn(string main)
    {
        try
        {
            using var stream = new FileStream(main, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> magic = stackalloc byte[4];
            var module = new byte[32];
            if (stream.Read(magic) != magic.Length || BitConverter.ToUInt32(magic) != NsoMagic)
                return null;
            stream.Seek(ModuleOffset, SeekOrigin.Begin);
            return stream.Read(module) == module.Length ? module : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public const string NotFound = "The game wasn't found in that folder. Triforce, Longshot, Hookshot, HeyListen, Project ReLink and Ocarina Reborn can be added.";

    public static (Port? Port, string? Folder) In(string chosen) =>
        All.Select(p => (Port: (Port?)p, Folder: p.FolderIn(chosen))).FirstOrDefault(f => f.Folder is not null);

    public static Port? Detect(string folder) => All.FirstOrDefault(p => p.Matches(folder));

    public static Port ByName(string name) => All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
