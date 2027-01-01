using System.Globalization;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed record NoteBinding(OcarinaNote Note, IReadOnlyList<int> Keys, int Pad);

public sealed class OcarinaInput
{
    const int TriggerPast = 128;
    const int LeftTrigger = 15;
    const int RightTrigger = 16;
    const int FaceSouth = 0;
    const int StickDeadZone = 7849;
    const float StickFull = 0.8f * short.MaxValue;
    public const float BendMost = 2f;
    static readonly int[] MouseKeys = { 1, 2, 4, 5, 6 };
    static readonly (OcarinaNote Note, string Name, int[] Keys, int Pad)[] Defaults =
    {
        (OcarinaNote.L, "l", new[] { 81 }, 9),
        (OcarinaNote.R, "r", new[] { 82 }, 10),
        (OcarinaNote.A, "a", new[] { 69 }, 1),
        (OcarinaNote.X, "x", new[] { 32 }, 3),
        (OcarinaNote.Y, "y", Array.Empty<int>(), 2)
    };
    static readonly string[] Faces = { "a", "b", "x", "y" };
    static readonly (string Name, int Pad)[] AutoFaces = { ("a", 0), ("b", 1), ("x", 2), ("y", 3) };
    static readonly Dictionary<OcarinaNote, int> N64Keys = new()
    {
        [OcarinaNote.L] = (int)Keys.Space,
        [OcarinaNote.X] = (int)Keys.Up,
        [OcarinaNote.R] = (int)Keys.Down,
        [OcarinaNote.Y] = (int)Keys.Left,
        [OcarinaNote.A] = (int)Keys.Right
    };
    static readonly Dictionary<int, ushort> PadBits = new()
    {
        [0] = 0x1000,
        [1] = 0x2000,
        [2] = 0x4000,
        [3] = 0x8000,
        [4] = 0x0020,
        [6] = 0x0010,
        [7] = 0x0040,
        [8] = 0x0080,
        [9] = 0x0100,
        [10] = 0x0200,
        [11] = 0x0001,
        [12] = 0x0002,
        [13] = 0x0004,
        [14] = 0x0008
    };

