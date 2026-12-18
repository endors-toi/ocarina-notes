using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;

namespace OcarinaNotes;

public sealed partial class PlaygroundView
{
    ClerkLine StateLine() =>
        _table?.Raiding == true ? ClerkLine.Raid : _table?.Digging == true ? ClerkLine.Dig : _table?.Playing == true ? ClerkLine.Game : _offers.Count > 0 ? ClerkLine.Offer : ClerkLine.Toss;

    void Mood(ClerkMood mood)
    {
        if (_asleep || _startled || _temper is not null || _shut)
            return;
        _animator?.Set(mood);
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);

    StageCamera CounterCamera() => PlaygroundCounter.Camera(_stage);

    void Ease(float dt)
    {
        _tint = Math.Clamp(_tint + (_tintIn ? dt : -dt) / TintTime, 0, 1);
        if (!_shut && _shutter > 0)
            _shutter = Math.Max(0, _shutter - dt / ShutterTime);
    }

    void Startle(float dt)
    {
        if (_counter is null)
            return;
        if (_sinceStartle < double.MaxValue)
            _sinceStartle += dt;
        if (_startled && _sinceStartle > CalmAfter)
        {
            _startled = false;
            _animator?.Calm();
            _talkAge = 0;
            Say(_lineBefore);
        }
        if (_startles > 0 && _sinceStartle > InRow && _temper is null)
        {
            _log.Write($"Playground: {_cast.Who} calmed down after {_startles} in a row");
            _startles = 0;
            _warned = false;
        }
        if (_temper is not null || _shut || _asleep || _drag != Drag.CounterCarry || _counter.Carried is not { } held || _sinceStartle < StartleCooldown)
            return;
        var at = _counter.Physics.Pose(held).Position;
        var speed = _counter.Physics.Simulation.Bodies[held].Velocity.Linear.Length();
        if (speed < StartleSpeed || MathF.Abs(at.X - _crown.X) > FaceHalfWidth || at.Y < _crown.Y - FaceBelow || at.Y > _crown.Y + FaceAbove)
            return;
        _startles++;
        _sinceStartle = 0;
        _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: {_cast.Who} startled, {_startles} in a row ({speed:0.0} m/s)"));
        if (_startles == 1)
            return;
        if (_cast.Temper && !_warned && _startles >= WarnAt)
        {
            Rage(ClerkLine.Warning);
            return;
        }
        if (_cast.Temper && _warned && _startles >= _warnedAt + ThrowAfter)
        {
            Rage(ClerkLine.ThrownOut);
            return;
        }
        if (!_startled)
        {
            _lineBefore = _line;
            _startled = true;
        }
        _animator?.Startle();
        _line = ClerkLine.Startled;
        _lineAge = 0;
    }

    void Rage(ClerkLine line)
    {
        EndDrag();
        _startled = false;
        _temper = line;
        _temperAge = 0;
        _tintIn = true;
        if (line == ClerkLine.Warning)
        {
            _warned = true;
            _warnedAt = _startles;
        }
        _animator?.Set(line == ClerkLine.Warning ? ClerkMood.Warning : ClerkMood.ThrownOut);
        _line = line;
        _lineAge = 0;
        _log.Write(line == ClerkLine.Warning
            ? $"Playground: {_cast.Who} warns, {_startles} in a row"
            : $"Playground: {_cast.Who} throws the player out, {_startles} in a row");
    }

    void Temper(float dt)
    {
        if (_temper is not { } temper)
            return;
        _temperAge += dt;
        if (temper == ClerkLine.Warning && _temperAge > WarningTime)
        {
            _temper = null;
            _tintIn = false;
            _animator?.Set(ClerkMood.Idle);
            Say(StateLine());
        }
        else if (temper == ClerkLine.ThrownOut && _temperAge > ThrownOutTime)
        {
            _temper = null;
            _tintIn = false;
            _tint = 0;
            _startles = 0;
            _warned = false;
            _config.PlaygroundBanned = true;
            _saveConfig();
            _log.Write($"Playground: {_cast.Who} shut the Playground; the ban is kept until the player apologizes");
            BeginInvoke(() => _navigate(JournalPage.Overview));
        }
    }

    void Doze(float dt)
    {
        if (!_cast.Sleeps || _counter is null || _animator is null)
            return;
        if (_drag == Drag.CounterCarry)
        {
            Wake();
            return;
        }
        if (_asleep)
            return;
        if (_counter.Delivering || _awaiting || _startled || _temper is not null || _shut || _animator.Mood == ClerkMood.Waking)
        {
            _quiet = 0;
            return;
        }
        if ((_quiet += dt) < SleepAfter)
            return;
        var happy = _casket.Sum() > 0;
        _heldLine = null;
        _variant = _random.Next(4);
        _animator.Set(happy ? ClerkMood.DozingHappy : ClerkMood.Dozing);
        _asleep = true;
        Say(ClerkLine.NoddingOff);
        _log.Write($"Playground: {_cast.Who} nodded off{(happy ? " with rupees waiting in the hole" : "")}");
    }

