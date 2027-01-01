using System.Diagnostics;
using System.Globalization;

namespace OcarinaNotes;

public sealed class SavesList : KitScrollView
{
    protected override Color Surface => Kit.Body;

    const int Pad = 16;
    const int Gap = 14;
    const int PictureWidth = 224;
    const int SlotWidth = 150;
    const int ButtonHeight = 30;
    const int Hearts = 20;
    const int HeartSize = 15;
    const int IconSize = 20;
    const int BarRows = 4;
    const string WalletIcon = "Item_Wallet_Medium";

    readonly SavesView _owner;
    readonly MessageNames _names;
    readonly StudioArt _studio;
    readonly HashSet<string> _open = new(StringComparer.Ordinal);
    readonly Dictionary<string, Rectangle> _titles = new(StringComparer.Ordinal);
    readonly TextBox _box;
    readonly KitField _field;
    readonly Font _boxFont;
    LibrarySave? _renaming;
    string _renameFrom = "";
    string _message = "";

    public SavesList(SavesView owner, MessageNames names, StudioArt studio)
    {
        _owner = owner;
        _names = names;
        _studio = studio;
        _box = new TextBox { MaxLength = 40 };
        _field = new KitField(_box) { Visible = false };
        _boxFont = new Font(Kit.SystemBody.FontFamily, Kit.BodySize * 1.25f, FontStyle.Bold, GraphicsUnit.Point);
        _box.Font = _boxFont;
        _box.KeyDown += RenameKey;
        _box.LostFocus += (_, _) => EndRename(true);
        Controls.Add(_field);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Message
    {
        get => _message;
        set
        {
            _message = value;
            Refill();
            if (value.Length > 0)
                AutoScrollPosition = Point.Empty;
        }
    }

    public void Refill() => Relayout();

    protected override int Lay(Graphics? g, int width)
    {
        var pad = S(Pad);
        var y = pad;
        var library = _owner.Keeper.Library;
        var saves = library.Saves;
        var active = library.Active;
        var bold = Kit.Bold(Kit.BodySize, this);
        var heading = Kit.Bold(Kit.BodySize * 1.15f, this);
        var lines = new List<string>();
        if (_message.Length > 0)
            lines.Add(_message);
        if (_owner.Running)
            lines.Add("Close the game to load a save to Triforce or select a file.");
        foreach (var line in lines)
        {
            Draw(g, line, bold, new Rectangle(pad, y, width - pad * 2, bold.Height), Kit.Gold);
            y += bold.Height + S(4);
        }
        if (lines.Count > 0)
            y += S(6);
        if (_owner.HasTriforce)
        {
            Draw(g, "Triforce's files", heading, new Rectangle(pad, y, width - pad * 2, heading.Height), Kit.Text);
            y += heading.Height + S(8);
            y = Files(g, pad, y, width - pad * 2) + S(Gap) + S(8);
        }
        Draw(g, "Your library", heading, new Rectangle(pad, y, width - pad * 2, heading.Height), Kit.Text);
        y += heading.Height + S(8);
        foreach (var save in saves.OrderByDescending(s => s.Id == active?.Id).ThenByDescending(s => _owner.FileOf(s) is not null).ThenByDescending(s => s.Saved ?? s.Created))
            y = Card(g, save, save.Id == active?.Id, _owner.FileOf(save), pad, y, width - pad * 2) + S(Gap);
        if (_owner.HasTriforce)
            y = NewGame(g, pad, y, width - pad * 2);
        return y + pad;
    }

    int Files(Graphics? g, int left, int top, int width)
    {
        var files = _owner.Files;
        var gap = S(Gap);
        var pad = S(10);
        var bold = Kit.Bold(Kit.BodySize, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        if (files.Count == 0)
        {
            Draw(g, "Reading Triforce's files…", body, new Rectangle(left, top, width, body.Height), Kit.Muted);
            return top + body.Height;
        }
        var columns = width >= S(600) ? files.Count : 1;
        var tile = (width - gap * (columns - 1)) / columns;
        var pictureWidth = tile - pad * 2;
        var pictureHeight = columns == 1 ? 0 : pictureWidth * 9 / 16;
        var row = Math.Max(bold.Height, S(ButtonHeight));
        var height = pad + (pictureHeight > 0 ? pictureHeight + S(8) : 0) + row + S(4) + body.Height + S(2) + small.Height + pad;
        for (var i = 0; i < files.Count; i++)
        {
            var view = files[i];
            var plays = _owner.Keeper.Plays(view.File);
            var box = new Rectangle(left + i % columns * (tile + gap), top + i / columns * (height + gap), tile, height);
            var y = box.Y + pad;
            if (g is not null)
            {
                using var edge = new Pen(plays ? Kit.Rim : Kit.Frame, plays ? S(2) : 1);
                g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
                if (pictureHeight > 0)
                {
                    var picture = new Rectangle(box.X + pad, y, pictureWidth, pictureHeight);
                    if (view.Glance?.Picture is { } bitmap)
                        g.DrawImage(bitmap, picture);
                    else
                        Tile(g, picture);
                }
            }
            if (pictureHeight > 0)
                y += pictureHeight + S(8);
            var right = box.Right - pad;
            if (plays)
            {
                var span = (int)Kit.MeasureText("Selected", bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4);
                Draw(g, "Selected", bold, new Rectangle(right - span, y + (row - bold.Height) / 2, span, bold.Height), Kit.Gold, TextFormatFlags.Right);
                right -= span + S(8);
            }
            else if (!view.Empty && !view.Unread)
            {
                var file = view.File;
                right = Button(g, "Select save", !_owner.Running, right, y + (row - S(ButtonHeight)) / 2, true, () => _owner.PlayNext(file)).X - S(8);
            }
            Draw(g, view.File.Name, bold, new Rectangle(box.X + pad, y + (row - bold.Height) / 2, Math.Max(0, right - box.X - pad), bold.Height), Kit.Text);
            y += row + S(4);
            Draw(g, _owner.Holds(view), body, new Rectangle(box.X + pad, y, box.Width - pad * 2, body.Height), view.Empty ? Kit.Muted : Kit.Text);
            y += body.Height + S(2);
            var when = view.Glance?.Saved is { } saved ? $"saved {When.Relative(saved)}" : view.Empty ? "" : view.Unread ? "" : "nothing saved yet";
            Draw(g, when, small, new Rectangle(box.X + pad, y, box.Width - pad * 2, small.Height), Kit.Faint);
        }
        var rows = (files.Count + columns - 1) / columns;
        return top + rows * height + (rows - 1) * gap;
    }

    int NewGame(Graphics? g, int left, int top, int width)
    {
        var port = _owner.Port;
        var pad = S(14);
        var title = Kit.Bold(Kit.BodySize * 1.25f, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var enabled = port.CanTake;
        var text = !port.CanTake
            ? $"Ocarina Notes does not write saves into {port.Name}, so it cannot start a new game there."
            : "A new adventure that keeps the options of the save Triforce plays. Load it to Triforce to play it.";
        var box = new Rectangle(left, top, width, pad * 2 + title.Height + S(4) + body.Height);
        if (g is null)
            return box.Bottom;
        var hovered = enabled && Hovered(box);
        using (var path = Kit.Rounded(box, S(6)))
        {
            if (hovered)
                using (var fill = new SolidBrush(Kit.Tab))
                    g.FillPath(fill, path);
            using var edge = new Pen(hovered ? Kit.Rim : Kit.Frame) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            g.DrawPath(edge, path);
        }
        var colour = !enabled ? Kit.Faint : hovered ? Kit.Gold : Kit.Text;
        var glyph = title.Height;
        KitGlyphs.Paint(g, KitGlyph.Plus, new RectangleF(box.X + pad, box.Y + pad, glyph, glyph), colour);
        Draw(g, "New game", title, new Rectangle(box.X + pad + glyph + S(8), box.Y + pad, width - pad * 2 - glyph - S(8), title.Height), colour);
        Draw(g, text, body, new Rectangle(box.X + pad, box.Y + pad + title.Height + S(4), width - pad * 2, body.Height), Kit.Muted);
        if (enabled)
            Act(g, box, _owner.NewGame);
        return box.Bottom;
    }

    void StartRename(LibrarySave save, string shown)
    {
        if (!_titles.TryGetValue(save.Id, out var at))
            return;
        _renaming = save;
        _renameFrom = save.Name ?? shown;
        _box.Text = _renameFrom;
        Place(at);
        _field.Visible = true;
        _field.BringToFront();
        _box.Focus();
        _box.SelectAll();
        Invalidate();
    }

    void Place(Rectangle title)
    {
        var height = _field.Height;
        var bounds = new Rectangle(title.X - S(5), title.Y + (title.Height - height) / 2 + AutoScrollPosition.Y, title.Width + S(10), height);
        if (_field.Bounds != bounds)
            _field.Bounds = bounds;
    }

    void RenameKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            EndRename(true);
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            EndRename(false);
        }
    }

    void EndRename(bool keep)
    {
        if (_renaming is not { } save)
            return;
        _renaming = null;
        _field.Visible = false;
        if (keep && _box.Text.Trim() != _renameFrom.Trim())
            Message = _owner.Rename(save, _box.Text) ?? "";
        else
            Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (_renaming is not null)
            EndRename(true);
        base.OnMouseDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _boxFont.Dispose();
        base.Dispose(disposing);
    }

    int Card(Graphics? g, LibrarySave save, bool playing, TriforceFile? file, int left, int top, int width)
    {
        var pad = S(12);
        var glance = _owner.Glance(save);
        var shown = save.Shown(_names);
        var title = Kit.Bold(Kit.BodySize * 1.25f, this);
        var body = Kit.Regular(Kit.BodySize, this);
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var picture = new Rectangle(left + pad, top + pad, S(PictureWidth), S(PictureWidth) * 9 / 16);
        var x = picture.Right + S(16);
        var textWidth = left + width - pad - x;
        var y = top + pad;
        var art = _studio.Current;
        var port = _owner.Port;

        var corner = TopRight(g, save, playing, file, port, left + width - pad, y, title.Height);
        var titleSpace = Math.Max(S(120), textWidth - corner - (corner > 0 ? S(16) : 0));
        var renaming = _renaming?.Id == save.Id;
        var nameWidth = Math.Min(titleSpace, (int)Kit.MeasureText(shown, title, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4));
        if (g is not null)
        {
            _titles[save.Id] = new Rectangle(x, y, titleSpace, title.Height);
            if (renaming)
                Place(_titles[save.Id]);
        }
        if (!renaming)
            Draw(g, shown, title, new Rectangle(x, y, nameWidth, title.Height), Kit.Text);
        y += title.Height + S(4);

        if (glance is null)
        {
            var note = save.Fresh ? "A new game: nothing is saved yet. It is kept the first time the game saves."
                : save.HasCopy ? "Reading the save…"
                : "No save read yet: it is kept the first time the game saves.";
            Draw(g, note, body, new Rectangle(x, y, textWidth, body.Height), Kit.Muted);
            y += body.Height + S(6);
        }
        else
        {
            var place = glance.Place is null ? "A place the game did not name" : _names.Location(glance.Place) ?? glance.Place;
            var when = glance.Saved is { } saved ? $"saved {When.Relative(saved)}" : "";
            Draw(g, $"{place}   {when}", body, new Rectangle(x, y, textWidth, body.Height), Kit.Muted);
            y += body.Height + S(8);
            y = HeartRow(g, art, glance, x, y, textWidth) + S(8);
            y = Counts(g, art, glance, playing, x, y, textWidth, bold) + S(10);
            if (glance.Progress is { } progress)
                y = Bars(g, progress, x, y, textWidth, small) + S(10);
        }

        var banked = WalletRow(g, art, _owner.Banked(save), picture.X, picture.Bottom + S(8), picture.Width, bold);
        y = Math.Max(y, banked + S(10));
        if (g is not null)
        {
            if (glance?.Picture is { } bitmap)
                g.DrawImage(bitmap, picture);
            else
                Tile(g, picture);
        }
        y = Buttons(g, save, playing, shown, left + pad, y, width - pad * 2) + S(4);

        if (_open.Contains(save.Id) && glance is not null)
            y = Slots(g, glance, left + pad, y + S(6), width - pad * 2, body, small) + S(4);

        var bottom = y + pad;
        if (g is not null)
        {
            using var edge = new Pen(playing ? Kit.Rim : Kit.Frame, playing ? S(2) : 1);
            g.DrawRectangle(edge, left, top, width - 1, bottom - top - 1);
        }
        return bottom;
    }

    int HeartRow(Graphics? g, StudioAssets? art, SaveGlance glance, int x, int y, int width)
    {
        if (glance.MaxLife is not { } max || max <= 0)
            return y;
        var size = S(HeartSize);
        var gap = S(2);
        var hearts = Math.Min(Hearts, (max + 3) / 4);
        var life = Math.Clamp(glance.Life ?? 0, 0, max);
        var perRow = Math.Max(1, Math.Min(10, (width + gap) / (size + gap)));
        var heart = art?.Stamp(StudioArt.HeartFamily, StudioArt.Heart)?.Bitmap;
        for (var i = 0; i < hearts; i++)
        {
            var box = new Rectangle(x + i % perRow * (size + gap), y + i / perRow * (size + gap), size, size);
            if (g is null)
                continue;
            var filled = Math.Clamp(life - i * 4, 0, 4) / 4f;
            if (heart is null)
            {
                using var brush = new SolidBrush(filled > 0 ? Color.FromArgb(0xE0, 0x30, 0x30) : Kit.Band);
                g.FillEllipse(brush, box);
                continue;
            }
            using (var dim = new System.Drawing.Imaging.ImageAttributes())
            {
                dim.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.25f });
                g.DrawImage(heart, box, 0, 0, heart.Width, heart.Height, GraphicsUnit.Pixel, dim);
            }
            if (filled > 0)
            {
                var clip = g.Clip;
                g.SetClip(new Rectangle(box.X, box.Y, (int)Math.Ceiling(box.Width * filled), box.Height));
                g.DrawImage(heart, box);
                g.Clip = clip;
            }
        }
        var rows = (hearts + perRow - 1) / perRow;
        return y + rows * (size + gap);
    }

    int Counts(Graphics? g, StudioAssets? art, SaveGlance glance, bool active, int x, int y, int width, Font bold)
    {
        var icon = S(IconSize);
        var cursor = x;
        void Item(Bitmap? picture, string text)
        {
            var need = (picture is null ? 0 : icon + S(4)) + (int)Kit.MeasureText(text, bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(2);
            if (cursor > x && cursor + need > x + width)
            {
                cursor = x;
                y += bold.Height + S(6);
            }
            if (g is not null && picture is not null)
                g.DrawImage(picture, new Rectangle(cursor, y + (bold.Height - icon) / 2, icon, icon));
            if (picture is not null)
                cursor += icon + S(4);
            var span = (int)Kit.MeasureText(text, bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(2);
            Draw(g, text, bold, new Rectangle(cursor, y, Math.Max(0, Math.Min(span, x + width - cursor)), bold.Height), Kit.Text);
            cursor += span + S(18);
        }
        if (glance.Rupees is { } rupees)
            Item(art?.Stamp(StudioArt.RupeeFamily, "Obj_Rupee_Green")?.Bitmap, rupees.ToString("N0", CultureInfo.CurrentCulture));
        if (glance.Tokens is { } tokens)
            Item(art?.Stamp(StudioArt.ItemFamily, "Item_Token_Gold")?.Bitmap, tokens.ToString(CultureInfo.CurrentCulture));
        if ((active ? _owner.Played() : (double?)glance.Seconds) is { } seconds)
            Item(null, $"{PlayClock.Text(TimeSpan.FromSeconds(seconds))} played");
        if (glance.Progress is { } progress)
            Item(null, $"{progress.Percent}% complete");
        return y + bold.Height;
    }

    int Bars(Graphics? g, ProgressReading progress, int x, int y, int width, Font small)
    {
        var columns = Math.Max(1, (progress.Categories.Count + BarRows - 1) / BarRows);
        var gap = S(16);
        var column = (width - gap * (columns - 1)) / columns;
        var rowHeight = small.Height + S(8);
        for (var i = 0; i < progress.Categories.Count; i++)
        {
            var category = progress.Categories[i];
            var cx = x + i / BarRows * (column + gap);
            var cy = y + i % BarRows * rowHeight;
            var count = $"{category.Done}/{category.Total}";
            var countWidth = (int)Kit.MeasureText("000/000", small, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
            Draw(g, category.Label, small, new Rectangle(cx, cy, column - countWidth - S(6), small.Height), Kit.Muted);
            Draw(g, count, small, new Rectangle(cx + column - countWidth, cy, countWidth, small.Height), Kit.Muted, TextFormatFlags.Right);
            Bar(g, new Rectangle(cx, cy + small.Height + S(1), column, S(4)), category.Total == 0 ? 0 : category.Done / (double)category.Total, category.Done == category.Total ? Kit.Gold : Kit.Leaf);
        }
        return y + Math.Min(BarRows, progress.Categories.Count) * rowHeight;
    }

    int WalletRow(Graphics? g, StudioAssets? art, long banked, int x, int y, int width, Font bold)
    {
        var icon = S(IconSize);
        var row = Math.Max(icon, bold.Height);
        if (g is not null)
        {
            var cursor = x;
            if (art?.Stamp(StudioArt.ItemFamily, WalletIcon)?.Bitmap is { } wallet)
            {
                g.DrawImage(wallet, new Rectangle(cursor, y + (row - icon) / 2, icon, icon));
                cursor += icon + S(4);
            }
            Draw(g, banked.ToString("N0", CultureInfo.CurrentCulture), bold, new Rectangle(cursor, y + (row - bold.Height) / 2, Math.Max(0, x + width - cursor), bold.Height), Kit.Text);
        }
        return y + row;
    }

    int TopRight(Graphics? g, LibrarySave save, bool playing, TriforceFile? file, ISavePort port, int right, int y, int height)
    {
        var ports = _owner.PortsOf(save);
        var places = ports.Prepend(file?.Name).OfType<string>().ToList();
        var taken = 0;
        if (save.HasCopy && port.CanTake && file is null && (!playing || ports.Count > 0))
        {
            var top = y + (height - S(ButtonHeight)) / 2;
            taken = Button(g, "Load to Triforce", !_owner.Running, right, top, true, () => _owner.Put(save)).Width;
        }
        if (!playing && places.Count == 0)
            return taken;
        var big = Kit.Bold(Kit.BodySize * 1.5f, this);
        var text = places.Count == 0 ? "Active" : $"In {string.Join(" and ", places)}";
        var span = Kit.MeasureText(text, big, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4);
        if (taken > 0)
            taken += S(12);
        Draw(g, text, big, new Rectangle(right - taken - span, y + (height - big.Height) / 2, span, big.Height), playing ? Kit.Gold : Kit.Rim, TextFormatFlags.Right);
        return taken + span;
    }

    Rectangle Button(Graphics? g, string text, bool enabled, int x, int top, bool fromRight, Action act)
    {
        var bold = Kit.Bold(Kit.BodySize, this);
        var span = Kit.MeasureText(text, bold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(28) + S(ButtonHeight) / 2;
        var box = new Rectangle(fromRight ? x - span : x, top, span, S(ButtonHeight));
        if (g is null)
            return box;
        var hovered = enabled && Hovered(box);
        KitButton.PaintPill(g, box, text, bold, enabled, false, hovered, false);
        if (enabled)
            Act(g, box, act);
        return box;
    }

    int Buttons(Graphics? g, LibrarySave save, bool playing, string shown, int x, int y, int width)
    {
        var height = S(ButtonHeight);
        var right = x + width;
        if (!playing)
            right = Button(g, "Remove from the library", true, x + width, y, true, () => _owner.Remove(save, shown)).X - S(16);
        var cursor = x;
        var top = y;
        void Left(string text, Action act)
        {
            var span = Button(null, text, true, 0, 0, false, act).Width;
            if (cursor + span > right && cursor > x)
            {
                cursor = x;
                top += height + S(8);
            }
            cursor = Button(g, text, true, cursor, top, false, act).Right + S(8);
        }
        var slots = save.HasCopy && !save.Fresh;
        if (slots)
            Left("Export to a folder", () => _owner.Export(save));
        Left("Rename", () => StartRename(save, shown));
        if (slots)
            Left(_open.Contains(save.Id) ? "Hide the slots" : _owner.Glance(save) is { Slots.Count: not 6 } shownSlots ? $"Show {(shownSlots.Slots.Count == 1 ? "the slot" : $"the {shownSlots.Slots.Count} slots")}" : "Show the six slots", () =>
            {
                if (!_open.Remove(save.Id))
                    _open.Add(save.Id);
                Refill();
            });
        return top + height;
    }

    int Slots(Graphics? g, SaveGlance glance, int x, int y, int width, Font body, Font small)
    {
        var tile = S(SlotWidth);
        var gap = S(12);
        var perRow = Math.Max(1, (width + gap) / (tile + gap));
        var pictureHeight = tile * 9 / 16;
        var height = pictureHeight + S(6) + small.Height * 3 + S(6);
        for (var i = 0; i < glance.Slots.Count; i++)
        {
            var slot = glance.Slots[i];
            var box = new Rectangle(x + i % perRow * (tile + gap), y + i / perRow * (height + gap), tile, height);
            var picture = new Rectangle(box.X, box.Y, tile, pictureHeight);
            if (g is not null)
            {
                if (slot.Picture is { } bitmap)
                    g.DrawImage(bitmap, picture);
                else
                    Tile(g, picture);
            }
            var ty = picture.Bottom + S(6);
            Draw(g, slot.Manual ? "Manual" : "Autosave", Kit.Bold(Kit.BodySize * 0.9f, this), new Rectangle(box.X, ty, tile, small.Height), slot.Manual ? Kit.Gold : Kit.Text);
            ty += small.Height;
            Draw(g, slot.Place is null ? "" : _names.Location(slot.Place) ?? slot.Place, small, new Rectangle(box.X, ty, tile, small.Height), Kit.Muted);
            ty += small.Height;
            Draw(g, (slot.Saved is { } at ? When.Relative(at) : ""), small, new Rectangle(box.X, ty, tile, small.Height), Kit.Faint);
        }
        var rows = (glance.Slots.Count + perRow - 1) / perRow;
        return y + rows * (height + gap);
    }
}