    [StructLayout(LayoutKind.Sequential)]
    struct PadState
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftX;
        public short LeftY;
        public short RightX;
        public short RightY;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    static extern int XInputGetState(int user, out PadState state);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("winmm.dll")]
    static extern int timeBeginPeriod(int period);

    [DllImport("winmm.dll")]
    static extern int timeEndPeriod(int period);

    readonly Logger _log;
    bool _padFailed;
    bool _fineTimer;
    int _pad = -1;
    int _search;

    public OcarinaInput(Logger log) => _log = log;

    public IReadOnlyList<NoteBinding> Bindings { get; private set; } = Defaults.Select(d => new NoteBinding(d.Note, d.Keys, d.Pad)).ToList();

    public IReadOnlyList<int> UpKeys { get; private set; } = new[] { 87 };

    public IReadOnlyList<int> DownKeys { get; private set; } = new[] { 83 };

    public float Bend { get; private set; }

    public string Source { get; private set; } = "";

    public bool PadConnected => _pad >= 0;

    public void Read(PortPlace place, bool n64)
    {
        ReadOptions(place);
        if (!n64)
            return;
        Bindings = Bindings.Select(b => b with { Keys = new[] { N64Keys[b.Note] }, Pad = b.Note == OcarinaNote.R ? FaceSouth : b.Pad }).ToList();
        UpKeys = UpKeys.Where(k => !N64Keys.ContainsValue(k)).ToList();
        DownKeys = DownKeys.Where(k => !N64Keys.ContainsValue(k)).ToList();
    }

    const string Table = "lines/";

    static Dictionary<string, string> Lines(PortPlace place)
    {
        var read = PortOptions.Read(place.Options);
        if (place.Port.Family != PortFamily.Profile)
            return new Dictionary<string, string>(read, StringComparer.OrdinalIgnoreCase);
        var lines = read.Where(l => l.Key.StartsWith(Table, StringComparison.OrdinalIgnoreCase)).ToDictionary(l => l.Key[Table.Length..], l => l.Value, StringComparer.OrdinalIgnoreCase);
        var auto = read.TryGetValue("system/controls/layout_preset", out var preset)
            ? preset.Trim() is "5" || preset.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
            : !Faces.Any(f => lines.ContainsKey($"pad_{f}"));
        if (auto)
            foreach (var (name, pad) in AutoFaces)
                lines[$"pad_{name}"] = pad.ToString(CultureInfo.InvariantCulture);
        foreach (var (_, name, keys, pad) in Defaults)
        {
            if (lines.TryGetValue($"key_note_{name}", out var ownKey) && ownKey.Split(',').Any(k => k.Trim() is not ("0" or "")))
                lines[$"key_{name}"] = ownKey;
            if (lines.TryGetValue($"pad_note_{name}", out var ownPad) && !ownPad.TrimStart().StartsWith('-'))
                lines[$"pad_{name}"] = ownPad;
            lines.TryAdd($"key_{name}", keys.Length == 0 ? "0" : string.Join(',', keys));
            lines[$"pad_{name}"] = lines.TryGetValue($"pad_{name}", out var both) ? both.Split(',')[0].Trim() : pad.ToString(CultureInfo.InvariantCulture);
        }
        return lines;
    }

    void ReadOptions(PortPlace place)
    {
        var path = place.Options;
        try
        {
            var lines = Lines(place);
            var bindings = new List<NoteBinding>();
            foreach (var (note, name, _, _) in Defaults)
            {
                if (!lines.TryGetValue($"key_{name}", out var keyText) || !lines.TryGetValue($"pad_{name}", out var padText))
                    throw new InvalidDataException($"it holds no key_{name} or pad_{name}");
                var keys = new List<int>();
                foreach (var part in keyText.Split(','))
                {
                    if (!int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var key) || key < 0 || key > 0xFF)
                        throw new InvalidDataException($"key_{name}={keyText} is not two key codes");
                    if (key != 0 && !MouseKeys.Contains(key))
                        keys.Add(key);
                }
                if (!int.TryParse(padText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pad))
                    throw new InvalidDataException($"pad_{name}={padText} is not a button number");
                bindings.Add(new NoteBinding(note, keys, pad));
            }
            Bindings = bindings;
            UpKeys = MoveKeys(lines, "key_move_up", 87);
            DownKeys = MoveKeys(lines, "key_move_down", 83);
            Source = $"{place.Port.Name}'s options";
        }
        catch (Exception e)
        {
            Bindings = Defaults.Select(d => new NoteBinding(d.Note, d.Keys, d.Pad)).ToList();
            UpKeys = new[] { 87 };
            DownKeys = new[] { 83 };
            Source = "the default mapping";
            var why = e is FileNotFoundException or DirectoryNotFoundException ? "it is missing" : e.Message;
            _log.Write($"Play Ocarina: {path} could not be read ({why}); notes take the default mapping");
        }
    }

    static IReadOnlyList<int> MoveKeys(Dictionary<string, string> lines, string name, int fallback)
    {
        if (!lines.TryGetValue(name, out var text))
            return new[] { fallback };
        var keys = new List<int>();
        foreach (var part in text.Split(','))
            if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var key) && key > 0 && key <= 0xFF && !MouseKeys.Contains(key))
                keys.Add(key);
        return keys;
    }

    public string Describe()
    {
        var parts = new List<string>();
        foreach (var binding in Bindings)
            if (binding.Keys.Count > 0)
                parts.Add($"[{string.Join("/", binding.Keys.Select(Glyph))}]");
        var bend = UpKeys.Concat(DownKeys).Select(Glyph).ToList();
        if (bend.Count > 0)
            parts.Add($"[{string.Join("/", bend)}]");
        return string.Join(" ", parts);
    }

    public static string Glyph(int key) => ((Keys)key) switch
    {
        Keys.Up => "↑",
        Keys.Down => "↓",
        Keys.Left => "←",
        Keys.Right => "→",
        Keys.Space => "Space",
        _ => KeyName(key)
    };

    public static string KeyName(int key)
    {
        var name = ((Keys)key).ToString();
        return name switch
        {
            "Space" => "Space",
            _ when name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1]) => name[1..],
            _ => name
        };
    }

    public int Poll(Control owner, bool keysAllowed)
    {
        var held = 0;
        Bend = 0;
        var form = owner.FindForm();
        if (form is null || !form.IsHandleCreated || GetForegroundWindow() != form.Handle)
            return 0;
        var keyBend = 0f;
        if (keysAllowed)
        {
            foreach (var binding in Bindings)
                foreach (var key in binding.Keys)
                    if ((GetAsyncKeyState(key) & 0x8000) != 0)
                        held |= NoteTable.Mask(binding.Note);
            if (UpKeys.Any(Down))
                keyBend += BendMost;
            if (DownKeys.Any(Down))
                keyBend -= BendMost;
        }
        var stickBend = 0f;
        if (ReadPad() is { } pad)
        {
            foreach (var binding in Bindings)
                if (Pressed(pad, binding.Pad))
                    held |= NoteTable.Mask(binding.Note);
            stickBend = StickBend(pad.LeftY);
        }
        Bend = stickBend != 0 ? stickBend : keyBend;
        return held;
    }

    static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    static float StickBend(short y)
    {
        var reach = Math.Abs((float)y);
        if (reach <= StickDeadZone)
            return 0;
        return Math.Sign(y) * BendMost * Math.Min(1, (reach - StickDeadZone) / (StickFull - StickDeadZone));
    }

    public bool IsMapped(Keys key) => Bindings.Any(b => b.Keys.Contains((int)key));

    static bool Pressed(PadState pad, int index) => index switch
    {
        LeftTrigger => pad.LeftTrigger >= TriggerPast,
        RightTrigger => pad.RightTrigger >= TriggerPast,
        _ => PadBits.TryGetValue(index, out var bit) && (pad.Buttons & bit) != 0
    };

    PadState? ReadPad()
    {
        if (_padFailed)
            return null;
        try
        {
            if (_pad >= 0)
            {
                if (XInputGetState(_pad, out var state) == 0)
                    return state;
                _pad = -1;
            }
            if (_search++ % 60 != 0)
                return null;
            for (var user = 0; user < 4; user++)
                if (XInputGetState(user, out var state) == 0)
                {
                    _pad = user;
                    return state;
                }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            _padFailed = true;
            _log.Write($"Play Ocarina: XInput could not be loaded ({e.Message}); the controller is not read");
        }
        return null;
    }

    public void Release()
    {
        _pad = -1;
        _search = 0;
        FineTimer(false);
    }

    public void FineTimer(bool on)
    {
        if (on == _fineTimer)
            return;
        _fineTimer = on;
        if (on)
            timeBeginPeriod(1);
        else
            timeEndPeriod(1);
    }
}
