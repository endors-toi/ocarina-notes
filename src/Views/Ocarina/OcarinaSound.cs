using System.Collections.Concurrent;

namespace OcarinaNotes;

public sealed class OcarinaSound : IDisposable, IAudioSource
{
    const int Rate = AudioOut.Rate;
    const int Fade = Rate * 60 / 1000;
    const int Attack = Rate * 3 / 1000;
    const int LoopStart = Rate;
    const int Crossfade = Rate * 50 / 1000;
    const float NoteGain = 0.85f / 32768;
    const float SongGain = 0.9f / 32768;
    const float CentreGain = 0.7071f;
    const float Glide = 0.0014f;
    const string StreamFolder = "Sound/Resource/Stream";

    sealed class Sample
    {
        public Sample(short[] left, short[] right, short[]? centre)
        {
            Left = left;
            Right = right;
            Centre = centre;
            if (left.Length < LoopStart + Crossfade * 2)
                return;
            Tail = new float[Crossfade];
            var end = left.Length;
            for (var i = 0; i < Crossfade; i++)
            {
                var t = i / (float)Crossfade;
                Tail[i] = left[end - Crossfade + i] * (1 - t) + left[LoopStart + i] * t;
            }
        }

        public short[] Left { get; }
        public short[] Right { get; }
        public short[]? Centre { get; }
        public float[]? Tail { get; }
    }

    abstract class Voice
    {
        int _fading = -1;

        public bool Released => _fading >= 0;

        public void Release()
        {
            if (_fading < 0)
                _fading = Fade;
        }

        protected bool Envelope(out float gain)
        {
            gain = 1;
            if (_fading < 0)
                return true;
            if (_fading == 0)
                return false;
            gain = _fading / (float)Fade;
            _fading--;
            return true;
        }

        public abstract bool Mix(float[] mix, int frames);
    }

    sealed class NoteVoice : Voice
    {
        readonly Sample _sample;
        double _position;
        float _ratio;
        int _age;

        public NoteVoice(OcarinaNote note, Sample sample, float ratio)
        {
            Note = note;
            _sample = sample;
            _ratio = ratio;
            Target = ratio;
        }

        public OcarinaNote Note { get; }

        public float Target { get; set; }

        float Read(int index)
        {
            var data = _sample.Left;
            if (_sample.Tail is not { } tail)
                return data[index];
            var end = data.Length;
            if (index >= end)
                index -= end - LoopStart - Crossfade;
            return index >= end - Crossfade ? tail[index - (end - Crossfade)] : data[index];
        }

        public override bool Mix(float[] mix, int frames)
        {
            var end = _sample.Left.Length;
            var looped = _sample.Tail is not null;
            for (var i = 0; i < frames; i++)
            {
                if (!Envelope(out var gain))
                    return false;
                var at = (int)_position;
                if (!looped && at + 1 >= end)
                    return false;
                var first = Read(at);
                var value = first + (Read(at + 1) - first) * (float)(_position - at);
                _ratio += (Target - _ratio) * Glide;
                _position += _ratio;
                if (looped && _position >= end)
                    _position -= end - LoopStart - Crossfade;
                if (_age < Attack)
                    gain *= _age++ / (float)Attack;
                value *= gain * NoteGain;
                mix[i * 2] += value;
                mix[i * 2 + 1] += value;
            }
            return true;
        }
    }

    sealed class SongVoice : Voice
    {
        readonly Sample _sample;
        int _position;

        public SongVoice(Sample sample) => _sample = sample;

        public override bool Mix(float[] mix, int frames)
        {
            var left = _sample.Left;
            var right = _sample.Right;
            var centre = _sample.Centre;
            for (var i = 0; i < frames; i++)
            {
                if (!Envelope(out var gain) || _position >= left.Length)
                    return false;
                gain *= SongGain;
                var middle = centre is null ? 0 : centre[_position] * CentreGain;
                mix[i * 2] += (left[_position] + middle) * gain;
                mix[i * 2 + 1] += (right[_position] + middle) * gain;
                _position++;
            }
            return true;
        }
    }

    readonly Logger _log;
    readonly Func<string> _folder;
    readonly object _lock = new();
    readonly object _load = new();
    readonly List<Voice> _voices = new();
    readonly ConcurrentDictionary<string, Lazy<Sample?>> _samples = new(StringComparer.Ordinal);
    readonly AudioOut _out;
    string _samplesFrom = "";
    NoteVoice? _note;
    SongVoice? _song;
    bool _closed;
    int _generation;
    float _bend = 1;

