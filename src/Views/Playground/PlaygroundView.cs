using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;

namespace OcarinaNotes;

public sealed partial class PlaygroundView : JournalPageView
{
    const string NoDevice = "The rupee table could not be set up on this machine.";
    const string NoRupees = "The game's rupees could not be read from the install.";
    const double Settle = 0.3;
    const float PopTime = 1.2f;
    const int MostRows = 5;
    const float StartleSpeed = 3.5f;
    const float FaceHalfWidth = 0.5f;
    const float FaceBelow = 0.55f;
    const float FaceAbove = 0.3f;
    const double StartleCooldown = 1.2;
    const double CalmAfter = 1.5;
    const double InRow = 8;
    const double SleepAfter = 25;
    const double NodTime = 3.5;
    const double WokenTime = 2.5;
    const double WarningTime = 4;
    const double ThrownOutTime = 3.5;
    const double ForgivenTime = 4;
    const float TintTime = 0.35f;
    const int TintAlpha = 150;
    const float ShutterTime = 0.6f;
    const int WarnAt = 6;
    const int ThrowAfter = 5;
    static readonly Vector3 Crown = new(0, 2.05f, 0.3f);

    enum Drag
    {
        None,
        TableCarry,
        CounterCarry,
        Sweep,
        WhirlTable,
        WhirlCounter,
        Orbit,
        Pan,
        Lever,
        WalletTable,
        CuccoTable
    }

    enum Mouse
    {
        Left,
        Right,
        Middle
    }

    readonly DocumentStore _store;
    readonly StudioArt _studio;
    readonly MessageNames _names;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly Action<JournalPage> _navigate;
    readonly Logger _log;
    readonly KitButton _sorry = new() { Text = "I'm sorry", Visible = false, BackColor = Color.Transparent };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Stopwatch _clock = new();
    readonly Vector4[] _palette = ModelRenderer.Palette();
    readonly Vector4[] _walletPalette = ModelRenderer.Palette();
    readonly int[] _dial = { 1, 0, 0 };
    readonly Rectangle[] _dialUp = new Rectangle[3];
    readonly Rectangle[] _dialDown = new Rectangle[3];
    readonly List<(PointF At, long Value)> _tags = new();
    readonly List<Rectangle> _rows = new();
    readonly List<(Vector3 At, string Text, float Age)> _pops = new();
    readonly List<(PointF At, string Text, float Fade)> _popsAt = new();
    readonly List<(PointF At, string Text)> _labels = new();
    readonly List<int[]> _held = new();
    readonly Random _random = new();
    ThreadDispatcher? _threads;
    PlaygroundGpu? _gpu;
    PlaygroundScene? _scene;
    PlaygroundTable? _table;
    PlaygroundCounter? _counter;
    RupeeModels? _models;
    Task<Clerk?>? _clerkLoad;
    ClerkCast _cast = ClerkCast.Bazaar;
    Bitmap? _shutterArt;
    float _shutter;
    bool _shut;
    int _startles;
    double _sinceStartle = double.MaxValue;
    bool _startled;
    ClerkLine _lineBefore;
    int _warnedAt;
    bool _warned;
    ClerkLine? _temper;
    double _temperAge;
    float _tint;
    bool _tintIn;
    bool _asleep;
    double _quiet;
    ClerkLine? _heldLine;
    int _variant;
    ModelRenderer? _clerkRenderer;
    CuccoRig? _cuccoRig;
    ModelRenderer? _cuccoRenderer;
    PlaygroundSound? _sound;
    readonly GameModel?[] _walletLooks = new GameModel?[2];
    readonly ModelRenderer?[] _walletRenderers = new ModelRenderer?[2];
    Vector3 _crown = Crown;
    FontFamily? _prompts;
    PointF? _dialAnchor;
    bool _dialOpen;
    bool _dialWasOpen;
    Rectangle _dialCard;
    Rectangle _dialCheck;
    ClerkAnimator? _animator;
    Bitmap? _frame;
    bool _framed;
    string? _broken;
    bool _set;
    bool _shown;
    long _balance;
    bool _wallet;
    DateTime? _depositedAt;
    DateTime? _nextDeposit;
    long _vault;
    long _swing;
    int _scored;
    int _missed;
    long _stolen;
    bool _raid;
    IReadOnlyList<RupeeOffer> _offers = Array.Empty<RupeeOffer>();
    int _picked = -1;
    string _casketKey = "";
    string _offeredKey = "";
    double _settled;
    int[] _casket = new int[5];
    ClerkLine _line = ClerkLine.Greeting;
    double _lineAge;
    double _talkAge = -1;
    string _pulled = "";
    bool _awaiting;
    Drag _drag;
    bool _altLatched;
    Point _last;
    Point _down;
    bool _moved;
    double _lastFrame;
    double _frameWork;
    double _foreground;
    int _frames;
    int _most;
    Rectangle _tableArea;
    Rectangle _panel;
    Rectangle _band;
    Rectangle _stage;
    int _rowLine;

