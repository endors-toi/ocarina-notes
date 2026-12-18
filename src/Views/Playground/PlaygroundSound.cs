using System.Collections.Concurrent;

namespace OcarinaNotes;

public sealed class PlaygroundSound : IDisposable, IAudioSource
{
    const int Rate = AudioOut.Rate;
    const string StreamFolder = "Sound/Resource/Stream";
    const float Gain = 0.8f / 32768;
    const int MostVoices = 12;

    sealed class Voice
    {
        public Voice(short[] samples, float gain)
        {
            Samples = samples;
            Gain = gain;
        }

        public short[] Samples { get; }
        public float Gain { get; }
        public int Position { get; set; }
    }

    readonly Logger _log;
    readonly string _folder;
    readonly object _lock = new();
    readonly List<Voice> _voices = new();
    readonly ConcurrentDictionary<string, Lazy<short[]?>> _samples = new(StringComparer.Ordinal);
    readonly AudioOut _out;
    bool _closed;

    public PlaygroundSound(Logger log, string folder)
    {
        _log = log;
        _folder = folder;
        _out = new AudioOut(log, "Playground sound", why => $"Playground: Windows' audio output failed ({why}); the table stays silent until the next sound", this);
    }

    public void Preload(IEnumerable<string> names)
    {
        var list = names.ToList();
        Task.Run(() =>
        {
            foreach (var name in list)
                Load(name);
        });
    }

    public void Play(string name, float gain)
    {
        if (_closed)
            return;
        Task.Run(() =>
        {
            if (Load(name) is not { } samples || !_out.Open())
                return;
            lock (_lock)
            {
                if (_voices.Count >= MostVoices)
                    _voices.RemoveAt(0);
                _voices.Add(new Voice(samples, gain));
            }
            _out.Wake();
        });
    }

    public void StopAll()
    {
        lock (_lock)
            _voices.Clear();
    }

    short[]? Load(string name) => _samples.GetOrAdd(name, _ => new Lazy<short[]?>(() => Read(name))).Value;

    short[]? Read(string name)
    {
        var path = Path.Combine(_folder, "romfs", StreamFolder, name + ".bwav");
        try
        {
            var sound = Bwav.Read(File.ReadAllBytes(path));
            if (sound.Rate != Rate)
                throw new InvalidDataException($"it runs at {sound.Rate} Hz, not {Rate}");
            var channel = sound.Channels[0];
            return channel.Length == sound.Length ? channel : channel[..sound.Length];
        }
        catch (Exception e)
        {
            var why = e is FileNotFoundException or DirectoryNotFoundException ? "it is missing" : $"{e.GetType().Name}: {e.Message}";
            _log.Write($"Playground: the game's sound {name} could not be read ({why}); it stays silent");
            return null;
        }
    }

    public bool Busy
    {
        get
        {
            lock (_lock)
                return _voices.Count > 0;
        }
    }

    public void Failed()
    {
        lock (_lock)
            _voices.Clear();
    }

    public bool Mix(float[] mix, int frames)
    {
        lock (_lock)
            return AudioOut.MixAll(_voices, mix, frames, static (voice, mix, frames) =>
            {
                var samples = voice.Samples;
                var gain = voice.Gain * Gain;
                var at = voice.Position;
                var count = Math.Min(frames, samples.Length - at);
                for (var i = 0; i < count; i++)
                {
                    var value = samples[at + i] * gain;
                    mix[i * 2] += value;
                    mix[i * 2 + 1] += value;
                }
                voice.Position = at + count;
                return voice.Position < samples.Length;
            });
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        if (!_out.Dispose(TimeSpan.FromSeconds(2)))
            return;
        lock (_lock)
            _voices.Clear();
    }
}
