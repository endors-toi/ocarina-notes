using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OcarinaNotes;

public sealed record FileRecord(string Name, long Size, string Sha256);

public sealed class Manifest
{
    public string InstallPath { get; set; } = "";
    public string Port { get; set; } = "Triforce";
    public DateTime InstalledAt { get; set; }
    public List<FileRecord> Files { get; set; } = new();
    public List<FileRecord> Added { get; set; } = new();
    public List<string> AddedFolders { get; set; } = new();
    public DateTime? UninstalledAt { get; set; }
    public string? Result { get; set; }

    [JsonIgnore]
    public string FilePath { get; set; } = "";

    [JsonIgnore]
    public string Folder => Path.GetFullPath(Path.Combine(DataDir.Root, InstallPath)).TrimEnd('\\');

    public static string PathOf(string folder)
    {
        var full = Path.GetFullPath(folder).TrimEnd('\\');
        return Installation.GameFolder is { } game && string.Equals(full, Path.GetFullPath(game).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(DataDir.Root, full)
            : full;
    }

    [JsonIgnore]
    public bool Installed => UninstalledAt is null;

    static int _changes;

    public static int Changes => Volatile.Read(ref _changes);

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static List<Manifest> Latest()
    {
        var latest = new Dictionary<string, Manifest>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(DataDir.Manifests))
            return new();
        foreach (var path in Directory.EnumerateFiles(DataDir.Manifests, "*.json"))
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path));
            if (manifest is null)
                continue;
            manifest.FilePath = path;
            var key = manifest.Folder;
            if (!latest.TryGetValue(key, out var known) || manifest.InstalledAt > known.InstalledAt)
                latest[key] = manifest;
        }
        return latest.Values.ToList();
    }

    public static Manifest? Latest(string folder) =>
        folder == "" ? null : Latest().FirstOrDefault(m => string.Equals(m.Folder, Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    public void Save()
    {
        if (FilePath == "")
        {
            var name = $"install-{InstalledAt:yyyyMMdd-HHmmss}";
            FilePath = Path.Combine(DataDir.Manifests, $"{name}.json");
            for (var n = 2; File.Exists(FilePath); n++)
                FilePath = Path.Combine(DataDir.Manifests, $"{name}-{n}.json");
        }
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        Interlocked.Increment(ref _changes);
    }

    public void Discard()
    {
        if (FilePath != "" && File.Exists(FilePath))
            File.Delete(FilePath);
        Interlocked.Increment(ref _changes);
    }

    public FileRecord? AddedFile(string name) =>
        Added.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    public void SetAdded(FileRecord record)
    {
        Added.RemoveAll(f => string.Equals(f.Name, record.Name, StringComparison.OrdinalIgnoreCase));
        Added.Add(record);
    }

    public static FileRecord Hash(string root, string path)
    {
        using var stream = File.OpenRead(path);
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        return new FileRecord(Path.GetRelativePath(root, path), stream.Length, hash);
    }

    public static FileRecord Hash(string name, byte[] bytes) =>
        new(name, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));

    public static List<FileRecord> HashFolder(string root, Func<string, bool> skip, bool recursive = true) =>
        Directory.EnumerateFiles(root, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(path => recursive || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Where(path => !skip(Path.GetRelativePath(root, path)))
            .Select(path => Hash(root, path))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
