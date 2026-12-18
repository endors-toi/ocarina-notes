using Microsoft.AspNetCore.Http;

namespace OcarinaNotes;

public sealed class HttpCall
{
    public HttpCall(string method, string path, IHeaderDictionary headers, byte[] body)
    {
        Method = method;
        Path = path;
        Headers = headers;
        Body = body;
    }

    public string Method { get; }
    public string Path { get; }
    public IHeaderDictionary Headers { get; }
    public byte[] Body { get; }

    public string? Header(string name) => Headers.TryGetValue(name, out var values) ? values.ToString() : null;
}

public sealed class HttpReply
{
    public HttpReply(int? status) => Status = status;

    public static HttpReply Reset() => new(null) { Outcome = Reply.ClientReset };

    public int? Status { get; }
    public SortedDictionary<string, string> Headers { get; } = new(StringComparer.Ordinal);
    public byte[] Body { get; init; } = [];
    public string? Kept { get; init; }
    public string? Finding { get; init; }
    public string Outcome { get; set; } = Reply.NotAnswered;

    public HttpReply With(string name, string value)
    {
        Headers[name] = value;
        return this;
    }

    public HttpReply Copy(HttpReply other)
    {
        foreach (var (name, value) in other.Headers)
            Headers[name] = value;
        return this;
    }

    public async Task WriteAsync(HttpContext context)
    {
        if (context.RequestAborted.IsCancellationRequested)
        {
            Outcome = Reply.ClientReset;
            return;
        }
        try
        {
            context.Response.StatusCode = Status ?? 500;
            foreach (var (name, value) in Headers)
                context.Response.Headers[name] = value;
            context.Response.ContentLength = Body.Length;
            if (Body.Length > 0)
                await context.Response.Body.WriteAsync(Body, context.RequestAborted);
            await context.Response.CompleteAsync();
            Outcome = Reply.Complete;
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            Outcome = Reply.ClientReset;
        }
    }
}

public sealed class HttpDispatch
{
    readonly List<(string Prefix, Func<HttpCall, HttpReply> Handler)> _handlers = new();

    public void Prefix(string prefix, Func<HttpCall, HttpReply> handler) => _handlers.Add((prefix, handler));

    public Func<HttpCall, HttpReply>? Find(string path) =>
        _handlers.Where(h => path.StartsWith(h.Prefix, StringComparison.Ordinal))
            .OrderByDescending(h => h.Prefix.Length)
            .Select(h => h.Handler)
            .FirstOrDefault();
}
