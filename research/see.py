"""Shows what the mod looks like in Claude Code, in a terminal without a window: as text, and as a picture with its colours.

    uv run --with pywinpty --with pyte --with pillow python research/see.py 150 50 dark first /tea wait:0.5 key:enter wait:2 shot:tea

The arguments are columns, rows, theme and a name, and then the steps: text to type, `wait:<s>`, `key:<enter|esc|tab|up|alt-v>`, `click:<column>,<row>`,
`shot:<label>` (writes <name>-<label>.txt and .png), `quiet:<s>` (counts what is written while nothing happens), and `run:<program>|<argument>|...`
for something that goes on at the same time. In Git Bash, set MSYS_NO_PATHCONV=1, or /tea becomes a path.

Everything goes to research/runs/see, which has a home of its own for Claude Code and for tea. There is no login: the key is none, so nothing is
sent to a model, and whatever is typed as a prompt fails. Publish tea first, with mod/build.ps1.
It has a clipboard of its own, with a red picture on it."""
import json, os, pathlib, shutil, subprocess, sys, threading, time

import pyte, winpty
from PIL import Image, ImageDraw, ImageFont

root = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(root / "trials"))
import retention

if os.name == "nt":
    # A click can land on "paste a picture". So it goes to the desktop that clipboard.py makes, with a clipboard of its own, and never reads the person's.
    import ctypes
    user32, station = ctypes.WinDLL("user32"), ctypes.create_unicode_buffer(256)
    user32.GetProcessWindowStation.restype = ctypes.c_void_p
    user32.GetUserObjectInformationW(ctypes.c_void_p(user32.GetProcessWindowStation()), 2, station, 512, None)
    if station.value == "WinSta0":
        sys.exit(subprocess.run([sys.executable, str(root / "research" / "clipboard.py"), "see", *sys.argv[1:]]).returncode)

out = root / "research" / "runs" / "see"
home, tea, work = out / "home", out / "tea", pathlib.Path(os.environ.get("SEE_WORK", root))
for folder in (home, tea):
    folder.mkdir(parents=True, exist_ok=True)
columns, rows, theme, name, *steps = sys.argv[1:]
columns, rows = int(columns), int(rows)

KEY = "sk-ant-" "api03-not-a-key-0000000000000000000000000000000000000000"
# The home is this script's own, and so is everything a session could clear away in it. It is told the days all the same, as every session started from here is.
(home / "settings.json").write_text(json.dumps({"theme": theme, "tui": "fullscreen", retention.KEY: retention.days()[0]}))
(home / ".claude.json").write_text(json.dumps({
    "hasCompletedOnboarding": True, "customApiKeyResponses": {"approved": [KEY[-20:]], "rejected": []},
    "projects": {work.as_posix(): {"hasTrustDialogAccepted": True, "hasCompletedProjectOnboarding": True}},
}))
env = {key: value for key, value in os.environ.items() if not key.upper().startswith(("CLAUDE", "ANTHROPIC"))}
env |= {"CLAUDE_CONFIG_DIR": str(home), "ANTHROPIC_API_KEY": KEY, "TEAHOUSE_HOME": tea.as_posix(), "TERM": "xterm-256color", "COLORTERM": "truecolor",
        "DISABLE_AUTOUPDATER": "1", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC": "1"}

screen = pyte.Screen(columns, rows)
stream = pyte.Stream(screen)
lock, written = threading.Lock(), 0
(out / "debug.log").write_text("")
terminal = winpty.PtyProcess.spawn([shutil.which("claude"), "--plugin-dir", str(root / "mod"), "--debug-file", str(out / "debug.log")],
                                   cwd=str(work), env=env, dimensions=(rows, columns))


def listen():
    global written
    while True:
        try:
            data = terminal.read(65536)
        except EOFError:
            return
        with lock:
            written += len(data)
            # Questions about the keyboard, which pyte would print.
            for opening in ("\x1b[>", "\x1b[<", "\x1b[="):
                while opening in data:
                    at = data.index(opening)
                    end = at + 3
                    while end < len(data) and not data[end].isalpha():
                        end += 1
                    data = data[:at] + data[end + 1:]
            stream.feed(data)


WIDTH, HEIGHT = 10, 20
FONTS = "C:/Windows/Fonts/"
regular, bold, chinese, signs = (ImageFont.truetype(FONTS + file, size) for file, size in (("consola.ttf", 17), ("consolab.ttf", 17), ("msyh.ttc", 16), ("seguisym.ttf", 15)))
missing = bytes(regular.getmask("\uffff"))


def font_for(character, is_bold):
    """As a terminal does it: what the usual font hasn't got comes from another one."""
    if ord(character) > 0x2e80:
        return chinese
    return signs if bytes(regular.getmask(character)) == missing else bold if is_bold else regular


NAMED = {"black": "#0c0c0c", "red": "#c50f1f", "green": "#13a10e", "brown": "#c19c00", "blue": "#0037da", "magenta": "#881798", "cyan": "#3a96dd", "white": "#cccccc"}


def shoot(label):
    with lock:
        text = "\n".join(line.rstrip() for line in screen.display)
        cells = [[screen.buffer[y][x] for x in range(columns)] for y in range(rows)]
    (out / f"{name}-{label}.txt").write_text(text, encoding="utf-8", newline="\n")
    paper, ink = ("#ffffff", "#1a1a1a") if theme.startswith("light") else ("#0c0c0c", "#cccccc")
    color = lambda value, default: default if value == "default" else NAMED.get(value, "#" + value if len(value) == 6 else default)
    image = Image.new("RGB", (columns * WIDTH, rows * HEIGHT), paper)
    draw = ImageDraw.Draw(image)
    for y, row in enumerate(cells):
        for x, cell in enumerate(row):
            front, back = color(cell.fg, ink), color(cell.bg, paper)
            if cell.reverse:
                front, back = back, front
            left, top, right, bottom = x * WIDTH, y * HEIGHT, x * WIDTH + WIDTH - 1, y * HEIGHT + HEIGHT - 1
            draw.rectangle((left, top, right, bottom), fill=back)
            if cell.data in ("█", "▀", "▄"):
                middle = top + HEIGHT // 2
                draw.rectangle((left, middle if cell.data == "▄" else top, right, middle - 1 if cell.data == "▀" else bottom), fill=front)
            elif cell.data.strip():
                draw.text((left, top + 1), cell.data, font=font_for(cell.data[0], cell.bold), fill=front)
            if cell.underscore:
                draw.line((left, bottom - 1, right, bottom - 1), fill=front)
    image.save(out / f"{name}-{label}.png")


threading.Thread(target=listen, daemon=True).start()
time.sleep(9)
for step in steps:
    verb, _, rest = step.partition(":")
    if verb == "wait":
        time.sleep(float(rest))
    elif verb == "shot":
        shoot(rest)
    elif verb == "quiet":
        before = written
        time.sleep(float(rest))
        print(f"{written - before} characters in {rest} s")
    elif verb == "key":
        terminal.write({"enter": "\r", "esc": "\x1b", "tab": "\t", "up": "\x1b[A", "alt-v": "\x1bv"}[rest])
    elif verb == "click":
        for release in "Mm":
            terminal.write(f"\x1b[<0;{rest.replace(',', ';')}{release}")
            time.sleep(0.05)
    elif verb == "run":
        subprocess.Popen(rest.split("|"), env=env, cwd=work, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    else:
        # One by one, as fingers do: a text that comes at once is taken for a paste.
        for character in step:
            terminal.write(character)
            time.sleep(0.02)
    time.sleep(0.3)
terminal.terminate(force=True)
