using System.Drawing.Text;

namespace OcarinaNotes;

public sealed class StudioPanel : Panel
{
    public const int LogicalWidth = 330;
    const int LogicalPadding = 10;
    const int LogicalChoiceRow = 36;
    const int LogicalSwatch = 36;
    const int LogicalSwatchCell = 42;
    const int Hues = 36;
    const int LogicalFontChoice = 48;
    const int LogicalFontPreview = 40;
    const int LogicalMessage = 36;
    const string SuggestedTitle = "Suggested";
    const string MedalsTitle = "Unlocked Medals";
    const string Unreadable = "Couldn't be read from the game's install.";
    const string Unavailable = " (unavailable)";
    const string FontSample = "Aa";
    static readonly StudioTool[] Tools = { StudioTool.Stamps, StudioTool.Decorate, StudioTool.Crop };
    static readonly string[] BossPhotos = { "appear_boss", "defeat_enemy" };
    const string ItemPhoto = "get_item";
    const string ObjPrefix = "Obj_";
    const string ItemPrefix = "Item_";

    readonly StudioCanvas _canvas;
    readonly TableLayoutPanel _layout;
    readonly KitHeading _heading;
    readonly Dictionary<StudioTool, Control> _panes = new();
    readonly Dictionary<StudioTool, StudioChoice> _toolButtons = new();
    readonly Dictionary<string, StudioChoice> _frames = new(StringComparer.Ordinal);
    readonly Dictionary<string, StudioChoice> _colours = new(StringComparer.Ordinal);
    readonly Dictionary<int, StudioChoice> _upscales = new();
    readonly StudioChoice _picker;
    readonly StudioChoice _eyedropper;
    readonly StudioChoice _adjust;
    readonly StudioChoice _preview;
    readonly KitLabel _outputSize;
    readonly TableLayoutPanel _captionRow;
    readonly KitGrowField _captionField;
    readonly KitLabel _captionSubHeading;
    readonly TableLayoutPanel _captionSubRow;
    readonly KitGrowField _captionSubField;
    readonly Dictionary<string, StudioChoice> _fonts = new(StringComparer.Ordinal);
    readonly StudioTiles _tiles;
    readonly KitCheckBox _showCaption;
    readonly TextBox _captionText;
    readonly TextBox _captionSubText;
    readonly KitCheckBox _showDate;
    readonly KitLabel _message;
    readonly System.Windows.Forms.Timer _fade;
    StudioEdit? _edit;
    RecordEntry? _entry;
    StudioAssets? _art;
    IReadOnlyList<string> _medals = Array.Empty<string>();
    bool _syncing;

    public event Action? Changed;
    public event Action? SaveRequested;
    public event Action? CopyRequested;
    public event Action? ResetRequested;