    public PlaygroundView(DocumentStore store, StudioArt studio, MessageNames names, Config config, Action saveConfig, Action<JournalPage> navigate, Logger log)
    {
        _store = store;
        _studio = studio;
        _names = names;
        _config = config;
        _saveConfig = saveConfig;
        _navigate = navigate;
        _log = log;
        _timer.Tick += (_, _) => Frame();
        _sorry.Click += (_, _) => Forgive();
        Controls.Add(_sorry);
        Kit.Follow(this, () =>
        {
            Place();
            Invalidate();
        });
    }

    public override void Entering()
    {
        _shown = true;
        if (!_set)
            SetUp();
        Place();
        Begin();
        _clock.Restart();
        _lastFrame = 0;
        _frames = 0;
        _frameWork = 0;
        _foreground = 0;
        _most = 0;
        if (_table is not null)
            _table.Physics.ResetCounters();
        if (_counter is not null)
            _counter.Physics.ResetCounters();
        if (_broken is null)
            _timer.Start();
        Invalidate();
    }

    public override void Leaving()
    {
        if (!_shown)
            return;
        _shown = false;
        _timer.Stop();
        EndDrag();
        _altLatched = false;
        var seconds = _clock.Elapsed.TotalSeconds;
        if (_gpu is not null && _frames > 0)
        {
            var steps = (_table?.Physics.Steps ?? 0) + (_counter?.Physics.Steps ?? 0);
            var physics = steps == 0 ? 0 : ((_table?.Physics.StepMilliseconds ?? 0) + (_counter?.Physics.StepMilliseconds ?? 0)) / steps;
            _log.Write(string.Create(CultureInfo.InvariantCulture,
                $"Playground: {_frames} frames in {seconds:0.0} s ({_foreground:0.0} s in front), {_frameWork / _frames:0.00} ms a frame on average, physics {physics:0.000} ms a step, {_most} rupees at most"));
        }
        if (_scored + _missed > 0)
            _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: {_scored} throws landed on the platform and {_missed} missed, {_swing:+0;-0;0} rupees on the table"));
        _table?.Fresh();
        _counter?.Reset();
        _sound?.StopAll();
        _offers = Array.Empty<RupeeOffer>();
        _picked = -1;
        _framed = false;
    }

    void SetUp()
    {
        _set = true;
        try
        {
            _gpu = PlaygroundGpu.Create(_log);
            _threads = new ThreadDispatcher(Math.Max(1, Environment.ProcessorCount - 1));
        }
        catch (Exception e)
        {
            _log.Write($"Playground: Direct3D 11 could not be set up ({e.GetType().Name}: {e.Message}); the screen shows its notice");
            _broken = NoDevice;
            return;
        }
        Build();
        _prompts = KitArt.Prompts(_config.HasTriforce ? _config.Triforce : "", _log);
        var ui = SynchronizationContext.Current;
        Cast(_config.PlaygroundBanned ? ClerkCast.Gallery : ClerkCast.All[_random.Next(ClerkCast.All.Count)]);
        _log.Write($"Playground: {_cast.Who} is behind the counter");
        if (_cast.Temper)
            ClerkAssets.LoadShutter(_studio.Source, _log).ContinueWith(t => ui?.Post(_ =>
            {
                if (IsDisposed)
                    t.Result?.Dispose();
                else
                    _shutterArt = t.Result;
            }, null));
        foreach (var look in new[] { PlaygroundTable.Adult, PlaygroundTable.Giant })
            ClerkAssets.LoadWallet(_studio.Source, look, _log)
                .ContinueWith(t => ui?.Post(_ => WalletReady(look, t.IsCompletedSuccessfully ? t.Result : null), null));
        _sound = new PlaygroundSound(_log, _studio.Source);
        _sound.Preload(PlaygroundTable.CuccoSounds);
        ClerkAssets.LoadCreature(_studio.Source, CuccoRig.ModelFile, CuccoRig.Animations, "the cucco", _log)
            .ContinueWith(t => ui?.Post(_ => CuccoReady(t.IsCompletedSuccessfully ? t.Result : null), null));
    }

