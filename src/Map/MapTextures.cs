using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed record MapArt(Bitmap Bitmap, Rectangle Opaque);

public sealed class MapTextures : IDisposable
{
    const int Readers = 2;
    const string LinkIcon = "MapIconPlayer_01";

    public sealed class Slot
    {
        public MapArt? Art { get; internal set; }
        internal byte[]? Packed { get; set; }
        internal Rectangle Opaque { get; set; }
        public bool Failed { get; internal set; }
        internal bool Wanted { get; set; }
    }

    readonly MapCatalog _maps;
    readonly int _kept;
    readonly SynchronizationContext _ui;
    readonly Action _arrived;
    readonly Func<MapArt, bool> _showing;
    readonly Dictionary<string, Slot> _textures = new(StringComparer.Ordinal);
    readonly LinkedList<string> _textureOrder = new();
    readonly LinkedList<(string Folder, string Name)> _pending = new();
    int _readers;
    bool _closed;
    DateTime _readStarted;
    int _readCount;
    long _readBytes;
    (MapCatalogData Data, int Age)? _preloaded;

    public MapTextures(MapCatalog maps, int kept, SynchronizationContext ui, Action arrived, Func<MapArt, bool> showing)
    {
        _maps = maps;
        _kept = kept;
        _ui = ui;
        _arrived = arrived;
        _showing = showing;
    }

    public Slot Texture(string folder, string name)
    {
        if (!_textures.TryGetValue(name, out var slot))
            _textures[name] = slot = new Slot();
        if (slot.Art is null && slot.Packed is not null)
        {
            try
            {
                slot.Art = Unpack(slot.Packed, slot.Opaque);
            }
            catch (Exception e)
            {
                _maps.Log($"Maps: {name} could not be unpacked, the map shows no art: {e.GetType().Name}: {e.Message}");
                slot.Packed = null;
                slot.Failed = true;
            }
        }
        if (slot.Art is not null)
        {
            _textureOrder.Remove(name);
            _textureOrder.AddFirst(name);
            Evict();
        }
        else if (!slot.Failed)
        {
            slot.Wanted = true;
            Want(folder, name, true);
        }
        return slot;
    }

    public void Preload(MapCatalogData data, int age)
    {
        if (_preloaded == (data, age))
            return;
        _preloaded = (data, age);
        foreach (var area in data.Areas.Where(a => !a.ListOnly && !a.IsDungeon))
            if (area.Ages.TryGetValue(age, out var texture) || area.Ages.Count > 0 && area.Ages.TryGetValue(area.Ages.Keys.Min(), out texture))
                Want(area.Folder, texture, false);
        foreach (var area in data.Areas.Where(a => a.IsDungeon))
            foreach (var floor in area.Floors)
                if (floor.Texture is { } texture)
                    Want(area.Folder, texture, false);
    }

    void Want(string folder, string name, bool first)
    {
        if (_textures.TryGetValue(name, out var slot) && (slot.Packed is not null || slot.Art is not null || slot.Failed))
            return;
        lock (_pending)
        {
            var node = _pending.First;
            while (node is not null && node.Value.Name != name)
                node = node.Next;
            if (node is not null)
            {
                if (!first)
                    return;
                _pending.Remove(node);
            }
            if (first)
                _pending.AddFirst((folder, name));
            else
                _pending.AddLast((folder, name));
            if (_readers == 0)
            {
                _readStarted = DateTime.Now;
                _readCount = 0;
                _readBytes = 0;
            }
            if (_readers >= Readers)
                return;
            _readers++;
        }
        new Thread(ReadTextures) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Map textures" }.Start();
    }

