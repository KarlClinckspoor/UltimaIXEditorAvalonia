# U9 Editor manual

How to use the editor, task by task. In the program, F1 or Help > Manual shows this text. In the script, dialogue,
NPC schedule and combat windows, and in a section of the main window you are working in, F1 goes straight to its chapter.

The [README](../README.md) says what the editor is, how to build it and what was found out about the game's files, and
has pictures of most windows.

## First steps

1. Download the package for your system from the [releases](https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia/releases) and unpack it with its
   folder. Nothing has to be installed. Start `U9Editor` (`U9Editor.exe` on Windows, which may warn, as the program is not signed).
2. The first time, the editor looks for your game and offers to [make a copy](#finding-your-game) of it. Work on the copy: the editor writes into the
   game's files. It remembers the folder. If it finds nothing, pick the folder with File > Open game folder…: the one that holds
   `static/` and `runtime/`.
3. Pick a map in the list at the top. Map 9 is Britannia. At the next start, the editor opens the map you had open last.
4. Look round: drag to turn the view, use the wheel to zoom and W/A/S/D to move.
5. Click an object. To move it, press 2 (Move) and drag it.
6. Ctrl+Z undoes an edit, Ctrl+S saves.
7. To see the change in the game, start a new game; on Linux you can use [Play from here](#play-from-here).

The editor needs OpenGL 3.3 (or OpenGL ES 3.0). It runs on Windows and Linux.

## Finding your game

**File > Find installed game…** lists the games it finds; the editor shows the same list when it starts without one.

- **Make a copy and open it…** asks for a place, says how much room the copy needs and how much is free, and makes a new folder there. Your
  saved games are copied too. If you cancel, nothing is left of the copy.
- **Open the install itself…** works on the game you play, after a warning.
- **Another folder…** lets you choose by hand, as File > Open game folder… does.

It knows the game by GOG's file `goggame-1207659093.info` beside `u9.exe`. A folder the registry names is shown without that file too, as "of unknown origin". In other cases, for example with an installation from the CD, choose the
folder by hand. It looks:

- on Windows, in the registry, where GOG's installer writes down the folder, and in the usual folders (`GOG Games`, `GOG Galaxy\Games`). **This was tried with GOG's
  installer in Wine only, not yet on real Windows, nor with a game installed by GOG Galaxy.** If it finds nothing, choose the folder by hand.
- on Linux, in `~/GOG Games` and `~/Games`, and in the registry and on the `C:` drives of the Wine prefixes in your home folder (`~/.wine`,
  `~/.local/share/wineprefixes`, `~/Games`, Heroic, Bottles).

It goes only a few folders deep and never searches the whole disk. A folder named `gamedata` beside the program, or in a folder above it, is opened without
asking.

## Saving and your files

**Ctrl+S** (File > Save) saves the changes on every map: objects, terrain, scripts, highways, schedules, books, types and
models. It also works while you type in a field. The [dialogue](#dialogue) and [combat](#combat-balance) windows have
their own Save, undo and redo.

| What you change | File |
|---|---|
| Objects | `static/fixed.N`, `runtime/nonfixed.N` (N is the map) |
| Terrain, water height | `static/terrain.N`, and the far view in `static/texture8.N` and `static/texture16.N` |
| Trigger scripts, map links, scenes | `static/TRIGGERS.FLX` |
| Books, plaques, signs | `static/BOOKS-EN.FLX` |
| Object types | `static/TYPES.DAT` |
| Highways | `static/highway.dat` |
| NPC schedules | `static/activity.flx` |
| Characters' names and homes | `runtime/NPC.FLX` |
| Types' names | `static/TYPENAME.FLX` |
| Groups of objects | `u9editor-groups.json`, which only the editor reads |
| Rooms painted with the Building kit | `u9editor-rooms.json`, which only the editor reads |
| New maps | `static/terrain.N`, `static/fixed.N`, `runtime/nonfixed.N` |
| Where a new game starts | `u9.exe.patches.json`, never `u9.exe` itself |
| Conversations (Linux port) | `mods/<mod>/dialogue/*.txt` |
| Models | `static/sappear.flx`, and their sizes in `static/dimension.dat` |
| [Pieces of your own](#adding-a-piece-from-blender) | the files for models and types, `static/bitmap16.flx`, `bitmapsh.flx`, `bitmapC.flx`, `sdInfo16.flx`, `sdInfo.flx`, `sdInfoC.flx`, and `u9editor-pieces.json`, which only the editor reads |
| Animations (the object viewer's tab Change, `u9 anim-import`) | `static/anim.flx` |
| Dialogue | `static/text.flx`; a replaced voice `sound/Speech.flx` |
| Creatures' numbers | `runtime/NPC.FLX` |
| Weapons, armour, natural attacks, multipliers | `u9.exe.patches.json`, never `u9.exe` itself |

- The first save of a file keeps the original beside it as `.orig`.
- Saved games have their own copy of the nonfixed objects of every map visited in them, the creatures' numbers, and the type
  values of people and creatures (types below 512). Try such changes in a **new game**. Terrain, fixed objects and the types
  of things change in old saves too. After moving or deleting fixed scenery, go on in a new game if an old save near it misbehaves.
- If you close the editor or open another game folder with unsaved work, the editor asks once whether to save, discard or
  cancel. The question covers the maps, script text not applied yet, dialogue and combat.
- After an unexpected error the editor offers to save, and writes the error to `errors.txt` in its settings folder. It also
  makes a [recovery copy](#recovery-copies).
- If another program, or a second editor, changed a file since you opened the map, Save names it and asks before it writes over it.
- A map whose file is cut short is not opened, and the map you had stays. A damaged file that all maps share is named when the game
  folder opens; the maps open without it, and nothing is written into it.
- Version 0.0.6 and older could store objects in space that the game needs for its own new objects, so the game could damage the map while
  running. The editor repairs such a map when you open it. The next save writes the repair and keeps the old file beside it as `.before-repair`.

The editor's own files are in its **settings folder**: `%AppData%\U9Editor` on Windows, `~/.config/U9Editor` on Linux.
It holds `settings.json` (with the bookmarks), `prefabs/`, `trigger-names.txt` (your names for the script language),
`recovery/` (the recovery copies) and `errors.txt`.

### Recovery copies

Every 5 minutes, if something has changed, the editor keeps a copy of everything that is not saved. The copies are in its
settings folder; the game folder is not written to. If the editor or the computer stops with unsaved work, the next start
says what was unsaved and offers the newest copy. **Restore** brings the changes back unsaved, so you can look at them, undo
them or save them. **Not now** leaves the copy in the list.

**File > Recovery copies** lists the copies of the open game. There you can make one at once, restore or delete one, and set
the minutes between copies (0 for none) and how many are kept (20).

- A copy holds objects, groups, ground, scripts, highways, schedules, characters, books, types, models, the text of a script
  that is not applied yet, dialogue, voices, combat, conversations and an open saved game.
- It does not hold the undo steps, or what is typed into a field but not applied yet.
- After a crash, a file that was saved later than the copy was made is left as it is, and the editor names it. Restoring from
  the list brings back all of the copy.
- Before it restores from the list, the editor keeps what is unsaved now in a copy of its own. What the chosen copy does not
  hold stays as it is.

## The window

- **Top:** the menus; below them the map list, the button **▶ Play from here** and a line about the map.
- **Left:** the tool bar. It sets what a left drag in the view does and, at the bottom, which camera is used.
- **Middle:** the 3D view, with a compass at the top right.
- **Right:** the sections, one under the other: Selected object, Properties, Inside, Every object of this type, Place,
  Building kit, Prefabs, Terrain, Scatter, Highways, Scenes, Find, Map links and Characters here. They can also stand at the left, at
  the bottom or in windows of their own; see [Arranging the sections](#arranging-the-sections).
- **Bottom:** the status bar. It shows what just happened, what is under the mouse (point, height, texture, tile and
  chunk) and how long a frame takes to draw.

| Tool | Key | A left drag or click |
|---|---|---|
| Select | 1 | A click selects. Drags only move the camera, so nothing is edited. The editor starts with this tool. |
| Move | 2 | Dragging the selection moves it; dragging one of its arrows moves it along that line only. |
| Rotate | 3 | Dragging a ring turns the selection about that line. Dragging sideways on it turns it about the upright, half a degree a pixel. |
| Place | 4 | Each click in the view places the type picked in the section Place. |
| Terrain | 5 or B | Drags edit the ground with the brush set in the section Terrain. |

**Units.** X and Y are terrain points: X runs east, Y north, and Y 0 is the south edge. (Y is what older versions called Row.) Z is the height, in object units: 128
of them are one point sideways, and 4 are one step of terrain height.

**The menus.** Map is about maps: a new one and the water of the open one, and lists of all maps, such as Check for problems, Keys and locks and All map links.
Game is about the rest of the game: characters, dialogue, conversations, scripts, combat, the object viewer and how a new game begins. Window has the sections.

### Arranging the sections

- Click a section's header to fold or unfold it.
- Drag the header to another place, or to the left, right or bottom edge of the view: a blue mark shows where it will go.
  Dropped over the view, the section becomes a window of its own.
- The button with two squares in the header makes it such a window, and puts it back. The cross closes the section.
- The inner edge of each side changes its width; the lower edge of an open section changes its height.
- The **Window** menu lists all sections; a tick means it is there. **Dock all** puts the loose ones back, and **Layout as it
  came** restores the first arrangement.

The arrangement is kept for the next start. A command that needs a section opens it by itself.

### The right mouse button

A right click (without dragging) opens a menu for what is under the mouse. On an object it names the object, lists what is inside
it, and offers what can be changed: its properties, putting something in, copying, deleting and so on. On a character it leads to
the schedule and conversation, on the ground to placing, pasting, the brush and playing from there.

## Moving around

| Do this | Orbit camera | Fly camera |
|---|---|---|
| Left or right drag | turns round the point looked at | looks round |
| Middle drag, or Shift+left drag | slides the view | slides the view |
| Wheel | zooms | steps forward and back |
| W A S D or the arrows | move over the ground | fly where you look |
| Q / E | turn | turn |
| R / F | up and down | up and down |
| + / - | zoom | flies faster, slower |
| Shift with W A S D, the arrows, R or F | three times faster | three times faster |

- **V** switches between the two cameras, as do the buttons below the tools. The fly camera has the same speed
  everywhere: 12 points a second at first. **+** and **-**, or View > Fly speed, change it, and it is remembered.
- The fly camera can go under the ground. Seen from there, what is under the ground can be picked and moved as usual.
- **Tab** switches the top-down map on and off. There a drag slides the map.
- **Home** shows the whole map.
- With any tool but Select, a left drag may move, turn or edit something; a right drag always turns the view.
- While you type in a field, keys go to the field. Click in the view to give them back.

To go to a place by name or coordinates, see [Finding things](#finding-things).

## What the view shows

In the View menu:

- **Ground colours:** its textures, or coloured by height, by texture number or by footstep sound.
- **Object models**; off, every object is a marker. **Fixed objects** (scenery), **Nonfixed objects** (items,
  triggers), **Characters**, **Terrain** and **Water** can each be hidden.
- **As the game draws it: no backs of walls.** Most walls, floors and roofs have only one side, and the game leaves them out when
  seen from behind. With this on, the view does too: a wall turned the wrong way is a hole, as it would be in the game. From
  above it also takes the roof off a dungeon. A click takes what you see; where it hits only backs, it takes those.
- **Tile grid**: a line every 16 points.
- **Highways** draws the routes characters travel, even when the section [Highways](#highways) is folded.
- **What the Avatar slides on, in red**: see [What the ground does](#what-the-ground-does).
- **Theme:** light or dark, remembered.
- **Debugging:** the ground coloured by its flags, **Show holes in magenta**, and **Hide texture 29** (the game never draws this
  ground texture; turn it off to see where it is). The rest there is for checking the editor itself.

### Hiding, locking and cutting away

To see into a building or a dungeon, or to work on one thing among many:

| Key | Does |
|---|---|
| H | hides the selected objects |
| Shift+H | hides everything else |
| Ctrl+H | shows everything again; once more hides the same objects again |
| L | locks the selected objects: clicks and boxes no longer select them |
| Shift+L | unlocks everything |
| C | cuts away what is above a height; again, puts it back |

![Moonglow with a height cut: the houses are open from above](images/cut.jpg)

**The height cut** begins a little above the selected object, or else above the ground under the mouse, so that roofs are gone and people and doors are whole.
Move it with the slider at the bottom of the view, or with **Alt+wheel**. It cuts through models, and clicks find what you see below it.

**Jump to after its script** (J, also in the right-click menu) shows how things are once a script has run: boulders rolled aside, a gate open, a bridge there.
Select the lever or trigger zone, or just the thing that moves, and press J; the editor looks for the script near it. J again shows the start.
Clicks go through what is shown elsewhere than it is, so that you can work behind it, and you can go on editing. Several scripts can be shown at once.
Where a script asks for something only a running game knows, such as a story flag, the editor takes the answer of a new game and says so. Characters are left out.

The bar at the bottom says how many objects are hidden or locked. Right-click a locked object to unlock it alone. All of this is only in the editor:
it changes nothing in the game, is not saved, and is gone when you close the editor. Delete leaves locked and hidden objects of a group where they are. Objects you pick from a list come back into sight.
Characters are hidden with View > **Characters**, all at once.

Map link zones are yellow and arrivals violet. Trigger zones, camera points and the like cannot be seen in the game.

File > Save picture of the view… saves what the view shows as a PNG picture.

## Selecting and moving objects

Click an object (its model, or its marker) to select it. To move it by hand, use the Move tool (2) and drag.
Esc during a drag puts it back.

- **The arrows** at its middle move it along one line only: red X east and west, green Y north and south, blue Z up and down. The status bar
  says how far. Hold Shift for steps of 1/8 point.
- **The rings** of the Rotate tool (3) turn it about one of the same three lines, by whole degrees; with Shift in steps of 15°.
- **Dragging the object itself**, also by its middle where the arrows meet, moves it across the map. If it stands on the ground it follows the ground, up and down. If it hangs, lies on
  something or is sunk into the ground, it keeps its height. With **What stands on the ground follows it** off, everything keeps its height.
  The arrows and rings never follow the ground.

Characters with a home on this map stand there as they look in the game, and can be selected and dragged like objects; that
changes their home. The section **Characters here** lists them, and a click on one goes there.

The section Selected object takes exact numbers: X and Y (points), Z (object units), and Turn X, Turn Y and Turn Z (degrees about each line; Turn Z is
counter-clockwise seen from above). Type a number and press Enter or Apply, or change it with the arrows beside it, the up and down keys, or
**the mouse wheel over it**. Shift makes small steps, Ctrl large ones. A run of steps in one field is one undo step. Its buttons put the object on the ground, copy it and delete it.

| Key | Does |
|---|---|
| `[` / `]` | turn left / right 15° (Shift: 1°) |
| Page Up / Page Down | raise / lower 16 units (Shift: 2) |
| End | put it on the ground |
| Ctrl+D | copy, one point to the east |
| Ctrl+Shift+D | repeat the selection many times |
| Ctrl+X | cut |
| Ctrl+Shift+V | paste in the same place |
| Delete | delete |
| Ctrl+Z, Ctrl+Y or Ctrl+Shift+Z | undo, redo |
| Esc | clear the selection |

### What an object is and does

A card in the corner of the view says in words what the selected object is and does. It matters most for the invisible
helpers that only the editor shows:

- **Trigger zones and detector zones:** who sets them off, their size, the map they lead to, what the script does on coming in
  and on going out, and which objects they show and hide.
- **Timers and proximity sensors:** when they go off, and the script that runs then.
- **Markers, camera points, monster generators and sound emitters:** what uses them, or what they make.

For other objects it tells what they hold, whether the game hides them and until when, their scripts (the first lines), and
what near them has the same link number. View > **Describe the selected object** turns the card off and on. It makes room while you
measure and while a scene is shown.

### Script lines: what works on what

The button **Script lines** at the left (key **K**) draws straight arrows between objects while you point at them:

- **Orange** arrows go from the object under the mouse to everything its scripts work on: the door a lever opens, the stones a timer
  shows, the markers a thing slides to.
- **Blue** arrows come from every object whose scripts work on it.

With nothing under the mouse, the arrows are those of the selected object, so you can select a lever and then look around. The corner at the bottom right
counts both. A dashed arrow means that the script only looks at the object, for example whether a door is open.

- Every way through a script counts, also those that depend on a story flag.
- The arrows show one step. A lever that starts a timer points to the timer; point at the timer to see what that does.
- A script works only on its own map. When it sends the Avatar to another map, the corner names that map.
- The Avatar has no arrows, as they can be anywhere. Conversations and the game's own program also work on objects; those do not show.
- A thing with scripts but link number 0 never runs them in the game; the corner says so.

**Flags…** in the section Selected object has a tick for each switch an object carries, such as solid, translucent, locked or not drawn.
A tick changes all selected objects and is one undo step.

### Several objects

- Ctrl+click adds an object to the selection or removes it. Ctrl+drag adds every object drawn inside the box.
- Moving, turning, raising, copying and deleting work on all of them as if they were one piece, as one undo step. A turn goes round their middle.
  Only End puts each on the ground by itself.
- The panel's fields show the object picked last. Changing one moves or turns all of them.
- Flags, the link number and properties you set, add or remove go to all of them, except that scenery (fixed) has no link number and no properties.

**Groups** keep objects together. Select them and press **G**, or **Group** in the section Selected object. From then on:

- A click picks the whole group. Click again on one piece to pick it alone.
- Grouping a group with more objects makes one larger group. **Shift+G** or **Take apart** ends it; the objects stay where they are.
- A copy of a whole group is a group too, also when it is pasted.

Groups are only for the editor; the game does not know them. Ctrl+S saves them in `u9editor-groups.json` in the game folder. Making a group
and taking it apart cannot be undone with Ctrl+Z.

- The section Find can [select everything it found](#finding-things).

### Copying, cutting and repeating

- **Ctrl+X** cuts the selection: it copies and deletes it. The ground stays. **Ctrl+V** pastes it where you click.
- **Ctrl+Shift+V** pastes in the same place: exactly where the things were when you copied or cut them, here or on another map. What you
  cut goes back with its own link numbers and scripts the first time.
- **Ctrl+Shift+D** repeats the selection many times. Say how many copies, and how far each is from the last. **Length**, **Depth** and **Height** fill in its
  own size, for a fence, a row of benches or a column. With a turn the step turns too, so the row goes round a bend, or up a spiral stair.
  Press **Repeat** again with other numbers to make the copies anew. Ctrl+Z takes them all away.

### Replacing a type

Edit > **Replace its type…** (Ctrl+R) puts another type in the place of an object: another tree, another wall. Choose which objects:

- the selected ones,
- all of that type on this map,
- or all of that type on all maps. Those maps need not be open.

The button **Replace type…** in the section [Find](#finding-things) does it with everything found.

Each object keeps its place, turn, size, link number, properties and what is inside. Whether it is solid and the like goes with the new type. The window warns
when a tunnel or corridor gets a piece with other open ends, and when the old type is a helper such as a marker.

It is one undo step on each map: Ctrl+Z takes back what was done on the open map. Nothing is saved before Ctrl+S.

## Placing objects

1. Open the section Place. It lists every type with its picture, those already on the map first, with how many there are.
   Type a name or the start of a number to shorten the list, or pick a kind: weapons, containers, doors and so on.
   See [Types without a name](#types-without-a-name) for the groups below them.
2. Double-click a type, or pick it and press Place. **View…** shows it in [the object viewer](#the-object-viewer).
3. Click in the view, once for each object. Esc stops.

**Height** says how high the new object goes:

- **on what you click**: on a table, a roof or a cave floor as well as on the ground;
- **on the ground**, whatever stands there;
- **at the height Z:** always at the height you give, in object units.

People who exist once, such as Iolo, are not in the list, and cannot be copied or pasted: the game puts them on the map
itself, and a second body would mix up saved games. Move their home in **Characters here** instead. Kinds of creature are fine.

The new object copies its flags and model from one of the same type on this map, or else on any other map. **File** sets
which file it goes into: as the map has it, fixed (scenery) or nonfixed (items, characters).

To place walls and floors that fit together, use [Kit building](#kit-building).

### Things on walls

**Back to the wall you click** turns a torch, a sign, a lever, a picture or a banner so that it faces out of the wall, with its middle where you click. The editor
ticks it by itself for things of that kind, and you can tick it for any other. Most things in the game have their back on the same side, and the
editor knows some that have not. Where one still hangs the wrong way round, undo it and pick another turn beside the box.

### Favourites and recent types

The star beside **Place** makes the picked type a favourite. Favourites, with a golden edge, and the last eight types you placed stay above the list as
pictures. Click one to pick it. The Building kit shows the same ones, as far as they are among its pieces.

### Types without a name

The game's files have no name for some 3,700 of its types, most of them parts of buildings and dungeons, statues, plants and effects. The editor has
its own names for the 3,188 of them that have a model, given by looking at each: `cave wall, straight, with floor`, `statue, standing man, red clay`.

They are in groups, at the end of the list of kinds: **Hythloth parts**, **Cave parts**, **Prison parts**, **Castle parts**, **Statues**, **Flowers** and more. Many dungeons share their
pieces, so a piece is in the group of every dungeon that has at least three of it. Typing part of a group's name finds it too: `hythloth tunnel`.

The names are only in the editor. Similar pieces can share a name; the picture and the number tell them apart.

## What objects carry

The sections Properties, Inside and Every object of this type show what is stored with the selected object.

**Link number** (nonfixed objects) is how scripts find an object; several can share one. **Free number** fills in one that
nothing on this map has, and **Set** writes it. An object with a script needs a number other than 0, or the game never runs the
script. (Characters do not.)

**Zone** is the size of a trigger zone in points: width, depth and height. A zone lower than a step or narrower than the
Avatar is easily missed.

**Properties** (nonfixed objects), by the game's own names: Book Number, Quantity, Light Range, Creature Type, Spawn
Percent and so on. Pick one to change it. Each field says what it is for, and a line below tells what the game does with it.
Where the game never reads a property, that is said too.

- **Set** (or Enter) writes the values. **Remove** takes the property off the object.
- **Add a property…** adds one the object does not have. The list starts with the properties
  that others of its type have on this map, and fills in their most common values. An object with more than three
  properties needs a second piece of storage and stays in its 32-point chunk when you move it.

**Inside** shows what a bag, a character or a creature holds; for a bag, in the picture the game opens for it. Nothing can be
put into chests, crates and barrels: opening a chest only lifts its lid, and a broken crate is deleted with what it holds. Drag a thing to another square to move it. To
add one, click a free square, pick the thing in the list below, give the number and press **Put in**. **Take out** removes the
one picked. Pick a thing to see and change its properties, such as the number of coins; **Back to the object** returns.

**The type's values** (from `TYPES.DAT`) apply to every object of the type on every map: hit points, weight (254 can be
pushed but not picked up, 255 cannot be moved), volume, book, model, usecode class (which code in the game runs it) and nine flags. Hold the mouse
over a field or flag to see what it does. The type's name comes from `TYPENAME.FLX`.
**Set type** writes them.

**Book text:** anything with a Book Number (books, plaques, signs, grave markers) shows its title and text. **Set text**
keeps your change, and every object with that number shows it. If the number has no text yet, this makes one; the numbers go up to 4096. Only Western
European (Latin-1) letters work, `` `f1 `` to `` `f5 `` in a text change the font (`` `f4 `` is runes, `` `f5 `` Gargish signs), and `` `p `` starts a new page. To give an object another text,
change its Book Number.

Each of these is one undo step.

## Finding things

In the section Find, type and press Enter. All words must match:

| Type | Finds |
|---|---|
| `telescope`, `orb moons` | words of a type's name |
| `2894` | a type number |
| `#1234` | the object with that id, on this map |
| `link:71` | nonfixed objects with that link number |
| `fixed`, `nonfixed` | objects of that file |
| `model:566` | objects shown with that model |
| `prop:quantity` | objects with that property: part of its name, or its number, as in `prop:0x11` |
| `prop:quantity>5` | those where its first value is above 5; `<` is below, and `=` looks at both values |
| `holds:key`, `holds:573` | containers and characters with such a thing inside, at any depth |
| `script:3197` | objects that run that trigger script |
| `command:1f` | objects with a script that uses that command (its hexadecimal number in the [list of commands](trigger-scripts.md)) |

The **By** menu types the words with a colon for you. Put a name with a space in quotes: `prop:"book number"=12`.

- **This map** or **All maps** sets where to search. The first search of all maps takes a second or two. At most 2,000
  results are listed.
- **Nearby** lists what stands around the selected object, nearest first, or around the middle of the view when nothing is
  selected. Words in the field narrow the list; **Within** sets the distance. The list follows the selection.
- Click a result to select it, or double-click to go there, opening its map if needed.
- **Select all found here** selects the results on this map, to move or delete together.
- **Go to** takes `x, y`, or `map, x, y`.
- **Bookmarks** keep a map, a place and the camera angle. **Add** stores the current view, and a double-click goes back to
  it. The list starts with a few.

## Checking for problems

Map > **Check for problems…** (F8) looks through all maps, with what you have not saved yet, and lists what will not work in the game.
Double-click a line to go there. It looks for:

- **Map changes** that lead to a map or an arrival that does not exist.
- **Scripts** that never run because their object has link number 0.
- **Crowding:** more objects or creatures in one place than the game has room for.
- **Schedules** with faults, such as a highway that does not exist.
- **Objects outside the map.**
- **Open ends** of tunnels and corridors that lead to nothing or just miss another. Only on maps whose scenery you changed. A way in from outside is an open end too, and is right.

Faults that the original game has too are left out. The check knows only these faults, so an empty list does not prove that all works.
It never stops you: File > **Export changes as mod…** runs it too and says how many it found, and you can make the mod all the same.

## What you changed

**Map > What I changed** (F9) compares all maps with the original game, including what you have not saved yet. Double-click an entry to go there; a script opens in its window.

- **New**, **Moved**, **Changed** and **Gone** objects. Moved ones say where they were; changed ones say what is different: turned, flags, link number, properties, contents, or another type.
- **Ground:** each stretch of changed heights, textures and holes, and another water height. Objects that only went up or down with the ground are counted there.
- **Scripts** and other files of the game. For those other files it only says that they differ.
- **New map:** one line for each.

The two lists at the top show one map or one kind only. The editor keeps an original of each file the first time it saves it, and the mod manager does too. Changes made earlier by other tools are not known.

## The object viewer

Game > Object viewer… (F3) shows any type by itself. It opens at the selected object, and **View…** in the sections Place and
Every object of this type opens it at a type.

- **The list** works as in the section Place: type a name or number, or pick a kind.
- **The model:** drag to turn it, Shift+drag or right-drag to move it, use the wheel to zoom, and double-click to reset
  the view.
- **Detail** picks one of the model's levels of detail. The game shows the coarser ones farther away.
- **Texture frame** steps through the pictures of a texture that has several, and **Play** runs them.
- **Animations**, the second tab on the right, lists the game's 857 animations by number and name. At first it shows only those made for
  a body like the model's: others bend it out of shape. The filter takes a number, a part of a name or a body such as `wolf`. Pick one and it plays.
  - Drag the slider to stop at a moment. The marks above it are the events: footsteps (brown), sounds (purple), blows, weapon trails and
    arrows (red), the end (gray) and the place where it goes back to repeat (blue). Point at one to read it.
  - **Moves from its place** carries the model along, as in a jump, a fall or a walk.
  - **Stand still** shows the model without an animation.
  - In the game a fighter may strike with the arms while the legs walk by another animation. Here one moves the whole body.
- **Change**, the third tab, changes the animation picked: see [Changing an animation](#changing-an-animation).
- **Model** shows any model by its number, and the types that have it.
- **Where it is used** counts the type on every map and inside containers, and lists the trigger scripts that name it and
  the properties its objects have. Double-click a map to list its objects in the section Find, or a script to open it.
- **Place** goes to the section Place with the type picked, **Find all** lists its objects on every map, and **Change values…**
  goes to its values in the section Every object of this type.

### Changing an animation

Pick an animation in the tab Animations of the object viewer, then open the tab **Change**. Most buttons work at the moment where the slider stands.

- **Speed**: 200 percent is twice as fast, 50 half as fast. Footsteps, blows and sounds move along.
- **Keep only a part**: put the slider where the part begins and press **From here**, then where it ends and **To here**, then **Cut**.
- **Events**: click one to go to its moment. **Add here** puts in a footstep, a blow or a sound, **Move here** moves the one picked, **Remove** takes it away.
- **Repeat from here**: at its end the animation goes back to this moment, and goes on so.
- **Another movement in its place**: type the number of another animation and press **Take it**. For a movement of your own, use **To Blender…** and **From Blender…**
  ([Animations in Blender](#animations-in-blender)).
- **As the game has it** takes back everything, also what was saved.

Everyone who uses the animation gets the change. Ctrl+Z and Ctrl+S work in this window too. The game decides which animation is played when. It also has walking speeds
of its own: a walk made faster moves the legs faster, and the Avatar gets no further.

## Ready-made set-ups

**Map > Ready-made set-ups** makes ten things that otherwise take several objects, link numbers and scripts. Pick one in the list at the left. Its page says what to select or which places to
click in the view, and shows what is selected now; **Make it** works once that is enough. Ctrl+Z takes a whole set-up back.

- **Lever and door**: a lever, button or switch opens a door or a gate, and shuts it at the next pull. Select the lever and the door (Ctrl+click adds one). **Lock the door** keeps
  it shut to the hand, so that only the lever opens it. A lever that runs a script already is refused, and so are doors with different link numbers. A door that has a
  link number keeps it: the lever then works every door of that kind with that number within its reach. At most 40 points between them.
- **Lift**: a platform that carries the Avatar between two places, up, down or along. Press **From** and click the ground, then **To** and click where it is to go. To go
  straight up, leave **To** and give the height in **Higher by**. It goes when someone steps on it, as most of the game's own do, at each use of a lever you select, or
  all the time. At most 30 points, and nothing solid may be in its way: it stops there.
- **Sliding things**: select a boulder, a part of a wall or up to twelve things, and a lever. They slide to the place you click and back at the next use. At most ten points.
- **Coming and going**: select stones, platforms or a bridge in parts. Every second one is away in turn, along the row, or all go and come together.
- **Shooter**: arrows or fireballs from one place into another, as long as the Avatar is there. Aimed at the Avatar they mostly hit; aimed at the middle of the place, one
  can dodge them. Put a statue, or a hole in the wall, where they come from. At most 16 points.
- **Trap**: a place that hurts on coming in, and again as long as the Avatar stays. Nothing of it shows, so put spikes, a fire or an odd floor there.
- **Fountain**: gives a fifth of the full health or mana when the Avatar uses it, or poison.
- **Text on pick-up**: write the text; it opens when the Avatar picks the thing up, and the game stands still until it is closed.
- **There and back**: press **First place** and click the ground, then **Second place** and click there. The second may be on another map: open it in between. Whoever
  walks into one place comes out three points beside the other. On two maps each has its own undo.
- **Only indoors**: select the furniture together with the house or room round it. A zone of that size shows the furniture when the Avatar comes in and hides it when the
  Avatar leaves, as the game does in its own houses. Scenery, people, doors, locked chests and things with a link number are left as they are.

Scripts cannot reach scenery. What is to slide, or to come and go, is therefore made again as a loose thing in the same place; that is part of the same undo step. A
lever can also be a button, a switch or a pressure plate, and several can work the same lift or the same sliding things.

[Script lines](#script-lines-what-works-on-what) (K) show what was wired to what.

The scripts made here are ordinary ones: [Trigger scripts](#trigger-scripts) shows and changes them.

## Keys and locks

**Map > Keys and locks** lists what is locked and which keys there are, on this map or on all, with those in chests and carried by people. Each line says what fits: a key
opens what has its link number, whatever its colour and whatever map it lies on. A key without a number opens what is locked without one.

- **Go there** (or a double-click) goes to it; **Go to what fits** goes to its key, or to what the key opens, and to the next one when pressed again.
- **Locked, and no key found** is no list of faults: a conversation may give the key, or a lever open the door. When a script with the same number opens doors, the line says so.

To lock something: press **At a place** and click where the key is to lie, or select a bag or a person and press **In the selected one**. Then select the door or chest, both
halves of a double door together, and press **Lock it and make the key**. A link number that is there is kept, since scripts may use it; otherwise one is taken that no
other key or lock has. Ctrl+Z takes both back. The Avatar has only to carry the key when opening the door, and it is used up.

A door placed anew is not locked, even when the one it copies is.

## Quests and story flags

The game remembers the story in flags: numbers that a script or a conversation sets, and others ask for. **Game > Quests and story flags** lists them with their names, and
in how many places each is set and asked. It reads the scripts of all maps and, if the Linux port is there to take them out of the game, all conversations (with the changes
of the text mod picked under Conversations).

Pick a flag at the left to see what uses it. **Everything**, **People**, **Things and places** and **Items** choose what is listed: people with all they set and ask for, and
items that are given, taken or asked for in the same step or script. A double-click, or **Go there**, goes to the object, or opens the conversation at that line.

A quest is a name for some flags and what belongs to them. The editor keeps your quests for itself, for each game folder on its own; nothing of them goes into the game.

- **New quest**, then its name. Pick a flag and press **Put into the quest**. Under **Often together with** stand up to six flags that are used in the same places as that one;
  **Put these in too** takes them along.
- With no flag picked (**Whole quest**), the list at the right shows everything of the quest. **Add the selected object** adds a person, a thing or a place that uses none of its
  flags; it is found again by its type and place.
- **New flag** finds one for your own story: between 481 and 511, where scripts can still reach it, with no name and no use in any script or conversation. Type a name and
  press **Name it**; scripts then say `global[THAT_NAME] = 1`.

The program itself uses flags too, in spells and special scenes. Those places are not found here, so "no script and no conversation uses it" does not mean that a flag of the
game is free. To see what a person says in a certain state of the story, see **Try it** under [Conversations](#conversations).

## Shops

**Game > Shops** shows what each merchant sells and buys, and for how much. Pick a merchant at the left; one who sells and buys has a list for each, and a few have another list
after something has happened in the story. To a merchant who buys, the Avatar can sell only what is on that list.

- Pick a thing to change its **Name** and **Gold**, then press **Apply**. The name is only what the list shows; the number in brackets says what it really is.
- **Take out** removes it, **Up** and **Down** move it. **Change all prices** makes every price so many percent of what it is.
- At the right, find something else and press **Add to the list**. It starts with the middle price of the other merchants, or 10. Only what fits into a backpack is offered.

The game reads at most 100 things of a list, never runs out of them, and nobody can carry more than 9999 gold. A name much longer than 24 letters runs into the price. Ctrl+Z
takes a change back, and Ctrl+S saves the lists with the maps. They work in the original game.

**New list** makes one with a number of its own. Somebody must open it, and only a conversation for the Linux port can be told to: `open buying list N` sells from it,
`open selling list N` buys by it.

## Map links

The section Map links lists the doors, caves and teleports to other maps. A link is an invisible zone on this map; its script
sends the Avatar to the object with a certain link number on another map.

- Click a link in the list to see its zone, or double-click to go where it leads. Clicking a yellow zone in the view also
  selects its link.
- **Retarget selected** sends the link to the map and link number in the fields. The zone gets a script of its own, since
  many shipped scripts serve several zones. It leads to the arrival itself: a few shipped links keep the Avatar's distance
  from a second marker, which the new place does not have.
- **Free link** fills in a number that is not used on the destination map.
- **New link at point** makes a zone at the ground point you clicked, leading to the map and link in the fields.
- **New arrival at point** puts an arrival with the link number in the field at the clicked point of this map.

An arrival can have a script of its own: the script A of its first OO Trigger runs when the Avatar lands there. It can start a scene or set a
flag without a zone.

To join two maps:

1. On the map to leave from, type the other map's number in To map and press **Free link**.
2. Click the ground where the entrance is and press **New link at point**.
3. Open the other map, click where the Avatar should arrive and press **New arrival at point**, with the same link number in
   the field.
4. For the way back, do the same in the other direction. Leave some room between a zone and an arrival.

### All map links in one picture

**Map > All map links** draws every map as a box and the ways between them as lines, with the map that has the most neighbours in the middle. Arrows show the direction. A red broken line
has a way that arrives nowhere, because no arrival has its link number. What you have not saved yet counts; **Read again** takes in what you changed since.

- Click a map: its lines turn blue, and the list shows each way out, in and within the map. Double-click a way to go to its zone; **Go to its end** shows
  where it arrives. Double-click a map to open it.
- **Also maps no way leads to** adds maps that only lead out: in the original game mostly old copies of Britannia. The open map and the one a new game starts on are always there.

The lines are the zones with a script that changes the map. Ways the game's own program takes, such as the spell Recall, are not drawn.

## New maps

Map > New map… makes a flat, empty map. Give it a name and a size, and choose the height and texture of its ground and the
height of the water. The number is one the game does not use: scripts and links name a map by it. The files are written at
once and the map opens. Its size cannot be changed later. **Sounds echo as in a dungeon** is ticked with Underground; untick it for a
place without echo.

- To get there in the game, make a [map link](#map-links) to it, or let a new game start there (below).
- **Export changes as mod** puts new maps into the mod in whole.
- To take a map away, delete its three files: `static/terrain.N`, `static/fixed.N` and `runtime/nonfixed.N`.

### Where a new game starts

Game > Where a new game starts… lets new games begin in the middle of the view, at the time of day you give. **As the game
came** undoes it. Saved games go on as before. **Play from the start** in the Play menu tries it.

- The fortune teller who gives the Avatar attributes and things is on map 14. On other maps the Avatar starts without them,
  so put what is needed near the start. That goes for clothes too: a zone with the script `avatar.wear_armor(1)` gives leather
  armour.
- The opening film still plays when the game starts by itself with no saved game; New Game in the menu does not play it.
- If the game folder has a file `static/u9game0.sav`, New Game in the menu loads that and passes over the start and things set
  here. The game as sold has none.
- The start reaches players through a mod, for the original program (version 1.19f). The Linux port's rebuilt program
  cannot use it yet; only **Play from the start** gets there in it too, after a moment in the Avatar's house. A text mod
  already names the start, so it will work once the port knows these settings.

### What the Avatar starts with

Game > What the Avatar starts with… gives the Avatar things at the start of a new game. They also decide which parts of the
game's display there are: without a backpack, belt, compass, journal or spellbook its picture is missing on the screen. Tick
those, and add other things with a number, such as gold or arrows. With nothing chosen the game is as it came.

This works in the original program (version 1.19f), under Wine too, and in the Linux port. It reaches players through a mod;
a text mod cannot carry it. Saved games are not changed.

## Terrain

Turn the brush on (B, tool 5, or Brush in the section Terrain) and drag with the left button. A right drag still turns the
view. Esc or B turns it off.

| Tool | Does |
|---|---|
| Raise, Lower | moves the ground up or down for as long as the button is down |
| Smooth | evens out the ground |
| Flatten | brings the ground to the height in Flatten to or, if that is empty, to the height where the stroke starts |
| Roughen | adds smooth bumps |
| Paint texture | paints with the texture and frame in the fields |
| Cut holes, Fill holes | opens the ground, for cellars and cave mouths, or closes it |

Each tool is a button with a picture; its tooltip has the name.

- **Radius** is in points; Shift+wheel, or `[` and `]`, change it. **Strength** is how fast the height tools work; Ctrl+wheel
  changes it.
- The **eyedropper** (its button, or Ctrl+click at any time) takes the texture from the ground, or with Flatten the height.
- The pictures are all ground textures of the game: first those on this map, then the others, most used first. Click one to
  paint with it. Its tooltip says which textures it blends into. A new map or a small one can use any of them.
- **Blend edges** gives the rim of what you paint the map's own transition pictures. A map without
  any, such as a new one, uses those of Britannia. Where the game has no transition between two textures, the edge stays hard:
  between sand and grass, for example, paint a strip of dirt.
- **Random quarter turns** hides the repeating pattern.
- **Objects follow the ground:** objects on the ground go up and down with it. That means those from 64 units below the
  ground to 16 above it; things on tables and floors stay where they are.
- **Water height** sets the map's sea level, in the same heights as the status bar shows. Enter or Set writes it.

A stroke and the objects that followed it are one undo step.

## Scattering trees, rocks and grass

The section Scatter strews objects over the ground with a brush:

1. Pick a kind, such as Trees, Rocks, Flowers or Bushes and grass, and click the types you want in the list. Their pictures appear at the top; a click there takes one out.
   **Add the selected** takes the types of objects selected on the map.
2. Press **Scatter** and drag over the ground. The types come mixed, each equally often.
3. **Ctrl+drag** takes these same types away again, wherever they came from. Esc stops. One Ctrl+Z undoes a whole stroke.

| Setting | What it does |
|---|---|
| Radius | the size of the circle; `[` and `]` or Shift+wheel change it too |
| Apart | the least distance between two of them. Going over a place again fills only what room is left |
| Steepest | none stands on ground steeper than this |
| Random turn | each is turned another way |
| Not in water | none below the water level |
| Not in other things | half a point away from houses, walls, rocks and anything else there. Under the crown of a tree there is room |
| Only on this ground | stays on the ground texture where the drag began, so that paths stay free |

Every object costs the game something. After a dense forest, look at **Map > Check for problems**.

## Fit by faces

The tool **Fit by faces** (key **T**, or its button at the left) moves an object until one of its faces fits a face of another. A row of walls put down anyhow
becomes straight and closed this way.

1. Press **T** and pick a way:
   - **Meet: end to end**: the two faces touch.
   - **In line: one plane**: both faces lie in one plane, such as the fronts of two walls.
2. Click the object that is to move. The face it takes is orange.
3. Move the mouse to the object that stays. Its face is blue, and the first object already shows where it would go. Click.

For a wall that follows another, use **Meet** first and **In line** after it. Each is one undo step.

- It moves only towards or away from the face, so what was right along the face stays right. It never rises or sinks when the faces are upright.
- **Meet** takes the nearer end of a long object, wherever you click on it, and the nearest edge of a floor. Hold **Shift** to take exactly the face under the mouse.
- A dashed face is a side of the box round the model: that end of the model is broken or open and has no flat face.
- **Turn it to fit** turns it about the upright so that the faces are parallel. Without it, faces that are not parallel are refused.
- **Distance** leaves a gap in object units (128 are one point). Below 0 they overlap.
- Groups move as one, and so does the whole selection when you click one of its objects.
- **Each selected object by itself** (with In line, when several are selected): one click on a wall, and the long side of each selected object goes into its plane.

Backspace takes the first click back. Esc stops.

## Prefabs

A prefab is a group of objects with the ground under it, copied to paste elsewhere, on this map or another.

1. Select the objects and press **Ctrl+C**. The section Prefabs sets how much ground round them is copied too (3 points, unless
   you change it).
2. Open another map if you like, and press **Ctrl+V**. An outline follows the mouse. Its orange side is north as copied,
   the inner line is the margin.
3. `[` and `]` turn it a quarter. A click pastes it, another click pastes it again, and Esc stops.

Objects are copied whole: with their properties, what containers hold, and what monster generators need. Each paste is one
undo step.

The game shows what is inside many buildings only while the Avatar is there: a detector zone (type 5608) shows and hides
the objects with its link number. Copy the zone too and the copy does the same. Without it the copied things always show.

The settings in the section Prefabs:

- **Ground:** leave the ground as it is, paste the heights, or heights and textures. **Fit its heights** raises or lowers
  the pasted ground as a whole to meet the ground there. **Blend its edge** fades it in across the margin.
- **Without ground: objects keep their height above it.** Turn this off for a building, so that all its parts move by the
  same amount.
- **New link numbers** gives the objects links that nothing on the map uses, keeping their distances from each other, so
  scripts still find the right things. Numbers that are free already stay. Some script commands only have room for small
  numbers (`glide_to` and `push_to`: up to 255); the editor tells you which ones still name the old number.
- **Own copies of their scripts:** changing the copy's scripts then leaves the originals alone.
- **Delete the objects already in its area** clears the place first, but not the margin.

**The library** keeps prefabs as `.u9prefab` files in the settings folder. **Save** stores what is copied. **Paste this
one** and **Delete** (press it twice) act on the prefab picked in the list, and **Open folder** shows the files.

### Houses of the game

**Map > Houses of the game** shows the buildings of the game's maps, each with its walls, upper floors, roof, doors and stairs put together. The size is in points.

1. Pick a house. **Show where it stands** goes there; each press goes to the next place.
2. Leave **With its furniture** on to get what is inside as well, with the zone that shows small things only to who is indoors. People are never copied.
3. Press **Place it…** and click on the map. The house keeps its shape on a slope, so make the ground level first. Click again for another one; Esc ends it. Turn it as any [prefab](#prefabs); of the settings there only **Own copies of their scripts** and **Delete the objects already in its area** count for a house.

The list "Walls, floors and walkways" has what is no building by itself: city walls, gates, terraces.

**Parts for the selected one** is for a house of your own. Select its walls, a floor or a roof in the view. The tab then shows what stands with this model on the game's maps.
"Made for it" means that both have exactly the same place, as parts of one house have. "5 of 5 times" says how many of these houses have it. Pick one or more and press
**Put the picked ones there**: they come at the right height and turn. **Those it nearly always has** takes what at least three in four of them have. What is there already is pale.

Both come from the files of the open game folder as they were when the window was first opened. A few houses on the makers' test maps have parts without a texture, and show them in pink.

## Highways

Characters travel between places along highways: chains of points, each with a marker on the map. A character's daily
schedule names the two ends, and the game walks the character from point to point. While the section Highways is open, the view
shows the points and the lines between them: orange for points on a highway, grey for the others.

**The list** has the map's highways, with their number of points, their cost and who travels along them. To shorten it, type
a point's number or a character's name above it. The highway you pick turns blue in the view, with its points numbered in
order. Double-click it, or one of its points, to go there.

| To | Do this |
|---|---|
| Move a point | Click it in the view, then drag it with the Move tool (2). Its marker and all its highways follow. |
| Make a highway | Press **New highway…**, then click its points in order: existing points, or the ground for new ones. **Enter** makes the highway (as does the button, now called **Finish**), **Backspace** removes the last point, **Esc** stops. |
| Add a point to a highway | Pick the point before it in the list, press **Insert after…** and click in the view. |
| Take a point out of a highway | Pick it in the list and press **Take out**. The point itself stays on the map. |
| Make or delete a single point | Use **New point…** and **Delete point**. A point cannot be deleted while a highway or a schedule uses it. |

- A highway goes one way. **And the way back** makes a second one with the same points in reverse.
- The first and last points cannot be taken out, because schedules ask for a highway by its ends. To send travellers another
  way, change the points of their highway.
- Nobody uses a new highway until a schedule sends them along it: see [Characters and schedules](#characters-and-schedules).
- The cost is the length of the highway. The game divides it by the time a schedule allows to get the speed of characters
  who are far from the Avatar; near the Avatar they go at their normal pace. The editor works it out again for each highway
  you change.
- A highway cannot end where it starts: the game ends such a trip at the first point. Make two highways, there and back.
- If you delete a point's marker as an object, the point stays in the network, at its old place.

## What the ground does

**View > What the Avatar slides on, in red** tints everything steeper than 48 degrees: ground, roofs, rocks. The Avatar
cannot climb it and slides down when they land on it. While it is on, the status bar tells the slope of the ground under the mouse.

- Faces steeper than 80 degrees are walls and stay as they are.
- Where a flatter surface at the same height is also under the Avatar's feet, that one counts. A narrow red strip may
  therefore hold them.
- Only things that are solid in the game are tinted. Characters are left out.

**View > Ground colours > Colour by footstep sound** shows what steps on the ground sound like, with a list of the colours at the bottom
left. The ground's texture alone decides it, so painting another texture changes the sound. **Textures** beside it goes back.

- *Silent* textures make no sound at all.
- On an object, such as a floor or a bridge, the object decides. The status bar tells it for the one under the mouse.
- Water over the feet always sounds like water.
- The Avatar leaves footprints on dirt, mud, sand and snow.

Nothing else follows from the ground's texture. Lava and swamp hurt because of the liquid in them, which comes from Water
objects, not because of the ground painted there.

**The deep sea of Britannia.** On map 9 only, water more than 800 units deep takes the breath of a swimmer even at the surface: slowly down
to 1410 units, in 30 seconds at 1500, in 5 at 2000, and then 20 health at every picture. It makes a border that needs no wall. The bar at the
bottom says "deep sea" where the mouse is over such water.

**Too much in one place.** The editor warns when 8 x 8 points hold more than 1,800 objects or when more than 159 creatures and generators are
close together: the game has no room for more.

## Measuring jumps and runs

The Measure tool answers two questions about two places, A and B: can the Avatar jump from A to B, and how long does
running there take? Press M or the arc at the bottom of the tool bar, click A, then click B. The next click starts again.
Backspace takes the last click back, and Esc or M puts the measuring away. Another tool (1 to 5) leaves the last
measurement in view until you press Close or Esc. After an edit the same two places are measured again.

| Line | What it is |
|---|---|
| Orange | the jump: at most 360 units across and 160 up |
| Blue | the jump with the Legs of Sentri on: at most 540 across and 200 up. No other item changes how far the Avatar jumps. On maps 40 and 58 the Levitation Boots turn the jump key into hovering. |
| Yellow | the run along the ground, 219 units a second, up and down slopes as fast as on the level |

A line of a jump follows the Avatar's body as the game draws it. The body crouches before and after, so the line dips below
the ground there. A place counts as reached when the jump ends within 32 units of it.

The line ends where the jump ends. When B is out of reach the Avatar still jumps, as far as they can that way. A
jump may also hit something, slide off ground too steep to stand on, fall more than 120 units or land in water. The panel
says which.

The Avatar cannot stand right at the foot of a wall. A place clicked there moves to the nearest one with room.

A run goes in a straight line. Red crosses mark what stops the Avatar on it: a wall or a step higher than 40 units, a slope
over 48 degrees or a drop; also water so deep that the Avatar swims, which is slower but does not stop them. The time then counts as if they were not there, so the real way takes longer.

**What it does not know:**

- Characters are left out, because they move about.
- Doors count as they stand on the map, open or closed.
- Scripts can move things or stop the Avatar. Furniture that appears as the Avatar walks into a building does count.
- A step sideways of the line can make the difference, as the Avatar slips round small things in the game.

The command line has the same as `u9 way`.

## Examples

The **Examples** menu has finished things to look at.

### Lantern Isle

[Lantern Isle](https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia/tree/main/samples/lantern-isle) is a small finished
adventure to take apart: an island with a lighthouse, a cave behind two boulders, three characters with their own days and
conversations, and a scene. Its [readme](https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia/tree/main/samples/lantern-isle)
says how each part is made: a lever that moves boulders, a text that opens when a thing is picked up, stones that come and go.

1. Choose **Open Lantern Isle…** in the Examples menu. The editor copies your game without its films and its own maps and
   characters, builds the island into the
   copy and opens it. Your own game folder and its saved games stay as they are.
2. Look round, change what you like, and save. **Play from the start** in the Play menu plays it. The conversations need the
   Linux port. The Avatar starts with backpack, belt, compass, journal and spellbook.
3. The same entry, now **Back to my game…**, goes back to your game or makes the island anew.

The copy starts from the original files, without the changes you saved in the editor; mods applied with the mod manager stay
in it. The entry names its folder, which can be deleted when you no longer want it. `u9 sample <a copy of your game folder>`
builds the same into a folder of your choice.

### Creature fights

**Set up a fight…** lets creatures fight each other in the game while the Avatar looks on. It needs Linux and the Linux port.

- **A single fight**: choose two different creatures (the editor cannot tell two of one kind apart), and 1 to 5 of each. Of
  the dragons only one fits on a side. The game stays open after the fight.
- **A tournament**: tick who takes part. In a **knockout** the loser is out; in **everybody against everybody** each pair meets
  once and an undecided fight gives both half a point. Each fight is a new start of the game, and the window goes on to the next
  one by itself. **Stop** ends it.
- A side loses when its last creature falls. What a creature calls up in the fight does not count for its side. A creature
  that has fallen stays beaten, also a skeleton that puts itself together again.
- On your own maps, creatures with the same link number help each other when one is attacked: give a group one unused number.
- When the time is up the fight is undecided. In a knockout the one with more of its health left then goes on; if both have the
  same, it is drawn by lot. Some creatures hardly ever hit; the list says which.
- The creatures leave the Avatar alone, and the Avatar cannot be hurt. It lies in front of
  the fight, so that you see over it; a movement key gets it up and lets you walk round. Stay near, though: dragons
  stop fighting when the Avatar is far away.
- The number behind a name is its strength as measured in 20,000 fights in the original game, 1000 being average.
- Changes you saved in the [Combat balance](#combat-balance) window count, so a fight also tries those out.

The arena is made for each fight in a folder of its own, so nothing is added to your game.

## Characters and schedules

Game > Characters and schedules (Ctrl+N) shows who the characters are, where they live and what they do through the day. It
opens at the character you have selected. On the left are the characters with their number of schedules, in the middle the
character's name, home, schedules and the entries of the one you pick, on the right the form for an entry.

**Name.** Type another one and press **Rename**. The game finds a character's spoken lines by name and text, so the
shipped lines of a renamed character lose their voices and any changed wording.

**Home** is where a new game puts the character. **Home here** moves it to the selected object, or to the middle of the view
when nothing is selected. A schedule may send the character elsewhere at once: look at its first entries. Creatures such
as bandits have no home; place them on the maps as objects.

### Schedules

A character starts with schedule 1 and does its entries in order. After the last, they begin again. Another schedule
takes over when an entry or a trigger script (`npc[12].schedule = 3`) says so.

| To | Do this |
|---|---|
| Add an entry | Fill in the form and press **Add**. It comes after the entry you picked, or at the end. |
| Change an entry | Pick it, change the form, press **Change**. |
| Send someone along a highway | Choose **Walk a highway** and pick it in the second list: this map's come first. **From main window** takes the one picked in the section Highways. |
| Put someone somewhere at once | Choose **Be at a point** and pick a highway point. **From main window** takes the point selected in the view. |
| Give a character a day | Give the first entry of each part of the day a time in **Starts at**, in the order of the day. |

**An example.** A shopkeeper's day: *walk* from home to the shop, starting at 7:00; *keep shop*, no seconds; *walk* back,
starting at 20:00; *sleep in a bed*, no seconds.

- **A schedule always starts at its first entry**, also when a script starts it or it begins again. If the time of that entry
  does not hold, the character waits and does their Default Activity, even when a later entry fits. So put first what holds
  at 6:00, when a new game starts, or at the hour in which a script starts the schedule.
- When an entry's time comes, the character breaks off what they are doing and goes on there. If they reach it outside its
  time, they wait and do their Default Activity (a field of the object).
- An activity without seconds lasts until the next entry with a time. If no such entry follows, nothing after it happens.
- Activities need their things nearby: a bed, chair or book within 2.5 points, the next patrol marker within 10. Send the
  character there first.
- A walk starts at the highway's first point. The character should be there already.
- Red lines under the entries say what will not work, such as a highway that does not exist. Some of the game's own schedules
  have such faults.
- Only characters with a home and a number below 352 have schedules. Creature templates have none: their copies do the
  Default Activity of the placed object. A schedule holds 31 entries.
- Changes are undo steps of the open map, and Ctrl+S saves them. Try them in a new game.

[What NPCs do through the day](mechanics/npc-schedules.md) lists the activities and explains how the game runs a schedule.

## Kit building

The original dungeons are built from sets of reused pieces, each section on a grid turned its own way. The section Building kit builds
the same way. [How the original maps are built](level-kits.md) has the details.

**Pieces of** picks the map whose pieces you use; you can build with them on any map. The list shows the most used pieces
first, with pictures and sizes. Below it you see where that map puts other pieces beside the one you pick.

| Button | How |
|---|---|
| Place | The piece follows the mouse and snaps to pieces already there. Click to put it down. |
| Draw wall | Click along the wall. |
| Fill floor | Pick a floor tile, then click the corners of the area. |
| Room | Drag a rectangle: a closed room. See [Rooms](#rooms). |
| Show one | Goes to a piece of this type on the map. |

For walls and floors a preview shows what will be built. **Enter** builds, **Backspace** removes the last point,
**Esc** cancels. Each is one undo step.

- **Snap to pieces** puts a piece where the source map would put it, or else on the grid of the piece beside it.
- **Turns** sets the step of `[` and `]` and of a wall's corners: free, 15°, 45° or 90°.
- **Build height** gives the mouse a level plane to land on. Use it in dungeons, where the terrain is far below the floors,
  and to build in empty space. Enter sets it. Empty means whatever is under the mouse, and **Take** fills in the selected
  object's height.
- **Wall pattern** lists the types a wall repeats. Picking a piece fills it in. The **Corner** piece goes at each turn, and
  **Room floor** is the tile of rooms made with **Rooms of** set to "the wall pattern (three clicks)". For the dungeon Shame these are 666, 664 and 663.
- **Other face out:** pieces are one-sided. The game draws only the side meant to be seen; the editor draws both. Room turns
  its walls to face inwards. For a wall drawn by hand, switch on View > **As the game draws it**, and use this if the wall is gone.

While this section is open, dragging a piece with the Move tool snaps it too.

### Rooms

![A room seen into from above, with a doorway, a corridor and the offer of a room behind it](images/rooms.jpg)

The Room tool paints rooms on a grid of squares and keeps them closed: it picks and turns the walls, pillars, floor and ceiling.

1. Choose the kind of wall in **Rooms of**, for example brick, mossy brick or cave. Press **Room**.
2. Drag a rectangle. The view switches to View > **As the game draws it**, so you look into the room from above.
3. Drag from a square of the room to add more squares. **Ctrl+drag** takes squares away. Walls and pillars follow.
4. Press Esc when the shape is right.

| While painting | What it does |
|---|---|
| Drag outside every room | starts a new room |
| Freehand (tick box) | paints only the squares the mouse passes, not a rectangle |
| `[` and `]` | turn the grid of the next room |
| Ctrl+Z | takes one stroke back |

**Doorways and windows:** click a wall. The panel shows the walls, doorways and windows of its kind. Point to try one, click to put it there.

**Corridors:** a doorway has an arrow like any open end. Click it to go on with a corridor or tunnel. At the end of a corridor:

- **Start a room here…** lists the doorways that fit this end. Pick one, and a small room stands behind it, at the corridor's angle.
  Paint on from there.
- A corridor that ends at the back of a plain wall turns that wall into a doorway. Delete the corridor and the wall closes again.
- When a corridor nearly meets a room, the panel says by how much it misses. **Bring that room here** moves the room, with all
  that is joined to it and stands in it, until they meet.

**Levels:** click a floor and pick one with a hole in the floor or the ceiling. Then **Make the room below** or **Make the room above**
makes the room it leads to, at the height where the two shafts touch. Brick, mossy brick and cave have such holes.

Good to know:

- A doorway needs a wall at least two squares long.
- Leave one square free between two rooms side by side.
- A piece you move, exchange or delete by hand stays as you left it when you paint on. So does a locked one, and what takes the place of a hidden piece is hidden too.
- Rooms are remembered in `u9editor-rooms.json` in the game folder. The game does not read it. Without it the pieces stay, but the
  tool no longer knows them as a room.
- Right-click a piece > **Select the whole room** selects all its pieces. They move, turn, copy and delete as one.

### Joining tunnels and corridors

![A ring of cave tunnels about to be closed by a bend picked from the panel](images/join.jpg)

Tunnels and corridors fit end to end. While the section Building kit is open, each end that leads nowhere has an arrow, in the
3D view and on the top-down map: red when the way is free, grey when something stands there. To start on an empty map, place a
first piece from the list.

1. Click an arrow. A panel opens with every piece that fits, seen from above and turned as it would stand. The green line is
   where it joins, and red arrows are its other ends.
2. Point at a picture to see the piece in the map.
3. Click to place it. The panel goes on at the new piece's next end, so a tunnel takes one click a piece.

| Key | What it does |
|---|---|
| Tab | the same piece by its next end, or else the next piece |
| Enter | places the piece shown |
| Ctrl+Z | takes the last piece out and goes back to the end before |
| Esc | closes the panel |

- **The order:** pieces that close a loop come first and say "loop". Then come those the original maps put at such an end, with
  how often (×22). Dead ends are last.
- **Pieces of** also lists named groups after the maps, such as Cave parts. Tick **Any piece that fits** to choose from the whole game.
- **An orange outline** means the piece would stand in another one. You can still place it.
- The status bar says when a loop closes, or by how much an end misses another.
- With a **Build height** set, only the ends near that height have arrows.
- Untick **Open ends** to hide the arrows.

**Several pieces at once.** A stretch of tunnel or a whole room joins in the same way, at any turn. Its open ends are those that nothing of its own meets. The panel offers, when they have an end of this size:

- **Move the selected objects here**, first in the list, when two or more are selected. The group leaves its old place.
- **What was copied** with Ctrl+C. It stays offered, so a section can go on and on with a click each time.
- **From the prefab library**, after the single pieces; the button at the top goes there. So a ready room is a prefab you saved once.

In their pictures, seen from above, the green line is the end that meets and red arrows show those that stay open. A prefab takes the settings of the section
Prefabs for scripts and links. Its ground comes along only when it is turned by a quarter, a half or not at all, because ground cannot turn in between; the status bar says
when it was left out. Objects already on the map keep their places.

Turned pieces go 3 units into each other, as in the original maps; otherwise you could see out through the join.

## Scenes

A scene is a chain of camera moves that trigger scripts start, such as the opening in the Avatar's house (map 14).
The section Scenes lists the scenes of the map: the number, who takes part (or what starts the scene), the link number of what
starts it, and the length. Click one to see where it starts; double-click to go there.

To find one among many (Britannia has 131), type in the field above the list. All words must match:

- part of a name, of who takes part or of what starts the scene, such as `lever`;
- a number: the scene's own, a link number, or a script. `#12` finds only scene 12.

Tick **Within … points** for only the scenes near the middle of the view, nearest first. A scene counts as near if it starts
there or its camera looks there. The list follows the camera.

**Its name** gives the picked scene a name of your own; Enter sets it. Names are kept in `scene-names.json` in the editor's
settings folder, so they are the same for every copy of the game and go into no mod.

**Play** runs the scene in the view; press it again to stop and put the view back. The slider goes to any moment.
**Voices** and **Sounds** turn the sound on and off; on Linux, sound needs `pw-play`, `paplay` or `aplay`. The text below
them says who takes part and what is not shown.

Playing never changes the map. An edit ends the scene.

### Camera moves

Click a move to look from its camera point. Then:

- Set **Seconds** (in halves), **Glide** (off: a cut), **Straight** (even speed; off: eases in and out) and **Back**
  (returns to the view before the scene). **Script 1** and **script 2** run a script of the camera point when the time is
  up; this is how one move leads to the next. **Set move** writes all of these.
- **Point from view** moves the camera point to where you are looking from now. **Look from point** does the reverse.
- **Script** shows the script that makes the move, in the [trigger language](trigger-language.md). **Apply script** writes
  it back, and **Script editor** opens it in the [script window](#trigger-scripts).

A change to a script affects every object that runs it.

### Characters

**Characters** lists what the scripts tell characters to do and say, in order of time. Click an entry to see that moment.

1. Set the second (**Now** takes the slider's), who acts, and what they do: a gesture, walk to, turn to, say or pray.
2. For a walk or a turn, first click the ground where it should go, or select an object that has a link number. A character
   can also turn to the Avatar or to another character.
3. **Add** makes a new entry, **Set** changes the selected one, and **Remove** takes it out.

Limits:

- The preview shows walks as a straight line. In the game characters go round what is in the way, so the walk can take longer:
  choose a clear way if the time matters.
- A character can only say the talks the game has for scripts.
- The scene must last long enough. If it does not, make its last camera move longer first.
- After a gesture, a turn or a walk over several markers a character goes back to the daily schedule and may walk away. After
  a walk to one marker or a prayer they stay until something else is asked: **Go back to the schedule** ends it. While they stand at that marker, its script SF
  Trigger A runs again and again.
- For an entry of the original game, Set and Remove change its script for every object that runs it. Entries you add have
  scripts of their own.

### Making a scene

Open **Make scenes**:

1. Click the ground where the Avatar will walk to start the scene, and turn the view to what the camera should show first.
2. **New scene here** puts a trigger zone at that ground point and a camera point at the view.
3. Move the view and press **Add move from view**, once for each move. The seconds, Glide and Straight come from the
   fields above.

**Orbit the selected object** makes a scene that circles an object: set the radius (points), the height above its middle
(object units), the number of camera points and the seconds for a lap. With the object still selected, click the ground
where the trigger zone should go, then press the button.

New scenes use new scripts and objects, so the game's own stay as they are.

### What differs from the game

- **Doors open wider in the game.** In the editor, a door that a scene opens stops at a quarter turn (90 degrees). In the
  game it keeps turning until it hits a wall or something else: between 89 and 175 degrees for the doors measured. When it
  starts, which way it turns and how fast are the same, and doors shut as in the game. If a scene's camera looks at an
  open door, or something stands behind one, check it in the game as well.
- **Prayers:** the game takes one of three by chance; the editor always shows the first.
- **Lifts that already run** (flag 0x4000) start here from where they stand on the map; where the game has them by then is not known.
- **Between two camera moves**, when one ends and the next starts later, the game shows the player's own view; the editor holds
  the last picture.
- **Fades to black** can darken the corners at another rate than the middle in the game; here all of it changes alike.
- **Spells:** only the two that characters cast in the game's scenes are shown, Fireball and Light Heal. A fireball flies
  through whatever is in its way and harms nobody.
- **Ships** sail, turn, roll, cast off and moor, but what stands on deck does not move with them.
- **Lifts, gates and doors** move as in the game, but nothing stops them, and what stands on a lift does not move with it.
- **Characters:** sitting and sleeping are not shown. Someone the story brings to the map later is heard, not seen.
  Everyone else stands where a new game puts them.
- **Particle effects** (fire, smoke, lightning, sparks, glows and others) are close to the game's, with light from the four
  strongest at a time.
- **Talks** that depend on the story are shown in their longest form; in a new game some are shorter or silent.
- **Not heard:** footsteps, doors, and the sounds of the place itself, such as water, wind and birds.
- Where a script depends on the game so far, the editor follows the branch that leads to the camera moves.

## Trigger scripts

Game > Trigger scripts (Ctrl+T) opens the scripts behind doors, levers, map links and scenes. They are shown in a small
C-like language, described in [Trigger language](trigger-language.md). What each command does in the game is in
[Trigger scripts](trigger-scripts.md).

- The list on the left has every script; ◆ marks those of the selected object. Filter by number, or tick **Only scripts on
  this map**.
- **New** makes an empty script, **Delete** empties one and says how many objects use it.
- **New zone** makes a trigger zone at the ground point you clicked in the main window, with an empty script that runs when the
  Avatar walks in. The zone is 3 points long, wide and high; the section Properties changes that.
- **Apply** writes the text into the script, and **Revert** goes back to the script as it is stored. An applied change is an
  undo step of the open map; Ctrl+S in the main window saves it.
- The script is checked while you type. Errors are red, warnings amber, and both are listed below the text.
- **To forbid magic**, set story flag 369 (all), 365 (earth), 366 (air), 367 (fire) or 368 (water): the Avatar's spells fizzle until it is
  cleared. A Trigger Area with property 0x40 set to 1 forbids only Teleport, Levitate and Wizard Eye inside it.
- **A marker with link 61234** within 10 points of the Avatar has its script started when the Avatar casts Gust, again and again
  until they leave. Let the script switch itself off.
- **A force field that a script took away** (order 2) is back, waiting, when its area loads again. Conceal it to be rid of it.
- **Globals** and **Symbols** list the names in use. A double-click inserts a name, or goes to a label.

| Key | Does |
|---|---|
| Ctrl+Enter | apply |
| Ctrl+Space | list what can stand here |
| F8 | next problem |
| Ctrl+F, F3 | find, find the next |
| Ctrl+H | replace |
| F2 | name the label, class, global or flag under the cursor |

Names you give classes, globals and flags are kept in `trigger-names.txt` in the settings folder. To remove your name for a
class, leave the name empty: the class goes back to the name it came with, or to its number. A name that something else has is refused.

Delete looks on all maps for objects that run the script. If there are any, an empty script stays under its number, so that no new
script takes the number and runs there instead.

## Dialogue

Game > Dialogue (Ctrl+G) lists the game's 266 conversations and their lines, with the speaker and the length of the voice.
Type in the search field (Ctrl+F) and press Enter to find lines by text, clip name or number.

**Editing a line.** Type the new text and press **Set** (Enter). **Original** brings back the shipped line; Esc undoes what
you typed. This changes subtitles, reply choices and journal entries. Which lines exist, and where replies lead, is part of
the game's program; the Linux port can change that too, see [Conversations](#conversations).

A line that the player has to type as an answer (the mantra at a shrine, a password) is compared with what they type. If you
change it, change the hints in other lines and in books too.

While you type, the editor shows how the game will display the line:

- Characters outside Windows-1252 become "?" or a similar letter, so there is no Chinese, Japanese or Korean. The subtitle
  font has no €, Ž, ž, ©, ®, µ or ¶.
- **Fix characters** appears when a line has codes that show as "?", such as U+0092 for an apostrophe.
- The box holds 13 lines a page. Text without a voice stays for 10 seconds a page. Text with a voice disappears when the
  sound ends, so keep it to one page.
- An empty line shows nothing. Its voice still plays; without one the game waits 10 seconds. **Original** brings the text back.

**Voices.** **Play voice** and **Save voice as WAV…** use the line's clip. **Replace voice from WAV…** stores your recording
uncompressed, as 22,050 Hz mono. No shipped clip is stored this way, so check it in the game. Neither kind of mod can hold
voices.

**Vowel play…** gives every proper name new vowels, the same everywhere ("Raven" might become "Rovon"), for fun and as a
quick test. It never makes a word the text already has. Press Preview, then Apply. The voices still say the old
names. The idea is from [Merrow](https://github.com/hangedmandesign/merrow), the Quest 64 randomizer by hangedmandesign.

Save (Ctrl+S) writes the text and any new voices. This window has its own undo and redo.

## Conversations

Game > Conversations (Ctrl+Shift+G) changes whole conversations: who says what, the replies, the conditions and what follows.
It opens at the character you have selected. **Only the Linux port reads these files**, with the original program and with the
rebuilt one. Under Wine, with or without U9GL, the game keeps its own conversations; for that, change the wording in the [Dialogue](#dialogue) window.

The first time, the editor asks for the port's program `u9linux`. The program `u9mods` beside it takes the conversations out
of your game, into the editor's cache. The game folder stays as it is.

1. Pick a mod at the top, or use **New mod…** to make one. A text mod is a folder in the game's `mods` folder; Play > Where
   the text mods are… can name another place.
2. Pick a conversation on the left and change its text. ◆ marks those the mod changes, ● those not saved yet.
3. **Save** (Ctrl+S) writes `mods/<mod>/dialogue/<name>.txt`. The port's own check of the file follows in the status line.
4. **Play from here** in the main window loads the mod when the Linux port is chosen and **With text mods** is on.

A conversation is a set of numbered steps:

```
step 1              # spoken to
    if flag 700
        Mira [greet]: "The cart rolls again!"
        end
    Mira: "My cart is gone. Will you look for it?"
    reply [nod] "I will." -> 4
    reply "Not my business." -> 5
    ask

step 4
    set flag 701
    journal: "I promised Mira to look for her cart."
    end
```

- What belongs to a step or an `if` is indented by 4 spaces. Every way through a step ends with `go 5`, `end`, `ask` (show the
  replies), `wait` or `same as step 5`.
- Step 1 is speaking to the character, 2 and 3 are coming near and going away. 99, and 100 and higher, are started by the game.
- The game shows the replies in reverse: **the one written last is at the top**. Write the farewell first.
- Do not renumber steps: saved games remember the number. New steps get new numbers.
- Keep the `program` line: it says which conversation of the game is replaced.
- The words in square brackets are gestures: see [Emotes](#emotes). The port's `FORMAT_dialogue.md` lists all conditions and actions.

**Mistakes** are underlined as you type and listed below the text. With a mistake in it, the game keeps the original
conversation. Amber ones are only warnings.

**Reword** (Ctrl+R) gives an original line other words: `"Good day." => "Good morrow."` The first text is the key to the voice
and must stay. The character still speaks the original words. A journal entry has no voice: there Reword picks the text itself,
and you change it directly. New lines have no voice
and stay for 10 seconds; Enter goes on at once.

**Insert** puts a line, reply, step, condition or action at the cursor. **Person…** lets one more character speak. It
leaves out kinds of people, such as guards, and characters who are on no map: a line for one of these stops the game. The others must be
alive and on the same map, or the game leaves their lines out.

**Steps** lists the steps with what leads to them. **Try it** plays the conversation without the game: press **Start**, then
click the replies, which are in the order of the game. Below it is what the game knows, such as flags and items: tick or type what should be true. Set flags stay
set until **Forget**, so you can see what the character says the second time.

The list above the flags greys lines in the text that cannot come up:

- **Fade what cannot come up when it is as below** takes everything as it stands there, so what is not ticked is not so. Untouched, that is a new game.
- **Fade only what my own settings rule out** leaves open what you have not set; those boxes show a small square. Click one until it is ticked or empty.

All replies and all chances are followed, from every step the game can begin with (1, 2, 3, 99, all from 100, and those no other step leads to), and what the conversation itself changes counts as open. So a grey line can never be
heard in that state of the game; of the others, some may still not come up.

To give something new use give … item. Give … amount only adds to a heap that is there, except gold for the Avatar, and
take … item takes the whole heap.

- Characters who have no conversation in the original game cannot get one yet. The port needs an addition for that.
- To pass them on, export a `.u9mod` ([Making a mod](#making-a-mod)): it takes the game's own longer lines from the player's game, so
  they are not in the file. Do not pass on the text files themselves if they still hold original lines.

### Emotes

The word in square brackets before a line is what the speaker does while saying it: `Pip [cringe]: "…"`. A number after it lets the
gesture start later, in thousandths of a second: `[greet 1500]`.

**Emotes…** (Ctrl+E) lists all of them. Pick one and it plays on the person who speaks at the cursor; **Put it on the line**,
a double-click or Enter writes it on that line or reply, in place of the one it had. For the Avatar a townsperson stands in.

| Who | Words |
|---|---|
| Somebody who stands | `accuse`, `admonish`, `anger` (`_a`, `_b`), `apology`, `boast`, `bobhead`, `bow` (`_a`, `_b`), `chant`, `cheer`, `conspire`, `cough`, `cringe`, `cry`, `divination`, `excited`, `flirt`, `giggle`, `give`, `greet` (`_a`, `_b`), `gusto`, `herald`, `insist` (`_a`, `_b`, `_c`), `introduce`, `large`, `laugh` (`_a`, `_b`), `lecture`, `listen`, `medium`, `negate` (`_a`, `_b`, `_c`), `nod` (`_a`, `_b`, `_c`), `plead`, `pleased` (`_a`, `_b`), `point`, `pray`, `proffer`, `regret`, `relief`, `remember`, `rubhands`, `salute` (`_a`, `_b`), `sarcasm`, `shhh`, `shiver`, `shrug`, `sigh`, `small`, `spit`, `sulk`, `sway`, `take`, `tapfoot`, `wave` (`_a`, `_b`), `worry` |
| Somebody who sits | `sit_back`, `sit_chant`, `sit_forward`, `sit_greet`, `sit_negate`, `sit_nod`, `sit_offer`, `sit_question` |
| Somebody who lies in bed | `squirm` |
| Dragons | `dragon_a`, `dragon_b`, `dragon_c` |
| Winged gargoyles | `fly` |

Where `_a`, `_b` or `_c` stand behind a word, there are several movements: `greet` is one of them by chance, `greet_a` always the first.
`large`, `medium` and `small` show a size with the hands. A person in another posture than the gesture's jumps into it: somebody who stands and gets `squirm`
is suddenly on their back.

## Combat balance

Game > Combat balance (Ctrl+B) shows how many hits a fight takes, and edits the numbers behind it.

**The Balance tab.** Set up the Avatar on the left: hit points, strength, attack, armour (a whole set or piece by piece) and
shield. One table shows how many hits you need, on average, to kill each creature with each weapon; the other, how many
each creature needs to kill you in each armour set. Hold the mouse over a cell to see the calculation.

Damage is a random number between the weapon's lowest and highest, times the defender's multiplier for the damage type,
plus the Avatar's strength bonus (0, 2, 4 or 8) and 5 for the Gauntlets of Fury, less the defence. A creature's defence is
random from 0 to its value. A character of kind -1 has no fighting AI: nothing hurts them and they never attack.
Of the Avatar's weapons only one, type 5217, hurts Lothar.
On map 14, where a new game starts, nothing hurts the Avatar. After a hit a character cannot be hurt again for a moment. The Avatar's is the sum of a roll for each armour piece and a tenth of the shield's roll.
Blocking, poison, spells, and damage or defence set on a single object are left out. Attack 4 of a one-handed weapon is a
bash with the shield, by the shield's numbers, so without a shield there is none. Attack 2 of a staff is a kick.

Thirteen weapons stand twice in the table of weapons. The rows marked T2 are their blood-stained versions: a weapon turns into
its version there with the first blow that lands on a creature that bleeds, until it is put away. Change both rows.

**The other tabs** edit the numbers:

- **Weapons:** damage, reach and hit radius; for a shield, its block roll.
- **Armour**.
- **Creatures:** hit points, defence, protection and kind. Protection is how many milliseconds a character cannot be hurt again
  after a hit: more of it weakens fast weapons and groups of enemies more than defence does. The kind decides how a creature moves and fights, so give it only the kind of
  one with the same body: another may stop the game at its first blow, and the editor asks first. The attack chosen here is for the tables only; the game does not store it.
- **Natural attacks:** damage and damage types.
- **Damage multipliers:** 64 kinds of creature by 11 types of damage.

Save (Ctrl+S) writes creatures into `NPC.FLX`, for new games. The other numbers are in tables inside `u9.exe`, which the
editor never changes. It keeps your changes in `u9.exe.patches.json`, and they reach the game through
[Play from here](#play-from-here) or a [mod](#mods).

## Models through Blender

1. Select an object and choose File > Export selected object's model (glTF)… The `.glb` has its textures inside; one
   metre in Blender is one terrain point.
2. Change it in Blender. Export it as glTF with Include > **Custom Properties** on, so each material keeps the game's
   texture and colours, and how see-through it is, glows and moves.
3. File > Replace selected object's model from glTF… Every object with that model changes, on every map. This is one undo
   step.

A new material is seen from its front only, unless Backface Culling is off for it in Blender: then the game shows both sides. Materials
that came from the game keep what they had.

A replaced model takes no new pictures: a material made in Blender is a plain colour there. To bring pictures of your own, add a piece instead (below). A
file without an armature makes a model of one part that cannot move. Every imported model has one level of detail.

### Adding a piece from Blender

**Map > Add a piece from Blender…** makes a house, a dungeon piece or any other thing of your own, with your own pictures. It takes nothing from the game: it gets an
empty type, model and texture number of its own.

1. In Blender, build it. One metre is one point of the ground, and **people are 1 high**: scale what is built to real measures to about 0.55. Height 0 is
   what it stands on. It is placed and turned about the middle of the file.
2. Export it with File > Export > glTF 2.0, Format **glTF Binary (.glb)**.
3. In the window, choose the file or type its path and press Enter. You see it, its size and pictures, and warnings for what may go wrong.
4. Give it a name and press **Add it**. It is then in the list on the right and under **Place**, like any type of the game. **Place it…** puts it on the map.

- **After a change in Blender**, export to the same file and press **Read its file again**. Every one you placed changes.
- **Behaves like type**: 3931 is scenery, solid and not to be moved. For a chair or a chest, select one in the view and press **As the selected object**.
- **Pictures** become at most 256 × 256, with sides of 16, 32, 64, 128 or 256. Only the base colour is used. Parts that are clear become holes, wholly clear or not at all.
- A material without a picture has its base colour.
- **Every face stops the Avatar**, also those nobody sees. Few and large faces are best: the game's own scenery has 1,500 triangles at most.
- **Open ends** of a corridor or tunnel are found and listed. Ends of a size the game uses, such as 192 × 288 (1.5 × 2.25 m), can be joined to the game's pieces.
- To start from a piece of the game, export its model (above), change it, and add it under another name. Its textures stay the game's.
- **Take it out** frees its numbers again, once none of it is on a map.
- The game has room for 338 new types, 4,236 models and 1,400 pictures.

The first save keeps copies of the game's texture files, about 630 MB, and needs as much again while it writes: 1.3 GB of free space. A mod (File > Export changes as mod) holds only what is new, often less than 100 KB. Two mods with
pieces go together unless they took the same number, which the mod manager says; the numbers are picked by the name, so that is rare.

From the command line, `u9 piece-add GAME FOLDER` adds every `.glb` of a folder at once, and reads again those that are there. There the pictures must be PNG.

### Bodies with moving limbs

A new body moves by the game's animations when it is built on the skeleton of one of the game's models.

1. `u9 anim-export GAME MODEL ANIMATION out.glb` writes a character with their limbs as the bones of an armature. The object viewer shows both numbers.
2. In Blender, delete the old body and fasten the new one to the armature: with weights, or each piece parented to a bone.
3. Name each material after a texture of the game: `u9_tex7285_f0` is texture 7285, picture 0 (the skin of a dragon). The object viewer lists the
   textures of each model.
4. Export as .glb. Then `u9 model-import GAME MODEL in.glb`, or select an object with the model and choose File > Replace selected object's model from glTF…

- The game's limbs are stiff pieces. Each triangle goes whole to the bone that most of its corners follow most, so overlap the pieces at the joints or
  put a ball there, or gaps open when they bend.
- Bones may be moved in edit mode, for longer arms or a bigger head. The root and the hips stay, because the animations place them. No limbs can be
  added: a new bone moves with the limb it hangs on.
- Keep the names of the bones and of the armature (`u9_model_` and a number): they tell which limb and which model it is.
- A piece that is on no bone is left out, and you are told so.
- Everyone with that model gets the new body. [Which characters are free](characters.md) lists characters that nothing uses, with their models.
  To give one character another model, change **Model** in the section Every object of this type.
- Do not try it on the Avatar: the game covers their limbs with skin and clothes of its own.

### Animations in Blender

`u9 anim-export`, as above, takes the movement along. Set the scene to 30 frames a second first, then import the file, pose the bones, and export as
.glb. `u9 anim-import GAME ANIMATION in.glb` puts the result in place of one of the game's animations. The object viewer has buttons for both, in its tab
[Change](#changing-an-animation). No animation can be added: the program decides which number is played when.

- Turn bones only. The game ignores a moved bone, but for the hips (`PELVIS`) and the root; the command names those that were moved.
- Inverse kinematics and other constraints work, as Blender writes the finished poses into the file.
- With several actions in the file, name one: `--name "Silly dance"`.
- Footsteps, blows and the loop come from the animation replaced, or from another with `--like NUMBER`. With another length they move in proportion.
  One that stands after the end never comes in the game, and still does not.
- Everyone who uses the animation gets the new one. The Avatar stands with 172, 1115 and 1116 in turn, and now and then plays 494 or 307.
- The first time, the original file is kept as `anim.flx.orig`.

## Play from here

This works only on Linux. **▶ Play from here** starts a new game with the Avatar at the middle of the view; **F5** starts at
the mouse. The Avatar looks the way the view does (with U9GL always north), lies down at first and gets up when you press a key.

The Play menu picks the program. The Linux port and U9GL do not come with the editor, which asks once where they are
(change it with **Where the Linux port is…** and **Where the U9GL build is…**):

- **In the Linux port:** the game's own `u9.exe` in the loader `u9linux`. Choose `u9linux` itself, not a script that starts
  it in a game folder of its own: that would play the game there.
- **In the Linux port, rebuilt program:** the [clang build](#the-clang-build) in the same loader. Beside `u9linux` there must be
  `u9_clang.exe`, or `u9_clang.patch`, which the release for Linux has instead; otherwise the editor asks for one of them.
  Changed damage multipliers do not work there; other combat changes do.
- **Under Wine, the original game:** the game's own `u9.exe` as on Windows, drawn as its `Options.ini` says but in a
  window of 1280 x 960. It needs only Wine and version 1.19f of the game, and leaves U9GL out even if it is installed. The
  start point goes into the run's own copy of `u9.exe`.
- **Under Wine with U9GL:** needs a U9GL build whose `u9gl.ini` has `start_at`. Its folder is the one with `u9log.dll`, not
  the game's.

For both Wine choices, `U9_WINEPREFIX` names the Wine prefix (otherwise `~/.local/share/wineprefixes/u9`) and `U9_WINE` the
Wine program.

The menu also sets how the game starts:

- **Invulnerable** (on unless you turn it off) and **Start flying**, for **Play from here**. **Play from the start** has them with U9GL only.
- **With text mods** (on unless you turn it off; Linux port only, with the original and the rebuilt program) loads the text mods in the game's `mods` folder, or in the
  folder you choose with **Where the text mods are…**. **Text mods from the game's own folder again** goes back to the
  game's `mods` folder. The status bar reports problems in the mods. With text mods on, the port keeps its saved games in a folder of their own,
  `savegame_NAME` ([mod-format.md](mod-format.md#text-mods)).

If the game does not start, or stops at once, a window says so, with the reason if the game gave one.

In the game, Ctrl+H passes an hour and Ctrl+Y switches flying on and off.

The game reads the saved files, so the editor asks about unsaved work first. Each run has a folder of its own under
`~/.cache/U9Editor/play`. The game folder and its saved games stay as they are; games saved in a run are gone at the next
start.

## The clang build

The clang build is a new build of the game's program: faults corrected, a menu of its own (Ctrl+F11), sharper pictures, and
[conversations](#conversations) and other mods as text files. On Linux it runs without Wine. **Play > The clang build…** gets it from
[its release page](https://github.com/KarlClinckspoor/u9_decomp/releases/latest) and puts it into a game folder.

![The window of the clang build, with the folder it goes into](images/clang-build.jpg)

1. At the top, choose the game it goes into: the open one, one the editor found, or another folder. To play with it, that is mostly the
   installed game, not your copy for editing.
2. **Look for the newest** asks the release page. Until there is a release, it says so. **Known problems…** shows what the release itself says about them.
3. **Install** names the folder and asks once more. It downloads the package, checks it against the release's checksums and puts it beside `u9.exe`. Later the same button updates it.
4. Start the game in its folder: with `./u9linux u9_clang.patch` on Linux, with `u9_clang.exe` on Windows.

**Take away** removes it again and puts back what was there before. It also removes the settings and keys made in the build's own menu.
Saved games and mods stay. If you have changed one of its files, the editor asks first.

- It takes the `u9.exe` GOG sells or the unofficial version 1.19f, unchanged. `u9.exe` itself is never written. If you have the CD,
  install the unofficial patch 1.19f first.
- **The Windows version is a beta:** it was tested in Wine only. `Game Rasterizer` in `Options.ini` becomes 3, and the game's
  `glide2x.dll` is kept as `glide2x.dll.before-clang`; **Take away** undoes both.
- Linux needs the 32-bit versions of SDL2 and OpenGL (Debian, Ubuntu: `libsdl2-2.0-0:i386` and `libgl1:i386`).
- Changes to the program itself do not work in it: combat, and where and with what a new game starts. **Play from here** passes
  combat changes on, except damage multipliers. Changed maps, scripts and texts work.
- [U9GL](https://github.com/theGreyWanderer-uc/tgwUltima9GL) was made for the original program, and nobody has tried the two together. On
  Windows you can have it set aside while the clang build is there.
- It has no widescreen sizes: a wide screen shows black bars at the sides.
- The package's papers and example mods go to `clang-build/` in the game folder.

### Known problems with saved games

These are the words of the clang build's own README, for its version 1.0:

> **Saved games.** Keep several saved games, including an older one from a quiet moment. The original game has these faults too, and this version does not correct them:
>
> * **Near a moving ship** (Raven's ship, perhaps pirate ships too): do not save. After loading, the game may treat you as the helmsman, and you can no longer walk. If this happens, load an older saved game.
> * **During the voyage with Raven:** do not load a saved game. The game may crash at the next change of map. If you need to load one, quit the game and start it again first.
> * **Caught in a spider's web:** do not save until you can move again. After loading, you may stay stuck. If this happens, load an older saved game.
> * **While the Wizard Eye spell is active:** do not save. A game saved then crashes when you load it. The journal does not open during the spell, and we do not know whether there is another way to save.
>
> We saw the first three faults only in situations we set up by hand. We do not know how often they happen in normal play, or whether the game lets you save or load at those moments at all.

## Saved games

**Game > Saved games…** shows the saved games of the open game folder, the newest first, with their picture, title and place. It
changes and repairs them for the original game as it was sold. **Open a file…** opens one from another folder.

- **Faults** at the top says what would crash the game or keep it in a wrong state. Tick the faults to take out and press
  **Repair**. The table below lists them.
- **Avatar**: health, mana, attributes, weapon skills and the spells in the book.
- **Story flags**: what the story remembers. The filter takes a number or a part of a name. Flags 0 to 480 have the game's own names,
  read from its `u9.exe`. Those above have names the editor gives them, by what the conversations and scripts do with them:
  `JOURNAL_…` says that this entry is in the journal already, `…_HOSTILE` that somebody attacks from now on instead of talking.
- **Move the Avatar**: to another place, typed in or taken from the middle of the 3D view.
- **Journal**: the entries, to read.

Nothing is written before you save. Undo and Redo (Ctrl+Z, Ctrl+Y) work until then and after. **Save** (Ctrl+S) writes the file and keeps the
one before beside it, as `u9gameN.sav.before-edit-1`, `-2` and so on. **Save as new** writes a file with the next free number, which the
game's journal lists too. When the game has written the file in the meantime, the editor refuses to save over it.

The command line does the same. It always writes a new file, never over another one. To use the new file, put the old one away
and give the new one its name.

```
u9 save-info u9game3.sav
u9 save-repair u9game3.sav repaired.sav
u9 save-set u9game3.sav changed.sav maxhealth=180 strength=3 bow=2 flag:480=1 spell:12=1
u9 save-move <gamedata> u9game3.sav moved.sav 9 512 530 2700
```

**Repairing.** Some saved games crash the original game each time they are loaded, others keep something that should have ended. `save-info` says what is wrong, and `save-repair`
takes it out:

| Fault | Saved | Afterwards |
|---|---|---|
| `SerpentVenom` | while silver serpent venom worked | the venom is gone, without its damage |
| `ArmorFade` | just after a white potion | the armor is there at once |
| `Armageddon` | while Armageddon was being cast | the spell does not happen |
| `Blow` | in a fight, just before a blow lands | that blow misses |
| `WardrobeDoors` | while the doors of a wardrobe swung | the doors stand as they were |
| `TimeStop` | during Time Stop | time runs; the next Time Stop does not crash the game |
| `Seat` | on the way to a chair or bed, or on it | the Avatar moves and steps up as before. The chair or bed is freed too when it is the only one in use nearby; otherwise use another one |
| `Invulnerable` | just after a purple potion, or with a cheat on | the Avatar takes damage again |
| `Invisible` | with an invisibility that would never end | the Avatar is seen again |
| `CameraFlight` | while the camera flew by itself | control is back; what the scene would have started at its end does not happen |
| `InvisibilityRunning` | while an invisibility spell worked | the spell is over; without the repair it may never end |
| `PoisonEdge` | while poisoned; `save-info` says whether the game can load it | the green edge of the screen is gone; the poison itself goes on (1 health every 8 seconds) until it is used up or cured |
| `UsedDoor` | after `save-move` to another map | the door it made is gone |
| `WaitingDoor` | after `save-move` to another map, before the Avatar has gone there | the door is gone and the Avatar stays. Only repaired when you name it |
| `WizardEye` | while the Wizard Eye flew | the mouse works in the world again |
| `ShipUnderWay` | while a ship was under way | the ship lies still and does not take the controls. Only repaired when you name it: leave it when the Avatar was steering |

Name faults behind the files to repair only those; a scene that loads well is better left alone. For `Blow` the program needs the
game's `static/anim.flx`. It finds it when the file is in the game's `savegame` folder; otherwise add `--game <gamedata>`.

**Changing numbers.** Attributes and weapon skills go from 0 to 3. A new `maxhealth` or `maxmana` also fills up. In the game a point of
strength gives 30 health and one of intelligence 10 mana; here only what you name changes. A later gain of strength or
intelligence by the story sets the largest health to 30 for each point and mana to 10 again. A story flag you set does not make
the game do what usually goes with it.

**Moving the Avatar.** Give the map, X, Y and height as the editor shows them, the height a little above the ground: far below it they
fall to height 0 of the world and stay there, unharmed. Two things to know:

- A place is refused when somebody stands in the same square of 8 by 8 points, because the game would crash. Take one a little
  further.
- On another map the Avatar comes to the arrival of a door, the nearest to the place you give. Load the new file and take a step,
  and the game changes the map. Save there and run `save-repair` on that file, since the door on the old map would take you away
  again. Then `save-move` can go anywhere else on that map. A few maps have no door that can be used.

## Mods

### Making a mod

Save first. Then:

- **File > Export changes as mod…** makes a `.u9mod` for the mod manager. It asks for a name, an id (3 to 64 lower-case
  letters, digits, `.`, `_` or `-`), a version, the author and a description. The file holds only the differences from the
  `.orig` copies, never the game's files, so it can be shared. **Conversations** picks the text mod whose conversations go in
  as well; players of the Linux port then get the whole adventure in one file.
- **File > Export changes as text mod…** writes the saved combat numbers and dialogue lines as small text files that others
  can read and change, for the mod-friendly Linux port. It cannot hold maps, scripts, models or damage multipliers; the
  editor says what was left out.

Neither can hold voices. If the mod manager has mods applied to the folder, a new `.u9mod` also carries their changes to the
files you edited, and the editor says so.

### The mod manager

The U9 Mod Manager is a separate program: `U9ModManager`, beside the editor. (From the source: `dotnet run --project src/U9ModManager`.)

1. **Add game folder…** picks the game.
2. On the **Mods** tab, **Import…** adds `.u9mod` files to the library. Tick the mods to use. The plan on the right says what will happen.
   **Up** and **Down** change only how the list reads: mods that go together give the same game in any order, and others are refused.
3. **Apply** writes them, all or nothing. **The original game** takes all mods out. **Play** starts the game.

- Two mods may change the same file. Their changes are merged part by part: a record, a field, a terrain point, a chunk of
  a map's objects. If both change the same part differently, nothing is written and the manager names the clash.
- Two mods that each add a script of their own, such as a map link or a ready-made set-up, usually clash: each editor gives a new script the next
  free number. Make one of them in a game that has the other applied; then they go together.
- If both gave new things on a map the same link number, the plan says so: a door or lever of one may then work on the other's.
- A file changed since the manager wrote it is not overwritten without asking. If you agree, it is kept beside the new one as `.before-mod`.
- A change that was cut off is finished the next time you open the folder or apply mods, except for files changed since: those wait until you agree.
- `u9.exe` stays as it is. Changes to the program, and **Large address aware**, go into a copy, `u9-mod.exe`, which Play
  starts.
- The **Catalog** tab downloads mods from a list at an address you type, and checks each download.
- The **U9GL** tab downloads the U9GL graphics replacement, checks it and opens its launcher, which installs it.

Its library and the original files are in `%AppData%\U9ModManager`, on Linux `~/.config/U9ModManager`; `U9MM_HOME` names
another place.

More: [what mods can change](modding.md), [the mod formats and the rules for clashes](mod-format.md).

## Keys

F1 opens this manual, in the main window and in the script, dialogue, combat and viewer windows.

| Key | In the main window |
|---|---|
| 1 2 3 4 5 | Select, Move, Rotate, Place, Terrain |
| B | turn the terrain brush on and off |
| T | fit by faces |
| M | measure a jump and a run between two places |
| W A S D, arrows, Q E, R F, + - | move the camera; see [Moving around](#moving-around) |
| V, Tab, Home | fly camera, top-down map, the whole map |
| Ctrl+click, Ctrl+drag | add to the selection |
| `[` `]` | turn the object, prefab or kit piece; with the brush on, its radius |
| Shift+wheel, Ctrl+wheel | with the brush on: its radius, its strength |
| I, or Ctrl+click with the brush on | the eyedropper: take the texture or height from the ground |
| Right click | the menu for what is under the mouse |
| Alt and a letter | open a menu |
| Page Up, Page Down, End | raise, lower, put on the ground |
| F8 | check all maps for problems |
| F9 | compare with the original game: what you changed |
| H, Shift+H, Ctrl+H | hide the selected objects, hide all others, show everything (again: hide the same) |
| J | show things as after the script of the selected object, or the one that moves it |
| K | script lines: what the scripts of the object under the mouse work on, and whose scripts work on it |
| L, Shift+L | lock the selected objects, unlock everything |
| C, Alt+wheel | cut away what is above a height, move the cut |
| Ctrl+R | replace the type of the selected objects |
| G, Shift+G | group the selected objects, take the group apart |
| Ctrl+D, Delete | copy, delete |
| Ctrl+C, Ctrl+X, Ctrl+V | copy, cut, paste where you click |
| Ctrl+Shift+V | paste in the same place |
| Ctrl+Shift+D | repeat in a row |
| Ctrl+Z, Ctrl+Y or Ctrl+Shift+Z | undo, redo |
| Enter, Backspace | build the wall, floor, room or highway; remove its last point |
| Esc | stop what is under way, or clear the selection |
| Ctrl+S | save |
| Ctrl+T, Ctrl+G, Ctrl+N, Ctrl+B | trigger scripts, dialogue, characters and schedules, combat balance |
| Ctrl+Shift+G | conversations for the Linux port |
| F3 | the object viewer |
| F5 | play from the mouse |

The script window's keys are under [Trigger scripts](#trigger-scripts). In this manual, Ctrl+F searches, Enter goes to the
next match and Esc closes the window.

## Start options

```
U9Editor --gamedata gamedata --map 9
```

From the source, write `dotnet run --project src/U9Editor.App --` in place of `U9Editor`.

| Option | Does |
|---|---|
| `--gamedata PATH` | opens this game folder |
| `--map N` | the map to show (only with `--gamedata`; 9 if left out) |
| `--size WxH` | the window's size |
| `--top-down` | starts with the top-down map |
| `--theme Light` or `Dark` | for this run only |
| `--tab NAME` | the section to open, by its title |
| `--look X,ROW` | the point to look at |
| `--distance D`, `--pitch P`, `--yaw Y` | the camera |
| `--select X,ROW` | selects the object nearest that point |
| `--scene N`, `--scene-time S` | the view of scene N (from 0) at S seconds |

These take a picture and quit:

| Option | Does |
|---|---|
| `--screenshot out.png` | the 3D view |
| `--window-shot out.png` | the whole window |
| `--scripts-shot out.png`, `--combat-shot out.png`, `--dialogue-shot out.png` | the script, combat or dialogue window |

These open or build something first:

| Option | Does |
|---|---|
| `--scripts N` | the script window at script N; also `--scripts-text FILE`, `--scripts-side globals` or `symbols` |
| `--combat TAB` | the combat window at `balance`, `balance-you`, `weapons`, `armour`, `creatures`, `natural` or `multipliers`; `--combat-armour 0` to `6` picks the armour set |
| `--dialogue` | the dialogue window; also `--dialogue-line N`, `--dialogue-find TEXT`, `--dialogue-vowel` |
| `--prefab X0,ROW0,X1,ROW1` | copies the objects in that rectangle; `--prefab-file PATH` reads a saved prefab |
| `--paste X,ROW,TURNS` | pastes it there, turned by quarter turns (TURNS may be left out); `--paste-preview X,ROW,TURNS` only shows the outline |
| `--kit N` | the section Building kit with map N's pieces |
| `--kit-piece`, `--kit-height`, `--kit-pattern`, `--kit-corner`, `--kit-floor-type` | its fields |
| `--kit-place`, `--kit-wall`, `--kit-floor`, `--kit-room` | build through points in object units: `"X,Y;X,Y"` |

`U9EDITOR_SOFTWARE_GL=1` lets the 3D view use Mesa's software drawing on Linux, for a computer or display without a
graphics card.

## The command line

`u9`, beside the editor, does much of this without the window, for use in scripts:

```
u9 objects gamedata 9 --type 2894
```

From the source, write `dotnet src/U9Editor.Cli/bin/Debug/net10.0/u9.dll` in place of `u9`.

Without arguments it lists every command with its options. The commands that write change the game folder and keep `.orig`
copies, as the editor does.

| Task | Commands |
|---|---|
| Look at a map | `objects`, `links`, `scenes`, `terrain-info` |
| Prefabs | `prefab-copy`, `prefab-paste` |
| Kit building | `kit`, `wall`, `floor`, `room`, `rooms`, `join`, `ends` |
| Another type in the place of one | `replace` |
| What will not work in the game | `check` |
| What differs from the original game | `changes` |
| Keys and locks, shops, story flags | `keys`, `shops`, `flags` |
| Jumps and running times | `way` |
| An adventure of its own | `new-map`, `start`, `start-items`, `character`, `sample` (builds Lantern Isle) |
| Conversations | `conversation` (checks files for the Linux port) |
| Scenes | `camera-point`, `orbit-scene`, `scene-do`, `scene-sound` |
| Scripts | `script`, `script-compile`, `script-uses`, `script-places` |
| Models | `model-export`, `model-import`, `model-info` |
| Adding pieces from Blender | `piece-add`, `pieces` ([above](#adding-a-piece-from-blender)) |
| Animations through Blender | `anim-export`, `anim-import` ([above](#animations-in-blender)) |
| Characters | `characters`: all of them with their bodies, and what leads to them ([which are free](characters.md)) |
| Combat | `combat`, `combat-set`, `combat-balance`, `combat-exe` |
| Installed games | `find-games` |
| [The clang build](#the-clang-build) | `clang-build` (what is there, `install`, `remove`) |
| Dialogue | `line` (the text), `speech-wav` (the voice, yours when you replaced it) |
| Pictures and archives | `terrain-heightmap`, `terrain-textures`, `bitmap-frames`, `flx-info`, `flx-unpack` |
| Maps for the web viewer | `export-web` |
| [Saved games](#saved-games) | `save-info`, `save-repair`, `save-set`, `save-move` |

Some examples:

```
u9 objects <gamedata> <map> [fixed|nonfixed] [--type n] [--props] [--contents]
u9 prefab-copy <gamedata> <map> <x0> <row0> <x1> <row1> <out.u9prefab> [--margin n] [--no-ground]
u9 wall <gamedata> <map> --types 666 --corner 664 --z 1073 [--kit N] [--dry-run] x,y x,y ...
u9 room <gamedata> <map> --types 666 --corner 664 --floor 663 --z 1073 a b c
u9 room <gamedata> <map> --family brick --at 8000,8000,1073 --squares "0,0:3,2" --put "1,3:657"
u9 rooms <gamedata> <map>
u9 check <gamedata> [--map N] [--original]
u9 keys <gamedata> [--map N]
u9 shops <gamedata> [list]
u9 flags <gamedata> [flag]
u9 changes <gamedata> [--map N]
u9 replace <gamedata> <map|all> <old type> <new type> [--dry-run]
u9 join <gamedata> <map> --at 8000,8000,1073 1422 1422 1410 1442
u9 way <gamedata> <map> <x,row[,z]> <x,row[,z]>
u9 scene-do <gamedata> <map> <scene> <second> <npc> walk X ROW
u9 new-map <gamedata> 91 "The Isle" --size 256
u9 character <gamedata> 91 home <map> <x> <row> <z>
```

`export-web` converts maps for the WebGL viewer in UltimaCartographer and prints how big they are: Britannia alone is 73 MB,
of which 37 MB are model textures 128 pixels wide.

`u9mod`, also beside the editor, is the mod manager on the command line; `u9mod help` lists its commands. (From the source: `dotnet run --project src/U9ModManager.Cli -- help`.)

## When something is wrong

- **"Open the Ultima IX folder":** the folder must hold `static/` with the `terrain.` files, and `runtime/`.
- **Dragging does not move an object:** pick the Move tool (2). The Select tool never edits.
- **A key does nothing:** a text field has the keys. Click in the view.
- **A change does not show in the game:** save, then start a new game. Saved games keep their own copies.
- **Clicks land far below the floor in a dungeon:** set a Build height in the section Building kit, or place on a floor.
- **An object cannot be clicked:** check that the View menu does not hide fixed or nonfixed objects, or look for the object
  in the section Find.
- **No sound on Linux:** install `pw-play`, `paplay` or `aplay`.
- **An imported body is white in the game:** its materials are not named after the game's textures (see [Bodies with moving limbs](#bodies-with-moving-limbs)).
- **An imported body does not move:** the file had no armature of the game's. Export the armature along with the body, and keep its name.
- **A game started with Play from here stopped:** the status bar names the log of that run.
- **The editor or the computer stopped before you saved:** start the editor again and take the [recovery copy](#recovery-copies) it offers.
- **To undo everything ever saved:** put the `.orig` files in place of the changed ones. Then delete `u9.exe.patches.json`, `u9editor-pieces.json`, `u9editor-groups.json`,
  `u9editor-rooms.json`, the files of new maps (their number has no `.orig`) and your text mods in `mods`. **Map > What I changed** (F9) lists all that differs.
