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
    Point Pointer() => PointToClient(System.Windows.Forms.Cursor.Position);

    static bool Alt => (ModifierKeys & Keys.Alt) != 0;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0105 && (int)m.WParam == 0x12)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    void SyncStrength()
    {
        var strength = (ModifierKeys & Keys.Shift) != 0 ? 3f : 1f;
        if (_table is not null)
            _table.Strength = strength;
        if (_counter is not null)
            _counter.Strength = strength;
    }

    bool BlastAt(Point point)
    {
        if (_table is null || _counter is null)
            return false;
        var onTable = _tableArea.Contains(point);
        if (!onTable && !_stage.Contains(point))
            return false;
        PlaygroundStage stage = onTable ? _table : _counter;
        var camera = onTable ? _table.Camera(_tableArea) : CounterCamera();
        var air = stage.Carried is { } held ? stage.Physics.Pose(held).Position
            : stage.Aim(camera, point) ?? (onTable ? _table.CarryPoint(camera, point) : _counter.CarryPoint(camera, point));
        if (air is not { } origin)
            return false;
        var affected = stage.Blast(origin);
        _log.Write(string.Create(CultureInfo.InvariantCulture, $"Playground: air explosion on the {(onTable ? "table" : "counter")} at {origin.X:0.00}, {origin.Y:0.00}, {origin.Z:0.00} stirred {affected} rupees"));
        return true;
    }

    void WhirlOnTable(Point point, float dt)
    {
        if (_table is null)
            return;
        if (_table.Camera(_tableArea).OnPlane(point, _table.SweepHeight) is { } hit)
            _table.Whirl(_table.FloorPoint(hit), dt);
    }

    void WhirlOnCounter(Point point, float dt)
    {
        if (_counter is null)
            return;
        if (CounterCamera().OnPlane(point, PlaygroundCounter.Top) is { } hit)
            _counter.Whirl(_counter.FloorPoint(hit), dt);
    }

    void Steer(float dt)
    {
        if (_table is null || _counter is null)
            return;
        SyncStrength();
        if (!Alt)
            _altLatched = false;
        else if (!_altLatched && _drag != Drag.None && BlastAt(Pointer()))
            _altLatched = true;
        var point = Pointer();
        var table = _table.Camera(_tableArea);
        var counter = CounterCamera();
        var seam = (_tableArea.Right + _panel.X) / 2;
        var aim = point.X >= seam ? point with { X = seam - 1 } : point;
        switch (_drag)
        {
            case Drag.TableCarry when _table.Carried is { } held:
                if (point.X >= seam && !_counter.Delivering && !_table.Digging)
                {
                    var kind = _table.Take(held);
                    var start = _counter.CarryPoint(counter, point) ?? PlaygroundCounter.Clamp(new Vector3(-1.2f, _counter.HoldHeight, 0.9f));
                    _counter.Hold(_counter.Add(kind, start, Quaternion.Identity, Vector3.Zero), start);
                    _drag = Drag.CounterCarry;
                    break;
                }
                _table.Follow(table, aim);
                break;
            case Drag.CuccoTable when _table.Carried is not null:
                _table.Follow(table, aim);
                break;
            case Drag.CounterCarry when _counter.Carried is { } held:
                if (point.X < seam && _counter.IsWallet(held) && !_table.Playing)
                {
                    var counts = _counter.TakeWallet(held);
                    var start = _table.Reaching(table, aim) ?? new Vector3(PlaygroundTable.HalfWidth - 0.3f, PlaygroundTable.Carry, 0);
                    var back = _table.PutWallet(counts, start, Vector3.Zero);
                    _table.Hold(back.Handle, start);
                    _table.Follow(table, aim);
                    _drag = Drag.WalletTable;
                    break;
                }
                if (point.X < seam && !_counter.IsWallet(held) && !_table.Digging)
                {
                    var kind = _counter.Take(held);
                    var start = _table.Reaching(table, aim) ?? new Vector3(PlaygroundTable.HalfWidth - 0.2f, PlaygroundTable.Carry, 0);
                    _table.Hold(_table.Add(kind, start, Quaternion.Identity, Vector3.Zero), start);
                    _table.Follow(table, aim);
                    _drag = Drag.TableCarry;
                    break;
                }
                if (_counter.CarryPoint(counter, point.X < seam ? point with { X = seam } : point) is { } place)
                    _counter.Move(place);
                break;
            case Drag.WalletTable when _table.Carried is { } held && _table.WalletOf(held) is { } wallet:
                if (point.X >= seam && !_counter.Delivering && _counter.HasWallets && wallet.Value > 0 && wallet.Incoming == 0)
                {
                    var counts = _table.TakeWallet(wallet);
                    var start = _counter.CarryPoint(counter, point) ?? PlaygroundCounter.Clamp(new Vector3(-1.2f, _counter.HoldHeight, 0.9f));
                    _counter.Hold(_counter.AddWallet(counts, start), start);
                    _drag = Drag.CounterCarry;
                    break;
                }
                _table.Follow(table, aim);
                break;
            case Drag.Sweep:
                if ((ModifierKeys & Keys.Control) != 0)
                {
                    _table.EndSweep();
                    _drag = Drag.WhirlTable;
                    WhirlOnTable(aim, dt);
                }
                else if (table.OnPlane(point, _table.SweepHeight) is { } sweep)
                    _table.Sweep(sweep);
                break;
            case Drag.WhirlTable:
                if ((ModifierKeys & Keys.Control) == 0)
                {
                    if (table.OnPlane(point, _table.SweepHeight) is { } resumed)
                    {
                        _table.Sweep(resumed);
                        _drag = Drag.Sweep;
                    }
                    else
                        _drag = Drag.None;
                }
                else
                    WhirlOnTable(aim, dt);
                break;
            case Drag.WhirlCounter:
                if ((ModifierKeys & Keys.Control) == 0)
                    _drag = Drag.None;
                else
                    WhirlOnCounter(point, dt);
                break;
            case Drag.TableCarry:
            case Drag.CounterCarry:
            case Drag.WalletTable:
            case Drag.CuccoTable:
                _drag = Drag.None;
                break;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_broken is not null || _table is null || _counter is null || _drag != Drag.None || _temper is not null || _shut)
            return;
        if (_stage.Contains(e.Location))
            Wake();
        _last = _down = e.Location;
        _moved = false;
        SyncStrength();
        var table = _table.Camera(_tableArea);
        if (e.Button == MouseButtons.Left)
        {
            var onTable = _tableArea.Contains(e.Location);
            var onStage = _stage.Contains(e.Location);
            if (Alt && (onTable || onStage))
            {
                _altLatched = true;
                BlastAt(e.Location);
                if ((ModifierKeys & Keys.Control) != 0 && (onTable || !_counter.Delivering))
                {
                    _drag = onTable ? Drag.WhirlTable : Drag.WhirlCounter;
                    Capture = true;
                }
                return;
            }
            if ((ModifierKeys & Keys.Control) != 0 && (onTable || (onStage && !_counter.Delivering)))
            {
                _drag = onTable ? Drag.WhirlTable : Drag.WhirlCounter;
                Capture = true;
                return;
            }
            if (Dial(e.Location))
            {
                Invalidate();
                return;
            }
            _dialWasOpen = _dialOpen;
            _dialOpen = false;
            for (var i = 0; i < _rows.Count; i++)
                if (_rows[i].Contains(e.Location))
                {
                    if (_counter.Delivering)
                        return;
                    _picked = _picked == i ? -1 : i;
                    Say(_picked >= 0 ? ClerkLine.Picked : ClerkLine.Offer);
                    Invalidate();
                    return;
                }
            if (_tableArea.Contains(e.Location))
            {
                if (_table.Pick(table, e.Location) is { } handle && _table.CarryPoint(table, e.Location) is { } target)
                {
                    _table.Hold(handle, target);
                    _drag = _table.CuccoOf(handle) is not null ? Drag.CuccoTable : _table.WalletOf(handle) is null ? Drag.TableCarry : Drag.WalletTable;
                }
                else if (table.OnPlane(e.Location, _table.SweepHeight) is { } point)
                {
                    _table.Sweep(point);
                    _drag = Drag.Sweep;
                }
            }
            else if (_stage.Contains(e.Location))
            {
                var counter = CounterCamera();
                var knob = counter.Project(_counter.KnobAt);
                if (PlaygroundCounter.Minigames && Distance(counter.Project(_counter.ButtonAt), e.Location) < S(22))
                {
                    Ring();
                    return;
                }
                if (!_counter.Delivering && Distance(knob, e.Location) < S(28))
                    _drag = Drag.Lever;
                else if (_counter.Pick(counter, e.Location) is { } handle && _counter.CarryPoint(counter, e.Location) is { } target)
                {
                    _counter.Hold(handle, target);
                    _drag = Drag.CounterCarry;
                }
            }
        }
        else if (_tableArea.Contains(e.Location))
            _drag = e.Button switch
            {
                MouseButtons.Right => Drag.Orbit,
                MouseButtons.Middle => Drag.Pan,
                _ => Drag.None
            };
        if (_drag != Drag.None)
            Capture = true;
    }

    bool Dial(Point point)
    {
        if (_dialAnchor is null || !_dialCard.Contains(point))
            return false;
        for (var i = 0; i < _dial.Length; i++)
        {
            if (_dialUp[i].Contains(point))
                _dial[i] = (_dial[i] + 1) % 10;
            else if (_dialDown[i].Contains(point))
                _dial[i] = (_dial[i] + 9) % 10;
        }
        if (_dialCheck.Contains(point))
            FillWallet();
        return true;
    }

    static float Distance(PointF a, Point b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_table is null || _counter is null)
            return;
        if (Math.Abs(e.X - _down.X) + Math.Abs(e.Y - _down.Y) > S(4))
            _moved = true;
        switch (_drag)
        {
            case Drag.Orbit:
                _table.Orbit(-(e.X - _last.X) * 0.4f, (e.Y - _last.Y) * 0.3f);
                break;
            case Drag.Pan:
                _table.Pan(_table.Camera(_tableArea), _last, e.Location);
                break;
            case Drag.Lever:
                var counter = CounterCamera();
                var travel = Math.Max(S(20), counter.Project(_counter.KnobPulled).Y - counter.Project(_counter.KnobRest).Y);
                var fraction = (e.Y - _down.Y) / travel;
                _counter.Drag(fraction);
                if (fraction > 0.6f)
                {
                    _drag = Drag.None;
                    Capture = false;
                    Pull();
                }
                break;
            case Drag.None:
                Cursor = HandAt(e.Location) ? Cursors.Hand : Cursors.Default;
                break;
        }
        _last = e.Location;
    }

    bool HandAt(Point point)
    {
        if (_shut || _temper is not null)
            return false;
        if (_dialAnchor is not null && _dialCard.Contains(point))
            return _dialUp.Concat(_dialDown).Any(r => r.Contains(point)) || _dialCheck.Contains(point);
        if (_counter is null)
            return false;
        if (PlaygroundCounter.Minigames && _stage.Contains(point) && Distance(CounterCamera().Project(_counter.ButtonAt), point) < S(22))
            return true;
        if (_counter.Delivering)
            return false;
        if (_rows.Any(r => r.Contains(point)))
            return true;
        return _stage.Contains(point) && Distance(CounterCamera().Project(_counter.KnobAt), point) < S(28);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == Drag.Lever && _counter is not null)
        {
            if (!_moved)
            {
                _drag = Drag.None;
                Capture = false;
                Pull();
                return;
            }
            _counter.LetGo();
        }
        if (_drag == Drag.WalletTable && !_moved && _table?.Carried is { } held && _table.WalletOf(held) is { Empty: true })
            _dialOpen = !_dialWasOpen;
        EndDrag();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _drag != Drag.None)
            EndDrag();
    }

    void EndDrag()
    {
        var drag = _drag;
        _drag = Drag.None;
        if (_table is null || _counter is null)
            return;
        switch (drag)
        {
            case Drag.TableCarry:
                _table.Let();
                break;
            case Drag.CounterCarry when _counter.Carried is { } held:
                if (_counter.Delivering && _counter.IsWallet(held))
                    Return(_counter.TakeWallet(held));
                else if (_counter.Delivering)
                    _table.Chute(_counter.Take(held));
                else
                {
                    _counter.Release(false);
                    _counter.Drop(held);
                }
                break;
            case Drag.WalletTable:
            case Drag.CuccoTable:
                _table.Let();
                break;
            case Drag.Sweep:
                _table.EndSweep();
                break;
            case Drag.Lever:
                _counter.LetGo();
                break;
        }
        if (Capture)
            Capture = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_table is not null && !_shut && _temper is null && _tableArea.Contains(e.Location))
            _table.Zoom(MathF.Pow(0.88f, e.Delta / 120f));
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (_table is not null && !_shut && e.Button == MouseButtons.Right && _tableArea.Contains(e.Location))
            _table.Reset();
    }
}
