---
name: check-u9editor
description: Check that the U9 Editor's window works and that the game accepts what it saved, on Linux, on hidden displays. Use after changes to the editor's UI, 3D view, script window, mod manager, saving, text mods or Play from here, before a release, or when asked to test the editor or run the open checks.
---

# Check the U9 Editor

`checks.py` clicks, drags and types in the real editor and mod manager, saves, and compares the saved files with the
command line tool. The game checks then start the game on those files through the Linux port and read back what is there.
Every check has a hidden display, a game folder copy and settings of its own: the user's screen, mouse, settings and
`gamedata/` are not touched (a run ends with FAIL if `gamedata/` changed).

```bash
dotnet build U9Editor.sln -v q -nologo
s=.claude/skills/check-u9editor/checks.py
python3 $s list
python3 $s run --jobs 3 --out DIR                # all, about 3 minutes
python3 $s run slope scripts --jobs 2 --out DIR  # some
```

Needs Xvfb, xdotool, ffmpeg, the .NET SDK and `gamedata/`. The game checks also need the port's loader `u9linux`: from
`--port`, `U9_LINUX_PORT` or the editor's setting; without it they are SKIP. The port is private: never write its path
into this repo.

## Results

| Word | Meaning |
|---|---|
| PASS | The saved files, or the game's memory, hold what they should. |
| LOOK | It went through; open the pictures the line names and judge them. Do not report it as passed before. |
| FAIL | Look at `DIR/NAME/when-it-failed.png` and the logs beside it. |
| SKIP | Something it needs is missing. |

A FAIL is not yet a fault of the editor: click positions are pixels in a 1400x900 window, so a moved button fails too.
See in the picture which it is; correct the position in `checks.py`, or fix the editor and run the check again.

`Editor(..., section="Scenes")` starts with only Selected object and that section, so its fields stay at known places;
`e.menu("g", "c")` picks from a menu by its letters (Game > Characters and schedules). Use these rather than clicks where you can.

