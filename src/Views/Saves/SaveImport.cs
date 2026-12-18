using System.Globalization;

namespace OcarinaNotes;

public sealed record ImportRequest(string Folder, string Origin);

public sealed class SaveImport : KitModal
{
    readonly ImportList _list;
    readonly KitButton _close;

    SaveImport(SaveKeeper keeper, GameData data, MessageNames names, Config config) : base(false)
    {
        var band = Band("Import a save", null);
        band.Dock = DockStyle.Top;

        _list = new ImportList(this, keeper, data, names, config) { Dock = DockStyle.Fill };
        _close = new KitButton { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Top };
        var foot = new Panel { Dock = DockStyle.Bottom, Height = _close.GetPreferredSize(Size.Empty).Height + LogicalToDeviceUnits(24) };
        foot.Controls.Add(_close);
        foot.Resize += (_, _) => _close.Location = new Point(foot.ClientSize.Width - _close.Width - LogicalToDeviceUnits(16), LogicalToDeviceUnits(12));
        CancelButton = _close;

        Controls.Add(_list);
        Controls.Add(foot);
        Controls.Add(band);
        ClientSize = new Size(LogicalToDeviceUnits(620), LogicalToDeviceUnits(480));
        FormClosed += (_, _) => _list.Stop();
    }

    public ImportRequest? Request { get; private set; }

    internal void Choose(ImportRequest request)
    {
        Request = request;
        DialogResult = DialogResult.OK;
        Close();
    }

    internal void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose a save's folder, or the folder that holds it.", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        Choose(new ImportRequest(dialog.SelectedPath, "Folder"));
    }

    public static ImportRequest? Ask(IWin32Window? owner, SaveKeeper keeper, GameData data, MessageNames names, Config config)
    {
        using var dialog = new SaveImport(keeper, data, names, config);
        return dialog.ShowModal(owner) == DialogResult.OK ? dialog.Request : null;
    }
}
