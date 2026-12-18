using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class KitScrollbar
{
    public static void Thin(Control target)
    {
        var watch = new ScrollWatch(target);
        if (target.IsHandleCreated)
            watch.Attach();
        target.HandleCreated += (_, _) => watch.Attach();
    }

    sealed class ScrollWatch : NativeWindow
    {
        const int Paint = 0x000F;
        const int NcPaint = 0x0085;
        const int Size = 0x0005;
        const int ShowWindow = 0x0018;
        const int PosChanged = 0x0047;
        const int StyleChanged = 0x007D;
        const int NcCalcSize = 0x0083;
        const int Destroy = 0x0002;
        const int HScroll = 0x0114;
        const int VScroll = 0x0115;
        const int Wheel = 0x020A;
        const int HWheel = 0x020E;

        readonly Control _target;
        readonly ScrollLine _vertical;
        readonly ScrollLine _horizontal;

        public ScrollWatch(Control target)
        {
            _target = target;
            _vertical = new ScrollLine(target, true);
            _horizontal = new ScrollLine(target, false);
        }

        public void Attach()
        {
            if (Handle != _target.Handle)
            {
                if (Handle != IntPtr.Zero)
                    ReleaseHandle();
                AssignHandle(_target.Handle);
            }
            Sync();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Destroy)
            {
                _vertical.Drop();
                _horizontal.Drop();
            }
            base.WndProc(ref m);
            switch (m.Msg)
            {
                case Paint:
                case NcPaint:
                case Size:
                case ShowWindow:
                case PosChanged:
                case StyleChanged:
                case NcCalcSize:
                case HScroll:
                case VScroll:
                case Wheel:
                case HWheel:
                    Sync();
                    break;
            }
        }

        void Sync()
        {
            if (Handle == IntPtr.Zero)
                return;
            var across = _horizontal.Sync(Handle, null);
            _vertical.Sync(Handle, across);
        }
    }

    sealed class ScrollLine : NativeWindow
    {
        const int Child = 0x40000000;
        const int ClipSiblings = 0x04000000;
        const int Visible = 0x10000000;
        const int NoParentNotify = 0x00000004;
        const int Paint = 0x000F;
        const int EraseBackground = 0x0014;
        const int SetCursor = 0x0020;
        const int MouseMove = 0x0200;
        const int ButtonDown = 0x0201;
        const int ButtonUp = 0x0202;
        const int ButtonDouble = 0x0203;
        const int Wheel = 0x020A;
        const int HWheel = 0x020E;
        const int CaptureChanged = 0x0215;
        const int MouseLeave = 0x02A3;
        const int Style = -16;
        const int HScroll = 0x0114;
        const int VScroll = 0x0115;
        const int ThumbPosition = 4;
        const int EndScroll = 8;
        const int Invisible = 0x8000;
        const int SifAll = 0x17;
        const int SifPos = 0x04;
        const int NoSize = 0x0001;
        const int NoMove = 0x0002;
        const int NoZOrder = 0x0004;
        const int NoActivate = 0x0010;
        const int Show = 0x0040;
        const int Hide = 0x0080;
        const int Previous = 3;
        const int Arrow = 32512;
        const int TrackLeave = 0x00000002;

        readonly Control _target;
        readonly bool _vertical;
        IntPtr _parent;
        Rectangle _bounds;
        bool _shown;
        int _min;
        int _max;
        int _page;
        int _pos;
        bool _hover;
        bool _dragging;
        int _grab;

        public ScrollLine(Control target, bool vertical)
        {
            _target = target;
            _vertical = vertical;
        }

        int Bar => _vertical ? 1 : 0;

        int ObjectId => _vertical ? -5 : -6;

        int D(int value) => (int)Math.Round(value * _target.DeviceDpi / 96.0);

        public void Drop()
        {
            if (Handle != IntPtr.Zero)
                DestroyHandle();
            _parent = IntPtr.Zero;
            _shown = false;
            _bounds = Rectangle.Empty;
        }

        public Rectangle? Sync(IntPtr target, Rectangle? across)
        {
            var info = new BarInfo { Size = Marshal.SizeOf<BarInfo>() };
            var scroll = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = SifAll };
            var targetShown = (GetWindowLong(target, Style) & Visible) != 0;
            var live = targetShown
                && GetScrollBarInfo(target, ObjectId, ref info)
                && (info.State0 & Invisible) == 0
                && GetScrollInfo(target, Bar, ref scroll)
                && scroll.Page > 0
                && scroll.Max - scroll.Min + 1 > scroll.Page;
            if (!live)
            {
                if (_shown && Handle != IntPtr.Zero)
                    SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, NoSize | NoMove | NoZOrder | NoActivate | Hide);
                _shown = false;
                return null;
            }
            var parent = GetParent(target);
            if (parent == IntPtr.Zero)
                return null;
            if (Handle == IntPtr.Zero || parent != _parent)
            {
                Drop();
                _parent = parent;
                CreateHandle(new CreateParams
                {
                    Parent = parent,
                    Style = Child | ClipSiblings,
                    ExStyle = NoParentNotify
                });
            }
            var screen = info.Bar;
            if (_vertical && across is { } corner)
                screen.Bottom = Math.Max(screen.Bottom, corner.Bottom);
            var mapped = screen;
            MapWindowPoints(IntPtr.Zero, parent, ref mapped, 2);
            var bounds = Rectangle.FromLTRB(mapped.Left, mapped.Top, mapped.Right, mapped.Bottom);
            var above = GetWindow(target, Previous);
            var placed = above == Handle;
            var changed = scroll.Min != _min || scroll.Max != _max || scroll.Page != _page || (!_dragging && scroll.Pos != _pos);
            _min = scroll.Min;
            _max = scroll.Max;
            _page = (int)scroll.Page;
            if (!_dragging)
                _pos = scroll.Pos;
            if (bounds != _bounds || !_shown || !placed)
            {
                SetWindowPos(Handle, above, bounds.X, bounds.Y, bounds.Width, bounds.Height, NoActivate | Show | (placed ? NoZOrder : 0));
                _bounds = bounds;
                _shown = true;
                changed = true;
            }
            if (changed)
                InvalidateRect(Handle, IntPtr.Zero, false);
            return Rectangle.FromLTRB(screen.Left, screen.Top, screen.Right, screen.Bottom);
        }

        (int Start, int Length, int Pad, int Track) Thumb()
        {
            var along = _vertical ? _bounds.Height : _bounds.Width;
            var pad = D(3);
            var track = Math.Max(1, along - pad * 2);
            var range = Math.Max(1, _max - _min + 1);
            var length = Math.Min(track, Math.Max(D(28), (int)Math.Round(track * (double)_page / range)));
            var travel = Math.Max(1, range - _page);
            var start = pad + (int)Math.Round((track - length) * Math.Clamp((_pos - _min) / (double)travel, 0, 1));
            return (start, length, pad, track);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case EraseBackground:
                    m.Result = 1;
                    return;
                case Paint:
                    Draw();
                    m.Result = IntPtr.Zero;
                    return;
                case SetCursor:
                    SetCursorTo(LoadCursor(IntPtr.Zero, Arrow));
                    m.Result = 1;
                    return;
                case ButtonDown:
                case ButtonDouble:
                    Press(Along(m.LParam));
                    return;
                case MouseMove:
                    Move(Along(m.LParam));
                    return;
                case ButtonUp:
                    if (_dragging)
                        ReleaseCapture();
                    return;
                case CaptureChanged:
                    if (_dragging)
                    {
                        _dragging = false;
                        Send(EndScroll);
                        InvalidateRect(Handle, IntPtr.Zero, false);
                    }
                    return;
                case MouseLeave:
                    _hover = false;
                    InvalidateRect(Handle, IntPtr.Zero, false);
                    return;
                case Wheel:
                case HWheel:
                    if (_target.IsHandleCreated)
                        m.Result = SendMessage(_target.Handle, m.Msg, m.WParam, m.LParam);
                    return;
            }
            base.WndProc(ref m);
        }

        int Along(IntPtr lParam)
        {
            var value = (int)(long)lParam;
            return _vertical ? (short)((value >> 16) & 0xFFFF) : (short)(value & 0xFFFF);
        }

        void Press(int at)
        {
            var (start, length, _, _) = Thumb();
            if (at >= start && at < start + length)
            {
                _dragging = true;
                _grab = at - start;
                SetCapture(Handle);
                InvalidateRect(Handle, IntPtr.Zero, false);
                return;
            }
            var travel = Math.Max(0, _max - _min + 1 - _page);
            var to = Math.Clamp(_pos + (at < start ? -_page : _page), _min, _min + travel);
            ScrollTo(to);
            Send(EndScroll);
        }

        void Move(int at)
        {
            if (!_hover)
            {
                _hover = true;
                var track = new TrackEvent { Size = Marshal.SizeOf<TrackEvent>(), Flags = TrackLeave, Window = Handle };
                TrackMouseEvent(ref track);
                InvalidateRect(Handle, IntPtr.Zero, false);
            }
            if (!_dragging)
                return;
            var (_, length, pad, trackLength) = Thumb();
            var room = Math.Max(1, trackLength - length);
            var share = Math.Clamp((at - _grab - pad) / (double)room, 0, 1);
            var travel = Math.Max(0, _max - _min + 1 - _page);
            var to = _min + (int)Math.Round(share * travel);
            if (to != _pos)
                ScrollTo(to);
        }

        void ScrollTo(int to)
        {
            if (!_target.IsHandleCreated)
                return;
            _pos = to;
            var info = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = SifPos, Pos = to };
            SetScrollInfo(_target.Handle, Bar, ref info, false);
            Send(ThumbPosition | ((to & 0xFFFF) << 16));
            InvalidateRect(Handle, IntPtr.Zero, false);
        }

        void Send(int code)
        {
            if (_target.IsHandleCreated)
                SendMessage(_target.Handle, _vertical ? VScroll : HScroll, (IntPtr)code, IntPtr.Zero);
        }

        void Draw()
        {
            var paint = new PaintInfo();
            var dc = BeginPaint(Handle, ref paint);
            try
            {
                using var screen = Graphics.FromHdc(dc);
                using var buffer = BufferedGraphicsManager.Current.Allocate(screen, new Rectangle(0, 0, Math.Max(1, _bounds.Width), Math.Max(1, _bounds.Height)));
                Compose(buffer.Graphics);
                buffer.Render(screen);
            }
            finally
            {
                EndPaint(Handle, ref paint);
            }
        }

        void Compose(Graphics g)
        {
            var back = _target.BackColor.A == 255 ? _target.BackColor : Kit.Body;
            using (var fill = new SolidBrush(back))
                g.FillRectangle(fill, 0, 0, _bounds.Width, _bounds.Height);
            var (start, length, _, _) = Thumb();
            var thickness = D(_dragging || _hover ? 5 : 3);
            var across = _vertical ? _bounds.Width : _bounds.Height;
            var offset = (across - thickness) / 2f;
            var line = _vertical ? new RectangleF(offset, start, thickness, length) : new RectangleF(start, offset, length, thickness);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pill = Kit.Rounded(line, thickness / 2f);
            using var brush = new SolidBrush(Kit.Rim);
            g.FillPath(brush, pill);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BarInfo
        {
            public int Size;
            public Rect Bar;
            public int LineButton;
            public int ThumbTop;
            public int ThumbBottom;
            public int Reserved;
            public int State0;
            public int State1;
            public int State2;
            public int State3;
            public int State4;
            public int State5;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ScrollInfo
        {
            public int Size;
            public int Mask;
            public int Min;
            public int Max;
            public uint Page;
            public int Pos;
            public int TrackPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TrackEvent
        {
            public int Size;
            public int Flags;
            public IntPtr Window;
            public int Hover;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PaintInfo
        {
            public IntPtr Dc;
            public int Erase;
            public Rect Area;
            public int Restore;
            public int IncUpdate;
            public long Reserved0;
            public long Reserved1;
            public long Reserved2;
            public long Reserved3;
        }

        [DllImport("user32.dll")]
        static extern bool GetScrollBarInfo(IntPtr hwnd, int idObject, ref BarInfo info);

        [DllImport("user32.dll")]
        static extern bool GetScrollInfo(IntPtr hwnd, int bar, ref ScrollInfo info);

        [DllImport("user32.dll")]
        static extern int SetScrollInfo(IntPtr hwnd, int bar, ref ScrollInfo info, bool redraw);

        [DllImport("user32.dll")]
        static extern IntPtr GetParent(IntPtr hwnd);

        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr hwnd, int command);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect points, int count);

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);

        [DllImport("user32.dll")]
        static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

        [DllImport("user32.dll")]
        static extern IntPtr BeginPaint(IntPtr hwnd, ref PaintInfo paint);

        [DllImport("user32.dll")]
        static extern bool EndPaint(IntPtr hwnd, ref PaintInfo paint);

        [DllImport("user32.dll")]
        static extern IntPtr SetCapture(IntPtr hwnd);

        [DllImport("user32.dll")]
        static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        static extern bool TrackMouseEvent(ref TrackEvent track);

        [DllImport("user32.dll")]
        static extern IntPtr LoadCursor(IntPtr instance, int name);

        [DllImport("user32.dll", EntryPoint = "SetCursor")]
        static extern IntPtr SetCursorTo(IntPtr cursor);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
