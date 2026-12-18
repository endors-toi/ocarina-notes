using System.Runtime.InteropServices;

namespace OcarinaNotes;

public enum MediaKey
{
    PlayPause,
    Next,
    Previous
}

public sealed class MediaKeys : NativeWindow, IDisposable
{
    const int InputMessage = 0x00FF;
    const uint InputSink = 0x00000100;
    const uint Remove = 0x00000001;
    const uint InputCommand = 0x10000003;
    const uint KeyboardType = 1;
    const uint HidType = 2;
    const ushort ConsumerPage = 0x0C;
    const ushort ConsumerControl = 0x01;
    const ushort DesktopPage = 0x01;
    const ushort KeyboardUsage = 0x06;
    const ushort KeyUp = 0x01;
    static readonly IntPtr MessageOnly = new(-3);
    static readonly TimeSpan Twice = TimeSpan.FromMilliseconds(250);
    static readonly Dictionary<ushort, MediaKey> Usages = new() { [0xCD] = MediaKey.PlayPause, [0xB5] = MediaKey.Next, [0xB6] = MediaKey.Previous };
    static readonly Dictionary<ushort, MediaKey> Keys = new() { [0xB3] = MediaKey.PlayPause, [0xB0] = MediaKey.Next, [0xB1] = MediaKey.Previous };

    [StructLayout(LayoutKind.Sequential)]
    struct Device
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Header
    {
        public uint Type;
        public uint Size;
        public IntPtr Source;
        public IntPtr WParam;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);

    readonly Logger _log;
    readonly HashSet<ushort> _down = new();
    readonly Dictionary<MediaKey, DateTime> _last = new();
    ushort _held;
    bool _registered;

    public event Action<MediaKey>? Pressed;

    public MediaKeys(Logger log)
    {
        _log = log;
        try
        {
            CreateHandle(new CreateParams { Parent = MessageOnly });
            var devices = new[]
            {
                new Device { UsagePage = ConsumerPage, Usage = ConsumerControl, Flags = InputSink, Target = Handle },
                new Device { UsagePage = DesktopPage, Usage = KeyboardUsage, Flags = InputSink, Target = Handle }
            };
            _registered = RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<Device>());
            if (!_registered)
                log.Write($"Jukebox: the media keys could not be registered (Windows error {Marshal.GetLastWin32Error()}); they do nothing");
        }
        catch (Exception e)
        {
            log.Write($"Jukebox: the media keys could not be registered ({e.GetType().Name}: {e.Message}); they do nothing");
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == InputMessage)
        {
            try
            {
                Read(m.LParam);
            }
            catch (Exception e)
            {
                _log.Write($"Jukebox: a media key could not be read: {e.GetType().Name}: {e.Message}");
            }
        }
        base.WndProc(ref m);
    }

    void Read(IntPtr input)
    {
        var headerSize = (uint)Marshal.SizeOf<Header>();
        uint size = 0;
        GetRawInputData(input, InputCommand, IntPtr.Zero, ref size, headerSize);
        if (size == 0 || size > 4096)
            return;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(input, InputCommand, buffer, ref size, headerSize) != size)
                return;
            var header = Marshal.PtrToStructure<Header>(buffer);
            var body = buffer + (int)headerSize;
            if (header.Type == KeyboardType)
            {
                var flags = (ushort)Marshal.ReadInt16(body, 2);
                var key = (ushort)Marshal.ReadInt16(body, 6);
                if (!Keys.TryGetValue(key, out var action))
                    return;
                if ((flags & KeyUp) != 0)
                    _down.Remove(key);
                else if (_down.Add(key))
                    Fire(action);
            }
            else if (header.Type == HidType)
            {
                var each = Marshal.ReadInt32(body);
                var count = Marshal.ReadInt32(body, 4);
                if (each <= 0 || count <= 0 || 8 + (long)each * count > size - headerSize)
                    return;
                var report = new byte[each];
                for (var r = 0; r < count; r++)
                {
                    Marshal.Copy(body + 8 + r * each, report, 0, each);
                    ushort found = 0;
                    for (var i = 1; i + 1 < report.Length && found == 0; i++)
                    {
                        var usage = (ushort)(report[i] | report[i + 1] << 8);
                        if (Usages.ContainsKey(usage))
                            found = usage;
                    }
                    if (found != 0 && found != _held)
                        Fire(Usages[found]);
                    _held = found;
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    void Fire(MediaKey action)
    {
        var now = DateTime.UtcNow;
        if (_last.TryGetValue(action, out var last) && now - last < Twice)
            return;
        _last[action] = now;
        Pressed?.Invoke(action);
    }

    public void Dispose()
    {
        if (_registered)
        {
            var devices = new[]
            {
                new Device { UsagePage = ConsumerPage, Usage = ConsumerControl, Flags = Remove, Target = IntPtr.Zero },
                new Device { UsagePage = DesktopPage, Usage = KeyboardUsage, Flags = Remove, Target = IntPtr.Zero }
            };
            RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<Device>());
            _registered = false;
        }
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }
}
