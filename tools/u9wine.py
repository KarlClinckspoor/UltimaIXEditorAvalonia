"""Shared pieces of the in-game test scripts (game_test.py, arena_test.py): the game folder, its files found
whatever their case (the game was made for Windows: Default.kmp, static/SAPPEAR.FLX ...), and running u9.exe
under Wine in a prefix of its own, so stopping it (wineserver -k) touches nothing else.

Environment: U9_WINEPREFIX (default ~/.local/share/wineprefixes/u9), U9_WINE (default wine).
"""
import os
import pathlib
import re
import shutil
import subprocess
import sys
import time

sys.stdout.reconfigure(line_buffering=True)  # progress shows up when run in the background too

REPO = pathlib.Path(__file__).resolve().parent.parent
PREFIX = pathlib.Path(os.environ.get("U9_WINEPREFIX", pathlib.Path.home() / ".local/share/wineprefixes/u9"))
WINE = os.environ.get("U9_WINE", "wine")
# Debian and Ubuntu keep wineserver off PATH
WINESERVER = shutil.which("wineserver") or next(
    (p for p in ("/usr/lib/x86_64-linux-gnu/wine/wineserver", "/usr/lib/wine/wineserver") if os.path.exists(p)),
    "wineserver")
# dsound: U9GL's loader; ddraw: GOG's wrapper beside u9.exe. Wine prefers its own copies of both unless told.
DLL_OVERRIDES = "dsound=n,b;ddraw=n,b"
LATIN1 = "latin-1"
DESKTOP_NAME = "u9"  # the Wine virtual desktop the game runs in; u9game.py sends keys into the same one


def die(msg):
    print(msg, file=sys.stderr)
    sys.exit(1)


def find_file(game, rel):
    """The game folder's own spelling of rel (a/b/c, any case), or the path as given when there is none."""
    here = pathlib.Path(game)
    parts = pathlib.PurePosixPath(rel.replace("\\", "/")).parts
    for i, part in enumerate(parts):
        hit = None
        if here.is_dir():
            hit = next((c for c in here.iterdir() if c.name.lower() == part.lower()), None)
        if hit is None:
            return here.joinpath(*parts[i:])
        here = hit
    return here


def read_text(path):
    return pathlib.Path(path).read_bytes().decode(LATIN1)


def write_text(path, text):
    pathlib.Path(path).write_bytes(text.encode(LATIN1))


def bind_cheats(text, binds):
    """Puts key lines (CRLF-ended) at the top of a key map's [CHEAT COMMANDS] section."""
    m = re.search(r"\[CHEAT COMMANDS\]\r?\n", text)
    if not m:
        die("the key map has no [CHEAT COMMANDS] section")
    return text[:m.end()] + "".join(b + "\r\n" for b in binds) + text[m.end():]


def wine_env():
    env = dict(os.environ)
    env["WINEPREFIX"] = str(PREFIX)
    env["WINEDLLOVERRIDES"] = DLL_OVERRIDES
    env.setdefault("WINEDEBUG", "-all")
    return env


def ensure_prefix():
    if not (PREFIX / "system.reg").exists():
        print(f"Making the Wine prefix {PREFIX} (once) ...")
        PREFIX.mkdir(parents=True, exist_ok=True)
        subprocess.run([WINE, "wineboot", "-i"], env=wine_env(), check=True,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        subprocess.run([WINESERVER, "-w"], env=wine_env())


def temp_dir():
    """The prefix's %TEMP%, where U9GL writes u9log.txt."""
    return PREFIX / "drive_c/users" / os.environ.get("USER", "user") / "AppData/Local/Temp"


KEYS_SRC = REPO / "tools/u9keys.c"
KEYS_EXE = REPO / "analysis/u9keys.exe"
KEYS_DIR = REPO / "analysis/u9keys"  # cmd.txt / done.txt between u9game.py and the u9keys server
MINGW_GCC = os.environ.get("U9_MINGW_GCC") or shutil.which("i686-w64-mingw32-gcc") or str(REPO.parent / "decomp_tools/mingw32/bin/gcc")


def win_path(p):
    return "Z:" + str(pathlib.Path(p).resolve()).replace("/", "\\")


def keys_exe():
    """tools/u9keys.c built (again when the source is newer) with MinGW."""
    if not KEYS_EXE.exists() or KEYS_EXE.stat().st_mtime < KEYS_SRC.stat().st_mtime:
        KEYS_EXE.parent.mkdir(exist_ok=True)
        subprocess.run([MINGW_GCC, "-O2", "-s", "-mwindows", "-o", str(KEYS_EXE), str(KEYS_SRC)], check=True)
    return KEYS_EXE


def start_game(game, desktop="1280x960", log=None, keys=True):
    """Starts u9.exe under Wine; desktop WxH runs it in a Wine virtual desktop window (empty: no desktop).
    keys: first start the u9keys server in the same desktop, so u9game.py can send keys (see u9keys.c for why it
    has to be running before the game)."""
    ensure_prefix()
    exe = find_file(game, "u9.exe")
    head = [WINE] + (["explorer", f"/desktop={DESKTOP_NAME},{desktop}"] if desktop else [])
    out = open(log, "wb") if log else subprocess.DEVNULL
    if keys:
        shutil.rmtree(KEYS_DIR, ignore_errors=True)
        KEYS_DIR.mkdir(parents=True)
        subprocess.Popen(head + [str(keys_exe()), "serve", win_path(KEYS_DIR)], env=wine_env(),
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
        time.sleep(2)
    return subprocess.Popen(head + [str(exe)], cwd=game, env=wine_env(), stdout=out, stderr=subprocess.STDOUT,
                            start_new_session=True)


def game_running():
    """Whether u9.exe or u9-mod.exe runs in the test prefix (other sessions' Wine prefixes are not ours)."""
    r = subprocess.run(["pgrep", "-f", r"u9(-mod)?\.exe"], capture_output=True, text=True)
    for pid in r.stdout.split():
        try:
            env = pathlib.Path(f"/proc/{pid}/environ").read_bytes().split(b"\0")
        except OSError:
            continue
        if f"WINEPREFIX={PREFIX}".encode() in env:
            return True
    return False


def stop_game():
    """Ends every Windows process in the test prefix (the game, its explorer desktop)."""
    if PREFIX.exists():
        subprocess.run([WINESERVER, "-k"], env=wine_env(), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        time.sleep(1)


def wait_game(proc, minutes):
    """Waits for the game to exit, closing it after minutes (0: wait for ever). True when it was closed here."""
    deadline = time.time() + minutes * 60 if minutes > 0 else None
    time.sleep(5)
    while proc.poll() is None or game_running():
        if deadline and time.time() > deadline:
            stop_game()
            return True
        time.sleep(2)
    return False


def copy(src, dst):
    pathlib.Path(dst).parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, dst)
