using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public sealed class OcarinaView : JournalPageView
{
    const int Gap = 18;
    const int SheetMost = 440;
    const int PadLeast = 40;
    const int TickMs = 8;
    const int ShortestMs = 60;
    const float BendStep = 0.05f;
    const int MissMs = 650;
    const float GlowRest = 0.35f;
    const float GlowSeconds = 1.5f;
    const float MissSeconds = 0.6f;
    const float ScrollRate = 14f;
    const int PadHeight = 60;
    const int RowGap = 8;
    const float OpenSeconds = 0.28f;
    const string RecordingTitle = "Recording a melody";
    const string ReviewTitle = "Your melody";
    static readonly (string Name, uint Entry)[] Scarecrows = { ("Bonooru", 0x3339df55), ("Pierre", 0x1ca26dd7) };

    enum Mode
    {
        Free,
        Guided,
        Demo,
        Record,
        Review
    }

    sealed record Step(OcarinaNote Note, int Start, int End, MelodyNote? Source = null);

    readonly MapSync _sync;
    readonly DocumentStore _store;
    readonly Uploads _uploads;
    readonly MessageNames _names;
    readonly StudioArt _studio;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly Jukebox? _jukebox;
    readonly OcarinaSound _sound;
    readonly Compositions _compositions;
    readonly CompositionFiles _files;
    readonly Logger _log;
    readonly OcarinaInput _input;
    readonly KitCard _stageCard;
    readonly KitCard _galleryCard;
    readonly Panel _stage;
    readonly KitLabel _modeLabel;
    readonly KitLabel _inputLabel;
    readonly FlowLayoutPanel _actions;
    readonly KitButton _record;
    readonly KitButton _clear;
    readonly KitButton _stop;
    readonly KitButton _keep;
    readonly KitButton _discard;
    readonly KitButton _along;
    readonly KitButton _back;
    readonly TextBox _name;
    readonly KitField _nameField;
    readonly SheetCanvas _sheet;
    readonly NotePad _pad;
    readonly RecordingMark _recordingMark;
    readonly MelodyGallery _gallery;
    readonly LibraryButton _libraryButton;
    readonly (KitButton Button, string Text)[] _iconic;
    float _open;
    bool _library;
    readonly System.Windows.Forms.Timer _timer;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly HashSet<string> _unreadable = new(StringComparer.Ordinal);
    readonly Action _compositionsChanged;

    IReadOnlyList<Melody> _book = Array.Empty<Melody>();
    string? _bookFolder;
    bool _bookRead;
    int _bookReading;
    IReadOnlyList<(string Name, byte[]? Notes, Melody? Melody)> _scarecrows = Array.Empty<(string, byte[]?, Melody?)>();
    bool _scarecrowsRead;
    int _reading;
    Dictionary<string, bool>? _learned;
    object? _shown;
    string? _songSlot;

    Mode _mode = Mode.Free;
    readonly List<OcarinaNote> _played = new();
    List<OcarinaNote> _notes = new();
    NoteMark[] _marks = Array.Empty<NoteMark>();
    IReadOnlyList<float>? _bends;
    Melody? _target;
    int _next;
    bool _done;
    Melody? _pending;
    OcarinaNote _pendingNote;
    string _title = "";
    string? _count;
    double _glowAt = -1;
    double _missAt = -1;
    double _missResetAt = -1;
    float _offset;
    int? _manual;
    bool _dirty = true;
    IReadOnlyList<OcarinaNote> _sheetNotes = Array.Empty<OcarinaNote>();
    IReadOnlyList<NoteMark> _sheetMarks = Array.Empty<NoteMark>();
    double _lastFrame;

    List<Step>? _steps;
    double _playStart;
    int _playIndex;
    bool _playDown;

    readonly List<(OcarinaNote Note, double Down, double Up, List<BendPoint> Bend)> _take = new();
    int _takeHeld = -1;
    BendPoint _bendSeen;
    bool _playerBends;
    Melody? _review;

    int _held;
    bool _padShown;

    public OcarinaView(MapSync sync, DocumentStore store, Uploads uploads, MessageNames names, StudioArt studio, Config config, Action saveConfig, OcarinaSound sound, Compositions compositions, Logger log, Jukebox? jukebox)
    {
        _jukebox = jukebox;
        _sync = sync;
        _store = store;
        _uploads = uploads;
        _names = names;
        _studio = studio;
        _config = config;
        _saveConfig = saveConfig;
        _sound = sound;
        _compositions = compositions;
        _files = new CompositionFiles(compositions, log, FindForm);
        _log = log;
        _input = new OcarinaInput(log);

        _stage = new Panel { BackColor = Kit.Raised };
        _modeLabel = new KitLabel { AutoSize = false, ForeColor = Kit.Text, BackColor = Kit.Raised, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        _inputLabel = new KitLabel { AutoSize = false, ForeColor = Kit.Faint, BackColor = Kit.Raised, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
        _actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, BackColor = Kit.Raised, Margin = Padding.Empty, Padding = Padding.Empty };
        _record = MakeButton("Record", StartRecord);
        _record.Glyph = KitGlyph.Record;
        _record.GlyphColour = KitGlyphs.RecordRed;
        _clear = MakeButton("Clear", Clear);
        _clear.Glyph = KitGlyph.Clear;
        _stop = MakeButton("Stop", () => EndRecord(true));
        _stop.Glyph = KitGlyph.Stop;
        _name = new TextBox { Width = LogicalToDeviceUnits(180), MaxLength = Compositions.NameLength };
        _nameField = new KitField(_name) { Margin = new Padding(0, LogicalToDeviceUnits(2), LogicalToDeviceUnits(8), 0) };
        _name.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            Keep();
        };
        _keep = MakeButton("Keep", Keep);
        _discard = MakeButton("Discard", EnterFree);
        _along = MakeButton("Play along", () =>
        {
            if (_target is { } melody)
                StartGuided(melody);
        });
        _back = MakeButton("Back to Free Play", EnterFree);
        _actions.Controls.Add(_nameField);
        foreach (var button in new[] { _record, _clear, _stop, _keep, _discard, _along, _back })
            _actions.Controls.Add(button);
        _iconic = new[] { (_record, "Record"), (_clear, "Clear"), (_stop, "Stop") };
        _sheet = new SheetCanvas(studio);
        _sheet.Paged += Page;
        _sheet.Expand += () => ShowLibrary(false);
        _pad = new NotePad(studio);
        _recordingMark = new RecordingMark { Visible = false };
        _stage.Controls.Add(_recordingMark);
        _stage.Controls.Add(_modeLabel);
        _stage.Controls.Add(_actions);
        _stage.Controls.Add(_sheet);
        _stage.Controls.Add(_pad);
        _stage.Controls.Add(_inputLabel);
        _libraryButton = new LibraryButton { BackColor = Kit.Raised };
        _libraryButton.Click += (_, _) => ShowLibrary(!_library);
        _stage.Controls.Add(_libraryButton);
        _stage.Layout += (_, _) => LayoutStage();
        _stageCard = new KitCard("Ocarina", _stage, boxed: true);

        _gallery = new MelodyGallery(studio, StartDemo, StartGuided, _files.Rename, _files.Export, melody => _files.Delete(melody, () =>
        {
            if (_target?.Id == melody.Id)
                EnterFree();
        }));
        _galleryCard = new KitCard("Library", _gallery, boxed: true) { Visible = false };
        Controls.Add(_stageCard);
        Controls.Add(_galleryCard);

        _timer = new System.Windows.Forms.Timer { Interval = TickMs };
        _timer.Tick += (_, _) => Frame();
        var ui = SynchronizationContext.Current;
        _compositionsChanged = () => ui?.Post(_ =>
        {
            if (!IsDisposed)
                Rebuild();
        }, null);
        _compositions.Changed += _compositionsChanged;
        Kit.Follow(this, () =>
        {
            ApplyFonts();
            PerformLayout();
            Invalidate(true);
        });
        ApplyFonts();
        EnterFree();
    }

    KitButton MakeButton(string text, Action click)
    {
        var button = new KitButton { Text = text, AutoSize = true, Margin = new Padding(0, 0, LogicalToDeviceUnits(8), 0), BackColor = Kit.Raised, TabStop = false };
        button.Click += (_, _) => click();
        return button;
    }

    void ApplyFonts()
    {
        _modeLabel.Font = Kit.Bold(Kit.BodySize * 1.1f, this);
        _inputLabel.Font = Kit.Regular(Kit.BodySize * 0.9f, this);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        if (_open <= 0f)
        {
            _stageCard.Bounds = new Rectangle(0, 0, Width, Height);
            return;
        }
        var compact = Compact();
        var t = _open * _open * (3f - 2f * _open);
        int Lerp(int from, int to) => (int)Math.Round(from + (to - from) * t);
        _stageCard.Bounds = new Rectangle(0, 0, Lerp(Width, compact.Width), Lerp(Height, compact.Height));
        var top = _stageCard.Bottom + S(Gap);
        _galleryCard.Bounds = new Rectangle(0, top, Width, Math.Max(0, Height - top));
    }

    Rectangle Compact() => new(0, 0, Width, Math.Min(Height, S(SheetPainter.StreamHeight)));

    void ShowLibrary(bool library)
    {
        if (_library == library)
            return;
        _library = library;
        _libraryButton.Open = library;
        _stageCard.Bare = library;
        _sheet.Compact = library;
        var back = library ? Kit.Body : Kit.Raised;
        _stage.BackColor = back;
        _sheet.BackColor = back;
        _actions.BackColor = back;
        _libraryButton.BackColor = back;
        foreach (Control control in _actions.Controls)
            if (control is KitButton)
                control.BackColor = back;
        _manual = null;
        foreach (var (button, text) in _iconic)
            button.Text = library ? "" : text;
        if (library)
            _galleryCard.Visible = true;
        PerformLayout();
        _stage.PerformLayout();
        _sheet.Select();
    }

    void CloseLibrary()
    {
        ShowLibrary(false);
        _open = 0f;
        _galleryCard.Visible = false;
        PerformLayout();
    }

    void Unfold(float dt)
    {
        var goal = _library ? 1f : 0f;
        if (_open == goal)
            return;
        _open = goal > _open ? Math.Min(goal, _open + dt / OpenSeconds) : Math.Max(goal, _open - dt / OpenSeconds);
        if (_open <= 0f)
            _galleryCard.Visible = false;
        PerformLayout();
    }

    int StageTop() => Math.Max(_actions.GetPreferredSize(Size.Empty).Height, _modeLabel.Font.Height + S(6));

    int InputHeight() => _inputLabel.Font.Height + S(4);

    void LayoutStage()
    {
        var w = _stage.ClientSize.Width;
        var h = _stage.ClientSize.Height;
        if (w <= 0 || h <= 0)
            return;
        var actions = _actions.GetPreferredSize(Size.Empty);
        var library = _libraryButton.GetPreferredSize(Size.Empty);
        _modeLabel.Visible = !_library;
        _recordingMark.Visible = !_library && _mode == Mode.Record;
        _pad.Visible = !_library;
        if (_library)
        {
            _inputLabel.Visible = false;
            _libraryButton.Bounds = new Rectangle(Math.Max(0, w - library.Width), Math.Max(0, (h - library.Height) / 2), Math.Min(w, library.Width), Math.Min(h, library.Height));
            _actions.Bounds = new Rectangle(Math.Max(0, _libraryButton.Left - S(RowGap) - actions.Width), Math.Max(0, (h - actions.Height) / 2), Math.Min(w, actions.Width), Math.Min(h, actions.Height));
            _sheet.Bounds = new Rectangle(0, 0, Math.Max(0, _actions.Left - S(Gap)), h);
            return;
        }
        var top = StageTop();
        _actions.Bounds = new Rectangle(Math.Max(0, w - actions.Width), 0, Math.Min(w, actions.Width), top);
        var mark = _mode == Mode.Record ? _modeLabel.Font.Height : 0;
        _recordingMark.Bounds = new Rectangle(0, (top - mark) / 2, mark, mark);
        var labelLeft = mark > 0 ? mark + S(8) : 0;
        _modeLabel.Bounds = new Rectangle(labelLeft, 0, Math.Max(0, w - actions.Width - S(8) - labelLeft), top);
        var inputHeight = Math.Max(InputHeight(), library.Height);
        var sheetTop = top + S(RowGap);
        var want = Math.Min(SheetPainter.HeightFor(w), S(SheetMost));
        int Room(int padHeight) => h - sheetTop - S(RowGap) - padHeight - S(2) - inputHeight;
        var pad = S(PadHeight);
        if (Room(pad) < want)
            pad = Math.Max(S(PadLeast), pad - (want - Room(pad)));
        _libraryButton.Bounds = new Rectangle(Math.Max(0, w - library.Width), h - inputHeight + (inputHeight - library.Height) / 2, Math.Min(w, library.Width), library.Height);
        _inputLabel.Visible = true;
        _inputLabel.Bounds = new Rectangle(0, h - inputHeight, Math.Max(0, _libraryButton.Left - S(RowGap)), inputHeight);
        _pad.Bounds = new Rectangle(0, Math.Max(top, h - inputHeight - S(2) - pad), w, pad);
        _sheet.Bounds = new Rectangle(0, sheetTop, w, Math.Max(0, _pad.Top - S(RowGap) - sheetTop));
    }

    public override void Entering()
    {
        _jukebox?.Pause();
        _input.Read(_config.Selected, _config.GameFolder, _config.N64Mode);
        _input.FineTimer(true);
        _padShown = _input.PadConnected;
        ApplyFaces();
        _sound.Preload();
        ReadBook();
        ReadSongs();
        _shown = null;
        Tick();
        _lastFrame = _clock.Elapsed.TotalSeconds;
        _timer.Start();
        _sheet.Select();
    }

    public override void Leaving()
    {
        CloseLibrary();
        _timer.Stop();
        StopPlayer();
        _sound.StopAll();
        if (_mode == Mode.Record)
            EndRecord(false);
        _held = 0;
        _pad.Held = 0;
        _sound.Bend(0);
        _input.Release();
    }

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries) => ReadSongs();

    public override void ArtChanged()
    {
        _sheet.Invalidate();
        _pad.Invalidate();
        _gallery.Invalidate();
    }

    public override void RefreshView() => Tick();

    public override void Tick()
    {
        if (IsDisposed)
            return;
        if (!string.Equals(_bookFolder, _config.GameFolder, StringComparison.OrdinalIgnoreCase))
            ReadBook();
        if (_sync.Game.Slot?.Hash != _songSlot)
            ReadSongs();
        var version = (GameProgress.Version(_sync), _config.SpoilerSongs);
        if (Equals(version, _shown))
            return;
        _shown = version;
        try
        {
            _learned = null;
            if (GameProgress.Lists(_sync) is { } lists && lists.List(Quests.SongList) is { } score && score.Length == MapSync.ListBytes(Quests.SongList))
                _learned = ProgressNames.OcarinaScore.ToDictionary(e => e.Name[MelodyBook.ItemPrefix.Length..], e => GameProgress.Bit(score, e.Bit), StringComparer.Ordinal);
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: could not read the songs Link has learned: {e.GetType().Name}: {e.Message}");
        }
        if (_target is { } target && Hidden(target))
            EnterFree();
        Rebuild();
    }

    bool Hidden(Melody melody) => _config.SpoilerSongs && melody.Kind == MelodyKind.ScoreBook && !(melody.Song is { } song && _learned?.GetValueOrDefault(song) == true);

    IEnumerable<Melody> Recognizable()
    {
        foreach (var melody in _book)
            if (!Hidden(melody))
                yield return melody;
        foreach (var (_, _, melody) in _scarecrows)
            if (melody is { Kind: MelodyKind.Bonooru, Notes.Count: > 0 })
                yield return melody;
        if (_config.RecognizeCompositions)
            foreach (var composition in _compositions.All)
                yield return AsMelody(composition);
    }

    static Melody AsMelody(Composition composition) =>
        new($"composition:{composition.Id}", composition.Name, null, -1, MelodyKind.Composition, composition.Notes)
        {
            Id = composition.Id,
            Made = composition.Made
        };

    void ReadBook()
    {
        var folder = _config.GameFolder;
        _bookFolder = folder;
        var reading = ++_bookReading;
        Task.Run(() => MelodyBook.Read(folder, _names, _log)).ContinueWith(read =>
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed || reading != _bookReading)
                        return;
                    _book = read.IsCompletedSuccessfully ? read.Result : Array.Empty<Melody>();
                    _bookRead = true;
                    Rebuild();
                });
            }
            catch (InvalidOperationException)
            {
            }
        }, TaskScheduler.Default);
    }

    static byte[]? Trimmed(byte[]? bytes)
    {
        if (bytes is null)
            return null;
        var length = bytes.Length;
        while (length > 0 && bytes[length - 1] == 0)
            length--;
        return length == 0 ? null : bytes[..length];
    }

    void ReadSongs()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        var reading = ++_reading;
        var slot = _sync.Game.Slot;
        var loadedAt = _sync.Game.LoadedAt;
        _songSlot = slot?.Hash;
        Task.Run(() => (Heard: TodaysRecord.LatestSongs(_store, _uploads), Saved: Scarecrows.Select(s => slot?.Progress.Binary(s.Entry)).ToList())).ContinueWith(read =>
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed || reading != _reading)
                        return;
                    if (read.Exception is { } failed)
                    {
                        _log.Write($"Play Ocarina: could not read the scarecrows' songs: {failed.GetBaseException().Message}");
                        return;
                    }
                    var (latest, saved) = read.Result;
                    var songs = new List<(string, byte[]?, Melody?)>();
                    for (var i = 0; i < Scarecrows.Length; i++)
                    {
                        var name = Scarecrows[i].Name;
                        var song = latest.FirstOrDefault(s => s.Scarecrow == name);
                        var heard = song is not null && (slot is null || (loadedAt is { } at && song.Upload.Completed >= at));
                        var bytes = heard ? song!.Notes : Trimmed(saved[i]);
                        var source = heard ? $"upload {song!.Upload.Id}" : $"{slot?.Name} of the save";
                        Melody? melody = null;
                        if (bytes is not null)
                        {
                            if (SongReader.Read(bytes) is { } notes)
                                melody = MelodyBook.Scarecrow(name, notes, _names);
                            else if (_unreadable.Add(source + name))
                                _log.Write($"Play Ocarina: {name}'s song from {source} does not decode; shown as unreadable");
                        }
                        songs.Add((name, bytes, melody));
                    }
                    _scarecrows = songs;
                    _scarecrowsRead = true;
                    Rebuild();
                });
            }
            catch (InvalidOperationException)
            {
            }
        }, TaskScheduler.Default);
    }

    void Rebuild()
    {
        if (IsDisposed)
            return;
        var items = new List<GalleryItem>();
        var recordings = new List<GalleryItem>();
        foreach (var melody in _book)
        {
            var hidden = Hidden(melody);
            var learned = melody.Song is { } song ? _learned?.GetValueOrDefault(song) : null;
            var status = learned switch
            {
                true => "Learned",
                false => "Not yet learned",
                _ => ""
            };
            items.Add(new GalleryItem(melody, hidden, status, learned == true, !hidden, false));
        }
        foreach (var (name, notes, melody) in _scarecrows)
        {
            if (melody is { Notes.Count: > 0 })
                items.Add(new GalleryItem(melody, false, Count(melody.Notes.Count), false, true, false));
            else
            {
                var placeholder = MelodyBook.Scarecrow(name, Array.Empty<SongNote>(), _names);
                items.Add(new GalleryItem(placeholder, false, notes is null ? "Nothing taught yet" : "Unreadable", false, false, false));
            }
        }
        foreach (var composition in _compositions.All)
        {
            var melody = AsMelody(composition);
            recordings.Add(new GalleryItem(melody, false, $"{Count(melody.Notes.Count)} · made {When.Short(composition.Made)}", false, true, true));
        }
        var ready = _bookRead && _scarecrowsRead;
        var total = _book.Count;
        var tally = _learned is { } learnedSongs && total > 0
            ? $"{_book.Count(m => m.Song is { } s && learnedSongs.GetValueOrDefault(s))} of {total} learned"
            : "";
        _gallery.Show(new[]
        {
            new GallerySection("Learned Songs", tally, items, ready ? "No songs could be read from the game's install." : "Reading the songs…"),
            new GallerySection("Recordings", recordings.Count > 0 ? Count(recordings.Count, "recording") : "", recordings, "No recordings yet.", new (string, Action)[] { ("Import songs", _files.Import) })
        }, Quests.UnopenedTitle(_names));
    }

    internal static string Count(int notes, string unit = "note") => $"{notes} {unit}{(notes == 1 ? "" : "s")}";

    string PlayTitle => _names.OcarinaText("PlayOcarina") ?? "Play a note";

    string Played(string name)
    {
        var line = _names.PlayedLine;
        return line is null
            ? $"You played {MessageNames.Highlight}{name}{MessageNames.Highlight}!"
            : line.Replace(MessageNames.Value.ToString(), name);
    }

    static string Named(string title) => $"{MessageNames.Highlight}{title}{MessageNames.Highlight}";

    void Show(Melody melody, NoteMark mark)
    {
        Show(melody.Sequence, mark);
        _bends = melody.Bends;
    }

    void Show(IEnumerable<OcarinaNote> notes, NoteMark mark)
    {
        _bends = null;
        _notes = notes.ToList();
        _marks = Enumerable.Repeat(mark, _notes.Count).ToArray();
        _dirty = true;
    }

    void Mark(int index, NoteMark mark)
    {
        if (index < 0 || index >= _marks.Length || _marks[index] == mark)
            return;
        _marks[index] = mark;
        _dirty = true;
    }

    void MarkAll(NoteMark mark)
    {
        for (var i = 0; i < _marks.Length; i++)
            _marks[i] = mark;
        _dirty = true;
    }

    void SetMode(Mode mode)
    {
        _mode = mode;
        _manual = null;
        var name = _target?.Title ?? "";
        _modeLabel.Text = mode switch
        {
            Mode.Guided => $"Guided Play · {name}",
            Mode.Demo => $"Demo Play · {name}",
            Mode.Record => "Composer · recording",
            Mode.Review => "Composer · name your melody",
            _ => "Free Play"
        };
        _record.Visible = mode == Mode.Free;
        _clear.Visible = mode == Mode.Free;
        _stop.Visible = mode == Mode.Record;
        _nameField.Visible = mode == Mode.Review;
        _keep.Visible = mode == Mode.Review;
        _discard.Visible = mode == Mode.Review;
        _along.Visible = mode == Mode.Demo;
        _back.Visible = mode is Mode.Guided or Mode.Demo;
        LayoutStage();
        _dirty = true;
    }

    void EnterFree()
    {
        StopPlayer();
        _take.Clear();
        _takeHeld = -1;
        _review = null;
        _target = null;
        _played.Clear();
        _done = false;
        _count = null;
        _glowAt = -1;
        _missAt = -1;
        _missResetAt = -1;
        _title = PlayTitle;
        Show(Array.Empty<OcarinaNote>(), NoteMark.Idle);
        SetMode(Mode.Free);
    }

    void Clear()
    {
        _sound.StopSong();
        EnterFree();
    }

    void StartDemo(Melody melody)
    {
        if (Hidden(melody) || melody.Notes.Count == 0)
            return;
        StopPlayer();
        _sound.StopAll();
        _target = melody;
        _done = false;
        _count = null;
        _glowAt = -1;
        _missAt = -1;
        _missResetAt = -1;
        if (melody.Kind == MelodyKind.ScoreBook && melody.Song is { } song)
        {
            _done = true;
            _title = Played(melody.Title);
            _glowAt = _clock.Elapsed.TotalSeconds;
            Show(melody, NoteMark.Lit);
            SetMode(Mode.Demo);
            _sound.PlaySong($"Ocarina_{song}");
            return;
        }
        _title = Named(melody.Title);
        Show(melody, NoteMark.Idle);
        SetMode(Mode.Demo);
        StartPlayer(melody);
    }

    void StartGuided(Melody melody)
    {
        if (Hidden(melody) || melody.Notes.Count == 0)
            return;
        StopPlayer();
        _sound.StopAll();
        _target = melody;
        _title = Named(melody.Title);
        SetMode(Mode.Guided);
        ResetGuided();
    }

    void ResetGuided()
    {
        if (_target is not { } target)
            return;
        _next = 0;
        _done = false;
        _glowAt = -1;
        _missResetAt = -1;
        _title = Named(target.Title);
        Show(target, NoteMark.Pending);
        _count = $"0 / {target.Notes.Count}";
    }

    void StartRecord()
    {
        StopPlayer();
        _sound.StopSong();
        _take.Clear();
        _takeHeld = -1;
        _target = null;
        _glowAt = -1;
        _title = RecordingTitle;
        Show(Array.Empty<OcarinaNote>(), NoteMark.Idle);
        _count = $"0 / {Compositions.MostNotes}";
        SetMode(Mode.Record);
    }

    void EndRecord(bool listen)
    {
        if (_mode != Mode.Record)
            return;
        var now = _clock.Elapsed.TotalSeconds;
        if (_takeHeld >= 0)
        {
            _take[_takeHeld] = _take[_takeHeld] with { Up = now };
            _takeHeld = -1;
        }
        if (_take.Count == 0)
        {
            EnterFree();
            return;
        }
        var notes = new List<MelodyNote>();
        for (var i = 0; i < _take.Count; i++)
        {
            var (note, down, up, bend) = _take[i];
            var length = Math.Max(ShortestMs, (int)Math.Round((up - down) * 1000));
            var rest = i + 1 < _take.Count ? Math.Max(0, (int)Math.Round((_take[i + 1].Down - up) * 1000)) : 0;
            notes.Add(new MelodyNote(note, length, rest, bend.Any(p => p.By != 0) ? bend.Where(p => p.At <= length).ToList() : null));
        }
        _take.Clear();
        _review = new Melody("review", ReviewTitle, null, -1, MelodyKind.Composition, notes);
        _target = _review;
        _count = null;
        _title = Named(ReviewTitle);
        Show(_review, NoteMark.Idle);
        _name.Text = _compositions.NextName();
        SetMode(Mode.Review);
        if (listen)
            StartPlayer(_review);
    }

    void Keep()
    {
        if (_mode != Mode.Review || _review is not { } review)
            return;
        var name = Compositions.Fit(_name.Text);
        if (name.Length == 0)
            name = _compositions.NextName();
        StopPlayer();
        _compositions.Add(name, review.Notes);
        EnterFree();
        _sheet.Focus();
        _sheet.Select();
    }

    void Page(int direction)
    {
        var shown = _sheet.Shown;
        if (_notes.Count <= shown)
            return;
        var current = _manual ?? (int)Math.Round(_offset);
        _manual = Math.Clamp(current + direction * shown, 0, _notes.Count - shown);
    }

    void Press(OcarinaNote note)
    {
        StopPlayer();
        _sound.Press(note);
        switch (_mode)
        {
            case Mode.Demo:
                EnterFree();
                FreeNote(note);
                break;
            case Mode.Free:
                FreeNote(note);
                break;
            case Mode.Guided:
                GuidedNote(note);
                break;
            case Mode.Record:
                RecordDown(note);
                break;
        }
    }

    void Release(OcarinaNote note)
    {
        if (_steps is null || !_playDown)
            _sound.Release(note);
        if (_mode == Mode.Record)
            RecordUp(note);
        if (_pending is { } melody && note == _pendingNote)
            PlayOut(melody);
    }

    void FreeNote(OcarinaNote note)
    {
        if (_done)
        {
            _done = false;
            _glowAt = -1;
            _title = PlayTitle;
            Show(Array.Empty<OcarinaNote>(), NoteMark.Idle);
        }
        _played.Add(note);
        if (_played.Count > Compositions.MostNotes)
            _played.RemoveRange(0, _played.Count - Compositions.MostNotes);
        _notes.Add(note);
        if (_notes.Count > Compositions.MostNotes)
            _notes.RemoveRange(0, _notes.Count - Compositions.MostNotes);
        _marks = Enumerable.Repeat(NoteMark.Idle, _notes.Count).ToArray();
        _dirty = true;
        if (MelodyBook.Recognize(_played, Recognizable()) is not { } melody)
            return;
        _played.Clear();
        if (melody.ItemId == JukeboxLive.SunSongItem && _jukebox is { HasPlayed: true })
            _jukebox.SunSong();
        _target = melody;
        Complete(melody, note);
    }

    void GuidedNote(OcarinaNote note)
    {
        if (_target is not { } target)
            return;
        if (_done || _missResetAt >= 0)
            ResetGuided();
        if (_next >= target.Notes.Count)
            return;
        if (target.Notes[_next].Note == note)
        {
            Mark(_next, NoteMark.Lit);
            _next++;
            _manual = null;
            _count = $"{_next} / {target.Notes.Count}";
            if (_next == target.Notes.Count)
                Complete(target, note);
            return;
        }
        Mark(_next, NoteMark.Missed);
        _missAt = _clock.Elapsed.TotalSeconds;
        _missResetAt = _missAt + MissMs / 1000.0;
    }

    void Complete(Melody melody, OcarinaNote last)
    {
        _done = true;
        _title = Played(melody.Title);
        _glowAt = _clock.Elapsed.TotalSeconds;
        Show(melody, NoteMark.Lit);
        if ((_held & NoteTable.Mask(last)) != 0)
        {
            _pending = melody;
            _pendingNote = last;
            if (melody.Kind == MelodyKind.ScoreBook && melody.Song is { } held)
                _sound.Prepare($"Ocarina_{held}");
            return;
        }
        PlayOut(melody);
    }

    void PlayOut(Melody melody)
    {
        _pending = null;
        _sound.ReleaseNotes();
        if (melody.Kind == MelodyKind.ScoreBook && melody.Song is { } song)
            _sound.PlaySong($"Ocarina_{song}");
        else
            StartPlayer(melody);
    }

    void RecordDown(OcarinaNote note)
    {
        var now = _clock.Elapsed.TotalSeconds;
        if (_takeHeld >= 0)
            _take[_takeHeld] = _take[_takeHeld] with { Up = now };
        if (_take.Count >= Compositions.MostNotes)
        {
            EndRecord(true);
            return;
        }
        _take.Add((note, now, now, new List<BendPoint>()));
        _takeHeld = _take.Count - 1;
        _notes.Add(note);
        _marks = Enumerable.Repeat(NoteMark.Idle, _notes.Count).ToArray();
        _marks[^1] = NoteMark.Lit;
        _count = $"{_take.Count} / {Compositions.MostNotes}";
        _dirty = true;
    }

    void RecordUp(OcarinaNote note)
    {
        if (_takeHeld < 0 || _take[_takeHeld].Note != note)
            return;
        _take[_takeHeld] = _take[_takeHeld] with { Up = _clock.Elapsed.TotalSeconds };
        Mark(_takeHeld, NoteMark.Idle);
        _takeHeld = -1;
        if (_take.Count >= Compositions.MostNotes)
            EndRecord(true);
    }

    void RecordBend(double now)
    {
        if (_mode != Mode.Record || _takeHeld < 0)
            return;
        var take = _take[_takeHeld];
        var at = Math.Max(0, (int)Math.Round((now - take.Down) * 1000));
        var by = MathF.Round(_input.Bend, 2);
        var points = take.Bend;
        if (points.Count == 0)
            points.Add(new BendPoint(0, by));
        else
        {
            var last = points[^1];
            if (by != last.By && (Math.Abs(by - last.By) >= BendStep || by == 0 || Math.Abs(by) >= OcarinaInput.BendMost))
            {
                if (_bendSeen.At > last.At)
                    points.Add(last with { At = _bendSeen.At });
                points.Add(new BendPoint(at, by));
            }
        }
        _bendSeen = new BendPoint(at, by);
    }

    void StartPlayer(Melody melody)
    {
        StopPlayer();
        var steps = new List<Step>();
        var t = 0;
        foreach (var note in melody.Notes)
        {
            var end = t + Math.Max(ShortestMs, note.Length);
            steps.Add(new Step(note.Note, t, end, note));
            t = end + note.Rest;
        }
        _steps = steps;
        _playerBends = steps.Any(s => s.Source?.Bend is not null);
        _playStart = _clock.Elapsed.TotalSeconds;
        _playIndex = 0;
        _playDown = false;
        _manual = null;
    }

    void StopPlayer()
    {
        _pending = null;
        if (_steps is null)
            return;
        if (_playDown && _playIndex < _steps.Count)
            _sound.Release(_steps[_playIndex].Note);
        _steps = null;
        _playDown = false;
        EndBends();
        Settle();
    }

    void EndBends()
    {
        if (!_playerBends)
            return;
        _playerBends = false;
        _sound.Bend(_input.Bend);
    }

    void Settle() => MarkAll(_done ? NoteMark.Lit : NoteMark.Idle);

    void TickPlayer(double now)
    {
        if (_steps is not { } steps)
            return;
        var t = (now - _playStart) * 1000;
        while (_playIndex < steps.Count)
        {
            var step = steps[_playIndex];
            if (!_playDown)
            {
                if (t < step.Start)
                    break;
                if (_playerBends)
                    _sound.Bend(step.Source?.BendAt(0) ?? 0);
                _sound.Press(step.Note);
                _playDown = true;
                for (var i = 0; i < _marks.Length; i++)
                    Mark(i, i == _playIndex ? NoteMark.Lit : NoteMark.Idle);
            }
            if (t < step.End)
                break;
            _sound.Release(step.Note);
            _playDown = false;
            Mark(_playIndex, NoteMark.Idle);
            _playIndex++;
        }
        if (_playIndex < steps.Count)
        {
            if (_playDown && _playerBends)
                _sound.Bend(steps[_playIndex].Source?.BendAt(t - steps[_playIndex].Start) ?? 0);
            return;
        }
        _steps = null;
        EndBends();
        Settle();
    }

    void Frame()
    {
        if (IsDisposed || !Visible)
            return;
        var now = _clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(now - _lastFrame, 0, 0.25);
        _lastFrame = now;
        var held = _input.Poll(this, !TextFocused()) | _pad.MouseHeld;
        if (!_playerBends)
            _sound.Bend(_input.Bend);
        var changed = held ^ _held;
        if (changed != 0)
        {
            var before = _held;
            _held = held;
            foreach (var note in NoteTable.All)
                if ((changed & NoteTable.Mask(note)) != 0 && (before & NoteTable.Mask(note)) != 0)
                    Release(note);
            foreach (var note in NoteTable.All)
                if ((changed & NoteTable.Mask(note)) != 0 && (held & NoteTable.Mask(note)) != 0)
                    Press(note);
            _pad.Held = held;
        }
        RecordBend(now);
        if (_input.PadConnected != _padShown)
        {
            _padShown = _input.PadConnected;
            ApplyFaces();
        }
        Unfold(dt);
        if (_recordingMark.Visible)
            _recordingMark.Phase = (float)now;
        TickPlayer(now);
        if (_missResetAt >= 0 && now >= _missResetAt && _mode == Mode.Guided)
            ResetGuided();
        UpdateSheet(now, dt);
    }

    void ApplyFaces()
    {
        var style = _config.N64Mode ? FaceStyle.N64 : _input.PadConnected ? FaceStyle.Xbox : FaceStyle.Game;
        if (ButtonFaces.Use(style, _input.Bindings))
        {
            _sheet.Invalidate();
            _pad.Invalidate();
            _gallery.Invalidate();
        }
        _inputLabel.Text = _input.Describe();
    }

    bool TextFocused()
    {
        Control? active = FindForm()?.ActiveControl;
        while (active is ContainerControl { ActiveControl: { } inner })
            active = inner;
        return active is TextBoxBase;
    }

    void UpdateSheet(double now, float dt)
    {
        var shown = _sheet.Shown;
        var count = _notes.Count;
        var focus = _mode switch
        {
            Mode.Guided => _next,
            _ when _steps is not null => _playIndex,
            Mode.Free or Mode.Record => count,
            _ => 0
        };
        var target = count <= shown ? 0 : _mode is Mode.Free or Mode.Record
            ? count - shown
            : Math.Clamp(focus - 2, 0, count - shown);
        var paged = !_library && _steps is null && _mode is Mode.Guided or Mode.Demo or Mode.Review;
        if (paged && _manual is { } manual)
            target = Math.Clamp(manual, 0, Math.Max(0, count - shown));
        if (Math.Abs(target - _offset) < 0.01f)
            _offset = target;
        else
            _offset += (target - _offset) * Math.Min(1, dt * ScrollRate);
        var glow = _glowAt < 0 ? 0 : Math.Max(GlowRest, 1 - (float)(now - _glowAt) / GlowSeconds);
        var miss = _missAt < 0 ? 0 : Math.Max(0, 1 - (float)(now - _missAt) / MissSeconds);
        if (miss <= 0)
            _missAt = -1;
        if (_dirty)
        {
            _sheetNotes = _notes.ToArray();
            _sheetMarks = _marks.ToArray();
            _dirty = false;
        }
        _sheet.State = new SheetState
        {
            Notes = _sheetNotes,
            Marks = _sheetMarks,
            Bends = _bends,
            Offset = _offset,
            Title = _title,
            Glow = glow,
            Miss = miss,
            Count = _count,
            Paged = paged
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Visible && !TextFocused() && (keyData & (Keys.Control | Keys.Alt)) == 0 && _input.IsMapped(keyData & Keys.KeyCode))
            return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _compositions.Changed -= _compositionsChanged;
            _timer.Dispose();
            _input.Release();
        }
        base.Dispose(disposing);
    }
}

