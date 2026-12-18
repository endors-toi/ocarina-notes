namespace OcarinaNotes;

public sealed class KitPrompt : KitModal
{
    readonly KitLabel _said;
    readonly FlowLayoutPanel _buttons;
    readonly KitButton _close;

    KitPrompt(string heading, string text, string close)
    {
        var band = Band(heading, Wrap);
        var body = Body(text, Wrap, new Padding(16, 12, 16, 4));
        _said = new KitLabel
        {
            Text = "",
            AutoSize = true,
            MaximumSize = new Size(Wrap, 0),
            ForeColor = Kit.Rim,
            Font = Kit.Bold(Kit.BodySize, this),
            Margin = new Padding(16, 6, 16, 4),
            Visible = false
        };

        _close = Button(close, DialogResult.Cancel, true);
        _buttons = Buttons(new Padding(16, 10, 16, 14), _close);
        AcceptButton = _close;
        CancelButton = _close;

        Stack(band, body, _said, _buttons);
        Shown += (_, _) => _close.Focus();
    }

    public void Say(string text)
    {
        _said.Text = text;
        _said.Visible = text.Length > 0;
    }

    public void CloseText(string text) => _close.Text = text;

    public static void Show(IWin32Window? owner, string heading, string text, string close, params (string Text, Func<KitPrompt, bool> Act)[] choices)
    {
        using var prompt = new KitPrompt(heading, text, close);
        for (var i = 0; i < choices.Length; i++)
        {
            var (label, act) = choices[i];
            var button = new KitButton { Text = label, AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
            button.Click += (_, _) =>
            {
                if (act(prompt))
                {
                    prompt.DialogResult = DialogResult.OK;
                    prompt.Close();
                }
            };
            prompt._buttons.Controls.Add(button);
            prompt._buttons.Controls.SetChildIndex(button, i);
        }
        prompt.ShowModal(owner);
    }

    public static int Choose(IWin32Window? owner, string heading, string text, string close, params string[] choices)
    {
        var chosen = -1;
        Show(owner, heading, text, close, choices.Select((label, i) => (label, (Func<KitPrompt, bool>)(_ =>
        {
            chosen = i;
            return true;
        }))).ToArray());
        return chosen;
    }
}
