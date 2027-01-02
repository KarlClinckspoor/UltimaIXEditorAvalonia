# U9 Editor

A map editor for **Ultima IX: Ascension** (Origin, 1999), written in C# (.NET 10) with Avalonia and OpenGL.
It reads and writes the game's own files, so changes show up in the real game.

> Fan project, not affiliated with or endorsed by Electronic Arts or Origin Systems. Ultima is a trademark of
> Electronic Arts. No game files are included: you need your own copy of the game (the GOG release works).

![The hall of Castle British in the editor, with an object selected and its properties beside it](docs/images/main.jpg)

**[The manual](docs/MANUAL.md)** says how to use it; in the program, press F1. More pictures: [Screenshots](#screenshots).

## What it does

- **3D view of every map**: terrain with its textures and transitions, water, objects with their models,
  trigger zones and map links. An orbit camera, a fly camera (V), or a top-down map view. A tool bar beside the
  view picks what a drag does (Select, Move, Rotate, Place, Terrain), so looking round never moves anything.
- **Objects**: select, move (keeping height above the ground), turn, raise, copy, delete and place new ones of
  any of the game's types, with undo and redo. Saves `fixed.N` and `nonfixed.N`.
- **Contents and search**: what an object carries (sections Properties and Inside): book texts, what containers hold, shown in the
  game's own bag pictures with each thing where it lies, to drag about, add to and take from; NPC and object
  properties by the game's own names, and the type's `TYPES.DAT` values. Find objects by name, type number, id or
  link on one map or all of them, jump to where a link leads, and keep bookmarks.
- **Map links**: retarget a door or cave to another map and arrival point, add new links and arrivals. Saves
  the trigger scripts in `TRIGGERS.FLX`.
- **Highways**: the ways characters travel by, drawn over the map with who uses them; move their points, make new
  ones and change existing ones. Saves `highway.dat` and `nonfixed.N`.
- **Measuring**: whether the Avatar can jump from one place to another, with and without the Legs of Sentri, and how long
  running there takes.
- **As the game draws it**: a View switch that leaves out the backs of walls, as the game does, so a wall turned the wrong way shows.
- **Seeing into things**: hide what is in the way or everything else, lock what clicks should leave alone, and cut away all
  that is above a height, so that houses and dungeons are open from above. See a map as it is after a lever was pulled, and go on editing.
- **Script lines**: point at a lever, a zone or a door, and arrows show what its scripts work on and whose scripts work on it.
- **Replacing a type**: another type in the place of an object, of all of its type on the map, or on all maps, also from what Find found.
- **Checking for problems**: one list for all maps of what will not work in the game, such as doors that lead nowhere, scripts that never
  run, faulty schedules and open tunnel ends. Faults of the original game are left out.
- **Ground**: what the Avatar slides on in red, and the ground coloured by the sound of footsteps on it.
- **Terrain**: brushes to raise, lower, smooth, flatten, roughen, paint textures (with the map's own blended
  edges) and cut holes; objects on the ground follow it. Change the sea level. Saves `terrain.N`.
- **Small helpers**: torches, signs and pictures turn to face out of the wall you click; cut, paste in the same place, and repeat
  many times with a step and a turn; favourite and recent types above the lists.
- **Ready-made set-ups**: lifts, things that slide at a lever, stones that come and go, shooters, traps and fountains; a lever that opens a
  locked door, a text that opens when a thing is picked up, a way there and back
  between two places or maps, and furniture that shows only while the Avatar is in the house.
- **Quests and story flags**: where each flag is set and asked, by people, things and conversations; your own quests gather their people,
  things and items in one list.
- **Shops**: what every merchant sells and buys, and for how much.
- **Keys and locks**: where the key of a locked door lies, on all maps, in chests and on people too; and a new lock with its key.
- **Fit by faces**: click the end of one wall and the end of the next, and they are flush; or bring their fronts into one plane.
- **Houses of the game**: every building of the game to place in one go, with its furniture; or the roof and upper floor that belong to a wall.
- **All map links**: which map leads where, as boxes and lines, with the ways in and out of each.
- **What I changed**: everything that differs from the original game, map by map: objects new, moved, changed and gone, the
  ground, scripts. A double-click goes there. Also as `u9 changes`.
- **Scatter**: trees, rocks, flowers and grass strewn with a brush, with a distance between them, a slope limit, and never in
  water or inside other things.
- **Scenes**: the game's in-engine scenes (camera moves chained by trigger scripts), listed per map and played
  in the 3D view with their characters walking and gesturing, subtitles, voices, sound effects and music; change a move's duration and style, put a camera point where the view is, tell
  characters where to walk, what gesture to make and what to say at which second, edit any script as text, and make new scenes: a trigger zone and camera points from the view, move by move, or a camera circling an
  object. Saves `TRIGGERS.FLX` and `nonfixed.N`.
- **Trigger scripts** (Game > Trigger scripts, Ctrl+T): the scripts behind doors, levers, map links and scenes, read
  and written in a C-like language ([docs/trigger-language.md](docs/trigger-language.md)), with a live check,
  completion, find and replace, renaming, and lists of globals and symbols. The story flags have names: the game's own,
  read from its `u9.exe`, and the editor's for the rest. What each script command does:
  [docs/trigger-scripts.md](docs/trigger-scripts.md).
- **Exact work on objects**: arrows and rings move and turn along each of the three axes, number fields take the mouse wheel, objects can be
  grouped, and a new object goes on what you click or at a height you give. Some 3,200 types the game has no name for are named and grouped
  (Cave parts, Hythloth parts, Statues, Flowers).
- **Prefabs**: copy a group of objects with the ground under it and paste it elsewhere, on the same map or another,
  turned in quarter turns, its edge blended into the ground there. Objects come whole (properties, chained
  properties, what containers hold), with new link numbers and copies of the scripts they run. Prefabs can be saved
  to a library and pasted into any map later.
- **Kit building** (section Building kit): build like the original dungeons, which are sections of reused pieces each laid on
  its own turned grid. Pick a map's pieces (its "kit", with pictures of the models) and place them so they snap where
  that map joins them (a ghost follows the mouse). Or draw walls along clicked points with square corners and corner
  pillars, fill floors, or paint a whole room in squares (walls, pillars, floor and ceiling stay closed), with doorways, corridors and
  rooms below, at a build height for empty space. Tunnels and corridors join by their open ends: click an arrow, pick one of the pieces that fit,
  and go on at the next end; a copied stretch, a selected group or a saved room joins the same way. `u9 kit`, `u9 wall`, `u9 floor`, `u9 room` and `u9 join` do the same from the command line. See
  [docs/level-kits.md](docs/level-kits.md).
- **Combat balance** (Game > Combat balance, Ctrl+B): how many hits the Avatar needs to kill each creature with each
  weapon, and how many each creature needs to kill the Avatar in each armour set, worked out from the game's own
  tables and damage rules; and editing of weapons, shields, armour, creatures' natural attacks and damage multipliers
  (tables in `u9.exe`, kept as patches) and creatures' HP, defence and kind (`runtime/NPC.FLX`).
- **NPC schedules** (Game > Characters and schedules, Ctrl+N): who the characters are, where they live and what each does through the day, entry by entry, with undo, and
  a list of what will not work in the game.
- **Dialogue** (Game > Dialogue, Ctrl+G): every conversation line (`static/text.flx`) by conversation, with its voice
  clip (`sound/Speech.flx`, EA MicroTalk, decoded to play or save as WAV); edit lines with a live check of what the
  game will show (its code page, the subtitle font's glyphs, wrapping in the 600 px box, pages, timing) and replace
  a voice from a WAV.
- **Recovery copies** (File > Recovery copies): every few minutes what is not saved is kept outside the game folder, and after a crash the
  next start offers it back.
- **Saved games** (Game > Saved games): repairs saves that crash the original game or keep it in a wrong state, and
  changes health, mana, attributes, skills, spells and story flags, or puts the Avatar elsewhere. The file as it was stays beside
  the saved one. `u9 save-info`, `save-repair`, `save-set` and `save-move` do the same from the command line.
- **Conversations** (Game > Conversations, Ctrl+Shift+G), for the Linux port: whole conversations as text, with new lines,
  replies and conditions, mistakes marked as you type, a trial run in the window, and lines greyed that the story flags rule out.
- **Mods**: File > Export changes as mod… makes a `.u9mod` of what the editor saved (differences only, never the game's
  files). The **U9 Mod Manager** (`src/U9ModManager`, and `u9mod` on the command line) applies several mods at once,
  merging their changes and refusing clashes, puts the original game back, downloads mods from a catalog and fetches
  U9GL. `u9.exe` is never changed: executable patches go into `u9-mod.exe`. See [docs/mod-format.md](docs/mod-format.md);
  what data can change and what needs the executable: [docs/modding.md](docs/modding.md).
- **Text mods** (File > Export changes as text mod): the saved combat numbers and dialogue lines as small text files
  that others can read and change, for the mod-friendly Linux port. Maps, scripts, models, voices and damage multipliers
  do not fit in one; the export says what it left out, and a `.u9mod` carries the game files among them, except the voices.
  Play > With text mods starts the port with the mods in the game's `mods` folder, or in a folder of your choice. See [docs/mod-format.md](docs/mod-format.md).
- **Animations** (in the object viewer, F3): every animation of the game on the models it was made for, with speed, a time slider
  and marks for footsteps, sounds and blows.
- **Houses and dungeon pieces of your own from Blender**, with your own pictures, as new types beside the game's
  ([manual](docs/MANUAL.md#adding-a-piece-from-blender)).
- **Bodies with moving limbs from Blender:** a new body built on one of the game's skeletons walks, fights and gestures by the game's own
  animations ([manual](docs/MANUAL.md#bodies-with-moving-limbs)).
- **Changing animations** in the object viewer: speed, cutting, footsteps and blows, repeating ([manual](docs/MANUAL.md#changing-an-animation)).
- **Animations through Blender**: a character with their skeleton out, a changed or new movement back in the place of one of the game's
  ([manual](docs/MANUAL.md#animations-in-blender)).
- **Which characters are free to change:** `u9 characters` lists everyone with their body and what leads to them. 27 are used by nothing a player can
  get to, and can become someone new ([docs/characters.md](docs/characters.md)).
- **Look**: a light, compact, classic theme by default (framed lists and tabs, gradient buttons) and a dark one
  (View > Theme).
- **Formats**: readers and writers for FLX archives, terrain, object files, types, models and bitmaps, tested
  for byte-identical round trips over every shipped file.
- Saving keeps each original file beside it as `.orig` the first time.
- Version 0.0.6 and older could store objects in space that the game needs for its own new objects. Opening such a map repairs it,
  the next save writes the repair, and the file as it was stays beside it as `.before-repair`.
- **Play from here** (Linux): the button beside the map list starts a new game with the Avatar at the point in the middle
  of the view, F5 at the mouse. The Play menu picks the program: the game's own `u9.exe` or a rebuilt one in the Linux
  loader `u9linux`, or `u9.exe` under Wine, as it is or with a U9GL build that has `start_at` (none of these come with the editor; it
  asks once where they are). The Avatar lies down on arrival and gets up at the first key; he can start invulnerable or
  flying, Ctrl+H passes an hour, Ctrl+Y flies. The run has a folder of its own under `~/.cache/U9Editor/play`, so the game
  folder and its saved games stay as they are, and the run's own saves go at the next start.
- **The clang build** (Play > The clang build): gets the [rebuilt program](https://github.com/KarlClinckspoor/u9_decomp) from its
  release page into the game folder you choose, checks it, makes it from your own `u9.exe` and takes it away again. It takes GOG's `u9.exe` and the unofficial 1.19f; the
  Windows version is a beta.
- **Testing in the game** (`tools/`, Python, the game under Wine): `arena_test.py` starts a new game on a small test
  map of your own (creatures set against each other, optional fly and invulnerability cheats) and puts the game
  folder back afterwards; `game_test.py` starts one at any map point with a locally built U9GL;
  `u9mon.py` watches the running game with Frida: which trigger scripts run and what they change, where the Avatar
  is, teleports, and running a script on demand. Nothing is written to the game's files.

Checked in the game: a retargeted cave link takes the Avatar to the new arrival, a raised hill puts him on
its top at the height the editor reckons, objects that followed the ground sit on it, and painted textures blend
as in the editor. The opening scene on Earth plays in the game as the editor shows it, and a camera point moved in
the editor changes it there.

## Screenshots

| | |
|---|---|
| ![The Saved games window with two faults found in a saved game](docs/images/saves.jpg) | ![The story flags of a saved game with their names](docs/images/saves-flags.jpg) |
| **Saved games**: numbers and spells to change, and the faults that would crash the game or break it, to repair. | **Story flags** of a saved game, with the names the game itself has for them or, above 480, the editor's. |
| ![A scene in which Hairam calls a gypsy, with the subtitle](docs/images/scene.jpg) | ![The trigger script editor offering story flags as you type](docs/images/scripts.jpg) |
| **Scenes**: the game's cutscenes played in the view with their characters, subtitles and voices, and their moves to edit. | **Trigger scripts** as text, checked as you type, with completion and named story flags. |
| ![A bag opened in the editor as the game shows it](docs/images/bag.jpg) | ![The object viewer playing a running animation on a pirate](docs/images/viewer.jpg) |
| **Bags** as the game shows them: drag, add and remove what is inside. | **Object viewer**: every type with its model, its animations, its values, and the maps and scripts that use it. |
| ![The characters and schedules window](docs/images/schedules.jpg) | ![Highways drawn over a map](docs/images/highways.jpg) |
| **Characters and schedules**: who lives where, and what they do through the day. | **Highways**: the ways characters travel by, their points to move and new ones to add. |
| ![Britannia from above, with link zones and arrival points marked](docs/images/topdown.jpg) | ![The terrain brushes over a river bank and bridge](docs/images/terrain.jpg) |
| **Top-down map** of Britannia, with map-link zones (yellow) and arrival points (violet). | **Terrain**: brushes, texture palette and water height, over the bridge west of Britain. |
| ![The ground coloured by what it does](docs/images/ground.jpg) | ![A jump measured between two places](docs/images/measure.jpg) |
| **Ground**: where the Avatar slides, and what footsteps sound like. | **Measuring**: whether the Avatar can jump from here to there. |
| ![A wall of Shame's pieces built with the building kit](docs/images/kit.jpg) | ![A prefab from Moonglow about to be pasted onto another map](docs/images/prefab.jpg) |
| **Kit building**: a wall of the Shame dungeon's own pieces, corners closed, built with clicks. | **Prefabs**: 23 objects and their ground copied from Moonglow, about to land on another map. |
| ![The combat balance window's hits-to-kill table](docs/images/combat.jpg) | ![The dialogue editor on a line with a character the game can't show](docs/images/dialogue.jpg) |
| **Combat balance**: hits to kill each creature with each weapon, from the game's own tables and rules. | **Dialogue**: every line with its voice clip, and a live check of how the game will show it (here, a character it can't draw). |
| ![A horned creature made in Blender walks past the Avatar in the game](docs/images/new-body.jpg) | ![The Avatar dancing in the game](docs/images/dance.jpg) |
| **A new body** made in Blender, walking through Britain in the game by the game's own animation. | **A new animation** made in Blender: the Avatar dances in the game. |
| ![The U9 Mod Manager with two mods applied](docs/images/modmanager.png) | ![A ring of cave tunnels about to be closed](docs/images/join.jpg) |
| **U9 Mod Manager**: two mods applied together; `u9.exe` stays untouched. | **Joining tunnels** by their open ends: the panel has the pieces that fit. |
| ![A painted room with a doorway, a corridor and a room about to be started behind it](docs/images/rooms.jpg) | ![Two brick huts made in Blender in the game](docs/images/own-piece.jpg) |
| **Painting rooms**: squares become a closed room; doorways lead on to corridors and more rooms. | **Your own pieces**: two huts made in Blender, with their own pictures, in the game. |

## Status and roadmap

Usable for object, link, terrain, contents and model editing on any map. Work is tracked as
[milestones](https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia/milestones):

1. **In-game verification** (done): confirm terrain painting, blended edges and objects following the ground in the game.
2. **Multi-select and group editing** (done): box and Ctrl+click selection; move, turn, copy and delete groups as one undo step.
3. **Prefabs** (done): copy and paste a group of objects with its ground, also between maps; a library of saved prefabs.
4. **Search and navigation** (done): find objects by type or name, jump to link destinations, bookmarks.
5. **Object contents** (done): book texts, container contents, NPC and object properties.
6. **New models through Blender** (done): import and export `sappear.flx` models via glTF, also bodies with moving limbs.
7. **Cutscene viewer and editor** (viewer done, editing done): play the game's in-engine cutscenes in the 3D view (starting
   with the first one, the camera entering the Avatar's house) with their characters, animations, subtitles
   voices, sounds and particle effects, and edit their camera moves, their timing and what the characters do. The trigger
   scripts behind scenes, doors and map links read and write in a C-like language
   ([docs/trigger-language.md](docs/trigger-language.md)), in a script editor (Game > Trigger scripts) with a live
   check, completion, find and replace, renaming and lists of globals and symbols.
8. **Object viewer, browser and properties** (done): any type or model in its own view, with where the game uses it;
   the objects around the selection or the camera; types with pictures, by kind; finding objects by property, model,
   contents or trigger script; and editing properties, type-wide in `TYPES.DAT` and per object.
9. **Kit building** (done): build from the pieces a map is made of, snapped where its pieces join; walls, floors and
   rooms ([docs/level-kits.md](docs/level-kits.md)). Checked in the game: a room of Shame's pieces on a new map
   closes and its walls stop the Avatar.
10. **Highway editor** (done): the road network NPCs travel between places on (`static/highway.dat`, its points being
    placed markers; [docs/mechanics/npc-movement.md](docs/mechanics/npc-movement.md)), drawn over the map with who
    travels where. Add and move points (marker and file entry together) and join them into highways; each changed
    highway's cost is worked out again.
11. **Own dialogue** (begun): Game > Conversations changes whole conversations for the Linux port, with the mistakes marked and a
    trial run in the window. Still missing: conversations for characters who have none, which the port must learn first. A DLL for the original
    program was planned before ([docs/dialogue-plan.md](docs/dialogue-plan.md)) and will not be made: it would leave out Linux.
12. **Play from here** (done on Linux, Windows planned): start the game at a point of the map: the original `u9.exe` or U9GL
    under Wine, or the Linux port.
13. **NPC schedules** (done): what each character does through the day (`static/activity.flx`): travel, activities, times of
    day ([docs/mechanics/npc-schedules.md](docs/mechanics/npc-schedules.md)). Checked in the Linux port: a character
    with a new schedule walks its highway.
14. **An adventure of its own** (begun): new blank maps, mods that add maps, another start for new games, characters and
    types with other names, characters with other homes. Checked in the game, from the editor to a player's clean copy.
    [Lantern Isle](samples/lantern-isle) is a small sample to take apart: the Examples menu builds and opens it, and its
    story was played to the end.
    Still missing: conversations for new characters, which the game's program holds. They are to come with the Linux port.
15. **Saved games** (done): Game > Saved games, and `u9 save-info`, `save-repair`, `save-set` and `save-move`, repair saved games that crash the
    original game, change health, skills, spells and story flags, and move the Avatar
    ([manual](docs/MANUAL.md#saved-games)). Checked in the original program.
16. **Animations and new characters** (done): the viewer, changes to speed, length and events, and movements and bodies through Blender. What came
    through Blender was checked in the game.
    A new character takes the place of a free one, as the program holds no more than its 352.

## Getting started

**To use it:** download the package for Windows x64 or Linux x64 from the [releases](https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia/releases), unpack it and start
`U9Editor`. Nothing has to be installed; the mod manager and the command line tools are in the package. At the first start the editor
looks for your game and offers to make a copy of it to work on, because it writes into the game's files. If it finds
none, use File > Open game folder…. Earlier versions of the editor were used on Windows; the package of this version was tried in Wine only.

**To build it,** you need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Copy the installed game folder to `gamedata/` in the repository, or
open a copy that is elsewhere.

```
dotnet build U9Editor.sln
dotnet run --project src/U9Editor.App -- --gamedata gamedata --map 9
```

Map 9 is Britannia. The editor runs on Windows and Linux and needs OpenGL 3.3 (or GLES 3.0). Everything else, from moving
round to making a mod, is in the [manual](docs/MANUAL.md).

`python3 tools/make_release.py FOLDER` makes the packages of a release ([how](docs/releasing.md)).

Tests, and the command line tools:

```
dotnet test U9Editor.sln
dotnet src/U9Editor.Cli/bin/Debug/net10.0/u9.dll terrain-info gamedata/static/terrain.9
dotnet run --project src/U9ModManager
```

The tests that need the game's files look in `gamedata/`, or where `U9_GAMEDATA` points; without them they are skipped.
Agents drive the running editor with `.claude/skills/run-u9editor/driver.py` (Linux) or `driver.ps1` (Windows), and check
it with `.claude/skills/check-u9editor/` (see their `SKILL.md`).

## Layout

| Project | What it is |
|---|---|
| `src/U9.Formats` | Readers and writers for the game's files. No UI. |
| `src/U9Editor.Core` | Map space, camera, picking, editing, search, scenes, prefabs, kits, dialogue and combat. No UI, no GL. |
| `src/U9Editor.Render` | OpenGL 3.3 / GLES 3.0 terrain renderer (Silk.NET), toolkit-agnostic. |
| `src/U9Editor.App` | The Avalonia editor: the 3D view, its sections, and the script, dialogue, combat and manual windows. |
| `src/U9Editor.Cli` | `u9` command line: look at the game's files, edit maps, scripts and combat numbers, debug pictures. |
| `src/U9.Mods` | Mod packages (`.u9mod`): deltas, executable patches, stacking, the installer, the catalog, U9GL downloads. |
| `src/U9ModManager` | The mod manager (Avalonia). |
| `src/U9ModManager.Cli` | `u9mod`: the mod manager on the command line. |
| `tests/U9.Formats.Tests` | Round-trip tests over every shipped file. |
| `tests/U9Editor.Core.Tests` | Tests of all that, on the game's files, and of the manual. |
| `tests/U9.Mods.Tests` | Mods made, applied, stacked and taken back on copies of the game's files. |
| `docs/` | The [manual](docs/MANUAL.md), and what was found out about the game. |
| `tools/` | Helper scripts (in-game testing). |
| `gamedata/` | Your copy of the GOG install (not committed). |

## Technical notes

### Format status

| Format | Read | Write | Byte-identical round trip |
|---|---|---|---|
| FLX archives (`*.flx`, `texture8.N`, `texture16.N`) | yes | yes (preserve or compact layout) | all 29 shipped archives |
| Terrain (`terrain.N`) | yes | yes: heights, textures, holes, water level (brushes with undo) | all 168 shipped maps |
| Bitmaps (`bitmap16.flx`: terrain and model textures) | yes | new ones, with pieces of your own | — |
| Fixed / nonfixed objects (`fixed.N`, `nonfixed.N`) | yes | move, turn, copy, delete, place, paste whole trees (with undo) | all shipped files |
| Object types (`TYPES.DAT`, `TYPENAME.FLX`) | yes | TYPES.DAT fields (with undo) | unchanged when not edited |
| Highways (`highway.dat`) | yes | points and highways (with undo) | the shipped file |
| Type names (`TYPENAME.FLX`) | yes | yes (with undo) | the shipped file |
| NPC schedules (`activity.flx`) | yes | yes (with undo) | all 215 records |
| Models (`sappear.flx`) | yes (all 3,748 models, every LOD) | from glTF: stiff, or with limbs on a skeleton of the game; one LOD (checked in the game) | — |
| Animations (`anim.flx`) | yes (all 857) | from glTF, in the place of a shipped one (checked in the game) | all 857 records |
| Trigger scripts (`TRIGGERS.FLX`) | yes; map changes and camera moves understood | map-change scripts, camera moves | unchanged slots kept |
| Book texts (`BOOKS-EN.FLX`) | yes | yes (titles and texts) | all 460 records |
| Object properties (nonfixed property segments) | yes, named, chains followed, contents | values; add and remove | — |

### How the editor does it

What the [manual](docs/MANUAL.md) leaves out: the rules behind the features, and what was checked in the game.

- **Placing:** a new object copies flags and model from one of its kind on the map, or failing that on any of the game's
  maps (read once, the first time it is needed); which file it goes in follows the same counts.
- **Map links:** a retargeted zone gets a new script slot, since 68 shipped scripts serve several zones. A new zone copies
  the selected link's zone, or else another of the map, or one of Britannia. An arrival is a marker of type 1134.
- **Prefabs:** property chains and container contents are copied with fresh offsets, so nothing points back into the source
  file. Links move together, keeping their offsets, to numbers neither used on the map nor within 15 of one (a script's
  `link + n` reach); they stay as they are when free. Each script the objects run gets a copy in a new slot with its
  links into the prefab moved too: `link = n`, and the numbers in `.link =`, `if (link ...)`, `glide_to`, `put_at`,
  `push_to`, `follow_path`, `cast`, `fight_link` and `face_link`; the paste says which have no room for the new number.
  The arrival of a map change names a link on the other map and stays the same. `KEEP_OFFSET` stays only when the prefab
  brings its marker under that number. Pasted
  textures stop halfway across the margin, and objects of the map on the pasted ground go up and down with it. A
  `.u9prefab` is JSON: the records, segments and contents, the ground and the scripts.
- **Kit building:** a room's sides are made whole wall steps so the walls close. New pieces go in the fixed file as copies
  of one of their type, here or on the source map. Checked in the game: a room of Shame's pieces on a new map closes, and
  its walls stop the Avatar.
- **Models:** a `.glb` is x east, y north, z up as Blender shows it. The custom properties of its materials hold the game's
  texture, frame, face flags and colour; materials without them become untextured faces in their base colour. An imported
  model has one level of detail, and one limb unless it comes with an armature of the game's. On an armature, a material without custom
  properties is told by its name (`u9_tex7285_f0`), and an untextured one came out white in the game. Checked in the game: Britain's barrel (model 23), made three times as wide in
  Blender, is drawn with its texture at the archery yard.
- **Combat balance:** the rules come from disassembling the GOG `u9.exe`, checked by a second, independent pass. The
  per-object Min/Max Damage and Defense properties are not counted. Some damage multipliers are set by one-byte pushes in
  the start-up code; changing one rewrites that function as a table copy (checked by emulating it). A mod's patches carry
  notes such as "Longsword (5388): max damage 60 -> 80".
- **Dialogue:** a conversation is one source file of the game's compiled conversation code. The game converts a line to the
  Windows code page and draws single bytes with a 224-glyph font in a 600 × 200 px box. Two shipped lines have U+0092
  for an apostrophe. Voices are EA MicroTalk clips, decoded by a port of TITAN's decoder (see THIRD-PARTY-NOTICES.md); a
  replaced one is uncompressed 16-bit PCM, which the game's speech code accepts. `Speech.flx` is 140 MB. Vowel play came by
  way of the Ultima Underworld editor; the names in NPC.FLX that the game looks lines up by stay. More in
  [docs/exe-research.md](docs/exe-research.md).
- **Scenes:** the opening on Earth (map 14) is started by the timer in the Avatar's house: the camera cuts to point 71
  outside, glides east through 72 and 58 into the bedroom and settles on the bed at 59, 16 seconds. Something added for a
  character is a script of its own, run by a new timer beside the scene's start, so shipped scripts only get the line that
  starts the timer; a walk goes between markers the editor places. In the game, a walk added this way started at its
  second and ended at its place (skill `check-u9editor`, check `acting`).
- **Mods:** a `.u9mod` ties each difference to the original's SHA-256. Patches touching the code U9GL checks before hooking
  the game are refused. `u9.exe` stays as shipped, so U9GL's launcher, which recognises the game by its SHA-256, keeps
  working; U9GL's `dsound.dll` checks code in memory rather than the file, so it should load into `u9-mod.exe` too (not yet
  tried in the game).
- **Web export:** `u9 export-web <gamedata> <out> [--maps 9,10] [--texture-max 128] [--no-models]` follows the contract in
  UltimaCartographer's `u9viewer/EXPORT.md`. Every map together is 183 MB and takes about 20 s.
- **Terrain:** a hill raised at Britannia's bridge (height 607 to 907) put the Avatar on its top at z 3626 in the game; the
  editor reckons 3628. The terrain header stores four times the water height the section Terrain shows.

### Findings from the shipped files

- FLX: some archives have records out of order, with stale bytes between them (the original tools appended
  grown records and left the old space). The preserve layout keeps both, so edits change as few bytes as possible.
- Terrain: the header's width and height are in points, not tiles (Britannia is 1024 x 1024 points, 64 x 64 tiles).
- Terrain: the water level is in quarter height units. Britannia's 2024 is point height 506, where its coast is.
  The water level is signed (-12 on the Abyss). The wave amplitude is a float.
- Terrain: 22 files hold stale chunk data after the last chunk, and 3 are cut off after the header (width 0, but
  chunks claimed). The name field has leftover bytes after its NUL. All of this is kept on write.
- Terrain: points inside a chunk are stored row by row (x + y * 16), and tiles row by row. The Britannia
  heightmap from `u9 terrain-heightmap` shows no seams.

### Map space (used by the editor)

- North is the last point row; row 0 is south and x runs east. Checked against the game's own map of Britannia
  (`bitmap16.flx` record 534): Castle British (Lord British's throne in `nonfixed.9` at point 502, 554) is in the
  north, Terfin and Ambrosia in the south.
- Fixed and nonfixed objects are placed at 128 units per point, and their height is 4 x the terrain height
  (median 3.99 over 21,853 objects in `fixed.9`), so one point spacing is 32 height units. The water level is in
  the same object units.
- Objects: model space is x east, y north, z up in object units; an object's quaternion (int16 x, y, z, w at
  +0x0C) is applied as stored (not conjugated), then its position; fronts face south. Checked on fence chains
  and Castle British.
- Map changes: a nonfixed trigger zone (usually type 1111) names a `TRIGGERS.FLX` script whose op 0x1F sends the
  player to the object with a matching link in the destination map. The cave between Buccaneer's Den and New
  Magincia is map 89 ("Buc2NewMag"), entered at points (573.0, 262.4) and (629.0, 248.9) on Britannia.
- Object properties: u9.exe names them in a table of 69 name pointers (file offset 0x38D310 in the GOG exe)
  followed by a parallel table of their ids (0x38D440): 0x05 Contents, 0x11 Quantity, 0x4D Book Number,
  0x21-0x23 Light Color / Range / Flicker, 0x80-0x83 Creature Type, Spawn Percent, Max Of Type, Creature Link Num,
  0x90-0x94 the ambiance sounds, 0xFF Next Property Pointer and so on. Checked on the shipped objects: Book Number
  sits on books, plaques and grave markers, Quantity on coins and arrows, the creature ones on monster generators.
  For Contents and Next Property Pointer the two u16 values are one 32-bit data offset (A low): Next Property
  Pointer leads to the object's next 16-byte segment (monster generators keep their spawn settings there), Contents
  to the first record inside it, and those records chain through their link field (+0x00). Contained records are
  in no subchunk list (a bag on Britannia holds coins, two silks and a white potion).
- Trigger scripts (`TRIGGERS.FLX`, run by u9.exe's interpreter at 0x54F850 in the GOG exe): 6,708 scripts of 6-byte
  ops (u16 op, u16 A, u16 B) using about 90 commands. The op's high byte's low 5 bits minus 16 offset the script's
  current link (0: no link); A's low 13 bits are the usecode class (0x1FFF any). The current link starts as the
  triggering object's link; 0x11 sets it, 0x2C sets how far away targets may be (B x 128 object units, default 10
  points), 0x1F changes map. The interpreter does 38 commands itself; the others are done to each object of the
  class and link in range: 0x01 activates by an event of its usecode (a camera point moves the camera; a timer starts), 0x28 makes the
  objects run their own script B & 3 (OO Trigger A, B, SF Trigger A, B) at once.
- Usecode: `TYPES.DAT`'s +4 is a type's usecode class; u9.exe binds event handlers to classes from 16 tables of
  {u16 class, u8 event, u32 handler} at 0x7A2488-0x7A9C30 (536 classes), falling back along the classes' chain.
  Camera points (type 2218) handle only event 2 (activate, 0x633410).
- Scenes: a camera point (type 2218, model 1025, an editor-only marker) is the point looked at (its z less 0x40),
  its rotation the view and its Misc Usecode 1 property (A) the distance in object units. The game reads the rotation
  through a matrix that is the transpose of the usual one (M01 = 2(xy + wz)), taken as Rz(a)·Rx(b)·Ry(c): heading
  a + 180° (fronts face south), pitch b, c ignored. Activated with B, it starts a camera process: duration (B &
  0x7FF) x 500 ms; 0x8000 glide from the current view (cosine-eased, 0x0800 straight), otherwise cut; 0x4000 glide
  back to the view before; when the time is up 0x2000 runs the point's first OO Trigger script, 0x1000 its second.
  A newer move replaces one under way; when the last ends the camera returns to the player. Checked in the game:
  desktop captures of the opening match the editor's frames (house, window, bedroom, bed) in path, timing and
  pitch, and point 71 moved up and tilted 35° down makes the scene open on the roof seen from above.
- Models (`sappear.flx`): the header's +0x08 is the centre of the vertices' box, +0x14 its height, +0x18 the
  distance from that centre to the farthest vertex, +0x1C / +0x28 the same centre and radius again, +0x30 / +0x3C the
  box. The box's maximum starts at FLT_MIN rather than -FLT_MAX in the original tool, so no maximum is below ~0
  (that reproduces 3,008 of 3,112 one-limb headers; the rest keep vertices no face uses). +0x58 repeats the centre;
  +0x64 is the mass for the physics (the program names it a volume, but 805 of 1,042 models looked at hold another
  number than their mesh's volume). LOD blocks repeat centre, radius and box at +0x0C / +0x18 / +0x1C. A face's plane is at
  +0x5C (normal) and +0x68 (distance, n·p + d = 0). The four lists after the materials are for the collision
  test: the faces by lowest x rising, lowest y rising, highest x falling and highest y falling, with 0xFFFF before and
  after, padded to 4 bytes. It also reads each corner's +4 (signed distance in bytes from the corner to its vertex), a
  face's +0x74 to +0x79 (the corners with the lowest x, lowest y, highest x, highest y, lowest z, highest z), +0x7A (the
  root of the area) and flags 0x1000 to 0x8000 (area below 11, 110, 1100, or more). Models brought in with version 0.0.6
  or older lack these, and the game can end when the Avatar comes near one: bring them in again. Materials: +0 texture, +8 first face,
  +0xA count, +0xC 0xFFFF, +0xE / +0xF first and last frame.
- Books: `BOOKS-EN.FLX` record n - 1 is book number n (titles start "n: "): a u32 length and the NUL-terminated
  title, a u32 length and the text, CR LF lines and `` `f1 `` / `` `f2 `` font codes. Record 160 holds an embedded
  document after its title (a leftover); record 4 is a commented "testshop" template.
- Object pages: +0x04 heads the list of free record slots and (nonfixed) +0x08 the list of free 16-byte segments. Slots are
  given back in any order, so +0x04 may lie before live records; only these lists say what is free. See
  [exe-research](docs/exe-research.md), section 8.
- Object files: a chunk (32 x 32 points) is a chain of 4 KB pages. Only its first page's 16 list heads are used
  (later pages hold leftovers there); each list is one subchunk, `x / 1024 + 4 * (y / 1024)` inside the chunk, and
  runs through records in any of the chunk's pages. A page's +0x04 is its first free record slot, +0x14 the
  records in it (those inside containers included, in 122 of the 123 pages that hold any) and (nonfixed) +0x18 its
  property segments (chained ones and those of contained records included, in every file). The u32 before the data is a free page list: the
  first unused page | 1, whose +0x00 names the next.
  Moving an object to another chunk moves its record (and property segment) into that chunk's pages.
- Terrain point bits 13-14 turn the quad's texture in quarter turns (not "swap" and "mirror"); turn 0 puts the
  texture's top row to the north. Found from the 9-frame transition textures (frames 0-2 outer corner, 3-5 inner
  corner, 6-8 edge): neighbouring transition quads agree on their shared corners in 98.2% of Britannia's 80,498
  pairs under this reading, 40% under swap/mirror. Bit 15 does not orient the texture. All three bits are spread
  evenly over plain ground too, which is turned at random to hide the tiling. `u9 bitmap-frames` shows a set.
- Bitmaps: pure magenta (RGB565 0xF81F, ARGB1555 0x7C1F, even with the opaque bit) is a colour key for
  transparent pixels. Model faces with flag bit 3 are not drawn: they are the untextured magenta blocking walls
  (579 of the 580 magenta untextured faces in `sappear.flx`, and no other face), such as on map 4 (an unused development map named Moonglow; the city is on Britannia).
- Bitmap pixel format is the low nibble of frame byte 1: 3 = 8-bit intensity, 4 = RGB565, 5 = ARGB1555.
- Terrain transition sets: each 9-frame texture blends two plain textures, and which two can be read off the map:
  plain quads beside a transition quad vote for the material on the side they touch. On Britannia 13 of its 14
  sets come out clear (set 10 is grass 8 into dirt 11 by 11,896 and 14,602 votes against a few hundred; set 23 is
  ambiguous), and the map's 30,000-odd transition quads come back from their corner materials, frame group and
  turn included, in over 99% of cases. That is what the editor's blended painting uses.
- Terrain chunks: Britannia shares none (5,588 chunks for 4,096 tiles, the rest stale); map 4 shares widely
  (504 chunks for 1,024 tiles). An edit gives a tile its own copy first; saving shares copies that match again.
- Objects and the ground: many fixed objects are sunk into the terrain on purpose. On map 4 only 315 of 1,218
  are within 16 object units of the ground and 698 within 64; plants and the pools' stones sit 45-61 below.
- In the game (patched U9GL, `tools/game_test.py`): a link retargeted and saved by the editor takes the Avatar
  to the new arrival (59779,64640 for 59776,64640), and a hill raised and saved puts him on its top at the height
  the editor reckons (z 3626 for 3628). At Moonglow (Britannia, around point 744, 396) a hill raised with
  objects following, and sand painted with blended edges, look in the game as in the editor: the mushrooms,
  rocks and bushes that followed sit on the new slope, and the sand blends into grass (into rock, which has no
  transition set with sand, the edge stays hard, as the editor shows it).

## Thanks

- **hello**, for a list of the original program's faults, notes on how scripts and their commands work, where every story flag is set and asked, and the source (MIT) and
  documents of their own mod tools for Ultima IX. Found independently of this project, they confirm much of [docs/exe-research.md](docs/exe-research.md) and add to it (section 35).

## License

MIT (see [LICENSE](LICENSE)). This covers the editor's code only, not the game or its data.
