#!/usr/bin/env python3
"""Puts a locally built, patched U9GL (branch spawn-cheats of tgwUltima9GL, built with its u9gl/build.sh) into the
game folder for a test run, starting at a map point with the game's own fly and invulnerability cheats on;
--uninstall takes it all out again and puts Options.ini and Default.kmp back.

  python3 tools/game_test.py --map 9 --x 467 --row 505 [--height 600] [--run [--minutes 3]]
  python3 tools/game_test.py --no-start --no-fly --no-god --run     (a plain new game: its opening scene on Earth)
  python3 tools/game_test.py --uninstall

X and Row are terrain points, as the editor shows them; Height (object units) is optional: without it the Avatar
lands on the terrain (which can be a riverbed or under a castle floor). In the game, Ctrl+P saves the frame as
u9-<n>-after.png in the game folder, the console (Ctrl+`) takes "fly", "god", "pos" and
"tppos <map> <x> <y> [<z>]", and U9GL logs to u9log.txt in the Wine prefix's %TEMP% ("CONSOLE start: ..." lines).
The key map gets ctrl+h = pass_one_hour, another of the game's own cheats, for daylight.
A new game starts on Earth (map 14), and going from there straight to Moonglow (map 4) shuts the game down: start
on Britannia and use tppos for other maps.

--run starts u9.exe under Wine (see u9wine.py) in a virtual desktop window; with --minutes it closes the game after
that long and uninstalls (--keep leaves U9GL in). Movies/intro.dat is renamed for the run, so a new game skips its
3-minute opening movie (--keep-intro leaves it).
"""
import argparse
import pathlib
import re
import shutil
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import u9wine as w

TEST_KEYS = """
# ---- set by tools/game_test.py ----
rasterizer5 = 1
own_renderer_life = 1
glide_present = 0
gl_detach = 1
loader = 1
loader_dll = u9log.dll
depth_mode = 2
gl_window_w = 1280
gl_window_h = 960
gl_window_x = 0
gl_window_y = 0
gl_screenshot = 2
# under Wine the game and U9GL's window pass the activation back and forth, and the game minimises itself on losing it
gl_background_play = 1
start_at = {start}
start_fly = {fly}
start_god = {god}
"""


HIDDEN = ".hidden-by-game-test"


def intro_hidden(game):
    """Movies/intro.dat renamed out of the game's way: without it the new game skips the opening movie (about 3
    minutes, which under Wine Esc does not always skip). Renamed in place, so the game's file never leaves its folder."""
    movies = w.find_file(game, "Movies")
    return movies / (w.find_file(game, "Movies/intro.dat").name + HIDDEN)


