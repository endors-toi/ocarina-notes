namespace OcarinaNotes;

public sealed class PhotoAutoDecorate
{
    static readonly TimeSpan EntryWait = TimeSpan.FromSeconds(5);

    readonly Config _config;
    readonly Logger _log;
    readonly Standin _standin;
    readonly MessageNames _names;
    readonly SaveTotals _totals;
    readonly Func<bool> _quitting;

    public PhotoAutoDecorate(Config config, Logger log, Standin standin, MessageNames names, SaveTotals totals, Func<bool> quitting)
    {
        _config = config;
        _log = log;
        _standin = standin;
        _names = names;
        _totals = totals;
        _quitting = quitting;
    }

    public event Action? Decorated;

    public async void Arrived(KeptUpload upload)
    {
        if (UploadKind.Of(upload) != UploadType.Image || (!_config.AutoDecorateMilestones && !_config.AutoDecorateNpcs))
            return;
        RecordEntry? entry = null;
        try
        {
            entry = await EntryFor(upload.Id);
        }
        catch (Exception e)
        {
            _log.Write($"Could not name the screenshot {upload.Id}: {e.Message}");
        }
        if (_quitting())
            return;
        if (entry is { Kind: EntryKind.Milestone } && _config.AutoDecorateMilestones)
            await Decorate(upload, entry);
        else if (entry is { Kind: EntryKind.Photo, Type: "discover_npc" } && _config.AutoDecorateNpcs)
            await Decorate(upload, entry);
    }

    async Task Decorate(KeptUpload upload, RecordEntry entry)
    {
        try
        {
            if (await Task.Run(() => StudioAuto.Decorate(upload, entry, _names)) is not { } made)
                return;
            _log.Write($"Studio: auto-decorated {upload.Id} ({entry.Text}) with {made}");
            Decorated?.Invoke();
        }
        catch (Exception e)
        {
            _log.Write($"Studio: could not auto-decorate {upload.Id}: {e.GetType().Name}: {e.Message}");
        }
    }

    public async Task<int> All()
    {
        var milestones = _config.AutoDecorateMilestones;
        var npcs = _config.AutoDecorateNpcs;
        var made = await Task.Run(() =>
        {
            var count = 0;
            foreach (var document in _standin.Documents.List())
            {
                if (document.Upload is not { } id || TodaysRecord.Entry(document, _names) is not { } entry)
                    continue;
                if (entry.Kind == EntryKind.Milestone ? !milestones : entry is not { Kind: EntryKind.Photo, Type: "discover_npc" } || !npcs)
                    continue;
                if (_standin.Uploads.Find(id) is not { } upload || UploadKind.Of(upload) != UploadType.Image)
                    continue;
                try
                {
                    if (StudioAuto.Decorate(upload, entry, _names) is not { } how)
                        continue;
                    _log.Write($"Studio: decorated {upload.Id} ({entry.Text}) with {how}");
                    count++;
                }
                catch (Exception e)
                {
                    _log.Write($"Studio: could not decorate {upload.Id}: {e.GetType().Name}: {e.Message}");
                }
            }
            return count;
        });
        if (made > 0)
            Decorated?.Invoke();
        return made;
    }

    async Task<RecordEntry?> EntryFor(string upload)
    {
        var found = new TaskCompletionSource<RecordEntry?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(IReadOnlyList<StoredDocument> documents)
        {
            foreach (var document in documents)
                if (document.Upload == upload && TodaysRecord.Entry(document, _names, _totals.Log(), TodaysRecord.FirstPhoto(_standin.Documents)) is { } entry)
                    found.TrySetResult(entry);
        }
        _standin.Documents.Changed += Changed;
        try
        {
            await Task.Run(() => Changed(_standin.Documents.List().Where(d => d.Upload == upload).ToList()));
            var done = await Task.WhenAny(found.Task, Task.Delay(EntryWait));
            return done == found.Task ? await found.Task : null;
        }
        finally
        {
            _standin.Documents.Changed -= Changed;
        }
    }
}
