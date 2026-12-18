using System.IO.MemoryMappedFiles;
using System.Text;

namespace OcarinaNotes;

public enum TabOpKind : byte { Text = 1, Show = 2, Hide = 3, Icon = 4, Copy = 5, Alpha = 6, Place = 7, Scale = 8, Turn = 9 }

public enum TabIcon : byte { Item = 0, Dungeon = 1, Field = 2, Book = 3, Shadow = 4, Boss = 5 }

public sealed record TabOp(TabOpKind Kind, string Path, string Text = "", TabIcon Icon = TabIcon.Item, float X = 0, float Y = 0)
{
    public static TabOp Words(string path, string text) => new(TabOpKind.Text, path, text);
    public static TabOp Shown(string path, bool shown) => new(shown ? TabOpKind.Show : TabOpKind.Hide, path);
    public static TabOp Picture(string path, TabIcon icon, string name) => new(TabOpKind.Icon, path, name, icon);
    public static TabOp At(string path, float x, float y) => new(TabOpKind.Place, path, X: x, Y: y);

    public static TabOp Opacity(string path, float alpha) => new(TabOpKind.Alpha, path, X: alpha);

    public static TabOp Copied(string path, string from) => new(TabOpKind.Copy, path, from);

    public static TabOp Sized(string path, float x, float y) => new(TabOpKind.Scale, path, X: x, Y: y);

    public static TabOp Turned(string path, float degrees) => new(TabOpKind.Turn, path, X: degrees);
}

public sealed record TabFocus(string Path, string Title, string Line, string Label, (float X, float Y)? Ring = null);

public sealed record TabPage(TabScreen Screen, IReadOnlyList<TabOp> Ops, IReadOnlyList<TabFocus> Focus, string TitlePath, string LinePath, string Indicator, string RingPath = "");

public sealed record TabPress(int Number, string Path, uint Content, TabScreen Screen);

public sealed class TabBlock : IDisposable
{
    public const int Size = 0x30000;
    public const int PressSize = 256;
    public const int MostOps = 512;
    const int FirstOps = 128;
    const int MoreOpsAt = 0xd100;
    public const int MostFocus = 32;
    const int SequenceAt = 0x000;
    const int HeartbeatAt = 0x008;
    const int ScreenAt = 0x010;
    const int ContentAt = 0x014;
    const int AnsweredAt = 0x018;
    const int OpsAt = 0x01c;
    const int RingAt = 0x024;
    const int RingBytes = 28;
    const int IndicatorAt = 0x040;
    const int IndicatorBytes = 96;
    const int TitleAt = 0x0a0;
    const int LineAt = 0x0d0;
    const int PathBytes = 48;
    const int OpAt = 0x100;
    const int OpSize = 288;
    const int OpPath = 16;
    const int OpPathBytes = 80;
    const int OpText = 96;
    const int OpTextBytes = 192;
    const int FocusAt = 0x9100;
    const int FocusSize = 512;
    const int FocusPath = 8;
    const int FocusPathBytes = 56;
    const int FocusTitle = 64;
    const int FocusTitleBytes = 128;
    const int FocusLine = 192;
    const int FocusLineBytes = 256;
    const int FocusLabel = 448;
    const int FocusLabelBytes = 32;
    const int FocusRing = 480;
    const uint FocusActs = 1;
    const uint FocusRinged = 2;
    const int PressNumberAt = 0x00;
    const int PressContentAt = 0x04;
    const int PressClosingAt = 0x08;
    const int PressOpeningAt = 0x0c;
    const int PressScreenAt = 0x10;
    const int PressPathAt = 0x20;
    const int PressPathBytes = 64;

    readonly MemoryMappedFile _file;
    readonly MemoryMappedViewAccessor _view;
    readonly MemoryMappedFile _pressFile;
    readonly MemoryMappedViewAccessor _press;
    readonly EventWaitHandle _pressed;
    readonly RegisteredWaitHandle _wait;
    readonly Func<TabPage> _compose;
    readonly Action<TabPress> _onPress;
    readonly Action _onClose;
    readonly Action _onOpen;
    readonly Logger _log;
    readonly object _lock = new();
    readonly System.Threading.Timer _timer;
    uint _sequence;
    uint _content;
    uint _answered;
    int _pressSeen;
    int _closingSeen;
    int _openingSeen;
    byte[] _last = Array.Empty<byte>();
    string _summary = "";
    bool _disposed;

