#if DEBUG
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record BenchSet(string Name, string Kind, IReadOnlyList<string> Streams);

public sealed class BenchStore
{
    public static string File => Path.Combine(DataDir.Notes, "bench.json");

    readonly string _path;
    readonly Logger _log;
    readonly Dictionary<string, (string Name, string Note)> _rows = new(StringComparer.Ordinal);
    readonly List<BenchSet> _sets = new();

    public BenchStore(string path, Logger log)
    {
        _path = path;
        _log = log;
        Read();
    }

    public IReadOnlyList<BenchSet> Sets => _sets;

    public (string Name, string Note) Row(string key) => _rows.GetValueOrDefault(key, ("", ""));

    public void SetRow(string key, string name, string note)
    {
        if (name.Length == 0 && note.Length == 0)
            _rows.Remove(key);
        else
            _rows[key] = (name, note);
        Write();
    }

    public void AddSet(BenchSet set)
    {
        _sets.RemoveAll(s => s.Name == set.Name);
        _sets.Add(set);
        Write();
    }

    public void RemoveSet(string name)
    {
        _sets.RemoveAll(s => s.Name == name);
        Write();
    }

    void Read()
    {
        if (!System.IO.File.Exists(_path))
            return;
        try
        {
            var root = JsonNode.Parse(System.IO.File.ReadAllText(_path))?.AsObject();
            foreach (var (key, value) in root?["rows"]?.AsObject() ?? new JsonObject())
                _rows[key] = (value?["name"]?.GetValue<string>() ?? "", value?["note"]?.GetValue<string>() ?? "");
            foreach (var set in root?["sets"]?.AsArray() ?? new JsonArray())
                if (set?["name"]?.GetValue<string>() is { } name)
                    _sets.Add(new BenchSet(name, set["kind"]?.GetValue<string>() ?? "layers", set["streams"]?.AsArray().Select(s => s?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToList() ?? new List<string>()));
        }
        catch (Exception e)
        {
            _log.Write($"Bench: {_path} could not be read ({e.GetType().Name}: {e.Message}); it starts empty and is written anew");
        }
    }

    void Write()
    {
        try
        {
            var rows = new JsonObject();
            foreach (var (key, (name, note)) in _rows.OrderBy(r => r.Key, StringComparer.Ordinal))
                rows[key] = new JsonObject { ["name"] = name, ["note"] = note };
            var sets = new JsonArray();
            foreach (var set in _sets)
                sets.Add(new JsonObject { ["name"] = set.Name, ["kind"] = set.Kind, ["streams"] = new JsonArray(set.Streams.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()) });
            var root = new JsonObject { ["rows"] = rows, ["sets"] = sets };
            AtomicFile.Write(_path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        catch (Exception e)
        {
            _log.Write($"Bench: {_path} could not be written ({e.GetType().Name}: {e.Message})");
        }
    }
}

public sealed class BenchAudio : IAudioSource, IDisposable
{
    sealed class Layer
    {
        public required BgmPlayer Player;
        public required Func<float> Fader;
        public float Last = -1;
    }

    readonly AudioOut _out;
    readonly object _lock = new();
    readonly List<Layer> _layers = new();
    JukeboxScene? _scene;
    bool _started;

    public BenchAudio(Logger log) => _out = new AudioOut(log, "Bench", why => $"Bench: Windows' audio output failed ({why}); it stops", this);

    public bool Busy
    {
        get
        {
            lock (_lock)
                return _layers.Count > 0 || _scene is not null;
        }
    }

    public void Load(BgmScore score, Logger log, IReadOnlyList<(string Key, Func<float> Fader)> streams)
    {
        Stop();
        lock (_lock)
        {
            var seed = 1;
            foreach (var (key, fader) in streams)
            {
                var player = new BgmPlayer(BgmGraph.Single(key), score, seed++, log);
                if (player.Begin(null, Array.Empty<BgmSet>(), Array.Empty<BgmSet>(), true))
                    _layers.Add(new Layer { Player = player, Fader = fader });
                else
                    player.Release();
            }
            _started = false;
        }
        log.Write($"Bench: plays {string.Join(", ", streams.Select(s => s.Key))} together");
    }

    public void Load(JukeboxScene scene, Logger log)
    {
        Stop();
        lock (_lock)
            _scene = scene;
        log.Write($"Bench: plays {scene.Describe()}");
    }

    public void Play()
    {
        _out.Open();
        _out.Wake();
    }

    public void Stop()
    {
        lock (_lock)
        {
            foreach (var layer in _layers)
                layer.Player.Release();
            _layers.Clear();
            _scene?.Release();
            _scene = null;
            _started = false;
        }
    }

    public bool Mix(float[] mix, int frames)
    {
        lock (_lock)
        {
            if (_scene is { } scene)
            {
                scene.Mix(mix, 0, frames);
                return false;
            }
            if (_layers.Count == 0)
                return true;
            if (!_started)
            {
                if (_layers.Any(l => l.Player.Holding))
                    return false;
                _started = true;
            }
            foreach (var layer in _layers)
            {
                var target = Math.Clamp(layer.Fader(), 0, 1);
                var from = layer.Last < 0 ? target : layer.Last;
                layer.Player.Mix(mix, 0, frames, from * from, target * target);
                layer.Last = target;
            }
            return false;
        }
    }

    public void Failed() => Stop();

    public void Dispose()
    {
        Stop();
        _out.Dispose(TimeSpan.FromSeconds(2));
    }
}

public sealed class BenchView : JournalPageView
{
    sealed record Group(string Title, IReadOnlyList<string> Streams);

    sealed record Title(string Key, string Text, int Track, int Place, int Spot, JukeboxAge Age);

    sealed class StreamRow
    {
        public required string Key;
        public required KitCheckBox Tick;
        public required KitSlider Fader;
    }

    static readonly Group[] Groups =
    {
        new("Shop forms", new[] { "Shop_KakarikoVillage", "Shop_Market", "Shop_GoronCity", "Shop_ScrubBusiness" }),
        new("Minigame forms", new[] { "MiniGameShop", "MiniGameShop_Bombchu", "MiniGameShop_KakarikoVillage_TargetGame", "MiniGameShop_TreasureBoxGame" }),
        new("The Deku Tree", new[]
        {
            "InsideTheDekuTree_Melody_01", "InsideTheDekuTree_Melody_02", "InsideTheDekuTree_Melody_03",
            "InsideTheDekuTree_Low_01", "InsideTheDekuTree_Low_02", "InsideTheDekuTree_Low_03",
            "InsideTheDekuTree_Air_01", "InsideTheDekuTree_Air_02", "InsideTheDekuTree_Air_03", "InsideTheDekuTree_Air_04",
            "InsideTheDekuTree_WoodenNoise_01", "InsideTheDekuTree_WoodenNoise_02", "InsideTheDekuTree_WoodenNoise_03"
        }),
        new("The Forest Stage and its homes", new[]
        {
            "HyruleGarden", "Shop_SurfaceFair", "LostWood_SurfaceFair", "LostWood",
            "LostWood_0", "LostWood_1", "LostWood_2", "LostWood_3", "LostWood_4", "LostWood_5", "LostWood_6", "LostWood_7"
        }),
        new("Unplaced streams", new[]
        {
            "LonLonRanch", "LonLonRanch_Vocal_Child", "LonLonRanch_Vocal_Adult", "KokiriForest", "Kaepora_Outro",
            "Dungeon_Irony_03", "Dungeon_Irony_Cymbow", "Dungeon_Violin_01", "Dungeon_Violin_03", "InsideJabuJabuBelly_Roar_4"
        })
    };

    readonly Jukebox _jukebox;
    readonly Logger _log;
    readonly BenchStore _store;
    readonly BenchAudio _audio;
    readonly FlowLayoutPanel _list;
    readonly KitButton _together;
    readonly KitButton _stop;
    readonly TextBox _setName;
    readonly KitLabel _status;
    readonly List<StreamRow> _streams = new();
    readonly FlowLayoutPanel _sets;

    public BenchView(Jukebox jukebox, Logger log)
    {
        _jukebox = jukebox;
        _log = log;
        _store = new BenchStore(BenchStore.File, log);
        _audio = new BenchAudio(log);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Kit.Body, Padding = new Padding(S(12), S(10), S(12), S(6)), WrapContents = true };
        _together = Button("Play ticked together", PlayTicked);
        _stop = Button("Stop", () => _audio.Stop());
        _setName = new TextBox { Width = S(180), PlaceholderText = "Set name" };
        var layers = Button("Save ticked as layers", () => SaveSet("layers"));
        var forms = Button("Save ticked as forms", () => SaveSet("forms"));
        var clear = Button("Clear ticks", () => _streams.ForEach(s => s.Tick.Checked = false));
        _status = Label("", Kit.Muted);
        top.Controls.AddRange(new Control[] { _together, _stop, new KitField(_setName) { Margin = new Padding(S(12), S(3), S(6), S(3)) }, layers, forms, clear, _status });
        _list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Kit.Body, Padding = new Padding(S(12), 0, S(12), S(12)) };
        Kit.Theme(_list, "DarkMode_Explorer");
        KitScrollbar.Thin(_list);
        _sets = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Kit.Body, Margin = Padding.Empty };
        _list.Controls.Add(Heading("Saved sets"));
        _list.Controls.Add(_sets);
        foreach (var group in Groups)
        {
            _list.Controls.Add(Heading(group.Title));
            foreach (var name in group.Streams)
                _list.Controls.Add(StreamLine("BGM_" + name));
        }
        _list.Controls.Add(Heading("The ⚠ titles"));
        foreach (var title in Titles())
            _list.Controls.Add(TitleLine(title));
        Controls.Add(_list);
        Controls.Add(top);
        ShowSets();
    }

