using System.Buffers;
using System.Buffers.Binary;
using System.Threading.Channels;
using Google.Protobuf;
using Microsoft.AspNetCore.Http;

namespace OcarinaNotes;

public sealed class Dispatch
{
    readonly Dictionary<string, IMethod> _methods = new(StringComparer.Ordinal);
    readonly Dictionary<string, IDuplexMethod> _duplex = new(StringComparer.Ordinal);
    readonly Logger _log;

    public Dispatch(Logger log) => _log = log;

    public IMethod? Find(string path) => _methods.GetValueOrDefault(path);

    public IDuplexMethod? FindDuplex(string path) => _duplex.GetValueOrDefault(path);

    public void Duplex<TRequest, TResponse>(string path, Func<Call, ChannelReader<TRequest>, Func<TResponse, bool>, CancellationToken, Task> handler)
        where TRequest : IMessage<TRequest>, new()
        where TResponse : IMessage
        => _duplex[path] = new DuplexMethod<TRequest, TResponse>(_log, handler);

    public void Unary<TRequest, TResponse>(string path, Func<Call, TRequest, TResponse> handler)
        where TRequest : IMessage<TRequest>, new()
        where TResponse : IMessage
        => _methods[path] = new UnaryMethod<TRequest, TResponse>(_log, handler);

    public void Stream<TRequest, TResponse>(string path, Func<Call, TRequest, Func<TResponse, Task>, CancellationToken, Task> handler)
        where TRequest : IMessage<TRequest>, new()
        where TResponse : IMessage
        => _methods[path] = new StreamMethod<TRequest, TResponse>(_log, handler);

    static TRequest Parse<TRequest>(Call call, IReadOnlyList<Frame> request) where TRequest : IMessage<TRequest>, new()
    {
        if (request.Count != 1)
            throw new Refusal($"{call.Path}: expected one request message, got {request.Count}");
        if (request[0].Compressed != 0)
            throw new Refusal($"{call.Path}: request message is compressed");
        try
        {
            return new MessageParser<TRequest>(() => new TRequest()).ParseFrom(request[0].Data);
        }
        catch (InvalidProtocolBufferException e)
        {
            throw new Refusal($"{call.Path}: request does not decode as {typeof(TRequest).Name}: {e.Message}");
        }
    }

    sealed class UnaryMethod<TRequest, TResponse> : IMethod
        where TRequest : IMessage<TRequest>, new()
        where TResponse : IMessage
    {
        readonly Logger _log;
        readonly Func<Call, TRequest, TResponse> _handler;

        public UnaryMethod(Logger log, Func<Call, TRequest, TResponse> handler)
        {
            _log = log;
            _handler = handler;
        }

        public async Task<Reply> AnswerAsync(HttpContext context, Call call, IReadOnlyList<Frame> request)
        {
            var reply = new Reply();
            try
            {
                var message = Parse<TRequest>(call, request);
                var response = _handler(call, message);
                await reply.StartAsync(context);
                await reply.SendAsync(context, response);
                await reply.FinishAsync(context, 0, null);
            }
            catch (Absent absent)
            {
                _log.Write($"Stand-in: {call.Path}: not found, as the service would answer: {absent.Message}");
                await reply.FinishAsync(context, 5, Reply.NotFound);
            }
            catch (Refusal refusal)
            {
                _log.Write($"Stand-in: finding on {call.Path}: {refusal.Message}");
                await reply.FinishAsync(context, 14, Reply.Unrecognized);
            }
            catch (Exception) when (context.RequestAborted.IsCancellationRequested)
            {
                reply.Outcome = reply.Messages.Count > 0 || context.Response.HasStarted ? Reply.ClientReset : Reply.NotAnswered;
            }
            catch (Exception e)
            {
                _log.Write($"Stand-in: handler for {call.Path} failed: {e.GetType().Name}: {e.Message}");
                await reply.FinishAsync(context, 14, Reply.Failed);
            }
            return reply;
        }
    }

    sealed class StreamMethod<TRequest, TResponse> : IMethod
        where TRequest : IMessage<TRequest>, new()
        where TResponse : IMessage
    {
        readonly Logger _log;
        readonly Func<Call, TRequest, Func<TResponse, Task>, CancellationToken, Task> _handler;

        public StreamMethod(Logger log, Func<Call, TRequest, Func<TResponse, Task>, CancellationToken, Task> handler)
        {
            _log = log;
            _handler = handler;
        }

        public async Task<Reply> AnswerAsync(HttpContext context, Call call, IReadOnlyList<Frame> request)
        {
            var reply = new Reply();
            try
            {
                var message = Parse<TRequest>(call, request);
                await reply.StartAsync(context);
                await _handler(call, message, response => reply.SendAsync(context, response), context.RequestAborted);
                await reply.FinishAsync(context, 0, null);
            }
            catch (Refusal refusal)
            {
                _log.Write($"Stand-in: finding on {call.Path}: {refusal.Message}");
                await reply.FinishAsync(context, 14, Reply.Unrecognized);
            }
            catch (Exception) when (context.RequestAborted.IsCancellationRequested)
            {
                reply.Outcome = context.Response.HasStarted ? Reply.ClientReset : Reply.NotAnswered;
            }
            catch (Exception e)
            {
                _log.Write($"Stand-in: handler for {call.Path} failed: {e.GetType().Name}: {e.Message}");
                await reply.FinishAsync(context, 14, Reply.Failed);
            }
            return reply;
        }
    }

