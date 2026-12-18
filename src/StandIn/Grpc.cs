using System.Buffers;
using System.Buffers.Binary;
using System.Threading.Channels;
using Google.Protobuf;
using Microsoft.AspNetCore.Http;

namespace OcarinaNotes;

public sealed record Frame(byte Compressed, uint Length, byte[] Data);

public static class Framing
{
    public static List<Frame> Split(byte[] bytes, out int consumed)
    {
        var frames = new List<Frame>();
        var offset = 0;
        while (bytes.Length - offset >= 5)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset + 1));
            if ((ulong)(bytes.Length - offset - 5) < length)
                break;
            frames.Add(new Frame(bytes[offset], length, bytes.AsSpan(offset + 5, (int)length).ToArray()));
            offset += 5 + (int)length;
        }
        consumed = offset;
        return frames;
    }

    public static byte[] Wrap(byte[] data)
    {
        var frame = new byte[5 + data.Length];
        frame[0] = 0;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1), (uint)data.Length);
        data.CopyTo(frame, 5);
        return frame;
    }
}

public sealed class Refusal : Exception
{
    public Refusal(string reason) : base(reason)
    {
    }
}

public sealed class Absent : Exception
{
    public Absent(string reason) : base(reason)
    {
    }
}

public sealed class Call
{
    public Call(string path, IHeaderDictionary headers, string connection)
    {
        Path = path;
        Headers = headers;
        Connection = connection;
    }

    public string Path { get; }
    public string Connection { get; }
    public IHeaderDictionary Headers { get; }

    public string? Header(string name) => Headers.TryGetValue(name, out var values) ? values.ToString() : null;
}

public sealed class Reply
{
    public const string Complete = "complete";
    public const string ClientReset = "client reset";
    public const string NotAnswered = "not answered";
    public const string Listening = "Ocarina Notes is listening";
    public const string Unrecognized = "Ocarina Notes did not recognize the request";
    public const string Failed = "Ocarina Notes could not answer";
    public const string NotFound = "document not found";

    public int? Status { get; set; }
    public string? Message { get; set; }
    public SortedDictionary<string, string> Headers { get; } = new(StringComparer.Ordinal);
    public List<Frame> Messages { get; } = new();
    public string Outcome { get; set; } = NotAnswered;

    public static Reply TrailersOnly(HttpContext context, int status, string message)
    {
        var reply = new Reply();
        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/grpc";
        context.Response.Headers["grpc-status"] = status.ToString();
        context.Response.Headers["grpc-message"] = message;
        reply.Headers["content-type"] = "application/grpc";
        reply.Headers["grpc-status"] = status.ToString();
        reply.Headers["grpc-message"] = message;
        reply.Status = status;
        reply.Message = message;
        reply.Outcome = Complete;
        return reply;
    }

    public async Task StartAsync(HttpContext context)
    {
        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/grpc";
        Headers["content-type"] = "application/grpc";
        await context.Response.StartAsync(context.RequestAborted);
    }

    public async Task SendAsync(HttpContext context, IMessage message)
    {
        var data = message.ToByteArray();
        await context.Response.Body.WriteAsync(Framing.Wrap(data), context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
        lock (Messages)
            Messages.Add(new Frame(0, (uint)data.Length, data));
    }

    public async Task FinishAsync(HttpContext context, int status, string? message)
    {
        if (context.RequestAborted.IsCancellationRequested)
        {
            Outcome = ClientReset;
            return;
        }
        if (!context.Response.HasStarted)
        {
            TrailersOnlyInto(context, status, message);
            return;
        }
        try
        {
            context.Response.AppendTrailer("grpc-status", status.ToString());
            if (message is not null)
                context.Response.AppendTrailer("grpc-message", message);
            await context.Response.CompleteAsync();
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            Outcome = ClientReset;
            return;
        }
        Headers["grpc-status"] = status.ToString();
        if (message is not null)
            Headers["grpc-message"] = message;
        Status = status;
        Message = message;
        Outcome = Complete;
    }

    void TrailersOnlyInto(HttpContext context, int status, string? message)
    {
        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/grpc";
        context.Response.Headers["grpc-status"] = status.ToString();
        Headers["content-type"] = "application/grpc";
        Headers["grpc-status"] = status.ToString();
        if (message is not null)
        {
            context.Response.Headers["grpc-message"] = message;
            Headers["grpc-message"] = message;
        }
        Status = status;
        Message = message;
        Outcome = Complete;
    }
}

public sealed class FrameTape : IDisposable
{
    readonly object _lock = new();
    readonly CaptureFile? _file;
    readonly Logger _log;
    bool _failed;

    public FrameTape(CaptureFile? file, Logger log)
    {
        _file = file;
        _log = log;
    }

    public string? Path => _file?.Paths.FirstOrDefault();
    public IReadOnlyList<string> Paths => _file?.Paths ?? Array.Empty<string>();
    public long In { get; private set; }
    public long Out { get; private set; }
    public long InBytes { get; private set; }
    public long OutBytes { get; private set; }
    public string End { get; set; } = "open";

    public void Frame(bool incoming, Frame frame)
    {
        var line = System.Text.Json.JsonSerializer.Serialize(new
        {
            time = DateTime.Now.ToString("O"),
            direction = incoming ? "in" : "out",
            compressed = frame.Compressed,
            data = Convert.ToBase64String(frame.Data)
        });
        lock (_lock)
        {
            if (incoming)
            {
                In++;
                InBytes += frame.Data.Length;
            }
            else
            {
                Out++;
                OutBytes += frame.Data.Length;
            }
            if (_file is null || _failed)
                return;
            try
            {
                _file.Write(line);
            }
            catch (Exception e)
            {
                _failed = true;
                _log.Write($"Stand-in: could not write to the session file {_file.Current ?? Path}: {e.Message}");
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
            _file?.Dispose();
    }
}

public interface IMethod
{
    Task<Reply> AnswerAsync(HttpContext context, Call call, IReadOnlyList<Frame> request);
}

public interface IDuplexMethod
{
    Task<Reply> AnswerAsync(HttpContext context, Call call, FrameTape tape);
}
