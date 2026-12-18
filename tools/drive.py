import ctypes
import ctypes.wintypes as wt
import glob
import json
import os
import struct
import subprocess
import sys
import time

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageGrab

user32 = ctypes.WinDLL("user32", use_last_error=True)
kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
kernel32.OpenProcess.restype = wt.HANDLE
kernel32.QueryFullProcessImageNameW.argtypes = [wt.HANDLE, wt.DWORD, wt.LPWSTR, ctypes.POINTER(wt.DWORD)]
kernel32.CloseHandle.argtypes = [wt.HANDLE]
kernel32.CreateFileMappingW.restype = wt.HANDLE
kernel32.CreateFileMappingW.argtypes = [wt.HANDLE, ctypes.c_void_p, wt.DWORD, wt.DWORD, wt.DWORD, wt.LPCWSTR]
kernel32.MapViewOfFile.restype = ctypes.c_void_p
kernel32.MapViewOfFile.argtypes = [wt.HANDLE, wt.DWORD, wt.DWORD, wt.DWORD, ctypes.c_size_t]
kernel32.OpenEventW.restype = wt.HANDLE
kernel32.OpenEventW.argtypes = [wt.DWORD, wt.BOOL, wt.LPCWSTR]
kernel32.SetEvent.argtypes = [wt.HANDLE]
kernel32.ReadProcessMemory.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
kernel32.GetProcAddress.restype = ctypes.c_void_p
kernel32.GetProcAddress.argtypes = [wt.HMODULE, ctypes.c_char_p]
kernel32.LoadLibraryW.restype = wt.HMODULE
kernel32.TerminateProcess.argtypes = [wt.HANDLE, wt.UINT]
user32.GetWindowRect.argtypes = [wt.HWND, ctypes.POINTER(wt.RECT)]
ctypes.windll.shcore.SetProcessDpiAwareness(2)

