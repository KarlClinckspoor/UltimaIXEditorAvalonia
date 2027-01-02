#!/usr/bin/env python3
"""Checks of the U9 Editor's window, the mod manager and what the game makes of the editor's changes. From the repo root:

  python3 .claude/skills/check-u9editor/checks.py list
  python3 .claude/skills/check-u9editor/checks.py run [NAME...] [--gamedata DIR] [--port U9LINUX] [--jobs 3] [--out DIR]
  python3 .claude/skills/check-u9editor/checks.py do [editor options] -- STEP...

`run` without names runs all of them, several at a time, on hidden displays, and ends with one line each: PASS, FAIL, LOOK (it
worked, and a picture has to be looked at) or SKIP. Pictures and logs stay in --out. `do` starts the editor on a hidden
display with these options and does the steps: click:X,Y rclick:X,Y dclick:X,Y drag:X,Y,X,Y move:X,Y key:ctrl+z type:TEXT
wait:SECONDS save shot:NAME. Needs Xvfb, xdotool, ffmpeg and a built solution; the game checks need the Linux port's u9linux.
"""
import argparse
import gzip
import json
import math
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import time
import traceback
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from harness import *                                                                  # noqa: E402,F403
from harness import CENTRE, CLI, EDITOR, MANAGER, MODCLI, REPO, UNITS, Display, Editor, Failed, Skipped, Window, stop   # noqa: E402

CHECKS = {}


def check(text, port=False):
    def add(f):
        CHECKS[f.__name__] = (f, text, port)
        return f
    return add


class Look(Exception):
    """The check went through; what is left is to look at these pictures."""


# ---- the editor's window

def changed(c, game, number, *options):
    return difference(objects(c.gamedata, number, *options), objects(game, number, *options))


def drag_and_back(c, number, x, row, type_, click, to):
    """Drags an object in the 3D view, saves, takes it back, saves; returns (before, after) as key_of tuples."""
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", number, "--look", f"{x},{row}", "--distance", 8, "--pitch", 40)
        e.click(*click)
        d.picture("1-selected")
        e.key("2")
        e.drag(*click, *to)
        d.picture("2-dragged")
        files = e.save()
        need(files == {f"nonfixed.{number}"}, f"saving wrote {sorted(files)}, not only nonfixed.{number}")
        gone, new = changed(c, g, number, "nonfixed")
        need(len(gone) == len(new) == 1, f"{len(gone)} objects changed instead of one")
        need(gone[0][1] == new[0][1] == type_, f"type {gone[0][1]} was moved, not {type_}")
        need(gone[0][5:] == new[0][5:], f"more than the place changed: {gone[0]} -> {new[0]}")
        far = abs(gone[0][2] - new[0][2]) + abs(gone[0][3] - new[0][3])
        need(0.3 < far < 12, f"it went {far:.2f} points")
        e.key("ctrl+z")
        e.save()
        left = changed(c, g, number, "nonfixed")
        need(left == ([], []), f"undo did not bring it back: {left}")
    return gone[0], new[0]


@check("an object at 400% size: clicked and dragged in the 3D view, saved with its size, taken back")
def resized(c):
    a, b = drag_and_back(c, 9, 594.55, 279.68, 3468, (528, 440), (440, 520))
    need(any(l.startswith("Scale") for l in b[8]), "it has no Scale property")
    raise Look(f"doll {a[2]},{a[3]} -> {b[2]},{b[3]}, {b[8][0]}: 1-selected and 2-dragged show it whole, on the ground, with the mark on it")


@check("an object on sloping ground: dragged, follows the ground, saved, taken back")
def slope(c):
    a, b = drag_and_back(c, 9, 279.06, 430.75, 2079, (528, 460), (640, 560))
    need(a[4] != b[4], "it kept its height on sloping ground")
    return f"grave marker {a[2]},{a[3]} z {a[4]} -> {b[2]},{b[3]} z {b[4]}, and back"


def retarget(c, g, d):
    """Map 46, second link: to map 55 link 1135, undone and done again, saved."""
    e = Editor(d, g, "--map", 46, "--select", "58.19,6.13", section="Map links")
    for x, text in ((1146, "55"), (1320, "1135")):
        e.click(x, 794, times=2)
        e.key("ctrl+a")
        e.type(text)
    d.picture("1-fields")
    e.click(1098, 821)
    e.key("ctrl+z", "ctrl+y")
    d.picture("2-retargeted")
    e.save()


@check("a map link: another target typed in, undone, done again, saved; then taken in the game", port=True)
def links_game(c):
    g = c.game()
    old = [l for l in links(g, 46) if (l["x"], l["row"]) == (58.19, 6.13)][0]
    with Display(c.work) as d:
        retarget(c, g, d)
    now = [l for l in links(g, 46) if (l["x"], l["row"]) == (58.19, 6.13)][0]
    need((old["map"], now["map"], now["link"]) == (9, 55, 1135), f"the link leads to map {now['map']} link {now['link']}")
    need(now["arrives"], "the new target has no arrival")
    same = [(a, b) for a, b in zip(links(c.gamedata, 46), links(g, 46)) if a != b]
    need(len(same) == 1, f"{len(same)} links changed")
    ev, log = play(c.port, g, c.work / "play", at(2, 46, 58.19, 6.13, old["z"]), frames=420)
    maps = [" ".join(e[1:3]) for e in ev if e[1] == "map"]
    need("map 55" in maps, f"in the game the Avatar came to {maps[-1:] or 'no other map'}")
    return f"map 9 -> map 55 link 1135; in the game: {' '.join(maps)}"


@check("a model replaced through the window: menu, file dialog, saved")
def model(c):
    g = c.game(models=True)
    o = [o for o in objects(g, 4, "fixed", "--type", 2359)][0]
    other = c.work / "other.glb"
    cli("model-export", g, 2424, other)                                 # a goblin
    size = lambda f: re.findall(r"(\d+) triangles", cli("model-info", f))[:1]
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 4, "--look", f"{o['x']},{o['row']}", "--distance", 14, "--pitch", 35, "--select", f"{o['x']},{o['row']}")
        d.picture("1-before")
        e.menu("f", "r")
        e.choose("model|glb|glTF|Open", other)
        e.settle()
        d.picture("2-replaced")
        files = e.save()
    need("sappear.flx" in {f.lower() for f in files}, f"saving wrote {sorted(files)}")
    cli("model-export", g, 1178, c.work / "back.glb")       # the record this tree draws
    need(size(c.work / "back.glb") == size(other), f"the saved model is {size(c.work / 'back.glb')}, not {size(other)}")
    raise Look("1-before shows a tree in the middle, 2-replaced a goblin in its place")


def pillars(path):
    """Two pillars with a gap of 152 object units, as a modelling program writes them: a GLB without the editor's own marks."""
    pos, nor, idx = [], [], []
    for middle in (-102, 102):
        for axis in range(3):
            for s in (1, -1):
                n, u, v = [0, 0, 0], [0, 0, 0], [0, 0, 0]
                n[axis], u[(axis + 1) % 3], v[(axis + 2) % 3] = s, 1, s
                first = len(pos)
                for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                    q = [n[k] + a * u[k] + b * v[k] for k in range(3)]
                    x, y, z = middle + q[0] * 26, q[1] * 40, (q[2] + 1) / 2 * 260
                    pos.append((x / UNITS, z / UNITS, -y / UNITS))
                    nor.append((n[0], n[2], -n[1]))
                idx += [first + k for k in (0, 1, 2, 0, 2, 3)]
    n = len(pos)
    body = b"".join(struct.pack("<3f", *p) for p in pos + nor) + struct.pack(f"<{len(idx)}H", *idx)
    accessor = lambda view, kind, count, shape, **more: dict(bufferView=view, componentType=kind, count=count, type=shape, **more)
    view = lambda start, length: dict(buffer=0, byteOffset=start, byteLength=length)
    head = json.dumps(dict(
        asset=dict(version="2.0"), scene=0, scenes=[dict(nodes=[0])], nodes=[dict(mesh=0)],
        meshes=[dict(primitives=[dict(attributes=dict(POSITION=0, NORMAL=1), indices=2)])],
        accessors=[accessor(0, 5126, n, "VEC3", min=[min(c) for c in zip(*pos)], max=[max(c) for c in zip(*pos)]),
                   accessor(1, 5126, n, "VEC3"), accessor(2, 5123, len(idx), "SCALAR")],
        bufferViews=[view(0, 12 * n), view(12 * n, 12 * n), view(24 * n, 2 * len(idx))], buffers=[dict(byteLength=len(body))])).encode()
    head += b" " * (-len(head) % 4)
    path.write_bytes(struct.pack("<4sII", b"glTF", 2, 28 + len(head) + len(body)) + struct.pack("<I4s", len(head), b"JSON") + head
                     + struct.pack("<I4s", len(body), b"BIN\0") + body)


@check("a model from another program walked against in the game: two pillars that block, and the gap between them", port=True)
def model_walk(c):
    g = c.game(models=True)
    pillars(c.work / "pillars.glb")
    cli("model-import", g, 155, c.work / "pillars.glb")                  # what wall type 666 draws; the game tests its triangles, not a cylinder
    cli("new-map", g, 91, "Flat", "--size", 128)
    cli("wall", g, 91, "--kit", 10, "--types", 666, "--z", 1024, "8704,8704", "8712,8704")
    walls = [o for o in objects(g, 91, "fixed") if o["type"] == 666]
    need(len(walls) == 1, f"not one wall: {walls}")
    x, row = walls[0]["x"], walls[0]["row"]
    # the first walk only wakes the Avatar; then each time from 5 points away, dr 1 from the south and -1 from the north
    ways = [("awake", 3, 1), ("gap from the south", 0, 1), ("pillar from the south", 0.8, 1), ("gap from the north", 0, -1), ("pillar from the north", -0.8, -1)]
    calls, keys = [], []
    for i, (_, dx, dr) in enumerate(ways):
        t, turn = 2 + 7 * i, -math.pi / 2 if dr > 0 else math.pi
        put = at(t, 91, x + dx, row + 5 * dr, 1084)
        put[1] = put[1].replace("(0.0,0.0,0.0,1.0)", "(0.0,0.0,%.4f,%.4f)" % (math.sin(turn / 2), math.cos(turn / 2)))
        calls += put
        keys += [((t + 2) * 30, "key 38 1"), ((t + 6) * 30, "key 38 0")]
    ev, _ = play(c.port, g, c.work / "play", calls, keys, frames=38 * 30)
    way = [(int(e[0]) / 30, int(e[4]) / UNITS - row) for e in ev if e[1] == "at" and e[2] == "0"]
    said = []
    for i, (name, _, dr) in list(enumerate(ways))[1:]:
        seen = [r * dr for t, r in way if 2 + 7 * i + 1.8 <= t <= 2 + 7 * i + 6.5]
        need(seen and seen[0] > 4.5, f"{name}: the Avatar did not start there: {seen[:3]}")
        if name.startswith("gap"):
            need(seen[-1] < -1, f"{name}: the Avatar came only to {seen[-1]:.2f} points before the middle")
        else:
            need(0.3 < seen[-1] < 0.7, f"{name}: the Avatar ended {seen[-1]:.2f} points before the middle, not at the pillar's face")
        said.append(f"{name} {seen[-1]:+.2f}")
    return ", ".join(said)


@check("the script window: script 617 in words, a new line typed, applied, undone, done again, saved")
def scripts(c):
    g = c.game()
    was = cli("script", g, 617)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46, "--scripts", 617)
        w = Window(d, e.p, "script")
        w.click(500, 200)
        w.key("ctrl+End")
        w.type("each(class == 1029, link).")
        time.sleep(0.6)
        w.key("Down", "Down")                   # the meaning stands beside the entry that is picked
        time.sleep(0.6)
        d.picture("1-completion")
        w.type("glide_to(7, 2.5s, LEVEL)")
        w.key("Escape")
        time.sleep(1)
        d.picture("2-typed")
        w.key("ctrl+Return")
        time.sleep(0.5)
        e.focus()
        e.key("ctrl+z", "ctrl+y")
        e.save()
    now = cli("script", g, 617)
    need(now.startswith(was.rstrip()) and "glide_to(7, 2.5s, LEVEL)" in now and len(now.splitlines()) == len(was.splitlines()) + 1, f"script 617 is now: {now}")
    raise Look("1-completion lists the actions, with the picked one's meaning beside it; 2-typed has no red line and says OK")


def next_map(e, by=1):
    """Picks the next map in the box at the top."""
    e.click(250, 41)
    e.key(*["Down"] * by, "Return")
    e.settle(20, 1.5)


@check("changing the map: a changed script counts as unsaved there, Delete leaves the map before alone, a map whose file is cut short leaves the one that is open")
def leaving_a_map(c):
    g = c.game()
    numbers = sorted({int(f.suffix[1:]) for f in (g / "static").iterdir() if f.name.lower().startswith("terrain.") and f.suffix[1:].isdigit()})
    after = numbers[numbers.index(46) + 1]
    cut = next(f for f in (g / "runtime").iterdir() if f.name.lower() == f"nonfixed.{after}")
    whole = cut.read_bytes()
    was = fingerprint(g)
    thing = next(o for o in objects(g, 46, "nonfixed") if o["type"] > 600)
    with Display(c.work) as d:
        cut.unlink()
        cut.write_bytes(whole[:len(whole) // 2])
        e = Editor(d, g, "--map", 46, "--select", f"{thing['x']},{thing['row']}", "--scripts", 617)
        w = Window(d, e.p, "script")
        w.click(500, 200)
        w.key("ctrl+End")
        w.type("each(class == 1029, link).stop()")
        w.key("Escape", "ctrl+Return")
        time.sleep(0.7)
        d.picture("1-applied")
        d.xdo("windowraise", e.id)
        next_map(e)
        d.picture("2-cut-short")
        cut.write_bytes(whole)
        e.key("Escape")
        next_map(e)
        d.picture("3-other-map")
        e.click(700, 890)
        e.key("Delete")
        d.picture("4-nothing-deleted")
        files = {f.lower() for f in e.save()}
    need(files == {"triggers.flx"}, f"saving wrote {sorted(files)}")
    need(".stop()" in cli("script", g, 617).splitlines()[-1], "the script was not saved")
    now = fingerprint(g)
    other = [k for k in was if was[k] != now.get(k) and "triggers" not in str(k).lower() and str(cut.name) not in str(k)]
    need(not other, f"more was written: {other}")
    raise Look(f"1: a star in the title; 2: still map 46, its box too, and the line says that map {after} cannot be opened; 3: map {after}, the star is still there, nothing selected")


@check("the sections Find and Scenes in a window 900 high keep their lists")
def low_window(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, section="Find")
        d.picture("1-find")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--scene", 1, section="Scenes")
        d.picture("2-scenes")
    raise Look("1: the list of Find has room for several rows; 2: so has that of Scenes, above the scene's own fields")


@check("numbers still in their field when Ctrl+S is pressed: in the combat and the dialogue window")
def fields_taken(c):
    g = c.game()
    line = "And what if I do not?"
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46)
        e.key("ctrl+b")
        w = Window(d, e.p, "Combat balance")
        time.sleep(1)
        w.click(115, 42)
        time.sleep(0.5)
        w.click(510, 190, times=3)
        w.type("99")
        d.picture("0-typed")
        w.key("ctrl+s")
        time.sleep(1)
        d.picture("1-combat")
        d.xdo("windowraise", e.id)
        e.focus()
        e.key("ctrl+g")
        w = Window(d, e.p, "Dialogue")
        time.sleep(1)
        w.click(500, 46)
        w.type("do not plan to destroy")
        w.key("Return")
        time.sleep(0.7)
        w.click(500, 92)
        w.click(500, 685)
        w.key("ctrl+a")
        w.type(line)
        w.key("ctrl+s")
        time.sleep(1)
        d.picture("2-dialogue")
    patches = json.loads((g / "u9.exe.patches.json").read_text())["patches"]
    need(len(patches) == 1 and int(patches[0]["new"][:2], 16) == 99, f"the patches: {patches}")
    text = next(f for f in (g / "static").iterdir() if f.name.lower() == "text.flx").read_bytes()
    need(line.encode("utf-16-le") in text, "the line is not in text.flx")
    return "both were saved"


@check("another game folder opened: every window of the one before closes, and nothing of it is left to save")
def leaving_a_game(c):
    g = c.game()
    two = c.work / "two"
    game_copy(g, two)
    bad = next(f for f in (two / "static").iterdir() if f.name.lower() == "triggers.flx")
    short = bad.read_bytes()[:8200]
    bad.unlink()
    bad.write_bytes(short)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46)
        e.menu("g", "q")
        Window(d, e.p, "Quests and story flags")
        d.xdo("windowraise", e.id)
        e.focus()
        e.key("ctrl+b")
        Window(d, e.p, "Combat balance")
        d.xdo("windowraise", e.id)
        e.focus()
        e.menu("f", "o")
        e.choose("folder", two)
        time.sleep(4)
        d.picture("1-other-game")
        left = [t for t in ("Quests and story flags", "Combat balance") if d.windows(t)]
    need(not left, f"still open: {left}")
    raise Look("1: the title names the folder two, a question names triggers.flx as unreadable, and the map is drawn behind it")


@check("the object viewer: a campfire found and turned, one placed from there")
def viewer(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "719,424", "--distance", 12, section="Place")
        e.key("F3")
        Window(d, e.p, "Object viewer").focus()
        time.sleep(1.5)
        e.type("fire")
        time.sleep(1)
        e.click(290, 270)
        time.sleep(1.5)
        e.drag(600, 400, 700, 300)
        time.sleep(1)
        d.picture("1-viewer")
        e.click(1002, 216)
        time.sleep(1)
        e.key("Escape")
        e.click(1226, 757)
        e.click(620, 600)
        d.picture("2-placed")
        files = e.save()
        gone, new = changed(c, g, 9)
        need(not gone and len(new) == 1 and new[0][1] == 1681, f"not one new campfire: {gone} -> {new}")
    raise Look(f"placed at {new[0][2]},{new[0][3]} ({', '.join(files)}); 1-viewer shows the campfire turned, its values and the maps that have it")


@check("the object viewer's animations: one picked for a pirate, played, paused, moved by hand; a mimic has its own")
def animations(c):
    with Display(c.work) as d:
        e = Editor(d, c.gamedata, "--map", 46, section="Place")
        e.key("F3")
        w = Window(d, e.p, "Object viewer")
        time.sleep(1.5)

        def model(name):
            """The model's picture alone: a text cursor blinks elsewhere."""
            return pixels(d.picture(name), (430, 100, 530, 590))

        def pick(text):
            w.click(120, 17, times=3)
            w.type(text)
            time.sleep(1)
            w.click(130, 78)
            time.sleep(1)
        pick("Pirate")
        w.click(1010, 192)                              # Animations
        time.sleep(3)
        d.picture("1-list")
        w.click(960, 219, times=3)
        w.type("runfoward")
        time.sleep(0.7)
        w.click(960, 301)
        time.sleep(0.6)
        one = model("2-playing")
        time.sleep(0.35)
        need(model("3-playing-on") != one, "the picture stands still while it plays")
        w.click(313, 672)                               # Pause
        time.sleep(0.5)
        held = model("4-paused")
        time.sleep(0.5)
        need(model("5-still-paused") == held, "it moves on although paused")
        w.click(470, 667)                               # the slider
        need(model("6-another-moment") != held, "the slider does nothing")
        pick("chest")
        d.picture("7-chest")
    raise Look("1 the animations made for such a body; 2, 3 the pirate runs, whole and in the frame; 6 the marks above the slider; 7 a chest with legs has 12 of its own, none of this name")


