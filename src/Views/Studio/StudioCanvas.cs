using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public enum StudioTool
{
    None,
    Crop,
    Stamps,
    Decorate
}

public sealed class StudioCanvas : Control
{
    const int LogicalGutter = 12;
    const int LogicalGrip = 9;
    const int LogicalReach = 10;
    const int LogicalLift = 24;
    const int LogicalTrash = 24;
    const int LogicalPickPreview = 24;
    const float Dim = 0.55f;
    const double PlaceShare = 0.22;
    const double SmallestShare = 0.03;
    const double LargestShare = 1.5;
    const double Snap = 15;

    enum Drag
    {
        None,
        CropMove,
        CropResize,
        StampMove,
        StampScale,
        StampRotate,
        CaptionMove,
        CaptionSize
    }

    readonly StudioLayers _layers = new();
    Bitmap? _source;
    StudioEdit? _edit;
    StudioAssets? _art;
    string _date = "";
    StudioTool _tool = StudioTool.None;
    bool _cropPreview;
    StudioStampPlacement? _selected;
    Drag _drag;
    PointF _from;
    StudioCrop? _cropFrom;
    Point _anchor;
    Point _direction;
    double _xFrom, _yFrom, _heightFrom, _distanceFrom;
    bool _pickingColour;
    PointF? _pickAt;

    public event Action? Changed;
    public event Action? SelectionChanged;
    public event Action? PickingColourChanged;
    public event Action<Color>? ColourPicked;

