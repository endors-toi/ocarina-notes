using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class TimelineRow : Control
{
    const int Gutter = 100;
    const int Gap = 8;
    const int RowGap = 14;
    const int Pad = 14;
    const int MaxImage = 640;
    const int Medal = 36;
    const int Corner = 6;

    readonly PhotoCache _cache;
    readonly Func<string, Bitmap?> _medal;
    readonly KitButton _save;
    readonly KitButton _edit;
    readonly KitButton _copy;
    readonly System.Windows.Forms.Timer _fade;
    RecordEntry? _entry;
    string _said = "";
    bool _ringed;

    public event Action<TimelineRow, RecordEntry>? SaveRequested;
    public event Action<TimelineRow, RecordEntry>? EditRequested;
    public event Action<TimelineRow, RecordEntry>? CopyRequested;

    public TimelineRow(PhotoCache cache, Func<string, Bitmap?> medal)
    {
        _cache = cache;
        _medal = medal;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _save = new KitButton { Text = "Export", Glyph = KitGlyph.Save, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Kit.Raised, Visible = false };
        _save.Click += (_, _) =>
        {
            if (_entry is { } entry)
                SaveRequested?.Invoke(this, entry);
        };
        _edit = new KitButton { Text = "Edit", Glyph = KitGlyph.Pencil, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Kit.Raised, Visible = false };
        _edit.Click += (_, _) =>
        {
            if (_entry is { } entry)
                EditRequested?.Invoke(this, entry);
        };
        _copy = new KitButton { Text = "Copy", Glyph = KitGlyph.Copy, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Kit.Raised, Visible = false };
        _copy.Click += (_, _) =>
        {
            if (_entry is { } entry)
                CopyRequested?.Invoke(this, entry);
        };
        Controls.Add(_save);
        Controls.Add(_edit);
        Controls.Add(_copy);
        _fade = new System.Windows.Forms.Timer { Interval = 4000 };
        _fade.Tick += (_, _) =>
        {
            _fade.Stop();
            _said = "";
            Invalidate();
        };
        Kit.Follow(this, Invalidate);
    }

    int S(int value) => LogicalToDeviceUnits(value);

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Phase { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Ringed
    {
        get => _ringed;
        set
        {
            if (_ringed == value)
                return;
            _ringed = value;
            Invalidate();
        }
    }

    bool HasImage => _entry?.Upload is not null;

    Font TextFont => Kit.Bold(Kit.BodySize * 1.05f, this);
    Font TimeFont => Kit.Regular(9f, this);

    public void Show(RecordEntry entry, bool artReady)
    {
        _entry = entry;
        _save.Visible = HasImage;
        _edit.Visible = HasImage;
        _copy.Visible = HasImage;
        ArtReady(artReady);
        Invalidate();
    }

    public void ArtReady(bool ready)
    {
        _save.Enabled = ready;
        _edit.Enabled = ready;
        _copy.Enabled = ready;
    }

    public void Say(string text)
    {
        _fade.Stop();
        _said = text;
        _fade.Start();
        Invalidate();
    }

    int HeaderHeight => Math.Max(TextFont.Height, _entry?.Kind == EntryKind.Milestone ? S(Medal) : 0);

    (Rectangle Card, int Inner) CardAt(int width)
    {
        var x = S(Gutter) + S(Gap);
        var room = Math.Max(S(120), width - x - S(Gap));
        var inner = Math.Min(room - S(Pad) * 2, S(MaxImage));
        return (new Rectangle(x, 0, inner + S(Pad) * 2, 0), Math.Max(S(60), inner));
    }

    public int Measure(int width)
    {
        if (_entry is null)
            return 0;
        var (_, inner) = CardAt(width);
        var height = S(Pad) + HeaderHeight + S(Pad);
        if (HasImage)
            height += S(10) + inner * 9 / 16 + S(8) + _save.Height;
        return height + S(RowGap);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (!HasImage)
            return;
        var (card, _) = CardAt(Width);
        var bottom = Height - S(RowGap) - S(Pad);
        _copy.Location = new Point(card.Right - S(Pad) - _copy.Width, bottom - _copy.Height);
        _save.Location = new Point(_copy.Left - _save.Width - S(6), _copy.Top);
        _edit.Location = new Point(_save.Left - _edit.Width - S(6), _copy.Top);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_entry is not { } entry)
            return;
        var g = e.Graphics;
        g.Clear(Kit.Body);
        var (card, inner) = CardAt(Width);
        card.Height = Height - S(RowGap);
        var header = new Rectangle(card.X + S(Pad), card.Y + S(Pad), inner, HeaderHeight);
        var headerCell = new Rectangle(0, 0, S(Gutter), header.Bottom + S(Pad));
        KitTimeline.PaintCell(g, headerCell, Phase, entry.Kind, When.Time(entry.Time), false, TimeFont, this);
        if (Height > headerCell.Height)
            KitTimeline.PaintBraidCell(g, new Rectangle(0, headerCell.Bottom, S(Gutter), Height - headerCell.Height), Phase + headerCell.Height, this);

        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1.5f, card.Height - 1.5f), S(Corner)))
        {
            using (var fill = new SolidBrush(Kit.Raised))
                g.FillPath(fill, path);
            using var edge = new Pen(_ringed ? Kit.Rim : Kit.Band, _ringed ? S(2) : 1);
            g.DrawPath(edge, path);
        }
        g.SmoothingMode = smoothing;

        var textX = header.X;
        if (entry.Kind == EntryKind.Milestone && entry.Target.Length > 0 && _medal(entry.Target) is { } medal)
        {
            var w = (int)Math.Round(medal.Width * S(Medal) / (float)medal.Height);
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(medal, new Rectangle(header.X, header.Y, w, S(Medal)));
            g.Restore(state);
            textX += w + S(10);
        }
        var colour = entry.Kind is EntryKind.Photo or EntryKind.Milestone or EntryKind.Quest ? Kit.Gold : Kit.Text;
        Kit.DrawText(g, entry.Text, TextFont, new Rectangle(textX, header.Y, Math.Max(0, header.Right - textX), header.Height), colour,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
        if (!HasImage)
            return;
        var image = new Rectangle(header.X, header.Bottom + S(10), inner, inner * 9 / 16);
        var shown = Parent is not { } feed || feed.ClientRectangle.IntersectsWith(new Rectangle(Left + image.X, Top + image.Y, image.Width, image.Height));
        var photo = PhotoState.Loading;
        var shot = shown ? _cache.Get(entry, image.Width, out photo) : null;
        if (shot is not null)
        {
            var scale = Math.Max(image.Width / (float)shot.Width, image.Height / (float)shot.Height);
            var w = image.Width / scale;
            var h = image.Height / scale;
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(shot, image, new RectangleF((shot.Width - w) / 2, (shot.Height - h) / 2, w, h), GraphicsUnit.Pixel);
            g.Restore(state);
        }
        else
        {
            using (var fill = new SolidBrush(Kit.Body))
                g.FillRectangle(fill, image);
            if (photo == PhotoState.Missing)
                Kit.DrawText(g, "screenshot unavailable", Kit.Regular(Kit.BodySize, this), image, Kit.Faint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        if (_said.Length > 0)
        {
            var font = Kit.Regular(Kit.BodySize, this);
            var right = _save.Left - S(8);
            Kit.DrawText(g, _said, font, new Rectangle(header.X, _save.Top, Math.Max(0, right - header.X), _save.Height), Kit.Faint,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _fade.Dispose();
        base.Dispose(disposing);
    }
}
