using System.Globalization;

namespace OcarinaNotes;

public sealed class ImportList : KitScrollView
{
    const int Pad = 16;
    const int Gap = 10;
    const int ButtonHeight = 30;

    sealed class Row
    {
        public required FoundSave Found { get; init; }
        public bool Read { get; set; }
        public string? Place { get; set; }
        public DateTime? Saved { get; set; }
        public int Slots { get; set; }
        public bool Known { get; set; }
        public bool Unreadable { get; set; }
    }

    readonly SaveImport _owner;
    readonly SaveKeeper _keeper;
    readonly GameData _data;
    readonly MessageNames _names;
    readonly Config _config;
    readonly List<Row> _rows = new();
    readonly CancellationTokenSource _stop = new();
    bool _ports;
    bool _searching;
    bool _searched;

    public ImportList(SaveImport owner, SaveKeeper keeper, GameData data, MessageNames names, Config config)
    {
        _owner = owner;
        _keeper = keeper;
        _data = data;
        _names = names;
        _config = config;
    }

    public void Stop() => _stop.Cancel();

    protected override int Lay(Graphics? g, int width)
    {
        var pad = S(Pad);
        return _ports ? Ports(g, pad, width - pad * 2) : Choices(g, pad, width - pad * 2);
    }

    int Choices(Graphics? g, int pad, int width)
    {
        var y = pad;
        y = Choice(g, "From another port", "Saves of Triforce, Hookshot, HeyListen, Longshot, Project ReLink, Ocarina Reborn, NX2navi, NX2Saria, Rekarina and the Switch emulators, found on this PC.", pad, y, width, OpenPorts) + S(Gap);
        y = Choice(g, "From a folder", "A save's own folder, or the folder that holds it.", pad, y, width, _owner.ChooseFolder);
        return y + pad;
    }

    int Choice(Graphics? g, string heading, string text, int x, int y, int width, Action act)
    {
        var inset = S(14);
        var title = Kit.Bold(Kit.BodySize * 1.1f, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var textHeight = Kit.MeasureText(text, body, new Size(width - inset * 2, int.MaxValue), flags).Height;
        var box = new Rectangle(x, y, width, inset * 2 + title.Height + S(6) + textHeight);
        if (g is not null)
        {
            var hovered = Hovered(box);
            using (var path = Kit.Rounded(box, S(6)))
            {
                using (var fill = new SolidBrush(hovered ? Kit.Tab : Kit.Button))
                    g.FillPath(fill, path);
                using var edge = new Pen(hovered ? Kit.Rim : Kit.Frame);
                g.DrawPath(edge, path);
            }
            Draw(g, heading, title, new Rectangle(box.X + inset, box.Y + inset, width - inset * 2, title.Height), hovered ? Kit.Gold : Kit.Text);
            Kit.DrawText(g, text, body, new Rectangle(box.X + inset, box.Y + inset + title.Height + S(6), width - inset * 2, textHeight), Kit.Muted, flags);
            Act(g, box, act);
        }
        return box.Bottom;
    }

    void OpenPorts()
    {
        _ports = true;
        AutoScrollPosition = Point.Empty;
        Relayout();
        if (_searching || _searched)
            return;
        _searching = true;
        var live = SaveSet.ProfileIn(_config.Place.SaveRoot) is { } folder ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) : null;
        var table = _data.Current;
        var stop = _stop.Token;
        Task.Run(() =>
        {
            try
            {
                SaveSources.Find(_config, found =>
                {
                    if (string.Equals(found.Folder, live, StringComparison.OrdinalIgnoreCase))
                        return;
                    var row = new Row { Found = found };
                    Post(() =>
                    {
                        _rows.Add(row);
                        Relayout();
                    });
                    Read(row, table);
                }, stop);
            }
            catch (OperationCanceledException)
            {
            }
            Post(() =>
            {
                _searching = false;
                _searched = true;
                Relayout();
            });
        });
    }

    void Read(Row row, GameDataTable? table)
    {
        try
        {
            var set = SaveSet.Read(row.Found.Folder, table);
            row.Unreadable = set.Problems.Count > 0 || set.Slots.Count == 0;
            row.Place = set.Newest?.Caption.Place;
            row.Saved = set.Newest?.Saved;
            row.Slots = set.Slots.Count;
            row.Known = _keeper.Library.Same(set.Files) is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            row.Unreadable = true;
        }
        row.Read = true;
        Post(Relayout);
    }

