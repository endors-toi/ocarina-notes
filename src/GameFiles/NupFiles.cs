using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public sealed class NupFiles : GameSource
{
    const int LinearUpTo = 48;
    const int Batch = 512;
    const byte Zstd = 1;

    readonly string _path;
    readonly DateTime _written;
    readonly Nup.Index _index;
    readonly object _lock = new();
    readonly Dictionary<string, uint?> _folders = new(StringComparer.Ordinal);

    sealed record Node(uint Name, uint NameLength, long Size, long Offset, long Stored, byte Codec);

    NupFiles(string path, DateTime written, Nup.Index index)
    {
        _path = path;
        _written = written;
        _index = index;
    }

    public static (GameSource? Source, string? Problem) Load(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            using var handle = Handle(path);
            var index = Nup.ReadIndex(handle, out var problem);
            if (index is null)
                return (null, problem);
            if (Nup.ModuleOf(handle, index) is not { } module || !module.AsSpan().SequenceEqual(Port.GameModule))
                return (null, "This .nup holds a game version Ocarina Notes doesn't support.");
            return (new NupFiles(path, File.GetLastWriteTimeUtc(path), index), null);
        }
        catch (EndOfStreamException)
        {
            return (null, Nup.CutShort);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, $"The .nup couldn't be read: {e.Message}");
        }
    }

    public override string Id => $"{_path}|{_written.Ticks}";

    public override string Shown => _path;

    public override bool Present => File.Exists(_path);

    static SafeFileHandle Handle(string path) => File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);

    public override bool Has(string path)
    {
        try
        {
            using var handle = Handle(_path);
            return Find(handle, Plain(path)) is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public override byte[] Read(string path)
    {
        using var handle = Handle(_path);
        return Whole(handle, Need(handle, path));
    }

    public override Stream Open(string path)
    {
        var handle = Handle(_path);
        try
        {
            var node = Need(handle, path);
            if (node.Codec == 0)
                return new Part(handle, node.Offset, node.Size);
            var bytes = Whole(handle, node);
            handle.Dispose();
            return new MemoryStream(bytes, false);
        }
        catch (Exception)
        {
            handle.Dispose();
            throw;
        }
    }

    Node Need(SafeFileHandle handle, string path) =>
        Find(handle, Plain(path)) ?? throw new FileNotFoundException($"{Path.GetFileName(_path)} holds no {Plain(path)}");

    static byte[] Whole(SafeFileHandle handle, Node node)
    {
        if (node.Size > Array.MaxLength)
            throw new InvalidDataException("the file is too large to read whole");
        var stored = Nup.At(handle, node.Offset, checked((int)node.Stored));
        if (node.Codec == 0)
            return stored;
        if (node.Codec != Zstd)
            throw new InvalidDataException($"the file is stored in a way Ocarina Notes doesn't know ({node.Codec})");
        using var decompressor = new ZstdSharp.Decompressor();
        var bytes = decompressor.Unwrap(stored).ToArray();
        return bytes.Length == node.Size ? bytes : throw new InvalidDataException("the file does not unpack to its size");
    }

    public override IReadOnlyList<string> List(string folder, bool deep = false)
    {
        var found = new List<string>();
        try
        {
            using var handle = Handle(_path);
            var at = Plain(folder);
            if (Folder(handle, at) is { } dir)
                Walk(handle, dir, at, deep, found);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    void Walk(SafeFileHandle handle, uint dir, string at, bool deep, List<string> found)
    {
        var children = Children(handle, dir);
        var names = NamesOf(handle, children);
        for (var i = 0; i < children.Length; i++)
        {
            var path = at.Length == 0 ? names[i] : $"{at}/{names[i]}";
            if (children[i] >= _index.Dirs)
                found.Add(path);
            else if (deep)
                Walk(handle, children[i], path, true, found);
        }
    }

    Node? Find(SafeFileHandle handle, string path)
    {
        var cut = path.LastIndexOf('/');
        if (Folder(handle, cut < 0 ? "" : path[..cut]) is not { } dir || Child(handle, dir, path[(cut + 1)..]) is not { } child || child < _index.Dirs)
            return null;
        var file = Nup.At(handle, _index.FilesAt + (long)(child - _index.Dirs) * Nup.FileSize, Nup.FileSize);
        return new Node(U32(file, 0), U32(file, 4), (long)U64(file, 8), (long)U64(file, 16), (long)U64(file, 24), file[Nup.CodecOffset]);
    }

    uint? Folder(SafeFileHandle handle, string path)
    {
        if (path.Length == 0)
            return _index.Romfs;
        lock (_lock)
            if (_folders.TryGetValue(path, out var known))
                return known;
        var cut = path.LastIndexOf('/');
        var found = Folder(handle, cut < 0 ? "" : path[..cut]) is { } above && Child(handle, above, path[(cut + 1)..]) is { } child && child < _index.Dirs ? child : (uint?)null;
        lock (_lock)
            _folders[path] = found;
        return found;
    }

    uint[] Children(SafeFileHandle handle, uint dir)
    {
        var node = Nup.At(handle, _index.DirsAt + (long)dir * Nup.DirSize, Nup.DirSize);
        var first = U32(node, 8);
        var count = U32(node, 12);
        if ((ulong)first + count > _index.Dirs + (ulong)_index.Files)
            throw new InvalidDataException("the .nup's folders run past its list");
        var raw = Nup.At(handle, _index.ChildrenAt + (long)first * 4, checked((int)count * 4));
        var children = new uint[count];
        for (var i = 0; i < children.Length; i++)
        {
            children[i] = U32(raw, i * 4);
            if (children[i] >= _index.Dirs + (ulong)_index.Files)
                throw new InvalidDataException("the .nup's list names a file it does not hold");
        }
        return children;
    }

    uint? Child(SafeFileHandle handle, uint dir, string name)
    {
        var children = Children(handle, dir);
        var wanted = Encoding.UTF8.GetBytes(name);
        if (children.Length > LinearUpTo)
        {
            int low = 0, high = children.Length - 1;
            while (low <= high)
            {
                var middle = (low + high) / 2;
                var order = NameOf(handle, children[middle]).AsSpan().SequenceCompareTo(wanted);
                if (order == 0)
                    return children[middle];
                if (order < 0)
                    low = middle + 1;
                else
                    high = middle - 1;
            }
        }
        var names = NamesOf(handle, children);
        var at = Array.FindIndex(names, n => string.Equals(n, name, StringComparison.Ordinal));
        if (at < 0)
            at = Array.FindIndex(names, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        return at < 0 ? null : children[at];
    }

    long EntryAt(uint child) => child < _index.Dirs ? _index.DirsAt + (long)child * Nup.DirSize : _index.FilesAt + (long)(child - _index.Dirs) * Nup.FileSize;

    byte[] NameOf(SafeFileHandle handle, uint child)
    {
        var head = Nup.At(handle, EntryAt(child), 8);
        return Nup.At(handle, _index.NamesAt + U32(head, 0), checked((int)Math.Min(U32(head, 4), 4096)));
    }

    string[] NamesOf(SafeFileHandle handle, uint[] children)
    {
        var names = new string[children.Length];
        for (var start = 0; start < children.Length;)
        {
            var end = start + 1;
            while (end < children.Length && end - start < Batch && children[end] == children[end - 1] + 1 && children[end] != _index.Dirs)
                end++;
            var size = children[start] < _index.Dirs ? Nup.DirSize : Nup.FileSize;
            var entries = Nup.At(handle, EntryAt(children[start]), (end - start) * size);
            long low = long.MaxValue, high = 0;
            for (var i = 0; i < end - start; i++)
            {
                low = Math.Min(low, U32(entries, i * size));
                high = Math.Max(high, U32(entries, i * size) + (long)U32(entries, i * size + 4));
            }
            var together = high - low <= Batch * 1024L;
            var text = together ? Nup.At(handle, _index.NamesAt + low, (int)(high - low)) : Array.Empty<byte>();
            for (var i = 0; i < end - start; i++)
            {
                var at = U32(entries, i * size);
                var length = (int)Math.Min(U32(entries, i * size + 4), 4096);
                names[start + i] = Encoding.UTF8.GetString(together ? text.AsSpan((int)(at - low), length) : Nup.At(handle, _index.NamesAt + at, length));
            }
            start = end;
        }
        return names;
    }

    static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));

    static ulong U64(byte[] data, int at) => BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at));

    sealed class Part(SafeFileHandle handle, long start, long length) : Stream
    {
        long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new IOException("a seek before the start");
        }

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, Math.Max(0, length - _position));
            if (count == 0)
                return 0;
            var read = RandomAccess.Read(handle, buffer[..count], start + _position);
            if (read == 0)
                throw new EndOfStreamException("the .nup ends before the file does");
            _position += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => length + offset
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                handle.Dispose();
            base.Dispose(disposing);
        }
    }
}
