"""Copies pictures the way other programs do and asks `tea serve` for them, on a clipboard of its own: every window station of Windows has one, so the
person's isn't read and isn't changed. usage: python research/clipboard.py <tea.exe>
or, to see it in Claude Code: ... python research/clipboard.py see <what see.py takes>"""
import ctypes as c, json, os, struct, subprocess, sys, tempfile
from ctypes import wintypes as w
u, k = c.WinDLL("user32", use_last_error=True), c.WinDLL("kernel32", use_last_error=True)
u.CreateWindowStationW.restype = u.CreateDesktopW.restype = u.SetClipboardData.restype = k.GlobalAlloc.restype = k.GlobalLock.restype = w.HANDLE
u.CreateWindowStationW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, c.c_void_p]; u.SetProcessWindowStation.argtypes = [w.HANDLE]
u.CreateDesktopW.argtypes = [w.LPCWSTR, c.c_void_p, c.c_void_p, w.DWORD, w.DWORD, c.c_void_p]; u.SetThreadDesktop.argtypes = [w.HANDLE]
u.SetClipboardData.argtypes = [w.UINT, w.HANDLE]; k.GlobalAlloc.argtypes = [w.UINT, c.c_size_t]; k.GlobalLock.argtypes = k.GlobalUnlock.argtypes = [w.HANDLE]
station = u.CreateWindowStationW(None, 0, 0x37F, None); assert station and u.SetProcessWindowStation(station), c.get_last_error()
desktop = u.CreateDesktopW("tea", None, None, 0, 0x1FF, None); assert desktop and u.SetThreadDesktop(desktop), c.get_last_error()
def copy(*things):
    assert u.OpenClipboard(None); u.EmptyClipboard()
    for kind, data in things:
        handle = k.GlobalAlloc(2, len(data)); c.memmove(k.GlobalLock(handle), data, len(data)); k.GlobalUnlock(handle); assert u.SetClipboardData(kind, handle), c.get_last_error()
    u.CloseClipboard()
class Startup(c.Structure):
    _fields_ = [("cb", w.DWORD), ("r", w.LPWSTR), ("desktop", w.LPWSTR), ("title", w.LPWSTR)] + [(f"n{i}", w.DWORD) for i in range(8)] + [("show", w.WORD), ("cb2", w.WORD), ("r2", c.c_void_p), ("input", w.HANDLE), ("output", w.HANDLE), ("error", w.HANDLE)]
name = c.create_unicode_buffer(256); u.GetUserObjectInformationW.argtypes = [w.HANDLE, c.c_int, c.c_void_p, w.DWORD, c.c_void_p]
assert u.GetUserObjectInformationW(station, 2, name, 512, None)
def start(*command):
    """subprocess can't say on which desktop a program starts, and without that it starts on the person's."""
    import msvcrt
    (theirs, mine), (my_out, their_out) = os.pipe(), os.pipe()
    for pipe in (theirs, their_out): os.set_inheritable(pipe, True)
    startup = Startup(cb=c.sizeof(Startup), desktop=f"{name.value}\\tea", n7=0x100, input=msvcrt.get_osfhandle(theirs), output=msvcrt.get_osfhandle(their_out), error=msvcrt.get_osfhandle(their_out))
    for pipe in (theirs, their_out): os.set_handle_inheritable(msvcrt.get_osfhandle(pipe), True)
    made = (w.HANDLE * 4)()
    assert k.CreateProcessW(None, c.create_unicode_buffer(subprocess.list2cmdline(command)), None, None, True, 0x08000000, None, None, c.byref(startup), made), c.get_last_error()
    os.close(theirs); os.close(their_out)
    return os.fdopen(mine, "w", encoding="utf-8"), os.fdopen(my_out, "r", encoding="utf-8")
WHERE = "import ctypes as c;u=c.WinDLL('user32');u.GetProcessWindowStation.restype=c.c_void_p;n=c.create_unicode_buffer(256);u.GetUserObjectInformationW(c.c_void_p(u.GetProcessWindowStation()),2,n,512,None);print(n.value)"
there = start(sys.executable, "-I", "-c", WHERE)[1].read().strip()
assert there == name.value != "WinSta0", f"a program that starts here lands on {there!r}, where the person's clipboard is"
if sys.argv[1] == "see":
    # Everything after it goes to see.py, which then has a red screenshot on its clipboard, and not the person's.
    copy((8, struct.pack("<IiiHHIIiiII", 40, 320, 200, 1, 32, 0, 0, 0, 0, 0, 0) + bytes([10, 20, 200, 0]) * 64000))
    print(start(sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "see.py"), *sys.argv[2:])[1].read()); sys.exit()
home = os.environ["TEAHOUSE_HOME"] = tempfile.mkdtemp(prefix="tea-clipboard-")
to, back = start(sys.argv[1], "serve")
def ask(**fields):
    to.write(json.dumps({"id": 1, **fields}) + "\n"); to.flush()
    while True:
        answer = json.loads(back.readline())
        if "id" in answer: return answer
ask(do="open", session="clipboard", cwd=home, interactive=False)
W, H = 1920, 1080
dib = struct.pack("<IiiHHIIiiII", 40, W, H, 1, 32, 0, 0, 0, 0, 0, 0) + bytes([10, 20, 200, 0]) * (W * H)
copy((8, dib)); first = ask(do="picture"); print("a screenshot:", first)
path = first["picture"][10:-1]; png = open(path, "rb").read(); print("  ", len(png), "bytes,", struct.unpack(">II", png[16:24]))
copy((u.RegisterClipboardFormatW("PNG"), png), (8, dib)); print("a PNG beside it:", ask(do="picture")["picture"] == first["picture"])
copy((15, struct.pack("<IiiII", 20, 0, 0, 0, 1) + (path.replace("/", "\\") + "\0\0").encode("utf-16le"))); print("a copied file:", ask(do="picture").get("picture") == first["picture"])
copy((13, "just words\0".encode("utf-16le"))); print("words:", ask(do="picture"))
to.close()
