using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitCard : Panel
{
    const int Corner = 6;
    const int Inset = 18;

    readonly KitHeading _heading;
    readonly KitLabel _note;
    readonly Panel _top;
    readonly KitFoot? _foot;
    readonly bool _boxed;
    Control? _action;
    bool _bare;
    bool _headless;

    public KitCard(string heading, Control body, string? link = null, Action? open = null, bool footText = false, bool boxed = false)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _boxed = boxed;
        BackColor = Kit.Body;
        Padding = new Padding(LogicalToDeviceUnits(Inset));
        _heading = new KitHeading(16f * 0.75f / Kit.BodySize) { Text = heading, Dock = DockStyle.Fill, BackColor = Surface, AutoSize = false };
        _note = new KitLabel { Dock = DockStyle.Right, AutoSize = true, ForeColor = Kit.Faint, BackColor = Surface, TextAlign = ContentAlignment.TopRight, Padding = new Padding(0, LogicalToDeviceUnits(3), 0, 0) };
        _top = new Panel { Dock = DockStyle.Top, BackColor = Surface };
        _top.Controls.Add(_heading);
        _top.Controls.Add(_note);
        body.Dock = DockStyle.Fill;
        body.BackColor = Surface;
        Controls.Add(body);
        if (link is not null && open is not null)
        {
            _foot = new KitFoot(link, open, footText) { Dock = DockStyle.Bottom, BackColor = Surface };
            Controls.Add(_foot);
        }
        Controls.Add(_top);
        Fit();
        Kit.Follow(this, Fit);
    }

    public void HeadingInfo(KitInfo info)
    {
        _top.Controls.Add(info);
        info.Beside(_heading);
    }

    public KitButton HeaderAction(string text, Action click)
    {
        var button = new KitButton { Text = text, BackColor = Surface, Padding = new Padding(14, 3, 14, 3) };
        button.Click += (_, _) => click();
        HeaderControl(button);
        return button;
    }

    public void HeaderControl(Control control)
    {
        _action = control;
        control.Dock = DockStyle.Right;
        _top.Controls.Add(control);
        Fit();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Heading
    {
        get => _heading.Text;
        set
        {
            if (_heading.Text != value)
                _heading.Text = value;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Note
    {
        get => _note.Text;
        set => _note.Text = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Bare
    {
        get => _bare;
        set
        {
            if (_bare == value)
                return;
            _bare = value;
            _top.Visible = !value && !_headless;
            Padding = value ? Padding.Empty : new Padding(LogicalToDeviceUnits(Inset));
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Headless
    {
        get => _headless;
        set
        {
            if (_headless == value)
                return;
            _headless = value;
            _top.Visible = !_bare && !value;
        }
    }

    public Control? Foot => _foot;

    public Color Surface => _boxed ? Kit.Raised : Kit.Body;

    public int Chrome => Padding.Vertical + (_bare || _headless ? 0 : _top.Height) + (_foot?.Height ?? 0);

    void Fit()
    {
        _top.Height = _heading.PreferredHeight + LogicalToDeviceUnits(6);
        _note.Font = Kit.Regular(Kit.BodySize, this);
        if (_action is not null)
        {
            var size = _action.GetPreferredSize(Size.Empty);
            _top.Height = Math.Max(_top.Height, size.Height + LogicalToDeviceUnits(6));
            _action.Width = size.Width;
            _top.Padding = new Padding(0, 0, 0, LogicalToDeviceUnits(6));
        }
        _foot?.Fit();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var back = new SolidBrush(Parent?.BackColor ?? Kit.Body);
        e.Graphics.FillRectangle(back, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_bare || !_boxed)
            return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Kit.Rounded(r, LogicalToDeviceUnits(Corner));
        using (var fill = new SolidBrush(Kit.Raised))
            g.FillPath(fill, path);
        using (var edge = new Pen(Kit.Band))
            g.DrawPath(edge, path);
    }

    sealed class KitFoot : Control
    {
        readonly string _link;
        readonly Action _open;
        readonly bool _ruled;
        bool _hover;
        bool _pressed;

        public KitFoot(string link, Action open, bool ruled)
        {
            _link = link;
            _open = open;
            _ruled = ruled;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Kit.Raised;
            TabStop = true;
            Cursor = Cursors.Default;
            AccessibleRole = AccessibleRole.Link;
            AccessibleName = link;
        }

        Rectangle LinkBounds()
        {
            var size = PillSize();
            return new Rectangle(Width - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        }

        Size PillSize()
        {
            var font = Kit.Bold(Kit.BodySize, this);
            var text = Kit.MeasureText(_link, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            var height = text.Height + LogicalToDeviceUnits(10);
            return new Size(text.Width + LogicalToDeviceUnits(20) + height / 2, height);
        }

        public void Fit() => Height = Math.Max(_ruled ? Kit.Regular(Kit.BodySize, this).Height * 2 : 0, PillSize().Height) + LogicalToDeviceUnits(12);

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var over = LinkBounds().Contains(e.Location);
            if (over == _hover)
                return;
            _hover = over;
            Cursor = over ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && LinkBounds().Contains(e.Location))
            {
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && LinkBounds().Contains(e.Location))
                _open();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is Keys.Enter or Keys.Space)
                _open();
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

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (_ruled)
                using (var rule = new Pen(Kit.Band))
                    g.DrawLine(rule, 0, 0, Width, 0);
            var link = LinkBounds();
            if (Text.Length > 0)
            {
                var left = new Rectangle(0, 0, Math.Max(0, link.Left - LogicalToDeviceUnits(8)), Height);
                Kit.DrawText(g, Text, Kit.Regular(Kit.BodySize, this), left, Kit.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
            KitButton.PaintPill(g, link, _link, Kit.Bold(Kit.BodySize, this), true, Focused && ShowFocusCues, _hover, _pressed);
        }
    }
}
