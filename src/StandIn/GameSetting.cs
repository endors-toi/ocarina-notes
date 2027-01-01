using System.Text.Json;
using System.Text.Json.Serialization;

namespace OcarinaNotes;

public enum SettingState
{
    Unheard,
    On,
    Off
}

public sealed class GameSetting
{
    public const uint ZeldaNoteState = 0x45158091;
    public const uint Use = 0x316de7ac;
    public const uint NotUse = 0x870e68e9;

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    sealed class Contents
    {
        [JsonPropertyName("state")]
        public SettingState State { get; set; }

        [JsonPropertyName("learned")]
        public DateTime Learned { get; set; }

        [JsonPropertyName("shown_by")]
        public string ShownBy { get; set; } = "";

        [JsonPropertyName("capture")]
        public string? Capture { get; set; }
    }

    readonly Logger _log;
    readonly string _path;
    readonly object _lock = new();
    Contents _contents;

    public event Action? Changed;

    GameSetting(Logger log, string path, Contents contents)
    {
        _log = log;
        _path = path;
        _contents = contents;
    }

    public static SettingState? InSave(SaveFile? option) =>
        option?.UInt(ZeldaNoteState) is { } value ? value == Use ? SettingState.On : SettingState.Off : null;

    public SettingState Now(SaveFile? option) => InSave(option) ?? State;

    public static GameSetting Load(Logger log, string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Contents>(File.ReadAllText(path), Options) is { } loaded)
            {
                log.Write($"Setting: ZELDA NOTES {Describe(loaded.State)} in the game, as last heard {loaded.Learned:yyyy-MM-dd HH:mm:ss} ({loaded.ShownBy})");
                return new GameSetting(log, path, loaded);
            }
        }
        catch (Exception e)
        {
            log.Write($"Setting: could not read {Path.GetFileName(path)}: {e.Message}; the setting reads not heard yet");
        }
        return new GameSetting(log, path, new Contents { State = SettingState.Unheard });
    }

    public SettingState State
    {
        get
        {
            lock (_lock)
                return _contents.State;
        }
    }

    public DateTime? Learned
    {
        get
        {
            lock (_lock)
                return _contents.State == SettingState.Unheard ? null : _contents.Learned;
        }
    }

    public void Learn(SettingState state, string shownBy, string? capture)
    {
        lock (_lock)
        {
            if (_contents.State == state)
                return;
            _contents = new Contents { State = state, Learned = DateTime.Now, ShownBy = shownBy, Capture = capture is null ? null : Path.GetFileName(capture) };
            _log.Write($"Setting: ZELDA NOTES {Describe(state)} in the game, shown by {shownBy}{(capture is null ? "" : $" ({Path.GetFileName(capture)})")}");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, JsonSerializer.Serialize(_contents, Options));
            }
            catch (Exception e)
            {
                _log.Write($"Setting: could not save {Path.GetFileName(_path)}: {e.Message}");
            }
        }
        Changed?.Invoke();
    }

    public static string Describe(SettingState state) => state switch
    {
        SettingState.On => "on",
        SettingState.Off => "off",
        _ => "not heard yet"
    };
}
