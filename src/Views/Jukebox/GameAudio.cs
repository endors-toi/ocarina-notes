using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OcarinaNotes;

public enum GameMuteState
{
    NotRunning,
    Heard,
    MutedForMusic,
    MutedByPlayer
}

public sealed class GameAudio : IDisposable
{
    const int RenderFlow = 0;
    const int ActiveDevices = 1;
    const int AnyContext = 0x17;
    const int ReadAccess = 0;
    const ushort WideString = 31;

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig]
        int GetAudioSessionControl(IntPtr session, int flags, out IntPtr control);

        [PreserveSig]
        int GetSimpleAudioVolume(IntPtr session, int flags, out IntPtr volume);

        [PreserveSig]
        int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig]
        int GetState(out int state);

        [PreserveSig]
        int GetDisplayName(out IntPtr name);

        [PreserveSig]
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);

        [PreserveSig]
        int GetIconPath(out IntPtr path);

        [PreserveSig]
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);

        [PreserveSig]
        int GetGroupingParam(out Guid grouping);

        [PreserveSig]
        int SetGroupingParam(ref Guid grouping, ref Guid context);

        [PreserveSig]
        int RegisterAudioSessionNotification(IntPtr events);

        [PreserveSig]
        int UnregisterAudioSessionNotification(IntPtr events);

        [PreserveSig]
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetProcessId(out uint pid);

        [PreserveSig]
        int IsSystemSoundsSession();

        [PreserveSig]
        int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig]
        int SetMasterVolume(float level, ref Guid context);

        [PreserveSig]
        int GetMasterVolume(out float level);

        [PreserveSig]
        int SetMute(bool mute, ref Guid context);

        [PreserveSig]
        int GetMute(out bool mute);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int GetAt(uint index, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)]
        public ushort Type;

        [FieldOffset(8)]
        public IntPtr Pointer;
    }

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);

    sealed record Record(string Process, List<string> Sessions);

    enum Hold
    {
        Ours,
        Player,
        Released
    }

    static readonly PropertyKey FriendlyName = new() { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
    static Guid _context = new("5f1c3b5e-1d4a-4f7b-9d3c-0a6b2e8c4d71");

    readonly Config _config;
    readonly Logger _log;
    readonly Func<bool> _playing;
    readonly string _recordPath;
    readonly object _lock = new();
    readonly Dictionary<string, Hold> _held = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _ids = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _reported = new(StringComparer.Ordinal);
    readonly System.Threading.Timer _timer;
    Record? _restore;
    string? _process;
    volatile bool _closed;
    int _checking;
    GameMuteState _state = GameMuteState.NotRunning;

    public event Action? StateChanged;

    public GameAudio(Config config, Logger log, Func<bool> playing, string recordPath)
    {
        _config = config;
        _log = log;
        _playing = playing;
        _recordPath = recordPath;
        _restore = ReadRecord();
        if (_restore is not null)
            log.Write($"Jukebox: a mute of {_restore.Sessions.Count} game audio session(s) was left by an earlier run; it is undone as soon as the session is seen");
        _timer = new System.Threading.Timer(_ => Check(), null, TimeSpan.Zero, TimeSpan.FromSeconds(Math.Max(1, config.PollSeconds)));
    }

    public GameMuteState State => _state;

    public void Soon()
    {
        if (!_closed)
            Task.Run(Check);
    }

    void Check()
    {
        if (_closed || Interlocked.Exchange(ref _checking, 1) == 1)
            return;
        try
        {
            var port = _config.Selected;
            var pids = Process.GetProcessesByName(port.ProcessName).Select(p =>
            {
                using (p)
                    return (uint)p.Id;
            }).ToHashSet();
            var want = pids.Count > 0 && _playing() && _config.JukeboxMuteGame;
            var state = Walk(pids, want);
            if (state != _state)
            {
                _state = state;
                StateChanged?.Invoke();
            }
        }
        catch (Exception e)
        {
            Once("check:" + e.Message, $"Jukebox: the game's audio sessions could not be read ({e.GetType().Name}: {e.Message}); the music still plays");
        }
        finally
        {
            Interlocked.Exchange(ref _checking, 0);
        }
    }

    GameMuteState Walk(HashSet<uint> pids, bool mute)
    {
        lock (_lock)
        {
            var devices = (AudioOut.IMMDeviceEnumerator)new AudioOut.DeviceEnumerator();
            var walked = new List<string>();
            var muted = new List<string>();
            var restored = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var anyOurs = false;
            var anyPlayer = false;
            try
            {
                AudioOut.Check(devices.EnumAudioEndpoints(RenderFlow, ActiveDevices, out var collection), "EnumAudioEndpoints");
                try
                {
                    AudioOut.Check(collection.GetCount(out var count), "IMMDeviceCollection.GetCount");
                    for (uint d = 0; d < count; d++)
                    {
                        if (collection.Item(d, out var device) < 0)
                            continue;
                        try
                        {
                            walked.Add(Name(device));
                            var managerId = typeof(IAudioSessionManager2).GUID;
                            if (device.Activate(ref managerId, AnyContext, IntPtr.Zero, out var instance) < 0)
                                continue;
                            var manager = (IAudioSessionManager2)instance;
                            try
                            {
                                if (manager.GetSessionEnumerator(out var sessions) < 0)
                                    continue;
                                try
                                {
                                    sessions.GetCount(out var n);
                                    for (var i = 0; i < n; i++)
                                    {
                                        if (sessions.GetSession(i, out var session) < 0)
                                            continue;
                                        try
                                        {
                                            Visit(session, pids, mute, seen, muted, restored, ref anyOurs, ref anyPlayer);
                                        }
                                        finally
                                        {
                                            Marshal.ReleaseComObject(session);
                                        }
                                    }
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(sessions);
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(manager);
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(device);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(collection);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(devices);
            }
            var lost = false;
            foreach (var gone in _held.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                if (_held[gone] == Hold.Ours && _ids.TryGetValue(gone, out var id))
                {
                    _restore ??= new Record(_process ?? "", new List<string>());
                    if (!_restore.Sessions.Contains(id, StringComparer.OrdinalIgnoreCase))
                        _restore.Sessions.Add(id);
                    lost = true;
                }
                _held.Remove(gone);
                _ids.Remove(gone);
            }
            if (lost)
                WriteRecord();
            if (muted.Count > 0)
            {
                _log.Write($"Jukebox: the game is muted while the music plays: {muted.Count} session(s) of {_process} on {string.Join(", ", walked)}");
                WriteRecord();
            }
            if (restored.Count > 0)
            {
                _log.Write($"Jukebox: the game is heard again: {restored.Count} session(s) unmuted on {string.Join(", ", walked)}");
                if (!_held.ContainsValue(Hold.Ours))
                    WriteRecord();
            }
            if (pids.Count == 0)
                return GameMuteState.NotRunning;
            if (anyOurs)
                return GameMuteState.MutedForMusic;
            if (anyPlayer)
                return GameMuteState.MutedByPlayer;
            return GameMuteState.Heard;
        }
    }

    void Visit(IAudioSessionControl2 session, HashSet<uint> pids, bool mute, HashSet<string> seen, List<string> muted, List<string> restored, ref bool anyOurs, ref bool anyPlayer)
    {
        if (session.GetSessionIdentifier(out var id) < 0 || session.GetSessionInstanceIdentifier(out var instance) < 0)
            return;
        session.GetProcessId(out var pid);
        var volume = (ISimpleAudioVolume)session;
        if (volume.GetMute(out var isMuted) < 0)
            return;
        if (_restore is { } record && record.Sessions.Contains(id, StringComparer.OrdinalIgnoreCase) && !_held.ContainsKey(instance))
        {
            if (isMuted && volume.SetMute(false, ref _context) >= 0)
            {
                restored.Add(id);
                isMuted = false;
            }
            record.Sessions.RemoveAll(s => string.Equals(s, id, StringComparison.OrdinalIgnoreCase));
            if (record.Sessions.Count == 0)
            {
                _restore = null;
                WriteRecord();
            }
        }
        if (!pids.Contains(pid))
            return;
        seen.Add(instance);
        _process ??= ProcessPath(pid);
        var hold = _held.TryGetValue(instance, out var h) ? h : (Hold?)null;
        if (hold is null && isMuted)
        {
            _held[instance] = Hold.Player;
            hold = Hold.Player;
        }
        if (mute)
        {
            if (hold is null && !isMuted && volume.SetMute(true, ref _context) >= 0)
            {
                _held[instance] = Hold.Ours;
                _ids[instance] = id;
                muted.Add(id);
                hold = Hold.Ours;
                isMuted = true;
            }
            else if (hold == Hold.Ours && !isMuted)
            {
                _held[instance] = Hold.Released;
                hold = Hold.Released;
            }
        }
        else if (hold == Hold.Ours)
        {
            if (isMuted && volume.SetMute(false, ref _context) >= 0)
                restored.Add(id);
            _held.Remove(instance);
            _ids.Remove(instance);
            hold = null;
            isMuted = false;
        }
        else if (hold == Hold.Released || hold == Hold.Player && !isMuted)
        {
            _held.Remove(instance);
            hold = null;
        }
        if (hold == Hold.Ours)
            anyOurs = true;
        else if (hold == Hold.Player)
            anyPlayer = true;
    }

    static string Name(AudioOut.IMMDevice device)
    {
        try
        {
            if (device.OpenPropertyStore(ReadAccess, out var raw) >= 0 && raw != IntPtr.Zero)
            {
                var store = (IPropertyStore)Marshal.GetObjectForIUnknown(raw);
                Marshal.Release(raw);
                try
                {
                    var key = FriendlyName;
                    if (store.GetValue(ref key, out var value) >= 0)
                        try
                        {
                            if (value.Type == WideString && value.Pointer != IntPtr.Zero)
                                return Marshal.PtrToStringUni(value.Pointer) ?? "a device";
                        }
                        finally
                        {
                            PropVariantClear(ref value);
                        }
                }
                finally
                {
                    Marshal.ReleaseComObject(store);
                }
            }
            return device.GetId(out var id) >= 0 ? id : "a device";
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            return "a device";
        }
    }

    static string ProcessPath(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.MainModule?.FileName ?? process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return $"process {pid}";
        }
    }

    Record? ReadRecord()
    {
        try
        {
            if (!File.Exists(_recordPath))
                return null;
            var record = JsonSerializer.Deserialize<Record>(File.ReadAllText(_recordPath));
            return record is { Sessions.Count: > 0 } ? record : null;
        }
        catch (Exception e)
        {
            _log.Write($"Jukebox: the mute record could not be read ({e.Message}); it is ignored");
            return null;
        }
    }

    void WriteRecord()
    {
        try
        {
            var sessions = _ids.Where(i => _held.TryGetValue(i.Key, out var h) && h == Hold.Ours).Select(i => i.Value).Concat(_restore?.Sessions ?? new List<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (sessions.Count == 0)
            {
                if (File.Exists(_recordPath))
                    File.Delete(_recordPath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_recordPath)!);
            File.WriteAllText(_recordPath, JsonSerializer.Serialize(new Record(_process ?? _restore?.Process ?? "", sessions)));
        }
        catch (Exception e)
        {
            Once("record:" + e.Message, $"Jukebox: the mute record could not be written ({e.Message}); the music still plays");
        }
    }

    void Once(string key, string message)
    {
        lock (_reported)
            if (!_reported.Add(key))
                return;
        _log.Write(message);
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        _timer.Dispose();
        try
        {
            SpinWait.SpinUntil(() => Volatile.Read(ref _checking) == 0, TimeSpan.FromSeconds(2));
            var pids = Process.GetProcessesByName(_config.Selected.ProcessName).Select(p =>
            {
                using (p)
                    return (uint)p.Id;
            }).ToHashSet();
            Walk(pids, false);
        }
        catch (Exception e)
        {
            _log.Write($"Jukebox: the game's audio could not be unmuted at quit ({e.GetType().Name}: {e.Message}); it is undone at the next start");
        }
    }
}