    void CuccoReady(Creature? cucco)
    {
        if (IsDisposed || _gpu is null || cucco is null)
            return;
        try
        {
            var rig = new CuccoRig(cucco);
            _cuccoRenderer = new ModelRenderer(_gpu, cucco.Look);
            _cuccoRig = rig;
            if (_table is not null && _models is not null)
                _table.SetCuccos(rig, _models.Body.Height);
            _log.Write(string.Create(CultureInfo.InvariantCulture,
                $"Playground: the cucco stands {rig.Height:0.000} tall and reaches {rig.Reach:0.000}, beside a rupee {_models?.Body.Height ?? 0:0.000} tall"));
        }
        catch (Exception e)
        {
            _log.Write($"Playground: the cucco could not be drawn ({e.GetType().Name}: {e.Message}); the table does without it");
            _cuccoRenderer?.Dispose();
            _cuccoRenderer = null;
            _cuccoRig = null;
        }
    }

    void WalletReady(int look, GameModel? wallet)
    {
        if (IsDisposed || _gpu is null || wallet is null)
            return;
        try
        {
            _walletRenderers[look] = new ModelRenderer(_gpu, wallet);
            _walletLooks[look] = wallet;
            _table?.SetWallet(look, wallet.Model);
            _counter?.SetWallet(look, wallet.Model);
        }
        catch (Exception e)
        {
            _log.Write($"Playground: the {(look == PlaygroundTable.Giant ? "giant's" : "adult's")} wallet could not be drawn ({e.GetType().Name}: {e.Message}); the table does without it");
            _walletRenderers[look]?.Dispose();
            _walletRenderers[look] = null;
            _walletLooks[look] = null;
        }
    }

    RupeeTint WalletTint() =>
        _studio.Current?.RupeeModels?.Tints.TryGetValue(PlaygroundRupees.Stamps[3], out var tint) == true
            ? tint
            : new RupeeTint(ControlPaint.Dark(PlaygroundRupees.Plain[3]), PlaygroundRupees.Plain[3], ControlPaint.Light(PlaygroundRupees.Plain[3]));

    void Build()
    {
        if (_gpu is null || _threads is null || _studio.Current is not { } art)
            return;
        if (_scene is not null && ReferenceEquals(art.RupeeModels, _models))
            return;
        try
        {
            _table?.Dispose();
            _counter?.Dispose();
            _scene?.Dispose();
            _table = null;
            _counter = null;
            _models = art.RupeeModels;
            _scene = new PlaygroundScene(_gpu, _models);
            if (_models is null)
            {
                _log.Write("Playground: the game's rupee models are not read; the stages show their notice");
                return;
            }
            _table = new PlaygroundTable(_models.Body, _threads);
            _counter = new PlaygroundCounter(_models.Body, _threads);
            if (_cuccoRig is not null)
                _table.SetCuccos(_cuccoRig, _models.Body.Height);
            _table.CuccoCalled += (name, gain) => _sound?.Play(name, gain);
            for (var look = 0; look < _walletLooks.Length; look++)
                if (_walletLooks[look] is { } wallet)
                {
                    _table.SetWallet(look, wallet.Model);
                    _counter.SetWallet(look, wallet.Model);
                }
            _counter.Caught += (kind, outgoing) =>
            {
                if (!outgoing)
                    _table?.Chute(kind);
            };
            _counter.WalletCaught += Return;
            _counter.Emptied += Delivered;
            _table.Landed += Scored;
            _table.Missed += Missed;
            _table.Ended += Ended;
            _table.Found += at =>
            {
                Say(ClerkLine.Found);
                Mood(ClerkMood.Delivering);
                _talkAge = 0;
                _pops.Add((at, "Found!", 0));
                _log.Write("Playground: the odd rupee was found");
            };
            _table.Revealed += (kind, at) =>
            {
                _swing -= PlaygroundRupees.Values[kind];
                Say(ClerkLine.Hidden);
                _pops.Add((at, "Here!", 0));
                _log.Write("Playground: the odd rupee was not found in time");
            };
            _table.Hid += (from, to) => _swing += PlaygroundRupees.Values[to] - PlaygroundRupees.Values[from];
            _table.Stolen += (kind, at) =>
            {
                var value = PlaygroundRupees.Values[kind];
                _swing -= value;
                _stolen += value;
                if (at != Vector3.Zero)
                    _pops.Add((at, $"-{value}", 0));
            };
            _table.Flocked += () =>
            {
                Say(ClerkLine.Flock);
                _log.Write("Playground: the cuccos were riled and the flock swooped in");
            };
            _table.OddLost += () =>
            {
                Say(ClerkLine.Gone);
                _log.Write("Playground: the odd rupee fell into the void");
            };
        }
        catch (Exception e)
        {
            Fail("the stages could not be built", e);
        }
    }

