# /// script
# requires-python = ">=3.10"
# dependencies = ["python-xlib", "pillow"]
# ///
"""Drives the U9 editor's window on Linux (X11 or XWayland) with xdotool. Run from the repo root:
    uv run .claude/skills/run-u9editor/driver.py <command> [args]

  launch [editor args...]    starts src/U9Editor.App/bin/Debug/net10.0/U9Editor, waits for its window,
                             parks it at the top left and waits for the map and models
  shot <png> [x y w h]       capture the window's client area (or a rectangle of it)
  move <x> <y>               hover (the status bar then names the point and any object under it)
  click <x> <y> [ctrl|shift] left click, client pixels (as in a full `shot`), optionally with Ctrl or Shift held
  rclick <x> <y>             right click
  dclick <x> <y>             double click (list items: go to a link, a found object, a bookmark)
  drag <x1> <y1> <x2> <y2> [ctrl|shift]  left drag in 20 steps (Ctrl: box selection in the editor)
  down <x> <y> / up <x> <y>  press / release the left button there (move in between; shot mid-drag)
  wheel <x> <y> <n>          scroll there: n > 0 zooms in (wheel up), n < 0 out
  key <keys>                 SendKeys string, as driver.ps1 took it: {PGUP} ^z ^s {ESC} {END} {DEL} {[} {]} ^a440{ENTER}
  keys <xdotool keys...>     xdotool key names as they are: ctrl+z Escape Prior bracketright
  type <text>                type text as it is (no SendKeys parsing)
  where                      window id, position and size
  stop                       close the editor (kills it: no unsaved-changes prompt)

Coordinates are client pixels: the window without the title bar, which on Linux the compositor draws outside
the X window. driver.ps1's figures were Windows window pixels, about 8 more in x and 31 more in y.
Only `shot` needs python-xlib and pillow (uv provides them from the header above); the rest needs only xdotool.
"""
import os
import re
import shutil
import signal
import subprocess
import sys
import time
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
EXE = REPO / "src/U9Editor.App/bin/Debug/net10.0/U9Editor"
LOG = REPO / "analysis/editor-run.log"
DEFAULT_ARGS = ["--gamedata", "gamedata", "--map", "9", "--size", "1400x900"]


def die(msg):
    sys.exit(f"driver: {msg}")


def xdo(*args, check=True):
    r = subprocess.run(["xdotool", *map(str, args)], capture_output=True, text=True)
    if check and r.returncode != 0:
        die(f"xdotool {' '.join(map(str, args))}: {r.stderr.strip() or r.returncode}")
    return r.stdout.strip()


def editor_pids():
    # by process name, not command line: a -f pattern would also match the shell running this script
    r = subprocess.run(["pgrep", "-x", "U9Editor"], capture_output=True, text=True)
    return [int(p) for p in r.stdout.split()]


def find_window():
    for pid in editor_pids():
        r = subprocess.run(["xdotool", "search", "--onlyvisible", "--pid", str(pid)], capture_output=True, text=True)
        wins = r.stdout.split()
        if wins:
            # the main window is the largest one (menus and tool tips are small windows of their own)
            return max(wins, key=lambda w: area(w))
    die("no U9Editor window: run 'launch' first")


def geometry(win):
    out = xdo("getwindowgeometry", "--shell", win)
    g = dict(line.split("=", 1) for line in out.splitlines() if "=" in line)
    return int(g["X"]), int(g["Y"]), int(g["WIDTH"]), int(g["HEIGHT"])


def area(win):
    try:
        _, _, w, h = geometry(win)
        return w * h
    except SystemExit:
        return 0


def select_window():
    win = find_window()
    if xdo("getactivewindow", check=False) != win:
        xdo("windowactivate", "--sync", win, check=False)
        time.sleep(0.2)
    return win


MODS = {"ctrl": "ctrl", "shift": "shift", "alt": "alt", None: None}


def modifier(arg):
    if arg not in MODS:
        die(f"modifier must be ctrl, shift or alt, not {arg!r}")
    return MODS[arg]


def move_to(win, x, y):
    xdo("mousemove", "--window", win, int(x), int(y))
    time.sleep(0.06)


def press(button=1):
    # a click with no gap between press and release is lost in the editor's 3D view: hold it 80 ms
    xdo("mousedown", button)
    time.sleep(0.08)
    xdo("mouseup", button)


