using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitSlider : KitHover
{
    const int TrackHeight = 6;
    const int Knob = 16;
    const int Tall = 24;
    const float Step = 0.05f;

    float _value;
    bool _dragging;

    public event Action<float>? Moved;
    public event Action? Released;

    public KitSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Slider;
        BackColor = Color.Transparent;
        Height = LogicalToDeviceUnits(Tall);
        Kit.Follow(this, () =>
        {
            Height = LogicalToDeviceUnits(Tall);
            Invalidate();
        });
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Value
    {
        get => _value;
        set
        {
            var clamped = float.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
            if (Math.Abs(clamped - _value) < 1e-4f)
                return;
            _value = clamped;
            AccessibleDescription = $"{Math.Round(_value * 100)} %";
            Invalidate();
        }
    }

    public bool Dragging => _dragging;

    int S(int value) => LogicalToDeviceUnits(value);

    RectangleF Track => new(S(Knob) / 2f, (Height - S(TrackHeight)) / 2f, Math.Max(1, Width - S(Knob)), S(TrackHeight));

    void Pick(int x)
    {
        var track = Track;
        Value = (x - track.X) / track.Width;
        Moved?.Invoke(_value);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        if (CanFocus)
            Focus();
        _dragging = true;
        Capture = true;
        Pick(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
            Pick(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging)
            return;
        _dragging = false;
        Capture = false;
        Released?.Invoke();
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        float? to = e.KeyCode switch
        {
            Keys.Left or Keys.Down => _value - Step,
            Keys.Right or Keys.Up => _value + Step,
            Keys.Home => 0,
            Keys.End => 1,
            _ => null
        };
        if (to is not { } next)
            return;
        e.Handled = true;
        Value = next;
        Moved?.Invoke(_value);
        Released?.Invoke();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(KitButton.Background(Parent));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var track = Track;
        using (var path = Kit.Pill(track))
        using (var fill = new SolidBrush(Kit.Band))
            g.FillPath(fill, path);
        var filled = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * _value), track.Height);
        if (_value > 0)
            using (var path = Kit.Pill(filled))
            using (var fill = new SolidBrush(Enabled ? Kit.TabSelected : Kit.Frame))
                g.FillPath(fill, path);
        var knob = S(Knob);
        var centre = new PointF(track.X + track.Width * _value, Height / 2f);
        var knobBox = new RectangleF(centre.X - knob / 2f, centre.Y - knob / 2f, knob, knob);
        using (var fill = new SolidBrush(!Enabled ? Kit.Frame : _dragging || Hover ? Kit.Gold : Kit.Rim))
            g.FillEllipse(fill, knobBox);
        using (var edge = new Pen(Kit.Body, Math.Max(1, S(2))))
            g.DrawEllipse(edge, knobBox);
        if (Focused && ShowFocusCues)
            using (var ring = new Pen(Kit.Rim) { DashStyle = DashStyle.Dot })
                g.DrawEllipse(ring, RectangleF.Inflate(knobBox, S(3), S(3)));
    }
}