    void Cast(ClerkCast cast)
    {
        _cast = cast;
        _clerkRenderer?.Dispose();
        _clerkRenderer = null;
        _animator = null;
        _crown = Crown;
        var ui = SynchronizationContext.Current;
        var load = ClerkAssets.Load(_studio.Source, cast, _log);
        _clerkLoad = load;
        load.ContinueWith(t => ui?.Post(_ => ClerkReady(load, t.IsCompletedSuccessfully ? t.Result : null), null));
    }

    void ClerkReady(Task<Clerk?> load, Clerk? clerk)
    {
        if (!ReferenceEquals(load, _clerkLoad))
            return;
        _clerkLoad = null;
        if (IsDisposed || _gpu is null || clerk is null)
            return;
        try
        {
            _clerkRenderer = new ModelRenderer(_gpu, clerk.Look) { IrisTint = _cast.Iris };
            _animator = new ClerkAnimator(clerk, _cast);
            _crown = CrownOf(clerk.Look, _cast.Placement) ?? Crown;
            _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: {_cast.Who}'s head stands at {_crown.X:0.00}, {_crown.Y:0.00}, {_crown.Z:0.00} behind the counter"));
            if (_shown)
            {
                _animator.Set(_shut ? ClerkMood.Shut : _line == ClerkLine.Greeting ? ClerkMood.Greeting : ClerkMood.Idle);
                if (!_shut && _line == ClerkLine.Greeting)
                    _talkAge = 0;
            }
        }
        catch (Exception e)
        {
            _log.Write($"Playground: {_cast.Who} could not be drawn ({e.GetType().Name}: {e.Message}); the counter stands empty");
            _clerkRenderer?.Dispose();
            _clerkRenderer = null;
            _animator = null;
        }
        MemoryTrim.Soon();
    }

    static Vector3? CrownOf(GameModel look, Matrix4x4 placement)
    {
        var palette = ModelRenderer.Palette();
        ModelRenderer.Rest(look.Model, placement, palette);
        var points = new List<Vector3>();
        foreach (var shape in look.Model.Shapes)
        {
            if (!look.Drawn.Contains(shape.Material))
                continue;
            for (var v = 0; v < shape.Positions.Length; v++)
            {
                var p = new Vector4(shape.Positions[v], 1);
                var at = Vector3.Zero;
                var total = 0f;
                for (var k = 0; k < 4; k++)
                {
                    var w = shape.Weights[v * 4 + k];
                    if (w <= 0)
                        continue;
                    var b = shape.Bones[v * 4 + k] * 3;
                    if (b + 2 >= palette.Length)
                        continue;
                    at += new Vector3(Vector4.Dot(palette[b], p), Vector4.Dot(palette[b + 1], p), Vector4.Dot(palette[b + 2], p)) * w;
                    total += w;
                }
                if (total > 0)
                    points.Add(at / total);
            }
        }
        if (points.Count == 0)
            return null;
        var top = points.Max(p => p.Y);
        var crown = points.Where(p => p.Y > top - 0.06f).ToList();
        return new Vector3(crown.Average(p => p.X), top, crown.Average(p => p.Z));
    }

    public override void ArtChanged()
    {
        if (!_set || _broken is not null)
            return;
        var had = _table is not null;
        Build();
        if (_shown && _table is not null && !had)
            Begin();
        Invalidate();
    }

    void Begin()
    {
        var wallet = Wallet.Read(_store);
        _wallet = wallet is not null;
        _balance = wallet?.Balance ?? 0;
        _depositedAt = wallet?.DepositedAt;
        _nextDeposit = wallet?.NextDeposit;
        _startles = 0;
        _sinceStartle = double.MaxValue;
        _startled = false;
        _warned = false;
        _temper = null;
        _tintIn = false;
        _tint = 0;
        _asleep = false;
        _quiet = 0;
        _heldLine = null;
        _line = ClerkLine.Greeting;
        _shut = _config.PlaygroundBanned && _cast.Temper;
        _shutter = _shut ? 1 : 0;
        if (_shut)
        {
            Say(ClerkLine.Shut);
            _animator?.Set(ClerkMood.Shut);
        }
        else
        {
            Say(ClerkLine.Greeting);
            _animator?.Set(ClerkMood.Greeting);
            _talkAge = 0;
        }
        Pour();
        PlaceSorry();
    }

