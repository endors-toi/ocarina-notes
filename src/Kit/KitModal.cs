namespace OcarinaNotes;

public abstract class KitModal : Form
{
    protected const int Wrap = 440;

    protected KitModal(bool fit = true)
    {
        Text = "Ocarina Notes";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        if (!fit)
        {
            Kit.Apply(this);
            return;
        }
        AutoScaleMode = AutoScaleMode.Font;
        Kit.Apply(this);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
    }

    protected TableLayoutPanel Band(string heading, int? wrap, Control? icon = null)
    {
        var title = new KitLabel
        {
            Text = heading,
            AutoSize = true,
            MaximumSize = wrap is { } width ? new Size(width, 0) : Size.Empty,
            Font = Kit.Bold(Kit.BodySize * 1.25f, this),
            ForeColor = Kit.Text,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        var band = new TableLayoutPanel
        {
            ColumnCount = icon is null ? 1 : 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 18),
            Margin = new Padding(0)
        };
        if (icon is null)
            band.Controls.Add(title, 0, 0);
        else
        {
            title.Anchor = AnchorStyles.Left;
            band.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            band.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            band.Controls.Add(icon, 0, 0);
            band.Controls.Add(title, 1, 0);
        }
        Kit.Banded(band);
        return band;
    }

    protected static KitLabel Body(string text, int wrap, Padding margin) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(wrap, 0),
        ForeColor = Kit.Text,
        Margin = margin
    };

    protected static KitButton Button(string text, DialogResult result, bool last = false) => new()
    {
        Text = text,
        AutoSize = true,
        DialogResult = result,
        Margin = last ? new Padding(0) : new Padding(0, 0, 8, 0)
    };

    protected static FlowLayoutPanel Buttons(Padding margin, params Control[] buttons)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Anchor = AnchorStyles.Right,
            Margin = margin
        };
        row.Controls.AddRange(buttons);
        return row;
    }

    protected void Stack(params Control[] rows)
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.Controls.AddRange(rows);
        Controls.Add(layout);
    }

    protected DialogResult ShowModal(IWin32Window? owner)
    {
        var opener = Kit.FocusedIn(owner);
        if (owner is null)
            StartPosition = FormStartPosition.CenterScreen;
        var result = ShowDialog(owner);
        Kit.GiveBack(opener);
        return result;
    }
}
