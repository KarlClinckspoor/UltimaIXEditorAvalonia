"""What the checks of check-u9editor share: a hidden display for every run, a copy of the game folder that can be written
to, the editor's window driven by the mouse and keys, and the Linux port run fast and without a window.

Nothing here touches the user's screen, settings or game folder, and only programs started here are ever stopped."""
import array
import json
import os
import re
import shutil
import signal
import struct
import subprocess
import time
import wave
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
BIN = "bin/Debug/net10.0"
EDITOR = REPO / "src/U9Editor.App" / BIN / "U9Editor"
MANAGER = REPO / "src/U9ModManager" / BIN / "U9ModManager"
if os.environ.get("U9_PACKAGE"):                 # a release's unpacked Linux package: its programs are the ones checked
    EDITOR, MANAGER = Path(os.environ["U9_PACKAGE"]) / "U9Editor", Path(os.environ["U9_PACKAGE"]) / "U9ModManager"
CLI = REPO / "src/U9Editor.Cli" / BIN / "u9.dll"
MODCLI = REPO / "src/U9ModManager.Cli" / BIN / "u9mod.dll"
UNITS = 128                                     # object units for one terrain point
WRITTEN = re.compile(r"(fixed|nonfixed)\.\d+$|triggers\.flx$|sappear\.flx$|text\.flx$|npc\.flx$|books.*\.flx$", re.I)


class Failed(Exception):
    pass


class Skipped(Exception):
    pass


def need(condition, message):
    if not condition:
        raise Failed(message)


def run(*args, timeout=60, env=None, cwd=None, check=True):
    r = subprocess.run([str(a) for a in args], capture_output=True, text=True, timeout=timeout, env=env, cwd=cwd, stdin=subprocess.DEVNULL)
    if check and r.returncode != 0:
        raise Failed(f"{Path(str(args[0])).name} {' '.join(map(str, args[1:4]))}: {(r.stderr or r.stdout).strip()[-400:]}")
    return r.stdout


def cli(*args):
    return run("dotnet", CLI, *args)


def objects(game, number, *options):
    """The map's objects as the CLI lists them: dicts with kind, type, x, row, z, link, model, name and lines (properties, contents)."""
    out = []
    for line in cli("objects", game, number, "--props", "--contents", *options).splitlines():
        m = re.match(r"(\w+) @\w+ type +(\d+) at +(-?[\d.]+) +(-?[\d.]+) z +(\d+)(?: link +(\d+) model +(\d+))?(?: rot \(([^)]*)\))?(?:  (.*))?$", line)
        if m:
            out.append(dict(kind=m[1], type=int(m[2]), x=float(m[3]), row=float(m[4]), z=int(m[5]), link=int(m[6] or 0), model=int(m[7] or -1),
                            rot=m[8] or "", name=m[9] or "", lines=[]))
        elif out and line.startswith("      "):
            out[-1]["lines"].append(line.strip())
    return out


def near(o, x, row, d=0.6):
    return abs(o["x"] - x) <= d and abs(o["row"] - row) <= d


def key_of(o):
    return (o["kind"], o["type"], o["x"], o["row"], o["z"], o["link"], o["model"], o["rot"], tuple(o["lines"]))


def difference(before, after):
    """(gone, new) between two object lists, whatever their order."""
    a, b = [key_of(o) for o in before], [key_of(o) for o in after]
    from collections import Counter
    ca, cb = Counter(a), Counter(b)
    return list((ca - cb).elements()), list((cb - ca).elements())


def links(game, number):
    out = []
    for line in cli("links", game, number).splitlines():
        m = re.match(r"zone type (\d+) at ([\d.]+) ([\d.]+) z (\d+) to map (\d+) link (\d+) script (\d+) arrives (?:nowhere|([\d.]+) ([\d.]+) z (\d+))", line)
        if m:
            v = [float(g) if g else None for g in m.groups()]
            out.append(dict(type=int(v[0]), x=v[1], row=v[2], z=int(v[3]), map=int(v[4]), link=int(v[5]), script=int(v[6]), arrives=v[7:10] if v[7] is not None else None))
    return out