    void Pour()
    {
        _counter?.Reset();
        _offers = Array.Empty<RupeeOffer>();
        _picked = -1;
        _casketKey = _offeredKey = "";
        _casket = new int[5];
        _awaiting = false;
        _dialOpen = false;
        _swing = 0;
        _scored = 0;
        _missed = 0;
        _stolen = 0;
        _raid = false;
        _pops.Clear();
        _held.Clear();
        if (_table is null)
            return;
        _table.Fresh();
        var admitted = Admit(PlaygroundRupees.Fewest(_balance), 0);
        _vault = _balance - PlaygroundRupees.Value(admitted);
        _table.Pour(admitted);
    }

    static int[] Admit(int[] counts, int inPlay)
    {
        var room = Math.Max(0, PlaygroundRupees.Most - inPlay);
        var admitted = new int[counts.Length];
        for (var i = 0; i < counts.Length; i++)
        {
            admitted[i] = Math.Min(counts[i], room);
            room -= admitted[i];
        }
        return admitted;
    }

    (long Value, int Count) InPlay()
    {
        if (_table is null || _counter is null)
            return (0, 0);
        var (walletValue, walletCount) = _table.InWallets;
        var (handedValue, handedCount) = _counter.InWallets;
        var value = _table.Value + _table.WaitingValue + _counter.Value - _counter.OutgoingValue + walletValue + handedValue;
        var count = _table.Count + _table.Waiting + _counter.Count + walletCount + handedCount;
        if (_counter.Result is { } result && _counter.Phase is CounterPhase.Arm or CounterPhase.Opening or CounterPhase.Emptying)
        {
            value += PlaygroundRupees.Value(result);
            count += result.Sum() - _counter.OutgoingCount;
        }
        return (value, count);
    }

    void Check()
    {
        if (_table is null)
            return;
        var (value, _) = InPlay();
        if (value == _balance - _vault + _swing)
            return;
        _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: {value} rupees in play against a balance of {_balance} with {_vault} in the vault and {_swing} won"));
        Pour();
    }

    public override void Tick()
    {
        if (!_shown || _broken is not null)
            return;
        var wallet = Wallet.Read(_store);
        var balance = wallet?.Balance ?? 0;
        var changed = wallet?.DepositedAt != _depositedAt || (wallet is not null) != _wallet;
        _wallet = wallet is not null;
        _depositedAt = wallet?.DepositedAt;
        _nextDeposit = wallet?.NextDeposit;
        if (balance > _balance && _table is not null)
        {
            var rise = balance - _balance;
            var admitted = Admit(PlaygroundRupees.Fewest(rise), InPlay().Count);
            _vault += rise - PlaygroundRupees.Value(admitted);
            _balance = balance;
            _table.Chute(admitted);
            Check();
            changed = true;
        }
        else if (balance != _balance)
        {
            _balance = balance;
            Pour();
            Check();
            changed = true;
        }
        if (changed)
            Invalidate();
    }

    void Frame()
    {
        if (_broken is not null || !_shown || !Visible)
            return;
        var form = FindForm();
        if (form is null || form.WindowState == FormWindowState.Minimized)
            return;
        var now = _clock.Elapsed.TotalSeconds;
        var front = Form.ActiveForm == form;
        var due = front ? 1 / 60.0 : 1 / 15.0;
        if (now - _lastFrame < due - 0.002)
            return;
        var dt = (float)Math.Clamp(now - _lastFrame, 0, 0.1);
        if (_lastFrame == 0)
            dt = 1 / 60f;
        _lastFrame = now;
        if (front)
            _foreground += dt;
        var work = Stopwatch.StartNew();
        try
        {
            Update(dt);
            Render();
        }
        catch (Exception e)
        {
            Fail("a frame failed", e);
            return;
        }
        _frameWork += work.Elapsed.TotalMilliseconds;
        _frames++;
        Invalidate();
        if (_sorry.Visible)
            _sorry.Invalidate();
    }

    void Fail(string what, Exception e)
    {
        _log.Write($"Playground: {what} ({e.GetType().Name}: {e.Message}); the screen shows its notice");
        _timer.Stop();
        _broken = NoDevice;
        Invalidate();
    }