    void ReadTextures()
    {
        while (true)
        {
            (string Folder, string Name) next;
            lock (_pending)
            {
                if (_closed || _pending.First is null)
                {
                    _readers--;
                    if (!_closed && _readers == 0 && _readCount > 0)
                    {
                        _maps.Log($"Maps: {_readCount} map texture(s) read and kept in {(DateTime.Now - _readStarted).TotalSeconds:0.0} s, {_readBytes / 1048576.0:0} MB packed");
                        MemoryTrim.Soon();
                    }
                    return;
                }
                next = _pending.First.Value;
                _pending.RemoveFirst();
            }
            MapArt? art = null;
            byte[]? packed = null;
            try
            {
                art = ToArt(_maps.ReadTexture(next.Folder, next.Name, false));
                packed = Pack(art.Bitmap);
            }
            catch (Exception e)
            {
                _maps.Log($"Maps: {next.Name} could not be read or decoded, the map shows no art: {e.GetType().Name}: {e.Message}");
            }
            lock (_pending)
            {
                if (packed is not null)
                {
                    _readCount++;
                    _readBytes += packed.Length;
                }
            }
            try
            {
                _ui.Post(_ => Store(next.Name, art, packed), null);
            }
            catch (InvalidOperationException)
            {
                art?.Bitmap.Dispose();
                lock (_pending)
                {
                    _readers--;
                    return;
                }
            }
        }
    }

    void Store(string name, MapArt? art, byte[]? packed)
    {
        if (_closed)
        {
            art?.Bitmap.Dispose();
            return;
        }
        if (!_textures.TryGetValue(name, out var slot))
            _textures[name] = slot = new Slot();
        if (art is null || packed is null)
        {
            art?.Bitmap.Dispose();
            slot.Failed = true;
        }
        else
        {
            slot.Packed = packed;
            slot.Opaque = art.Opaque;
            if (slot.Wanted && slot.Art is null)
            {
                slot.Art = art;
                _textureOrder.Remove(name);
                _textureOrder.AddFirst(name);
                Evict();
            }
            else
                art.Bitmap.Dispose();
        }
        if (slot.Wanted)
        {
            slot.Wanted = false;
            _arrived();
        }
    }

    static byte[] Pack(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    static MapArt Unpack(byte[] packed, Rectangle opaque)
    {
        using var stream = new MemoryStream(packed);
        using var image = Image.FromStream(stream);
        return new MapArt(new Bitmap(image), opaque);
    }

    public void LoadLinkIcon(Action<Bitmap> use)
    {
        _ = Task.Run(() =>
        {
            Bitmap? link = null;
            try
            {
                link = ToArt(_maps.ReadIcons(new[] { LinkIcon })[LinkIcon]).Bitmap;
            }
            catch (Exception e)
            {
                _maps.Log($"Maps: the game's map icons could not be read, Link is drawn as a plain arrow: {e.GetType().Name}: {e.Message}");
            }
            if (link is null)
                return;
            try
            {
                _ui.Post(_ =>
                {
                    if (_closed)
                        link.Dispose();
                    else
                        use(link);
                }, null);
            }
            catch (InvalidOperationException)
            {
                link.Dispose();
            }
        });
    }

    void Evict()
    {
        var node = _textureOrder.Last;
        while (_textureOrder.Count > _kept && node is not null)
        {
            var previous = node.Previous;
            var slot = _textures[node.Value];
            if (slot.Art is null || !_showing(slot.Art) && slot.Packed is not null)
            {
                slot.Art?.Bitmap.Dispose();
                slot.Art = null;
                _textureOrder.Remove(node);
            }
            node = previous;
        }
    }

    static MapArt ToArt(DecodedTexture texture)
    {
        var (width, height, rgba) = (texture.Width, texture.Height, texture.Rgba);
        var bgra = new byte[rgba.Length];
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = rgba[i + 3];
                if (rgba[i + 3] == 0)
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var locked = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(bgra, y * width * 4, locked.Scan0 + y * locked.Stride, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }
        var opaque = right < 0 ? new Rectangle(0, 0, width, height) : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        return new MapArt(bitmap, opaque);
    }

    public void Dispose()
    {
        lock (_pending)
        {
            _closed = true;
            _pending.Clear();
        }
        foreach (var slot in _textures.Values)
            slot.Art?.Bitmap.Dispose();
        _textures.Clear();
    }
}