@check("an animation changed in the object viewer: twice as fast, cut, an event added, undone and done again, saved")
def animation_edit(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46, section="Place")
        e.key("F3")
        w = Window(d, e.p, "Object viewer")
        time.sleep(1.5)
        w.click(120, 17, times=3)
        w.type("Pirate")
        time.sleep(1)
        w.click(130, 78)
        time.sleep(1)
        w.click(1010, 192)                              # Animations
        time.sleep(3)
        w.click(960, 219, times=3)
        w.type("runfoward")
        time.sleep(0.7)
        w.click(960, 301)
        time.sleep(0.6)
        w.click(1082, 192)                              # Change
        time.sleep(0.6)
        w.click(313, 672)                               # Pause
        d.picture("1-change")

        def frames():
            said = cli("anim-export", g, 3303, 173, c.work / "now.glb")
            return int(re.search(r"(\d+) frames", said)[1])

        w.click(866, 259, times=3)
        w.type("200")
        w.click(970, 259)                               # Set
        time.sleep(0.7)
        d.picture("2-fast")
        w.key("ctrl+z")
        time.sleep(0.7)
        d.picture("3-undone")
        w.key("ctrl+y")
        time.sleep(0.7)
        w.click(470, 667)                               # the slider
        w.click(873, 517)                               # Add here
        time.sleep(0.5)
        d.picture("4-menu")
        w.key("Down")
        w.key("Return")
        time.sleep(0.7)
        d.picture("5-added")
        was = frames()
        e.save()
        need((was, frames()) == (35, 18), f"frames before and after saving: {was}, {frames()}")
        need((g / "static/anim.flx.orig").exists() and not (g / "static/anim.flx").is_symlink(), "no copy was kept")
        w.focus()
        w.click(895, 650)                               # As the game has it
        time.sleep(0.7)
        d.picture("6-original")
        e.save()
        need(frames() == 35, f"{frames()} frames after putting it back")
        glb = c.work / "dance.glb"
        cli("anim-export", g, 3303, 174, c.work / "walk.glb")
        w.focus()
        w.click(877, 623)                               # To Blender
        e.choose("Animation 173 for Blender", glb.with_suffix(""))
        time.sleep(1.5)
        need(glb.exists() and glb.stat().st_size > 50000, "To Blender wrote no file")
        w.focus()
        w.click(978, 623)                               # From Blender, with the walk's file
        e.choose("A movement for animation 173", c.work / "walk.glb")
        time.sleep(1.5)
        d.picture("7-from-blender")
        e.save()
        need(frames() == 53, f"{frames()} frames after the walk came in from Blender's file")
    raise Look("1: the tab Change; 2: 0.57 s long, events moved along; 3: as before; 4: the kinds of events; 5: one more event; 6: 1.13 s again; 7: the walk in its place")


@check("what is near, from the Find tab: the nearest marker clicked in the list and deleted")
def nearby(c):
    g = c.game()
    x, row = 719, 424
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", f"{x},{row}", "--distance", 12, section="Find")
        e.click(1140, 305)
        e.type("1134")
        e.click(1343, 305)
        time.sleep(0.7)
        e.click(1340, 372)
        time.sleep(1)
        d.picture("1-near")
        e.click(1150, 382)
        time.sleep(1)
        d.picture("2-selected")
        e.click(1275, 202)
        e.save()
        gone, new = changed(c, g, 9)
        nearest = min((o for o in objects(c.gamedata, 9, "nonfixed") if o["type"] == 1134), key=lambda o: (o["x"] - x) ** 2 + (o["row"] - row) ** 2)
        need(not new and len(gone) == 1, f"not one marker gone: {gone} -> {new}")
        need(gone[0][2:4] == (nearest["x"], nearest["row"]), f"{gone[0]} went, not the nearest, {nearest}")
    return f"the marker at {gone[0][2]},{gone[0][3]}"


def highway_file(folder):
    """The points {id: (x, y)} and the highways {(from, to): (cost, [ids])} of a game folder's static/highway.dat."""
    path = next(p for p in Path(folder).glob("static/*") if p.name.lower() == "highway.dat")
    b = path.read_bytes()
    n, m = struct.unpack_from("<II", b)
    points = {i: (x, y) for i, x, y in struct.iter_unpack("<III", b[8:8 + 12 * n])}
    at, ways = 12 + 12 * n, {}
    for _ in range(m):
        a, z, k, cost, _ = struct.unpack_from("<5H", b, at)
        ways[a, z] = (cost, list(struct.unpack_from(f"<{k}H", b, at + 10)))
        at += 10 + 2 * k
    return points, ways


@check("the Measure tool: two places clicked, one click taken back, another tool, Esc")
def measure(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "399,294.5", "--distance", 7, "--pitch", 30)

        def shot(name):
            time.sleep(1)
            return pixels(d.picture(name))
        before = shot("0-before")
        e.key("m")
        e.click(330, 560)
        one = shot("1-a")
        e.click(800, 470)
        two = shot("2-b")
        e.key("BackSpace")
        need(shot("3-back") != two, "Backspace did nothing")
        e.click(690, 200)                               # the roof
        roof = shot("4-roof")
        e.key("1")
        e.click(560, 640)
        need(len({before, one, two, roof, shot("5-select")}) == 5, "two pictures are the same: a click or a key did nothing")
        e.key("Escape")
        shot("6-gone")
    raise Look("2 the jump lands short, the one with the Legs of Sentri gets there, 2.7 s to run; 4 the roof not reached and a red cross at the wall; 5 the measurement still there; 6 no panel, no lines")


@check("what the ground does: slides in red, the colours of footsteps, both, and off again")
def ground(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "505,480", "--distance", 45, "--pitch", 50)

        def shot(name, *letters):
            if letters:
                e.menu("v", *letters)
                e.move(590, 560)
            time.sleep(1.5)
            return pixels(d.picture(name))
        e.move(590, 560)
        seen = [shot("0-before"), shot("1-slides", "s"), shot("2-both", "g", "p"), shot("3-steps", "s"), shot("4-textures", "g", "t")]
        need(len(set(seen[:4])) == 4, "two pictures are the same: a menu entry did nothing")
    raise Look("1 steep roofs and banks red, the large roof at the right not; 2 also grass green, streets grey; 3 no red; 4 as 0, no list of colours")


@check("View > As the game draws it: a room of Shame's pieces is whole from inside; with its walls the wrong way, they are gone")
def one_sided(c):
    g = c.game()
    cli("new-map", g, 91, "Rooms", "--size", 128, "--ground", 265, "--underground")
    for x, more in ((7000, ()), (9000, ("--flip",))):
        cli("room", g, 91, "--kit", 10, "--types", 666, "--corner", 664, "--floor", 663, "--z", 1073, *more, f"{x},8000", f"{x + 1152},8000", f"{x},9152")
    wall = (420, 190, 240, 60)                          # the far wall, seen from inside
    with Display(c.work) as d:
        for name, x, whole in (("right", 59, True), ("wrong", 74.8, False)):
            e = Editor(d, g, "--map", 91, "--look", f"{x},67", "--distance", 4, "--pitch", 15, section="Properties")
            before = pixels(d.picture(f"{name}-1-both-sides"), wall)
            e.menu("v", "o")
            e.settle()
            after = pixels(d.picture(f"{name}-2-as-the-game"), wall)
            need((before == after) == whole, f"the walls turned the {name} way {'changed' if whole else 'are still there'}")
            if not whole:                               # what is not seen can still be picked
                name_at = (1040, 95, 360, 16)
                none = pixels(d.picture("wrong-2-as-the-game"), name_at)
                e.click(540, 200)
                need(none != pixels(d.picture("wrong-3-clicked"), name_at), "a click did not find the hidden wall")
            stop(e.p)
    return "walls turned right stay, walls turned wrong are gone"


@check("Building kit, open ends: a ring with a gap closed by a click on an arrow and on a piece, from any piece, a group and back by undo")
def join_ends(c):
    g = c.game()
    cli("new-map", g, 91, "Joins", "--size", 128, "--ground", 265, "--underground")
    cli("join", g, 91, "--at", "8000,8000,1073,35", "1422", "1422:2", "1422:2")
    cards, first = (44, 62, 312, 390), (100, 165)
    cli("join", g, 91, "--at", "9100,8000,1073,0", "1410")  # one with another across its way, a little off
    cli("join", g, 91, "--at", "9100,8600,1073,90", "1410")
    def ends():
        return cli("ends", g, "--map", 91, "--all").splitlines()[0]
    need("10 ends, 4 joined, 0 at something else, 6 open" in ends(), ends())
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--kit", 21, "--look", "62.5,62.5", "--distance", 16, "--pitch", 60, section="Building kit")
        time.sleep(6)                                       # the ends of all pieces are read
        closed = pixels(d.picture("1-two-arrows"), cards)
        e.click(897, 357)                                   # the way is barred here
        time.sleep(2)
        e.move(*first)
        e.settle()
        d.picture("1b-stands-in-another")
        e.key("Escape")
        e.move(528, 700)
        e.click(598, 532)
        time.sleep(3)
        of_map = pixels(d.picture("2-fit-from-the-map"), cards)
        need(of_map != closed, "a click on an arrow opened no panel")
        e.click(1142, 346)                                  # Any piece that fits
        time.sleep(4)
        any_piece = pixels(d.picture("3-any-piece"), cards)
        need(any_piece != of_map, "any piece that fits shows the same")
        e.click(*first)                                     # the bend that closes the ring
        time.sleep(1)
        d.picture("5-closed")
        e.key("ctrl+z")
        e.settle()
        need(pixels(d.picture("6-undone"), cards) != closed, "undo did not go back to the end before")
        e.move(528, 700)                                    # off the cards, so that Tab begins with the first
        e.click(1142, 346)                                  # back to the map's pieces
        e.click(1240, 302)                                  # a group instead of the map: the panel stays
        e.key("End")
        e.key("Up")
        for _ in range(14): e.key("Up")
        e.key("Return")
        time.sleep(2)
        d.picture("7-cave-parts")
        e.click(*first)
        e.settle()
        d.picture("8-closed-again")
        e.save()
    need("12 ends, 8 joined" in ends(), "after closing the ring: " + ends())
    need(len(objects(g, 91)) == 6, "there are not six pieces")
    raise Look("2, 3: pictures from above, green where they meet, red arrows at other ends; 1b: an orange outline; 5: the status line says the loop is closed")


@check("Room tool: squares painted, taken away and undone, a doorway, a corridor and a room behind it")
def paint_room(c):
    g = c.game()
    cli("new-map", g, 91, "Rooms", "--size", 128, "--ground", 265, "--underground")
    def rooms():
        return cli("rooms", g, 91)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--kit", 10, "--look", "62.5,62.5", "--distance", 22, "--pitch", 60, section="Building kit")
        time.sleep(5)                                       # the ends of all pieces are read
        e.click(1280, 777)                                  # Room
        e.drag(400, 420, 640, 600)
        d.picture("1-painted")
        d.xdo("keydown", "ctrl")
        e.drag(620, 430, 640, 470)
        d.xdo("keyup", "ctrl")
        d.picture("2-taken-away")
        e.key("Escape")
        e.click(520, 375)                                   # a wall of the far side
        time.sleep(2)
        d.picture("3-walls")
        e.click(850, 260)                                   # the wide archway
        e.click(493, 360)                                   # its arrow
        time.sleep(4)
        e.click(760, 250)                                   # a corridor
        time.sleep(2)
        e.click(765, 182)                                   # Start a room here
        time.sleep(3)
        e.move(760, 250)
        e.settle()
        d.picture("4-a-room-to-start")
        e.click(760, 250)
        e.settle()
        d.picture("5-started")
        e.save()
        said = rooms()
        need(said.startswith("map 91: 2 rooms") and said.count("joined") == 2, "after starting a room: " + said)
        e.key("ctrl+z")
        e.save()
        need(rooms().startswith("map 91: 1 rooms"), "after undo: " + rooms())
    raise Look("1, 2: a room seen into from above, then without its corner; 3: pictures of walls; 4, 5: a room behind the corridor")


@check("Room tool: a hole in the floor, and the room below it")
def room_below(c):
    g = c.game()
    cli("new-map", g, 91, "Rooms", "--size", 128, "--ground", 265, "--underground")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--kit", 10, "--look", "62.5,62.5", "--distance", 22, "--pitch", 60, section="Building kit")
        time.sleep(5)
        e.click(1280, 777)                                  # Room
        e.drag(400, 420, 640, 600)
        e.key("Escape")
        e.click(500, 450)                                   # a floor tile
        time.sleep(2)
        e.click(968, 238)                                   # the one with a pit
        time.sleep(2)
        d.picture("1-hole")
        e.click(792, 205)                                   # Make the room below
        e.settle()
        d.picture("2-made")
        e.save()
        said = cli("rooms", g, 91)
        need(said.startswith("map 91: 2 rooms") and "1064 turned" in said and "488 turned" in said, "no room 576 lower: " + said)
    raise Look("1: the offer in the panel")


@check("Room tool: a room brought to the corridor that misses it, whose wall opens, and closes when the corridor is deleted")
def bring_room(c):
    g = c.game()
    cli("new-map", g, 91, "More rooms", "--size", 128, "--ground", 265, "--underground")
    cli("room", g, 91, "--family", "brick", "--at", "7600,6900,1073", "--squares", "0,0:3,2", "--put", "1,3:657")
    cli("join", g, 91, "673")
    cli("room", g, 91, "--family", "brick", "--at", "7650,8308,1073", "--squares", "0,0:3,2")       # 64 too far for the next corridor
    def rooms():
        return cli("rooms", g, 91)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--kit", 10, "--look", "61,60", "--distance", 18, "--pitch", 60, section="Building kit")
        time.sleep(5)
        e.menu("v", "o")                                    # as the game draws it: one sees the floors
        e.click(503, 397)
        time.sleep(3)
        e.click(760, 285)
        time.sleep(2)
        d.picture("1-misses")
        e.click(767, 215)                                   # Bring that room here
        e.settle()
        d.picture("2-brought")
        e.save()
        said = rooms()
        need("opened by its corridor, joined" in said and "12 squares, 20 pieces" in said, "after bringing the room: " + said)
        e.click(507, 395)                                   # the corridor that came to it
        d.picture("3-picked")
        e.key("Delete")
        time.sleep(1)
        e.save()
        need("opened by" not in rooms(), "the wall did not close: " + rooms())
        d.picture("4-closed")
    raise Look("1: by how much the corridor misses; 2: joined; 4: the wall is whole")


NAME_AT = (1040, 95, 360, 16)                           # the title in Selected object


@check("hide, hide all others, show all, lock: a roof taken off, a click through it, the roof back and locked, the menu that unlocks it")
def hide_lock(c):
    g = c.game()
    was = (g / "runtime" / "nonfixed.9").read_bytes()
    roof = (180, 370)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "720,424", "--distance", 26, "--pitch", 50, section="Find")
        none = pixels(d.picture("1-none"), NAME_AT)
        e.click(*roof)
        name = pixels(d.picture("2-roof-picked"), NAME_AT)
        need(name != none, "the click picked nothing")
        e.key("h")
        need(pixels(d.picture("3-hidden"), NAME_AT) == none, "the hidden roof is still selected")
        e.click(*roof)
        need(pixels(d.picture("4-below-it"), NAME_AT) not in (none, name), "the click did not go through the hidden roof")
        e.key("ctrl+h")
        e.click(*roof)
        need(pixels(d.picture("5-back"), NAME_AT) == name, "the roof did not come back")
        e.key("shift+h")
        d.picture("6-alone")
        e.key("ctrl+h")
        e.key("l")
        e.click(*roof)
        need(pixels(d.picture("7-locked"), NAME_AT) == none, "a click picked the locked roof")
        e.move(*roof)
        d.xdo("click", "3")
        time.sleep(1)
        d.picture("8-menu")
        e.key("Escape")
        e.key("shift+l")
        e.click(*roof)
        need(pixels(d.picture("9-unlocked"), NAME_AT) == name, "the roof is still locked")
        e.key("ctrl+s")
        time.sleep(3)
    need((g / "runtime" / "nonfixed.9").read_bytes() == was, "hiding changed the map")
    raise Look("3: the room under the roof, \"1 hidden\" at the bottom; 6: only the roof and the ground; 8: Unlock in the menu")


@check("Map > What I changed: nothing in the game as shipped; a raised and a deleted object and raised ground, unsaved and saved; a double-click goes there")
def what_changed(c):
    g = c.game()
    need(cli("changes", g).startswith("nothing has changed"), "u9 changes finds something in the game as shipped")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "505,500", "--distance", 40, "--pitch", 50, section="Find")
        e.click(835, 550)                                   # a big tree
        e.key("Page_Up")
        e.click(704, 470)                                   # a white one
        e.key("Delete")
        e.key("b")
        e.click(300, 480)                                   # the ground goes up a little
        e.key("b")
        e.key("F9")
        w = Window(d, e.p, "What I changed")
        time.sleep(5)
        d.picture("1-unsaved")
        w.click(200, 75)
        w.click(200, 75, times=2)
        time.sleep(3)
        d.picture("2-there")
        e.focus()
        e.save()
        said = cli("changes", g, "--map", 9).splitlines()[-1]
        need(said == "moved: 1, gone: 1, ground: 1", said)
    raise Look("1: three changes on map 9 Britannia: moved by height, gone, ground; 2: the big tree selected")


@check("fit by faces: three walls put down anyhow made flush end to end, then in line, then two at once")
def fit_faces(c):
    g = c.game()
    cli("new-map", g, 91, "Walls", "--size", 128, "--ground", 300)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 16, "--pitch", 50, section="Place")
        e.click(1200, 301)
        d.xdo("type", "2324")
        time.sleep(1)
        e.click(1200, 362)
        e.click(1226, 757)
        for p, turns in (((250, 450), 0), ((520, 360), 2), ((800, 520), 5)):
            e.click(*p)
            for _ in range(turns):
                e.key("bracketright")
        e.key("Escape")
        e.key("Escape")
        d.picture("1-put-down")
        e.key("t")
        e.click(455, 310)
        e.move(318, 418)
        time.sleep(0.6)
        d.picture("2-would-meet")
        e.click(318, 418)
        time.sleep(0.6)
        d.picture("3-met")
        e.click(265, 104)
        e.click(423, 321)
        e.move(223, 435)
        time.sleep(0.6)
        d.picture("4-would-lie-in-line")
        e.click(223, 435)
        time.sleep(0.6)
        d.picture("5-in-line")
        e.key("Escape")
        e.save()
        two = objects(g, 91, "fixed")
        # the third wall and the second, which is pulled away from the line first, both follow the first
        e.click(440, 440)
        for _ in range(3):
            e.key("bracketleft")
        d.xdo("keydown", "ctrl")
        e.click(780, 510)
        d.xdo("keyup", "ctrl")
        e.key("t")
        e.click(265, 104)
        e.click(70, 177)
        e.move(223, 435)
        time.sleep(0.6)
        d.picture("6-would-follow")
        e.click(223, 435)
        time.sleep(0.6)
        e.key("Escape")
        e.save()
        d.picture("7-all-in-line")
    three = objects(g, 91, "fixed")
    def facts(walls):
        """Distances to the first wall, which never moved, along it and across, and whether all are parallel."""
        first = min(walls, key=lambda o: abs(o["x"] - 57.62) + abs(o["row"] - 64.49))
        return sorted((round(o["x"] - first["x"], 2), round(o["row"] - first["row"], 2), o["rot"]) for o in walls if o is not first)
    need([o["z"] for o in two + three] == [1200] * 6, "a wall went up or down")
    need(facts(two)[0][0] == 4 and abs(facts(two)[0][1]) < 0.02, "the second wall is not flush with the first and in line: %s" % facts(two))
    need(all(abs(row) < 0.02 for _, row, _ in facts(three)), "not all three are in line: %s" % facts(three))
    raise Look("1: three walls anyhow; 2 and 4: the ends, then the fronts lit orange and blue, the wall already where it would go; 5: flush; 7: all three in one line")