    void Update(float dt)
    {
        _lineAge += dt;
        for (var i = _pops.Count - 1; i >= 0; i--)
        {
            var pop = _pops[i];
            pop.Age += dt;
            if (pop.Age > PopTime)
                _pops.RemoveAt(i);
            else
                _pops[i] = pop;
        }
        if (_talkAge >= 0 && (_talkAge += dt) > 3)
        {
            _talkAge = -1;
            _animator?.Quiet();
        }
        Ease(dt);
        _animator?.Advance(dt);
        if (_table is null || _counter is null)
            return;
        Steer(dt);
        _table.Feed(dt);
        _table.Settle(dt);
        _table.Physics.Advance(dt);
        _counter.Advance(dt);
        _counter.Physics.Advance(dt);
        _most = Math.Max(_most, _table.Count + _counter.Count);
        Watch(dt);
        Doze(dt);
        Startle(dt);
        Temper(dt);
        if (_awaiting && !_counter.Delivering && _table.Waiting == 0)
        {
            _awaiting = false;
            Say(ClerkLine.Delivered);
            Check();
        }
        if (_line == ClerkLine.Greeting && _lineAge > 4 && _casket.Sum() == 0 && !(_animator?.Busy ?? false))
            Say(ClerkLine.Toss);
        if (_line == ClerkLine.Refused && _lineAge > 2.5)
            Say(_offers.Count > 0 ? ClerkLine.Offer : ClerkLine.Toss);
        if ((_line is ClerkLine.Over or ClerkLine.Found or ClerkLine.Gone or ClerkLine.Hidden or ClerkLine.Raided && _lineAge > 4) || (_line is ClerkLine.Playing or ClerkLine.Flock && _lineAge > 2.5))
            Say(StateLine());
        if (_line == ClerkLine.NoddingOff && _lineAge > NodTime)
            Say(ClerkLine.Asleep);
        if (_line == ClerkLine.Woken && _lineAge > WokenTime)
        {
            _line = _heldLine ?? StateLine();
            _lineAge = 0;
            _heldLine = null;
        }
        if (_line == ClerkLine.Forgiven && _lineAge > ForgivenTime)
            Say(StateLine());
    }

    void Scored(int kind, int times, Vector3 at)
    {
        if (_table is null)
            return;
        var room = PlaygroundRupees.Most - InPlay().Count;
        var copies = Math.Min(times, Math.Max(1, room));
        _swing += (long)PlaygroundRupees.Values[kind] * (copies - 1);
        _scored++;
        _table.Return(kind, copies, at);
        _pops.Add((at, $"×{times}", 0));
    }

    void Missed(int kind)
    {
        _swing -= PlaygroundRupees.Values[kind];
        _missed++;
    }

    void Ring()
    {
        if (_table is null || _counter is null)
            return;
        _counter.Press();
        if (_table.Playing)
        {
            Say(ClerkLine.Playing);
            return;
        }
        var loose = _table.LooseValue;
        var variants = Enumerable.Range(2, 3).Where(m => loose >= (long)PlaygroundTable.DrumCount * PlaygroundRupees.Values[m]).ToList();
        var games = new List<ClerkLine> { ClerkLine.Game };
        if (variants.Count > 0)
            games.Add(ClerkLine.Dig);
        if (_table.CanRaid)
            games.Add(ClerkLine.Raid);
        var game = games[_random.Next(games.Count)];
        var dig = game == ClerkLine.Dig;
        Mood(ClerkMood.Offering);
        _talkAge = 0;
        if (game == ClerkLine.Raid)
        {
            _stolen = 0;
            _raid = _table.StartRaid();
            Say(ClerkLine.Raid);
            _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: the cuccos raided, {loose} rupees loose on the table"));
            return;
        }
        foreach (var counts in _table.TakeWallets())
            Stash(counts);
        if (!dig)
        {
            _table.Start();
            Say(ClerkLine.Game);
            _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: the caskets came out, {loose} rupees loose on the table"));
            return;
        }
        var majority = variants[_random.Next(variants.Count)];
        var value = PlaygroundRupees.Value(_table.TakeLoose());
        var stake = (long)PlaygroundTable.DrumCount * PlaygroundRupees.Values[majority];
        if (value > stake)
            Stash(PlaygroundRupees.Fewest(value - stake));
        _swing += PlaygroundRupees.Values[majority];
        _table.StartDrum(majority, majority - 2, PlaygroundTable.DrumCount);
        Say(ClerkLine.Dig);
        _log.Write(string.Create(CultureInfo.InvariantCulture,
            $"Playground: Find the Rupee, a {PlaygroundRupees.Names[majority - 2]} among {PlaygroundTable.DrumCount} {PlaygroundRupees.Names[majority]}, {value - stake} of {value} loose rupees stored"));
    }