    TabBlock(MemoryMappedFile file, MemoryMappedFile pressFile, EventWaitHandle pressed, Func<TabPage> compose, Action<TabPress> onPress, Action onClose, Action onOpen, Logger log)
    {
        _file = file;
        _view = file.CreateViewAccessor(0, Size);
        _pressFile = pressFile;
        _press = pressFile.CreateViewAccessor(0, PressSize);
        _pressed = pressed;
        _compose = compose;
        _onPress = onPress;
        _onClose = onClose;
        _onOpen = onOpen;
        _log = log;
        _sequence = _view.ReadUInt32(SequenceAt) & ~1u;
        _content = _view.ReadUInt32(ContentAt);
        _answered = _view.ReadUInt32(AnsweredAt);
        _pressSeen = _press.ReadInt32(PressNumberAt);
        _closingSeen = _press.ReadInt32(PressClosingAt);
        _openingSeen = _press.ReadInt32(PressOpeningAt);
        _wait = ThreadPool.RegisterWaitForSingleObject(_pressed, (_, _) => Pressed(), null, Timeout.Infinite, false);
        _timer = new System.Threading.Timer(_ => Write(), null, 0, 1000);
    }

    public static string Name(int standinPort) => $@"Local\OcarinaNotes.Tab.{standinPort}";

    public static string PressName(int standinPort) => $@"Local\OcarinaNotes.TabPress.{standinPort}";

    public static string PressedName(int standinPort) => $@"Local\OcarinaNotes.TabPressed.{standinPort}";

    public static TabBlock? Open(int standinPort, Func<TabPage> compose, Action<TabPress> onPress, Action onClose, Action onOpen, Logger log)
    {
        try
        {
            var file = MemoryMappedFile.CreateOrOpen(Name(standinPort), Size, MemoryMappedFileAccess.ReadWrite);
            var press = MemoryMappedFile.CreateOrOpen(PressName(standinPort), PressSize, MemoryMappedFileAccess.ReadWrite);
            var pressed = new EventWaitHandle(false, EventResetMode.AutoReset, PressedName(standinPort));
            log.Write($"Pause tab: the companion's page block {Name(standinPort)} and press block {PressName(standinPort)} are open");
            return new TabBlock(file, press, pressed, compose, onPress, onClose, onOpen, log);
        }
        catch (Exception e)
        {
            log.Write($"Pause tab: could not open the companion's blocks: {e.Message}");
            return null;
        }
    }

    public void Changed() => ThreadPool.QueueUserWorkItem(_ => Write());

    void Pressed()
    {
        int number, closing, opening;
        string path;
        uint content;
        TabScreen screen;
        lock (_lock)
        {
            if (_disposed)
                return;
            number = _press.ReadInt32(PressNumberAt);
            closing = _press.ReadInt32(PressClosingAt);
            opening = _press.ReadInt32(PressOpeningAt);
            content = _press.ReadUInt32(PressContentAt);
            screen = (TabScreen)_press.ReadUInt32(PressScreenAt);
            var bytes = new byte[PressPathBytes];
            _press.ReadArray(PressPathAt, bytes, 0, PressPathBytes);
            var end = Array.IndexOf(bytes, (byte)0);
            path = Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
        }
        if (opening != _openingSeen)
        {
            _openingSeen = opening;
            Guard("the page's opening", _onOpen);
        }
        if (number != _pressSeen)
        {
            _pressSeen = number;
            if (content != _content)
                _log.Write($"Pause tab: A on {path} was pressed against content {content}, not the page's {_content}; it is dropped");
            else
            {
                _log.Write($"Pause tab: A on {path} ({screen})");
                Guard($"the press on {path}", () => _onPress(new TabPress(number, path, content, screen)));
            }
            lock (_lock)
                _answered += 1;
        }
        if (closing != _closingSeen)
        {
            _closingSeen = closing;
            Guard("the page's closing", _onClose);
        }
        Write();
    }