    int Ports(Graphics? g, int pad, int width)
    {
        var y = pad;
        var bold = Kit.Bold(Kit.BodySize, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var back = "‹ Back";
        var backBox = new Rectangle(pad, y, Kit.MeasureText(back, bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4), bold.Height);
        if (g is not null)
        {
            Draw(g, back, bold, backBox, Hovered(backBox) ? Kit.Gold : Kit.Rim);
            Act(g, backBox, () =>
            {
                _ports = false;
                AutoScrollPosition = Point.Empty;
                Relayout();
            });
        }
        y += bold.Height + S(12);
        var status = _searching
            ? SaveSources.Scanned || _rows.Count > 0 ? "Looking for other ports' saves…" : "Looking for other ports on this PC. The first search can take a minute…"
            : _rows.Count == 0 ? "No other port's save was found on this PC." : null;
        if (status is not null)
        {
            Draw(g, status, body, new Rectangle(pad, y, width, body.Height), Kit.Muted);
            y += body.Height + S(12);
        }
        foreach (var row in _rows.OrderBy(r => r.Found.Port, StringComparer.OrdinalIgnoreCase).ThenByDescending(r => r.Saved))
            y = PortRow(g, row, pad, y, width) + S(Gap);
        return y + pad;
    }

    int PortRow(Graphics? g, Row row, int x, int y, int width)
    {
        var inset = S(12);
        var bold = Kit.Bold(Kit.BodySize, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var height = inset * 2 + bold.Height + S(4) + body.Height + S(2) + small.Height;
        var box = new Rectangle(x, y, width, height);
        var label = !row.Read ? "Reading…" : row.Unreadable ? "Cannot be read" : row.Known ? "In your library" : null;
        var buttonWidth = Kit.MeasureText("Import", bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(36) + S(ButtonHeight) / 2;
        var right = label is null ? buttonWidth : Kit.MeasureText(label, bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4);
        var textWidth = width - inset * 3 - right;
        if (g is null)
            return box.Bottom;
        using (var path = Kit.Rounded(box, S(6)))
        using (var edge = new Pen(Kit.Frame))
            g.DrawPath(edge, path);
        var ty = box.Y + inset;
        Draw(g, row.Found.Port, bold, new Rectangle(box.X + inset, ty, textWidth, bold.Height), Kit.Text);
        ty += bold.Height + S(4);
        var place = row.Place is null ? null : _names.Location(row.Place) ?? row.Place;
        var saved = row.Saved is { } at ? When.Relative(at) : null;
        var line = row.Read && !row.Unreadable
            ? string.Join("   ", new[] { place, saved is null ? null : $"saved {saved}", row.Slots == 1 ? "1 slot" : $"{row.Slots} slots" }.OfType<string>())
            : "";
        Draw(g, line, body, new Rectangle(box.X + inset, ty, textWidth, body.Height), Kit.Muted);
        ty += body.Height + S(2);
        Draw(g, row.Found.Folder, small, new Rectangle(box.X + inset, ty, textWidth, small.Height), Kit.Faint, TextFormatFlags.PathEllipsis);
        if (label is not null)
        {
            Draw(g, label, bold, new Rectangle(box.Right - inset - right, box.Y + (height - bold.Height) / 2, right, bold.Height), row.Known ? Kit.Gold : Kit.Muted, TextFormatFlags.Right);
            return box.Bottom;
        }
        var button = new Rectangle(box.Right - inset - buttonWidth, box.Y + (height - S(ButtonHeight)) / 2, buttonWidth, S(ButtonHeight));
        KitButton.PaintPill(g, button, "Import", bold, true, false, Hovered(button), false);
        Act(g, button, () => _owner.Choose(new ImportRequest(row.Found.Folder, $"Port {row.Found.Port}")));
        return box.Bottom;
    }

    void Post(Action act)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    act();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stop.Cancel();
            _stop.Dispose();
        }
        base.Dispose(disposing);
    }
}