    void Stash(int[] counts)
    {
        if (_counter?.HasWallets == true)
            _counter.Store(counts);
        else
            _held.Add(counts);
    }

    void Return(int[] counts)
    {
        if (_table is null)
            return;
        if (_table.Playing)
            Stash(counts);
        else
            Back(counts);
    }

    void Back(int[] counts)
    {
        if (_table is null)
            return;
        if (_table.HasWallets)
            _table.ChuteWallet(counts);
        else
            _table.Chute(counts);
    }

    void Ended()
    {
        if (_raid)
        {
            _raid = false;
            Say(ClerkLine.Raided);
            _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: the cucco raid ended, {_stolen} rupees stolen"));
        }
        else if (_line is ClerkLine.Game or ClerkLine.Dig or ClerkLine.Playing)
            Say(ClerkLine.Over);
        if (_table is null || _counter is null)
            return;
        foreach (var counts in _counter.Unstore().Concat(_held).ToList())
            Back(counts);
        _held.Clear();
    }

    void FillWallet()
    {
        if (_table?.Unfilled is not { } wallet)
            return;
        var target = _dial[0] * 100 + _dial[1] * 10 + _dial[2];
        if (target <= 0)
            return;
        _table.Fill(wallet, target);
        _dialOpen = false;
    }

    void Delivered(int[] result)
    {
        _table?.Deliver(result);
        Mood(ClerkMood.Delivering);
        _talkAge = 0;
        _awaiting = true;
        _log.Write($"Playground: changed {_pulled} into {PlaygroundRupees.Describe(result)}");
    }

    void Pull()
    {
        if (_counter is null || _counter.Delivering)
            return;
        if (_picked < 0 || _picked >= _offers.Count)
        {
            _counter.Refuse();
            Say(ClerkLine.Refused);
            return;
        }
        var (counts, wallets, _) = _counter.Contents();
        var value = PlaygroundRupees.Value(counts);
        var result = PlaygroundRupees.Value(_offers[_picked].Counts) == value ? _offers[_picked].Counts : PlaygroundRupees.Fewest(value);
        var packed = wallets switch
        {
            0 => "",
            1 => ", 1 wallet among them",
            _ => $", {wallets} wallets among them"
        };
        _pulled = string.Create(CultureInfo.InvariantCulture, $"{value} rupees ({PlaygroundRupees.Describe(counts)}{packed})");
        _counter.Pull(result);
        _offers = Array.Empty<RupeeOffer>();
        _picked = -1;
        _offeredKey = "";
        Place();
    }

    void Place()
    {
        var width = ClientSize.Width;
        var height = ClientSize.Height;
        var panelWidth = Math.Clamp((int)(width * 0.36f), S(380), S(520));
        panelWidth = Math.Min(panelWidth, Math.Max(0, width - S(200)));
        _panel = new Rectangle(width - panelWidth, 0, panelWidth, height);
        _tableArea = new Rectangle(0, 0, Math.Max(1, _panel.X - S(16)), height);
        _band = new Rectangle(_panel.X, 0, _panel.Width, BandHeight());
        var top = _band.Bottom + S(10);
        _stage = new Rectangle(_panel.X, top, _panel.Width, Math.Max(S(80), height - top));
        PlaceSorry();
        _rows.Clear();
        var count = _offers.Count;
        if (count == 0)
            return;
        var area = FrontArea();
        var lines = Math.Max(1, _offers.Max(o => o.Counts.Count(c => c > 0)));
        var pad = S(8);
        _rowLine = Math.Clamp((area.Height - 2 * pad) / lines, S(16), S(30));
        var cardHeight = Math.Min(area.Height, 2 * pad + lines * _rowLine);
        var gap = S(8);
        var cardWidth = Math.Min(S(150), (area.Width - (count - 1) * gap) / count);
        var x = area.X + (area.Width - (count * cardWidth + (count - 1) * gap)) / 2;
        var y = area.Y + (area.Height - cardHeight) / 2;
        for (var i = 0; i < count; i++)
            _rows.Add(new Rectangle(x + i * (cardWidth + gap), y, cardWidth, cardHeight));
    }

    int BandHeight()
    {
        var body = Kit.Regular(Kit.BodySize, this);
        var bold = Kit.Bold(Kit.BodySize, this);
        var numeral = Kit.Number(Kit.BodySize * 2.4f, this);
        var label = Kit.Regular(Kit.BodySize * 0.9f, this);
        var vault = _vault > 0 ? body.Height + S(3) : 0;
        return S(14) + numeral.Height + S(2) + label.Height + S(10) + bold.Height + S(3) + vault + S(12);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Place();
        Invalidate();
    }