def uninstall(game, backup):
    if not backup.exists():
        print(f"Nothing to undo: no {backup}. A U9GL that this script did not put there stays.")
        return
    w.stop_game()
    for name in ("dsound.dll",):
        p = w.find_file(game, name)
        if p.exists():
            p.unlink()
    shutil.rmtree(game / "u9gl", ignore_errors=True)
    if (backup / "u9gl").exists():
        (backup / "u9gl").rename(game / "u9gl")
    hidden = intro_hidden(game)
    if hidden.exists():
        hidden.rename(hidden.with_name(hidden.name[:-len(HIDDEN)]))
        print("Movies/intro.dat put back.")
    if (backup / "Options.ini").exists():
        w.copy(backup / "Options.ini", w.find_file(game, "Options.ini"))
        if (backup / "default.kmp").exists():
            w.copy(backup / "default.kmp", w.find_file(game, "default.kmp"))
        shutil.rmtree(backup)
    print("U9GL taken out; Options.ini and Default.kmp put back.")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--map", type=int, default=9)
    ap.add_argument("--x", type=float, default=467)
    ap.add_argument("--row", type=float, default=505)
    ap.add_argument("--height", type=int, default=-1)
    ap.add_argument("--no-fly", action="store_true")
    ap.add_argument("--no-god", action="store_true")
    ap.add_argument("--no-start", action="store_true")
    ap.add_argument("--keep-intro", action="store_true", help="leave Movies/intro.dat in: a new game plays its opening movie")
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--minutes", type=float, default=0, help="with --run: close the game after this long, then uninstall")
    ap.add_argument("--keep", action="store_true", help="with --minutes: leave U9GL in after the run")
    ap.add_argument("--desktop", default="1280x960", help="Wine virtual desktop size; empty for none")
    ap.add_argument("--uninstall", action="store_true")
    ap.add_argument("--game", default=str(w.REPO / "gamedata"))
    ap.add_argument("--u9gl", default=str(w.REPO.parent / "u9gl-src/u9gl/out"))
    a = ap.parse_args()

    game = pathlib.Path(a.game).resolve()
    backup = game / "u9gl-test.backup"
    if a.uninstall:
        uninstall(game, backup)
        return

    out = pathlib.Path(a.u9gl).resolve()
    for f in ("u9log.dll", "dsound.dll", "u9gl.ini"):
        if not (out / f).exists():
            w.die(f"{out} has no {f}: build U9GL first (u9gl/build.sh)")
    if w.find_file(game, "dsound.dll").exists() and not backup.exists():
        w.die("There is already a dsound.dll beside u9.exe that this script did not put there.")

    if not backup.exists():
        backup.mkdir()
        w.copy(w.find_file(game, "Options.ini"), backup / "Options.ini")
        w.copy(w.find_file(game, "default.kmp"), backup / "default.kmp")
        if (game / "u9gl").exists():
            (game / "u9gl").rename(backup / "u9gl")  # somebody's own, with its settings
    (game / "u9gl").mkdir(exist_ok=True)
    for f in ("u9log.dll", "dsound.dll"):
        w.copy(out / f, game / "u9gl" / f)
    w.copy(out / "dsound.dll", game / "dsound.dll")
    w.copy(out / "u9gl.ini", game / "u9gl/u9gl.defaults.ini")
    intro = w.find_file(game, "Movies/intro.dat")
    if not a.keep_intro and intro.exists():
        intro.rename(intro_hidden(game))  # --uninstall renames it back

    start = f"{a.map},{round(a.x * 128)},{round(a.row * 128)}" + (f",{a.height}" if a.height >= 0 else "")
    if a.no_start:
        start = ""  # U9GL ignores an empty start_at: the new game plays its own opening on Earth
    # what U9GL's launcher sets for its OpenGL renderer in its own window, then the test's own keys (later lines win)
    ini = w.read_text(out / "u9gl.ini") + TEST_KEYS.format(start=start, fly=0 if a.no_fly else 1, god=0 if a.no_god else 1)
    w.write_text(game / "u9gl/u9gl.ini", ini)

    # the game's own hour cheat on ctrl+h, under the key map's empty [CHEAT COMMANDS] section
    kmp = w.read_text(backup / "default.kmp")
    if "pass_one_hour" not in kmp:
        kmp = w.bind_cheats(kmp, ["ctrl+h = pass_one_hour"])
    w.write_text(w.find_file(game, "default.kmp"), kmp)

    opt = w.find_file(game, "Options.ini")
    text = w.read_text(opt)
    text = re.sub(r"(?m)^Game Rasterizer=[^\r\n]*", "Game Rasterizer=3", text)
    text = re.sub(r"(?m)^GameScreenDepth=[^\r\n]*", "GameScreenDepth=16", text)
    w.write_text(opt, text)
    print(f"U9GL put in; a new game or a loaded save starts at map {a.map} ({a.x}, {a.row}) = start_at {start}"
          + ("" if a.no_fly else ", flying") + ("" if a.no_god else ", invulnerable") + ".")

    if a.run:
        log = w.temp_dir() / "u9log.txt"
        if log.exists():
            log.unlink()
        proc = w.start_game(game, a.desktop, log=w.REPO / "analysis/wine-run.log")
        print(f"Started u9.exe under Wine (prefix {w.PREFIX}). Esc skips the intro; U9GL logs to {log}.")
        if a.minutes > 0:
            closed = w.wait_game(proc, a.minutes)
            print("Time is up: game closed." if closed else "The game has exited.")
            if not a.keep:
                uninstall(game, backup)


if __name__ == "__main__":
    main()