KEYEVENTF_KEYUP = 0x0002
KEYEVENTF_SCANCODE = 0x0008
INPUT_KEYBOARD = 1
INPUT_MOUSE = 0
MOUSEEVENTF_LEFTDOWN = 0x0002
MOUSEEVENTF_LEFTUP = 0x0004
MOUSEEVENTF_RIGHTDOWN = 0x0008
MOUSEEVENTF_RIGHTUP = 0x0010
MOUSEEVENTF_MIDDLEDOWN = 0x0020
MOUSEEVENTF_MIDDLEUP = 0x0040
MOUSEEVENTF_WHEEL = 0x0800
MOUSE_BUTTONS = {
    1: (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
    2: (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
    4: (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
}
MOUSE_SPOT = (0.5, 0.97)
OPTIONS = "triforce_options.ini"


class KEYBDINPUT(ctypes.Structure):
    _fields_ = [("wVk", wt.WORD), ("wScan", wt.WORD), ("dwFlags", wt.DWORD), ("time", wt.DWORD), ("dwExtraInfo", ctypes.c_size_t)]


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", wt.LONG), ("dy", wt.LONG), ("mouseData", wt.DWORD), ("dwFlags", wt.DWORD), ("time", wt.DWORD), ("dwExtraInfo", ctypes.c_size_t)]


class _U(ctypes.Union):
    _fields_ = [("ki", KEYBDINPUT), ("mi", MOUSEINPUT), ("pad", ctypes.c_byte * 32)]


class INPUT(ctypes.Structure):
    _fields_ = [("type", wt.DWORD), ("u", _U)]


NAMES = {
    "minus": 0x4D, "plus": 0x09, "a": 0x45, "b": 0x10, "x": 0x20, "y": 0x01, "l": 0x51, "r": 0x52,
    "zl": 0x5A, "zr": 0x58, "dleft": 0x31, "dup": 0x32, "dright": 0x33, "ddown": 0x34,
    "up": 0x57, "down": 0x53, "left": 0x41, "right": 0x44, "enter": 0x0D, "esc": 0x1B,
}

OPTION_NAMES = {
    "a": "a", "b": "b", "x": "x", "y": "y", "l": "l", "r": "r", "zl": "zl", "zr": "zr",
    "plus": "plus", "minus": "minus", "ls": "ls", "rs": "rs",
    "dleft": "left", "dup": "up", "dright": "right", "ddown": "down",
    "up": "move_up", "down": "move_down", "left": "move_left", "right": "move_right",
    "camup": "cam_up", "camdown": "cam_down", "camleft": "cam_left", "camright": "cam_right",
}

EXTENDED = {0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22}


def send(inputs):
    arr = (INPUT * len(inputs))(*inputs)
    n = user32.SendInput(len(inputs), arr, ctypes.sizeof(INPUT))
    if n != len(inputs):
        raise OSError(f"SendInput sent {n} of {len(inputs)}: {ctypes.get_last_error()}")


def key(vk, up):
    scan = user32.MapVirtualKeyW(vk, 0)
    flags = KEYEVENTF_SCANCODE | (KEYEVENTF_KEYUP if up else 0) | (1 if vk in EXTENDED else 0)
    i = INPUT(type=INPUT_KEYBOARD)
    i.u.ki = KEYBDINPUT(vk, scan, flags, 0, 0)
    return i


def mouse(flags, data=0):
    i = INPUT(type=INPUT_MOUSE)
    i.u.mi = MOUSEINPUT(0, 0, ctypes.c_uint32(data & 0xFFFFFFFF).value, flags, 0, 0)
    return i


def image_path(pid):
    h = kernel32.OpenProcess(0x1000, False, pid)
    if not h:
        return ""
    try:
        b = ctypes.create_unicode_buffer(1024)
        n = wt.DWORD(len(b))
        if not kernel32.QueryFullProcessImageNameW(h, 0, b, ctypes.byref(n)):
            return ""
        return b.value
    finally:
        kernel32.CloseHandle(h)


def image(pid):
    return image_path(pid).rsplit("\\", 1)[-1]


def windows():
    out = []
    proc = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)

    def cb(h, _):
        if user32.IsWindowVisible(h):
            n = user32.GetWindowTextLengthW(h)
            if n:
                b = ctypes.create_unicode_buffer(n + 1)
                user32.GetWindowTextW(h, b, n + 1)
                pid = wt.DWORD()
                user32.GetWindowThreadProcessId(h, ctypes.byref(pid))
                out.append((h, b.value, pid.value))
        return True

    user32.EnumWindows(proc(cb), 0)
    return out


def own(title, pid):
    stem = image(pid).lower().removesuffix(".exe")
    return stem == title.lower().replace(" ", "")


def find(title):
    found = windows()
    exact = [(h, pid) for h, t, pid in found if t == title]
    for h, pid in exact:
        if own(title, pid):
            return h
    if exact:
        return exact[0][0]
    for h, t, pid in found:
        if title.lower() in t.lower():
            return h
    raise SystemExit(f"no window titled like {title!r}")


def mapping(h):
    names = dict(NAMES)
    pid = wt.DWORD()
    user32.GetWindowThreadProcessId(h, ctypes.byref(pid))
    path = os.path.join(os.path.dirname(image_path(pid.value)), OPTIONS)
    if not os.path.exists(path):
        return names
    keys = {}
    for line in open(path, encoding="utf-8", errors="replace"):
        name, _, value = line.strip().partition("=")
        first = value.split(",")[0].strip()
        if name.startswith("key_") and first.isdigit() and int(first):
            keys[name[4:]] = int(first)
    for short, option in OPTION_NAMES.items():
        if option in keys:
            names[short] = keys[option]
    return names


def clear(h):
    n = user32.GetWindowTextLengthW(h)
    b = ctypes.create_unicode_buffer(n + 1)
    user32.GetWindowTextW(h, b, n + 1)
    owner = user32.GetWindow(h, 4)
    for other, t, _ in windows():
        if other != h and other != owner and t == b.value and not user32.IsIconic(other):
            user32.ShowWindow(other, 6)


def client_rect(h):
    r = wt.RECT()
    user32.GetClientRect(h, ctypes.byref(r))
    p = wt.POINT(0, 0)
    user32.ClientToScreen(h, ctypes.byref(p))
    return p.x, p.y, p.x + r.right, p.y + r.bottom


def focus(h, strict=True):
    clear(h)
    if user32.IsIconic(h):
        user32.ShowWindow(h, 9)
    if user32.GetForegroundWindow() != h:
        send([key(0x12, False), key(0x12, True)])
        user32.SetForegroundWindow(h)
        time.sleep(0.4)
    if strict and user32.GetForegroundWindow() != h:
        raise SystemExit("could not bring the window to the front")


def shot(h, path, width, crop=None):
    x0, y0, x1, y1 = client_rect(h)
    img = ImageGrab.grab(bbox=(x0, y0, x1, y1), all_screens=True)
    if crop:
        fx0, fy0, fx1, fy1 = (float(v) for v in crop.split(","))
        img = img.crop((round(fx0 * img.width), round(fy0 * img.height), round(fx1 * img.width), round(fy1 * img.height)))
    if width and img.width > width:
        img = img.resize((width, round(img.height * width / img.width)))
    img.save(path)
    print(f"{path} {x1 - x0}x{y1 - y0} -> {img.width}x{img.height}")


def point(h, fx, fy):
    x0, y0, x1, y1 = client_rect(h)
    x = x0 + round(fx * (x1 - x0))
    y = y0 + round(fy * (y1 - y0))
    user32.SetCursorPos(x, y)
    time.sleep(0.1)
    return x, y


def press(h, seq, hold):
    names = mapping(h)
    for tok in seq:
        if tok.startswith("wait:"):
            time.sleep(int(tok[5:]) / 1000)
            continue
        name, _, ms = tok.partition("*")
        vk = names.get(name.lower()) or int(name, 0)
        held = (int(ms) if ms else hold) / 1000
        if vk in MOUSE_BUTTONS:
            down, up = MOUSE_BUTTONS[vk]
            point(h, *MOUSE_SPOT)
            send([mouse(down)])
            time.sleep(held)
            send([mouse(up)])
        else:
            send([key(vk, False)])
            time.sleep(held)
            send([key(vk, True)])
        time.sleep(0.25)


def click(h, fx, fy):
    x, y = point(h, fx, fy)
    send([mouse(MOUSEEVENTF_LEFTDOWN)])
    time.sleep(0.08)
    send([mouse(MOUSEEVENTF_LEFTUP)])
    print(f"clicked {x},{y}")


DRAG_BUTTONS = {
    "left": (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
    "right": (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
    "middle": (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
}


def drag(h, args):
    button = "left"
    numbers = []
    for a in args:
        if a.lower() in DRAG_BUTTONS:
            button = a.lower()
        else:
            numbers.append(a)
    if len(numbers) < 5 or (len(numbers) - 5) % 3:
        raise SystemExit("drag takes fx0 fy0 fx1 fy1 ms, then any further fx fy ms legs, and an optional button")
    legs = [(float(numbers[2]), float(numbers[3]), int(numbers[4]))]
    for i in range(5, len(numbers), 3):
        legs.append((float(numbers[i]), float(numbers[i + 1]), int(numbers[i + 2])))
    down, up = DRAG_BUTTONS[button]
    x0, y0, x1, y1 = client_rect(h)
    fx, fy = float(numbers[0]), float(numbers[1])
    point(h, fx, fy)
    send([mouse(down)])
    time.sleep(0.08)
    try:
        for tx, ty, ms in legs:
            steps = max(1, round(ms / 8))
            start = time.perf_counter()
            for k in range(1, steps + 1):
                t = k / steps
                user32.SetCursorPos(x0 + round((fx + (tx - fx) * t) * (x1 - x0)), y0 + round((fy + (ty - fy) * t) * (y1 - y0)))
                wait = start + ms / 1000 * t - time.perf_counter()
                if wait > 0:
                    time.sleep(wait)
            fx, fy = tx, ty
    finally:
        time.sleep(0.05)
        send([mouse(up)])
    print(f"dragged {button} through {len(legs)} leg(s) to {fx:.3f},{fy:.3f}")


def wheel(h, fx, fy, notches):
    point(h, fx, fy)
    for _ in range(abs(notches)):
        send([mouse(MOUSEEVENTF_WHEEL, -120 if notches > 0 else 120)])
        time.sleep(0.05)


def stack(out, paths):
    images = [Image.open(p).convert("RGB") for p in paths]
    sheet = Image.new("RGB", (max(i.width for i in images), sum(i.height for i in images)))
    y = 0
    for i in images:
        sheet.paste(i, (0, y))
        y += i.height
    sheet.save(out)
    print(f"{out} {sheet.width}x{sheet.height}")


TESTPAD = "Local\\OcarinaNotes.TestPad"
TESTTAB = "Local\\OcarinaNotes.TestTab"
SHOW_JOURNAL = "Local\\OcarinaNotes.Show"
PAD_SIZE = 32
TAB_SIZE = 4096
PAD_BUTTONS = {
    "dup": 0x1, "ddown": 0x2, "dleft": 0x4, "dright": 0x8, "plus": 0x10, "minus": 0x20, "ls": 0x40, "rs": 0x80,
    "l": 0x100, "r": 0x200, "b": 0x1000, "a": 0x2000, "y": 0x4000, "x": 0x8000,
}
PAD_TRIGGERS = {"zl": 16, "zr": 17}
PAD_STICKS = {
    "up": (22, 32767), "down": (22, -32768), "left": (20, -32768), "right": (20, 32767),
    "camup": (26, 32767), "camdown": (26, -32768), "camleft": (24, -32768), "camright": (24, 32767),
}
COMMANDS = {"text": 1, "show": 2, "hide": 3, "move": 4, "frame": 5, "guides": 6, "probe": 7, "icon": 8, "undo": 9, "reset": 10, "state": 11, "alpha": 12, "scale": 13, "turn": 14}
RESULTS = {0: "done", -1: "not on the page", -2: "pane not found", -3: "not the kind the command needs", -4: "unknown command",
           -5: "not built yet", -6: "faulted", -7: "the journal or the test pool is full"}
GUIDE_BUTTONS = {"none": 0, "a": 1, "b": 2, "x": 3, "y": 4, "l": 5, "zl": 6, "r": 7, "zr": 8, "plus": 9, "minus": 10}
GUIDE_LABELS = {"back": 0, "select": 1, "mapmove": 2, "zoom": 3, "fullscreen": 4, "worldmap": 5, "currentmap": 6,
                "rotate": 7, "challengemenu": 8, "setitem": 9, "equip": 10}
ACTIONS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "drive-actions.json")


class Block:
    def __init__(self, name, size):
        self.handle = kernel32.CreateFileMappingW(wt.HANDLE(-1), None, 4, 0, size, name)
        if not self.handle:
            raise SystemExit(f"cannot create {name}: {ctypes.get_last_error()}")
        self.address = kernel32.MapViewOfFile(self.handle, 0xF001F, 0, 0, size)
        if not self.address:
            raise SystemExit(f"cannot map {name}: {ctypes.get_last_error()}")
        self.size = size
        self.data = (ctypes.c_ubyte * size).from_address(self.address)

    def get(self, fmt, at):
        return struct.unpack_from(fmt, self.data, at)[0]

    def put(self, fmt, at, *values):
        struct.pack_into(fmt, self.data, at, *values)

    def bytes(self, at, n):
        return bytes(self.data[at:at + n])

    def write(self, at, raw, room):
        raw = raw[:room - 1]
        ctypes.memmove(self.address + at, raw + b"\0" * (room - len(raw)), room)

    def opened(self, seconds):
        end = time.time() + seconds
        while time.time() < end:
            if self.get("<I", 0) == 1:
                return True
            time.sleep(0.05)
        return self.get("<I", 0) == 1


_blocks = {}


def block(name, size):
    if name not in _blocks:
        _blocks[name] = Block(name, size)
    return _blocks[name]


def pad_block(wait=5):
    b = block(TESTPAD, PAD_SIZE)
    if not b.opened(wait):
        raise SystemExit("the proxy has not opened the virtual pad: test_controls=1 in the install's ocarina_notes\\ocarina_notes.ini, "
                         "HOS_NO_SDL=1 in triforce_env.txt, and a save loaded?")
    b.put("<I", 4, 1)
    return b


def pad_state(b, buttons, triggers, sticks):
    b.put("<I", 8, buttons)
    b.put("<BB", 16, *triggers)
    b.put("<hhhh", 20, *sticks)
    b.put("<I", 12, (b.get("<I", 12) + 1) & 0xFFFFFFFF)


def pad(seq, hold=120):
    b = pad_block()
    for tok in seq:
        if tok.startswith("wait:"):
            time.sleep(int(tok[5:]) / 1000)
            continue
        names, _, ms = tok.partition("*")
        buttons, triggers, sticks = 0, [0, 0], [0, 0, 0, 0]
        for name in names.lower().split("+"):
            if name in PAD_BUTTONS:
                buttons |= PAD_BUTTONS[name]
            elif name in PAD_TRIGGERS:
                triggers[PAD_TRIGGERS[name] - 16] = 255
            elif name in PAD_STICKS:
                at, value = PAD_STICKS[name]
                sticks[(at - 20) // 2] = value
            else:
                raise SystemExit(f"no pad button named {name!r}")
        pad_state(b, buttons, triggers, sticks)
        time.sleep((int(ms) if ms else hold) / 1000)
        pad_state(b, 0, [0, 0], [0, 0, 0, 0])
        time.sleep(0.25)


def encode(text):
    out = bytearray()
    i = 0
    while i < len(text):
        c = text[i]
        if c == "\\" and i + 1 < len(text):
            n = text[i + 1]
            if n == "u":
                out += chr(int(text[i + 2:i + 6], 16)).encode("utf-8")
                i += 6
                continue
            if n == "x":
                out.append(int(text[i + 2:i + 4], 16))
                i += 4
                continue
            out += {"n": b"\n", "\\": b"\\", "{": b"{"}.get(n, n.encode("utf-8"))
            i += 2
            continue
        if c == "{":
            end = text.index("}", i)
            kind, _, value = text[i + 1:end].partition(":")
            if kind == "colour":
                out += b"\x0e\x00\x00\x03\x00\x02\x00" + struct.pack("<H", 0xFFFF if value == "off" else int(value))
            elif kind == "size":
                out += b"\x0e\x00\x00\x02\x00\x02\x00" + struct.pack("<H", int(value))
            elif kind == "raw":
                out += bytes.fromhex(value)
            else:
                raise SystemExit(f"no text tag named {kind!r}")
            i = end + 1
            continue
        out += c.encode("utf-8")
        i += 1
    return bytes(out)


def root_of(text):
    t = text.lower()
    if t == "page":
        return 0
    if t == "info":
        return 1
    if t == "overlay":
        return 9
    if t.startswith("entry"):
        return 2 + int(t[5:])
    return int(t)


def guide_spec(token):
    parts = token.split(":", 2)
    button = GUIDE_BUTTONS.get(parts[0].lower(), None)
    button = int(parts[0]) if button is None else button
    label = GUIDE_LABELS.get(parts[1].lower(), None) if len(parts) > 1 else 0
    label = int(parts[1]) if label is None else label
    return f"{button},{label}" + (f",{parts[2]}" if len(parts) > 2 else "")


def tab(args, wait=2.0):
    if not args or args[0] not in COMMANDS:
        raise SystemExit(f"tab commands: {' '.join(COMMANDS)}")
    b = block(TESTTAB, TAB_SIZE)
    if not b.opened(5):
        raise SystemExit("the proxy has not opened the command channel: test_controls=1, the tab's hooks placed and the game running?")
    command, rest = args[0], list(args[1:])
    root, path, floats, ints, text = 0, "", [0.0] * 4, [0] * 4, b""
    if command in ("text", "show", "hide", "move", "probe", "icon", "alpha", "scale", "turn"):
        root, path = root_of(rest[0]), rest[1]
    if command == "text":
        text = encode(rest[2])
    elif command == "move":
        if rest[2].startswith("~") or rest[3].startswith("~"):
            result, probe = tab(["probe", rest[0], rest[1]], wait)
            if result != 0:
                return result, probe
            at = dict(kv.split("=") for kv in probe.split("\n")[0].split() if "=" in kv)
            here = (float(at["x"]), float(at["y"]))
        floats[0], floats[1] = (here[i] + float(v[1:] or 0) if v.startswith("~") else float(v) for i, v in enumerate(rest[2:4]))
    elif command == "alpha":
        floats[0] = float(rest[2])
    elif command == "scale":
        floats[0] = float(rest[2])
        floats[1] = float(rest[3]) if len(rest) > 3 else floats[0]
    elif command == "turn":
        floats[0] = float(rest[2])
    elif command == "frame":
        ints[0] = {"view": 0, "rows": 1}.get(rest[0], None)
        ints[0] = int(rest[0]) if ints[0] is None else ints[0]
        floats[0] = float(rest[1])
    elif command == "guides":
        root = 9
        text = "\n".join(guide_spec(t) for t in rest).encode("utf-8")
    elif command == "icon":
        if len(rest) > 4 and rest[2] == "copy":
            ints[0], ints[1] = -1, root_of(rest[3])
            text = rest[4].encode("utf-8")
        else:
            ints[0] = int(rest[2]) if len(rest) > 2 else 0
            text = rest[3].encode("utf-8") if len(rest) > 3 else b""
    b.put("<I", 0x10, COMMANDS[command])
    b.put("<i", 0x14, root)
    b.put("<4f", 0x18, *floats)
    b.put("<4i", 0x28, *ints)
    b.put("<I", 0x38, len(text))
    b.write(0x40, path.encode("utf-8"), 192)
    b.write(0x100, text, 1024)
    b.write(0x500, b"", 1024)
    number = (max(b.get("<I", 4), b.get("<I", 8)) + 1) & 0xFFFFFFFF or 1
    b.put("<I", 4, number)
    end = time.time() + wait
    while time.time() < end:
        if b.get("<I", 8) == number:
            answer = b.bytes(0x500, 1024).split(b"\0", 1)[0].decode("utf-8", "replace")
            return b.get("<i", 0xc), answer
        time.sleep(0.02)
    return None, f"no answer within {wait:g} s"


def processes(stem):
    found = []
    pids = (wt.DWORD * 4096)()
    got = wt.DWORD()
    ctypes.windll.psapi.EnumProcesses(pids, ctypes.sizeof(pids), ctypes.byref(got))
    for pid in pids[:got.value // 4]:
        path = image_path(pid)
        if path and os.path.basename(path).lower() == stem.lower() + ".exe":
            found.append((pid, path))
    return found


def children(h):
    out = []
    proc = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)

    def cb(c, _):
        if user32.IsWindowVisible(c):
            n = user32.GetWindowTextLengthW(c)
            b = ctypes.create_unicode_buffer(n + 1)
            user32.GetWindowTextW(c, b, n + 1)
            out.append((c, b.value))
        return True

    user32.EnumChildWindows(h, proc(cb), 0)
    return out


def press_control(h, text):
    for c, t in children(h):
        if t == text:
            r = wt.RECT()
            user32.GetWindowRect(c, ctypes.byref(r))
            focus(h, strict=False)
            user32.SetCursorPos((r.left + r.right) // 2, (r.top + r.bottom) // 2)
            time.sleep(0.1)
            send([mouse(MOUSEEVENTF_LEFTDOWN)])
            time.sleep(0.08)
            send([mouse(MOUSEEVENTF_LEFTUP)])
            return True
    return False


def set_event(name):
    e = kernel32.OpenEventW(0x0002, False, name)
    if not e:
        raise SystemExit(f"cannot open {name}: is the companion running?")
    kernel32.SetEvent(e)
    kernel32.CloseHandle(e)


class Log:
    def __init__(self, path):
        self.path = path
        self.mark()

    def size(self):
        return os.path.getsize(self.path) if self.path and os.path.exists(self.path) else 0

    def mark(self):
        self.at = self.size()

    def since(self):
        if not self.path or not os.path.exists(self.path):
            return ""
        with open(self.path, "rb") as f:
            f.seek(min(self.at, self.size()))
            return f.read().decode("utf-8", "replace")

    def wait(self, text, ms):
        end = time.time() + ms / 1000
        while True:
            if text in self.since():
                return True
            if time.time() >= end:
                return False
            time.sleep(0.1)


def game_install():
    found = processes("Triforce")
    return os.path.dirname(found[0][1]) if found else ""


def proxy_log_path(install):
    ini = os.path.join(install, "ocarina_notes", "ocarina_notes.ini")
    if not os.path.exists(ini):
        return ""
    for line in open(ini, encoding="utf-16", errors="replace"):
        name, _, value = line.strip().partition("=")
        if name == "log":
            return value if not value or os.path.isabs(value) else os.path.join(os.path.dirname(ini), value)
    return ""


def companion_path():
    found = processes("OcarinaNotes")
    return found[0][1] if found else ""


class Context:
    def __init__(self):
        self.install = game_install()
        self.proxy = Log(proxy_log_path(self.install))
        exe = companion_path()
        self.exe = exe
        self.companion = Log(os.path.join(os.path.dirname(exe), "OcarinaNotes.log") if exe else "")
        self.notes = []
        self.results = []

    def mark(self):
        self.proxy.mark()
        self.companion.mark()

    def log(self, which):
        return self.proxy if which == "proxy" else self.companion


def gossip_active(ctx):
    if not ctx.exe:
        return None
    kept = glob.glob(os.path.join(os.path.dirname(ctx.exe), "notes", "saves", "*", "gossip.json"))
    if not kept:
        return None
    path = max(kept, key=os.path.getmtime)
    try:
        return json.load(open(path, encoding="utf-8")).get("active")
    except (OSError, ValueError):
        return None


def tab_state(ctx):
    result, answer = tab(["state"])
    if result != 0:
        return None
    head, *rows = answer.split("\n")
    state = dict(kv.split("=") for kv in head.split())
    state = {k: int(v) if v.lstrip("-").isdigit() else v for k, v in state.items()}
    state["titles"] = [r.split(": ", 1)[1] if ": " in r else "" for r in rows]
    return state


def on_page():
    result, _ = tab(["probe", "page", "Pa_Info_00"])
    return result == 0


def reach_page(ctx, wait=8):
    end = time.time() + wait
    while time.time() < end:
        if on_page():
            return True
        time.sleep(0.3)
    return False


def step(ctx, s):
    spec = s if isinstance(s, dict) else {"do": s}
    do = spec["do"]
    kind, args = do[0], do[1:]
    if kind == "keys":
        h = find("Triforce")
        focus(h)
        press(h, [str(a) for a in args], 120)
    elif kind == "pad":
        pad([str(a) for a in args])
    elif kind == "wait":
        time.sleep(int(args[0]) / 1000)
    elif kind == "tab":
        result, answer = tab([str(a) for a in args])
        want = spec.get("expect", ctx.expect)
        ctx.results.append((" ".join(str(a) for a in args), result, answer))
        if result != want:
            raise StepFailed(f"tab {' '.join(str(a) for a in args)}: {result} ({RESULTS.get(result, answer)}), expected {want}")
    elif kind == "event":
        set_event(args[0])
    elif kind == "click":
        h = find(args[0])
        focus(h, strict=False)
        click(h, float(args[1]), float(args[2]))
    elif kind == "press":
        if not press_control(find(args[0]), args[1]):
            raise StepFailed(spec.get("fails", f"no visible control {args[1]!r} in {args[0]!r}"))
    elif kind == "log":
        if not ctx.log(args[0]).wait(args[1], int(args[2]) if len(args) > 2 else 3000):
            raise StepFailed(spec.get("fails", f"the {args[0]} log did not gain {args[1]!r}"))
    elif kind == "nolog":
        time.sleep(int(args[2]) / 1000 if len(args) > 2 else 1.5)
        if args[1] in ctx.log(args[0]).since():
            raise StepFailed(spec.get("fails", f"the {args[0]} log gained {args[1]!r}"))
    elif kind == "select":
        named = not str(args[0]).lstrip("-").isdigit()
        want = None if named else int(args[0])
        focus(find("Triforce"))
        for _ in range(12):
            st = tab_state(ctx)
            if st is None:
                raise StepFailed("the page did not answer state")
            if named:
                want = st.get(str(args[0]), -1)
                if want < 0:
                    raise StepFailed(f"the page has no {args[0]} row")
            if st["row"] == want:
                return
            press(find("Triforce"), ["ddown" if st["row"] < want else "dup"], 120)
            time.sleep(0.5)
        raise StepFailed(f"row {want} could not be selected")
    elif kind == "logcount":
        time.sleep(int(args[3]) / 1000 if len(args) > 3 else 1.5)
        n = ctx.log(args[0]).since().count(args[1])
        if n != int(args[2]):
            raise StepFailed(spec.get("fails", f"the {args[0]} log gained {args[1]!r} {n} times, not {args[2]}"))
    elif kind == "state":
        end = time.time() + (spec.get("within", 0) / 1000)
        while True:
            st = tab_state(ctx)
            if st is None:
                raise StepFailed("the page did not answer state")
            wrong = []
            for want in args:
                k, v = str(want).split("=")
                value = int(v) if v.lstrip("-").isdigit() else st.get(v, v)
                if st.get(k) != value:
                    wrong.append(f"{k}={st.get(k)}, not {v}")
            if not wrong or time.time() >= end:
                break
            time.sleep(0.2)
        if wrong:
            raise StepFailed(spec.get("fails", "state: " + "; ".join(wrong)))
    elif kind == "reopen":
        focus(find("Triforce"))
        press(find("Triforce"), ["b"], 120)
        time.sleep(1.5)
        press(find("Triforce"), ["minus"], 120)
        time.sleep(1.5)
        press(find("Triforce"), ["r"], 120)
        if not reach_page(ctx):
            raise StepFailed("the tab did not open again")
        time.sleep(1.0)
    elif kind == "companion":
        if args[0] == "stop":
            for pid, _ in processes("OcarinaNotes"):
                h = kernel32.OpenProcess(0x0001, False, pid)
                if h:
                    kernel32.TerminateProcess(h, 1)
                    kernel32.CloseHandle(h)
            time.sleep(2)
        else:
            if not ctx.exe:
                raise StepFailed("the companion's path is not known")
            subprocess.Popen([ctx.exe, "--tray"], cwd=os.path.dirname(ctx.exe), close_fds=True,
                             creationflags=0x00000008 | 0x00000200)
            if not ctx.companion.wait(args[1] if len(args) > 1 else "Pause tab:", 60000):
                raise StepFailed("the companion did not start")
    elif kind == "note-quest":
        ctx.noted = gossip_active(ctx)
        ctx.notes.append(f"active quest before: #{ctx.noted}")
    elif kind == "action":
        action(ctx, args[0])
    elif kind == "focus":
        focus(find(args[0]), strict=False)
    else:
        raise StepFailed(f"no step named {kind!r}")


class StepFailed(Exception):
    pass


def action(ctx, name):
    actions = json.load(open(ACTIONS, encoding="utf-8"))
    if name not in actions:
        raise SystemExit(f"no action named {name!r}; known: {', '.join(actions)}")
    saved = getattr(ctx, "expect", 0)
    ctx.expect = 0
    try:
        for s in actions[name]["steps"]:
            step(ctx, s)
    finally:
        ctx.expect = saved


def grab(width=1280):
    h = find("Triforce")
    x0, y0, x1, y1 = client_rect(h)
    img = ImageGrab.grab(bbox=(x0, y0, x1, y1), all_screens=True).convert("RGB")
    return img.resize((width, round(img.height * width / img.width)))


def maxdiff(a, b):
    r, g, bl = ImageChops.difference(a, b).split()
    return ImageChops.lighter(ImageChops.lighter(r, g), bl)


def noise_of(shots, grow):
    n = Image.new("L", shots[0].size, 0)
    for i in range(len(shots)):
        for j in range(i + 1, len(shots)):
            n = ImageChops.lighter(n, maxdiff(shots[i], shots[j]))
    return n.filter(ImageFilter.MaxFilter(grow)) if grow > 1 else n


def changed(a, b, noise, k, base):
    limit = noise.point(lambda v: min(255, int(v * k) + base))
    return ImageChops.subtract(maxdiff(a, b), limit).point(lambda v: 255 if v > 0 else 0)


def count(mask, box=None):
    return (mask.crop(box) if box else mask).histogram()[255]


def box_of(region, size):
    w, h = size
    fx0, fy0, fx1, fy1 = region
    return (round(fx0 * w), round(fy0 * h), round(fx1 * w), round(fy1 * h))


def crop(img, box, pad_px=8):
    x0, y0, x1, y1 = box
    return img.crop((max(0, x0 - pad_px), max(0, y0 - pad_px), min(img.width, x1 + pad_px), min(img.height, y1 + pad_px)))


def labelled(text, images, width=420):
    tiles = []
    for i in images:
        s = width / max(1, i.width)
        tiles.append(i.resize((max(1, round(i.width * min(1, s))), max(1, round(i.height * min(1, s))))))
    h = max(t.height for t in tiles) + 22
    sheet = Image.new("RGB", (sum(t.width for t in tiles) + 6 * len(tiles), h), (32, 32, 32))
    ImageDraw.Draw(sheet).text((4, 4), text, fill=(255, 255, 0))
    x = 0
    for t in tiles:
        sheet.paste(t, (x, 22))
        x += t.width + 6
    return sheet


def baseline(n=3, gap=0.4, grow=5):
    shots = []
    for i in range(n):
        if i:
            time.sleep(gap)
        shots.append(grab())
    return shots[0], noise_of(shots, grow)


def page_shots(ctx, keys_to, keys_back):
    out = {}
    for name, seq in keys_to:
        press(find("Triforce"), seq, 120)
        time.sleep(1.5)
        out[name] = baseline()
    press(find("Triforce"), keys_back, 120)
    time.sleep(1.5)
    return out


def regions_of(spec, case):
    r = case.get("region")
    if r is None:
        return None
    if isinstance(r, str):
        return spec["regions"][r]
    return r


def run_case(ctx, spec, case, out, th):
    cid = case["id"]
    row = {"id": cid, "group": case.get("group", ""), "look": bool(case.get("look")), "verdict": "", "result": None,
           "effect": None, "collateral": None, "restore": None, "log": "", "note": ""}
    ctx.expect = case.get("expect", 0)
    ctx.results = []
    ctx.mark()
    shots = case.get("shots", True)
    try:
        if shots:
            tab(["reset"])
            time.sleep(th["settle"] / 1000)
            before, noise = baseline(2, 0.3, th["grow"])
            noise = ImageChops.lighter(noise, ctx.noise)
        for s in case["steps"]:
            step(ctx, s)
        time.sleep(case.get("settle", th["settle"]) / 1000)
        if shots:
            after = grab()
        for s in case.get("undo", [["tab", "reset"]]):
            step(ctx, s if isinstance(s, dict) else {"do": s, "expect": 0})
        time.sleep(case.get("settle", th["settle"]) / 1000)
        if shots:
            undone = grab()
    except StepFailed as e:
        row["verdict"] = "FAIL"
        row["note"] = str(e)
        try:
            tab(["reset"])
        except SystemExit:
            pass
        shots = False
    row["result"] = ctx.results[0][1] if ctx.results else None
    added = ctx.proxy.since()
    row["log"] = "\n".join(line for line in added.splitlines() if "test:" in line or "tab:" in line)[-1500:]
    if "faulted" in added:
        row["verdict"] = "FAIL"
        row["note"] = (row["note"] + " a fault was logged").strip()
    if shots:
        region = regions_of(spec, case)
        effect_mask = changed(before, after, noise, th["k"], th["base"])
        restore_mask = changed(before, undone, noise, th["k"], th["base"])
        total = count(effect_mask)
        if region:
            box = box_of(region, before.size)
            inside = count(effect_mask, box)
        else:
            box = (0, 0, before.width, before.height)
            inside = total
        refusal = case.get("expect", 0) != 0 or case.get("no_effect")
        row["effect"] = None if refusal else inside
        row["collateral"] = total if refusal else total - inside
        row["restore"] = count(restore_mask)
        ok_effect = refusal or inside >= th["effect"]
        ok_collateral = row["collateral"] <= th["collateral"]
        ok_restore = row["restore"] <= th["restore"]
        if not row["verdict"]:
            if ok_effect and ok_collateral and ok_restore:
                row["verdict"] = "LOOK" if case.get("look") else "PASS"
            else:
                row["verdict"] = "FAIL"
                row["note"] = (row["note"] + " " + ", ".join(
                    w for w, ok in (("no effect", ok_effect), ("collateral", ok_collateral), ("not restored", ok_restore)) if not ok)).strip()
        tiles = [crop(before, box), crop(after, box), crop(undone, box)]
        for name, img in zip(("before", "after", "undone"), tiles):
            img.save(os.path.join(out, f"{cid}-{name}.png"))
        if row["collateral"] or row["restore"]:
            Image.merge("RGB", (effect_mask, restore_mask, Image.new("L", before.size))).save(os.path.join(out, f"{cid}-masks.png"))
        row["tiles"] = tiles
    elif not row["verdict"]:
        row["verdict"] = "PASS"
    if ctx.notes:
        row["note"] = (row["note"] + " " + "; ".join(ctx.notes)).strip()
        ctx.notes = []
    return row


SPACE = (3840.0, 2160.0)
LAYOUT_ARCHIVE = "ui/layout2archive/common.product.100.nin_ounce_nvn2.blarc.zs"


def record_of(probe):
    if not probe or "bytes=" not in probe:
        return None
    raw = bytes.fromhex(probe.split("bytes=", 1)[1].strip())
    if len(raw) < 0xb0:
        return None
    f = lambda off, n=1: struct.unpack_from(f"<{n}f", raw, off)
    m = f(0x28, 12)
    return {
        "screen": [m[9], m[10]], "scale": [m[0], m[4]], "turned": abs(m[1]) > 1e-4 or abs(m[3]) > 1e-4,
        "size": list(f(0x58, 2)), "local_scale": list(f(0x60, 2)), "rotate": f(0x68)[0], "local": list(f(0x6c, 2)),
        "bounds": list(f(0x84, 4)), "flags": struct.unpack_from("<I", raw, 0xa8)[0],
    }


def screen_rect(rec):
    x, y = rec["screen"]
    sx, sy = rec["scale"]
    bx, by, bw, bh = rec["bounds"]
    xs = sorted((x + sx * bx, x + sx * (bx + bw)))
    ys = sorted((y + sy * by, y + sy * (by + bh)))
    w, h = SPACE
    return [round(0.5 + xs[0] / w, 4), round(0.5 - ys[1] / h, 4), round(0.5 + xs[1] / w, 4), round(0.5 - ys[0] / h, 4)]


def layout_faces(install, names):
    try:
        from uikit import KIND_TABLES, Romfs, cstr, layout_rows, layout_tables, sarc
    except ImportError:
        print("the catalog leaves its Face column empty: no uikit module to read the game's layouts with")
        return {}
    text_table = next(i for i, k in KIND_TABLES.items() if k == "text")
    faces = {}
    for file, data in sarc(Romfs(install).read(LAYOUT_ARCHIVE)):
        stem = file.split(".")[0]
        if stem not in names or stem in faces or data[:4] != b"BFFH":
            continue
        tables = layout_tables(data)
        found = {}
        for name, at in layout_rows(data, tables[text_table]) if text_table < len(tables) else []:
            font, = struct.unpack_from("<Q", data, at)
            width, height = struct.unpack_from("<ff", data, at + 8)
            found[name] = f"{cstr(data, font)} {width:g}" if width == height else f"{cstr(data, font)} {width:g}x{height:g}"
        faces[stem] = found
    return faces


def ink(shown, hidden, box):
    a, b = shown.crop(box), hidden.crop(box)
    d = maxdiff(a, b)
    hist = d.histogram()
    total = sum(hist[24:])
    if total < 12:
        return None, None
    cut, seen = 255, 0
    while cut > 24 and seen < total * 0.3:
        seen += hist[cut]
        cut -= 1
    strong = d.point(lambda v: 255 if v > cut else 0)
    weak = d.point(lambda v: 255 if v <= 24 else 0)

    def median(img, mask):
        px = [p for p, m in zip(img.get_flattened_data(), mask.get_flattened_data()) if m]
        if not px:
            return None
        return "#%02x%02x%02x" % tuple(sorted(c[i] for c in px)[len(px) // 2] for i in range(3))

    return median(a, strong), median(b, strong) or median(a, weak)


def catalog_pass(ctx, spec, out, th):
    entries = []
    wanted = {e["layout"] for e in spec.get("catalog", []) if e.get("layout")}
    faces = layout_faces(ctx.install, wanted) if wanted else {}
    tab(["reset"])
    row = spec.get("catalog_row", 0)
    step(ctx, ["select", row])
    time.sleep(th["settle"] / 1000)
    before, noise = baseline(3, 0.3, th["grow"])
    noise = ImageChops.lighter(noise, ctx.noise) if getattr(ctx, "noise", None) else noise
    before.save(os.path.join(out, "catalog-page.png"))
    size = before.size
    for e in spec.get("catalog", []):
        root, path = e["root"], e["path"]
        name = e.get("name", f"{root}.{path}")
        result, probe = tab(["probe", str(root), path])
        rec = record_of(probe) if result == 0 else None
        leaf = path.split("/")[-1]
        entry = {"name": name, "root": root, "path": path, "layout": e.get("layout"), "result": result,
                 "face": faces.get(e.get("layout"), {}).get(leaf), "record": rec, "rect": None, "visible": None,
                 "shot_rect": None, "inside": None, "changed": 0, "ink": None, "under": None, "palette": []}
        if rec:
            entry["rect"] = screen_rect(rec)
            entry["visible"] = bool(rec["flags"] & 1)
        if rec and e.get("toggle", True):
            visible = entry["visible"]
            before = grab()
            tab(["hide" if visible else "show", str(root), path])
            time.sleep(th["settle"] / 1000)
            after = grab()
            if not visible:
                again, shown_probe = tab(["probe", str(root), path])
                shown_rec = record_of(shown_probe) if again == 0 else None
                if shown_rec and shown_rec["scale"] != [0.0, 0.0]:
                    entry["record"] = rec = shown_rec
                    entry["rect"] = screen_rect(rec)
                    entry["measured_shown"] = True
            tab(["reset"])
            time.sleep(th["settle"] / 1000)
            st = tab_state(ctx)
            if st and st["row"] != row:
                entry["moved_focus"] = True
                step(ctx, ["select", row])
                time.sleep(th["settle"] / 1000)
            mask = changed(before, after, noise, th["k"], th["base"])
            entry["changed"] = count(mask)
            solid = mask.filter(ImageFilter.MinFilter(3))
            sb = solid.getbbox()
            if sb:
                entry["shot_rect"] = [round(sb[0] / size[0], 4), round(sb[1] / size[1], 4), round(sb[2] / size[0], 4), round(sb[3] / size[1], 4)]
            box = box_of(entry["rect"], size)
            box = (max(0, box[0]), max(0, box[1]), min(size[0], box[2]), min(size[1], box[3]))
            if entry["changed"] and box[2] > box[0] and box[3] > box[1]:
                pad_box = (max(0, box[0] - 6), max(0, box[1] - 6), min(size[0], box[2] + 6), min(size[1], box[3] + 6))
                entry["inside"] = round(count(mask, pad_box) / entry["changed"], 3)
            shown, hidden = (before, after) if visible else (after, before)
            if box[2] > box[0] and box[3] > box[1]:
                entry["ink"], entry["under"] = ink(shown, hidden, box)
                piece = shown.crop(box)
                piece.save(os.path.join(out, f"catalog-{name.replace('/', '_')}.png"))
                q = piece.quantize(4)
                pal = q.getpalette()[:12]
                hist = q.histogram()[:4]
                n = max(1, sum(hist))
                entry["palette"] = [["#%02x%02x%02x" % tuple(pal[i * 3:i * 3 + 3]), round(hist[i] / n, 2)] for i in range(4) if hist[i]]
        entries.append(entry)
    json.dump(entries, open(os.path.join(out, "catalog.json"), "w", encoding="utf-8"), indent=1)
    lines = ["| Element | Face | Visible | Screen (layout units) | Size | Rect (fractions) | Shot rect | Inside | Ink / under |", "|---|---|---|---|---|---|---|---|---|"]
    for en in entries:
        r = en["record"]
        if not r:
            lines.append(f"| {en['name']} | | | result {en['result']} | | | | | |")
            continue
        lines.append(f"| {en['name']} | {en['face'] or ''} | {int(en['visible'])} | {r['screen'][0]:g}, {r['screen'][1]:g}"
                     f"{' ×%g,%g' % tuple(r['scale']) if r['scale'] != [1.0, 1.0] else ''} | {r['size'][0]:g}×{r['size'][1]:g} | "
                     f"{', '.join('%.3f' % v for v in en['rect'])} | {', '.join('%.3f' % v for v in en['shot_rect']) if en['shot_rect'] else ''} | "
                     f"{en['inside'] if en['inside'] is not None else ''} | {en['ink'] or ''} / {en['under'] or ''} |")
    open(os.path.join(out, "catalog.md"), "w", encoding="utf-8").write("\n".join(lines) + "\n")
    return entries


def xinput_patched():
    lib = kernel32.LoadLibraryW("xinput1_4.dll")
    fn = kernel32.GetProcAddress(lib, b"XInputGetState") if lib else None
    found = processes("Triforce")
    if not fn or not found:
        return None
    patched = None
    for pid, _ in found:
        h = kernel32.OpenProcess(0x0010 | 0x0400, False, pid)
        if not h:
            continue
        buf = (ctypes.c_ubyte * 2)()
        got = ctypes.c_size_t()
        if kernel32.ReadProcessMemory(h, ctypes.c_void_p(fn), buf, 2, ctypes.byref(got)) and got.value == 2:
            patched = bool(patched) or (buf[0] == 0xFF and buf[1] == 0x25)
        kernel32.CloseHandle(h)
    return patched


def session_lines(ctx):
    if not ctx.proxy.path or not os.path.exists(ctx.proxy.path):
        return []
    lines = open(ctx.proxy.path, encoding="utf-8", errors="replace").read().splitlines()
    start = max((i for i, l in enumerate(lines) if "loaded, reviving" in l or "loaded, pass-through" in l), default=0)
    return lines[start:]


def suite_off(ctx, out):
    lines = session_lines(ctx)
    tests = [l for l in lines if "test:" in l]
    pad_b = block(TESTPAD, PAD_SIZE)
    tab_b = block(TESTTAB, TAB_SIZE)
    time.sleep(10)
    checks = [
        ("the proxy log says the controls are off", any("test: the test controls are off" in l for l in tests)),
        ("no other test line", all("test: the test controls are off" in l for l in tests)),
        ("TestPad never opened", pad_b.get("<I", 0) == 0),
        ("TestTab never opened", tab_b.get("<I", 0) == 0),
        ("XInputGetState not patched", xinput_patched() is False),
    ]
    text = "# K1 — off means inert\n\n" + "\n".join(f"- {'PASS' if ok else 'FAIL'}: {what}" for what, ok in checks) + "\n"
    open(os.path.join(out, "report.md"), "w", encoding="utf-8").write(text)
    print(text)
    return all(ok for _, ok in checks)


def suite(path, out, want_catalog=False, expect_off=False, only=None, skip=None):
    spec = json.load(open(path, encoding="utf-8"))
    th = dict({"k": 2.0, "base": 24, "grow": 7, "settle": 500, "effect": 30, "collateral": 400, "restore": 400, "noise_shots": 10, "opening": 6000}, **spec.get("thresholds", {}))
    os.makedirs(out, exist_ok=True)
    ctx = Context()
    ctx.expect = 0
    if not ctx.install:
        raise SystemExit("Triforce is not running")
    if expect_off:
        return suite_off(ctx, out)
    lines = session_lines(ctx)
    if not any("test: the test controls are on" in l for l in lines):
        raise SystemExit("the proxy log does not say the test controls are on for this game start")
    if not any("pause tab's" in l and "hooks are placed" in l for l in lines):
        raise SystemExit("the proxy log does not say the pause tab's hooks are placed for this game start")
    env = os.path.join(ctx.install, "triforce_env.txt")
    pad_ok = os.path.exists(env) and "HOS_NO_SDL=1" in open(env, encoding="utf-8", errors="replace").read()
    tab_b = block(TESTTAB, TAB_SIZE)
    if not tab_b.opened(5):
        raise SystemExit("the proxy has not opened the command channel within 5 s")
    if pad_ok and not block(TESTPAD, PAD_SIZE).opened(5):
        raise SystemExit("HOS_NO_SDL=1 is set, but the proxy has not opened the virtual pad within 5 s: is a save loaded?")
    focus(find("Triforce"))
    if not reach_page(ctx, 3):
        press(find("Triforce"), ["minus"], 120)
        time.sleep(1.5)
        press(find("Triforce"), ["r"], 120)
        if not reach_page(ctx):
            raise SystemExit("the tab could not be reached: probe page Pa_Info_00 never answered 0")
    step(ctx, ["reopen"])
    time.sleep(th["opening"] / 1000)
    tab(["reset"])
    first, ctx.noise = baseline(th["noise_shots"], 0.5, th["grow"])
    first.save(os.path.join(out, "baseline.png"))
    ctx.noise.save(os.path.join(out, "noise.png"))
    others_seq = [("Map", ["l"]), ("Threads of Time", ["l"]), ("Key Items", ["l"])]
    others_before = page_shots(ctx, others_seq, ["r", "wait:600", "r", "wait:600", "r"])
    reach_page(ctx)
    rows = []
    entries = catalog_pass(ctx, spec, out, th) if want_catalog else None
    for case in spec["cases"]:
        if only and case["id"] not in only and case.get("group") not in only or skip and (case["id"] in skip or case.get("group") in skip):
            continue
        if case.get("pad") and not pad_ok:
            rows.append({"id": case["id"], "group": case.get("group", ""), "verdict": "SKIP", "note": "HOS_NO_SDL=1 is not in triforce_env.txt"})
            continue
        if not on_page() and not reach_page(ctx, 2):
            step(ctx, ["reopen"])
        print(f"{case['id']} …", flush=True)
        r = run_case(ctx, spec, case, out, th)
        print(f"{case['id']} {r['verdict']} {r.get('note', '')}", flush=True)
        rows.append(r)
    after_checks = []
    if not only:
        if not on_page():
            step(ctx, ["reopen"])
        others_after = page_shots(ctx, others_seq, ["r", "wait:600", "r", "wait:600", "r"])
        reach_page(ctx)
        for name in others_before:
            b0, n0 = others_before[name]
            b1, _ = others_after[name]
            n = count(changed(b0, b1, n0, th["k"], th["base"]))
            after_checks.append((f"{name} untouched", n <= th["restore"], n))
            b1.save(os.path.join(out, f"other-{name.replace(' ', '')}.png"))
        ctx.expect = 0
        tab(["hide", "info", "W_TitleLine_00"])
        tab(["text", "info", "T_Title_00", "Reopen test"])
        step(ctx, ["reopen"])
        time.sleep(th["opening"] / 1000)
        time.sleep(th["settle"] / 1000)
        again = grab()
        n = count(changed(first, again, ctx.noise, th["k"], th["base"]))
        after_checks.append(("reopen resets the page", n <= th["restore"], n))
        again.save(os.path.join(out, "reopened.png"))
    alive = bool(processes("Triforce"))
    crash = os.path.join(ctx.install, "crash-reports")
    extra = [f for f in (os.listdir(crash) if os.path.isdir(crash) else []) if f not in ("pending", "running", "shown.txt")]
    whole = "\n".join(session_lines(ctx))
    after_checks.append(("the game runs", alive, ""))
    after_checks.append(("crash-reports gained nothing", not extra, " ".join(extra)))
    after_checks.append(("no fault in the proxy log", "faulted" not in whole, ""))
    report(out, rows, after_checks, entries)
    return all(r["verdict"] in ("PASS", "LOOK", "SKIP") for r in rows) and all(ok for _, ok, _ in after_checks)


def report(out, rows, after_checks, entries):
    plain = [{k: v for k, v in r.items() if k != "tiles"} for r in rows]
    json.dump({"cases": plain, "after": [{"check": w, "ok": ok, "figure": f} for w, ok, f in after_checks]},
              open(os.path.join(out, "report.json"), "w", encoding="utf-8"), indent=1)
    lines = ["| ID | Verdict | Result | Effect | Collateral | Restore | Note |", "|---|---|---|---|---|---|---|"]
    for r in rows:
        lines.append(f"| {r['id']} | {r['verdict']} | {r.get('result')} | {r.get('effect')} | {r.get('collateral')} | {r.get('restore')} | {r.get('note', '')} |")
    lines.append("")
    for w, ok, f in after_checks:
        lines.append(f"- {'PASS' if ok else 'FAIL'}: {w}{f' ({f})' if f != '' else ''}")
    if entries is not None:
        lines.append("")
        lines.append(f"Catalog: {sum(1 for e in entries if e['rect'])} of {len(entries)} elements measured.")
    text = "\n".join(lines) + "\n"
    open(os.path.join(out, "report.md"), "w", encoding="utf-8").write(text)
    print(text)
    sheet = [labelled(f"{r['id']} {r['verdict']} {r.get('note', '')}"[:90], r["tiles"]) for r in rows
             if r.get("tiles") and r["verdict"] in ("LOOK", "FAIL")]
    if sheet:
        img = Image.new("RGB", (max(s.width for s in sheet), sum(s.height for s in sheet)), (0, 0, 0))
        y = 0
        for s in sheet:
            img.paste(s, (0, y))
            y += s.height
        img.save(os.path.join(out, "contact.png"))
        print(f"{os.path.join(out, 'contact.png')} {img.width}x{img.height}")


def main():
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    cmd = sys.argv[1]
    if cmd == "list":
        for h, t, pid in windows():
            x0, y0, x1, y1 = client_rect(h)
            print(f"{h:#x} pid={pid} {image(pid)} {x1 - x0}x{y1 - y0} @{x0},{y0} {t}")
        return
    if cmd == "stack":
        stack(sys.argv[2], sys.argv[3:])
        return
    if cmd == "pad":
        pad(sys.argv[2:])
        return
    if cmd == "tab":
        result, answer = tab(sys.argv[2:])
        print(f"{result} {RESULTS.get(result, '')}: {answer}" if result is not None else answer)
        sys.exit(0 if result == 0 else 1)
    if cmd == "action":
        ctx = Context()
        try:
            action(ctx, sys.argv[2])
        except StepFailed as e:
            print(f"{sys.argv[2]}: {e}")
            sys.exit(1)
        print(f"{sys.argv[2]}: done")
        return
    if cmd == "suite":
        flags = [a for a in sys.argv[2:] if a.startswith("--")]
        plain = [a for a in sys.argv[2:] if not a.startswith("--")]
        only = next((f[7:].split(",") for f in flags if f.startswith("--only=")), None)
        skip = next((f[7:].split(",") for f in flags if f.startswith("--skip=")), None)
        if "--catalog-only" in flags:
            only = ["-"]
        ok = suite(plain[0], plain[1], "--catalog" in flags or "--catalog-only" in flags, "--expect-off" in flags, only, skip)
        sys.exit(0 if ok else 1)
    h = find(sys.argv[2])
    if cmd == "press":
        if not press_control(h, sys.argv[3]):
            raise SystemExit(f"no visible control {sys.argv[3]!r} in {sys.argv[2]!r}")
        return
    if cmd in ("shot", "peek"):
        if cmd == "shot":
            focus(h)
        shot(h, sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else 1280, sys.argv[5] if len(sys.argv) > 5 else None)
    elif cmd == "keys":
        focus(h)
        press(h, sys.argv[3:], 120)
    elif cmd == "click":
        focus(h, strict=False)
        click(h, float(sys.argv[3]), float(sys.argv[4]))
    elif cmd == "wheel":
        focus(h, strict=False)
        wheel(h, float(sys.argv[3]), float(sys.argv[4]), int(sys.argv[5]))
    elif cmd == "drag":
        focus(h, strict=False)
        drag(h, sys.argv[3:])
    elif cmd == "map":
        for name, vk in sorted(mapping(h).items()):
            print(f"{name} {vk:#x}")
    elif cmd == "focus":
        focus(h)


if __name__ == "__main__":
    main()