def game_copy(source, to, models=False):
    """A game folder of links, with real copies of the files the editor and the game write to (models: of the 79 MB
    sappear.flx too; without it, a check must not replace models)."""
    source, to = Path(source).resolve(), Path(to)
    to.mkdir(parents=True)
    for e in source.iterdir():
        low = e.name.lower()
        if low in ("mods", "fixes_log.txt") or low.endswith((".orig", ".patches.json")):
            continue
        if low in ("static", "runtime"):
            (to / e.name).mkdir()
            for f in e.iterdir():
                if f.name.lower().endswith(".orig"):
                    continue
                if f.is_file() and WRITTEN.search(f.name) and (models or f.name.lower() != "sappear.flx"):
                    shutil.copyfile(f, to / e.name / f.name)
                else:
                    (to / e.name / f.name).symlink_to(f)
        elif low == "savegame":
            (to / e.name).mkdir()
        elif low == "movies":
            (to / e.name).mkdir()           # no opening movies
        elif low.endswith((".ini", ".kmp", ".txt")):
            shutil.copyfile(e, to / e.name)
        else:
            (to / e.name).symlink_to(e)
    return to


def fingerprint(folder):
    """Size and time of every file: enough to see that nothing in the game folder was written to."""
    out = {}
    for d, _, files in os.walk(folder):
        for f in files:
            s = os.lstat(os.path.join(d, f))
            out[os.path.join(d, f)] = (s.st_size, s.st_mtime_ns)
    return out