    public StudioPanel(StudioCanvas canvas)
    {
        _canvas = canvas;
        Dock = DockStyle.Right;
        Width = LogicalToDeviceUnits(LogicalWidth);
        BackColor = Kit.Raised;
        Visible = false;

        var toolRow = new TableLayoutPanel { ColumnCount = Tools.Length, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty };
        toolRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var tool in Tools)
        {
            toolRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / Tools.Length));
            var button = new StudioChoice { Text = tool.ToString(), Centered = true, Dock = DockStyle.Fill, Margin = new Padding(1) };
            button.Click += (_, _) => ShowTool(Tool == tool ? StudioTool.None : tool);
            _toolButtons[tool] = button;
            toolRow.Controls.Add(button);
        }

        _heading = new KitHeading(1.15f) { AutoSize = true, Margin = new Padding(2, 8, 0, 6), Visible = false };

        var crop = new StudioStack();
        var modes = Row(2, LogicalChoiceRow);
        _adjust = new StudioChoice { Text = "Adjust", Centered = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
        _adjust.Click += (_, _) => CropMode(false);
        _preview = new StudioChoice { Text = "Preview", Centered = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
        _preview.Click += (_, _) => CropMode(true);
        modes.Controls.Add(_adjust);
        modes.Controls.Add(_preview);
        crop.Controls.Add(modes);
        var full = new KitButton { Text = "Full picture", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        full.Click += (_, _) => _canvas.FullPicture();
        crop.Controls.Add(full);
        crop.Controls.Add(new KitLabel { Text = "Upscale", AutoSize = false, ForeColor = Kit.Faint, Margin = new Padding(0, 14, 0, 4) });
        var upscales = Row(StudioEdit.Upscales.Length, LogicalChoiceRow);
        foreach (var factor in StudioEdit.Upscales)
        {
            var n = factor;
            var choice = new StudioChoice { Text = n == 1 ? "None" : $"{n}×", Centered = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
            choice.Click += (_, _) => Edit(e => e.Upscale = n, true);
            _upscales[n] = choice;
            upscales.Controls.Add(choice);
        }
        crop.Controls.Add(upscales);
        _outputSize = new KitLabel { AutoSize = false, ForeColor = Kit.Faint, Margin = new Padding(0, 6, 0, 0) };
        crop.Controls.Add(_outputSize);
        _panes[StudioTool.Crop] = crop;

        var frame = new StudioStack();
        var frames = Row(3, LogicalChoiceRow);
        foreach (var (name, label) in new[] { (StudioEdit.NoFrame, "None"), (StudioArt.TitleCard, "Plain"), (StudioArt.TitleCardBraided, "Braided") })
        {
            var choice = new StudioChoice { Text = label, Centered = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
            var frameName = name;
            choice.Click += (_, _) => Edit(e => e.Frame = frameName, true);
            _frames[name] = choice;
            frames.Controls.Add(choice);
        }
        frame.Controls.Add(frames);
        var swatches = new TableLayoutPanel { ColumnCount = StudioEdit.Colours.Length + 4, RowCount = 1, Height = LogicalToDeviceUnits(LogicalSwatch), Margin = new Padding(0, 10, 0, 0), Padding = Padding.Empty };
        swatches.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        swatches.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var i = 0; i <= StudioEdit.Colours.Length + 1; i++)
            swatches.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LogicalToDeviceUnits(LogicalSwatchCell)));
        swatches.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        swatches.Controls.Add(new KitLabel { Text = "Color:", AutoSize = true, ForeColor = Kit.Faint, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) });
        foreach (var colour in StudioEdit.Colours)
        {
            var name = colour;
            var tint = new StudioEdit { Colour = name }.Tint;
            var choice = new StudioChoice { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
            choice.Preview = (g, r) => PaintSwatch(g, r, tint);
            choice.Click += (_, _) => Edit(e => e.Colour = name, true);
            _colours[name] = choice;
            swatches.Controls.Add(choice);
        }
        _picker = new StudioChoice { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
        _picker.Preview = PaintPicker;
        _picker.Click += (_, _) => PickColour();
        swatches.Controls.Add(_picker);
        _eyedropper = new StudioChoice { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0), AccessibleName = "Pick a colour from the photo" };
        _eyedropper.Preview = PaintEyedropper;
        _eyedropper.Click += (_, _) => TogglePickingColour();
        swatches.Controls.Add(_eyedropper);
        frame.Controls.Add(swatches);

        var stamps = new StudioStack();
        _tiles = new StudioTiles { Margin = Padding.Empty };
        _tiles.Picked += stamp => _canvas.Place(stamp);
        stamps.Controls.Add(_tiles);
        stamps.Filler = _tiles;
        _panes[StudioTool.Stamps] = stamps;

        var caption = frame;
        caption.Controls.Add(new KitHeading(1.15f) { Text = "Caption", AutoSize = true, Margin = new Padding(2, 18, 0, 6) });
        _captionRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 8), Padding = Padding.Empty };
        _captionRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _captionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _captionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _showCaption = new KitCheckBox { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(0, 0, 2, 0) };
        _showCaption.CheckedChanged += (_, _) => Edit(e => e.Caption.Shown = _showCaption.Checked);
        _captionRow.Controls.Add(_showCaption, 0, 0);
        _captionText = new TextBox { Margin = Padding.Empty };
        _captionText.TextChanged += (_, _) => Edit(e => e.Caption.Text = _captionText.Text);
        _captionField = new KitGrowField(_captionText) { Dock = DockStyle.Fill };
        _captionField.Grown += () =>
        {
            FitCaption();
            caption.PerformLayout();
        };
        _captionRow.Controls.Add(_captionField, 1, 0);
        caption.Controls.Add(_captionRow);
        _captionSubHeading = new KitLabel { Text = "Subtitle", AutoSize = false, ForeColor = Kit.Faint, Margin = new Padding(0, 0, 0, 4), Visible = false };
        caption.Controls.Add(_captionSubHeading);
        _captionSubRow = new TableLayoutPanel { ColumnCount = 1, RowCount = 1, Margin = new Padding(0, 0, 0, 8), Padding = Padding.Empty, Visible = false };
        _captionSubRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _captionSubText = new TextBox { Margin = Padding.Empty };
        _captionSubText.TextChanged += (_, _) => Edit(e => e.Caption.Sub = _captionSubText.Text);
        _captionSubField = new KitGrowField(_captionSubText) { Dock = DockStyle.Fill };
        _captionSubField.Grown += () =>
        {
            FitCaption();
            caption.PerformLayout();
        };
        _captionSubRow.Controls.Add(_captionSubField, 0, 0);
        caption.Controls.Add(_captionSubRow);
        _showDate = new KitCheckBox { Text = "Show date", AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
        _showDate.CheckedChanged += (_, _) => Edit(e => e.Date = _showDate.Checked);
        caption.Controls.Add(_showDate);
        caption.Controls.Add(new KitLabel { Text = "Lettering", AutoSize = false, ForeColor = Kit.Faint, Margin = new Padding(0, 8, 0, 4) });
        var fonts = Row(StudioEdit.Fonts.Length, LogicalFontChoice);
        foreach (var (name, label) in new[] { (StudioEdit.AppFont, "Plain"), (StudioEdit.GlyphFont, "Zelda Glyphs") })
        {
            var fontName = name;
            var choice = new StudioChoice { Text = label, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0), PreviewWidth = LogicalFontPreview, Tag = label };
            choice.Preview = (g, r) => PaintFontPreview(g, r, fontName);
            choice.Click += (_, _) => Edit(e => e.Font = fontName, true);
            _fonts[name] = choice;
            fonts.Controls.Add(choice);
        }
        caption.Controls.Add(fonts);
        _panes[StudioTool.Decorate] = frame;

        var host = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        foreach (var pane in _panes.Values)
        {
            pane.Dock = DockStyle.Fill;
            pane.Visible = false;
            host.Controls.Add(pane);
        }

        _message = new KitLabel { AutoSize = false, Dock = DockStyle.Fill, ForeColor = Kit.Faint, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, 6, 0, 4) };
        var foot = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty };
        foot.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var i = 0; i < 3; i++)
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        foot.Controls.Add(FootButton(KitGlyph.Save, "Export", () => SaveRequested?.Invoke()), 0, 0);
        foot.Controls.Add(FootButton(KitGlyph.Copy, "Copy", () => CopyRequested?.Invoke()), 1, 0);
        foot.Controls.Add(FootButton(KitGlyph.Reset, "Reset", () => ResetRequested?.Invoke()), 2, 0);

        var padding = LogicalToDeviceUnits(LogicalPadding);
        _layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill, Padding = new Padding(padding), BackColor = Kit.Raised };
        _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        _layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        _layout.Controls.Add(toolRow, 0, 0);
        _layout.Controls.Add(_heading, 0, 1);
        _layout.Controls.Add(host, 0, 2);
        _layout.Controls.Add(_message, 0, 3);
        _layout.Controls.Add(foot, 0, 4);
        Controls.Add(_layout);
        Measure();

        _fade = new System.Windows.Forms.Timer { Interval = 4000 };
        _fade.Tick += (_, _) =>
        {
            _fade.Stop();
            _message.Text = "";
        };
        _canvas.Changed += () =>
        {
            ShowSize();
            Changed?.Invoke();
        };
        _canvas.PickingColourChanged += () => _eyedropper.Chosen = _canvas.PickingColour;
        _canvas.ColourPicked += colour => Edit(e =>
        {
            e.Colour = StudioEdit.Custom;
            e.CustomColour = StudioEdit.Hex(colour);
        }, true);
        Kit.Follow(this, () =>
        {
            _captionText.Font = Kit.SystemBody;
            _captionSubText.Font = Kit.SystemBody;
            Measure();
            foreach (var pane in _panes.Values)
                pane.PerformLayout();
            Invalidate(true);
        });
        ShowTool(StudioTool.None);
    }

    void Measure()
    {
        using var probe = new KitButton { Text = "Ag" };
        var button = probe.GetPreferredSize(Size.Empty).Height;
        _layout.RowStyles[0].Height = button + LogicalToDeviceUnits(4);
        _layout.RowStyles[3].Height = LogicalToDeviceUnits(LogicalMessage);
        _layout.RowStyles[4].Height = button + LogicalToDeviceUnits(8);
        FitCaption();
    }

    void FitCaption()
    {
        _captionRow.Height = Math.Max(_captionField.WantedHeight, _showCaption.GetPreferredSize(Size.Empty).Height);
        _captionSubRow.Height = _captionSubField.WantedHeight;
    }

    TableLayoutPanel Row(int columns, int logicalHeight)
    {
        var row = new TableLayoutPanel { ColumnCount = columns, RowCount = 1, Height = LogicalToDeviceUnits(logicalHeight), Margin = Padding.Empty, Padding = Padding.Empty };
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var i = 0; i < columns; i++)
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        return row;
    }

    static KitButton FootButton(KitGlyph glyph, string label, Action click)
    {
        var button = new KitButton { Text = label, Glyph = glyph, BackColor = Kit.Raised, Dock = DockStyle.Fill, Margin = new Padding(2), Padding = new Padding(4, 3, 4, 3) };
        button.Click += (_, _) => click();
        return button;
    }

    public StudioTool Tool { get; private set; }

    public void Begin(StudioEdit edit, RecordEntry entry, StudioAssets? art, IReadOnlyList<string> medals)
    {
        _edit = edit;
        _entry = entry;
        _medals = medals;
        _message.Text = "";
        _art = null;
        SetArt(art);
        Sync();
        ShowTool(StudioTool.Stamps);
    }

    public void End()
    {
        _edit = null;
        _entry = null;
        _fade.Stop();
        _message.Text = "";
        _tiles.Forget();
        ShowTool(StudioTool.None);
    }

    public void SetArt(StudioAssets? art)
    {
        if (!ReferenceEquals(art, _art))
            _tiles.Forget();
        _art = art;
        foreach (var (name, choice) in _frames)
            if (name != StudioEdit.NoFrame)
                choice.Enabled = art?.Frame(name) is not null;
        var glyph = _fonts[StudioEdit.GlyphFont];
        glyph.Enabled = art?.GlyphDeco is not null;
        glyph.Text = (string)glyph.Tag! + (glyph.Enabled ? "" : Unavailable);
        FillSections();
        _canvas.SetArt(art);
        Invalidate(true);
    }

    public void Say(string text)
    {
        _fade.Stop();
        _message.Text = text;
        _fade.Start();
    }

    public void Sync()
    {
        if (_edit is null)
            return;
        _syncing = true;
        try
        {
            foreach (var (name, choice) in _frames)
                choice.Chosen = _edit.Frame == name;
            foreach (var (name, choice) in _colours)
                choice.Chosen = _edit.Colour == name;
            _picker.Chosen = _edit.Colour == StudioEdit.Custom;
            foreach (var (factor, choice) in _upscales)
                choice.Chosen = _edit.Upscale == factor;
            ShowSize();
            foreach (var (name, choice) in _fonts)
                choice.Chosen = _edit.Font == name;
            _showCaption.Checked = _edit.Caption.Shown;
            if (_captionText.Text != _edit.Caption.Text)
                _captionText.Text = _edit.Caption.Text;
            var npc = _edit.Caption.Kind == StudioCaption.NpcKind;
            _captionSubHeading.Visible = npc;
            _captionSubRow.Visible = npc;
            if (_captionSubText.Text != _edit.Caption.Sub)
                _captionSubText.Text = _edit.Caption.Sub;
            _showDate.Checked = _edit.Date;
        }
        finally
        {
            _syncing = false;
        }
        FitCaption();
        Invalidate(true);
    }

    void Edit(Action<StudioEdit> change, bool sync = false)
    {
        if (_syncing || _edit is null)
            return;
        change(_edit);
        _canvas.Invalidate();
        Changed?.Invoke();
        if (sync)
            Sync();
    }

    void ShowTool(StudioTool tool)
    {
        Tool = tool;
        _heading.Visible = tool != StudioTool.None;
        _heading.Text = tool == StudioTool.Decorate ? "Frame" : tool.ToString();
        foreach (var (key, pane) in _panes)
            pane.Visible = key == tool;
        foreach (var (key, button) in _toolButtons)
            button.Chosen = key == tool;
        _canvas.Tool = tool;
        ShowCropMode();
    }

    void CropMode(bool preview)
    {
        _canvas.CropPreview = preview;
        ShowCropMode();
    }

    void ShowCropMode()
    {
        _adjust.Chosen = !_canvas.CropPreview;
        _preview.Chosen = _canvas.CropPreview;
    }

    void ShowSize()
    {
        if (_edit is null)
            return;
        var size = _edit.Output;
        _outputSize.Text = $"{size.Width} × {size.Height}";
    }

    void TogglePickingColour()
    {
        if (_canvas.PickingColour)
            _canvas.CancelPickingColour();
        else
            _canvas.BeginPickingColour();
    }

    void PickColour()
    {
        if (_edit is null)
            return;
        _canvas.CancelPickingColour();
        using var dialog = new ColorDialog { Color = _edit.Tint, FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var hex = StudioEdit.Hex(dialog.Color);
        Edit(e =>
        {
            e.Colour = StudioEdit.Custom;
            e.CustomColour = hex;
        }, true);
    }

    void FillSections()
    {
        var sections = new List<StudioSection>();
        var suggested = Suggestions();
        if (suggested.Count > 0)
            sections.Add(new StudioSection(SuggestedTitle, suggested, ""));
        var families = _art?.Families ?? StudioArt.FamilyNames.Select(n => new StudioFamily(n, Array.Empty<StudioStamp>())).ToList();
        foreach (var family in families)
            sections.Add(new StudioSection(family.Name, family.Stamps, family.Stamps.Count == 0 ? Unreadable : ""));
        if (_art is not null)
        {
            var medals = _medals.Select(_art.Medal).OfType<StudioStamp>().ToList();
            if (medals.Count > 0)
                sections.Add(new StudioSection(MedalsTitle, medals, ""));
        }
        _tiles.Fill(sections);
    }

    List<StudioStamp> Suggestions()
    {
        var found = new List<StudioStamp>();
        if (_entry is null || _art is null)
            return found;
        var type = _entry.Type;
        var target = _entry.Target;
        if (Array.IndexOf(BossPhotos, type) >= 0 && target.StartsWith(StudioArt.BossPrefix, StringComparison.Ordinal)
            && _art.Bosses.TryGetValue(target, out var boss))
            found.Add(boss);
        if (type == ItemPhoto && target.Length > 0)
        {
            var swapped = target.StartsWith(ObjPrefix, StringComparison.Ordinal) ? ItemPrefix + target[ObjPrefix.Length..]
                : target.StartsWith(ItemPrefix, StringComparison.Ordinal) ? ObjPrefix + target[ItemPrefix.Length..]
                : null;
            if ((_art.Stamp(StudioArt.ItemFamily, target) ?? (swapped is null ? null : _art.Stamp(StudioArt.ItemFamily, swapped))) is { } item)
                found.Add(item);
        }
        if (type == TodaysRecord.MilestoneType && _art.Medal(target) is { } medal)
            found.Add(medal);
        return found;
    }

    void PaintFontPreview(Graphics g, Rectangle r, string font)
    {
        var family = StudioRender.CaptionFamily(font, _art);
        using var face = family is not null ? new Font(family, r.Height * 0.62f, FontStyle.Regular, GraphicsUnit.Pixel) : new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, r.Height * 0.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        using var brush = new SolidBrush(Kit.Text);
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString(FontSample, face, brush, r, format);
        g.TextRenderingHint = hint;
    }

    static RectangleF Circle(Rectangle r)
    {
        var size = Math.Min(r.Width, r.Height);
        return new RectangleF(r.X + (r.Width - size) / 2f + 0.5f, r.Y + (r.Height - size) / 2f + 0.5f, size - 1, size - 1);
    }

    static void PaintSwatch(Graphics g, Rectangle r, Color tint)
    {
        var circle = Circle(r);
        using (var fill = new SolidBrush(tint))
            g.FillEllipse(fill, circle);
        using var edge = new Pen(Kit.Frame, 1f);
        g.DrawEllipse(edge, circle);
    }

    void PaintPicker(Graphics g, Rectangle r)
    {
        var circle = Circle(r);
        var step = 360f / Hues;
        for (var i = 0; i < Hues; i++)
        {
            using var slice = new SolidBrush(Hue(i * step));
            g.FillPie(slice, circle.X, circle.Y, circle.Width, circle.Height, i * step - 90f - 0.5f, step + 1f);
        }
        if (_edit is { Colour: StudioEdit.Custom } edit)
        {
            var inner = RectangleF.Inflate(circle, -circle.Width * 0.24f, -circle.Height * 0.24f);
            using var fill = new SolidBrush(edit.Tint);
            g.FillEllipse(fill, inner);
            using var ring = new Pen(Kit.Raised, 1.5f);
            g.DrawEllipse(ring, inner);
        }
        using var edge = new Pen(Kit.Frame, 1f);
        g.DrawEllipse(edge, circle);
    }

    void PaintEyedropper(Graphics g, Rectangle r)
    {
        var circle = Circle(r);
        var box = RectangleF.Inflate(circle, -circle.Width * 0.06f, -circle.Height * 0.06f);
        KitGlyphs.Paint(g, KitGlyph.Eyedropper, box, _eyedropper.Enabled ? Kit.Text : Kit.Faint);
    }

    static Color Hue(float degrees)
    {
        var h = degrees / 60f;
        var x = 1f - Math.Abs(h % 2f - 1f);
        var (r, g, b) = (int)h switch
        {
            0 => (1f, x, 0f),
            1 => (x, 1f, 0f),
            2 => (0f, 1f, x),
            3 => (0f, x, 1f),
            4 => (x, 0f, 1f),
            _ => (1f, 0f, x)
        };
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _fade.Dispose();
        base.Dispose(disposing);
    }
}
