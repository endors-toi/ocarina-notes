using System.Runtime.InteropServices;

namespace OcarinaNotes;

public interface IAudioSource
{
    bool Busy { get; }

    bool Mix(float[] mix, int frames);

    void Failed();
}

public sealed class AudioOut : IDisposable
{
    public const int Rate = 48000;
    public const int Channels = 2;
    const long BufferHns = 400000;
    const int Ahead = Rate * 20 / 1000;
    const int Linger = Rate * 3;
    const int RenderFlow = 0;
    const int MultimediaRole = 1;
    const int SharedMode = 0;
    const uint EventCallback = 0x00040000;
    const uint AutoConvert = 0x80000000;
    const uint DefaultQuality = 0x08000000;
    const int AnyContext = 0x17;
    const ushort FloatTag = 3;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint BytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Extra;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class DeviceEnumerator
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);

        [PreserveSig]
        int OpenPropertyStore(int access, out IntPtr store);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int mode, uint flags, long duration, long periodicity, ref WaveFormat format, IntPtr session);

        [PreserveSig]
        int GetBufferSize(out uint frames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint frames);

        [PreserveSig]
        int IsFormatSupported(int mode, IntPtr format, out IntPtr closest);

        [PreserveSig]
        int GetMixFormat(out IntPtr format);

        [PreserveSig]
        int GetDevicePeriod(out long period, out long minimum);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr handle);

        [PreserveSig]
        int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig]
        int GetBuffer(uint frames, out IntPtr data);

        [PreserveSig]
        int ReleaseBuffer(uint frames, uint flags);
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref int index);

    [DllImport("avrt.dll")]
    static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);

    internal static void Check(int result, string what)
    {
        if (result < 0)
            throw new COMException($"{what} returned 0x{result:X8}", result);
    }

    sealed class Output : IDisposable
    {
        public Output(string id, IAudioClient client, IAudioRenderClient render, int frames)
        {
            Id = id;
            Client = client;
            Render = render;
            Frames = frames;
        }

        public string Id { get; }
        public IAudioClient Client { get; }
        public IAudioRenderClient Render { get; }
        public int Frames { get; }

        public void Dispose()
        {
            Client.Stop();
            Marshal.ReleaseComObject(Render);
            Marshal.ReleaseComObject(Client);
        }
    }

    readonly Logger _log;
    readonly string _name;
    readonly Func<string, string> _failure;
    readonly IAudioSource _source;
    readonly object _lock = new();
    readonly AutoResetEvent _wake = new(false);
    readonly AutoResetEvent _ready = new(false);
    string? _reported;
    Thread? _thread;
    volatile bool _closing;
    float[] _mix = Array.Empty<float>();

    public AudioOut(Logger log, string name, Func<string, string> failure, IAudioSource source)
    {
        _log = log;
        _name = name;
        _failure = failure;
        _source = source;
    }

    public bool Open()
    {
        lock (_lock)
        {
            if (_closing)
                return false;
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = _name, Priority = ThreadPriority.Highest };
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }
            return true;
        }
    }

    public void Wake() => _wake.Set();

    public static bool MixAll<T>(List<T> voices, float[] mix, int frames, Func<T, float[], int, bool> one)
    {
        var silent = voices.Count == 0;
        for (var v = voices.Count - 1; v >= 0; v--)
            if (!one(voices[v], mix, frames))
                voices.RemoveAt(v);
        return silent;
    }

    void Run()
    {
        var index = 0;
        var task = IntPtr.Zero;
        try
        {
            task = AvSetMmThreadCharacteristicsW("Pro Audio", ref index);
        }
        catch (Exception)
        {
        }
        IMMDeviceEnumerator? devices = null;
        Output? output = null;
        try
        {
            while (!_closing)
            {
                if (!_source.Busy)
                {
                    _wake.WaitOne();
                    continue;
                }
                try
                {
                    devices ??= (IMMDeviceEnumerator)new DeviceEnumerator();
                    output = Ready(devices, output);
                    Play(output);
                    _reported = null;
                }
                catch (Exception e)
                {
                    var why = e.Message;
                    if (why != _reported)
                        _log.Write(_failure(why));
                    _reported = why;
                    output?.Dispose();
                    output = null;
                    _source.Failed();
                }
            }
        }
        finally
        {
            output?.Dispose();
            if (devices is not null)
                Marshal.ReleaseComObject(devices);
            if (task != IntPtr.Zero)
                AvRevertMmThreadCharacteristics(task);
        }
    }

    Output Ready(IMMDeviceEnumerator devices, Output? output)
    {
        Check(devices.GetDefaultAudioEndpoint(RenderFlow, MultimediaRole, out var device), "GetDefaultAudioEndpoint");
        try
        {
            Check(device.GetId(out var id), "IMMDevice.GetId");
            if (output is not null && output.Id == id)
                return output;
            output?.Dispose();
            var clientId = typeof(IAudioClient).GUID;
            Check(device.Activate(ref clientId, AnyContext, IntPtr.Zero, out var instance), "IMMDevice.Activate");
            var client = (IAudioClient)instance;
            try
            {
                var format = new WaveFormat
                {
                    Tag = FloatTag,
                    Channels = Channels,
                    SamplesPerSec = Rate,
                    BytesPerSec = Rate * Channels * sizeof(float),
                    BlockAlign = Channels * sizeof(float),
                    BitsPerSample = 32,
                    Extra = 0
                };
                Check(client.Initialize(SharedMode, EventCallback | AutoConvert | DefaultQuality, BufferHns, 0, ref format, IntPtr.Zero), "IAudioClient.Initialize");
                Check(client.GetBufferSize(out var frames), "IAudioClient.GetBufferSize");
                Check(client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle()), "IAudioClient.SetEventHandle");
                var renderId = typeof(IAudioRenderClient).GUID;
                Check(client.GetService(ref renderId, out var service), "IAudioClient.GetService");
                return new Output(id, client, (IAudioRenderClient)service, (int)frames);
            }
            catch (Exception)
            {
                Marshal.ReleaseComObject(client);
                throw;
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    void Play(Output output)
    {
        Write(output);
        Check(output.Client.Start(), "IAudioClient.Start");
        try
        {
            var idle = 0;
            while (!_closing)
            {
                _ready.WaitOne(100);
                var (frames, silent) = Write(output);
                idle = silent ? idle + frames : 0;
                if (idle >= Linger)
                    return;
            }
        }
        finally
        {
            output.Client.Stop();
            output.Client.Reset();
        }
    }

    (int Frames, bool Silent) Write(Output output)
    {
        Check(output.Client.GetCurrentPadding(out var padding), "IAudioClient.GetCurrentPadding");
        var frames = Math.Min(Ahead, output.Frames) - (int)padding;
        if (frames <= 0)
            return (0, !_source.Busy);
        if (_mix.Length < frames * Channels)
            _mix = new float[frames * Channels];
        Array.Clear(_mix, 0, frames * Channels);
        var silent = _source.Mix(_mix, frames);
        for (var s = 0; s < frames * Channels; s++)
            _mix[s] = Math.Clamp(_mix[s], -1f, 1f);
        Check(output.Render.GetBuffer((uint)frames, out var data), "IAudioRenderClient.GetBuffer");
        Marshal.Copy(_mix, 0, data, frames * Channels);
        Check(output.Render.ReleaseBuffer((uint)frames, 0), "IAudioRenderClient.ReleaseBuffer");
        return (frames, silent);
    }

    public bool Dispose(TimeSpan wait)
    {
        if (_closing)
            return true;
        _closing = true;
        _wake.Set();
        _ready.Set();
        if (_thread is { } thread && !thread.Join(wait))
            return false;
        _wake.Dispose();
        _ready.Dispose();
        return true;
    }

    public void Dispose() => Dispose(TimeSpan.FromSeconds(2));
}