@check("a piece from Blender: added with its own pictures, placed, saved, read again in another colour, and taken out")
def own_piece(c):
    g = c.game(models=True)
    cli("new-map", g, 91, "Meadow", "--size", 128, "--ground", 300)
    here = Path(c.work) / "My hut.glb"
    static = g / "static"
    names = ("bitmap16.flx", "bitmapsh.flx", "bitmapC.flx", "sdInfo16.flx", "sdInfo.flx", "sdInfoC.flx")

    def filled(name):
        with open(static / name, "rb") as f:
            head = f.read(0x80)
            n = struct.unpack_from("<I", head, 0x50)[0]
            entries = struct.unpack("<%dI" % (2 * n), f.read(8 * n))
        return {i for i in range(n) if entries[2 * i]}

    before = [filled(n) for n in names]
    pieces = Path(__file__).parent / "pieces"
    shutil.copyfile(pieces / "hut-blue.glb", here)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 24, "--pitch", 35)
        e.menu("m", "b")
        w = Window(d, e.p, "Add a piece from Blender")
        time.sleep(1)
        w.click(200, 52)
        w.click(200, 52)
        d.xdo("type", str(here))
        d.xdo("key", "Return")
        time.sleep(2)
        d.picture("1-read")
        w.click(42, 494)
        time.sleep(3)
        d.picture("2-added")
        w.click(575, 584)
        time.sleep(3)
        e.click(515, 456)
        time.sleep(3)
        d.picture("3-placed")
        e.key("Escape")
        e.save()
        first = [filled(n) for n in names]
        kind = (static / "TYPES.DAT").read_bytes()
        shutil.copyfile(pieces / "hut-red.glb", here)
        e.menu("m", "b")
        w.focus()
        w.click(600, 60)
        w.click(600, 60)
        w.click(690, 584)
        time.sleep(4)
        d.picture("5-read-again")
        w.click(580, 614)
        time.sleep(2)
        d.picture("6-not-taken-out")
        e.click(820, 700)
        e.click(820, 700)
        time.sleep(1)
        d.xdo("windowraise", e.id)
        time.sleep(1)
        d.picture("7-red-on-the-map")
        e.click(515, 456)
        e.key("Delete")
        e.menu("m", "b")
        w.focus()
        w.click(580, 614)
        w.click(580, 614)
        time.sleep(2)
        d.picture("8-taken-out")
        e.focus()
        e.save()
    need(all(len(f - o) == 3 for f, o in zip(first, before)), "the hut's three pictures are not in all six files: %s" % [len(f - o) for f, o in zip(first, before)])
    need(len({tuple(sorted(f - o)) for f, o in zip(first, before)}) == 1, "the pictures have other numbers in other files")
    need(kind != (static / "TYPES.DAT.orig").read_bytes(), "the hut is no type")
    need((static / "TYPES.DAT").read_bytes() == (static / "TYPES.DAT.orig").read_bytes(), "something of the type is left after it was taken out")
    need([filled(n) for n in names] == before, "pictures are left after it was taken out")
    raise Look("1: the blue hut and its pictures; 2: in the list; 3: placed; 5: red after its file was read again; 6: refused, one stands on the map; 7: red on the map, brown roof, a grating; 8: gone")


def facing(t, map_number, x, row, z, degrees):
    """at(), turned: 0 looks to lower rows, 180 to higher ones."""
    a = at(t, map_number, x, row, z)
    r = math.radians(degrees / 2)
    return [a[0], a[1].replace("(0.0,0.0,0.0,1.0)", "(0.0,0.0,%.4f,%.4f)" % (math.sin(r), math.cos(r)))] + a[2:]


@check("a piece from Blender in the running game: in by its door, stopped by its wall, and the same after saving and loading", port=True)
def own_piece_game(c):
    g = c.game(models=True)
    cli("new-map", g, 91, "Meadow", "--size", 128, "--ground", 300)
    said = cli("piece-add", g, Path(__file__).parent / "pieces/hut-red.glb", "--name", "My hut", "--at", "91,64,64")
    need("My hut: type" in said, said)

    def visit(name, first, save):
        """Walks at the door and beside it; the rows the Avatar gets to."""
        t = 12
        # a new game begins lying down: the first steps are for getting up
        calls = first + facing(5, 91, 60, 50, 1215, 180) + facing(t, 91, 64, 58, 1215, 180) + facing(t + 10, 91, 66, 58, 1215, 180)
        keys = [(int((t + d) * 30), "key 38 %d" % on) for d, on in ((-6, 1), (-3, 0), (3, 1), (9, 0), (13, 1), (19, 0))]
        if save:
            calls += ['%d 51D250 ecx=*AD126C 4 "check" "x"' % (t + 20)]
        ev, log = play(c.port, g, c.work / name, calls, keys, frames=(t + 24) * 30, timeout=120)
        rows = [(int(e[0]) / 30, int(float(e[4])) / UNITS) for e in ev if e[1] == "at" and e[2] == "0"]
        return [max((r for r in rows if r[0] <= t + d), key=lambda r: r[0])[1] for d in (9.5, 19.5)]

    new = visit("new", [], True)
    saved = g / "savegame/u9game4.sav"
    need(saved.exists(), "no saved game was written")
    loaded = visit("load", ["3 51DD30 ecx=*AD126C 4"], False)
    for when, (door, wall) in (("in a new game", new), ("after loading", loaded)):
        need(65 < door < 67, "%s the Avatar got to row %.1f through the door, not to the back wall inside" % (when, door))
        need(59.5 < wall < 61.2, "%s the Avatar got to row %.1f beside the door, not to the wall" % (when, wall))
    return "in by the door to row %.1f, stopped by the wall at %.1f; after loading %.1f and %.1f" % (*new, *loaded)


@check("houses of the game: one found by name and placed with its furniture on a new map; walls alone get the roof made for them")
def houses(c):
    g = c.game()
    cli("new-map", g, 91, "Village", "--size", 128, "--ground", 300)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 26, "--pitch", 40)
        e.menu("m", "h")
        w = Window(d, e.p, "Houses of the game")
        time.sleep(9)
        d.picture("1-list")
        w.click(300, 60)
        w.click(300, 60)
        d.xdo("type", "hut walls")
        time.sleep(2)
        w.click(80, 180)
        time.sleep(1)
        d.picture("2-picked")
        w.click(57, 666)
        time.sleep(2)
        e.click(515, 456)
        time.sleep(3)
        d.picture("3-placed")
        e.key("Escape")
        e.save()
        full = cli("objects", g, 91)
        e.click(515, 400)
        e.key("Delete")
        e.save()
        bare = cli("objects", g, 91)
        e.click(520, 500)
        time.sleep(1)
        e.menu("m", "h")
        w.click(200, 25)
        w.click(200, 25)
        time.sleep(3)
        d.picture("4-parts-for-the-walls")
        w.click(300, 666)
        time.sleep(2)
        d.picture("5-roof-is-there")
        e.focus()
        e.save()
        again = cli("objects", g, 91)
        d.picture("6-after")
    roof = lambda text: [l.split(" type ", 1)[1].split("rot")[0] for l in text.splitlines() if "type  3930" in l]
    need(len(full.splitlines()) == 15, "the hut did not come with its 2 parts and 13 pieces of furniture")
    need(len(roof(full)) == 1 and not roof(bare), "the roof was not placed, or not deleted")
    need(len(again.splitlines()) == 15, "more than the roof was put on the walls")
    need(roof(again) == roof(full), "the roof did not come back to its place: %s, was %s" % (roof(again), roof(full)))
    raise Look("1-list: pictures of whole houses; 3-placed: a hut with its roof; 4: the roof offered for the walls; 5 and 6: it is there again")


@check("Map > All map links: the maps as boxes, one picked with its ways in and out, gone to")
def all_links(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9)
        e.menu("m", "l")
        w = Window(d, e.p, "All map links")
        time.sleep(5)
        d.picture("1-all")
        w.click(300, 25)                                    # the first click only brings the window to the front
        w.click(935, 25)
        time.sleep(1)
        d.picture("2-with-the-others")
        w.click(935, 25)
        w.click(250, 104)                                   # 45 Wrong
        time.sleep(1)
        d.picture("3-picked")
        w.click(1090, 84)                                   # its first way
        w.click(980, 713)                                   # Go to its start
        time.sleep(5)
        d.picture("4-there")
        e.focus()
        e.key("Delete")                                     # the zone is gone, and so is its way
        e.menu("m", "l")
        time.sleep(5)
        d.picture("5-one-way-less")
    raise Look("1: Britannia in the middle, 42 maps; 2: 50; 3: map 45 blue, others pale, two ways out and two in first; 4: map 45 with a zone selected; 5: one way less than in 1, 45 in bold")


@check("machines of the ready-made set-ups, made in their window and then used in the game: a lift, a boulder that slides, stones, a shooter, a trap, a fountain", port=True)
def machines(c):
    g = c.game()
    cli("new-map", g, 91, "Trial", "--size", 128, "--ground", 300)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 30, "--pitch", 60, section="Place")
        first = True
        for type_, spots in ((5303, [(300, 400)]), (1022, [(420, 470)]), (679, [(150, 560), (230, 560), (310, 560)])):
            e.click(1200, 301 if first else 313)
            e.key("ctrl+a")
            d.xdo("type", str(type_))
            time.sleep(1)
            e.click(1200, 362 if first else 415)
            e.click(1226, 757)
            for at_ in spots:
                e.click(*at_)
            e.key("Escape")
            first = False
        e.menu("m", "s")
        w = Window(d, e.p, "Ready-made set-ups")
        d.xdo("windowmove", w.id, 560, 60)
        time.sleep(1)

        def make(name, n, button, picked=(), places=(), numbers=()):
            e.focus()
            e.key("Escape")
            for i, p in enumerate(picked):
                if i:
                    d.xdo("keydown", "ctrl")
                e.click(*p)
                if i:
                    d.xdo("keyup", "ctrl")
            w.focus()
            w.click(60, 27 + 24 * n)
            w.click(60, 27 + 24 * n)
            for y, place in places:
                w.click(251, y)
                time.sleep(0.5)
                e.focus()
                e.click(*place)
                time.sleep(0.5)
                w.focus()
                w.click(500, 400)     # the first click after the other window had the keys does nothing
            for at_, number in numbers:
                w.click(*at_, times=2)
                w.key("ctrl+a")
                d.xdo("type", number)
                w.key("Tab")
            time.sleep(0.6)
            d.picture(name)
            w.click(211, button)
            time.sleep(0.5)
            d.picture(name + "-made")
        make("1-lift", 1, 280, places=[(100, (120, 200))], numbers=[((350, 164), "3")])
        make("2-slide", 2, 216, picked=[(300, 395), (420, 465)], places=[(100, (420, 330))])
        make("3-stones", 3, 172, picked=[(150, 560), (230, 560), (310, 560)])
        make("4-shooter", 4, 328, places=[(87, (600, 620)), (149, (780, 700))])
        make("5-trap", 5, 280, places=[(101, (120, 780))])
        make("6-fountain", 6, 191, places=[(74, (400, 800))])
        e.focus()
        e.key("Escape")
        e.save()
        d.picture("7-all")
    o = objects(g, 91, "nonfixed")
    some = lambda type_: [x for x in o if x["type"] == type_]
    near = lambda x, y: math.dist((x["x"], x["row"]), (y["x"], y["row"]))
    need((len(some(2032)), len(some(1861)), len(some(5608)), len(some(1094))) == (1, 1, 2, 4), f"made: {[x['type'] for x in o]}")
    lift, fountain, boulder, lever, stones = some(2032)[0], some(1861)[0], some(5303)[0], some(1022)[0], some(679)
    trap = min(some(5608), key=lambda z: min(near(z, t) for t in some(1094)))
    shot = next(z for z in some(5608) if z is not trap)
    me, L, B, F, S = 0x1000063C, 0x10000640, 0x10000644, 0x10000648, 0x10000650
    ground = lever["z"]
    calls = at(2.5, 91, lever["x"], lever["row"] + 1, ground + 15)
    keys = [(105, "key 38 1"), (165, "key 38 0")]                       # the first steps are for getting up
    # walks onto the lift
    calls += facing(7, 91, lift["x"], lift["row"] - 2, ground + 15, 180)
    keys += [(8 * 30, "key 38 1"), (int(9.25 * 30), "key 38 0")]
    calls += at(20, 91, lever["x"], lever["row"] + 1, ground + 15) + look_for(21, lever["x"], lever["row"], ground, 3000, 0, me)
    for x, slot in ((lever, L), (boulder, B)):
        calls += look_for(21, x["x"], x["row"], x["z"], 100, x["type"], slot)
    for i, x in enumerate(stones):
        calls += look_for(21, x["x"], x["row"], x["z"], 60, 679, S + 4 * i)
    place, state = f"show *{B:x}+4", [f"show *{S + 4 * i:x}+14" for i in range(3)]
    calls += [f"22 {place}", f"22 4BEE70 ecx=*{L:x} *{me:x}", f"29 {place}", f"30 4BEE70 ecx=*{L:x} *{me:x}", f"37 {place}"]
    calls += [f"{t} {x}" for t in range(38, 51) for x in state]
    hp = lambda t: f"{t} show *98F31C+34"
    calls += [hp(51)] + at(52, 91, trap["x"], trap["row"], ground + 15) + [hp(53), hp(55.5)]
    calls += facing(56, 91, fountain["x"], fountain["row"] - 1.6, ground + 15, 180) + look_for(57.5, fountain["x"], fountain["row"], fountain["z"], 100, 1861, F)
    calls += look_for(57.5, fountain["x"], fountain["row"] - 1.6, ground, 1000, 0, me) + [hp(58), f"58 4BEE70 ecx=*{F:x} *{me:x}", hp(62)]
    calls += at(63, 91, shot["x"], shot["row"], ground + 15) + [hp(78)]
    ev, log = play(c.port, g, c.work / "play", calls, keys, frames=80 * 30, timeout=150)
    up = [float(x[5]) for x in ev if x[1] == "at" and x[2] == "0" and 10 * 30 < int(x[0]) < 19.5 * 30]
    need(375 < max(up) - ground < 400 and up[-1] == max(up), f"the lift carried the Avatar up to {max(up) - ground:.0f}, not 384, and left them at {up[-1] - ground:.0f}")
    v = shown(log)
    v = v[6:]                                                           # what the searches found
    rows = [x & 0xFFFFFFFF for x in v[:3]]
    need(rows[0] != rows[1] and rows[0] == rows[2], f"the boulder's place at the start, after the lever, after the lever again: {[hex(x) for x in rows]}")
    away = [[bool(x & 0x40000) and bool(x & 0x100) for x in v[3 + 3 * i:6 + 3 * i]] for i in range(13)]
    need(any(a == [True, False, True] for a in away) and any(a == [False, True, False] for a in away), f"the stones took no turns: {away}")
    health = [x & 0xFFFF for x in v[42:45]]
    need(health == [30, 20, 10], f"health before the trap, in it, and two seconds later: {health}")
    rest = [x & 0xFFFF for x in v[45:]]
    need(rest[2] < rest[3] and rest[-1] < rest[3], f"health before and after the fountain, and after the arrows: {rest[2:]}")
    raise Look("1 to 6: each page filled in, and below what was made; 7: lift, lever, boulder, three stones and the fountain on the map")


@check("shops: a price and a name changed, a thing added and one taken out, a new list, undo, and all of it in the file")
def shops(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9)
        before = cli("shops", g, 188)
        e.menu("g", "h")
        w = Window(d, e.p, "Shops")
        d.xdo("windowmove", w.id, 200, 60)
        time.sleep(2)
        d.picture("1-window")

        def put(x, y, text):
            w.click(x, y, times=2)
            w.key("ctrl+a")
            d.xdo("type", text)
            w.key("Tab")
            time.sleep(0.3)
        w.click(500, 48)
        put(600, 508, "36")
        w.click(323, 539)
        w.click(500, 48 + 20 * 11)
        w.click(397, 539)
        w.click(860, 46)
        d.xdo("type", "lantern")
        time.sleep(0.6)
        w.click(840, 74)
        w.click(791, 594)
        time.sleep(0.5)
        d.picture("2-changed")
        w.click(50, 594)
        time.sleep(0.7)
        d.picture("3-new-list")
        e.focus()
        e.key("ctrl+z")
        time.sleep(0.7)
        d.picture("4-undone")
        e.save()
        need(not e.p.poll(), "the editor stopped")
    after = cli("shops", g, 188)
    gone, come = set(before.splitlines()) - set(after.splitlines()), set(after.splitlines()) - set(before.splitlines())
    need({x.strip() for x in gone} == {'#2673 "Short Sword" $35', '#753 "Steel Buckler" $60'} and '  #2673 "Short Sword" $36' in come and len(come) == 2 and any("antern" in x for x in come), f"gone {gone}, come {come}")
    need(len(cli("shops", g).splitlines()) == 56, "the new list was not taken back")
    raise Look("1: Olwyn's goods; 2: short sword 36, no buckler, a lantern at the end; 3: a new, empty list at the left; 4: it is gone again")


@check("quests: where a flag is set and asked, a quest with flags and a thing, a new flag with a name, and the way to a conversation", port=True)
def quests(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, port=c.port)
        e.menu("g", "q")
        w = Window(d, e.p, "Quests and story flags")
        d.xdo("windowmove", w.id, 200, 60)
        time.sleep(15)
        d.picture("1-window")
        w.click(58, 56)
        time.sleep(0.4)
        d.xdo("type", "Raven is free")
        w.key("Return")
        time.sleep(0.6)
        d.picture("2-quest")
        w.click(178, 219)
        d.xdo("type", "15")
        time.sleep(0.6)
        w.click(178, 252)
        time.sleep(0.6)
        d.picture("3-flag")
        w.click(75, 674)                                # with the flags that go with it
        time.sleep(0.5)
        w.click(604, 26)
        time.sleep(0.5)
        d.picture("4-whole")

        def kind(steps, name):
            w.click(450, 26)
            w.key(*["Down"] * steps, "Return")
            time.sleep(0.6)
            d.picture(name)
        kind(1, "5-people")
        kind(1, "6-things")
        kind(1, "7-items")
        w.click(450, 26)
        w.key("Up", "Return")
        time.sleep(0.5)
        w.click(600, 82, times=2)                       # goes to the first thing and selects it
        time.sleep(4)
        d.picture("8-there")
        d.xdo("windowraise", w.id)                      # no window manager here keeps it above the main window
        w.focus()
        w.click(531, 653)
        w.click(531, 653)
        w.click(196, 644)
        time.sleep(0.6)
        d.xdo("type", "MY_OWN_FLAG")
        w.click(266, 674)
        time.sleep(0.6)
        d.picture("9-new-flag")
        w.click(604, 26)
        w.click(450, 26)
        w.key("Up", "Return")
        time.sleep(0.5)
        w.click(600, 82, times=2)                       # the first person's conversation, at the line
        time.sleep(4)
        d.picture("10-conversation")
    kept = json.loads(next((c.work / "config/U9Editor/quests").glob("*.json")).read_text())
    need(len(kept) == 1 and kept[0]["Name"] == "Raven is free" and 15 in kept[0]["Flags"] and 481 <= max(kept[0]["Flags"]) <= 511 and len(kept[0]["Flags"]) == 8 and len(kept[0]["Things"]) == 1, f"quests.json: {kept}")
    need("MY_OWN_FLAG" in next(c.work.rglob("trigger-names.txt")).read_text(), "the flag's name was not kept")
    raise Look("4: the quest's seven flags, all that uses them; 5: people with what each sets and asks; 6: things; 7: items with who gives, takes, asks; 8: the first thing selected in the view; 9: a flag from 481 on, named; 10: a conversation at the line of a flag")


