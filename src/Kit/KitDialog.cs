namespace OcarinaNotes;

public sealed class KitDialog : KitModal
{
    KitDialog(string heading, string text, string? confirm, Control? detail)
    {
        var icon = new PictureBox
        {
            Image = new Icon(SystemIcons.Warning, 32, 32).ToBitmap(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(32, 32),
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 12, 0),
            Anchor = AnchorStyles.Left
        };
        var band = Band(heading, Wrap - 44, icon);
        var body = Body(text, Wrap, new Padding(16, 12, 16, 12));

        var cancel = Button(confirm is null ? "OK" : "Cancel", DialogResult.Cancel, true);
        var buttons = confirm is null
            ? Buttons(new Padding(16, 4, 16, 14), cancel)
            : Buttons(new Padding(16, 4, 16, 14), Button(confirm, DialogResult.OK), cancel);
        AcceptButton = cancel;
        CancelButton = cancel;

        Stack(detail is null ? new Control[] { band, body, buttons } : new Control[] { band, body, detail, buttons });
        Shown += (_, _) => cancel.Focus();
    }

    public static void Tell(IWin32Window? owner, string heading, string text)
    {
        using var dialog = new KitDialog(heading, text, null, null);
        dialog.ShowModal(owner);
    }

    public static bool Show(IWin32Window? owner, string heading, string text, string confirm = "Uninstall anyway", Control? detail = null)
    {
        using var dialog = new KitDialog(heading, text, confirm, detail);
        return dialog.ShowModal(owner) == DialogResult.OK;
    }
}