    public OcarinaSound(Logger log, Func<string> folder)
    {
        _log = log;
        _folder = folder;
        _out = new AudioOut(log, "Ocarina sound", why => $"Play Ocarina: Windows' audio output failed ({why}); the ocarina stays silent until the next note", this);
    }

    public OcarinaNote? Sounding
    {
        get
        {
            lock (_lock)
                return _note is { Released: false } note ? note.Note : null;
        }
    }

    public void Preload()
    {
        Task.Run(() =>
        {
            foreach (var note in NoteTable.All)
                Load(NoteTable.Sample(note), false);
        });
    }

    public void Prepare(string name) => Task.Run(() => Load(name, true));

    public void Bend(float semitones) => Volatile.Write(ref _bend, MathF.Pow(2, semitones / 12));

    public void Press(OcarinaNote note)
    {
        Interlocked.Increment(ref _generation);
        if (Load(NoteTable.Sample(note), false) is not { } sample || !Open())
        {
            StopAll();
            return;
        }
        lock (_lock)
        {
            _note?.Release();
            _song?.Release();
            _song = null;
            _note = new NoteVoice(note, sample, Volatile.Read(ref _bend));
            _voices.Add(_note);
        }
        _out.Wake();
    }

    public void Release(OcarinaNote note)
    {
        lock (_lock)
            if (_note is { } sounding && sounding.Note == note)
            {
                sounding.Release();
                _note = null;
            }
    }

    public void ReleaseNotes()
    {
        lock (_lock)
        {
            _note?.Release();
            _note = null;
        }
    }

    public void PlaySong(string name, Action<bool>? started = null)
    {
        var generation = Interlocked.Increment(ref _generation);
        Task.Run(() =>
        {
            var sample = Load(name, true);
            var playing = false;
            if (sample is not null && Open())
                lock (_lock)
                    if (generation == _generation)
                    {
                        _song?.Release();
                        _song = new SongVoice(sample);
                        _voices.Add(_song);
                        playing = true;
                    }
            if (playing)
                _out.Wake();
            started?.Invoke(playing);
        });
    }

    public void StopSong()
    {
        Interlocked.Increment(ref _generation);
        lock (_lock)
        {
            _song?.Release();
            _song = null;
        }
    }

    public void StopAll()
    {
        Interlocked.Increment(ref _generation);
        lock (_lock)
        {
            foreach (var voice in _voices)
                voice.Release();
            _note = null;
            _song = null;
        }
    }

    Sample? Load(string name, bool stereo)
    {
        var folder = _folder() ?? "";
        lock (_load)
            if (!string.Equals(folder, _samplesFrom, StringComparison.OrdinalIgnoreCase))
            {
                _samples.Clear();
                _samplesFrom = folder;
            }
        return _samples.GetOrAdd(name, _ => new Lazy<Sample?>(() => Read(folder, name, stereo))).Value;
    }

    Sample? Read(string folder, string name, bool stereo)
    {
        var path = Path.Combine(folder, "romfs", StreamFolder, name + ".bwav");
        try
        {
            var sound = Bwav.Read(File.ReadAllBytes(path));
            if (sound.Rate != Rate)
                throw new InvalidDataException($"it runs at {sound.Rate} Hz, not {Rate}");
            var length = sound.Length;
            var left = Fit(sound.Channels[0], length);
            var right = stereo && sound.Channels.Count > 1 ? Fit(sound.Channels[1], length) : left;
            var centre = stereo && sound.Channels.Count > 2 ? Fit(sound.Channels[2], length) : null;
            return new Sample(left, right, centre);
        }
        catch (Exception e)
        {
            var why = e is FileNotFoundException or DirectoryNotFoundException ? "it is missing" : $"{e.GetType().Name}: {e.Message}";
            _log.Write($"Play Ocarina: the game's sound {name} could not be read ({why}); it stays silent");
            return null;
        }
    }

    static short[] Fit(short[] channel, int length) => channel.Length == length ? channel : channel[..length];

    bool Open() => _out.Open();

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
        {
            _voices.Clear();
            _note = null;
            _song = null;
        }
    }

    public bool Mix(float[] mix, int frames)
    {
        var bend = Volatile.Read(ref _bend);
        lock (_lock)
        {
            foreach (var voice in _voices)
                if (voice is NoteVoice note)
                    note.Target = bend;
            return AudioOut.MixAll(_voices, mix, frames, static (voice, mix, frames) => voice.Mix(mix, frames));
        }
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
