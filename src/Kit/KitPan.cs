namespace OcarinaNotes;

public sealed class KitPan
{
    const int Ms = 320;

    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    Control? _leaving;
    Control? _coming;
    Rectangle _area;
    int _direction;
    long _start;

    public KitPan(Control host)
    {
        _timer.Tick += (_, _) =>
        {
            if (Progress() >= 1f)
                Stop();
            else
                Place();
        };
        host.Disposed += (_, _) => _timer.Dispose();
    }

    public Control? Coming => _coming;

    public void Go(Control leaving, Control coming, bool forward)
    {
        Stop();
        if (leaving == coming)
            return;
        _leaving = leaving;
        _coming = coming;
        _direction = forward ? 1 : -1;
        _start = Environment.TickCount64;
        Place();
        leaving.Visible = true;
        coming.Visible = true;
        _timer.Start();
    }

    public void Stop()
    {
        if (_leaving is not { } leaving || _coming is not { } coming)
            return;
        _timer.Stop();
        _leaving = null;
        _coming = null;
        leaving.Visible = false;
        if (!_area.IsEmpty)
        {
            leaving.Bounds = _area;
            coming.Bounds = _area;
        }
    }

    public void Hold()
    {
        if (_leaving is not { } leaving || _coming is not { } coming)
            return;
        leaving.Visible = true;
        coming.Visible = true;
    }

    public bool Lay(Rectangle area)
    {
        _area = area;
        if (_leaving is null)
            return false;
        Place();
        return true;
    }

    float Progress() => (Environment.TickCount64 - _start) / (float)Ms;

    void Place()
    {
        if (_leaving is not { } leaving || _coming is not { } coming || _area.IsEmpty)
            return;
        var e = 1f - Math.Clamp(Progress(), 0f, 1f);
        var shift = (int)Math.Round(_area.Width * (1f - e * e * e));
        leaving.Bounds = _area with { X = _area.X - _direction * shift };
        coming.Bounds = _area with { X = _area.X + _direction * (_area.Width - shift) };
        leaving.Update();
        coming.Update();
    }
}
