using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitGrowField : Panel
{
    const int Inset = 4;
    const int Grip = 12;
    const int MostLines = 6;

    static int _sessionLines = 1;

    readonly TextBox _box;
    int _lines = _sessionLines;
    int? _dragFrom;
    int _dragLines;
    bool _overGrip;

    public event Action? Grown;

    public KitGrowField(TextBox box)
    {
        _box = box;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Raised;
        box.Multiline = true;
        box.WordWrap = true;
        box.AcceptsReturn = false;
        box.ScrollBars = ScrollBars.None;
        box.BorderStyle = BorderStyle.None;
        box.Font = Kit.SystemBody;
        box.BackColor = Kit.Raised;
        box.ForeColor = Kit.Text;
        box.Margin = Padding.Empty;
        box.Dock = DockStyle.Fill;
        box.TextChanged += (_, _) =>
        {
            if (box.Text.Contains('\n') || box.Text.Contains('\r'))
                box.Text = box.Text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        };
        Kit.Theme(box, "DarkMode_Explorer");
        Controls.Add(box);
        Fit();
        Kit.Follow(this, Fit);
        box.FontChanged += (_, _) => Grown?.Invoke();
    }

    int LineHeight => _box.Font.Height;

    public int WantedHeight => _lines * LineHeight + Padding.Vertical + 2;

    void Fit() => Padding = new Padding(Inset + 1, Inset + 1, LogicalToDeviceUnits(Grip) + 2, Inset + 1);

    Rectangle GripBounds()
    {
        var size = LogicalToDeviceUnits(Grip);
        return new Rectangle(ClientSize.Width - size - 2, ClientSize.Height - size - 2, size, size);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !GripBounds().Contains(e.Location))
            return;
        _dragFrom = PointToScreen(e.Location).Y;
        _dragLines = _lines;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is { } from)
        {
            var lines = Math.Clamp(_dragLines + (int)Math.Round((PointToScreen(e.Location).Y - from) / (double)LineHeight), 1, MostLines);
            if (lines != _lines)
            {
                _lines = lines;
                _sessionLines = lines;
                Grown?.Invoke();
            }
            return;
        }
        var over = GripBounds().Contains(e.Location);
        if (over == _overGrip)
            return;
        _overGrip = over;
        Cursor = over ? Cursors.SizeNS : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragFrom = null;
        Capture = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragFrom is not null || !_overGrip)
            return;
        _overGrip = false;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var fill = new SolidBrush(Kit.Raised))
            g.FillRectangle(fill, ClientRectangle);
        using (var pen = new Pen(Kit.Frame))
            g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        var grip = GripBounds();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(_overGrip || _dragFrom is not null ? Kit.Rim : Kit.Frame, LogicalToDeviceUnits(1) * 1.5f);
        for (var i = 1; i <= 3; i++)
        {
            var step = grip.Width * i / 3f;
            g.DrawLine(line, grip.Right - step, grip.Bottom, grip.Right, grip.Bottom - step);
        }
    }
}