    static IEnumerable<Title> Titles()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < JukeboxTable.Tracks.Length; i++)
        {
            var track = JukeboxTable.Tracks[i];
            if (track.Title.Contains('⚠'))
                yield return new Title($"track:{track.Piece ?? track.Stream}", track.Title, i, -1, -1, JukeboxAge.Child);
            foreach (var control in track.Controls.Where(c => c.Label.Contains('⚠')))
                yield return new Title($"control:{track.Piece ?? track.Stream}:{control.Label}", $"{JukeboxNames.Clean(track.Title)} — {control.Label}", i, -1, -1, JukeboxAge.Child);
        }
        for (var p = 0; p < JukeboxTable.Places.Length; p++)
            foreach (var age in new[] { JukeboxAge.Child, JukeboxAge.Adult })
            {
                if (JukeboxTable.Places[p].At(age) is not { } here)
                    continue;
                for (var s = 0; s < here.Spots.Count; s++)
                {
                    var spot = here.Spots[s];
                    if (!spot.Title.Contains('⚠') || JukeboxTable.Tracks.Any(t => t.Title == spot.Title) || !seen.Add($"{spot.Title}|{spot.Ident}"))
                        continue;
                    yield return new Title($"spot:{JukeboxTable.Places[p].Button}:{spot.Ident}", $"{spot.Title} ({JukeboxTable.Places[p].Button}, {age})", -1, p, s, age);
                }
            }
    }

    KitButton Button(string text, Action act)
    {
        var button = new KitButton { Text = text, Margin = new Padding(0, S(3), S(6), S(3)) };
        button.Size = button.GetPreferredSize(Size.Empty);
        button.Click += (_, _) => act();
        return button;
    }

    KitLabel Label(string text, Color colour, int width = 0)
    {
        var label = new KitLabel { Text = text, ForeColor = colour, Font = Kit.Regular(Kit.BodySize, this), AutoSize = width == 0, Margin = new Padding(0, S(7), S(8), S(3)) };
        if (width > 0)
            label.Size = new Size(width, label.PreferredHeight);
        return label;
    }

    KitLabel Heading(string text) => new()
    {
        Text = text,
        ForeColor = Kit.Rim,
        Font = Kit.Bold(Kit.BodySize * 1.15f, this),
        AutoSize = true,
        Margin = new Padding(0, S(14), 0, S(4))
    };

    FlowLayoutPanel Line() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Kit.Body, Margin = new Padding(0, 0, 0, S(2)) };

    (KitField Name, KitField Note) Fields(string key)
    {
        var (name, note) = _store.Row(key);
        var nameBox = new TextBox { Width = S(200), Text = name, PlaceholderText = "Name" };
        var noteBox = new TextBox { Width = S(320), Text = note, PlaceholderText = "Note" };
        void Save() => _store.SetRow(key, nameBox.Text.Trim(), noteBox.Text.Trim());
        nameBox.TextChanged += (_, _) => Save();
        noteBox.TextChanged += (_, _) => Save();
        return (new KitField(nameBox) { Margin = new Padding(S(6), S(3), S(6), S(3)) }, new KitField(noteBox) { Margin = new Padding(0, S(3), 0, S(3)) });
    }

    Control StreamLine(string key)
    {
        var line = Line();
        var tick = new KitCheckBox { Text = "", AutoSize = true, Margin = new Padding(0, S(8), S(4), S(3)) };
        var fader = new KitSlider { Value = 1, Width = S(90), Margin = new Padding(S(6), S(8), S(6), S(3)) };
        var (name, note) = Fields(key);
        line.Controls.AddRange(new Control[] { tick, Label(key[4..], Kit.Text, S(300)), Button("Alone", () => PlayStreams(new[] { (key, (Func<float>)(() => fader.Value)) })), fader, name, note });
        _streams.Add(new StreamRow { Key = key, Tick = tick, Fader = fader });
        return line;
    }

    Control TitleLine(Title title)
    {
        var line = Line();
        var (name, note) = Fields(title.Key);
        line.Controls.AddRange(new Control[] { Label(title.Text, Kit.Text, S(420)), Button("Play", () => PlayTitle(title)), name, note });
        return line;
    }

    void ShowSets()
    {
        _sets.SuspendLayout();
        foreach (Control c in _sets.Controls)
            c.Dispose();
        _sets.Controls.Clear();
        if (_store.Sets.Count == 0)
            _sets.Controls.Add(Label("None yet: tick streams, name the set and save it as layers or forms.", Kit.Faint));
        foreach (var set in _store.Sets)
        {
            var line = Line();
            var name = set.Name;
            line.Controls.AddRange(new Control[]
            {
                Label($"{set.Name} — {set.Kind}: {string.Join(", ", set.Streams.Select(s => s.StartsWith("BGM_", StringComparison.Ordinal) ? s[4..] : s))}", Kit.Text),
                Button("Tick", () => _streams.ForEach(s => s.Tick.Checked = set.Streams.Contains(s.Key))),
                Button("Delete", () =>
                {
                    _store.RemoveSet(name);
                    ShowSets();
                })
            });
            _sets.Controls.Add(line);
        }
        _sets.ResumeLayout();
    }

    void SaveSet(string kind)
    {
        var ticked = _streams.Where(s => s.Tick.Checked).Select(s => s.Key).ToList();
        var name = _setName.Text.Trim();
        if (ticked.Count < 2 || name.Length == 0)
        {
            _status.Text = "A set needs a name and at least two ticked streams.";
            return;
        }
        _store.AddSet(new BenchSet(name, kind, ticked));
        _status.Text = $"Saved {name} as {kind}.";
        ShowSets();
    }

    void PlayTicked()
    {
        var ticked = _streams.Where(s => s.Tick.Checked).Select(s => (s.Key, (Func<float>)(() => s.Fader.Value))).ToList();
        if (ticked.Count == 0)
        {
            _status.Text = "Tick the streams to play together.";
            return;
        }
        PlayStreams(ticked);
    }

    void PlayStreams(IReadOnlyList<(string Key, Func<float> Fader)> streams)
    {
        if (_jukebox.Score is not { } score)
        {
            _status.Text = "The game's score is not read yet.";
            return;
        }
        _jukebox.Pause();
        _audio.Load(score, _log, streams);
        _audio.Play();
        _status.Text = $"Playing {string.Join(", ", streams.Select(s => s.Key[4..]))}.";
    }

    void PlayTitle(Title title)
    {
        if (_jukebox.Score is not { } score)
        {
            _status.Text = "The game's score is not read yet.";
            return;
        }
        _jukebox.Pause();
        var clock = JukeboxClock.Ticks(_jukebox.Seconds);
        var state = title.Track >= 0
            ? new JukeboxState(JukeboxMode.Track, -1, -1, title.Track, JukeboxAge.Child, clock, JukeboxLink.Running)
            : new JukeboxState(JukeboxMode.Place, title.Place, title.Spot, -1, title.Age, clock, JukeboxLink.Running);
        var scene = new JukeboxScene(score, _log, Environment.TickCount & int.MaxValue, state);
        scene.Start();
        _audio.Load(scene, _log);
        _audio.Play();
        _status.Text = $"Playing {JukeboxNames.Clean(title.Text)} at {JukeboxClock.Text(_jukebox.Seconds)}.";
    }

    public override void Entering() => _jukebox.Pause();

    public override void Leaving() => _audio.Stop();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _audio.Dispose();
        base.Dispose(disposing);
    }
}
#endif