@check("keys and locks: the window's lists, a door locked and its key made by mouse, and both used in the game", port=True)
def keys(c):
    g = c.game()
    cli("new-map", g, 91, "Trial", "--size", 128, "--ground", 300)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 6, "--pitch", 40, section="Place")
        for n, (type_, at_) in enumerate(((3645, (200, 330)), (3645, (420, 330)), (873, (420, 650)))):     # the silver key has no number
            e.click(1200, 301 if n == 0 else 313)
            e.key("ctrl+a")
            d.xdo("type", str(type_))
            time.sleep(1)
            e.click(1200, 362 if n == 0 else 415)
            e.click(1226, 757)
            e.click(*at_)
            e.key("Escape")
        e.menu("m", "k")
        w = Window(d, e.p, "Keys and locks")
        d.xdo("windowmove", w.id, 560, 60)
        time.sleep(3)
        d.picture("1-window")
        w.click(127, 496)
        time.sleep(0.5)
        e.focus()
        e.click(200, 650)
        time.sleep(0.5)
        e.key("Escape")
        e.click(205, 300)
        w.focus()
        time.sleep(0.5)
        w.click(500, 250)         # the first click after the other window had the keys does nothing
        d.picture("2-ready")
        w.click(385, 528)
        time.sleep(3)
        d.picture("3-made")
        e.focus()
        e.save()
        need(not e.p.poll(), "the editor stopped")
    o = objects(g, 91, "nonfixed")
    gold, silver = (next(x for x in o if x["type"] == t) for t in (573, 873))
    mine, plain = sorted((x for x in o if x["type"] == 3645), key=lambda x: x["link"] == 0)
    need(mine["link"] == gold["link"] > 0 and plain["link"] == silver["link"] == 0, f"link numbers of doors and keys: {[(x['type'], x['link']) for x in o]}")
    said = cli("keys", g, "--map", 91)
    need("fits 1" in said, f"u9 keys: {said}")
    # the other door: locked, without a number
    raw = g / "runtime" / "nonfixed.91"
    line = next(l for l in cli("objects", g, 91, "nonfixed").splitlines() if re.search(r"type +3645", l) and int(re.search(r"link +(\d+)", l)[1]) == 0)
    b, off = bytearray(raw.read_bytes()), int(re.search(r"@(\w+)", line)[1], 16)
    need(int.from_bytes(b[off + 0x0A:off + 0x0C], "little") == 3645 and not b[off + 0x15] & 0x80, "a placed door is not locked")
    b[off + 0x15] |= 0x80
    raw.write_bytes(b)
    me, M, P, K = 0x1000063C, 0x10000640, 0x10000644, 0x10000648
    calls = at(3, 91, mine["x"], mine["row"] + 1, mine["z"] + 10)
    for x, slot in ((mine, M), (plain, P)):
        calls += look_for(4, x["x"], x["row"], x["z"], 100, 3645, slot)
    calls += look_for(4, mine["x"], mine["row"], mine["z"], 3000, 0, me)
    see = lambda t: [f"{t} show *{M:x}+14", f"{t} show *{P:x}+14"]
    use = lambda t, slot: [f"{t} 4BEE70 ecx=*{slot:x} *{me:x}"]
    take = lambda t, x: look_for(t, x["x"], x["row"], x["z"], 60, x["type"], K) + [f"{t + 1} 4C3910 ecx=0x1000065C *{K:x}", f"{t + 1} poke 1000065C $", f"{t + 1} 44CEB0 ecx=0x1000065C"]
    calls += use(5, P) + see(7) + take(7, silver) + use(9, M) + use(9, P) + see(12)   # no key; then the one without a number, which fits the door without one only
    calls += take(13, gold) + use(16, M) + see(19)                               # its own key
    cli("start-items", g, 5259, 5299, 946, 5268)
    player, env = c.game("clean"), dict(os.environ, U9MM_HOME=str(c.work / "manager"))
    mods = lambda *a: run("dotnet", MODCLI, *a, env=env)
    mods("make", g, c.work / "trial.u9mod", "--id", "test.keys", "--name", "Keys")
    mods("import", c.work / "trial.u9mod")
    mods("apply", player, "test.keys")
    ev, log = play(c.port, player, c.work / "play", calls, [], frames=22 * 30, program="u9-mod.exe", timeout=120)
    v = [x for x in shown(log) if x & 0xFF000000 == 0]                            # the flags, without what the searches found
    state = [(bool(x & 0x20000), bool(x & 0x8000)) for x in v]                    # open, locked
    shut, opened = (False, True), (True, False)
    need(state[:4] == [shut, shut, shut, opened] and state[4] == opened, f"my door and the other one (open, locked) without a key, with the key without a number, with my key: {state}")
    raise Look("1: no locks yet; 2: the door chosen and the key's place; 3: made, and listed with its key")


@check("ready-made set-ups: a lever and a locked door, a chair that shows only indoors, a text on oil, a way there and back; then used in the game", port=True)
def set_ups(c):
    g = c.game()
    cli("new-map", g, 91, "Trial", "--size", 128, "--ground", 300)
    spots = {1022: (200, 330), 3645: (420, 330), 2187: (200, 650), 968: (420, 650)}
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 6, "--pitch", 40, section="Place")
        for n, (type_, at_) in enumerate(spots.items()):
            e.click(1200, 301 if n == 0 else 313)
            e.key("ctrl+a")
            d.xdo("type", str(type_))
            time.sleep(1)
            e.click(1200, 362 if n == 0 else 415)
            e.click(1226, 757)
            e.click(*at_)
            e.key("Escape")
        time.sleep(1)
        d.picture("1-placed")
        e.menu("m", "s")
        w = Window(d, e.p, "Ready-made set-ups")
        d.picture("2-window")
        d.xdo("windowmove", w.id, 560, 60)
        time.sleep(1)

        def make(name, n, *picked):
            """Picks things in the view, then the n-th set-up of the list."""
            e.focus()
            e.key("Escape")
            for i, p in enumerate(picked):
                if i:
                    d.xdo("keydown", "ctrl")
                e.click(*p)
                if i:
                    d.xdo("keyup", "ctrl")
            w.focus()
            w.click(60, 27 + 24 * n)
            w.click(60, 27 + 24 * n)
            time.sleep(0.5)
            d.picture(name + "-tab")
        make("3-lever", 0, (200, 320), (435, 290))
        w.click(211, 151)
        time.sleep(0.5)
        d.picture("3-lever-made")
        make("4-text", 7, (420, 642))
        w.click(400, 130)
        w.click(400, 130)
        d.xdo("type", "You found the oil.")
        time.sleep(0.6)
        w.click(211, 228)
        time.sleep(0.5)
        d.picture("4-text-made")
        make("6-indoors", 9, (195, 620))
        w.click(211, 124)
        time.sleep(0.5)
        d.picture("6-indoors-made")
        make("5-way", 8, (420, 642))
        for y, place in ((101, (850, 800)), (132, (120, 90))):
            w.click(251, y)
            time.sleep(0.5)
            e.focus()
            e.click(*place)
            time.sleep(0.5)
            w.focus()
        w.click(500, 300)         # the first click after the other window had the keys does nothing
        w.click(211, 188)
        time.sleep(0.5)
        d.picture("5-way-made")
        e.focus()
        e.save()
        need(not e.p.poll(), "the editor stopped")
    o = objects(g, 91, "nonfixed")
    need(len(o) == 9, f"the map holds {len(o)} objects, not the four, the zone round the chair, and two zones with two arrivals")
    one = lambda type_: next(x for x in o if x["type"] == type_)
    lever, door, chair, oil, zones = one(1022), one(3645), one(2187), one(968), [x for x in o if x["type"] == 1111]
    me, L, D, T, C = 0x1000063C, 0x10000640, 0x10000644, 0x10000648, 0x1000064C
    calls = at(3, 91, lever["x"], lever["row"] + 1, lever["z"] + 10)
    for x, slot in ((lever, L), (door, D), (chair, C)):
        calls += look_for(4, x["x"], x["row"], x["z"], 200, x["type"], slot)
    calls += look_for(4, lever["x"], lever["row"], lever["z"], 3000, 0, me)
    see = lambda t: [f"{t} show *{D:x}+14", f"{t} show *{C:x}+14"]
    calls += see(5) + [f"6 4BEE70 ecx=*{D:x} *{me:x}"] + see(9)                                   # the door by hand
    calls += [f"10 4BEE70 ecx=*{L:x} *{me:x}"] + see(14) + [f"15 4BEE70 ecx=*{L:x} *{me:x}"] + see(19)        # the lever, twice
    calls += at(20, 91, chair["x"] + 0.6, chair["row"], chair["z"] + 10) + see(23)
    calls += at(24, 91, 80, 80, lever["z"] + 10) + see(27)
    for t, z in zip((29, 34), zones):
        calls += at(t, 91, z["x"], z["row"], z["z"] + 5)
    calls += at(40, 91, oil["x"] + 0.6, oil["row"], oil["z"] + 10)
    calls += [x for x in look_for(41, oil["x"], oil["row"], oil["z"], 200, 968, T) if " show " not in x]          # only now: objects move in memory when the Avatar goes far
    calls += [f"42 4C3910 ecx=0x1000065C *{T:x}", "42 poke 1000065C $", "42 44CEB0 ecx=0x1000065C"]
    keys = [(45 * 30, "key 38 1"), (47 * 30, "key 38 0"), (48 * 30, "key 27 1"), (48 * 30 + 3, "key 27 0"), (50 * 30, "key 38 1"), (52 * 30, "key 38 0")]
    # a new game has no backpack for the oil to go into: give one, and play it as a mod
    cli("start-items", g, 5259, 5299, 946, 5268)
    player, env = c.game("clean"), dict(os.environ, U9MM_HOME=str(c.work / "manager"))
    mods = lambda *a: run("dotnet", MODCLI, *a, env=env)
    mods("make", g, c.work / "trial.u9mod", "--id", "test.set-ups", "--name", "Set-ups")
    mods("import", c.work / "trial.u9mod")
    mods("apply", player, "test.set-ups")
    ev, log = play(c.port, player, c.work / "play", calls, keys, frames=54 * 30, program="u9-mod.exe", timeout=150)
    where = {int(x[0]): (float(x[3]) / UNITS, float(x[4]) / UNITS) for x in ev if x[1] == "at" and x[2] == "0"}
    spot = lambda t: where[max(f for f in where if f <= t * 30)]
    away = lambda p, q: math.dist(p, q)
    got = [v for v in shown(log)][-12:]
    opened, hidden = [bool(v & 0x20000) for v in got[0::2]], [bool(v & 0x40000) for v in got[1::2]]
    need(opened[:4] == [False, False, True, False], f"the locked door stood open at the start, after a hand, after the lever, after the lever again: {opened[:4]}")
    need(hidden == [True, True, True, True, False, True], f"the chair was hidden: {hidden}")
    for t, here, there in ((32, zones[0], zones[1]), (37, zones[1], zones[0])):
        far = away(spot(t), (there["x"], there["row"]))
        need(2 < far < 4, f"the way came out {far:.1f} points from the other place")
    still, free = away(spot(44.5), spot(47.5)), away(spot(49.5), spot(53))
    need(still < 0.1 and free > 1, f"the Avatar walked {still:.1f} points while the text was open and {free:.1f} after it")
    raise Look("1: lever, door, chair, oil. 3 to 6: a tab each, what is selected in words, and what was made below")


@check("small helpers: a torch and a banner turned out of walls, a favourite and recent types above the list, repeat, cut and paste in the same place")
def small_helpers(c):
    g = c.game()
    count = lambda t: sum(f"type {t:>5}" in l for l in cli("objects", g, 9).splitlines())
    torches, banners = count(861), count(3815)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "500,492", "--distance", 22, "--pitch", 30, section="Place")
        e.click(1200, 301)
        d.xdo("type", "861")
        time.sleep(1)
        e.click(1200, 362)
        e.click(1343, 757)                                  # the star
        e.click(1226, 757)                                  # Place
        e.click(860, 500)                                   # the house on the right
        time.sleep(1)
        d.picture("1-torch")
        e.click(1200, 313)                                  # the panel above is a line higher now
        e.key("ctrl+a")
        d.xdo("type", "3815")
        time.sleep(1)
        e.click(1200, 415)
        e.click(1226, 757)
        e.click(365, 375)                                   # the house on the left
        time.sleep(1)
        d.picture("2-banner")
        e.key("Escape")
        e.key("ctrl+shift+d")
        w = Window(d, e.p, "Repeat")
        time.sleep(3)
        d.picture("3-repeat")
        w.click(45, 293)
        w.click(45, 293)
        time.sleep(3)
        d.picture("4-repeated")
        w.key("Escape")
        e.focus()
        e.save()
        need((count(861), count(3815)) == (torches + 1, banners + 6), f"{count(861) - torches} torches and {count(3815) - banners} banners more")
        e.key("ctrl+x")
        e.save()
        need(count(3815) == banners + 1, f"{count(3815) - banners} banners left after cutting five")
        e.key("ctrl+shift+v")
        time.sleep(1)
        d.picture("5-back")
        e.save()
        need(count(3815) == banners + 6, f"{count(3815) - banners} banners after pasting them back")
    raise Look("1: the torch stands out of the wall; 2: the banner lies on the wall, two chips above the list, one with a golden edge; 4 and 5: six banners in a row")


@check("scatter: three types mixed along a drag, one undo step, Ctrl+drag takes them away, saved")
def scatter(c):
    g = c.game()
    cli("new-map", g, 91, "Meadow", "--size", 128, "--ground", 300)
    count = lambda: sum(f"type  {t}" in l or f"type   {t}" in l for l in cli("objects", g, 91).splitlines() for t in (736, 1025, 1026))
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 40, "--pitch", 45, section="Scatter")
        for y in (617, 580, 543):                           # rows of the list; it stays where it is
            e.click(1200, y)
        e.click(1074, 350)                                  # Scatter
        e.click(300, 300)
        e.drag(200, 500, 820, 600)
        time.sleep(1)
        d.picture("1-scattered")
        e.save()
        both = count()
        need(both > 15, f"{both} objects after a click and a drag")
        e.key("ctrl+z")
        e.save()
        first = count()
        need(0 < first < 15, f"{first} objects after undoing the drag")
        d.xdo("keydown", "ctrl")
        e.click(300, 300)
        d.xdo("keyup", "ctrl")
        time.sleep(1)
        d.picture("2-taken-away")
        e.save()
        need(count() < first, "Ctrl+click took nothing away")
        e.key("Escape")
        d.picture("3-stopped")
    raise Look("1: small trees and stumps along the drag, none close together, a yellow circle; 3: no circle")


@check("several pieces join by an open end: a copied section, the selected group, a prefab of the library; undo goes back to the end before")
def join_parts(c):
    g = c.game()
    cli("new-map", g, 91, "Parts", "--size", 128, "--ground", 265, "--underground")
    cli("join", g, 91, "--at", "8000,8000,1073,35", "1422", "1422:2")
    cli("join", g, 91, "--at", "9600,8000,1073,0", "1410", "1422")
    saved = c.work / "config/U9Editor/prefabs"
    saved.mkdir(parents=True)
    cli("prefab-copy", g, 91, 73, 60, 77, 68, saved / "Two pieces.u9prefab")
    count = lambda: cli("ends", g, "--map", 91, "--all").splitlines()[0]
    need("8 ends, 4 joined, 0 at something else, 4 open" in count(), count())
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--kit", 21, "--look", "68,62", "--distance", 22, "--pitch", 65, section="Building kit")
        time.sleep(6)                                       # the ends of the pieces are read
        d.xdo("keydown", "ctrl")
        e.drag(640, 250, 870, 560)
        d.xdo("keyup", "ctrl")
        e.key("ctrl+c")
        e.click(511, 443)
        time.sleep(2)
        e.click(790, 222)                                   # From the prefab library
        e.settle()
        d.picture("1-library")
        e.move(790, 350)
        d.xdo("click", "--repeat", "30", "4")
        e.move(775, 440)
        e.settle()
        d.picture("2-copied")
        e.click(775, 440)                                   # the copied section
        time.sleep(1)
        d.picture("3-joined")
        e.save()
        need("12 ends, 8 joined, 0 at something else, 4 open" in count(), count())
        e.key("ctrl+z")
        time.sleep(1)
        d.picture("4-undone")
        e.key("Escape")
        d.xdo("keydown", "ctrl")
        e.drag(640, 250, 870, 560)
        d.xdo("keyup", "ctrl")
        e.click(511, 443)
        time.sleep(2)
        e.click(875, 307)                                   # the selected group, by its other end
        time.sleep(1)
        d.picture("5-moved")
        e.save()
        need("8 ends, 6 joined, 0 at something else, 2 open" in count(), count())
    raise Look("1: \"From the prefab library\" with two pictures of the saved stretch; 2: a second stretch tried at the left one; 5: one tunnel of four pieces")


@check("as after its script: Lantern Isle's boulders aside, from the lever and from a boulder, a click through them, an edit meanwhile; Ctrl+H hides the same again")
def after_script(c):
    g = c.game()
    cli("sample", g)
    lever, boulder, view = (842, 427), (410, 420), (300, 360, 400, 160)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "45,57", "--distance", 9, "--pitch", 75, section="Find")
        start = pixels(d.picture("1-start"), view)
        e.click(*lever)
        e.key("j")
        time.sleep(1)
        need(pixels(d.picture("2-after"), view) != start, "J on the lever changed nothing")
        e.key("j")
        e.key("Escape")
        e.click(*boulder)
        name = pixels(d.picture("3-boulder"), NAME_AT)
        e.key("j")
        time.sleep(2)
        d.picture("4-from-the-boulder")
        e.key("Page_Up")                                    # an edit: it stays as after the script
        e.key("ctrl+z")
        e.key("Escape")
        e.click(*boulder)
        need(pixels(d.picture("5-clicked-through"), NAME_AT) != name, "the click found the boulder that is shown elsewhere")
        e.key("Escape")
        e.key("j")
        time.sleep(1)
        e.click(*boulder)
        need(pixels(d.picture("6-start-again"), NAME_AT) == name, "the boulder is not back")
        e.key("h")
        hidden = pixels(d.picture("7-hidden"), view)
        e.key("ctrl+h")
        e.key("ctrl+h")
        need(pixels(d.picture("8-hidden-again"), view) == hidden, "Ctrl+H did not hide the same again")
    raise Look("2, 4, 5: a boulder to each side, \"As after 1 script\" at the bottom; 7, 8: one boulder gone")


@check("script lines: orange from Lantern Isle's lever to its boulders, blue at a boulder; an edit takes them along; a lever on map 9")
def script_lines(c):
    g = c.game()
    cli("sample", g)
    lever, boulder, view = (842, 427), (410, 420), (60, 130, 980, 560)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "45,57", "--distance", 9, "--pitch", 75, section="Find")
        e.move(600, 200)
        time.sleep(1)
        start = pixels(d.picture("1-start"), view)
        e.key("k")
        e.move(*lever)
        time.sleep(3)
        from_lever = pixels(d.picture("2-from-the-lever"), view)
        need(from_lever != start, "no lines at the lever")
        e.move(*boulder)
        time.sleep(1)
        need(pixels(d.picture("3-to-a-boulder"), view) not in (start, from_lever), "the boulder shows the lever's lines")
        e.click(*lever)
        e.key("Page_Up")
        e.move(600, 200)
        time.sleep(3)
        d.picture("4-selected-and-raised")
        e.key("ctrl+z")
        e.key("Escape")
        e.key("k")
        e.move(600, 205)
        time.sleep(1)
        d.picture("5-off")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "429.2,141.8", "--distance", 14, "--pitch", 60, section="Find")
        e.key("k")
        e.click(528, 466)
        time.sleep(3)
        d.picture("6-map-9")
    raise Look("2: orange arrows from the lever to two boulders and their markers, the counts at the bottom right; 3: one blue arrow from the lever; 4: as 2, for the selected lever; 5: none; 6: blue ones to the Shrine of Honor")


@check("height cut: roofs away, a click finds what is below, the slider and Alt+wheel move it, C puts all back")
def height_cut(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "720,424", "--distance", 26, "--pitch", 50, section="Find")
        e.click(180, 370)
        roof = pixels(d.picture("1-roof"), NAME_AT)
        e.key("Escape")
        e.move(180, 370)                                    # on the roof: the cut is measured from the ground below it
        e.key("c")
        d.picture("2-cut")
        e.click(180, 370)
        need(pixels(d.picture("3-inside"), NAME_AT) != roof, "the click found the roof that is cut away")
        view = (100, 200, 800, 400)
        before = pixels(d.picture("3-inside"), view)
        e.move(500, 690)
        d.xdo("keydown", "alt")
        for _ in range(4): d.xdo("click", "4")
        d.xdo("keyup", "alt")
        e.settle()
        need(pixels(d.picture("4-higher"), view) != before, "Alt+wheel did not move the cut")
        e.key("c")
        e.key("Escape")
        e.click(180, 370)
        need(pixels(d.picture("5-whole"), NAME_AT) == roof, "the roof is not back")
    raise Look("2: rooms without roofs, the slider at the bottom; 4: cut higher")


@check("Replace type: a roof on all 11 maps that have it, without opening them; one undo on the open map; saved")
def replace_type(c):
    g = c.game()
    def count(t):
        return int(cli("replace", g, "all", t, 2009 if t != 2009 else 2023, "--dry-run").splitlines()[-1].split()[0])
    had, other = count(2023), count(2009)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "720,424", "--distance", 26, "--pitch", 50, section="Find")
        e.click(180, 370)
        e.key("ctrl+r")
        time.sleep(3)
        w = Window(d, e.p, "Replace type")
        w.click(300, 590)                                   # the first click in a new window does nothing
        w.click(70, 68)                                     # All on all maps
        w.click(150, 117)
        w.type("2009")
        time.sleep(1)
        w.click(150, 156)
        d.picture("1-window")
        w.click(40, 594)
        time.sleep(3)
        e.focus()
        d.picture("2-replaced")
        e.save()
        need((count(2023), count(2009)) == (0, other + had), f"{count(2023)} left of {had}, {count(2009)} of the new type, {other} before")
        e.key("ctrl+z")
        e.save()
        need(count(2023) == 1, f"after undo {count(2023)} on the open map")
    raise Look("1: what is replaced and by what, nothing cut off; 2: the other object where the roof was")


