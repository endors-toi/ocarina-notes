using System.Globalization;

namespace OcarinaNotes;

public sealed record FolderSize(long Bytes, int Files)
{
    public string Text => $"{CaptureKeeper.Megabytes(Bytes)} MB in {Files} file{(Files == 1 ? "" : "s")}";
}

public sealed class CaptureKeeper : IDisposable
{
    static readonly TimeSpan Every = TimeSpan.FromHours(1);
    static readonly string[] Patterns = { "session-*.jsonl", "angel-*.jsonl" };
    const long Megabyte = 1024 * 1024;

    readonly Logger _log;
    readonly string _folder;
    readonly Func<IReadOnlyCollection<string>> _open;
    readonly Func<(int Days, int Megabytes)> _limits;
    readonly object _lock = new();
    System.Threading.Timer? _timer;

    public CaptureKeeper(Logger log, string folder, Func<IReadOnlyCollection<string>> open, Func<(int Days, int Megabytes)> limits)
    {
        _log = log;
        _folder = folder;
        _open = open;
        _limits = limits;
    }

    public event Action? Pruned;

    public void Start() => _timer ??= new System.Threading.Timer(_ => Run(), null, TimeSpan.Zero, Every);

    public void RunSoon() => Task.Run(Run);

    public void Run()
    {
        try
        {
            lock (_lock)
                Prune(DateTime.Now);
        }
        catch (Exception e)
        {
            _log.Write($"Captures: the pass failed and left the files: {e.GetType().Name}: {e.Message}");
        }
        try
        {
            Pruned?.Invoke();
        }
        catch (Exception e)
        {
            _log.Write($"Captures: a view could not take the pruned files in: {e.GetType().Name}: {e.Message}");
        }
    }

    public FolderSize Measure() => Measure(_folder);

    public static FolderSize Measure(string folder)
    {
        try
        {
            var files = new DirectoryInfo(folder).GetFiles();
            return new FolderSize(files.Sum(f => f.Length), files.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new FolderSize(0, 0);
        }
    }

    internal void Prune(DateTime at)
    {
        var (days, megabytes) = _limits();
        if (days <= 0 && megabytes <= 0)
            return;
        var open = _open().Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folder = new DirectoryInfo(_folder);
        if (!folder.Exists)
            return;
        var files = Patterns
            .SelectMany(p => folder.GetFiles(p))
            .Select(f => (File: f, f.Length, Written: f.LastWriteTime))
            .ToList();
        var candidates = files
            .Where(f => !open.Contains(Path.GetFullPath(f.File.FullName)))
            .OrderBy(f => f.Written)
            .ToList();
        var total = files.Sum(f => f.Length);
        int aged = 0, sized = 0, failed = 0;
        long deleted = 0;
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (days > 0)
        {
            var before = at.AddDays(-days);
            foreach (var file in candidates.Where(f => f.Written < before))
            {
                tried.Add(file.File.FullName);
                if (!Delete(file.File))
                {
                    failed++;
                    continue;
                }
                aged++;
                deleted += file.Length;
                total -= file.Length;
            }
        }
        if (megabytes > 0)
        {
            var limit = megabytes * Megabyte;
            foreach (var file in candidates)
            {
                if (total <= limit)
                    break;
                if (!tried.Add(file.File.FullName))
                    continue;
                if (!Delete(file.File))
                {
                    failed++;
                    continue;
                }
                sized++;
                deleted += file.Length;
                total -= file.Length;
            }
        }
        if (aged + sized + failed == 0)
            return;
        var reasons = new List<string>();
        if (days > 0)
            reasons.Add($"{aged} older than {days} day{(days == 1 ? "" : "s")}");
        if (megabytes > 0)
            reasons.Add($"{sized} over the {Limit(megabytes)} limit");
        var why = string.Join(", ", reasons) + (failed > 0 ? $"; {failed} could not be deleted" : "");
        var left = Measure();
        _log.Write($"Captures: deleted {aged + sized} file(s), {Megabytes(deleted)} MB ({why}); the folder now holds {Megabytes(left.Bytes)} MB in {left.Files} file(s)");
    }

    static bool Delete(FileInfo file)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string Megabytes(long bytes)
    {
        var mb = bytes / (double)Megabyte;
        return mb.ToString(mb >= 10 || mb == 0 ? "#,0" : "0.#", CultureInfo.InvariantCulture);
    }

    public static string Limit(int megabytes) => megabytes >= 1024 && megabytes % 1024 == 0
        ? $"{megabytes / 1024} GB"
        : megabytes >= 1024 ? $"{(megabytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} GB" : $"{megabytes} MB";

    public void Dispose() => _timer?.Dispose();
}