    void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _log.Write($"Pause tab: {what} could not be answered: {e.Message}");
        }
    }

    void Write()
    {
        TabPage page;
        try
        {
            page = _compose();
        }
        catch (Exception e)
        {
            _log.Write($"Pause tab: the page could not be composed: {e.Message}");
            page = new TabPage(TabScreen.None, Array.Empty<TabOp>(), Array.Empty<TabFocus>(), "", "", "Ocarina Notes could not build this page");
        }
        var body = Body(page);
        lock (_lock)
        {
            if (_disposed)
                return;
            var changed = !body.AsSpan().SequenceEqual(_last);
            if (changed)
            {
                _last = body;
                _content += 1;
            }
            _sequence += 1;
            _view.Write(SequenceAt, _sequence);
            Thread.MemoryBarrier();
            _view.Write(HeartbeatAt, DateTime.UtcNow.ToFileTimeUtc());
            if (changed)
            {
                var ringBytes = new byte[RingBytes];
                Fit(page.RingPath, RingBytes - 1).CopyTo(ringBytes, 0);
                _view.WriteArray(RingAt, ringBytes, 0, RingBytes);
                _view.WriteArray(ScreenAt, body, 0, 4);
                _view.WriteArray(OpsAt, body, 4, 8);
                _view.WriteArray(IndicatorAt, body, 12, body.Length - 12);
                _view.Write(ContentAt, _content);
            }
            _view.Write(AnsweredAt, _answered);
            Thread.MemoryBarrier();
            _sequence += 1;
            _view.Write(SequenceAt, _sequence);
            var summary = $"{page.Screen}: {page.Ops.Count} writes, {page.Focus.Count} focus parts{(page.Ops.Count > MostOps ? $", {page.Ops.Count - MostOps} writes past the block's {MostOps} left out" : "")}";
            if (summary != _summary)
            {
                _summary = summary;
                _log.Write($"Pause tab: the page block holds {summary}");
            }
        }
    }

    static byte[] Body(TabPage page)
    {
        var ops = page.Ops.Take(MostOps).ToList();
        var focus = page.Focus.Take(MostFocus).ToList();
        var body = new byte[12 + (Size - IndicatorAt)];
        BitConverter.TryWriteBytes(body.AsSpan(0), (uint)page.Screen);
        BitConverter.TryWriteBytes(body.AsSpan(4), (uint)ops.Count);
        BitConverter.TryWriteBytes(body.AsSpan(8), (uint)focus.Count);
        var at = 12 - IndicatorAt;
        Text(body, at + IndicatorAt, page.Indicator, IndicatorBytes);
        Text(body, at + TitleAt, page.TitlePath, PathBytes);
        Text(body, at + LineAt, page.LinePath, PathBytes);
        for (var i = 0; i < ops.Count; i++)
        {
            var o = at + (i < FirstOps ? OpAt + i * OpSize : MoreOpsAt + (i - FirstOps) * OpSize);
            var op = ops[i];
            body[o] = (byte)op.Kind;
            body[o + 1] = (byte)op.Icon;
            var text = TabScreens.Encode(op.Text);
            if (text.Length > OpTextBytes - 1)
                text = Fit(op.Text, OpTextBytes - 1);
            BitConverter.TryWriteBytes(body.AsSpan(o + 2), (ushort)text.Length);
            BitConverter.TryWriteBytes(body.AsSpan(o + 4), op.X);
            BitConverter.TryWriteBytes(body.AsSpan(o + 8), op.Y);
            Text(body, o + OpPath, op.Path, OpPathBytes);
            text.CopyTo(body, o + OpText);
        }
        for (var i = 0; i < focus.Count; i++)
        {
            var o = at + FocusAt + i * FocusSize;
            var f = focus[i];
            BitConverter.TryWriteBytes(body.AsSpan(o), (f.Label.Length > 0 ? FocusActs : 0u) | (f.Ring is not null ? FocusRinged : 0u));
            if (f.Ring is { } r)
            {
                BitConverter.TryWriteBytes(body.AsSpan(o + FocusRing), r.X);
                BitConverter.TryWriteBytes(body.AsSpan(o + FocusRing + 4), r.Y);
            }
            Text(body, o + FocusPath, f.Path, FocusPathBytes);
            Text(body, o + FocusTitle, f.Title, FocusTitleBytes);
            Text(body, o + FocusLine, f.Line, FocusLineBytes);
            Text(body, o + FocusLabel, f.Label, FocusLabelBytes);
        }
        return body;
    }

    static void Text(byte[] into, int at, string text, int bytes) => Fit(text, bytes - 1).CopyTo(into, at);

    static byte[] Fit(string text, int most)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= most)
            return bytes;
        var end = most;
        while (end > 0 && (bytes[end] & 0xC0) == 0x80)
            end--;
        return bytes[..end];
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        _wait.Unregister(null);
        _pressed.Dispose();
        _timer.Dispose();
        _view.Dispose();
        _file.Dispose();
        _press.Dispose();
        _pressFile.Dispose();
    }
}