# SendKeys (as driver.ps1 and the skill's examples write keys) to xdotool keysyms
SENDKEYS_NAMES = {
    "ENTER": "Return", "~": "Return", "ESC": "Escape", "ESCAPE": "Escape", "TAB": "Tab",
    "DEL": "Delete", "DELETE": "Delete", "BS": "BackSpace", "BKSP": "BackSpace", "BACKSPACE": "BackSpace",
    "INS": "Insert", "INSERT": "Insert", "HOME": "Home", "END": "End", "PGUP": "Prior", "PGDN": "Next",
    "UP": "Up", "DOWN": "Down", "LEFT": "Left", "RIGHT": "Right", "SPACE": "space",
    "[": "bracketleft", "]": "bracketright", "+": "plus", "^": "asciicircum", "%": "percent",
    "{": "braceleft", "}": "braceright", "(": "parenleft", ")": "parenright",
}
CHAR_NAMES = {
    " ": "space", ".": "period", ",": "comma", "-": "minus", "/": "slash", "\\": "backslash", ":": "colon",
    ";": "semicolon", "'": "apostrophe", '"': "quotedbl", "=": "equal", "_": "underscore", "!": "exclam",
    "?": "question", "#": "numbersign", "*": "asterisk", "&": "ampersand", "@": "at", "<": "less",
    ">": "greater", "|": "bar", "`": "grave", "$": "dollar", "[": "bracketleft", "]": "bracketright",
}
PREFIX_MODS = {"^": "ctrl", "+": "shift", "%": "alt"}


def sendkeys(text):
    """SendKeys string -> list of xdotool key chords, e.g. '^a440{ENTER}' -> ctrl+a 4 4 0 Return."""
    chords, mods, i = [], [], 0
    while i < len(text):
        c = text[i]
        if c in PREFIX_MODS:
            mods.append(PREFIX_MODS[c])
            i += 1
            continue
        if c == "{":
            # {}} and {{} name the braces themselves
            end = text.index("}", i + 2)
            body = text[i + 1:end]
            i = end + 1
            name, _, count = body.partition(" ")
            if re.fullmatch(r"F([1-9]|1[0-2])", name.upper()):
                sym = name.upper()
            elif name.upper() in SENDKEYS_NAMES or name in SENDKEYS_NAMES:
                sym = SENDKEYS_NAMES.get(name.upper(), SENDKEYS_NAMES.get(name))
            elif len(name) == 1:
                sym = CHAR_NAMES.get(name, name)
            else:
                die(f"unknown SendKeys name {{{body}}}")
            n = int(count) if count else 1
        elif c == "~":
            sym, n, i = "Return", 1, i + 1
        else:
            sym, n, i = CHAR_NAMES.get(c, c), 1, i + 1
        chords += ["+".join(mods + [sym])] * n
        mods = []
    if mods:
        die(f"SendKeys string ends in a modifier: {text!r}")
    return chords


def cmd_launch(rest):
    if not EXE.exists():
        die(f"{EXE.relative_to(REPO)} not found: dotnet build src/U9Editor.App first")
    if editor_pids():
        die("an editor is already running: 'stop' it first")
    LOG.parent.mkdir(exist_ok=True)
    with open(LOG, "w") as log:
        proc = subprocess.Popen([str(EXE), *(rest or DEFAULT_ARGS)], cwd=REPO, stdout=log, stderr=subprocess.STDOUT,
                                stdin=subprocess.DEVNULL, start_new_session=True)
    win = None
    for _ in range(60):
        time.sleep(0.5)
        if proc.poll() is not None:
            die(f"the editor exited with code {proc.returncode}: see {LOG.relative_to(REPO)}")
        r = subprocess.run(["xdotool", "search", "--onlyvisible", "--pid", str(proc.pid)], capture_output=True, text=True)
        if r.stdout.split():
            win = max(r.stdout.split(), key=area)
            break
    if not win:
        die("U9Editor did not open a window in 30 s")
    # the compositor places new windows where it likes; park it at the top left (under any top panel)
    xdo("windowmove", win, 0, 0, check=False)
    xdo("windowactivate", "--sync", win, check=False)
    # the window appears in ~2 s; Britannia's models take a few more to build
    time.sleep(10)
    x, y, w, h = geometry(win)
    # the first click the window gets after it opens does nothing (checked: the second, same spot, selects):
    # spend it on the status bar's left end
    move_to(win, 20, h - 10)
    press()
    time.sleep(0.2)
    print(f"launched pid {proc.pid}, window {win} {w} x {h} at {x},{y}; log {LOG.relative_to(REPO)}")


