using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record FigureRecord(long UsageCount, long TotalUsageCount, IReadOnlyList<DateTime> History, bool BonusChecked)
{
    public const int BonusDays = 5;
    const string DocumentsRoot = "tenants/current/documents/";

    public DateTime? LastScan => History.Count > 0 ? History[^1] : null;

    public bool BonusOffered(Figure figure) => figure.Limited && UsageCount >= BonusDays && !BonusChecked;

    public static int? Model(string name)
    {
        var segments = name.Split('/');
        return segments.Length >= 6 && segments[^2] == "amiibo" && segments[^4] == "users" && segments[^5] == "virtualAmiibo" && segments[^6] == "services"
            && int.TryParse(segments[^1], System.Globalization.NumberStyles.None, null, out var model)
            ? model
            : null;
    }

    static StoredDocument? Find(DocumentStore store, int model) =>
        store.List(DocumentsRoot).FirstOrDefault(d => d.Deleted is null && Model(d.Name) == model);

    public static FigureRecord? Read(DocumentStore store, int model) =>
        Find(store, model) is { } document ? From(document.Document.Fields) : null;

    public static FigureRecord From(MapValue? map)
    {
        var fields = map?.Fields;
        long Integer(string key) =>
            fields is not null && fields.TryGetValue(key, out var v) && v.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? v.IntegerValue : 0;
        var history = new List<DateTime>();
        if (fields is not null && fields.TryGetValue("usage_history", out var h) && h.ValueTypeCase == Value.ValueTypeOneofCase.ArrayValue)
            foreach (var entry in h.ArrayValue.Values)
                if (entry.ValueTypeCase == Value.ValueTypeOneofCase.TimestampValue)
                    history.Add(entry.TimestampValue.ToDateTime());
        var bonus = fields is not null && fields.TryGetValue("is_bonus_checked", out var b) && b.ValueTypeCase == Value.ValueTypeOneofCase.BooleanValue && b.BooleanValue;
        return new FigureRecord(Integer("usage_count"), Integer("total_usage_count"), history, bonus);
    }

    public static bool ClaimBonus(DocumentStore store, int model, Logger log)
    {
        if (FigureTable.Find(model) is not { Limited: true } figure)
            return false;
        var claimed = false;
        store.Commit(batch =>
        {
            if (Find(store, model) is not { } held || batch.Get(held.Name) is not { } document)
                return;
            if (!From(document.Document.Fields).BonusOffered(figure))
                return;
            (document.Document.Fields ??= new MapValue()).Fields["is_bonus_checked"] = new Value { BooleanValue = true };
            document.Document.UpdateTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
            batch.Put(document);
            claimed = true;
        });
        if (claimed)
            log.Write($"Amiibo: speaking for the app, the bonus of {figure.Name} ({model}) is claimed; is_bonus_checked is true, and the game spends it on the figure's next scan on a day it was used");
        return claimed;
    }
}