class Display:
    """A hidden X display of its own number, drawn by Mesa's software renderer."""

    def __init__(self, work, width=1450, height=950):
        self.work, self.size = Path(work), (width, height)
        r, w = os.pipe()
        self.x = subprocess.Popen(["Xvfb", "-displayfd", str(w), "-screen", "0", f"{width}x{height}x24", "+extension", "GLX", "-nolisten", "tcp"],
                                  pass_fds=[w], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        os.close(w)
        with os.fdopen(r) as f:
            number = f.readline().strip()
        need(number, "Xvfb did not start")
        self.name = ":" + number
        self.started = []
        self.env = {k: v for k, v in os.environ.items() if k not in ("WAYLAND_DISPLAY", "XAUTHORITY", "XDG_SESSION_TYPE")}
        # nothing is to be heard on the user's speakers: a stand-in for the sound player keeps what it is given, heard-*.wav
        player = self.work / "player/pw-play"
        player.parent.mkdir(parents=True, exist_ok=True)
        player.write_text(f'#!/bin/sh\ncp "$1" "{self.work}/heard-$(date +%s%N).wav"\n')
        player.chmod(0o755)
        self.env["PATH"] = f"{player.parent}:{self.env.get('PATH', '')}"
        for d in ("config", "cache", "data"):
            (self.work / d).mkdir(exist_ok=True)
        self.env.update(DISPLAY=self.name, LIBGL_ALWAYS_SOFTWARE="1", __GLX_VENDOR_LIBRARY_NAME="mesa", U9EDITOR_SOFTWARE_GL="1", SDL_AUDIODRIVER="dummy", LP_NUM_THREADS="2",
                        # no desktop portal: file dialogs open here, not on the user's screen
                        DBUS_SESSION_BUS_ADDRESS="disabled:", XDG_CONFIG_HOME=str(self.work / "config"), XDG_CACHE_HOME=str(self.work / "cache"),
                        XDG_DATA_HOME=str(self.work / "data"), U9MM_HOME=str(self.work / "manager"))

    def __enter__(self):
        return self

    def __exit__(self, wrong, *_):
        if wrong:
            try:
                self.picture("when-it-failed")
            except Exception:
                pass
        for p in reversed(self.started):
            stop(p)
        stop(self.x)

    def start(self, *args, log="program.log", cwd=None):
        with open(self.work / log, "w") as f:
            p = subprocess.Popen([str(a) for a in args], env=self.env, stdout=f, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, cwd=cwd or REPO)
        self.started.append(p)
        return p

    def xdo(self, *args, check=True):
        return run("xdotool", *args, env=self.env, check=check, timeout=20).strip()

    def windows(self, title):
        return self.xdo("search", "--onlyvisible", "--name", title, check=False).split()

    def picture(self, name):
        path = self.work / (name + ".png")
        run("ffmpeg", "-loglevel", "error", "-y", "-f", "x11grab", "-video_size", "%dx%d" % self.size, "-i", self.name, "-frames:v", "1", path, env=self.env)
        return path


def stop(p):
    if p.poll() is None:
        p.terminate()
        try:
            p.wait(5)
        except subprocess.TimeoutExpired:
            p.kill()
            p.wait()


def heard(work):
    """What the program gave the sound player, in order: for each, how loud each tenth of a second is (0 to 1)."""
    out = []
    for f in sorted(Path(work).glob("heard-*.wav")):
        with wave.open(str(f)) as w:
            n, step = w.getnchannels(), w.getframerate() // 10
            s = array.array("h", w.readframes(w.getnframes()))
        out.append([max(map(abs, s[i:i + step * n])) / 32768 for i in range(0, len(s), step * n)])
    return out


def alike(a, b):
    """Whether two pictures are the same, pixel by pixel."""
    return pixels(a) == pixels(b)


def pixels(path, crop=None):
    """Raw RGB bytes of a picture, or of the part (x, y, width, height)."""
    f = ["-vf", "crop=%d:%d:%d:%d" % (crop[2], crop[3], crop[0], crop[1])] if crop else []
    return subprocess.run(["ffmpeg", "-loglevel", "error", "-i", str(path), *f, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], capture_output=True, check=True, stdin=subprocess.DEVNULL).stdout


def colours(path, crop=None):
    """How many different colours a picture has: a blank view has a handful."""
    d = pixels(path, crop)
    return len({d[i:i + 3] for i in range(0, len(d) - 2, 3 * 7)})


def still(a, b):
    """The same picture, but for a blinking text cursor."""
    return a == b or len(a) == len(b) and sum(a[i:i + 4096] != b[i:i + 4096] for i in range(0, len(a), 4096)) <= 24


class Window:
    """A window on a hidden display. Coordinates are its own pixels, as in a picture of it without the 10-pixel edge."""

    def __init__(self, display, program, title, wait=40):
        self.d, self.p = display, program
        self.id = self.find(title, wait)
        self.focus()

    def find(self, title, wait=15):
        end = time.time() + wait
        while time.time() < end:
            w = self.d.windows(title)
            if w:
                return w[-1]
            need(self.p.poll() is None, f"the program ended before a window \"{title}\" came")
            time.sleep(0.25)
        raise Failed(f"no window \"{title}\" within {wait} s")

    def focus(self, window=None):
        # there is no window manager here to give a window the keyboard
        self.d.xdo("windowfocus", window or self.id, check=False)
        time.sleep(0.15)

    def move(self, x, y, window=None):
        self.d.xdo("mousemove", "--window", window or self.id, int(x), int(y))
        time.sleep(0.1)

    def click(self, x, y, button=1, window=None, times=1):
        self.move(x, y, window)
        for _ in range(times):
            self.d.xdo("mousedown", button)
            time.sleep(0.08)
            self.d.xdo("mouseup", button)
            time.sleep(0.08)
        time.sleep(0.3)

    def drag(self, x1, y1, x2, y2, steps=12):
        self.move(x1, y1)
        self.d.xdo("mousedown", 1)
        for i in range(1, steps + 1):
            self.d.xdo("mousemove", "--window", self.id, round(x1 + (x2 - x1) * i / steps), round(y1 + (y2 - y1) * i / steps))
            time.sleep(0.05)
        time.sleep(0.2)
        self.d.xdo("mouseup", 1)
        time.sleep(0.4)

    def key(self, *keys):
        for k in keys:
            self.d.xdo("key", k)
            time.sleep(0.3)

    def type(self, text):
        self.d.xdo("type", "--delay", "15", text)
        time.sleep(0.2)


CENTRE = (528, 466)                             # where --look points, in a window of 1400x900


SECTIONS = ("Selected object", "Properties", "Inside", "Every object of this type", "Place", "Building kit", "Prefabs", "Terrain", "Scatter", "Highways",
            "Scenes", "Find", "Map links", "Characters here")


class Editor(Window):
    """section: the one section shown below Selected object, all others closed, so that its fields are at known places."""
    def __init__(self, display, game, *options, port=None, settings=None, section=None):
        folder = display.work / "config/U9Editor"
        folder.mkdir(parents=True, exist_ok=True)
        s = dict(LinuxPort=str(port)) if port else {}
        if section:
            need(section in SECTIONS, f"no section {section}")
            shown = ("Selected object", section)
            s["Layout"] = dict(Sections=[dict(Name=n, At="Right" if n in shown else "Closed", Folded=False) for n in SECTIONS])
        s.update(settings or {})
        (folder / "settings.json").write_text(json.dumps(s))
        self.game = Path(game)
        p = display.start(EDITOR, "--gamedata", game, "--size", "1400x900", *options, log="editor.log")
        super().__init__(display, p, "U9 Editor")
        end = time.time() + 60                  # Britannia's first picture takes up to 15 s; until then all is black
        while not any(pixels(display.picture("settling"), (20, 12, 40, 12))):
            need(p.poll() is None and time.time() < end, "the window stayed black for a minute, or the editor ended")
            time.sleep(0.5)
        self.settle()
        self.click(700, 890)                   # the first click after the start does nothing
        self.focus()

    def menu(self, *letters, picture=None):
        """Opens a menu and picks from it by the underlined letters: menu("g", "c") is Game > Characters and schedules."""
        self.focus()
        self.d.xdo("key", "alt+" + letters[0])
        time.sleep(0.5)
        for i, k in enumerate(letters[1:]):
            if picture and i == len(letters) - 2:
                self.d.picture(picture)
            self.d.xdo("key", k)
            time.sleep(0.4)

    def settle(self, wait=30, first=1.5):
        """Until pictures no longer change: the map and its models are there, the last step is drawn. The large maps take
        half a second for one picture here."""
        time.sleep(first)
        end, last, same = time.time() + wait, None, 0
        while time.time() < end and same < 2:
            now = pixels(self.d.picture("settling"))
            same = same + 1 if last and still(now, last) else 0
            last = now
            time.sleep(0.4)

    def click(self, *args, **more):
        super().click(*args, **more)
        self.settle(6, 0.3)

    def drag(self, *args, **more):
        super().drag(*args, **more)
        self.settle(6, 0.3)

    def key(self, *keys):
        for k in keys:
            super().key(k)
            self.settle(6, 0.2)

    def choose(self, title, path, folder=False):
        """Types a path into the file dialog (GTK's own, as there is no desktop portal here)."""
        if folder:
            Path(path).mkdir(parents=True, exist_ok=True)
        time.sleep(1)
        end = time.time() + 20                  # the first file dialog takes GTK some seconds
        while not (w := [i for i in self.find_all(title) if i != self.id]) and self.p.poll() is None and time.time() < end:
            time.sleep(0.5)
        time.sleep(0.5)
        need(self.p.poll() is None, f"the program ended with code {self.p.poll()}")
        need(w, "no file dialog came")
        self.focus(w[-1])
        self.type("/")                          # opens the line for a path, which misses keys while it opens
        time.sleep(1)
        self.type(str(path)[1:])
        time.sleep(0.8)
        for _ in range(3):                      # folders: the first Return only goes into it
            self.d.xdo("key", "Return")
            time.sleep(0.8)
            if w[-1] not in self.find_all(title):
                break
        else:
            raise Failed("the file dialog did not close")
        self.focus()
        self.settle(10, 0.5)

    def find_all(self, title):
        return [i for i in self.d.windows(title)]

    def save(self):
        before = {f: f.stat().st_mtime_ns for d in ("static", "runtime") for f in (self.game / d).iterdir() if f.is_file()}
        self.key("ctrl+s")
        end = time.time() + 15
        while time.time() < end:
            time.sleep(0.4)
            now = {f.name for d in ("static", "runtime") for f in (self.game / d).iterdir()
                   if f.is_file() and before.get(f) != f.stat().st_mtime_ns and not f.name.endswith((".orig", ".new"))}
            if now:
                time.sleep(0.6)
                return now
        raise Failed("Ctrl+S wrote no file")


# ---- the game, through the Linux port's loader: as fast as it can, without a window

def find_port(given=None):
    """u9linux: from --port, U9_LINUX_PORT or the editor's own setting."""
    own = Path(os.environ.get("XDG_CONFIG_HOME", Path.home() / ".config")) / "U9Editor/settings.json"
    for p in (given, os.environ.get("U9_LINUX_PORT"), json.loads(own.read_text(encoding="utf-8-sig")).get("LinuxPort") if own.exists() else None):
        if p:
            need(Path(p).is_file(), f"{p} is not there")
            return Path(p).resolve()
    return None


def rebuilt(port):
    """The port's rebuilt program, where the editor looks for it too."""
    return next((p for n in ("u9_clang.exe", "u9_hybrid.exe") for p in (port.parent / n, port.parent / "../.." / n) if p.is_file()), None)


def at(t, map_number, x, row, z):
    """Script lines that put the Avatar on a map at second t. x and row are terrain points, z object units."""
    return [f"{t} 4DF250 ecx={map_number}", f"{t} 49ED20 ecx=*850228 $ 0 0 ({x * UNITS:.1f},{row * UNITS:.1f},{z:.1f}) (0.0,0.0,0.0,1.0) 0",
            f"{t} 5BEC10 ecx=0x13206D8"]        # ends the fade of the house, which would leave the screen black


def play(port, game, work, calls, keys=(), frames=600, program="u9.exe", timeout=55):
    """Runs a new game with calls (seconds) and keys (frames, 30 a second); returns (events, log lines)."""
    work = Path(work)
    work.mkdir(parents=True, exist_ok=True)
    (work / "calls.txt").write_text("\n".join(calls) + "\n")
    (work / "keys.txt").write_text("\n".join([f"{f} {k}" for f, k in sorted(keys)] + [f"{frames} end"]) + "\n")
    env = {k: v for k, v in os.environ.items() if k not in ("DISPLAY", "WAYLAND_DISPLAY")}
    env.update(U9_TEST=str(work / "calls.txt"), U9_SIM=str(work / "keys.txt"), U9_SIM_EVENTS=str(work / "events.txt"), SDL_AUDIODRIVER="dummy")
    with open(work / "game.log", "w") as f:
        p = subprocess.Popen([str(port), str(program)], cwd=game, env=env, stdout=f, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL)
        try:
            p.wait(timeout)
        except subprocess.TimeoutExpired:
            stop(p)
            raise Failed(f"the game did not come to frame {frames} within {timeout} s (see {work}/game.log)")
    log = (work / "game.log").read_text(errors="replace").splitlines()
    crash = [l for l in log if "signal" in l]
    need(not crash, f"the game crashed: {crash[0] if crash else ''}")
    return [l.split() for l in (work / "events.txt").read_text(errors="replace").splitlines()], log


def shown(log):
    """The numbers that "show" lines of the script wrote into the log, in order."""
    out = []
    for l in log:
        m = re.match(r"test: = ([0-9a-f]+) \(", l)
        if m:
            out.append(int(m[1], 16))
    return out
