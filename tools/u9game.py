#!/usr/bin/env python3
"""Drives u9.exe running under Wine (started by tools/game_test.py) for in-game tests.

  python3 tools/u9game.py tap <key> [<key> ...]   press keys one after another: esc, enter, space, up, down, left,
                                                  right, home, end, pageup, pagedown, insert, delete, a..z, 0..9,
                                                  f1..f12, backquote, or ctrl+<key> (ctrl+delete pulls the camera
                                                  way out, ctrl+end out a step)
  python3 tools/u9game.py type "<text>"           a console line, letter by letter, then Enter (opens no console)
  python3 tools/u9game.py hold <key> <ms>         hold a key down (walking: hold up 1500)
  python3 tools/u9game.py shot                    Ctrl+P in the game: U9GL's own picture of the frame, moved to
                                                  analysis/shots/u9game-<n>.png (needs a world showing)
  uv run --with python-xlib --with pillow tools/u9game.py xshot [out.png]
                                                  the Wine desktop window as it is (movies and menus too)
  python3 tools/u9game.py log [<n>]               the last n lines (default 15) of U9GL's log
  python3 tools/u9game.py hours <n>               pass n hours with the game's own cheat (Ctrl+H, bound by game_test.py)
  python3 tools/u9game.py quit                    Ctrl+X, Enter

Keys go through the u9keys server (tools/u9keys.c) that game_test.py --run starts in the game's Wine desktop (keybd_event
with scan codes, as the game reads them), built with MinGW (U9_MINGW_GCC, default ../decomp_tools/mingw32/bin/gcc).
The game draws its own cursor, so there are no mouse clicks: use keys.
"""
import os
import pathlib
import subprocess
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import u9wine as w

SHOTS = w.REPO / "analysis/shots"
TYPEABLE = {" ": "space", "-": "minus", ".": "period", ",": "comma", "/": "slash"}


def keys(*args):
    """Hands one command to the u9keys server that game_test.py --run started in the game's Wine desktop, and waits
    for its answer (done.txt, ending "exit <code>"). Printed lines (list) are passed on."""
    cmd, tmp, done = w.KEYS_DIR / "cmd.txt", w.KEYS_DIR / "cmd.tmp", w.KEYS_DIR / "done.txt"
    if not w.KEYS_DIR.is_dir():
        w.die("no u9keys server: start the game with game_test.py --run")
    done.unlink(missing_ok=True)
    tmp.write_text(" ".join(args) + "\n")
    tmp.replace(cmd)
    deadline = time.time() + 30 + sum(int(a) for a in args if a.isdigit()) / 1000
    while time.time() < deadline:
        if done.exists():
            lines = done.read_text(errors="replace").strip().splitlines()
            done.unlink()
            for line in lines[:-1]:
                print(line)
            if lines[-1:] != ["exit 0"]:
                w.die(f"u9keys: {lines[-1:]}")
            return
        time.sleep(0.1)
    w.die("u9keys did not answer (is the game running?)")


def log_lines(n):
    log = w.temp_dir() / "u9log.txt"
    if not log.exists():
        w.die(f"no {log}")
    return log.read_bytes().decode("latin-1").splitlines()[-n:]


def shot(game):
    before = {p.name for p in game.glob("u9-*-after.png")}
    keys("tap", "ctrl+p")
    for _ in range(40):
        new = [p for p in game.glob("u9-*-after.png") if p.name not in before]
        if new:
            time.sleep(0.4)
            SHOTS.mkdir(parents=True, exist_ok=True)
            to = SHOTS / f"u9game-{int(time.time())}-{new[0].stem.split('-')[1]}.png"  # u9-<n>-after: n restarts each run
            new[0].replace(to)
            return to
        time.sleep(0.25)
    w.die("no screenshot appeared (is gl_screenshot = 2 set, and a world showing?)")


def xshot(out):
    from Xlib import X, display
    from PIL import Image
    d = display.Display(os.environ.get("DISPLAY", ":0"))

    def walk(win):
        try:
            yield win, win.get_wm_name() or "", win.get_geometry(), win.get_attributes()
            for k in win.query_tree().children:
                yield from walk(k)
        except Exception:
            return

    hits = [(win, geo) for win, name, geo, attrs in walk(d.screen().root)
            if "wine desktop" in name.lower() and attrs.map_state == X.IsViewable]
    if not hits:
        w.die("no Wine desktop window (start the game with game_test.py --run)")
    win, geo = max(hits, key=lambda h: h[1].width * h[1].height)
    raw = win.get_image(0, 0, geo.width, geo.height, X.ZPixmap, 0xFFFFFFFF)
    Image.frombytes("RGB", (geo.width, geo.height), raw.data, "raw", "BGRX").save(out)
    return out


def main():
    if len(sys.argv) < 2:
        w.die(__doc__)
    cmd, rest = sys.argv[1], sys.argv[2:]
    game = w.REPO / "gamedata"
    if cmd == "tap":
        keys("tap", *rest)
    elif cmd == "type":
        keys("tap", *[TYPEABLE.get(c, c) for c in " ".join(rest)], "enter")
    elif cmd == "hold":
        keys("hold", rest[0], rest[1])
    elif cmd == "front":
        keys("front")
    elif cmd == "list":
        keys("list")
    elif cmd == "shot":
        print(shot(game))
    elif cmd == "xshot":
        SHOTS.mkdir(parents=True, exist_ok=True)
        print(xshot(rest[0] if rest else str(SHOTS / f"wine-{int(time.time())}.png")))
    elif cmd == "log":
        print("\n".join(log_lines(int(rest[0]) if rest else 15)))
    elif cmd == "hours":
        keys("tap", *["ctrl+h"] * int(rest[0]))
    elif cmd == "quit":
        keys("tap", "ctrl+x")
        time.sleep(0.8)
        keys("tap", "enter")
    else:
        w.die(__doc__)


if __name__ == "__main__":
    main()