    public StudioCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        TabStop = true;
        AllowDrop = true;
    }

    int Gutter => LogicalToDeviceUnits(LogicalGutter);
    int Grip => LogicalToDeviceUnits(LogicalGrip);
    int Reach => LogicalToDeviceUnits(LogicalReach);
    int Lift => LogicalToDeviceUnits(LogicalLift);
    int TrashSize => LogicalToDeviceUnits(LogicalTrash);
    int PickPreview => LogicalToDeviceUnits(LogicalPickPreview);

    public bool PickingColour => _pickingColour;

    public void BeginPickingColour()
    {
        if (_pickingColour || _source is null || _edit is null || _tool != StudioTool.Decorate)
            return;
        _pickingColour = true;
        _drag = Drag.None;
        _pickAt = null;
        Cursor = Cursors.Cross;
        Focus();
        PickingColourChanged?.Invoke();
        Invalidate();
    }

    public void CancelPickingColour()
    {
        if (!_pickingColour)
            return;
        _pickingColour = false;
        _pickAt = null;
        Cursor = Cursors.Default;
        PickingColourChanged?.Invoke();
        Invalidate();
    }

    void PickColourAt(PointF point)
    {
        if (SampleColour(point) is not { } picked)
            return;
        CancelPickingColour();
        ColourPicked?.Invoke(picked);
    }

    Color? SampleColour(PointF point)
    {
        if (_source is null || _edit is null || !Output.Contains(point))
            return null;
        var at = StudioRender.ToSource(_edit, Output, point);
        var x = Math.Clamp((int)Math.Round(at.X), 0, _source.Width - 1);
        var y = Math.Clamp((int)Math.Round(at.Y), 0, _source.Height - 1);
        return _source.GetPixel(x, y);
    }

    RectangleF TrashBox(PointF[] box) => new(box[1].X - TrashSize / 2f, box[1].Y - TrashSize / 2f, TrashSize, TrashSize);

    bool Droppable(DragEventArgs e) => _edit is not null && _source is not null && _tool != StudioTool.Crop
        && StudioTiles.Dragging is not null && e.Data?.GetDataPresent(StudioTiles.DragFormat) == true;

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = Droppable(e) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        var inside = Output.Contains(PointToClient(new Point(e.X, e.Y)));
        e.Effect = Droppable(e) && inside ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (!Droppable(e) || StudioTiles.Dragging is not { } stamp)
            return;
        var point = PointToClient(new Point(e.X, e.Y));
        var output = Output;
        if (!output.Contains(point))
            return;
        var at = StudioRender.ToSource(_edit!, output, point);
        Place(stamp, at.X, at.Y);
        FindForm()?.Activate();
        Focus();
    }

    public StudioStampPlacement? Selected => _selected;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public StudioTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            _cropPreview = false;
            _drag = Drag.None;
            CancelPickingColour();
            if (value == StudioTool.Crop)
                Select(null);
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool CropPreview
    {
        get => _cropPreview;
        set
        {
            _cropPreview = value;
            _drag = Drag.None;
            Invalidate();
        }
    }

    bool Cropping => _tool == StudioTool.Crop && !_cropPreview;

    public void Begin(Bitmap source, StudioEdit edit, StudioAssets? art, string date)
    {
        CancelPickingColour();
        _source = source;
        _edit = edit;
        _art = art;
        _date = date;
        _drag = Drag.None;
        _layers.Forget();
        Select(null);
        Invalidate();
    }

    public void End()
    {
        CancelPickingColour();
        _source = null;
        _edit = null;
        _art = null;
        _drag = Drag.None;
        _selected = null;
        _layers.Forget();
        Invalidate();
    }

    public void SetArt(StudioAssets? art)
    {
        _art = art;
        Invalidate();
    }

    public void Place(StudioStamp stamp)
    {
        if (_edit is null)
            return;
        Place(stamp, _edit.Crop.X + _edit.Crop.Width / 2.0, _edit.Crop.Y + _edit.Crop.Height / 2.0);
    }

    void Place(StudioStamp stamp, double x, double y)
    {
        if (_edit is null)
            return;
        var crop = _edit.Crop;
        var placement = new StudioStampPlacement
        {
            Family = stamp.Family,
            Name = stamp.Name,
            X = Math.Round(Math.Clamp(x, 0, ImageSize.Width), 1),
            Y = Math.Round(Math.Clamp(y, 0, ImageSize.Height), 1),
            Height = Math.Round(crop.Height * PlaceShare, 1),
            Rotation = 0
        };
        _edit.Stamps.Add(placement);
        Select(placement);
        Touch();
    }

    public void FullPicture()
    {
        if (_edit is null || _source is null)
            return;
        _edit.Crop = new StudioCrop { Width = ImageSize.Width, Height = ImageSize.Height };
        Touch();
    }

    public void RemoveSelected()
    {
        if (_edit is null || _selected is null)
            return;
        _edit.Stamps.Remove(_selected);
        Select(null);
        Touch();
    }

    void Select(StudioStampPlacement? stamp)
    {
        if (_selected == stamp)
            return;
        _selected = stamp;
        SelectionChanged?.Invoke();
        Invalidate();
    }

    void Touch()
    {
        Invalidate();
        Changed?.Invoke();
    }

    Size ImageSize => _source?.Size ?? Size.Empty;

    RectangleF Fit(float aspect)
    {
        var area = new RectangleF(Gutter, Gutter, Math.Max(1, ClientSize.Width - Gutter * 2), Math.Max(1, ClientSize.Height - Gutter * 2));
        var width = area.Width;
        var height = width / aspect;
        if (height > area.Height)
        {
            height = area.Height;
            width = height * aspect;
        }
        return new RectangleF(MathF.Round(area.X + (area.Width - width) / 2), MathF.Round(area.Y + (area.Height - height) / 2), MathF.Round(width), MathF.Round(height));
    }

    RectangleF Whole => Fit(ImageSize.Width / (float)Math.Max(1, ImageSize.Height));

    RectangleF Output => _edit is null ? RectangleF.Empty : Fit(_edit.Crop.Width / (float)Math.Max(1, _edit.Crop.Height));

    StudioEdit WholeView()
    {
        var view = _edit!.Clone();
        view.Crop = new StudioCrop { Width = ImageSize.Width, Height = ImageSize.Height };
        view.Frame = StudioEdit.NoFrame;
        view.Caption.Shown = false;
        view.Date = false;
        return view;
    }

    RectangleF CropOnScreen()
    {
        var whole = Whole;
        var scale = whole.Width / Math.Max(1, ImageSize.Width);
        var crop = _edit!.Crop;
        return new RectangleF(whole.X + crop.X * scale, whole.Y + crop.Y * scale, crop.Width * scale, crop.Height * scale);
    }

    bool Shows(StudioStampPlacement? stamp) => stamp is not null && _edit is not null && _edit.Stamps.Contains(stamp);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        if (_source is null || _edit is null)
            return;
        var draft = _drag != Drag.None;
        if (Cropping)
        {
            var whole = Whole;
            StudioRender.Draw(g, _source, WholeView(), _art, _date, whole, draft, _layers);
            var crop = CropOnScreen();
            using (var dim = new Region(whole))
            {
                dim.Exclude(crop);
                using var shade = new SolidBrush(Color.FromArgb((int)(255 * Dim), Kit.Strip));
                g.FillRegion(shade, dim);
            }
            g.SmoothingMode = SmoothingMode.None;
            using (var rim = new Pen(Kit.Rim, 2f))
                g.DrawRectangle(rim, crop.X, crop.Y, crop.Width, crop.Height);
            using var fill = new SolidBrush(Kit.Rim);
            foreach (var corner in Corners(crop))
                g.FillRectangle(fill, corner.X - Grip / 2f, corner.Y - Grip / 2f, Grip, Grip);
            return;
        }
        var output = Output;
        StudioRender.Draw(g, _source, _edit, _art, _date, output, draft, _layers);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_tool == StudioTool.Crop)
            return;
        if (Shows(_selected))
        {
            var box = StudioRender.StampCorners(_edit, _selected!, _art, output);
            using var rim = new Pen(Kit.Rim, 1.5f);
            g.DrawPolygon(rim, box);
            var (top, lift) = RotateHandle(box);
            g.DrawLine(rim, top, lift);
            using var fill = new SolidBrush(Kit.Rim);
            using var edge = new Pen(Kit.Body, 1f);
            g.FillEllipse(fill, lift.X - Grip / 2f, lift.Y - Grip / 2f, Grip, Grip);
            g.DrawEllipse(edge, lift.X - Grip / 2f, lift.Y - Grip / 2f, Grip, Grip);
            g.FillRectangle(fill, box[2].X - Grip / 2f, box[2].Y - Grip / 2f, Grip, Grip);
            g.DrawRectangle(edge, box[2].X - Grip / 2f, box[2].Y - Grip / 2f, Grip, Grip);
            var trash = TrashBox(box);
            using (var back = new SolidBrush(Kit.Raised))
                g.FillEllipse(back, trash);
            g.DrawEllipse(rim, trash);
            var inset = trash.Width * 0.2f;
            KitGlyphs.Paint(g, KitGlyph.Trash, RectangleF.Inflate(trash, -inset, -inset), Kit.Gold);
        }
        if (_tool == StudioTool.Decorate || _drag == Drag.CaptionMove)
        {
            var bounds = StudioRender.CaptionBounds(_edit, _art, _date, output);
            if (!bounds.IsEmpty)
            {
                using (var dash = new Pen(Kit.Rim, 1f) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(dash, bounds.X - 4, bounds.Y - 3, bounds.Width + 8, bounds.Height + 6);
                if (_tool == StudioTool.Decorate)
                {
                    var grip = CaptionGrip(bounds);
                    using var fill = new SolidBrush(Kit.Rim);
                    using var edge = new Pen(Kit.Body, 1f);
                    g.FillRectangle(fill, grip.X - Grip / 2f, grip.Y - Grip / 2f, Grip, Grip);
                    g.DrawRectangle(edge, grip.X - Grip / 2f, grip.Y - Grip / 2f, Grip, Grip);
                }
            }
        }
        if (_pickingColour && _pickAt is { } at && SampleColour(at) is { } picked)
        {
            var size = PickPreview;
            var gap = LogicalToDeviceUnits(6);
            var box = new RectangleF(
                Math.Clamp(at.X + gap, 0, Math.Max(0, ClientSize.Width - size)),
                Math.Clamp(at.Y + gap, 0, Math.Max(0, ClientSize.Height - size)),
                size, size);
            using (var fill = new SolidBrush(picked))
                g.FillEllipse(fill, box);
            using var rim = new Pen(Kit.Rim, 1.5f);
            g.DrawEllipse(rim, box);
        }
    }

    static PointF CaptionGrip(RectangleF bounds) => new(bounds.Right + 4, bounds.Bottom + 3);

    static PointF[] Corners(RectangleF r) => new[]
    {
        new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom)
    };

    (PointF Top, PointF Lift) RotateHandle(PointF[] box)
    {
        var top = new PointF((box[0].X + box[1].X) / 2, (box[0].Y + box[1].Y) / 2);
        var bottom = new PointF((box[3].X + box[2].X) / 2, (box[3].Y + box[2].Y) / 2);
        var dx = top.X - bottom.X;
        var dy = top.Y - bottom.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.001f)
            return (top, new PointF(top.X, top.Y - Lift));
        return (top, new PointF(top.X + dx / length * Lift, top.Y + dy / length * Lift));
    }

    bool Near(PointF a, PointF b) => Math.Abs(a.X - b.X) <= Reach && Math.Abs(a.Y - b.Y) <= Reach;

    static bool Inside(PointF[] polygon, PointF p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            if ((polygon[i].Y > p.Y) != (polygon[j].Y > p.Y)
                && p.X < (polygon[j].X - polygon[i].X) * (p.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X)
                inside = !inside;
        return inside;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_pickingColour && e.Button == MouseButtons.Right)
        {
            CancelPickingColour();
            return;
        }
        if (e.Button != MouseButtons.Left || _source is null || _edit is null)
            return;
        if (_pickingColour)
        {
            PickColourAt(e.Location);
            return;
        }
        _from = e.Location;
        if (_tool == StudioTool.Crop)
        {
            if (Cropping)
                StartCrop(e.Location);
        }
        else if (_tool == StudioTool.Decorate)
        {
            if (!StartCaptionSize(e.Location) && !StartCaption(e.Location))
                StartStamp(e.Location);
        }
        else if (!StartStamp(e.Location) && !StartCaption(e.Location))
            Select(null);
        if (_drag != Drag.None)
            Capture = true;
    }

    void StartCrop(PointF p)
    {
        var crop = CropOnScreen();
        var corners = Corners(crop);
        var c = _edit!.Crop;
        for (var i = 0; i < 4; i++)
            if (Near(corners[i], p))
            {
                var right = i is 1 or 2;
                var down = i is 2 or 3;
                _anchor = new Point(right ? c.X : c.X + c.Width, down ? c.Y : c.Y + c.Height);
                _direction = new Point(right ? 1 : -1, down ? 1 : -1);
                _drag = Drag.CropResize;
                return;
            }
        if (crop.Contains(p))
        {
            _cropFrom = new StudioCrop { X = c.X, Y = c.Y, Width = c.Width, Height = c.Height };
            _drag = Drag.CropMove;
        }
    }

    bool StartStamp(PointF p)
    {
        var output = Output;
        if (Shows(_selected))
        {
            var box = StudioRender.StampCorners(_edit!, _selected!, _art, output);
            if (TrashBox(box).Contains(p))
            {
                RemoveSelected();
                return true;
            }
            var (_, lift) = RotateHandle(box);
            if (Near(lift, p))
            {
                _drag = Drag.StampRotate;
                return true;
            }
            if (Near(box[2], p))
            {
                var centre = StudioRender.ToTarget(_edit!, output, _selected!.X, _selected.Y);
                _distanceFrom = Math.Max(1, Distance(centre, p));
                _heightFrom = _selected.Height;
                _drag = Drag.StampScale;
                return true;
            }
        }
        for (var i = _edit!.Stamps.Count - 1; i >= 0; i--)
        {
            var stamp = _edit.Stamps[i];
            if (!Inside(StudioRender.StampCorners(_edit, stamp, _art, output), p))
                continue;
            Select(stamp);
            _xFrom = stamp.X;
            _yFrom = stamp.Y;
            _drag = Drag.StampMove;
            return true;
        }
        if (_tool == StudioTool.Decorate)
            Select(null);
        return false;
    }

    bool StartCaption(PointF p)
    {
        var bounds = StudioRender.CaptionBounds(_edit!, _art, _date, Output);
        if (bounds.IsEmpty)
            return false;
        bounds.Inflate(6, 4);
        if (!bounds.Contains(p))
            return false;
        Select(null);
        _xFrom = _edit!.Caption.X;
        _yFrom = _edit.Caption.Y;
        _drag = Drag.CaptionMove;
        return true;
    }

    bool StartCaptionSize(PointF p)
    {
        var bounds = StudioRender.CaptionBounds(_edit!, _art, _date, Output);
        if (bounds.IsEmpty || !Near(CaptionGrip(bounds), p))
            return false;
        Select(null);
        _distanceFrom = Math.Max(1, Distance(bounds.Location, p));
        _heightFrom = _edit!.Caption.Size;
        _drag = Drag.CaptionSize;
        return true;
    }

    static double Distance(PointF a, PointF b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_source is null || _edit is null)
            return;
        if (_pickingColour)
        {
            _pickAt = e.Location;
            Cursor = Output.Contains(e.Location) ? Cursors.Cross : Cursors.Default;
            Invalidate();
            return;
        }
        if (_drag == Drag.None)
        {
            Cursor = HoverCursor(e.Location);
            return;
        }
        var output = Output;
        switch (_drag)
        {
            case Drag.CropMove:
            {
                var scale = Whole.Width / Math.Max(1, ImageSize.Width);
                var dx = (int)Math.Round((e.X - _from.X) / scale);
                var dy = (int)Math.Round((e.Y - _from.Y) / scale);
                _edit.Crop = StudioEdit.Fit(_cropFrom!.X + dx, _cropFrom.Y + dy, _cropFrom.Width, ImageSize);
                break;
            }
            case Drag.CropResize:
                ResizeCrop(e.Location);
                break;
            case Drag.StampMove when _selected is not null:
            {
                var scale = StudioRender.Scale(_edit, output);
                _selected.X = Math.Round(Math.Clamp(_xFrom + (e.X - _from.X) / scale, 0, ImageSize.Width), 1);
                _selected.Y = Math.Round(Math.Clamp(_yFrom + (e.Y - _from.Y) / scale, 0, ImageSize.Height), 1);
                break;
            }
            case Drag.StampScale when _selected is not null:
            {
                var centre = StudioRender.ToTarget(_edit, output, _selected.X, _selected.Y);
                var height = _heightFrom * Distance(centre, e.Location) / _distanceFrom;
                _selected.Height = Math.Round(Math.Clamp(height, _edit.Crop.Height * SmallestShare, _edit.Crop.Height * LargestShare), 1);
                break;
            }
            case Drag.StampRotate when _selected is not null:
            {
                var centre = StudioRender.ToTarget(_edit, output, _selected.X, _selected.Y);
                var angle = Math.Atan2(e.Y - centre.Y, e.X - centre.X) * 180 / Math.PI + 90;
                if ((ModifierKeys & Keys.Shift) != 0)
                    angle = Math.Round(angle / Snap) * Snap;
                angle = Math.IEEERemainder(angle, 360);
                if (angle <= -180)
                    angle += 360;
                _selected.Rotation = Math.Round(angle, 1);
                break;
            }
            case Drag.CaptionSize:
            {
                var origin = StudioRender.CaptionBounds(_edit, _art, _date, output).Location;
                var size = _heightFrom * Distance(origin, e.Location) / _distanceFrom;
                _edit.Caption.Size = Math.Round(Math.Clamp(size, StudioEdit.SmallestCaption, StudioEdit.LargestCaption), 3);
                break;
            }
            case Drag.CaptionMove:
            {
                var bounds = StudioRender.CaptionBounds(_edit, _art, _date, output);
                var maxX = Math.Max(0, 1 - bounds.Width / Math.Max(1, output.Width));
                var maxY = Math.Max(0, 1 - bounds.Height / Math.Max(1, output.Height));
                _edit.Caption.X = Math.Round(Math.Clamp(_xFrom + (e.X - _from.X) / Math.Max(1, output.Width), 0, maxX), 4);
                _edit.Caption.Y = Math.Round(Math.Clamp(_yFrom + (e.Y - _from.Y) / Math.Max(1, output.Height), 0, maxY), 4);
                break;
            }
            default:
                return;
        }
        Touch();
    }

    void ResizeCrop(PointF p)
    {
        var whole = Whole;
        var scale = whole.Width / Math.Max(1, ImageSize.Width);
        var mx = (p.X - whole.X) / scale;
        var my = (p.Y - whole.Y) / scale;
        var image = ImageSize;
        var wide = Math.Max(Math.Abs(mx - _anchor.X), Math.Abs(my - _anchor.Y) * 16 / 9);
        var roomX = _direction.X > 0 ? image.Width - _anchor.X : _anchor.X;
        var roomY = (_direction.Y > 0 ? image.Height - _anchor.Y : _anchor.Y) * 16 / 9;
        var most = Math.Min(roomX, roomY);
        var width = (int)Math.Round(Math.Clamp(wide, Math.Min(StudioEdit.MinimumWidth, most), Math.Max(most, 1)));
        var height = StudioEdit.Tall(width);
        var x = _direction.X > 0 ? _anchor.X : _anchor.X - width;
        var y = _direction.Y > 0 ? _anchor.Y : _anchor.Y - height;
        _edit!.Crop = StudioEdit.Fit(x, y, width, image);
    }

    Cursor HoverCursor(PointF p)
    {
        if (_tool == StudioTool.Crop)
        {
            if (!Cropping)
                return Cursors.Default;
            var crop = CropOnScreen();
            var corners = Corners(crop);
            if (Near(corners[0], p) || Near(corners[2], p))
                return Cursors.SizeNWSE;
            if (Near(corners[1], p) || Near(corners[3], p))
                return Cursors.SizeNESW;
            return crop.Contains(p) ? Cursors.SizeAll : Cursors.Default;
        }
        var output = Output;
        if (Shows(_selected))
        {
            var box = StudioRender.StampCorners(_edit!, _selected!, _art, output);
            if (TrashBox(box).Contains(p) || Near(RotateHandle(box).Lift, p) || Near(box[2], p))
                return Cursors.Hand;
        }
        if (_edit!.Stamps.Any(s => Inside(StudioRender.StampCorners(_edit, s, _art, output), p)))
            return Cursors.SizeAll;
        var bounds = StudioRender.CaptionBounds(_edit, _art, _date, output);
        if (bounds.IsEmpty)
            return Cursors.Default;
        if (_tool == StudioTool.Decorate && Near(CaptionGrip(bounds), p))
            return Cursors.SizeNWSE;
        bounds.Inflate(6, 4);
        return bounds.Contains(p) ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pickAt is null)
            return;
        _pickAt = null;
        if (_pickingColour)
            Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_pickingColour && keyData == Keys.Escape)
        {
            CancelPickingColour();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == Drag.None)
            return;
        _drag = Drag.None;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _drag != Drag.None)
        {
            _drag = Drag.None;
            Invalidate();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _layers.Dispose();
        base.Dispose(disposing);
    }
}
