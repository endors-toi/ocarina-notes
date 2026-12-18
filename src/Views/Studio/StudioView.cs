using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class StudioView : JournalPageView
{
    const int GrowMilliseconds = 200;
    const int DeployPause = 120;
    const int SaveDelay = 500;
    const int CanvasGutter = 12;

    readonly Uploads _uploads;
    readonly StudioArt _studio;
    readonly PhotoCache _cache;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly Logger _log;
    readonly StudioGallery _gallery;
    readonly StudioCanvas _canvas;
    readonly StudioPanel _panel;
    readonly Panel _top;
    readonly KitHeading _title;
    readonly KitInfo _info;
    readonly KitButton _back;
    readonly System.Windows.Forms.Timer _grow;
    readonly System.Windows.Forms.Timer _save;
    readonly Stopwatch _growWatch = new();
    IReadOnlyList<string> _medals = Array.Empty<string>();
    IReadOnlyList<RecordEntry> _photos = Array.Empty<RecordEntry>();
    RecordEntry? _editing;
    RecordEntry? _waiting;
    Rectangle _waitingFrom;
    StudioEdit? _edit;
    Bitmap? _shot;
    bool _dirty;
    bool _growing;

    public StudioView(Uploads uploads, StudioArt studio, PhotoCache cache, Config config, Action saveConfig, Logger log)
    {
        _uploads = uploads;
        _studio = studio;
        _cache = cache;
        _config = config;
        _saveConfig = saveConfig;
        _log = log;

        _gallery = new StudioGallery(cache) { Dock = DockStyle.Fill };
        _gallery.Opened += Open;
        _canvas = new StudioCanvas { Dock = DockStyle.Fill, Visible = false };
        _panel = new StudioPanel(_canvas);
        _panel.Changed += EditChanged;
        _panel.SaveRequested += Save;
        _panel.CopyRequested += Copy;
        _panel.ResetRequested += ResetEdit;
        _back = new KitButton { Text = "Back to gallery", Glyph = KitGlyph.Previous, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Kit.Body };
        _back.Click += (_, _) => EndEdit();
        _top = new Panel { Dock = DockStyle.Top, BackColor = Kit.Body, Visible = false };
        _top.Controls.Add(_back);
        _top.Layout += (_, _) => _back.Location = new Point(S(CanvasGutter), Math.Max(0, (_top.Height - _back.Height) / 2));
        _title = new KitHeading(1.15f) { Text = "Photos", AutoSize = false, Dock = DockStyle.Top, BackColor = Kit.Body };
        _info = new KitInfo("Photos are kept as the game sends them while Ocarina Notes runs.");
        FitTop();
        Controls.Add(_canvas);
        Controls.Add(_gallery);
        Controls.Add(_top);
        Controls.Add(_title);
        Controls.Add(_panel);
        Controls.Add(_info);
        _info.Beside(_title);

        _grow = new System.Windows.Forms.Timer { Interval = 15 };
        _grow.Tick += (_, _) => Grow();
        _save = new System.Windows.Forms.Timer { Interval = SaveDelay };
        _save.Tick += (_, _) => SaveEdit();
        Kit.Follow(this, () =>
        {
            FitTop();
            _canvas.Invalidate();
            _panel.Invalidate(true);
            _gallery.Relayout();
        });
    }

    void FitTop()
    {
        _top.Height = _back.Height + S(CanvasGutter);
        _title.Padding = new Padding(S(14), S(10), 0, _title.Padding.Bottom);
        _title.Height = _title.Font.Height + _title.Padding.Vertical;
    }

    public override void EntriesChanged(IReadOnlyList<RecordEntry> entries)
    {
        _medals = entries.Where(e => e.Kind == EntryKind.Milestone && e.Target.Length > 0).OrderByDescending(e => e.Time).Select(e => e.Target).Distinct(StringComparer.Ordinal).ToList();
        _photos = entries
            .Where(e => e.Upload is not null && e.Kind is EntryKind.Photo or EntryKind.Milestone or EntryKind.Screenshot or EntryKind.Quest)
            .OrderByDescending(e => e.Time)
            .ThenByDescending(e => e.Key, StringComparer.Ordinal)
            .ToList();
        _gallery.Show(_photos);
    }

    public void Select(string upload)
    {
        if (_photos.FirstOrDefault(e => e.Upload == upload) is not { } entry || _editing?.Upload == upload)
            return;
        EndEdit();
        Open(entry, new Rectangle(ClientSize.Width / 2, ClientSize.Height / 2, 1, 1));
    }

    public override void ArtChanged()
    {
        var art = _studio.Current;
        if (_editing is not null && !_growing)
            _panel.SetArt(art);
        _gallery.Invalidate();
        if (art is not null && _waiting is { } waiting)
        {
            _waiting = null;
            _gallery.Waiting = null;
            Open(waiting, _waitingFrom);
        }
    }

    public override void Leaving()
    {
        _info.Close();
        EndEdit();
    }

    void Open(RecordEntry entry, Rectangle from)
    {
        if (_editing is not null || entry.Upload is not { } id)
            return;
        if (_studio.Current is null)
        {
            _waiting = entry;
            _waitingFrom = from;
            _gallery.Waiting = entry.Key;
            return;
        }
        var file = _uploads.Find(id)?.File;
        var shot = file is null || !File.Exists(file) ? null : RecordPhoto.Decode(file);
        if (shot is null)
            return;
        _shot?.Dispose();
        _shot = shot;
        _editing = entry;
        _edit = StudioEdit.Load(id, shot.Size, _log) ?? StudioEdit.Default(id, shot.Size, PhotoExport.DefaultCaption(entry), entry.Kind == EntryKind.Milestone);
        _dirty = false;
        _growing = true;
        var gutter = S(CanvasGutter);
        var area = new Rectangle(gutter, _top.Height + gutter, Math.Max(1, ClientSize.Width - S(StudioPanel.LogicalWidth) - gutter * 2), Math.Max(1, ClientSize.Height - _top.Height - gutter * 2));
        var aspect = _edit.Crop.Width / (float)Math.Max(1, _edit.Crop.Height);
        var width = (float)area.Width;
        var height = width / aspect;
        if (height > area.Height)
        {
            height = area.Height;
            width = height * aspect;
        }
        var to = new Rectangle((int)Math.Round(area.X + (area.Width - width) / 2), (int)Math.Round(area.Y + (area.Height - height) / 2), (int)Math.Round(width), (int)Math.Round(height));
        _gallery.BeginGrow(entry, from, to);
        _growWatch.Restart();
        _grow.Start();
    }

    void Grow()
    {
        var elapsed = _growWatch.ElapsedMilliseconds;
        if (elapsed < GrowMilliseconds)
        {
            _gallery.GrowTo(1 - Math.Pow(1 - elapsed / (double)GrowMilliseconds, 3));
            return;
        }
        _gallery.GrowTo(1);
        if (elapsed < GrowMilliseconds + DeployPause)
            return;
        _grow.Stop();
        _growing = false;
        if (_editing is not { } entry || _edit is null || _shot is null)
        {
            _gallery.EndGrow();
            return;
        }
        var art = _studio.Current;
        _canvas.Begin(_shot, _edit, art, RecordPhoto.DateLine(entry));
        _panel.Begin(_edit, entry, art, _medals);
        _top.Visible = true;
        _info.Close();
        _title.Visible = false;
        _info.Visible = false;
        _canvas.Visible = true;
        _panel.Visible = true;
        _gallery.Visible = false;
        _gallery.EndGrow();
        _canvas.Focus();
    }

    void EndEdit()
    {
        if (_editing is not { } entry)
            return;
        _grow.Stop();
        var grew = !_growing;
        _growing = false;
        SaveEdit();
        _save.Stop();
        if (grew)
        {
            _panel.Visible = false;
            _panel.End();
            _canvas.Visible = false;
            _canvas.End();
        }
        _top.Visible = false;
        _title.Visible = true;
        _info.Visible = true;
        _gallery.EndGrow();
        _gallery.Visible = true;
        _editing = null;
        _edit = null;
        _dirty = false;
        _shot?.Dispose();
        _shot = null;
        if (entry.Upload is { } id)
            _cache.Forget(id);
        _gallery.Invalidate();
        if (Visible)
            _gallery.Focus();
    }

    void EditChanged()
    {
        _dirty = true;
        _save.Stop();
        _save.Start();
    }

    void SaveEdit()
    {
        _save.Stop();
        if (!_dirty || _edit is null || _shot is null)
            return;
        try
        {
            _edit.Keep(_shot.Size);
            _dirty = false;
            _panel.Say("Saved");
        }
        catch (Exception e)
        {
            _log.Write($"Studio: could not keep the edits of {_edit.Upload}: {e.Message}");
            _panel.Say("Couldn't keep this photo's edits.");
        }
    }

    void ResetEdit()
    {
        if (_editing is not { } entry || _edit is null || _shot is null)
            return;
        if (!KitDialog.Show(FindForm(), "Reset this photo?", "Its crop, frame, stamps and caption are removed. The screenshot itself is untouched.", "Reset"))
            return;
        var fresh = StudioEdit.Default(_edit.Upload, _shot.Size, PhotoExport.DefaultCaption(entry), entry.Kind == EntryKind.Milestone);
        _edit.Crop = fresh.Crop;
        _edit.Frame = fresh.Frame;
        _edit.Colour = fresh.Colour;
        _edit.CustomColour = fresh.CustomColour;
        _edit.Upscale = fresh.Upscale;
        _edit.Caption = fresh.Caption;
        _edit.Font = fresh.Font;
        _edit.Date = fresh.Date;
        _edit.Stamps.Clear();
        _save.Stop();
        try
        {
            StudioEdit.Forget(_edit.Upload);
            _dirty = false;
        }
        catch (Exception e)
        {
            _dirty = true;
            _log.Write($"Studio: could not remove the edits of {_edit.Upload}: {e.Message}");
            _panel.Say("Couldn't keep this photo's edits.");
        }
        _canvas.Begin(_shot, _edit, _studio.Current, RecordPhoto.DateLine(entry));
        _panel.Sync();
    }

    void Save()
    {
        if (_editing is not { } entry || _edit is null || _shot is null)
            return;
        if (PhotoExport.Save(FindForm(), _shot, entry, _edit, _studio.Current, _config, _saveConfig, _log) is { } said)
            _panel.Say(said);
    }

    void Copy()
    {
        if (_editing is not { } entry || _edit is null || _shot is null)
            return;
        _panel.Say(PhotoExport.Copy(_shot, entry, _edit, _studio.Current, _log));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_editing is not null && !_growing)
        {
            if (keyData == Keys.Escape)
            {
                EndEdit();
                return true;
            }
            if (keyData == Keys.Delete && _panel.Tool != StudioTool.Crop && FindForm()?.ActiveControl is not TextBoxBase && _canvas.Selected is not null)
            {
                _canvas.RemoveSelected();
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            EndEdit();
            _grow.Dispose();
            _save.Dispose();
            _shot?.Dispose();
        }
        base.Dispose(disposing);
    }
}