| Check | What it does |
|---|---|
| `resized`, `slope` | An object at 400% size, and one on sloping ground, dragged in the 3D view, saved, taken back |
| `links_game` | A map link given another target, undone, done again, saved, then taken in the game |
| `model` | A model replaced through the menu and file dialog |
| `model_walk` | A model from another program brought in and walked against in the game: its two pillars block, the gap lets the Avatar through; needs `--port` |
| `viewer` | The object viewer: a type found, turned, and one placed from there |
| `nearby` | The section Find's Nearby list: the nearest marker clicked and deleted |
| `adventure` | From nothing to a player: new map, start and character made into a mod, installed on a clean copy, taken out again; with `--port` also played |
| `adventure_windows` | The windows for the same: Map > New map, Game > Characters and schedules, Game > Where a new game starts |
| `sample` | Lantern Isle built, made into a mod, installed on a clean copy and played to its end; the flags are read after each part |
| `example` | Examples > Open Lantern Isle: the island made in a copy of the game (over 1 GB in DIR for the time of the check), opened, with the port also started; back to the game, opened again |
| `fight` | Examples > Creature fights: one against three, watched in the game; needs `--port` |
| `tournament` | The same with a knockout: the window starts the next fight by itself, Stop ends it; needs `--port` |
| `export` | File > Export changes as mod with the conversations of a text mod picked; the package looked into |
| `zone` | A zone made in the script window, given a size and a link number in the section Properties, saved |
| `conversations` | Game > Conversations: changed, tried, saved in a new mod, and run in the game; needs `--port`. `talk_compare.py` compares the reader with the port's on thousands of files with one mistake each |
| `not_started` | Play with a start script that has its own game folder, a program that ends at once, and a folder without U9GL: a window says why each time |
| `play_start` | Play > Play from the start with a moved start; needs `--port` |
| `schedules` | The NPC schedules window: entries added, undone, redone, saved; with `--port`, the character walks the way in the game |
| `measure` | The Measure tool: two places clicked, both jumps and the run, Backspace, another tool, Esc |
| `join_ends` | Building kit, open ends: arrows, the panel of pieces that fit, a ring closed by one click, undone and closed again |
| `paint_room` | Building kit, Room: squares painted and taken away, a doorway, a corridor, a room started behind it, undo |
| `room_below` | Building kit: a hole picked for a room's floor, and the room below made at the height where the shafts touch |
| `bring_room` | Building kit: a room brought to the corridor that misses it; its wall opens, and closes when the corridor is deleted |
| `low_window` | the sections Find and Scenes keep their lists in a window 900 high |
| `hide_lock` | H, Shift+H, Ctrl+H, L and Shift+L: a roof hidden, clicked through, shown, locked, unlocked |
| `what_changed` | Map > What I changed (F9) and `u9 changes` |
| `small_helpers` | things turned out of walls, favourites and recent types, repeat, cut, paste in the same place |
| `fit_faces` | Fit by faces (T): three walls made flush and in line, two at once |
| `animation_edit` | The object viewer's tab Change: speed, undo, an event, saved, put back, out to a .glb and in from one |
| `own_piece` | A piece from Blender (two small huts in `pieces/`): added, placed, saved, read again in red, refused to go while it stands, taken out without a trace |
| `own_piece_game` | The same in the game: in by its door, stopped by its wall, also after saving and loading; needs `--port` |
| `houses` | Map > Houses of the game: a hut placed with its furniture, its roof deleted and put back from the walls |
| `all_links` | Map > All map links: the picture, a map picked, going to a way, an unsaved change counted |
| `set_ups` | Map > Ready-made set-ups: lever and locked door, text on pick-up, there and back, only indoors; then all four used in the game (needs the port) |
| `keys` | Map > Keys and locks: a door locked and its key made by mouse; in the game without a key, with a wrong one and with its own (needs the port) |
| `fade_lines` | Conversations, Try it: lines that cannot come up greyed by the flags set (needs the port) |
| `quests` | Game > Quests and story flags: a quest with its flags and a thing, lists by people, things, items, a new flag, the way to a line of a conversation (needs the port) |
| `shops` | Game > Shops: a price changed, a thing added and one taken out, a new list undone, the file compared |
| `machines` | the other six set-ups: lift, sliding things, coming and going, shooter, trap, fountain; made by mouse, then ridden, used and suffered in the game (needs the port) |
| `scatter` | the section Scatter: trees strewn by a drag, undone, taken away |
| `join_parts` | Building kit: a copied section, the selected group and a saved prefab at an open end |
| `script_lines` | the lines between objects that name each other in scripts (K): under the mouse, selected, after an edit |
| `after_script` | View > Jump to after its script (J) on Lantern Isle's lever and boulder; Ctrl+H on and off |
| `height_cut` | View > Cut away what is above: roofs away for the view and clicks, Alt+wheel, C |
| `replace_type` | Edit > Replace its type: one type on all the maps that have it, one undo step a map |
| `problems` | Map > Check for problems (F8), `u9 check`, and what Export changes as mod says first |
| `one_sided` | View > As the game draws it: a room is whole from inside, and walls turned the wrong way are gone |
| `ground` | View > What the Avatar slides on, and Ground colours > Colour by footstep sound, each alone, both, and off again |
| `highways` | The section Highways: a point dragged, a highway made with its way back, a point put in and one taken out |
| `scripts` | Completion and a new line in the script window, applied, undone, done again, saved |
| `names` | A class named with F2 in the script window, and its name taken away again |
| `mods_folder` | The Play menu goes back from a chosen folder of text mods to the game's own |
| `recovery`, `recovery_texts`, `recovery_list` | The editor killed with unsaved work: the offer at the next start, what comes back, saved and compared (`recovery_texts`: a conversation and a saved game, needs `--port` and a save); File > Recovery copies |
| `sections`, `more_sections`, `windows` | Every section, opened and closed by the Window menu's keys, and every window opens and draws |
| `layout` | Sections dragged to the left and bottom edges and into a window of their own, there again after a restart, then Layout as it came |
| `manual` | The manual opened with F1 and the Help menu, at the chapter of the section Scenes and of each window, and searched |
| `scene` | Hairam's scene played: he speaks (seen and in the sound given to the player), a hellhound runs; after Stop the view and the files are as before |
| `scene_list` | The section Scenes: a scene found by number, named, found by its name and near the view; the card about the selected object |
| `effects` | A fire with its light on map 60 and the sparks around a sigil on map 56, at set moments of their scenes |
| `gate`, `doors`, `lift` | A sliding portcullis, double doors and a lift that scenes on maps 50, 126 and 24 activate |
| `fireball`, `healing` | The two spells cast in scenes: the Guardian's on map 46, Light Heal on map 9 |
| `ship` | Raven's ship sails off the quay in a scene of map 9 |
| `actions` | A gesture and a walk added to Hairam's scene in the Characters list, the walk taken out, saved each time, all undone |
| `acting` | A walk added to his scene with `u9 scene-do`; in the game he sets off at that second and stays at the place |
| `manager` | The mod manager applies a mod and puts the original game back |
| `play_original`, `play_dungeon` | F5 with the original u9.exe under Wine (a prefix of its own): where the Avatar is, read from the game's memory. Needs MinGW |
| `play_here` | A text mod exported, the port started with it by F5, its number read in the original and the rebuilt program |
| `bag`, `generator` | A copied bag gives an item; a copied monster generator creates its monster, and nothing is there without it |
| `animations` | the object viewer's animations: one picked, played, paused, moved by the slider |
| `saves` | Game > Saved games: numbers changed, a fault repaired, the flags with their names, saved with a copy kept, saved as new, the Avatar sent to another map; needs a saved game, from `U9_SAVES` or the game folder |
| `savegame` | A changed map saved and loaded by the game's own functions |

## Trying something by hand

`do` starts the editor hidden and does steps; coordinates are those of the picture minus 10:

```bash
python3 $s do --out DIR --map 46 --look 58,6 --distance 14 -- click:22,12 shot:menu key:Escape shot:after
```

It leaves its game copy in DIR for you to look at. Remove it afterwards: the copies fill `/tmp`.

## A new check

Add a function with `@check("what it shows")` to `checks.py` (`port=True` if it needs the game). Return a sentence for
PASS, raise `Look("which picture, what must be on it")` where only eyes can tell, use `need(condition, message)` for the
rest. Compare files or memory rather than pictures where possible, and add a control run without the change if the
result could come about by itself, as `generator` does.

Programs on a hidden display get a stand-in sound player, so nothing is heard; `heard(work)` gives what they played.

## What stays manual

- Saving by clicking in the journal: `savegame` calls the save function itself. Ctrl+S opens no journal in a new game.
- The user's graphics card and window manager: here Mesa draws in software (`U9EDITOR_SOFTWARE_GL=1`), without a desktop.
- Sound, and how the game feels to play.