@check("Map > Check for problems: nothing in the game as shipped; after a delete, the links that lead nowhere, a double-click goes to one; said before a mod is made")
def problems(c):
    g = c.game()
    cli("new-map", g, 91, "Rooms", "--size", 128, "--ground", 265, "--underground")
    need(cli("check", g).startswith("nothing found"), "u9 check finds faults in the game as shipped")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "60,60", "--distance", 20, section="Find")
        e.key("F8")
        w = Window(d, e.p, "Problems")
        time.sleep(8)
        d.picture("1-nothing")
        stop(e.p)
    cli("join", g, 91, "--at", "7680,7680,1110", 1410, 1422)
    found = cli("check", g)
    need("Open end, map 91" in found, f"u9 check says: {found[-300:]}")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "720,424", "--distance", 26, section="Find")
        e.key("F8")
        w = Window(d, e.p, "Problems")
        time.sleep(8)
        d.picture("2-found")
        w.click(200, 75)
        w.click(200, 75, times=2)
        time.sleep(4)
        d.picture("3-there")
        e.menu("f", "m")
        time.sleep(8)
        d.picture("4-export")
    raise Look("1: No problems found; 2: two open ends on map 91; 3: map 91 with the piece selected; 4: the problems said above the mod's name")


@check("highways: a point dragged, a highway made of a point there is and two on the ground, a point put in and one taken out")
def highways(c):
    g = c.game()
    points, ways = highway_file(c.gamedata)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, "--look", "27,107", "--distance", 14, section="Highways")
        e.click(1150, 385)
        d.picture("1-picked")
        e.click(592, 481)
        d.picture("1b-point")
        e.key("2")
        e.drag(592, 484, 652, 520)      # by its middle: over the ground, not along an arrow
        d.picture("1c-dragged")
        e.drag(712, 520, 742, 520)      # by the arrow east
        d.picture("2-moved")
        e.key("1")
        e.key("Escape")                 # nothing selected: the panel is as tall as before
        e.click(1084, 588)
        e.click(598, 403)
        e.click(750, 500)
        e.click(750, 620)
        d.picture("3-making")
        e.key("Return")
        d.picture("4-made")
        e.click(1150, 637)
        e.click(1076, 771)
        e.click(850, 560)
        e.click(1150, 677)
        e.click(1161, 771)
        d.picture("5-changed")
        e.save()
    now, made = highway_file(g)
    moved = [i for i in points if now.get(i) != points[i]]
    new = sorted(set(now) - set(points))
    need(len(moved) == 1 and moved[0] in ways[50003, 50007][1], f"points moved: {moved}")
    need(len(new) == 3, f"new points: {new}")
    marks = {(o["link"], o["x"], o["row"]) for o in objects(g, 140, "nonfixed") if o["type"] == 1134}
    for i in moved + new:
        need(any(l == i and abs(x * 128 - now[i][0]) <= 3 and abs(r * 128 - now[i][1]) <= 3 for l, x, r in marks), f"point {i} at {now[i]} has no marker there")
    extra = {k: v for k, v in made.items() if k not in ways}
    need(len(extra) == 2, f"new highways: {extra}")
    there, back = sorted(extra.values(), key=lambda w: w[1][0])
    need(len(back[1]) == 3 and len(there[1]) == 3 and set(there[1]) != set(back[1]), f"not one way changed and the way back left: {extra}")
    for k, (cost, ids) in made.items():
        if k in ways and moved[0] not in ids:
            need(ways[k] == (cost, ids), f"highway {k} changed")
        elif abs(cost - sum(math.dist(now[a], now[b]) for a, b in zip(ids, ids[1:])) / 16) > 1:
            need(False, f"highway {k} costs {cost}")
    return f"point {moved[0]} moved, {len(new)} made, highways {', '.join(f'{a} to {b}' for a, b in extra)}"


@check("an adventure of its own: a new map, start and character made into a mod, installed on a clean copy, played, and taken out again")
def adventure(c):
    maker, player = c.game("maker"), c.game("player")
    cli("new-map", maker, 91, "The Isle", "--size", 128)
    cli("room", maker, 91, "--kit", 10, "--types", 666, "--corner", 664, "--floor", 663, "--z", 1028, "5120,5120", "6272,5120", "5120,6272")
    cli("start", maker, 91, 64, 70, 1040, "20:15")
    cli("character", maker, 91, "name", "Mira of the Isle")
    cli("character", maker, 91, "home", 91, 66, 74, 1024)
    env = dict(os.environ, U9MM_HOME=str(c.work / "manager"))
    mods = lambda *a: run("dotnet", MODCLI, *a, env=env)
    mods("make", maker, c.work / "isle.u9mod", "--id", "check.isle", "--name", "The Isle")
    files_of = lambda folder: {str(p.relative_to(folder)): os.readlink(p) if p.is_symlink() else p.read_bytes() for p in (folder / "static").iterdir()}
    clean = files_of(player)
    mods("import", c.work / "isle.u9mod")
    mods("apply", player, "check.isle")
    need(all((player / f).is_file() for f in ("static/terrain.91", "static/fixed.91", "runtime/nonfixed.91", "u9-mod.exe")), "the mod's files are not all there")
    said = ""
    if c.port:
        ev, _ = play(c.port, player, c.work / "play", [], frames=360, program="u9-mod.exe", timeout=100)
        me = [e for e in ev if e[1] == "at" and e[2] == "0"]
        need(me and math.dist((int(me[0][3]) / UNITS, int(me[0][4]) / UNITS), (64, 70)) < 1, f"the Avatar is not at the new start: {me[:2]}")
        her = [e[2].lstrip("+") for e in ev if e[1] == "ai" and "Mira" in e[3:]]
        need(her, f"the character is not there; seen: {[e for e in ev if e[1] == 'ai'][:5]}")
        at_ = [e for e in ev if e[1] == "at" and e[2] == her[0]]
        need(not at_ or math.dist((int(at_[0][3]) / UNITS, int(at_[0][4]) / UNITS), (66, 74)) < 6, f"she is elsewhere: {at_[:1]}")
        said = f"; a new game starts at {int(me[0][3]) / UNITS:.1f}, {int(me[0][4]) / UNITS:.1f} on the new map with her there"
        for f in (player / "savegame").glob("*"):
            f.unlink()
    mods("original", player)
    need(not (player / "static/terrain.91").exists() and not (player / "u9-mod.exe").exists(), "the mod's files are still there")
    now = files_of(player)
    changed = [f for f in set(clean) | set(now) if now.get(f) != clean.get(f)]
    need(not changed, f"not as before: {changed[:5]}")
    return "installed and taken out again" + said


def sample_story(c, game):
    """Plays Lantern Isle by keys and calls: the three talks, the lever, the cave, the oil, the tower, the thanks. The six flags after each part."""
    flags = range(500, 506)
    read = lambda t: [x for f in flags for x in (f"{t} 6159D0 ecx=*1333E64 {f}", f"{t} show $")]
    slots, me = {"orla": (261, 0x10000640), "bram": (311, 0x10000644), "pip": (275, 0x10000648)}, 0x1000063C
    calls = [x for type_, slot in slots.values() for x in look_for(3, 61, 88, 0, 30000, type_, slot)] + look_for(3, 61, 88, 0, 3000, 0, me)
    keys = []
    isle, cave = objects(game, 91, "nonfixed"), objects(game, 92, "nonfixed")
    one = lambda where, type_, link=None: next(o for o in where if o["type"] == type_ and link in (None, o["link"]))

    quiet = lambda lines: [l for l in lines if " show " not in l]      # only the flags are to be shown from here on

    def talk(t, who, reply, until):
        calls.append(f"{t} 4BEE70 ecx=*{slots[who][1]:x} *{me:x}")
        for s in range(t * 30 + 60, until * 30, 40):    # a reply by its number, then Enter past the lines without a voice
            keys.extend([(s, f"key {48 + reply} 1"), (s + 3, f"key {48 + reply} 0"), (s + 20, "key 13 1"), (s + 23, "key 13 0")])
        calls.extend(read(until + 1))

    talk(5, "orla", 1, 30)
    talk(33, "bram", 1, 50)
    talk(53, "pip", 2, 82)
    lever, boulder, before = one(isle, 1022), one(isle, 5303, 220), one(isle, 1134, 225)
    calls += at(85, 91, lever["x"], lever["row"] + 1, lever["z"] + 20) + quiet(look_for(86, lever["x"], lever["row"], lever["z"], 200, 1022, 0x10000650))
    calls += [f"87 4BEE70 ecx=*10000650 *{me:x}"]
    calls += at(95, 91, before["x"], before["row"], before["z"] + 20)      # between where the boulders were, and on into the tunnel
    keys += [(96 * 30, "key 38 1"), (99 * 30, "key 38 0")]
    oil, out = one(cave, 968), one(cave, 1111)
    calls += at(104, 92, oil["x"] + 0.6, oil["row"], oil["z"] + 15) + quiet(look_for(105, oil["x"], oil["row"], oil["z"], 300, 968, 0x10000658))
    calls += ["106 4C3910 ecx=0x1000065C *10000658", "106 poke 1000065C $", "106 44CEB0 ecx=0x1000065C"]          # into the backpack, as by hand
    keys += [(112 * 30, "key 27 1"), (112 * 30 + 3, "key 27 0")]          # Escape closes the text; time stands still until then
    calls += at(118, 92, out["x"], out["row"], out["z"])                    # the way out
    # up the tower: a jump every five seconds, half a round of the stones
    tower = next(o for o in objects(game, 91, "fixed") if o["type"] == 2002)
    stones = sorted((o for o in isle if o["type"] == 679 and o["link"] in (230, 231)), key=lambda o: o["z"])
    aims = [(o["x"], o["row"], o["z"] + 64) for o in stones]
    aims.append((tower["x"] + 0.4 * (aims[-1][0] - tower["x"]), tower["row"] + 0.4 * (aims[-1][1] - tower["row"]), tower["z"] + 672))
    calls += at(123, 91, aims[0][0] - 1.6, aims[0][1], tower["z"] + 10)
    calls += [f"{128.5 + 5 * i} 57BFE0 ecx=*131F668+0+e8 ({x * UNITS:.1f},{row * UNITS:.1f},{z:.1f})" for i, (x, row, z) in enumerate(aims)]
    calls += read(180)
    talk(184, "orla", 1, 205)
    ev, log = play(c.port, game, c.work / "play", calls, keys, frames=212 * 30, program="u9-mod.exe", timeout=170)
    maps = [e[2] for e in ev if e[1] == "map"]
    need(maps == ["91", "92", "91"], f"the way through the boulders into the cave and back went over the maps {maps}")
    got = [v & 255 for v in shown(log)[-5 * len(flags):]]
    return [got[i:i + len(flags)] for i in range(0, len(got), len(flags))]


@check("the sample adventure: built, made into a mod, installed on a clean copy, and its story played to the end", port=True)
def sample(c):
    maker, player = c.game("maker"), c.game("player")
    cli("sample", maker, REPO / "samples/lantern-isle")
    cli("start-items", maker, 5259, 5299, 946, 5268)        # not the spellbook: the replies' keys would open it once a conversation is over
    env = dict(os.environ, U9MM_HOME=str(c.work / "manager"))
    mods = lambda *a: run("dotnet", MODCLI, *a, env=env)
    mods("make", maker, c.work / "isle.u9mod", "--id", "sample.lantern-isle", "--name", "Lantern Isle", "--conversations", "lantern-isle")
    mods("import", c.work / "isle.u9mod")
    mods("apply", player, "sample.lantern-isle")
    # beacon lit, Orla asked, Bram told, Pip told, Orla thanked, dressed
    parts = {"Orla asks": [0, 1, 0, 0, 0, 1], "Bram tells": [0, 1, 1, 0, 0, 1], "Pip tells": [0, 1, 1, 1, 0, 1],
             "the beacon": [1, 1, 1, 1, 0, 1], "Orla thanks": [1, 1, 1, 1, 1, 1]}
    for (part, want), got in zip(parts.items(), sample_story(c, player), strict=True):
        need(got == want, f"{part}: flags 500 to 505 are {got}, not {want}")
    for f in (player / "savegame").glob("*"):
        f.unlink()
    (player / "mods/log.txt").unlink(missing_ok=True)       # the port's own
    mods("original", player)
    need(not (player / "mods/lantern-isle").exists(), "the conversations are still there")
    return "built, installed from one file, played from the shore through the cave and up the tower to Orla's thanks, and taken out again"


@check("a trigger zone made in the script window on a new map, its script written, its size and link number set, saved")
def zone(c):
    g = c.game()
    cli("new-map", g, 91, "The Isle", "--size", 128)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 6, section="Properties")
        e.click(500, 450)
        e.key("ctrl+t")
        w = Window(d, e.p, "Trigger scripts")
        time.sleep(1)
        w.click(99, 16)
        time.sleep(1)
        w.type("global[505] = 1")
        w.key("Escape")
        w.key("ctrl+Return")
        time.sleep(1)
        d.picture("1-script")
        w.d.xdo("windowclose", w.id)
        time.sleep(1)
        e.focus()
        d.picture("2-contents")
        for x, text in ((1073, 6), (1140, 5), (1209, 2)):
            Window.click(e, x, 359)             # without waiting for the 3D view, which stays as it is
            Window.key(e, "ctrl+a")
            e.type(str(text))
        Window.key(e, "Return")
        time.sleep(1)
        Window.click(e, 1119, 333)
        Window.key(e, "ctrl+a")
        e.type("4321")
        Window.key(e, "Return")
        time.sleep(1)
        d.picture("3-set")
        e.save()
    made = [o for o in objects(g, 91, "nonfixed") if o["type"] == 1111]
    need(len(made) == 1, f"not one zone: {made}")
    said = " ".join(cli("objects", g, 91, "nonfixed", "--type", 1111, "--props").split())
    need("link 4321 " in said and "Trigger Area: 49169, 16544" in said, f"not 6 by 5 by 2 points with link 4321: {said}")
    slot = said.split("OO Trigger: ")[1].split(",")[0]
    script = cli("script", g, slot)
    need("global[505] = 1" in script, f"script {slot} is {script}")
    raise Look("2 and 3: the rows for the link number and the zone's size, nothing cut off")


@check("File > Export changes as mod: a new map and the conversations of a text mod in one file")
def export(c):
    g = c.game()
    cli("new-map", g, 91, "The Isle", "--size", 128)
    shutil.copytree(REPO / "samples/lantern-isle/dialogue", g / "mods/isle/dialogue")
    out = c.work / "the-isle.u9mod"
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 91, "--look", "64,64", "--distance", 6)
        e.menu("f", "m")
        w = Window(d, e.p, "Export changes as mod")
        w.type("The Isle")
        time.sleep(0.5)
        d.picture("1-asked")
        w.key("Return")
        Window(d, e.p, "Save the mod", 15)      # GTK is slow to open its first dialog
        e.choose("Save the mod", out.with_suffix(""))         # the dialog keeps the ending of the name it offers
        time.sleep(2)
        d.picture("2-made")
    need(out.is_file(), "no mod was made")
    said = run("dotnet", MODCLI, "info", out, env=dict(os.environ, U9MM_HOME=str(c.work / "manager")))
    for f in ("static/terrain.91", *(f"mods/isle/dialogue/{n}.txt" for n in ("bram", "names", "orla", "pip"))):
        need(f in said, f"{f} is not in the mod: {said}")
    raise Look("1-asked: the row Conversations says isle, nothing cut off; 2-made: the status line names 4 conversation files")


@check("the windows for an adventure of its own: a new map made, a character renamed and moved there, the start set")
def adventure_windows(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, "--look", "27,107", "--distance", 14)
        e.menu("m", "n")
        w = Window(d, e.p, "New map")
        w.type("The Isle")
        d.picture("1-new-map")
        w.key("Return")
        time.sleep(1)
        e.focus()
        e.settle()
        need((g / "static/terrain.91").is_file(), "no terrain.91 was made")
        d.picture("2-made")
        e.key("ctrl+n")
        w = Window(d, e.p, "Characters and schedules")
        w.click(130, 19)
        w.type("91")
        time.sleep(1)
        w.click(130, 67)
        w.click(330, 43)
        w.key("ctrl+a")
        w.type("Mira")
        w.click(480, 43)
        time.sleep(0.5)
        w.click(545, 43)
        time.sleep(0.8)
        d.picture("3-character")
        w.key("ctrl+s")
        time.sleep(1.5)
        d.xdo("windowclose", w.id, check=False)
        time.sleep(1)
        e.focus()
        e.menu("g", "n", picture="4-game-menu")
        w = Window(d, e.p, "Where a new game starts")
        d.picture("5-start")
        w.key("Tab")
        w.click(50, 170)
        time.sleep(1)
        d.picture("6-set")
    said = cli("character", g, 91)
    need("Mira" in said and "map 91" in said, f"the character: {said}")
    raise Look(f"{said.strip()}; start: {cli('start', g).strip()}; 1 to 6: the windows, nothing cut off")


@check("a game that cannot be started says why in a window: a start script with its own game folder, a folder without U9GL, a program that ends at once")
def not_started(c):
    g = c.game()
    cli("start", g, 140, 27, 107, 200, "12:00")
    script, program, ran = c.work / "record.sh", c.work / "out/bin/linux/u9linux", c.work / "ran.txt"
    script.write_text(f"#!/bin/bash\ncd '{g}' && echo script >> '{ran}'\n")
    program.parent.mkdir(parents=True)
    # stands in for the port: a compiled program, so that it is not taken for a script
    (c.work / "p.c").write_text(f'#include <stdio.h>\nint main(){{FILE*f=fopen("{ran}","a");fprintf(f,"program\\n");fclose(f);fprintf(stderr,"u9linux: no picture\\n");return 3;}}\n')
    if not shutil.which("cc"):
        raise Skipped("needs a C compiler (cc)")
    run("cc", "-o", program, c.work / "p.c")
    script.chmod(0o755)

    def start(e):
        e.menu("p", "s")

    def closed(d, title):
        end = time.time() + 10
        while time.time() < end and d.windows(title):
            time.sleep(0.2)
        need(not d.windows(title), f"the window \"{title}\" did not close")

    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, "--look", "60,60", "--distance", 14, port=script)
        start(e)
        w = Window(d, e.p, "^The game was not started$")
        d.picture("1-a-script")
        w.key("Return")                                 # Use that one: the program found near the script
        w = Window(d, e.p, "^The game stopped$")
        d.picture("2-ended-at-once")
        need(ran.read_text().split() == ["program"], f"what ran: {ran.read_text().split()}")
        need(json.loads((c.work / "config/U9Editor/settings.json").read_text())["LinuxPort"] == str(program), "the program near the script was not remembered")
        w.key("Return")
        closed(d, "^The game stopped$")
        stop(e.p)
        e = Editor(d, g, "--map", 140, "--look", "60,60", "--distance", 14, settings={"PlayWith": 2, "U9glFolder": str(g)})
        start(e)
        w = Window(d, e.p, "^The game was not started$")
        d.picture("3-no-u9gl")
        w.key("Escape")
        closed(d, "^The game was not started$")
    need(ran.read_text().split() == ["program"], "something else ran")
    raise Look("1: why the script cannot be used, and the program near it; 2: ended after 0 seconds, with what it said; 3: the game folder is not a U9GL build")


