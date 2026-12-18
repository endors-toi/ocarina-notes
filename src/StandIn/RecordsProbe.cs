using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record RecordChange(string Name, HallRecords.Kind Kind, string List, string Value, string? Before, string From)
{
    public string Line => Before is null
        ? $"Probe: {Name} = {Value} ({List}, {From})"
        : $"Probe: {Name} = {Value} ({List}, {From}; was {Before})";
}

public sealed class RecordsProbe
{
    const string NameListEnd = "NameHashList";
    const string FlagNameListEnd = "FlagNameHashList";
    const string ValueListEnd = "List";

    readonly object _lock = new();
    readonly Dictionary<(uint Hash, string List), string> _values = new();
    bool _unansweredTold;

    internal List<RecordChange> Keep(MapValue fields, string from)
    {
        var changes = new List<RecordChange>();
        Scan(fields, from, changes);
        if (fields.Fields.TryGetValue("HintConditions", out var hint) && hint.ValueTypeCase == Value.ValueTypeOneofCase.MapValue)
            Scan(hint.MapValue, from, changes);
        return changes;
    }

    internal Dictionary<string, string> Values()
    {
        lock (_lock)
            return _values.ToDictionary(v => $"{HallRecords.NameOf(v.Key.Hash)} ({v.Key.List})", v => v.Value, StringComparer.Ordinal);
    }

    internal string? Unanswered()
    {
        lock (_lock)
        {
            if (_unansweredTold)
                return null;
            _unansweredTold = true;
            var answered = _values.Keys.Select(k => k.Hash).ToHashSet();
            var all = HallRecords.Entries;
            var missing = all.Where(e => !answered.Contains(e.Hash)).Select(e => e.Name).ToList();
            return missing.Count == 0
                ? $"Probe: every one of the {all.Count} names was answered"
                : $"Probe: {missing.Count} of {all.Count} names not answered by the flag read or the extended read: {string.Join(", ", missing)}";
        }
    }

    void Scan(MapValue map, string from, List<RecordChange> changes)
    {
        foreach (var (key, names) in map.Fields)
        {
            if (!key.EndsWith(NameListEnd, StringComparison.Ordinal) || names.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue)
                continue;
            var kind = key.EndsWith(FlagNameListEnd, StringComparison.Ordinal) ? key[..^FlagNameListEnd.Length] : key[..^NameListEnd.Length];
            var valuesKey = kind + ValueListEnd;
            if (!map.Fields.TryGetValue(valuesKey, out var values) || values.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue)
                continue;
            var nameList = names.ArrayValue.Values;
            var valueList = values.ArrayValue.Values;
            for (var i = 0; i < nameList.Count && i < valueList.Count; i++)
            {
                if (nameList[i].ValueTypeCase != Value.ValueTypeOneofCase.IntegerValue)
                    continue;
                var hash = unchecked((uint)nameList[i].IntegerValue);
                if (!HallRecords.TryName(hash, out var name))
                    continue;
                var value = MapSync.Describe(valueList[i]);
                lock (_lock)
                {
                    var slot = (hash, valuesKey);
                    if (_values.TryGetValue(slot, out var before) && before == value)
                        continue;
                    _values[slot] = value;
                    changes.Add(new RecordChange(name, HallRecords.KindOf(hash), valuesKey, value, before, from));
                }
            }
        }
    }
}
