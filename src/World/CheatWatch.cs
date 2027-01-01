using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed class CheatWatch
{
    const string Option = "debug_tools";
    const string Table = "system/cheats/";
    const int Most = 32;
    static readonly TimeSpan Same = TimeSpan.FromSeconds(30);

    sealed record Seen(string Port, int Process, DateTime Started);

    readonly Logger _log;
    readonly string _path;
    readonly object _lock = new();
    readonly List<Seen> _seen = new();

    public CheatWatch(Logger log, string path)
    {
        _log = log;
        _path = path;
        try
        {
            if (File.Exists(path))
                foreach (var node in JsonNode.Parse(File.ReadAllText(path))!.AsArray())
                    _seen.Add(new Seen(node!["port"]!.GetValue<string>(), node["process"]!.GetValue<int>(),
                        DateTime.Parse(node["started"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or NullReferenceException)
        {
            log.Write($"Run: the sessions played with cheats could not be read: {e.Message}");
        }
    }

    public static bool On(PortPlace place) =>
        place.Settings() is { Count: > 0 } settings
        && settings.TryGetValue(place.Port.Family == PortFamily.Profile ? Table + Option : Option, out var value) && PortOptions.On(value);

    public bool Look(PortPlace place, (int Id, DateTime Started) game)
    {
        lock (_lock)
        {
            if (_seen.Any(s => s.Process == game.Id && s.Port == place.Port.Name && (s.Started - game.Started).Duration() < Same) || !On(place))
                return false;
            _seen.Add(new Seen(place.Port.Name, game.Id, game.Started));
            if (_seen.Count > Most)
                _seen.RemoveAt(0);
            _log.Write($"Run: {place.Port.Name}'s cheats are on; a save written in this session is marked modded");
            try
            {
                AtomicFile.Write(_path, new JsonArray(_seen.Select(s => (JsonNode)new JsonObject
                {
                    ["port"] = s.Port,
                    ["process"] = s.Process,
                    ["started"] = s.Started.ToString("O", CultureInfo.InvariantCulture)
                }).ToArray()).ToJsonString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Write($"Run: the sessions played with cheats could not be kept: {e.Message}");
            }
            return true;
        }
    }

    public IReadOnlyList<GameSession> Mark(PortPlace place, IReadOnlyList<GameSession> sessions)
    {
        lock (_lock)
            return sessions.Select(s => s with { Cheats = _seen.Any(c => c.Port == place.Port.Name && (s.Run is { } run && run.Process == c.Process && (run.Loaded - c.Started).Duration() < Same || (s.Start - c.Started).Duration() < Same)) }).ToList();
    }
}