@check("Play from the start, with the start moved: the game begins there")
def play_start(c):
    if not c.port:
        raise Skipped("needs --port")
    g = c.game()
    cli("start", g, 140, 27, 107, 200, "12:00")
    stand_in = c.work / "u9linux"
    (c.work / "keys.txt").write_text("150 end\n")
    stand_in.write_text(f"#!/bin/sh\nexport U9_SIM='{c.work}/keys.txt' U9_SIM_EVENTS='{c.work}/events.txt'\nexec '{c.port}' \"$@\"\n")
    stand_in.chmod(0o755)
    said = []
    programs = [("original", {})] + ([("rebuilt", {"PlayWith": 1, "RebuiltProgram": str(rebuilt(c.port))})] if rebuilt(c.port) else [])
    for name, more in programs:
        (c.work / "events.txt").unlink(missing_ok=True)
        with Display(c.work) as d:
            e = Editor(d, g, "--map", 140, "--look", "60,60", "--distance", 14, port=stand_in, settings=more)
            e.menu("p", "s")
            end = time.time() + 40
            while time.time() < end and "end" not in state(c.work):
                time.sleep(0.5)
            d.picture(f"1-played-{name}")
        ev = [l.split() for l in (c.work / "events.txt").read_text().splitlines()] if (c.work / "events.txt").exists() else []
        me = [e for e in ev if e[1] == "at" and e[2] == "0"]
        need(me, f"the {name} game did not start")
        # the rebuilt program begins in its own place and is sent on after two seconds
        x, row = (int(v) / UNITS for v in me[0 if name == "original" else -1][3:5])
        need(math.dist((x, row), (27, 107)) < 1.5, f"the Avatar began at {x:.1f},{row:.1f} in the {name} program, not 27,107")
        said.append(f"{name}: {x:.1f},{row:.1f}")
    return "the game began at " + "; ".join(said)


@check("Examples > Open Lantern Isle: the sample made in a copy of the game, opened, played from its start; back to the game, and opened again")
def example(c):
    g = c.game()
    before = fingerprint(g)
    made = c.work / "data/U9Editor/lantern-isle"
    other = c.work / "other-mods"                       # a chosen folder of text mods must not hide the sample's conversations
    other.mkdir()
    stand_in = c.work / "u9linux"
    if c.port:
        (c.work / "keys.txt").write_text("150 end\n")
        stand_in.write_text(f"#!/bin/sh\nexport U9_SIM='{c.work}/keys.txt' U9_SIM_EVENTS='{c.work}/events.txt'\nexec '{c.port}' \"$@\"\n")
        stand_in.chmod(0o755)
    try:
        with Display(c.work) as d:
            e = Editor(d, g, "--map", 140, "--look", "27,107", "--distance", 14, port=stand_in if c.port else None, settings={"TextModsFolder": str(other)})

            def press(answer, picture, opened):
                e.menu("x", "g" if opened == g.name else "l")
                w = Window(d, e.p, "Example adventure")
                time.sleep(0.5)
                d.picture(picture)
                w.key(answer)
                end = time.time() + 90
                while time.time() < end and not d.windows(f"U9 Editor.*/{opened}$"):
                    if d.windows("Making the example") and not (c.work / "2-making.png").exists():
                        d.picture("2-making")
                    time.sleep(0.2)
                need(d.windows(f"U9 Editor.*/{opened}$"), f"the editor did not open {opened}")
                e.focus()
                e.settle()
            press("Return", "1-asked", "lantern-isle")
            d.picture("3-opened")
            need((made / "static/terrain.91").is_file(), "there is no map 91 in the copy")
            need(not [f for f in made.rglob("*") if f.is_symlink()], "the copy has links into the game folder")
            if c.port:
                e.menu("p", "s")
                end = time.time() + 40
                while time.time() < end and "end" not in state(c.work):
                    time.sleep(0.5)
                ev = [l.split() for l in (c.work / "events.txt").read_text().splitlines()] if (c.work / "events.txt").exists() else []
                me = [v for v in ev if v[1] == "at" and v[2] == "0"]
                need(me, "the game did not start")
                x, row = int(me[0][3]) / UNITS, int(me[0][4]) / UNITS
                need(math.dist((x, row), (61, 88)) < 1.5, f"the Avatar began at {x:.1f},{row:.1f}, not on the shore at 61,88")
                need(list((c.work / "cache/U9Editor/play").glob("play-*/mods/lantern-isle/dialogue/orla.txt")), "the game ran without the sample's conversations")
                time.sleep(2)
                if d.windows("^The game stopped$"):     # so short a run is reported
                    Window(d, e.p, "^The game stopped$").key("Return")
                    e.focus()
            press("Return", "4-back", g.name)
            press("Return", "5-again", "lantern-isle")
            d.picture("6-opened-again")
        need(fingerprint(g) == before, "the game folder was changed")
    finally:
        shutil.rmtree(made.parent, ignore_errors=True)  # over a gigabyte
    raise Look("1, 4 and 5: the question, nothing cut off; 2: how far the copy is; 3 and 6: the island with its house, and nothing of the game's own maps in the map list")


def fight_window(c, d, e):
    e.menu("x", "f")
    w = Window(d, e.p, "Creature fights")
    time.sleep(1)
    return w


def runs_of(c):
    return sorted((c.work / "cache/U9Editor/play").glob("play-*"))


@check("Examples > Creature fights: one against three, watched in the game", port=True)
def fight(c):
    g = c.game()
    before = fingerprint(g)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, port=c.port)
        w = fight_window(c, d, e)
        w.click(45, 111)                        # how many of the second
        w.key("Down", "Down", "Return")
        d.picture("2-set-up")
        w.click(39, 614)                        # Start: a Bloated Demon against three Skeletons
        Window(d, e.p, "Ultima", wait=40)
        for i in range(4):
            time.sleep(6)
            d.picture(f"3-fight-{i + 1}")
        d.xdo("windowraise", w.id)
        time.sleep(1.5)
        time.sleep(4)
        d.picture("4-how-it-went")
        need(len(runs_of(c)) == 1, "there is not one run")
        maps = [f.name for f in (runs_of(c)[0] / "static").iterdir() if not f.is_symlink()]
        need(len(maps) == 2, f"the arena's files in the run: {maps}")
    need(fingerprint(g) == before, "the game folder was changed")
    raise Look("2: the window; 3: both in view by daylight, over the lying Avatar; 4: how it stands, with three on the right side")


@check("Examples > Creature fights: a knockout of three, the next fight started by the window, then stopped", port=True)
def tournament(c):
    g = c.game()
    before = fingerprint(g)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, port=c.port)
        w = fight_window(c, d, e)
        w.click(155, 25)                        # A tournament
        w.click(152, 110)                       # None
        for y in (134, 158, 182):               # the first three of the list
            w.click(20, y)
        d.picture("1-set-up")
        w.click(39, 614)                        # Start
        end = time.time() + 150
        def script():
            f = [r / "play.calls" for r in runs_of(c)]
            return f[-1].read_text() if f and f[-1].exists() else ""
        while not script() and time.time() < end:
            time.sleep(0.5)
        first = script()
        while time.time() < end and script() in ("", first):       # the folder of an ended run is used again
            time.sleep(0.5)
        need(script() not in ("", first), "the second fight did not start")
        time.sleep(12)
        d.xdo("windowraise", w.id)
        w.focus()
        time.sleep(1)
        d.picture("3-between")
        w.click(97, 614)                        # Stop
        time.sleep(2)
        d.picture("4-stopped")
        need(not d.windows("Ultima"), "the game runs on after Stop")
    need(fingerprint(g) == before, "the game folder was changed")
    raise Look("1: three chosen, 2 fights planned; 3: the first fight's outcome and who is still in; 4: stopped")


@check("conversations: lines that cannot come up are greyed by what is set under Try it", port=True)
def fade_lines(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, port=c.port)
        e.key("ctrl+shift+g")
        w = Window(d, e.p, "Conversations")
        time.sleep(1)
        w.click(100, 47)
        w.type("Dara")
        time.sleep(0.7)
        w.click(60, 100)
        time.sleep(1)
        w.click(960, 60)
        time.sleep(0.7)
        d.picture("1-try-it")
        w.click(1050, 465)
        w.key("Down", "Return")
        time.sleep(0.8)
        d.picture("2-new-game")
        w.click(901, 495)                               # flag 2 is set: another step of hers
        time.sleep(0.8)
        d.picture("3-after-compassion")
        w.click(1050, 452)                              # the list is higher by now: the count stands below it
        w.key("Down", "Return")
        time.sleep(0.8)
        d.picture("4-only-mine")
    raise Look("2: lines from 13 on grey but for step 10 and what it leads to, step 100's go 4 grey; 3: after the flag, go 10 grey and go 22 not; 4: only that flag rules lines out, the other boxes half set")


@check("Game > Conversations: one is changed, tried, saved in a new mod, and runs in the game", port=True)
def conversations(c):
    g = c.game()
    cli("character", g, 91, "home", 140, 27, 107, 4)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, "--look", "27,107", "--distance", 14, port=c.port)
        e.key("ctrl+shift+g")
        w = Window(d, e.p, "Conversations")
        time.sleep(1)
        w.click(100, 47)
        w.type("91")
        time.sleep(0.7)
        w.click(60, 100)
        time.sleep(1)
        d.picture("1-opened")
        w.click(400, 330)                               # her step 1: the Avatar speaks to her
        w.key("End")
        w.key("Return")
        w.type("    set flag 900")
        time.sleep(1)
        w.key("ctrl+Return")
        time.sleep(1)
        d.picture("2-tried")
        w.key("Return")
        w.type("nonsense")
        time.sleep(1)
        d.picture("3-mistake")
        w.key("shift+Home", "BackSpace", "shift+Home", "BackSpace", "BackSpace")
        time.sleep(1)
        w.key("ctrl+s")
        n = Window(d, e.p, "New mod")
        n.type("isle")
        n.key("Return")
        time.sleep(3)
        d.picture("4-saved")
    made = g / "mods/isle/dialogue/Altara.txt"
    need(made.is_file(), "no file was saved in the mod")
    text = made.read_text()
    need("set flag 900" in text and "nonsense" not in text, "the saved text is not what was typed")
    flags = []
    for name in ("with", "without"):
        if name == "without":
            (g / "mods").rename(c.work / "mods-aside")
        calls = at(2, 140, 28.5, 108.5, 20)
        calls += look_for(5, 28, 107, 6, 600, 91, 0x10000640) + look_for(5, 28.5, 108.5, -30, 600, 0, 0x10000644)
        calls += ["6 4BEE70 ecx=*10000640 *10000644"]                 # the Avatar uses her: they talk
        calls += [x for f in (900, 271) for x in (f"12 6159D0 ecx=*1333E64 {f}", "12 show $")]
        _, log = play(c.port, g, c.work / name, calls, frames=390, timeout=70)
        flags.append([v & 255 for v in shown(log)[-2:]])                # the game gives one byte
    need(flags == [[1, 1], [0, 1]], f"flags 900 (ours) and 271 (they talked): with the mod {flags[0]}, without it {flags[1]}")
    raise Look("in the game her step sets the new flag with the mod only; 1 to 4: the window, nothing cut off")


@check("NPC schedules: a character's empty schedule filled in the window, undone, redone and saved; with the Linux port also followed in the game")
def schedules(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 140, "--look", "24,107", "--distance", 14)
        e.key("ctrl+n")
        w = Window(d, e.p, "Characters and schedules")
        w.click(130, 19)
        w.type("222")
        time.sleep(1)
        w.click(130, 67)
        d.picture("1-picked")

        def entry(kind, a, b):
            w.click(950, 39)                # the list of kinds
            w.key("Home", *["Down"] * kind, "Return")
            for y, text in ((94, a), (120, b)):
                w.click(995, y)
                w.key("ctrl+a")
                w.type(str(text))
            w.click(812, 230 if kind else 202)      # Add; the button to fill in from the main window is above it
            time.sleep(0.5)

        entry(3, 50003, 140)
        entry(1, 50003, 50007)
        entry(0, 1, 0)
        d.picture("2-filled")
        w.click(530, 400)
        w.key("ctrl+z", "ctrl+z", "ctrl+z")
        time.sleep(1)
        d.picture("3-undone")
        w.key("ctrl+y", "ctrl+y", "ctrl+y")
        time.sleep(1)
        d.picture("4-redone")
        w.key("ctrl+s")
        file = next(p for p in (g / "static").iterdir() if p.name.lower() == "activity.flx")
        end = time.time() + 15
        while not Path(str(file) + ".orig").exists() and time.time() < end:
            time.sleep(0.3)
        time.sleep(0.6)
        d.picture("5-saved")
    now, was = file.read_bytes(), next(p for p in (c.gamedata / "static").iterdir() if p.name.lower() == "activity.flx").read_bytes()
    want = b"".join(struct.pack("<B4H", *x) for x in ((3, 50003, 140, 0, 0), (1, 50003, 50007, 0, 0), (4, 1, 0, 0, 0))) + b"\xff"
    need(want in now and want not in was, "the three entries are not in the saved file")
    if not c.port:
        return "saved; not tried in the game without the Linux port"

    def place(game, work):
        """Where he is each second."""
        ev, _ = play(c.port, game, work, at(2, 140, 24, 107, 200), frames=1650, timeout=100)
        him = [x[2] for x in ev if x[1] == "ai" and "Garys" in " ".join(x[3:])]
        need(him, "the character is not in the game")
        return [(int(x[0]) / 30, int(x[3]) / UNITS, int(x[4]) / UNITS) for x in ev if x[1] == "at" and x[2] == him[0].lstrip("+")]

    still, way = place(c.game("before"), c.work / "shipped"), place(g, c.work / "changed")
    need(all(math.dist(p[1:], (28.45, 108.48)) > 5 for p in still), f"he is there as shipped: {still[-1]}")
    # travel goes on on maps the Avatar is not on: he is under way when the map comes
    need(math.dist(way[0][1:], (28.45, 108.48)) > 3, f"he was there from the start: {way[0]}")
    need(math.dist(way[-1][1:], (28.45, 108.48)) < 1, f"he is not at the last point in the end: {way[-1]}")
    return f"he walks from {way[0][1]:.1f}, {way[0][2]:.1f} to {way[-1][1]:.1f}, {way[-1][2]:.1f} by second {next(p[0] for p in way if math.dist(p[1:], way[-1][1:]) < 0.5):.0f}"


@check("a class renamed with F2 and its name taken away again")
def names(c):
    g = c.game()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46, "--scripts", 617)
        w = Window(d, e.p, "script")
        said = []
        for name, typed in (("1-named", "MyGlyph"), ("2-taken-away", ""), ("3-refused", "")):
            w.click(500, 200)
            w.key("ctrl+Home", *["Right"] * 16, "F2")   # inside the first statement's class
            ask = Window(d, e.p, "Rename")
            if name == "1-named":
                d.picture("0-question")
            ask.key("ctrl+a", "BackSpace")
            if typed:
                ask.type(typed)
            ask.key("Return")
            time.sleep(1)
            d.picture(name)
            file = c.work / "config/U9Editor/trigger-names.txt"
            said.append([l for l in file.read_text().splitlines() if l.startswith("class")])
        need(len(said[0]) == 1 and said[0][0].endswith(" MyGlyph"), f"the names file has {said[0]} after naming a class MyGlyph")
        need(said[1] == said[2] == [], f"the names file has {said[1]} after the name was taken away")
    raise Look("0-question says an empty name takes your own away; 1-named shows MyGlyph, 2-taken-away the shipped name again, 3-refused says it is not yours")


@check("a chosen folder of text mods given up for the game's own, in the Play menu")
def mods_folder(c):
    g = c.game()
    mods = c.work / "mods"
    mods.mkdir()
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46, settings={"TextModsFolder": str(mods)})
        e.menu("p", "g", picture="1-play-menu")
        time.sleep(1)
        d.picture("2-reset")
        now = json.loads((c.work / "config/U9Editor/settings.json").read_text())
        need("TextModsFolder" in now and now["TextModsFolder"] is None, f"the folder of text mods is still {now.get('TextModsFolder')}")
    raise Look("1-play-menu has the entry for the game's own folder, 2-reset says in the status bar that it is used")


def open_sections(c, first, end):
    with Display(c.work) as d:
        e = Editor(d, c.game(), "--map", 46, section=SECTIONS[first])
        seen = []
        for i in range(first, end):
            name = SECTIONS[i]
            if i > first:
                e.menu("w", *["Down"] * i, "Return")
                e.settle(6, 0.5)
            seen.append(pixels(d.picture("section-" + name.replace(" ", "-").lower()), (1040, 190, 370, 680)))
            e.menu("w", *["Down"] * i, "Return")        # closed again
        need(len(set(seen)) == len(seen), "two sections look the same: a menu entry did nothing")
    raise Look("section-*.png: nothing cut off, empty or overlapping")


@check("the first half of the sections open by the Window menu and draw")
def sections(c):
    open_sections(c, 1, 7)


@check("the other sections open by the Window menu and draw")
def more_sections(c):
    open_sections(c, 7, len(SECTIONS))


@check("the dialogue, combat and script windows open and draw")
def windows(c):
    with Display(c.work) as d:
        e = Editor(d, c.game(), "--map", 46)
        for name, key in (("dialogue", "ctrl+g"), ("combat", "ctrl+b"), ("scripts", "ctrl+t")):
            before = pixels(d.picture("settling"))
            e.focus()
            e.key(key)
            e.settle()
            need(pixels(d.picture("window-" + name)) != before, f"{key} opened nothing")
    raise Look("window-*.png: nothing cut off, empty or overlapping")


@check("Game > Saved games: numbers changed, a wrong one refused, undone and done again, a fault repaired, saved with a copy kept, saved as new, moved")
def saves(c):
    """Needs a saved game: the first in the folder U9_SAVES, else in the game folder's own."""
    folders = [Path(p) for p in (os.environ.get("U9_SAVES"), c.gamedata / "savegame") if p]
    source = next((f for p in folders if p.is_dir() for f in sorted(p.glob("*.sav"))), None)
    if not source:
        raise Skipped("no saved game: set U9_SAVES to a folder with some")
    g = c.game()
    path = g / "savegame/u9game3.sav"
    # one fault only, so that the page is always as high: the source's own out, then the flag a Wizard Eye leaves
    cli("save-repair", source, c.work / "clean.sav", "--game", g)
    clean = c.work / "clean.sav"
    cli("save-set", clean if clean.is_file() else source, c.work / "one.sav", "flag:766=1", "flag:2=1", "flag:750=1", "maxhealth=120")
    shutil.copyfile(c.work / "one.sav", path)
    was = path.read_bytes()

    def told(f):
        return cli("save-info", f, "--game", g)
    need("WizardEye" in told(path), "the fault is not in the saved game to begin with")
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46)
        e.menu("g", "g")
        w = Window(d, e.p, "Saved games")

        def shot(name):
            time.sleep(0.8)
            return pixels(d.picture(name))
        time.sleep(1)
        w.click(120, 60)
        shot("1-opened")
        w.click(570, 250, times=3)                      # the largest health
        w.type("150")
        w.key("Return")
        good = shot("2-changed")
        w.click(570, 250, times=3)
        w.type("many")
        w.key("Return")
        shot("3-refused")
        w.click(1000, 700)
        w.key("ctrl+z")
        need(shot("4-undone") != good, "Ctrl+Z did nothing")
        w.key("ctrl+y")
        w.key("ctrl+s")
        shot("5-saved")
        need("150 of 150" in told(path), "the health is not in the saved file")
        copy = Path(str(path) + ".before-edit-1")
        need(copy.is_file() and copy.read_bytes() == was, "the file as it was is not beside the saved one")
        w.click(615, 149)                               # Repair, below the fault
        shot("6-repaired")
        w.click(130, 19)                                # Save as new
        shot("7-saved-as-new")
        new = g / "savegame/u9game4.sav"
        need(new.is_file() and "WizardEye" not in told(new) and "WizardEye" in told(path), "the repaired one is not in a file of its own")
        w.click(416, 207)                               # Story flags
        shot("8-flags")
        w.click(520, 207)                               # Move the Avatar
        w.click(420, 250, times=3)
        w.type("46" if "place        map 46" not in told(new) else "9")
        w.click(395, 313)
        shot("9-sent-to-another-map")
        w.key("ctrl+s")
        shot("a-saved")
        need(new.read_bytes() != Path(str(new) + ".before-edit-1").read_bytes(), "the move changed nothing")
    raise Look("1 to a: nothing cut off; 3 says why; 6 no Wizard Eye among the faults; 8 the flags have names; 9 names the map and place the Avatar goes to")


def cut_off(d, e, work, parts):
    """Waits for a recovery copy with these parts, then ends the editor by force. Returns the copy: name -> content."""
    end, found = time.time() + 40, {}
    while time.time() < end and not parts <= found.keys():
        time.sleep(0.5)
        for about in sorted((work / "config/U9Editor/recovery").glob("*/*/copy.json"))[-1:]:
            found = {p["Name"]: about.parent / f"{i:03}.gz" for i, p in enumerate(json.loads(about.read_text())["Parts"])}
    need(parts <= found.keys(), f"the recovery copy holds {sorted(found)}, not {sorted(parts)}")
    time.sleep(1)
    e.p.kill()
    e.p.wait()
    return {n: gzip.decompress(f.read_bytes()) for n, f in found.items()}


