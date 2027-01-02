#!/usr/bin/env python3
"""Puts a test arena into the game folder: a flat new map 91 with creatures set against each other (each its own
team through its link number), the Avatar in a small box of walls and out of their target lists, plus whatever data
edits that test makes. A new game starts on the arena through the game's own developer start option ([Game] Start=
in Options.ini). --uninstall puts everything back.

  python3 tools/arena_test.py                                  # list the tests
  python3 tools/arena_test.py --test 02-crab-vs-hound --run
  python3 tools/arena_test.py --uninstall

--run starts u9.exe under Wine (see u9wine.py) and waits: after --minutes (default 2) it closes the game, and either
way, once the game has exited, it takes the arena out again (--keep leaves it in for another run).

Each test is a folder in analysis/arena-tests (local only: they hold game data; its README says what each one does
and how it went). Originals go to <game>/_arena_backup.

--cheats binds the game's own developer cheats in Default.kmp for the run (put back with the rest):
Ctrl+Y fly (through walls and ground), Ctrl+U invulnerable, Ctrl+H pass one hour.
"""
import argparse
import pathlib
import re
import shutil
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import u9wine as w

REPLACED = ["runtime/NPC.FLX", "static/sappear.flx", "sound/SFXTMPL.FLX", "Options.ini", "default.kmp"]
ADDED = ["static/terrain.91", "static/fixed.91", "runtime/nonfixed.91", "arena.ini"]
DATA = ["runtime/NPC.FLX", "static/sappear.flx", "sound/SFXTMPL.FLX"]


def uninstall(game, backup):
    if not backup.exists():
        print(f"Nothing to undo: no {backup}.")
        return
    for rel in REPLACED:
        b = backup / rel
        if b.exists():
            w.copy(b, w.find_file(game, rel))
    for rel in ADDED:
        p = w.find_file(game, rel)
        if p.exists():
            p.unlink()
    # the run writes into savegame (a new game: nonfixed.*, start.dat ...), also over files that were there
    sg, before = w.find_file(game, "savegame"), backup / "savegame"
    if sg.is_dir():
        for f in sg.iterdir():
            if f.is_file() and not (before / f.name).exists():
                f.unlink()
                print(f"removed savegame/{f.name}")
    if before.is_dir():
        for f in before.iterdir():
            w.copy(f, sg / f.name)
    shutil.rmtree(backup)
    print("Arena taken out; NPC.FLX, sappear.flx, SFXTMPL.FLX, Options.ini and Default.kmp are the originals again.")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--test", default="")
    ap.add_argument("--game", default=str(w.REPO / "gamedata"))
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--minutes", type=float, default=2)
    ap.add_argument("--keep", action="store_true")
    ap.add_argument("--uninstall", action="store_true")
    ap.add_argument("--cheats", action="store_true")
    ap.add_argument("--desktop", default="1280x960", help="Wine virtual desktop size; empty for none")
    a = ap.parse_args()

    game = pathlib.Path(a.game).resolve()
    tests = w.REPO / "analysis/arena-tests"
    backup = game / "_arena_backup"
    if a.uninstall:
        uninstall(game, backup)
        return
    if not a.test:
        print(f"Tests in {tests}:")
        for d in sorted(tests.iterdir()):
            if (d / "arena.ini").exists():
                print(f"  {d.name}")
        print("Install one with --test <name> (--run also starts the game).")
        return

    stage = tests / a.test
    if backup.exists():
        w.die(f"{backup} exists: the arena is already in (run --uninstall first).")
    for rel in ADDED:
        if not w.find_file(stage, rel).exists():
            w.die(f"{stage} has no {rel}.")
    data = [rel for rel in DATA if w.find_file(stage, rel).exists()]  # the rest stay the game's own
    for rel in ADDED:
        if w.find_file(game, rel).exists():
            w.die(f"{w.find_file(game, rel)} already exists; not overwriting it.")

    for rel in REPLACED:
        w.copy(w.find_file(game, rel), backup / rel)
    sg = w.find_file(game, "savegame")
    (backup / "savegame").mkdir()
    for f in sg.iterdir() if sg.is_dir() else []:
        if f.is_file():
            w.copy(f, backup / "savegame" / f.name)

    for rel in data:
        w.copy(w.find_file(stage, rel), w.find_file(game, rel))
    for rel in ADDED:
        w.copy(w.find_file(stage, rel), w.find_file(game, rel))

    # [Game] Start=<path of arena.ini as Windows sees it>: the game's developer start reads it as the new game's start
    opt = w.find_file(game, "Options.ini")
    ini_path = "Z:" + str(w.find_file(game, "arena.ini")).replace("/", "\\")
    lines = w.read_text(opt).split("\r\n")
    in_game = done = False
    for i, line in enumerate(lines):
        m = re.match(r"^\s*\[(.+)\]", line)
        if m:
            in_game = m.group(1).lower() == "game"
        elif in_game and re.match(r"^\s*Start\s*=", line):
            lines[i] = f"Start={ini_path}"
            done = True
    if not done:
        w.die("Options.ini has no Start= line in [Game]; nothing changed there (run --uninstall).")
    w.write_text(opt, "\r\n".join(lines))

    if a.cheats:
        kmp_file = w.find_file(game, "default.kmp")
        kmp = w.bind_cheats(w.read_text(kmp_file),
                            ["ctrl+y = toggle_avatar_fly", "ctrl+u = toggle_avatar_invulnerable", "ctrl+h = pass_one_hour"])
        w.write_text(kmp_file, kmp)
        print("Cheats bound: Ctrl+Y fly, Ctrl+U invulnerable, Ctrl+H pass one hour.")
    print(f"Arena in: a new game starts on map 91 (Options.ini [Game] Start={ini_path}). --uninstall puts everything back.")

    if a.run:
        proc = w.start_game(game, a.desktop, log=w.REPO / "analysis/wine-run.log")
        print(f"u9.exe started under Wine; closing it after {a.minutes} minutes.")
        closed = w.wait_game(proc, a.minutes)
        print("Time is up: game closed." if closed else "The game has exited.")
        if not a.keep:
            uninstall(game, backup)


if __name__ == "__main__":
    main()
