using System.Reflection;

namespace OcarinaNotes;

public sealed class Logger
{
    const long RotateAt = 4L * 1024 * 1024;

    readonly string _path;
    readonly object _lock = new();

    public Logger(string path, string previous)
    {
        _path = path;
        try
        {
            var file = new FileInfo(path);
            if (file.Exists && file.Length >= RotateAt)
                File.Move(path, previous, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        Write($"==== Ocarina Notes {version} started, process {Environment.ProcessId}, data in {DataDir.Root} ====");
    }

    public string Path => _path;

    public void Write(string message)
    {
        lock (_lock)
        {
            try
            {
                File.AppendAllText(_path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
