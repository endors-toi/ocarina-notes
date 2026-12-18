namespace OcarinaNotes;

public sealed class KitField : Panel
{
    const int Inset = 4;

    readonly TextBox _box;

    public KitField(TextBox box)
    {
        _box = box;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Margin = box.Margin;
        Anchor = box.Anchor;
        Padding = new Padding(Inset + 1);
        BackColor = Kit.Raised;
        Width = box.Width + Padding.Horizontal;
        box.BorderStyle = BorderStyle.None;
        box.Font = Kit.SystemBody;
        box.BackColor = Kit.Raised;
        box.ForeColor = Kit.Text;
        box.Margin = Padding.Empty;
        box.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        box.Dock = DockStyle.Fill;
        Kit.Theme(box, "DarkMode_Explorer");
        Controls.Add(box);
        Fit();
        box.FontChanged += (_, _) => Fit();
        FontChanged += (_, _) => Fit();
        box.Enter += (_, _) =>
        {
            if (MouseButtons == MouseButtons.None && box.IsHandleCreated)
                box.BeginInvoke(() => box.Select(box.TextLength, 0));
        };
        box.GotFocus += (_, _) => Invalidate();
        box.LostFocus += (_, _) => Invalidate();
    }

    void Fit() => Height = _box.PreferredHeight + Padding.Vertical;

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var fill = new SolidBrush(Kit.Raised))
            e.Graphics.FillRectangle(fill, ClientRectangle);
        using var pen = new Pen(_box.Focused ? Kit.Rim : Kit.Frame);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
}
