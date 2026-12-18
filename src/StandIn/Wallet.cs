using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record Wallet(long Balance, DateTime? DepositedAt)
{
    public const string Holder = "ZELDA NOTES Co.";
    public const string Label = "Rupees with ZELDA NOTES Co.";
    public const string Nothing = "Nothing deposited yet. The bazaar's clerk sends Link's rupees to ZELDA NOTES Co., once every 24 hours.";
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    const string DocumentsRoot = "tenants/current/documents/";

    public DateTime? NextDeposit => DepositedAt + Interval;

    public static bool IsWallet(string name)
    {
        var segments = name.Split('/');
        return segments.Length >= 4 && segments[^4] == "services" && segments[^3] == "wallet" && segments[^2] == "users";
    }

    public static long? Credit(DocumentStore store, long amount)
    {
        long? now = null;
        store.Commit(batch =>
        {
            if (amount <= 0 || store.List(DocumentsRoot).FirstOrDefault(d => IsWallet(d.Name)) is not { } held || batch.Get(held.Name) is not { } document)
                return;
            var fields = document.Document.Fields ??= new MapValue();
            var balance = fields.Fields.TryGetValue("balance", out var b) && b.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? b.IntegerValue : 0;
            fields.Fields["balance"] = new Value { IntegerValue = balance + amount };
            document.Document.UpdateTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
            batch.Put(document);
            now = balance + amount;
        });
        return now;
    }

    public static long? Debit(DocumentStore store, long amount)
    {
        long? left = null;
        store.Commit(batch =>
        {
            if (store.List(DocumentsRoot).FirstOrDefault(d => IsWallet(d.Name)) is not { } held || batch.Get(held.Name) is not { } document)
                return;
            var fields = document.Document.Fields ??= new MapValue();
            var balance = fields.Fields.TryGetValue("balance", out var b) && b.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? b.IntegerValue : 0;
            if (amount <= 0 || balance < amount)
                return;
            fields.Fields["balance"] = new Value { IntegerValue = balance - amount };
            document.Document.UpdateTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
            batch.Put(document);
            left = balance - amount;
        });
        return left;
    }

    public static long Banked(string saveFolder)
    {
        var root = Path.Combine(new[] { saveFolder, "documents" }.Concat(DocumentsRoot.Split('/', StringSplitOptions.RemoveEmptyEntries)).ToArray());
        try
        {
            if (!Directory.Exists(root))
                return 0;
            foreach (var path in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
            {
                if (!path.Contains($"{Path.DirectorySeparatorChar}wallet{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                    continue;
                var record = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?.AsObject();
                if (record is null || record["deleted"] is not null || record["document"]?["name"]?.GetValue<string>() is not { } name || !IsWallet(name))
                    continue;
                var balance = record["document"]?["fields"]?["fields"]?["balance"]?["integerValue"];
                return balance is not null && long.TryParse(balance.ToString(), out var value) ? value : 0;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
        }
        return 0;
    }

    public static Wallet? Read(DocumentStore store)
    {
        foreach (var document in store.List(DocumentsRoot))
        {
            if (!IsWallet(document.Name) || document.Deleted is not null)
                continue;
            var fields = document.Document.Fields?.Fields;
            var balance = fields is not null && fields.TryGetValue("balance", out var b) && b.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue
                ? b.IntegerValue
                : 0;
            DateTime? at = fields is not null && fields.TryGetValue("deposited_at", out var d) && d.ValueTypeCase == Value.ValueTypeOneofCase.TimestampValue
                ? d.TimestampValue.ToDateTime().ToLocalTime()
                : null;
            return new Wallet(balance, at);
        }
        return null;
    }
}
