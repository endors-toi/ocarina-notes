using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public enum PhotoState
{
    Loading,
    Ready,
    Missing
}

public sealed class PhotoCache : IDisposable
{
    const int Kept = 48;
    const int Readers = 2;
    const int Step = 64;

    sealed record Key(string Upload, DateTime Edited, int Width, bool Art);

    sealed class Slot
    {
        public Bitmap? Image;
        public bool Missing;
    }

    readonly Uploads _uploads;
    readonly StudioArt _studio;
    readonly Logger _log;
    readonly Control _owner;
    readonly TaskScheduler _ui;
    readonly Dictionary<Key, Slot> _slots = new();
    readonly LinkedList<Key> _order = new();
    readonly LinkedList<(Key Key, RecordEntry Entry)> _pending = new();
    readonly HashSet<Key> _working = new();
    int _readers;
    bool _closed;

    public event Action? Ready;

    public PhotoCache(Uploads uploads, StudioArt studio, Logger log, Control owner)
    {
        _uploads = uploads;
        _studio = studio;
        _log = log;
        _owner = owner;
        _ui = TaskScheduler.FromCurrentSynchronizationContext();
    }

    public static int Quantize(int width) => Math.Max(Step, (width + Step - 1) / Step * Step);

    public Bitmap? Get(RecordEntry entry, int width, out PhotoState state)
    {
        state = PhotoState.Missing;
        if (_closed || entry.Upload is not { } upload || width <= 0)
            return null;
        var key = new Key(upload, Edited(upload), Quantize(width), _studio.Current is not null);
        if (_slots.TryGetValue(key, out var slot))
        {
            _order.Remove(key);
            _order.AddFirst(key);
            state = slot.Missing ? PhotoState.Missing : PhotoState.Ready;
            return slot.Image;
        }
        state = PhotoState.Loading;
        if (!_working.Contains(key))
        {
            var queued = _pending.FirstOrDefault(p => p.Key == key);
            if (queued.Key is not null)
                _pending.Remove(queued);
            _pending.AddFirst((key, entry));
            Pump();
        }
        return null;
    }

    public void Forget(string upload)
    {
        foreach (var key in _slots.Keys.Where(k => k.Upload == upload).ToList())
            Drop(key);
    }

    static DateTime Edited(string upload)
    {
        try
        {
            var path = StudioEdit.PathOf(upload);
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    void Pump()
    {
        while (!_closed && _readers < Readers && _pending.First is { } next)
        {
            _pending.RemoveFirst();
            var (key, entry) = next.Value;
            if (_slots.ContainsKey(key) || !_working.Add(key))
                continue;
            _readers++;
            var file = _uploads.Find(key.Upload)?.File;
            Task.Run(() => Read(file, key.Width, key.Edited != DateTime.MinValue && key.Art)).ContinueWith(read =>
            {
                _readers--;
                _working.Remove(key);
                if (_closed || _owner.IsDisposed)
                {
                    if (read.IsCompletedSuccessfully)
                    {
                        read.Result.Shot?.Dispose();
                        read.Result.Scaled?.Dispose();
                    }
                    return;
                }
                try
                {
                    Finish(key, entry, read.IsCompletedSuccessfully ? read.Result : (null, null));
                }
                catch (Exception e)
                {
                    _log.Write($"Photos: {key.Upload} could not be shown: {e.GetType().Name}: {e.Message}");
                    Store(key, null);
                }
                Pump();
                Ready?.Invoke();
            }, _ui);
        }
    }

    void Finish(Key key, RecordEntry entry, (Bitmap? Shot, Bitmap? Scaled) read)
    {
        var (shot, image) = read;
        if (shot is not null)
        {
            var art = _studio.Current;
            var decorated = art is null ? null : RecordPhoto.Decorated(entry, shot, art, _log);
            shot.Dispose();
            if (decorated is not null)
            {
                image?.Dispose();
                image = Scale(decorated, key.Width);
                decorated.Dispose();
            }
        }
        Store(key, image);
    }

    static (Bitmap? Shot, Bitmap? Scaled) Read(string? file, int width, bool decorate)
    {
        if (file is null || !File.Exists(file) || RecordPhoto.Decode(file) is not { } shot)
            return (null, null);
        var scaled = Scale(shot, width);
        if (decorate)
            return (shot, scaled);
        shot.Dispose();
        return (null, scaled);
    }

    public static Bitmap Scale(Bitmap source, int width)
    {
        var height = Math.Max(1, (int)Math.Round(source.Height * width / (double)source.Width));
        var scaled = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(scaled);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        return scaled;
    }

    void Store(Key key, Bitmap? image)
    {
        if (_slots.ContainsKey(key))
        {
            image?.Dispose();
            return;
        }
        _slots[key] = new Slot { Image = image, Missing = image is null };
        _order.AddFirst(key);
        while (_order.Count > Kept && _order.Last is { } oldest)
            Drop(oldest.Value);
    }

    void Drop(Key key)
    {
        _order.Remove(key);
        if (_slots.Remove(key, out var slot))
            slot.Image?.Dispose();
    }

    public void Dispose()
    {
        _closed = true;
        _pending.Clear();
        foreach (var slot in _slots.Values)
            slot.Image?.Dispose();
        _slots.Clear();
        _order.Clear();
    }
}