def take_offer(d, e):
    w = Window(d, e.p, "The editor was cut off")
    time.sleep(0.5)
    d.picture("2-offer")
    w.key("Return")
    w = Window(d, e.p, "Recovery copy", wait=60)
    e.settle(10, 1)
    d.picture("3-restored")
    w.key("Return")
    time.sleep(1)
    d.xdo("windowraise", e.id)
    e.focus()
    e.settle()


@check("the editor killed with unsaved work on a map, in a script's text, the dialogue and the combat window: the next start offers it back, and it can be saved")
def recovery(c):
    g = c.game()
    was = fingerprint(g)
    (c.work / "typed.txt").write_text("// typed, not applied\neach(class == 1029, link).glide_to(7, 4.5s, LEVEL)\n")
    line = "And what if I do not?"
    with Display(c.work) as d:
        d.env["U9EDITOR_RECOVERY_SECONDS"] = "3"
        thing = next(o for o in objects(g, 46, "nonfixed") if o["type"] > 600)
        look = ("--map", 46, "--select", f"{thing['x']},{thing['row']}")
        e = Editor(d, g, *look, "--scripts", 617, "--scripts-text", c.work / "typed.txt")
        d.xdo("windowraise", e.id)
        e.focus()
        e.key("Prior", "Prior")                         # twice 16 up
        e.key("ctrl+g")
        w = Window(d, e.p, "Dialogue")
        time.sleep(1)
        w.click(500, 46)                                # the search
        w.type("do not plan to destroy")
        w.key("Return")
        time.sleep(0.7)
        w.click(500, 92)                                # the one line found
        w.click(500, 685)
        w.key("ctrl+a")
        w.type(line)
        w.key("Return")
        e.focus()
        e.key("ctrl+b")
        w = Window(d, e.p, "Combat balance")
        time.sleep(1)
        w.click(115, 42)
        time.sleep(0.5)
        w.click(510, 190, times=3)
        w.type("99")
        w.key("Return")
        d.picture("1-changed")
        kept = cut_off(d, e, c.work, {"nonfixed.46", "script-text.617", "dialogue", "combat"})
        need(fingerprint(g) == was, "something was written into the game folder")

        e = Editor(d, g, *look)
        take_offer(d, e)
        d.picture("4-the-map")
        need(fingerprint(g) == was, "restoring wrote into the game folder")
        need("nonfixed.46" in {f.lower() for f in e.save()}, "the map was not unsaved again")
        saved = next(f for f in (g / "runtime").iterdir() if f.name.lower() == "nonfixed.46")      # in capitals in the game
        need(saved.read_bytes() == kept["nonfixed.46"], "the saved map is not the one of the copy")
        gone, new = changed(c, g, 46, "nonfixed")
        need(len(gone) == len(new) == 1 and new[0][4] - gone[0][4] == 32, f"changed on the map: {gone} -> {new}")
        for title, name, key in (("script", "5-script", "ctrl+Return"), ("Dialogue", "6-dialogue", "ctrl+s"), ("Combat balance", "7-combat", "ctrl+s")):
            w = Window(d, e.p, title)
            d.xdo("windowraise", w.id)
            time.sleep(1)
            d.picture(name)
            w.key(key)
            time.sleep(1)
        e.focus()
        e.save()
        need("glide_to(7, 4.5s, LEVEL)" in cli("script", g, 617), "the script does not hold what was typed")
        text = next(f for f in (g / "static").iterdir() if f.name.lower() == "text.flx").read_bytes()
        need(line.encode("utf-16-le") in text, "the line is not in text.flx")
        need((g / "u9.exe.patches.json").is_file(), "the combat change was not saved")
    raise Look("2 and 3: the offer and what was restored, nothing cut off; 4: the map is drawn; 5 to 7: the typed text, line and number")


@check("File > Recovery copies: one made by hand, the change undone, the copy restored and saved; no question after a run that ended as it should")
def recovery_list(c):
    g = c.game()
    thing = next(o for o in objects(g, 46, "nonfixed") if o["type"] > 600)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46, "--select", f"{thing['x']},{thing['row']}")
        e.key("Prior", "Prior")                         # twice 16 up
        e.menu("f", "c")
        w = Window(d, e.p, "Recovery copies")
        w.click(70, 471)                                # Make one now
        time.sleep(1.5)
        d.picture("1-made")
        e.focus()
        e.key("ctrl+z", "ctrl+z")
        w.focus()
        w.click(300, 180)
        w.click(170, 471)                               # Restore
        time.sleep(2)
        d.picture("2-restored")
        e.focus()
        e.save()
        gone, new = changed(c, g, 46, "nonfixed")
        need(len(gone) == len(new) == 1 and new[0][4] - gone[0][4] == 32, f"saved after restoring: {gone} -> {new}")
        e.menu("f", "x")
        end = time.time() + 15
        while e.p.poll() is None and time.time() < end:
            time.sleep(0.2)
        need(e.p.poll() is not None, "File > Exit did not end the editor")
        need(not list((c.work / "config/U9Editor").glob("running-*")), "the mark of a run under way stayed behind")
        e = Editor(d, g, "--map", 46)
        need(not d.windows("The editor was cut off"), "it asks after a run that ended as it should")
    raise Look("1 and 2: the list with one copy, what was done below it, nothing cut off")


@check("the editor killed with a changed conversation and an open saved game: both come back", port=True)
def recovery_texts(c):
    folders = [Path(p) for p in (os.environ.get("U9_SAVES"), c.gamedata / "savegame") if p]
    source = next((f for p in folders if p.is_dir() for f in sorted(p.glob("*.sav"))), None)
    if not source:
        raise Skipped("no saved game: set U9_SAVES to a folder with some")
    g = c.game()
    cli("save-repair", source, c.work / "clean.sav", "--game", g)
    path = g / "savegame/u9game3.sav"
    clean = c.work / "clean.sav"
    cli("save-set", clean if clean.is_file() else source, c.work / "one.sav", "maxhealth=120", "flag:766=1", "flag:2=1", "flag:750=1")
    shutil.copyfile(c.work / "one.sav", path)
    was = fingerprint(g)
    with Display(c.work) as d:
        d.env["U9EDITOR_RECOVERY_SECONDS"] = "3"
        e = Editor(d, g, "--map", 140, port=c.port)
        e.key("ctrl+shift+g")
        w = Window(d, e.p, "Conversations")
        time.sleep(1)
        w.click(100, 47)
        w.type("91")
        time.sleep(0.7)
        w.click(60, 100)
        time.sleep(1)
        w.click(400, 330)
        w.key("End", "Return")
        w.type("    set flag 900")
        time.sleep(1)
        e.focus()
        e.menu("g", "g")
        w = Window(d, e.p, "Saved games")
        time.sleep(1)
        w.click(120, 60)
        time.sleep(1)
        w.click(570, 250, times=3)
        w.type("150")
        w.key("Return")
        time.sleep(1)
        d.picture("1-changed")
        kept = cut_off(d, e, c.work, {"conversation.Altara", "saved-game"})
        now = fingerprint(g)
        need(now == was or {k: v for k, v in now.items() if "extracted" not in k} == was, "something was written into the game folder")
        e = Editor(d, g, "--map", 140, port=c.port)
        take_offer(d, e)
        w = Window(d, e.p, "Conversations")
        d.xdo("windowraise", w.id)
        time.sleep(1)
        d.picture("4-conversation")
        w = Window(d, e.p, "Saved games")
        d.xdo("windowraise", w.id)
        w.key("ctrl+s")
        time.sleep(1)
        d.picture("5-saved-game")
    need("150 of 150" in cli("save-info", path, "--game", g), "the health is not in the saved file")
    need(b"set flag 900" in kept["conversation.Altara"], "the copy has not what was typed")
    raise Look("3: what was restored; 4: the line set flag 900 is in the text; 5: the largest health is 150")


@check("sections dragged to the left and bottom edges and out into a window of their own; the arrangement is there after a restart")
def layout(c):
    g = c.game()
    file = c.work / "config/U9Editor/settings.json"

    def places():
        return {p["Name"]: p["At"] for p in json.loads(file.read_text())["Layout"]["Sections"]}

    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46)
        e.drag(1100, 701, 60, 400)                      # Characters here
        e.drag(1100, 622, 500, 850)                     # Scenes
        e.drag(1100, 544, 600, 200)                     # Terrain
        time.sleep(1)
        d.picture("1-arranged")
        e.focus()
        e.menu("f", "x")
        end = time.time() + 15
        while e.p.poll() is None and time.time() < end:
            time.sleep(0.2)
        need(e.p.poll() is not None, "File > Exit did not end the editor")
        want = {"Characters here": "Left", "Scenes": "Bottom", "Terrain": "Loose", "Find": "Right"}
        now = places()
        need({n: now[n] for n in want} == want, f"kept: {now}")
        e = Editor(d, g, "--map", 46, settings={"Layout": json.loads(file.read_text())["Layout"]})
        time.sleep(1)
        d.picture("2-started-again")
        e.menu("w", "l")
        time.sleep(1)
        d.picture("3-as-it-came")
        e.focus()
        e.menu("f", "x")
        time.sleep(2)
        need(set(places().values()) == {"Right"}, f"after Layout as it came: {places()}")
    raise Look("1 and 2 alike: Characters here at the left, Scenes at the bottom, Terrain in a window over the view; 3 all at the right")


@check("the manual opens with F1 and from the Help menu, at the section of a tab or window; searching goes from place to place")
def manual(c):
    g = c.game()
    title = "U9 Editor manual"
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 46, section="Scenes")

        def shot(name):
            time.sleep(1.5)
            return pixels(d.picture(name))

        def close():
            Window(d, e.p, title).key("Escape")
            time.sleep(1)
            need(not d.windows(title), "Esc did not close the manual")
            e.focus()
        e.click(400, 500)
        e.key("F1")
        w = Window(d, e.p, title)
        seen = [shot("1-start")]
        w.click(455, 254)                               # the link to Start options in First steps
        seen.append(shot("1b-link"))
        w.key("ctrl+f")
        w.type("undo step")
        seen.append(shot("2-search"))
        w.key("Return")
        seen.append(shot("3-search-next"))
        w.key("ctrl+f")
        w.type("combat-armour")
        seen.append(shot("4-start-options"))
        close()
        e.click(1200, 367)                              # a scene in the list
        e.key("F1")
        seen.append(shot("5-scenes-tab"))
        close()
        e.menu("h", "m", picture="6-help-menu")
        seen.append(shot("7-from-menu"))
        close()
        for name, key, other in (("scripts", "ctrl+t", "Trigger scripts"), ("dialogue", "ctrl+g", "Dialogue"), ("combat", "ctrl+b", "Combat balance")):
            e.key(key)
            tool = Window(d, e.p, other)
            e.settle()
            tool.focus()
            tool.key("F1")
            seen.append(shot("8-from-" + name))
            close()
        del seen[6]                                     # the menu's shows the start again, as the first
        need(len(set(seen)) == len(seen), "two pictures are the same: a key, the search or a section did nothing")
    raise Look("each picture at its section (1 and 7 the start, 1b Start options, 5 Scenes, 8 its window's), tables, lists, code and links readable, nothing cut off, the place found marked")


@check("a scene played with its characters and what they say, stopped, and the view as it was before")
def scene(c):
    g = c.game()
    view = (47, 65, 980, 820)                       # the 3D view, where the picture of the window has it
    before = (g / "runtime").glob("*")
    state = {f.name: f.read_bytes() for f in before if f.is_file()}
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 43, "--look", "63,80", "--distance", 40, "--pitch", 65, section="Scenes")
        e.click(1200, 367)                          # Hairam's scene: he speaks at 8, 12, 20 and 28 s
        e.settle()
        d.picture("1-before")
        Window.click(e, 1054, 515)                  # Play; the editor's own click would wait for a still picture
        time.sleep(8)
        d.picture("2-first-line")
        Window.click(e, 1242, 515)                  # the slider, to about 28 s
        time.sleep(0.8)
        a = pixels(d.picture("3-hound"), view)
        time.sleep(0.4)
        need(pixels(d.picture("4-hound-later"), view) != a, "nothing moved while the scene played")
        e.click(1054, 515)                          # Stop
        e.settle()
        need(still(pixels(d.picture("5-after"), view), pixels(c.work / "1-before.png", view)), "the view is not as it was before the scene")
        e.key("ctrl+s")
        time.sleep(3)
    need(all((g / "runtime" / n).read_bytes() == b for n, b in state.items()), "playing a scene changed the map's files")
    sound = heard(c.work)
    need(len(sound) == 2, f"the sound started {len(sound)} times, not at Play and after the slider")
    need(330 < len(sound[0]) < 345 and max(sound[0][:75]) == 0 and max(sound[0][78:95]) > 0.1, "Hairam's first line is not heard at 8 s of 34")
    need(40 < len(sound[1]) < 75 and max(sound[1][:20]) > 0.1, "after the slider the sound does not go on from there")
    raise Look("2-first-line: Hairam in a purple robe with his line below; 3 and 4: a hellhound beside him, its legs in different places")


@check("one scene of Britannia's 131 found by number, named, found by its name and by the place looked at; the card about the object")
def scene_list(c):
    g = c.game()
    names = c.work / "config/U9Editor/scene-names.json"
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "289,171", "--distance", 12, section="Scenes")
        e.click(1120, 321)                          # the filter
        e.type("#10")
        e.settle(6)
        e.click(1200, 347)                          # the only one left; the zone that starts it is selected
        d.picture("1-found")
        e.click(1200, 476)                          # its name
        e.type("Sir Eris wakes")
        Window.key(e, "Return")
        time.sleep(1)
        need(names.is_file(), "the name was not kept")
        kept = json.loads(names.read_text())
        need([(k["Map"], k["Type"], k["Link"], k["Name"]) for k in kept] == [(9, 1111, 3, "Sir Eris wakes")], f"kept: {kept}")
        e.click(1120, 336)
        Window.key(e, "ctrl+a")
        e.type("eris wakes")
        e.settle(6)
        d.picture("2-by-name")
        Window.key(e, "ctrl+a", "BackSpace")
        e.click(1228, 336)                          # Within 20 points
        d.picture("3-near")
    raise Look("1: only #10, and the card says it is a trigger zone that starts it; 2: only the scene with its new name; 3: a few scenes with how far they are, the nearest first")


@check("a scene's effects: a fire with its light, sparks around a sigil")
def effects(c):
    g = c.game()
    view = (47, 65, 980, 820)

    def fire(path):                                 # how many of the view's pixels are bright orange or yellow
        p = pixels(path, view)
        return sum(1 for i in range(0, len(p) - 2, 3) if p[i] > 200 and p[i + 1] > 110 and p[i + 2] < 120)
    for number, total, moments in ((60, 10, (3, 8)), (56, 41, (14,))):
        with Display(c.work) as d:
            e = Editor(d, g, "--map", number, section="Scenes")
            e.settle()
            d.picture(f"{number}-before")
            e.click(1200, 347)                      # the first scene
            for s in moments:
                Window.click(e, 1094 + 180 * s / total, 515)        # the slider
                time.sleep(2)
                d.picture(f"{number}-at-{s}")
    before, burning = fire(c.work / "60-at-3.png"), fire(c.work / "60-at-8.png")
    need(before < 300 and burning > 3000, f"no fire on map 60 at 8 s: {before} fiery pixels before it, {burning} then")
    raise Look("60-at-8: a big fire over the water, the ground near it lit; 56-at-14: blue and yellow stars around a hexagonal sigil")


def activated(c, number, row, total, moments):
    """The view at two moments of a scene's shot whose camera stands still, so that only what moves in it differs."""
    view = (47, 65, 980, 820)
    with Display(c.work) as d:
        e = Editor(d, c.game(), "--map", number, section="Scenes")
        e.settle()
        e.click(1200, 347)                      # the first scene, then down to the one wanted
        for _ in range(row):
            Window.key(e, "Down")
        time.sleep(2)
        for s in moments:
            Window.click(e, 1094 + 180 * s / total, 515)        # the slider
            time.sleep(2)
            d.picture(f"at-{s}")
    before, after = (pixels(c.work / f"at-{s}.png", view) for s in moments)
    differ = sum(1 for i in range(0, len(before) - 2, 3) if abs(before[i] - after[i]) > 24)
    need(differ > 2000, f"only {differ} pixels of the view differ between {moments[0]} and {moments[1]} s")


@check("a scene activates a gate: it opens")
def gate(c):
    activated(c, 50, 1, 5.5, (1.7, 5))
    raise Look("a sliding portcullis shut, then up")


@check("a scene activates double doors: they open")
def doors(c):
    activated(c, 126, 0, 8, (3, 4.5))
    raise Look("double doors half open or less, then open")


@check("a scene activates a lift: it comes down on its chains")
def lift(c):
    activated(c, 24, 1, 10, (1, 8))
    raise Look("chains without the lift, then the lift between them")


def cast(c, number, scene, moments):
    """The view of a scene at exact moments, each from a start of the editor there; two moments, which must differ."""
    view = (47, 65, 980, 820)
    game = c.game()
    for s in moments:
        with Display(c.work) as d:
            Editor(d, game, "--map", number, "--scene", scene, "--scene-time", s).settle()
            time.sleep(2)
            d.picture(f"at-{s}")
    before, after = (pixels(c.work / f"at-{s}.png", view) for s in moments)
    differ = sum(1 for i in range(0, len(before) - 2, 3) if abs(before[i] - after[i]) > 24)
    need(differ > 2000, f"only {differ} pixels of the view differ between {moments[0]} and {moments[1]} s")


@check("a character casts a fireball in a scene: it flies from his hand")
def fireball(c):
    cast(c, 46, 3, (39.51, 40.2))
    raise Look("the hall with the Guardian on his dais, then a ball of fire coming from him, its light on the floor")


@check("a character is healed by a spell in a scene: his hands and body glow")
def healing(c):
    cast(c, 9, 12, (7.3, 8.6))
    raise Look("Meranthon at his bed, then a glow around his chest, glitter around him, his colours brighter")


@check("a ship sails in a scene: Raven's, off the quay")
def ship(c):
    cast(c, 9, 56, (0.1, 5.5))
    raise Look("Raven's ship at the quay, then further off and turned, leaning a little on the waves")


@check("what characters do in a scene: a gesture and a walk added, one taken out again, saved and undone")
def actions(c):
    g = c.game()
    files = [g / "static/TRIGGERS.FLX", g / "runtime/nonfixed.43"]
    shipped = [f.read_bytes() for f in files]

    def said():
        """What the saved files make Hairam do beside talking, in his scene."""
        text = cli("scenes", g, 43).split("type 1094 link 5 (")[1].split("\ntype ")[0]
        return re.findall(r"([\d.]+) s  Hairam (makes a gesture: [a-z ]+|walks to marker \d+)", text)

    with Display(c.work) as d:
        e = Editor(d, g, "--map", 43, "--look", "63,80", "--distance", 40, "--pitch", 65, section="Scenes")
        e.click(1200, 367)                          # Hairam's scene
        e.click(1171, 599)                          # Characters
        need(said() == [], "the scene already has a gesture")

        def at_second(t):
            e.click(1125, 673, times=3)
            e.type(t)

        at_second("3")
        e.click(1052, 729)                          # Add: a gesture, the first of the list
        e.settle()
        d.picture("1-gesture")
        e.save()
        now = said()
        need(len(now) == 1 and now[0][0] == "3.0" and now[0][1].startswith("makes"), f"after adding a gesture at 3 s: {now}")
        e.click(500, 415)                           # the island's ground, where he is to walk
        e.click(1086, 701)                          # Gesture ...
        e.key("Down", "Return")                     # ... Walk to
        at_second("14")
        d.picture("2-before-walk")
        e.click(1052, 729)
        e.settle()
        d.picture("3-walk")
        e.save()
        now = said()
        need([t for t, _ in now] == ["3.0", "14.0"] and now[1][1].startswith("walks"), f"after adding a walk at 14 s: {now}")
        e.click(1151, 729)                          # Remove, the walk is the one selected
        e.settle()
        e.save()
        need([t for t, _ in said()] == ["3.0"], f"after taking the walk out: {said()}")
        for _ in range(3):
            e.key("ctrl+z")
        e.settle()
        e.save()
        d.picture("4-undone")
        need(said() == [], f"after undoing all: {said()}")
        need(objects(c.gamedata, 43, "nonfixed") == objects(g, 43, "nonfixed"), "undoing left objects behind")
    raise Look("1-gesture and 3-walk: the list has the new entry, selected, and the line below says so")


