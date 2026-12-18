namespace OcarinaNotes;

public sealed class SaveFilePicker : KitModal
{
    const int Wide = 640;

    readonly FileStrip _strip;

    SaveFilePicker(string heading, string text, IReadOnlyList<FileView> files, Func<FileView, string> holds, Func<TriforceFile, bool> selected)
    {
        var band = Band(heading, Wide);
        var body = Body(text, Wide, new Padding(16, 12, 16, 4));
        _strip = new FileStrip(files, holds, selected, Choose) { Margin = new Padding(16, 10, 16, 4) };
        var cancel = Button("Cancel", DialogResult.Cancel, true);
        var buttons = Buttons(new Padding(16, 10, 16, 14), cancel);
        AcceptButton = cancel;
        CancelButton = cancel;
        Stack(band, body, _strip, buttons);
        _strip.Fit();
        Shown += (_, _) => cancel.Focus();
    }

    public TriforceFile? Chosen { get; private set; }

    void Choose(TriforceFile file)
    {
        Chosen = file;
        DialogResult = DialogResult.OK;
        Close();
    }

    public static TriforceFile? Ask(IWin32Window? owner, string heading, string text, IReadOnlyList<FileView> files, Func<FileView, string> holds, Func<TriforceFile, bool> selected)
    {
        using var picker = new SaveFilePicker(heading, text, files, holds, selected);
        picker.ShowModal(owner);
        return picker.Chosen;
    }
}

sealed class FileStrip : KitScrollView
{
    const int TileWidth = 200;
    const int Gap = 12;
    const int Pad = 8;

    readonly IReadOnlyList<FileView> _files;
    readonly Func<FileView, string> _holds;
    readonly Func<TriforceFile, bool> _selected;
    readonly Action<TriforceFile> _choose;

    public FileStrip(IReadOnlyList<FileView> files, Func<FileView, string> holds, Func<TriforceFile, bool> selected, Action<TriforceFile> choose)
    {
        _files = files;
        _holds = holds;
        _selected = selected;
        _choose = choose;
        AutoScroll = false;
    }

    protected override Color Surface => Kit.Body;

    public void Fit()
    {
        var width = _files.Count * S(TileWidth) + Math.Max(0, _files.Count - 1) * S(Gap);
        Size = new Size(width, Lay(null, width));
    }

    protected override int Lay(Graphics? g, int width)
    {
        var tile = S(TileWidth);
        var gap = S(Gap);
        var pad = S(Pad);
        var bold = Kit.Bold(Kit.BodySize, this);
        var body = Kit.Regular(Kit.BodySize * 0.9f, this);
        var small = Kit.Regular(Kit.BodySize * 0.85f, this);
        var pictureWidth = tile - pad * 2;
        var pictureHeight = pictureWidth * 9 / 16;
        var height = pad + pictureHeight + S(6) + bold.Height + S(2) + body.Height + S(1) + small.Height + pad;
        for (var i = 0; i < _files.Count; i++)
        {
            var view = _files[i];
            var box = new Rectangle(i * (tile + gap), 0, tile, height);
            if (g is null)
                continue;
            var enabled = !view.Unread;
            var selected = _selected(view.File);
            var hovered = enabled && Hovered(box);
            if (hovered)
                using (var fill = new SolidBrush(Kit.Tab))
                    g.FillRectangle(fill, box);
            using (var edge = new Pen(hovered ? Kit.Gold : selected ? Kit.Rim : Kit.Frame, hovered || selected ? S(2) : 1))
                g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
            var y = box.Y + pad;
            var picture = new Rectangle(box.X + pad, y, pictureWidth, pictureHeight);
            if (view.Glance?.Picture is { } bitmap)
                g.DrawImage(bitmap, picture);
            else
                Tile(g, picture);
            y += pictureHeight + S(6);
            var right = box.Right - pad;
            if (selected)
            {
                var span = (int)Kit.MeasureText("Selected", bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4);
                Draw(g, "Selected", bold, new Rectangle(right - span, y, span, bold.Height), Kit.Gold, TextFormatFlags.Right);
                right -= span + S(6);
            }
            Draw(g, view.File.Name, bold, new Rectangle(box.X + pad, y, Math.Max(0, right - box.X - pad), bold.Height), enabled ? Kit.Text : Kit.Faint);
            y += bold.Height + S(2);
            Draw(g, _holds(view), body, new Rectangle(box.X + pad, y, pictureWidth, body.Height), view.Empty || !enabled ? Kit.Muted : Kit.Text);
            y += body.Height + S(1);
            var when = view.Glance?.Saved is { } saved ? $"saved {When.Relative(saved)}" : "";
            Draw(g, when, small, new Rectangle(box.X + pad, y, pictureWidth, small.Height), Kit.Faint);
            if (enabled)
            {
                var file = view.File;
                Act(g, box, () => _choose(file));
            }
        }
        return height;
    }
}
