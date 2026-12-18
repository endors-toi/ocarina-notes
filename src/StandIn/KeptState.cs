using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Google.Protobuf;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record ItemFlags(IReadOnlyDictionary<uint, bool> Bools, IReadOnlyDictionary<ulong, bool> Keys, DateTime? Kept);

public sealed record KeptProgress(DateTime Time, IReadOnlyDictionary<string, byte[]> Lists, bool ThisRun);

public sealed record KeptRecords(DateTime Time, IReadOnlyDictionary<string, string> Values, bool ThisRun, bool Live)
{
    public const string BoolList = "BoolList";
    public const string NumberList = "S32List";
    public const string CountedList = "counted";

    public string? Text(string name, string list) => Values.GetValueOrDefault($"{name} ({list})");

    public long? Number(string name) =>
        long.TryParse(Text(name, NumberList), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    public bool? Flag(string name) => Text(name, BoolList) switch
    {
        "true" => true,
        "false" => false,
        _ => null
    };
}

public sealed class KeptState
{
    static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(30);
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static readonly JsonFormatter Formatter = new(JsonFormatter.Settings.Default);
    static readonly JsonParser Parser = new(JsonParser.Settings.Default);

    readonly Logger _log;
    readonly string _path;
    readonly object _lock = new();
    readonly object _writing = new();
    PorterEntry? _place;
    long? _counted;
    System.Threading.Timer? _timer;
    bool _dirty;
    bool _failed;

    public KeptState(Logger log, string path)
    {
        _log = log;
        _path = path;
        Load();
        _timer = new System.Threading.Timer(_ => Flush(), null, WriteEvery, WriteEvery);
    }

    public PorterEntry? Place()
    {
        lock (_lock)
            return _place;
    }

    public long? Counted
    {
        get
        {
            lock (_lock)
                return _counted;
        }
    }

    internal void TakePlace(PorterEntry entry)
    {
        lock (_lock)
        {
            _place = entry;
            _dirty = true;
        }
    }

    internal void TakeCounted(IReadOnlyDictionary<string, string> records)
    {
        var total = records.GetValueOrDefault($"{HallRecords.Total} ({KeptRecords.NumberList})");
        if (total is null || !long.TryParse(total, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            return;
        lock (_lock)
        {
            if (_counted == value)
                return;
            _counted = value;
            _dirty = true;
        }
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        Flush();
    }

    void Flush()
    {
        lock (_writing)
            FlushLocked();
    }

    void FlushLocked()
    {
        JsonObject record;
        lock (_lock)
        {
            if (!_dirty)
                return;
            _dirty = false;
            record = Record();
        }
        try
        {
            AtomicFile.Write(_path, record.ToJsonString(Options));
        }
        catch (Exception e)
        {
            if (_failed)
                return;
            _failed = true;
            _log.Write($"Kept: could not keep {_path}: {e.Message}");
        }
    }

    JsonObject Record()
    {
        var record = new JsonObject();
        if (_place is { } place)
            record["place"] = new JsonObject { ["time"] = Stamp(place.Time), ["fields"] = JsonNode.Parse(Formatter.Format(place.Fields)) };
        if (_counted is { } counted)
            record["counted"] = counted;
        return record;
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                _log.Write($"Kept: nothing is kept yet ({_path})");
                return;
            }
            var record = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
            var told = new List<string>();
            if (record["place"]?.AsObject() is { } place && Time(place) is { } placeTime && place["fields"] is { } fields)
            {
                _place = new PorterEntry(0, placeTime, true, MapSync.PlayerInfo, Parser.Parse<MapValue>(fields.ToJsonString()));
                told.Add($"the place as of {Stamp(placeTime)}");
            }
            if (record["counted"] is JsonValue counted && counted.TryGetValue<long>(out var value))
                _counted = value;
            if (_counted is { } total)
                told.Add($"the Hall's {total} foes");
            _log.Write(told.Count == 0 ? "Kept: the kept state holds nothing" : $"Kept: {string.Join("; ", told)} loaded");
        }
        catch (Exception e)
        {
            _log.Write($"Kept: could not read {_path}: {e.GetType().Name}: {e.Message}");
            (_place, _counted) = (null, null);
        }
    }

    static DateTime? Time(JsonObject section) =>
        section["time"]?.GetValue<string>() is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? time.ToLocalTime()
            : null;

    static string Stamp(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
}