    sealed class DuplexMethod<TRequest, TResponse> : IDuplexMethod
        where TRequest : IMessage<TRequest>, new()
        where TResponse : IMessage
    {
        static readonly MessageParser<TRequest> Parser = new(() => new TRequest());

        readonly Logger _log;
        readonly Func<Call, ChannelReader<TRequest>, Func<TResponse, bool>, CancellationToken, Task> _handler;

        public DuplexMethod(Logger log, Func<Call, ChannelReader<TRequest>, Func<TResponse, bool>, CancellationToken, Task> handler)
        {
            _log = log;
            _handler = handler;
        }

        public async Task<Reply> AnswerAsync(HttpContext context, Call call, FrameTape tape)
        {
            var reply = new Reply();
            var aborted = context.RequestAborted;
            var outgoing = Channel.CreateUnbounded<TResponse>(new UnboundedChannelOptions { SingleReader = true });
            var incoming = Channel.CreateUnbounded<TRequest>(new UnboundedChannelOptions { SingleWriter = true });
            using var reading = CancellationTokenSource.CreateLinkedTokenSource(aborted);
            Task? readTask = null;
            Task? writeTask = null;
            int? status = null;
            string? message = null;
            try
            {
                await reply.StartAsync(context);
                writeTask = WriteAsync(context, outgoing.Reader, tape);
                readTask = ReadAsync(context, call, incoming.Writer, tape, reading.Token);
                await _handler(call, incoming.Reader, response => outgoing.Writer.TryWrite(response), aborted);
                status = 0;
            }
            catch (Refusal refusal)
            {
                _log.Write($"Stand-in: finding on {call.Path}: {refusal.Message}");
                (status, message) = (14, Reply.Unrecognized);
            }
            catch (Exception) when (aborted.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                _log.Write($"Stand-in: handler for {call.Path} failed: {e.GetType().Name}: {e.Message}");
                (status, message) = (14, Reply.Failed);
            }
            outgoing.Writer.TryComplete();
            await Quietly(writeTask);
            reading.Cancel();
            await Quietly(readTask);
            if (aborted.IsCancellationRequested || status is null)
            {
                reply.Outcome = context.Response.HasStarted ? Reply.ClientReset : Reply.NotAnswered;
                tape.End = "reset";
                return reply;
            }
            if (tape.End == "open")
                tape.End = "ended by the stand-in";
            try
            {
                await reply.FinishAsync(context, status.Value, message);
            }
            catch (Exception e)
            {
                reply.Outcome = $"could not finish: {e.GetType().Name}: {e.Message}";
            }
            return reply;
        }

        static async Task Quietly(Task? task)
        {
            if (task is null)
                return;
            try
            {
                await task;
            }
            catch (Exception)
            {
            }
        }

        static async Task WriteAsync(HttpContext context, ChannelReader<TResponse> reader, FrameTape tape)
        {
            await foreach (var response in reader.ReadAllAsync(context.RequestAborted))
            {
                var data = response.ToByteArray();
                tape.Frame(false, new Frame(0, (uint)data.Length, data));
                await context.Response.Body.WriteAsync(Framing.Wrap(data), context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
            }
        }

        async Task ReadAsync(HttpContext context, Call call, ChannelWriter<TRequest> writer, FrameTape tape, CancellationToken token)
        {
            var body = context.Request.BodyReader;
            try
            {
                while (true)
                {
                    var read = await body.ReadAsync(token);
                    var buffer = read.Buffer;
                    var bytes = buffer.ToArray();
                    var frames = Framing.Split(bytes, out var consumed);
                    foreach (var frame in frames)
                    {
                        tape.Frame(true, frame);
                        if (frame.Compressed != 0)
                        {
                            _log.Write($"Stand-in: finding on {call.Path}: a compressed message ({frame.Length} bytes), kept whole in the session file and not read");
                            continue;
                        }
                        try
                        {
                            writer.TryWrite(Parser.ParseFrom(frame.Data));
                        }
                        catch (InvalidProtocolBufferException e)
                        {
                            _log.Write($"Stand-in: finding on {call.Path}: a message ({frame.Length} bytes) does not decode as {typeof(TRequest).Name}: {e.Message}; kept whole in the session file");
                        }
                    }
                    body.AdvanceTo(buffer.GetPosition(consumed), buffer.End);
                    if (read.IsCompleted)
                    {
                        if (consumed < bytes.Length)
                            _log.Write($"Stand-in: finding on {call.Path}: {bytes.Length - consumed} bytes after the last whole message when the game ended its side: {Convert.ToHexString(bytes, consumed, Math.Min(64, bytes.Length - consumed))}");
                        tape.End = "end of stream";
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested && !context.RequestAborted.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                tape.End = "reset";
            }
            finally
            {
                writer.TryComplete();
            }
        }
    }
}