public sealed record GalleryItem(Melody Melody, bool Hidden, string Status, bool Learned, bool Playable, bool Editable);

public sealed record GallerySection(string Title, string Note, IReadOnlyList<GalleryItem> Items, string Empty, IReadOnlyList<(string Text, Action Act)>? Actions = null);

public sealed class RecordingMark : Control
{
    const float PulseSeconds = 1.2f;

    float _alpha = 1;

    public RecordingMark()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Raised;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Phase
    {
        set
        {
            var alpha = 0.6f + 0.4f * MathF.Cos(value * MathF.Tau / PulseSeconds);
            if (MathF.Abs(alpha - _alpha) < 0.03f)
                return;
            _alpha = alpha;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var size = Math.Min(Width, Height);
        if (size <= 2)
            return;
        var ring = Math.Max(1.5f, size / 11f);
        var outer = new RectangleF((Width - size) / 2f + ring / 2, (Height - size) / 2f + ring / 2, size - ring - 1, size - ring - 1);
        using (var pen = new Pen(KitGlyphs.RecordRed, ring))
            g.DrawEllipse(pen, outer);
        var dot = size * 0.46f;
        using var fill = new SolidBrush(Color.FromArgb((int)(255 * _alpha), KitGlyphs.RecordRed));
        g.FillEllipse(fill, (Width - dot) / 2f, (Height - dot) / 2f, dot, dot);
    }
}

public sealed class NotePad : Control
{
    static readonly OcarinaNote[] Order = { OcarinaNote.L, OcarinaNote.R, OcarinaNote.A, OcarinaNote.Y, OcarinaNote.X };
    const int Spacing = 18;