@check("a walk added to a scene: in the game the character goes there at that second, and stays", port=True)
def acting(c):
    def hairam(game, work):
        """Where he stands each second from the start of his scene on."""
        o = [o for o in objects(game, 43) if (o["type"], o["link"]) == (1094, 5)][0]
        calls = at(2, 43, 63.9, 63.2, 1330) + look_for(8, o["x"], o["row"], o["z"], 20, 1094, 0x10000640) + ["8 54F850 ecx=*AE7C6C *10000640 0 0"]
        ev, log = play(c.port, game, work, calls, frames=870)
        need(shown(log)[0], "the scene's start is not in the game")
        him = [e[2][1:] for e in ev if e[1] == "ai" and e[3:] == ["Hairam"]]
        need(him, "Hairam is not in the game")
        seen = [(int(e[0]) / 30 - 8, (int(e[3]) / UNITS, int(e[4]) / UNITS)) for e in ev if e[1] == "at" and e[2] == him[0]]
        return [([seen[0][1]] + [place for t, place in seen if t <= second])[-1] for second in range(21)]      # he wakes when it starts

    g = c.game()
    still = hairam(g, c.work / "shipped")
    need(all(abs(x - still[0][0]) < 0.1 for x, _ in still), "he walks in the scene as shipped")
    cli("scene-do", g, 43, 1, 3, 96, "walk", 66, 80.1)
    way = hairam(g, c.work / "walk")
    need(abs(way[2][0] - still[2][0]) < 0.1 and way[5][0] > still[2][0] + 0.2, f"he does not set off at 3 s: {way}")
    need(all(abs(way[t][0] - 66) < 0.6 and abs(way[t][1] - 80.1) < 0.3 for t in (16, 18, 20)), f"he is not at 66, 80.1 in the end: {way}")
    return f"Hairam sets off at 3 s and stays at {way[20][0]:.1f}, {way[20][1]:.1f}"


@check("the mod manager's window: a mod ticked, applied, and the original game put back")
def manager(c):
    g = c.game()
    original = {n: (g / n).read_bytes() for n in ("static/TRIGGERS.FLX", "runtime/nonfixed.9")}
    text = c.work / "script.txt"
    text.write_text("global[500] = 1\n")
    cli("script-compile", g, 617, text)
    edited = (g / "static/TRIGGERS.FLX").read_bytes()
    env = dict(os.environ, U9MM_HOME=str(c.work / "manager"))
    run("dotnet", MODCLI, "make", g, c.work / "a.u9mod", "--id", "check", "--name", "Check", env=env)
    (g / "static/TRIGGERS.FLX").write_bytes(original["static/TRIGGERS.FLX"])
    (g / "static/TRIGGERS.FLX.orig").unlink()
    run("dotnet", MODCLI, "import", c.work / "a.u9mod", env=env)
    with Display(c.work) as d:
        w = Window(d, d.start(MANAGER, "--game", g, "--home", c.work / "manager"), "U9 Mod Manager")
        time.sleep(2)
        w.click(550, 709)                               # the first click after the start does nothing
        d.picture("1-library")
        w.click(*TICK)
        time.sleep(2)
        d.picture("2-ticked")

        def press(x, y, want, what):
            w.click(x, y)
            end = time.time() + 20
            while time.time() < end and (g / "static/TRIGGERS.FLX").read_bytes() != want:
                time.sleep(0.3)
            time.sleep(1)
            d.picture(what)
            need((g / "static/TRIGGERS.FLX").read_bytes() == want, f"after \"{what}\" the file is not what it should be")
        press(*APPLY, edited, "3-applied")
        press(*ORIGINAL, original["static/TRIGGERS.FLX"], "4-original")
    need((g / "runtime/nonfixed.9").read_bytes() == original["runtime/nonfixed.9"], "a file no mod names was changed")
    raise Look("1 to 4: the list, the plan and the state above the tabs say what happened")


TICK, APPLY, ORIGINAL = (41, 170), (471, 284), (575, 284)


@check("a text mod exported through the window; Play from here (F5) starts the port with it; its number is in the game", port=True)
def play_here(c):
    g = c.game()
    cli("combat-set", g, "weapon:1042.max=77")
    mods = c.work / "mods"
    mods.mkdir()
    stand_in = c.work / "u9linux"                       # the port, without a window and as fast as it can
    (c.work / "keys.txt").write_text("330 end\n")
    stand_in.write_text(f"#!/bin/sh\nexport U9_SIM='{c.work}/keys.txt' U9_SIM_EVENTS='{c.work}/events.txt'\nexec '{c.port}' \"$@\"\n")
    stand_in.chmod(0o755)
    with Display(c.work) as d:
        e = Editor(d, g, "--map", 9, "--look", "467,507", "--distance", 14, port=stand_in, settings={"TextModsFolder": str(mods)})
        e.menu("f", "t")
        e.choose("folder|mod", mods / "mine", folder=True)
        d.picture("1-exported")
        need((mods / "mine/tables").is_dir(), "File > Export changes as text mod wrote nothing")
        e.move(*CENTRE)
        e.key("F5")
        end = time.time() + 40
        while time.time() < end and "end" not in state(c.work):
            time.sleep(0.5)
        d.picture("2-played")
        logs = list((c.work / "cache").rglob("mods/log.txt"))
        report = logs[0].read_text(errors="replace") if logs else ""
    ev = [l.split() for l in (c.work / "events.txt").read_text().splitlines()] if (c.work / "events.txt").exists() else []
    jumps = [e for e in ev if e[1] == "jump"]
    need(jumps, "the game did not start, or did not move the Avatar")
    x, row = int(jumps[-1][2]) / UNITS, int(jumps[-1][3]) / UNITS
    need(abs(x - 467) < 1.5 and abs(row - 507) < 1.5, f"the Avatar was put at {x:.1f},{row:.1f}, not 467,507")
    need("1 mods, no problems" in report, f"the port says about the mod: {report.strip()[-300:] or 'nothing'}")
    # the number itself, in the memory of the running game: the broadsword's most damage, 45 as shipped
    (g / "mods").symlink_to(mods)
    tool = c.port.parent / "u9mods"
    if tool.exists():
        said = run(tool, "check", cwd=g)
        need("no problems" in said or not re.search("error|unknown|wrong", said, re.I), f"u9mods check: {said.strip()[-300:]}")
    worked = []
    for name, program in (("original", "u9.exe"), ("rebuilt", rebuilt(c.port))):
        if program:
            _, log = play(c.port, g, c.work / name, ["2 show *79F274"], frames=90, program=program)
            need(shown(log) == [77], f"in the {name} program the damage is {shown(log)}, not 77")
            worked.append(name)
    return f"Avatar at {x:.1f},{row:.1f}; damage 77 read back in the {' and the '.join(worked)} program"


def state(work):
    f = Path(work) / "events.txt"
    if not f.exists():
        return ""
    last = f.read_text(errors="replace").splitlines()[-1:]
    return "end" if last and int(last[0].split()[0]) > 300 else ""


# ---- what the game makes of it

def look_for(t, x, row, z, radius, type_, slot):
    """Script lines: the first object of a type near a point, its address kept at slot (0 when there is none)."""
    return [f"{t} poke 10000600 {round(x * UNITS)}", f"{t} poke 10000604 {round(row * UNITS)}", f"{t} poke 10000608 {z}",
            f"{t} 4C2090 ecx=0x10000500 0x10000600 {radius} {type_} 7", f"{t} poke {slot:x} $", f"{t} show $"]


def paste(c, g, box, to):
    """Copies the nonfixed objects of a box on map 9 and pastes them; returns the new objects."""
    before = objects(g, 9, "nonfixed")
    cli("prefab-copy", g, 9, *box, c.work / "a.u9prefab", "--no-ground", "--margin", 0)
    cli("prefab-paste", g, 9, *to, c.work / "a.u9prefab", "--ground", "none")
    known = {key_of(o) for o in before}
    return [o for o in objects(g, 9, "nonfixed") if key_of(o) not in known]


def original(c, number, at_x, at_row, near):
    compiler = shutil.which("i686-w64-mingw32-gcc")
    server = shutil.which("wineserver") or next((p for p in ("/usr/lib/x86_64-linux-gnu/wine/wineserver", "/usr/lib/wine/wineserver") if os.path.exists(p)), None)
    if not (compiler and server and shutil.which("wine")):
        raise Skipped("needs Wine and MinGW (i686-w64-mingw32-gcc)")
    g = c.game()
    before = (g / "u9.exe").read_bytes()
    where = c.work / "u9where.exe"
    run(compiler, "-O1", "-o", where, Path(__file__).with_name("u9where.c"))
    with tempfile.TemporaryDirectory(prefix="u9") as short, Display(c.work, height=1000) as d:
        (c.work / "asound.conf").write_text("pcm.!default { type null }\nctl.!default { type null }\n")
        # a Wine prefix of its own, without a word to the user's sound server
        d.env.update(U9_WINEPREFIX=str(c.work / "prefix"), WINEPREFIX=str(c.work / "prefix"), WINEDEBUG="err+all,fixme-all", XDG_RUNTIME_DIR=str(c.work / "cache"), PULSE_SERVER="none", ALSA_CONFIG_PATH=str(c.work / "asound.conf"),
                     XDG_CACHE_HOME=short)                         # the game crashes in a folder with a long path
        try:
            run("wine", "wineboot", "-i", env=dict(d.env, WINEDLLOVERRIDES="mscoree,mshtml=", WINEDEBUG="-all"), timeout=100)
            e = Editor(d, g, "--map", number, "--look", f"{at_x},{at_row}", "--distance", 14, settings={"PlayWith": 3, "PlayInvulnerable": True, "PlayFlying": True})
            e.move(*CENTRE)
            e.key("F5")
            time.sleep(4)
            with open(c.work / "where.txt", "w") as out:
                p = subprocess.Popen(["wine", str(where), "60"], env=d.env, stdout=out, stderr=subprocess.DEVNULL, stdin=subprocess.DEVNULL)
                end = time.time() + 60
                lines = []
                while time.time() < end and not (lines and lines[-1][1:2] == ["4"] and lines[-1][-1] == "1"):
                    time.sleep(1)
                    lines = [l.split() for l in (c.work / "where.txt").read_text().splitlines()]
                time.sleep(4)
                d.picture("1-in-the-game")
                time.sleep(8)                           # on a busy computer the game can still be fading in
                d.picture("2-in-the-game-later")
                lines = [l.split() for l in (c.work / "where.txt").read_text().splitlines()]
                stop(p)
        finally:
            run(server, "-k", env=d.env, check=False)
            run(server, "-w", env=d.env, check=False)
            shutil.rmtree(c.work / "prefix", ignore_errors=True)        # over a gigabyte
    need(lines and len(lines[-1]) == 8 and lines[-1][1] == "4", f"the start did not get to its end: {lines[-1] if lines else 'no game'} (see where.txt)")
    state, there, x, row, z, safe, flying = map(int, lines[-1][1:])
    need(there == number and abs(x / UNITS - at_x) < near and abs(row / UNITS - at_row) < near, f"the Avatar is on map {there} at {x / UNITS:.1f},{row / UNITS:.1f}, not on {number} at {at_x},{at_row}")
    need((safe, flying) == (1, 1), f"invulnerable {safe}, flying {flying}")
    need((g / "u9.exe").read_bytes() == before, "the game folder's u9.exe was changed")
    raise Look(f"the Avatar at {x / UNITS:.1f},{row / UNITS:.1f}, z {z}; 1 and 2 show that spot")


@check("Play from here (F5) starts the original u9.exe under Wine at the point, flying and invulnerable; the game's own u9.exe stays as it was")
def play_original(c):
    original(c, 9, 467, 507, 1.5)


@check("the same in a dungeon")
def play_dungeon(c):
    original(c, 46, 58, 6, 4)                           # what is under the mouse may be a wall nearer the camera


@check("a bag copied with its contents: an item taken out of the copy", port=True)
def bag(c):
    g = c.game()
    b = [o for o in paste(c, g, (304, 169, 305, 170), (467, 505)) if o["type"] == 2342][0]
    need(any("Coins" in l for l in b["lines"]), "the copy has no coins in it")
    X, Y = round(b["x"] * UNITS), round(b["row"] * UNITS)
    calls = at(2, 9, b["x"] + 2, b["row"] + 2, b["z"] + 60) + look_for(6, b["x"], b["row"], b["z"], 60, 2342, 0x10000640)
    calls += ["6 4BFAB0 ecx=*10000640 1281", "6 poke 10000644 $", "6 show $",
              f"6 4C0680 ecx=*10000644 1 {X + 40} {Y} {b['z'] + 40} 1", "7 4BFAB0 ecx=*10000640 1281", "7 show $"]
    calls += look_for(7, b["x"], b["row"], b["z"], 200, 1281, 0x10000648)
    ev, log = play(c.port, g, c.work / "play", calls, frames=330)
    found, inside, after, outside = shown(log)[:4]
    need(found, "the copied bag is not in the game")
    need(inside, "the coins are not in the copied bag in the game")
    need(not after, "the coins are still in the bag after taking them out")
    need(outside == inside, "the coins are not lying beside the bag")
    return "the coins were in the copied bag, came out of it and lie beside it"


@check("a monster generator copied to another place: creates its monster there", port=True)
def generator(c):
    g = c.game()
    n = [o for o in paste(c, g, (365, 547, 366, 548), (525, 472)) if o["type"] == 3803][0]
    calls = at(2, 9, n["x"] + 3, n["row"] + 3, n["z"] + 100)

    def skeletons(game, work):
        ev, log = play(c.port, game, work, calls, frames=300)
        names = {e[2][1:]: " ".join(e[3:]) for e in ev if e[1] == "ai" and e[2][0] == "+"}
        return [e for e in ev if e[1] == "at" and e[0] == "90" and names.get(e[2]) == "Skeleton"
                and abs(int(e[3]) / UNITS - n["x"]) < 3 and abs(int(e[4]) / UNITS - n["row"]) < 3]
    need(not skeletons(c.game("game0"), c.work / "without"), "there is a skeleton there even without the copy: the check says nothing")
    need(skeletons(g, c.work / "with"), "no skeleton at the copied generator")
    return "a skeleton appears at the copy, none there without it"


@check("a changed map saved in the game and loaded again", port=True)
def savegame(c):
    g = c.game()
    n = paste(c, g, (304, 169, 305, 170), (467, 505))
    b = [o for o in n if o["type"] == 2342][0]
    spot = at(2, 9, b["x"] + 2, b["row"] + 2, b["z"] + 60)
    play(c.port, g, c.work / "save", spot + ['8 51D250 ecx=*AD126C 4 "check" "x"'], frames=360)
    f = g / "savegame/u9game4.sav"
    need(f.exists() and f.stat().st_size > 10000, "no saved game was written")
    ev, log = play(c.port, g, c.work / "load", ["3 51DD30 ecx=*AD126C 4"] + look_for(7, b["x"], b["row"], b["z"], 60, 2342, 0x10000640), frames=330)
    need(shown(log)[-1], "the copied bag is not there after loading")
    me = [e for e in ev if e[1] == "at" and e[2] == "0"][-1]
    x, row = int(me[3]) / UNITS, int(me[4]) / UNITS
    need(abs(x - b["x"]) < 5 and abs(row - b["row"]) < 5, f"after loading the Avatar is at {x:.1f},{row:.1f}")
    return f"saved ({f.stat().st_size // 1024} KB), loaded: the Avatar and the copied bag are where they were"


def do(options, steps, work, gamedata):
    game = game_copy(gamedata, work / "game")
    with Display(work) as d:
        e = Editor(d, game, *options)
        for s in steps:
            what, _, arg = s.partition(":")
            n = [int(v) for v in arg.split(",")] if what in ("click", "rclick", "dclick", "drag", "move") else None
            if what == "click": e.click(*n)
            elif what == "rclick": e.click(*n, button=3)
            elif what == "dclick": e.click(*n, times=2)
            elif what == "drag": e.drag(*n)
            elif what == "move": e.move(*n)
            elif what == "key": e.key(arg)
            elif what == "type": e.type(arg)
            elif what == "wait": time.sleep(float(arg))
            elif what == "save": print("saved:", " ".join(sorted(e.save())))
            elif what == "shot": print(d.picture(arg))
            else: raise SystemExit(f"unknown step {s}")
        print("game folder:", game)


class Context:
    def __init__(self, name, gamedata, port, out):
        self.name, self.gamedata, self.port = name, Path(gamedata), port
        self.work = Path(out) / name
        self.work.mkdir(parents=True)

    def game(self, name="game", models=False):
        return game_copy(self.gamedata, self.work / name, models)


def one(name, gamedata, port, out):
    start = time.time()
    f, _, needs_port = CHECKS[name]
    try:
        if needs_port and not port:
            raise Skipped("needs the Linux port: --port PATH/u9linux or U9_LINUX_PORT")
        c = Context(name, gamedata, port, out)
        said = f(c)
        result = ("PASS", said or "")
    except Look as e:
        result = ("LOOK", str(e))
    except Skipped as e:
        result = ("SKIP", str(e))
    except Failed as e:
        result = ("FAIL", str(e))
    except Exception:
        result = ("FAIL", "the check itself broke: " + traceback.format_exc(limit=-2).strip().replace("\n", " | "))
    finally:
        made = Path(out) / name                              # links and copies made here
        for g in [*made.glob("game*"), made / "cache"]:
            if g.is_dir() and not g.is_symlink() and result[0] in ("PASS", "LOOK"):
                shutil.rmtree(g)
    return (name, *result, time.time() - start)


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("command", choices=["list", "run", "do"])
    a.add_argument("names", nargs="*")
    a.add_argument("--gamedata", default=str(REPO / "gamedata"))
    a.add_argument("--port")
    a.add_argument("--jobs", type=int, default=3)
    a.add_argument("--out")
    argv, steps, options = sys.argv[1:], [], []
    if argv[:1] == ["do"]:
        i = argv.index("--") if "--" in argv else len(argv)
        given, steps, argv = argv[1:i], argv[i + 1:], ["do"]
        while given:                                    # what is not ours goes to the editor as it is
            (argv if given[0] in ("--gamedata", "--port", "--out") else options).append(given[0])
            if given[0] in ("--gamedata", "--port", "--out"):
                argv.append(given[1])
                given = given[1:]
            given = given[1:]
    o = a.parse_args(argv)
    if o.command == "list":
        for n, (_, text, port) in CHECKS.items():
            print(f"{n:12} {text}{' (Linux port)' if port else ''}")
        return 0
    out = Path(o.out or tempfile.mkdtemp(prefix="u9checks-")).resolve()
    out.mkdir(parents=True, exist_ok=True)
    for tool in ("Xvfb", "xdotool", "ffmpeg", "dotnet"):
        if not shutil.which(tool):
            raise SystemExit(f"{tool} is not installed")
    if not EDITOR.exists():
        raise SystemExit("build first: dotnet build U9Editor.sln -v q")
    if o.command == "do":
        work = Path(tempfile.mkdtemp(prefix="do-", dir=out))
        do(options, steps, work, o.gamedata)
        return 0
    unknown = [n for n in o.names if n not in CHECKS]
    if unknown:
        a.error("no such check: " + " ".join(unknown))
    names = o.names or list(CHECKS)
    port = find_port(o.port)
    before = fingerprint(o.gamedata)
    results = []
    with ProcessPoolExecutor(o.jobs) as pool:
        for f in [pool.submit(one, n, o.gamedata, port, out) for n in names]:
            r = f.result()
            results.append(r)
            print(f"{r[1]} {r[0]:12} {r[3]:5.1f} s  {r[2]}", flush=True)
    changed = [k for k, v in fingerprint(o.gamedata).items() if before.get(k) != v] + [k for k in before if not os.path.lexists(k)]
    if changed:
        print("FAIL gamedata: changed during the checks: " + ", ".join(changed[:5]))
    print(f"pictures and logs: {out}")
    return 1 if changed or any(r[1] == "FAIL" for r in results) else 0


if __name__ == "__main__":
    sys.exit(main())