    void Render()
    {
        if (_gpu is null)
            return;
        var width = Math.Max(1, ClientSize.Width);
        var height = Math.Max(1, ClientSize.Height);
        if (_frame is null || _frame.Width != width || _frame.Height != height)
        {
            _frame?.Dispose();
            _frame = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            _framed = false;
        }
        _gpu.Resize(width, height);
        _gpu.Begin(Kit.Body);
        if (_scene is not null && _table is not null && _counter is not null && _scene.HasRupees)
        {
            _tags.Clear();
            _dialAnchor = null;
            _labels.Clear();
            _popsAt.Clear();
        }
        if (_scene is not null && _table is not null && _counter is not null && _scene.HasRupees && _shutter < 1)
        {
            _gpu.Viewport(_tableArea);
            var table = _table.Camera(_tableArea);
            _scene.Frame(table.View, table.Projection, table.Eye);
            _scene.DrawBoxes(_table.Scenery.Concat(_table.Moving()).ToArray());
            _tags.Clear();
            _dialAnchor = null;
            if (_table.HasWallets)
            {
                foreach (var wallet in _table.Wallets)
                {
                    if (!DrawWallet(wallet.Look, _table.WalletPlacement(wallet)))
                        continue;
                    var top = table.Project(_table.WalletTop(wallet));
                    if (float.IsNaN(top.X))
                        continue;
                    if (wallet.Value > 0 || wallet.Incoming > 0)
                        _tags.Add((top, wallet.Value));
                    else if (_dialOpen && wallet == _table.Unfilled)
                        _dialAnchor = top;
                }
                _scene.Frame(table.View, table.Projection, table.Eye);
            }
            if (_cuccoRenderer is not null && _table.Cuccos.Count > 0)
            {
                foreach (var cucco in _table.Cuccos)
                {
                    cucco.Animator.Pose(_table.CuccoPlacement(cucco));
                    _cuccoRenderer.Draw(_scene.FrameBuffer, cucco.Animator.Palette, cucco.Animator.Hidden);
                }
                _scene.Frame(table.View, table.Projection, table.Eye);
            }
            _table.Gather(table, _table.Surface);
            _table.DrawRupees(_scene);
            _labels.Clear();
            foreach (var (label, times) in _table.Targets)
                _labels.Add((table.Project(label), $"×{times}"));
            _popsAt.Clear();
            foreach (var (at, text, age) in _pops)
                _popsAt.Add((table.Project(at + new Vector3(0, 0.3f + age * 0.5f, 0)), text, 1 - age / PopTime));
        }
        if (_scene is not null && _table is not null && _counter is not null && _scene.HasRupees)
        {
            _gpu.Viewport(_stage);
            var counter = CounterCamera();
            _scene.Frame(counter.View, counter.Projection, counter.Eye);
            _scene.DrawBoxes(_counter.Scenery.Concat(_counter.Moving()).ToArray());
            if (_clerkRenderer is not null && _animator is not null)
            {
                _animator.Pose(_palette);
                _clerkRenderer.Draw(_scene.FrameBuffer, _palette);
            }
            if (_counter.HasWallets)
            {
                var drawn = false;
                foreach (var (handle, look) in _counter.Wallets)
                    drawn |= DrawWallet(look, _counter.WalletPlacement(handle));
                if (drawn)
                    _scene.Frame(counter.View, counter.Projection, counter.Eye);
            }
            _counter.Gather(counter, _counter.Surface);
            _counter.DrawRupees(_scene);
        }
        _framed |= _gpu.End(_frame);
    }

    bool DrawWallet(int look, Matrix4x4 placement)
    {
        if (_scene is null || _walletRenderers[look] is not { } renderer || _walletLooks[look] is not { } wallet)
            return false;
        ModelRenderer.Rest(wallet.Model, placement, _walletPalette);
        renderer.Tint = WalletTint();
        renderer.Draw(_scene.FrameBuffer, _walletPalette);
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _table?.Dispose();
            _counter?.Dispose();
            _clerkRenderer?.Dispose();
            _shutterArt?.Dispose();
            _cuccoRenderer?.Dispose();
            _sound?.Dispose();
            foreach (var renderer in _walletRenderers)
                renderer?.Dispose();
            _scene?.Dispose();
            _gpu?.Dispose();
            _threads?.Dispose();
            _frame?.Dispose();
        }
        base.Dispose(disposing);
    }
}
