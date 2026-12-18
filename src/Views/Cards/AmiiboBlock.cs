using System.IO.MemoryMappedFiles;
using System.Text;

namespace OcarinaNotes;

public readonly record struct ReaderState(int Request, int Handed, int StatusSequence, int Status);

public sealed class AmiiboBlock : IDisposable
{
    const int Size = 512;
    const int RequestAt = 0x000;
    const int LengthAt = 0x004;
    const int NameAt = 0x008;
    const int NameBytes = 256;
    const int HandedAt = 0x108;
    const int StatusSequenceAt = 0x10C;
    const int StatusAt = 0x110;

    readonly MemoryMappedFile _file;
    readonly MemoryMappedViewAccessor _view;
    readonly object _lock = new();
    int _request;

    AmiiboBlock(MemoryMappedFile file, bool existed)
    {
        _file = file;
        _view = file.CreateViewAccessor(0, Size);
        if (existed)
        {
            _request = _view.ReadInt32(HandedAt);
            _view.Write(RequestAt, _request);
        }
        Thread.MemoryBarrier();
    }

    public static string Name(int standinPort) => $@"Local\OcarinaNotes.Amiibo.{standinPort}";

    public static AmiiboBlock? Open(int standinPort, Logger log)
    {
        var name = Name(standinPort);
        try
        {
            try
            {
                return new AmiiboBlock(MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite), true);
            }
            catch (FileNotFoundException)
            {
                return new AmiiboBlock(MemoryMappedFile.CreateNew(name, Size, MemoryMappedFileAccess.ReadWrite), false);
            }
        }
        catch (Exception e)
        {
            log.Write($"Amiibo: could not create the reader block {name}: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    public ReaderState Read()
    {
        lock (_lock)
        {
            Thread.MemoryBarrier();
            var handed = _view.ReadInt32(HandedAt);
            var sequence = _view.ReadInt32(StatusSequenceAt);
            var status = _view.ReadInt32(StatusAt);
            return new ReaderState(_request, handed, sequence, status);
        }
    }

    public int Hand(string? fileName)
    {
        var bytes = fileName is null ? Array.Empty<byte>() : Encoding.ASCII.GetBytes(fileName);
        if (bytes.Length > NameBytes)
            throw new ArgumentException("The figure file's name is too long.", nameof(fileName));
        lock (_lock)
        {
            _view.WriteArray(NameAt, bytes, 0, bytes.Length);
            _view.Write(LengthAt, bytes.Length);
            Thread.MemoryBarrier();
            _request++;
            _view.Write(RequestAt, _request);
            Thread.MemoryBarrier();
            return _request;
        }
    }

    public void Withdraw()
    {
        lock (_lock)
        {
            Thread.MemoryBarrier();
            _request = _view.ReadInt32(HandedAt);
            _view.Write(RequestAt, _request);
            Thread.MemoryBarrier();
        }
    }

    public void Dispose()
    {
        _view.Dispose();
        _file.Dispose();
    }
}