    void Wake()
    {
        _quiet = 0;
        if (!_asleep)
            return;
        _asleep = false;
        _animator?.Set(ClerkMood.Waking);
        Say(ClerkLine.Woken);
        _log.Write($"Playground: {_cast.Who} woke up");
    }

    void Forgive()
    {
        if (!_shut)
            return;
        _shut = false;
        _config.PlaygroundBanned = false;
        _saveConfig();
        _startles = 0;
        _warned = false;
        _sinceStartle = double.MaxValue;
        _sorry.Visible = false;
        _animator?.Set(ClerkMood.Forgiven);
        _talkAge = 0;
        Say(ClerkLine.Forgiven);
        _log.Write($"Playground: {_cast.Who} accepted the apology; the shutter rolls up");
        Focus();
    }

    void PlaceSorry()
    {
        _sorry.Visible = _shut;
        if (!_shut)
            return;
        _sorry.Bounds = FrontArea();
    }

    Rectangle FrontArea()
    {
        var edge = CounterCamera().Project(PlaygroundCounter.FrontEdge).Y;
        var from = float.IsNaN(edge) ? _stage.Bottom - S(150) : (int)edge + S(10);
        return Rectangle.FromLTRB(_stage.X + S(12), Math.Clamp(from, _stage.Y, _stage.Bottom - S(40)), _stage.Right - S(12), _stage.Bottom - S(12));
    }

    void Watch(float dt)
    {
        if (_counter is null || _counter.Delivering)
            return;
        var (counts, wallets, resting) = _counter.Contents();
        var key = string.Join(",", counts) + "|" + wallets;
        if (key != _casketKey || !resting)
        {
            _casketKey = key;
            _settled = 0;
            return;
        }
        _settled += dt;
        if (_settled < Settle || key == _offeredKey)
            return;
        _offeredKey = key;
        _casket = counts;
        var (offers, overflowed) = PlaygroundRupees.Offers(counts, InPlay().Count, wallets > 0);
        _offers = offers.Where(o => _table?.Majority is not { } m || Array.FindIndex(o.Counts, c => c > 0) >= m).Take(MostRows).ToList();
        _picked = -1;
        var value = PlaygroundRupees.Value(counts);
        if (value == 0)
        {
            if (_line is not ClerkLine.Delivered and not ClerkLine.Greeting)
                Say(ClerkLine.Toss);
            if (_animator?.Mood == ClerkMood.Offering)
                Mood(ClerkMood.Idle);
        }
        else if (_offers.Count > 0)
        {
            Say(ClerkLine.Offer);
            Mood(ClerkMood.Offering);
            _talkAge = 0;
        }
        else
            Say(overflowed ? ClerkLine.Overflow : ClerkLine.Cannot);
        Place();
    }

    void Say(ClerkLine line)
    {
        if ((_asleep || _line == ClerkLine.Woken) && line is not (ClerkLine.NoddingOff or ClerkLine.Asleep or ClerkLine.Woken))
        {
            _heldLine = line;
            return;
        }
        if (_startled && line != ClerkLine.Startled)
        {
            _lineBefore = line;
            return;
        }
        if ((_temper is not null && line is not (ClerkLine.Warning or ClerkLine.ThrownOut)) || (_shut && line != ClerkLine.Shut))
            return;
        _line = line;
        _lineAge = 0;
    }

    string LineText()
    {
        var line = _line switch
        {
            ClerkLine.Playing when _table?.Raiding == true => ClerkLine.Loose,
            ClerkLine.Raided when _stolen == 0 => ClerkLine.Safe,
            ClerkLine.Dig when _table?.Majority is null => ClerkLine.Toss,
            var said => said
        };
        var text = Words(line);
        if (!text.Contains('{'))
            return text;
        var value = PlaygroundRupees.Value(_casket);
        var count = value.ToString("#,0", CultureInfo.CurrentCulture);
        text = text.Replace("{rupees}", value == 1 ? "1 rupee" : $"{count} rupees")
            .Replace("{stolen}", $"{_stolen.ToString("#,0", CultureInfo.CurrentCulture)} {(_stolen == 1 ? "rupee" : "rupees")}");
        if (_table?.Majority is { } m)
            text = text.Replace("{fine}", PlaygroundRupees.Names[m - 2]).Replace("{coarse}", PlaygroundRupees.Names[m]);
        return text;
    }

    string Words(ClerkLine line)
    {
        if (_cast.Game.TryGetValue(line, out var game) && _names.ClerkLine(game.File, game.Labels[(line == ClerkLine.NoddingOff ? _variant : 0) % game.Labels.Length]) is { } said)
            return said;
        return _cast.Lines.GetValueOrDefault(line) ?? _cast.Lines.GetValueOrDefault(ClerkLine.Toss) ?? "";
    }
}