def cmd_shot(rest):
    if not rest:
        die("shot <png> [x y w h]")
    from PIL import Image
    from Xlib import X, display

    win = select_window()
    time.sleep(0.1)
    d = display.Display()
    xw = d.create_resource_object("window", int(win))
    g = xw.get_geometry()
    raw = xw.get_image(0, 0, g.width, g.height, X.ZPixmap, 0xFFFFFFFF)
    img = Image.frombytes("RGB", (g.width, g.height), raw.data, "raw", "BGRX")
    if len(rest) >= 5:
        x, y, w, h = map(int, rest[1:5])
        img = img.crop((x, y, x + w, y + h))
    img.save(rest[0])
    print(f"window {g.width} x {g.height} -> {rest[0]} ({img.width} x {img.height})")


def cmd_move(rest):
    win = select_window()
    x, y = int(rest[0]), int(rest[1])
    move_to(win, x, y)
    # a second, one-pixel move makes sure the editor sees a motion event at the spot
    move_to(win, x + 1, y)


def cmd_click(rest, button=1):
    win = select_window()
    mod = modifier(rest[2] if len(rest) > 2 else None)
    move_to(win, rest[0], rest[1])
    if mod:
        xdo("keydown", mod)
        time.sleep(0.05)
    press(button)
    if mod:
        time.sleep(0.05)
        xdo("keyup", mod)


def cmd_dclick(rest):
    win = select_window()
    move_to(win, rest[0], rest[1])
    for _ in range(2):
        xdo("mousedown", 1)
        time.sleep(0.03)
        xdo("mouseup", 1)
        time.sleep(0.06)


def cmd_down(rest):
    move_to(select_window(), rest[0], rest[1])
    xdo("mousedown", 1)


def cmd_up(rest):
    move_to(select_window(), rest[0], rest[1])
    xdo("mouseup", 1)


def cmd_drag(rest):
    win = select_window()
    x1, y1, x2, y2 = map(int, rest[:4])
    mod = modifier(rest[4] if len(rest) > 4 else None)
    move_to(win, x1, y1)
    if mod:
        xdo("keydown", mod)
        time.sleep(0.05)
    xdo("mousedown", 1)
    time.sleep(0.1)
    for i in range(1, 21):
        move_to(win, x1 + (x2 - x1) * i / 20, y1 + (y2 - y1) * i / 20)
    time.sleep(0.1)
    xdo("mouseup", 1)
    if mod:
        time.sleep(0.05)
        xdo("keyup", mod)


def cmd_wheel(rest):
    win = select_window()
    move_to(win, rest[0], rest[1])
    n = int(rest[2])
    xdo("click", "--repeat", abs(n), "--delay", 60, 4 if n > 0 else 5)


def cmd_key(rest):
    select_window()
    for chord in sendkeys(" ".join(rest)):
        xdo("key", "--clearmodifiers", chord)
        time.sleep(0.03)


def cmd_keys(rest):
    select_window()
    xdo("key", "--clearmodifiers", "--delay", 40, *rest)


def cmd_type(rest):
    select_window()
    xdo("type", "--delay", 30, " ".join(rest))


def cmd_where(rest):
    win = find_window()
    x, y, w, h = geometry(win)
    print(f"window {win} {w} x {h} at {x},{y}: {xdo('getwindowname', win)}")


def cmd_stop(rest):
    pids = editor_pids()
    for pid in pids:
        os.kill(pid, signal.SIGKILL)
    print(f"stopped {len(pids)}" if pids else "not running")


COMMANDS = {
    "launch": cmd_launch, "shot": cmd_shot, "move": cmd_move, "click": cmd_click,
    "rclick": lambda r: cmd_click(r, 3), "dclick": cmd_dclick, "down": cmd_down, "up": cmd_up,
    "drag": cmd_drag, "wheel": cmd_wheel, "key": cmd_key, "keys": cmd_keys, "type": cmd_type,
    "where": cmd_where, "stop": cmd_stop,
}

if __name__ == "__main__":
    if len(sys.argv) < 2 or sys.argv[1] not in COMMANDS:
        sys.exit(__doc__)
    if not shutil.which("xdotool"):
        die("xdotool is not installed (sudo apt install xdotool)")
    if not os.environ.get("DISPLAY"):
        die("no DISPLAY: run it from the desktop session (XWayland sets DISPLAY)")
    COMMANDS[sys.argv[1]](sys.argv[2:])