    readonly StudioArt _studio;
    int _held;
    int _mouse = -1;

    public NotePad(StudioArt studio)
    {
        _studio = studio;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Raised;
        Cursor = Cursors.Hand;
    }

    public int MouseHeld => _mouse < 0 ? 0 : NoteTable.Mask(Order[_mouse]);

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Held
    {
        get => _held;
        set
        {
            if (_held == value)
                return;
            _held = value;
            Invalidate();
        }
    }

    Rectangle Box(int index)
    {
        var size = Math.Max(1, Height - LogicalToDeviceUnits(4));
        var spacing = LogicalToDeviceUnits(Spacing);
        var total = size * Order.Length + spacing * (Order.Length - 1);
        var x = (Width - total) / 2 + index * (size + spacing);
        return new Rectangle(x, (Height - size) / 2, size, size);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var art = _studio.Current?.Sheet;
        for (var i = 0; i < Order.Length; i++)
        {
            var note = Order[i];
            var box = Box(i);
            var lit = (_held & NoteTable.Mask(note)) != 0;
            if (ButtonFaces.Style != FaceStyle.Game)
            {
                g.DrawImage(ButtonFaces.Face(note, lit), box);
                continue;
            }
            var keycap = note is OcarinaNote.L or OcarinaNote.R;
            if ((lit ? art?.LitDiscs.GetValueOrDefault(note) : art?.Discs.GetValueOrDefault(note)) is { } disc)
            {
                if ((keycap ? art?.KeyShadow : art?.DiscShadow) is { } shadow)
                    g.DrawImage(shadow, new Rectangle(box.X, box.Y + LogicalToDeviceUnits(2), box.Width, box.Height));
                g.DrawImage(disc, box);
                continue;
            }
            var inner = Rectangle.Inflate(box, -box.Width / 10, -box.Height / 10);
            using (var fill = new SolidBrush(lit ? SheetArt.LitColour : SheetArt.DiscColour))
            {
                if (keycap)
                    using (var path = Kit.Rounded(inner, inner.Width * 0.2f))
                        g.FillPath(fill, path);
                else
                    g.FillEllipse(fill, inner);
            }
            using var rim = new Pen(Kit.Rim);
            if (keycap)
                using (var path = Kit.Rounded(inner, inner.Width * 0.2f))
                    g.DrawPath(rim, path);
            else
                g.DrawEllipse(rim, inner);
            Kit.DrawText(g, NoteTable.Letter(note), Kit.Bold(Kit.BodySize * 1.3f, this), inner, SheetArt.LetterColour,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        for (var i = 0; i < Order.Length; i++)
            if (Box(i).Contains(e.Location))
            {
                _mouse = i;
                Capture = true;
                return;
            }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
            return;
        _mouse = -1;
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
            _mouse = -1;
    }
}

public sealed class NameDialog : KitModal
{
    readonly TextBox _box;

    NameDialog(string heading, string name)
    {
        var band = Band(heading, null);
        _box = new TextBox { Text = name, Width = 300, MaxLength = Compositions.NameLength };
        var field = new KitField(_box) { Margin = new Padding(16, 14, 16, 10) };
        var ok = Button("Rename", DialogResult.OK);
        var cancel = Button("Cancel", DialogResult.Cancel, true);
        var buttons = Buttons(new Padding(16, 4, 16, 14), ok, cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Stack(band, field, buttons);
        Shown += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    public static string? Ask(IWin32Window? owner, string heading, string name)
    {
        using var dialog = new NameDialog(heading, name);
        return dialog.ShowModal(owner) == DialogResult.OK ? dialog._box.Text : null;
    }
}
