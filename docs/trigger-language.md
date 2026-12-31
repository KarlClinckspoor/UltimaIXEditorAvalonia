# The trigger language

The editor shows each trigger script (`static/TRIGGERS.FLX`) in this language and compiles it back. It is
C-like, as the conversation language of the Underworld editor is. One statement is one op of the game's
script machine, so the text is a faithful picture of the bytes: printing any script and compiling the text
gives the same bytes back (checked for all 6,708 shipped scripts). How the game runs the ops is in
`trigger-scripts.md`.

The compiler is `src/U9.Formats/Triggers/Language/TriggerCompiler.cs`, the printer `TriggerPrinter.cs`, the
names `TriggerNames.cs`. On the command line: `u9 script <gamedata> <slot>` prints a script,
`u9 script-compile <gamedata> <slot> <file>` writes one.

## Example

```c
// a trigger zone that sends the camera on, until it has fired four times
range = 10
if (any(class == TrgZones, link).variable > 3) goto done
each(class == TrgZones, link).variable += 1
each(class == CameraPoints, link + 1).move(2s, GLIDE | STRAIGHT | THEN_SCRIPT1)
end
done:
each(class == 640, link).translucency = 0
```

Line by line: look 10 points around the trigger. If any trigger zone with the script's link has a Variable
above 3, go to `done`. Otherwise add 1 to the Variable of each of them, send the camera to the camera point at
link + 1 (a straight 2-second glide, then that point's first script runs), and end. At `done`, set the
Translucency of each class 640 object with the script's link to 0.

## Words

- **Statements** end at the end of the line. A `;` also ends one, so several fit on a line
  (`global[7] = 3; link += 2`); a `;` at the end of a line changes nothing. A statement never spans lines.
- **Comments** run from `//` to the end of the line. They carry nothing the compiler needs and are not kept
  in the game's file.
- **Numbers** are decimal (`120`), hex (`0x78`), or decimal with a unit: `2.5s` (seconds, in the game's half
  seconds), `10pt` (map points, 128 object units each), `1280u` (object units). Where a statement takes a
  distance, a plain number is in points.
- **Times of day** are written `18:30` (the game counts minutes since midnight).
- **Keywords:** `if goto end nop once no_end link range square_range default options pick change_map flags movie
  use_trigger global clock npc avatar raw each any count count_flagged class rgb random`.

### Names and their case

Anywhere a number stands for a thing, a name can stand instead. The case of a name says what kind of thing
it is:

| Case | Kind | Examples |
|---|---|---|
| `PascalCase` | object classes (named after their lead type) | `TrgZones` (1111), `CameraPoints` (2218), `Markers` (1134), `Lift` (2032) |
| `UPPER_SNAKE` | constants: flags, option bits, move parts, movies, globals | `GLIDE`, `UNLOADED`, `MOVIE_INTRO`, `FLAG_4000` |
| `lower_snake` | keywords, script state, properties, actions, labels | `link`, `variable`, `move`, `done` |

Class names come from three places, the later winning:

1. The game's own type names (`static/TYPENAME.FLX`) of the classes' lead types, in PascalCase: `"Altara's
   Sceptre"` becomes `AltarasSceptre`. Where several classes would share a name, each gets its number:
   `Statue_1051`.
   The names of the globals 0 to 480 come from a table in the game's `u9.exe` (the GOG build).
2. The editor's names file, `names/trigger-names.txt` (shipped with the program), for classes and globals the game leaves
   unnamed. It also names globals above 511, which only the game's own code uses: they show in a saved game, but a script
   that names one is refused.
3. The user's names file, `%APPDATA%\U9Editor\trigger-names.txt`, which the script editor writes when you
   rename something (F2).

A names file has one entry a line, `#` starting a comment:

```
class 1111 TrgZones
global 12 MET_LORD_BRITISH
flag 0x100 DOOR_OPEN          # a flag bit as ops write it in B (here object flag 0x4000)
label 7765 1 done             # script, label number, name
```

A number always works (`class == 1111`, `global[12]`), and the printer uses a name when it has one. Flag bits
are named `FLAG_` and the object flag they set until named otherwise (`FLAG_4000` is B bit 0x100).

## Labels

```c
done:          // a label; the compiler picks its number
done #3:       // label number 3
L3:            // label number 3, unnamed
```

A label is an op of its own (command 0x16). Its number matters because a test can only jump to labels 1 to 7:
it keeps the label in three bits of the op. The printer writes `L<n>:`, or the name and number (`done #3:`)
when the names file names it; applying a script in the editor stores its label names. The compiler keeps
every number it is given and gives unnumbered labels free numbers, 1 to 7 first for those a test jumps to.

The scripts of a globe's pedestal (type 4817) begin at a label: when a globe lands on it, its OO2 script starts at the label
with the globe's type - 4818 (0 to 7; 0 is the first statement, and without the label nothing runs). Number those labels
yourself (`earth #3:`).

A run makes at most 50 jumps, counting each `goto` and each test that jumps, also to `end`; the next one ends the script (`once` has
still worked). `goto L0` ends the script even when a label 0 is there.

A jump to a name the script lacks is an error. A jump to `L<n>` that the script lacks is allowed with a
warning, because some shipped scripts have one: in the game it ends the script.

## Links

Every object in a map has a **link**, a 16-bit number stored with it. It means nothing by itself: objects
with the same link belong together. A cave entrance and its arrival marker share one; a pressure plate and
the door it opens share one; each camera point of a scene has its own, and the point's script reaches the
next point by it.

While a script runs it keeps one link of its own, the **script's link**. It starts as the link of the object
that triggered the script; `link = 120` and `link += 5` change it. A selection names objects by an offset
from it: `link + 1` reaches the objects whose link is the script's link plus 1. The op stores only the
offset (-15 to +15) or "any link", never a link number.

The shipped maps hand out links by place: objects with consecutive links are typically about 3 points apart
on Britannia, as if the original editor gave each new piece of work the next free number.

## Picking objects

An action or test works on the objects that match a selection:

```c
each(class == 640, link + 1)     // each class 640 object with the script's link + 1
each(class == TrgZones, link)    // each trigger zone with the script's link
each(class == any, link - 2)     // any class, link - 2
each(class == 640)               // class 640 with any link
```

- `class == C`: the objects' **usecode class**. The game compares the usecode of each object's type
  (`TYPES.DAT`) with the op, so one op reaches every type that shares a usecode. A class is named by the type
  whose usecode is itself: `class == 2032` reaches type 2032 and the 15 other types that run its usecode.
  Most types are a class of their own. A type number that is not a class gets a warning naming its class.
- `link`, `link + n`, `link - n` (n from 0 to 15): objects whose link is the script's link plus n. Leaving it
  out reaches every link. `class == any` needs a link: with neither, the game reaches nothing, so the
  compiler rejects it.
- Only objects within the range of the trigger count: a square column around it, the range each way in x
  and in row, at any height.
- Only **nonfixed** objects and NPCs can be reached; fixed objects have no link.
- By default an op reaches the trigger itself, and of the other objects those that are live (loaded in the
  world near the Avatar) plus markers and zones. `options` changes that.

`each(...)` is for actions: the op goes to every match. `any(...)` is for tests: the test passes when at
least one match passes. `count(...)` counts the matches.

## Statements

### Control

| Statement | Op | Meaning |
|---|---|---|
| `goto done` | 17 | go on at label `done` |
| `end` | 17 (B 0) | end the script |
| `if (test) goto done` | the test's op | go to `done` (label 1 to 7) when the test passes |
| `if (test) end` | the test's op | end the script when the test passes |
| `done:` | 16 | a label |
| `nop` | 00 | nothing |

There is no `else` and no block: the game's ops cannot express them. Every `if` is one op.

### Script state and the game

| Statement | Op | Meaning |
|---|---|---|
| `link = 120` | 11 | the script's link |
| `link += 5` `link -= 5` | 12 | |
| `range = 10` | 2C | look 10 points around the trigger |
| `range = 1280u` | 2C | in object units (up to 32,767) |
| `range = default` | 2C (B 0) | 10 points |
| `square_range = 10` | 2C | the same as `range` (a name that says the range is a square); the printer writes `range` |
| `once` | 13 | after this run the trigger's link becomes 0, which silences it (types 0x200 and above, which covers zones) |
| `options(SELF \| UNLOADED \| SKIPPED)` | 14 | which objects later ops reach: the trigger itself, objects that are not live, objects the game normally skips (flags 0x40100). A script without `options` reaches the trigger; `options(0)` leaves it out |
| `pick(3, class == 640, link)` | 21 | gather up to 3 of the matches (1 to 1,023; random once there are more). The next statement that goes to objects works on them, whatever selection it names; the printer marks it with a comment |
| `change_map(9)` `change_map(9, link + 2, flags: TELEPORT)` | 1F | go to map 9 (0: this map), arriving at the marker (class 1134) with the script's link, or the link written. The script ends here if that marker is there. If it is not there, nothing happens and the script goes on. `once` before it has no effect when the map changes. The marker's OO1 script runs after the Avatar has arrived. `TELEPORT`: with the teleport effect; `KEEP_OFFSET`: as far from the marker as from the marker (class 1134) with link − 1 here, without which the game crashes; `KEEP_RUNNING`: on the same map, what runs goes on |
| `movie(MOVIE_AMBUSH)` | 37 | play a movie; the trigger's SF1 script runs when it ends (SF2 if it failed or was cut short) |
| `global[MET_LORD_BRITISH] = 2` | 0D | a game global (0 to 511) set to 0 to 127 |
| `clock = 6:00` `clock += 1:30` | 3F | the time of day |
| `npc[12].schedule = 3` `npc[12].push_schedule(3)` | 31 | an NPC's schedule (by NPC number) |
| `use_trigger(5)` | 30 (A 0xD7) | Hawkwind's voice speaks from the trigger: his conversation in state n (0 ends it). Needs the trigger to be live; its own use does not run |
| `avatar.mana = 20` `avatar.mana += 5` | 52, 5F | the Avatar's mana. `-= n` with less than n left **fills** it: test `if (avatar.mana < n)` first |
| `avatar.max_mana += 1` `-= 1` | 52 | the most mana the Avatar can have, and the mana with it |
| `avatar.wear_armor(6)` | 3E | the Avatar wears the whole set 6 (0 to 11) |
| `avatar.water_breathing(ON)` `(OFF)` | 60 | the Avatar needs no air under water |
| `avatar.controls(OFF)` `(ON)` | 5E | takes the controls from the player, gives them back |
| `sound(223, channel: 1)` `loop_sound(84, channel: 2)` `stop_sound(1)` | 33, 4C, 4D | sounds heard everywhere; a channel (1 to 7) can be stopped |
| `music(2, fade: 2s)` `stop_music(fade: 2s)` | 35, 36 | music for the trigger's link |
| `screen_black()` `screen_clear()` `fade_out(3ms, 5ms)` `fade_in(20ms, 10ms)` | 63 | black over the screen: at once, or in 255 steps of so many ms, in the middle and in the corners (`fade_out` goes to black) |
| `camera_keeps(NPCS_ACTIVE \| OBJECTS_SHOWN)` | 5C | what stays awake far from the Avatar while a camera scene runs; `camera_keeps(0)` neither |
| `npcs_to_combat()` | 34 | every NPC that is not fighting gets the combat activity |
| `fire_missile(FIREBALL, aim: AVATAR, class == Markers, link)` | 2A | the trigger shoots. Kinds `FIREBALL`, `ARROW`, `ORB`, `GLOW`, `TYPE_5239` and so on, or a number: only `FIREBALL` (10 to 49) and `ARROW` (5 to 19) hurt by themselves; aims `NEAREST` (the nearest matching object), `AVATAR`, `FORWARD`, `DIRECTION` (with `direction: n`) |
| `avatar.attribute[2] += 1` `-= 1` `= 3` | 62 | one of eight numbers from 0 to 3: 0 strength, 1 dexterity, 2 intelligence, 3 fists, 4 one-handed, 5 two-handed, 6 staff, 7 ranged. Changing 0 sets the largest health to 30 a point (30 at 0) and heals; changing 2 sets the largest mana to 10 a point (10 at 0) and fills it |

### Actions on objects

Written as `each(selection).something`:

A marker (`glide_to`, `put_at`, `push_to`, `follow_path`, `cast`, `effect`) is looked for within 10 points of the object, each way
in x and in row; `range` does not change that. Without one, `glide_to`, `put_at` and `push_to` do nothing, `follow_path` ends,
and `cast` goes to the object itself. `fight_...` and `face_...` look 11 points far, `fire_missile` 16.

| Statement | Op | Meaning |
|---|---|---|
| `.activate(n)` | 01 | the class's usecode event 2 ("activate") with parameter n |
| `.move(2.5s, GLIDE \| STRAIGHT \| THEN_SCRIPT1)` | 01 | the same, for camera points: the move's time and parts (`GLIDE`, `STRAIGHT`, `BACK`, `THEN_SCRIPT1`, `THEN_SCRIPT2`) |
| `.run_script(OO1)` | 28 | run the objects' OO1, OO2, SF1 or SF2 trigger script |
| `.link = 120` `.link += 5` `.link -= 5` | 02, 57 | the objects' link |
| `.type = 641` | 04 | the objects become another type |
| `.variable = 3` `.variable += 1` | 18, 19 | the Variable property (0x3C) |
| `.variable = random(10)` | 27 | a random number below 10 |
| `.translucency = 128` `+= 16` `-= 16` | 41, 43 | 0 to 255 |
| `.scale = 1.5` `.scale_x += 0.1` | 42, 44 | all axes, or one or two (`scale_xy`), in steps of 0.01 up to 40.95 |
| `.hit_points = 5` `.hint_level = 2` `.quantity = 1` `.owner = 3` | 03 | the four properties op 03 can set, 0 to 4,095 |
| `.tint = rgb(31, 0, 0)` | 4E | the Tint (5 bits a channel, red highest) |
| `.fade_tint(rgb(31, 0, 0))` | 4E | one step of 10% toward the colour each time the script runs: from a zone once for each entry; run it from a timer to fade |
| `.set_flags(F)` `.clear_flags(F)` `.toggle_flags(F)` | 06, 07, 08 | object flags, by name or number |
| `.activity(n, target)` | 40 | NPCs: their activity and its target |
| `.model = 1239` | 05 | the objects' model |
| `.conceal(FADE_2S, sound: 7)` `.reveal(FADE_2S \| ANYWAY)` | 09, 0A | hides the objects, brings them back. `FADE_4S`, `FADE_2S`; `SIZE_4S`, `SIZE_2S` shrink or grow; sounds 1 to 8. For `reveal` and `create_copy`: `ANYWAY` even where something stands, `WAIT` until the place is free |
| `.destroy(...)` `.create_copy(...)` | 0B, 0C | deletes the objects; makes a visible copy of concealed ones |
| `.glide_to(7, 2.5s, LEVEL)` | 1B | slides to the marker with link 7. `LEVEL` keeps the height, `THROUGH` goes through everything, `WAIT` waits at an obstacle. SF1 at the end (the marker's too), SF2 when blocked. A time of 0 is 0.5 s. A thing that is not solid goes through everything |
| `.put_at(1168, IF_FREE)` | 1C | is at once at the marker with that link: `IF_FREE` (else SF2), `FREE_NEARBY`, `TURN` as the marker, `LEVEL`. With `IF_FREE` see "What takes the script's place" below |
| `.push_to(14, SPIN)` | 1E | a push toward the marker with link 14: `SPIN`, `SPIN_FAST`, `LEVEL`; `push_to(0)` only lets it fall |
| `.slide(160u, Z_PLUS)` `.slide_fast(160u, Z_PLUS \| X_MINUS)` | 2E, 54 | along the axes, in steps of 16 units, at 40 or 160 units a second (`DOUBLE`: twice that); `THROUGH`, `WAIT`. It goes one step less than written: 4 units, 8 with `DOUBLE`; `slide_fast` 16, and 32 with `DOUBLE` (an odd number of 16s loses 16 more) |
| `.turn(90, time: 2s)` `.tilt_x(-30)` `.tilt_y(30, ABSOLUTE)` | 22, 24, 25 | round the upright axis, the object's x or y; without a time at once, and then `ABSOLUTE` sets the rotation (with a time it would do nothing, so that is an error). SF1 at the end, SF2 when blocked. Without a time see "What takes the script's place" below |
| `.trigger_faces(180, time: 1s)` | 1D | the **trigger** turns to the nearest of the objects, plus 180 degrees; then runs its SF1, or SF2 when blocked |
| `.float(circle: 1.6u, height: 2u)` | 38 | bobs and circles until it is unloaded (`REVERSE`) |
| `.follow_path(107, slowness: 13)` | 39 | along the markers 107, 108 ... and round again; ms for each unit, 0 is 1. When it is stopped the next marker is kept in property 0x48, and a later `follow_path` goes on from there |
| `.stop()` | 2B | ends all of these |
| `.effect(21, style: 4, first: SIZE_20, second: SIZE_40)` `.stop_effects()` | 0F, 10 | an effect at the object, or from it to the marker with its link + 1; two sizes the effect uses in its own way; `OWN_MODEL` |
| `.sound(51)` `.loop_sound(51)` `.stop_sound()` | 20, 26, 32 | the object's own sound of a category (0 to 255, `sfxcat.flx`: Open, Idle, Use ...); silent when the object's kind has none of that category |
| `.use(100)` `.close_windows()` | 30 | uses the object or talks to it, with a number its usecode reads; closes its windows |
| `.cast(8, marker: 21)` `.stop_casting(8)` | 49 | the object casts spell 8 at the marker with link 21, or at itself. Spells are 1 to 47; 0 and 48 up crash the game, 37 to 44 and 46 do nothing, 23 is for the Avatar only, 11 needs a person or creature as caster |
| `.trigger_casts(26)` `.trigger_stops_casting(26)` | 59 | the **trigger** casts at the object |
| `.damage(20, FIRE, NO_ATTACKER)` `.heal(20)` | 50 | kinds `SLASH BLUNT THRUST ARROW FIRE COLD MAGIC LIGHTNING` or a number; `ARMOR_HELPS`: armour and multipliers count. `heal`: NPCs |
| `.fight_avatar()` `.fight_link(13)` `.fight_type(27)` | 55 | NPCs attack the Avatar, or the nearest one with that link or type. Not a link or type the NPC has too: it would find itself |
| `.face_avatar()` `.face_link(153)` | 56 | NPCs turn to it |
| `.npc_state(PEACEFUL \| INVULNERABLE)` | 5D | `PEACEFUL`: neither fights nor is attacked; `INVULNERABLE`: cannot be hurt. What is not named is taken back; `npc_state(0)` both |
| `.storm(15, 8s)` | 3C | the storm moves to the object in so many seconds of the game clock, and gets stronger or weaker by the difference between the strength (0 to 15) and what is felt at the camera. So `storm(0, 10s)` ends a storm only when the Avatar stands in it. Not on map 61. `HALF_FOG` halves a second value |
| `.belongs_to_all_cells()` | 4A | a large object counts in every part of the map it reaches into |
| `.special(n)` | 3D | one of the game's built-in special functions, by name or number: `CLEANSE_SHRINE`, `TAKE_INVENTORY`, `LIE_DOWN` and so on. `DELETE_INVENTORY` cannot be undone, `END_GAME` takes all health (0 to 23 in the shipped scripts; 21 ends the script and every script that called it, but only while the Avatar or Raven is talking) |

### Tests

A test goes inside `if ( )`. Each is one op, and each allows only the comparisons the op can encode:

| Test | Op | Comparisons |
|---|---|---|
| `any(sel).variable > 3` | 1A | `<` `>`, 0 to 255 |
| `any(sel).translucency < 10` | 45 | `<` `>`, 0 to 255 |
| `any(sel).scale_x > 2.0` | 46, 47, 48 | `<` `>` |
| `any(sel).hit_points < 20` | 5A | `<` `>`, 0 to 4,095 |
| `any(sel).tint != rgb(31, 0, 0)` | 4F | `!=` only, and only `goto` label 1 or `end` |
| `any(sel).has_all_flags(F)` | 3B | the object has all of F |
| `any(sel).has_any_flags(F)` | 29 | the object has at least one of F |
| `count(sel) >= 2` | 15 | `==` `!=` `<` `>` `<=` `>=`, 0 to 255 |
| `count_flagged(sel) == 0` | 2D | the same; counts only objects with flag 0x4000 |
| `link == 7` `link + 2 == 7` | 2F | the same; `link` alone and `link + 0` both mean the script's link but are different bytes |
| `global[MET_LORD_BRITISH] > 2` | 0E, 5B | `<` `>`, 0 to 15 |
| `avatar.quantity(class == GoldKey) > 0` | 4B | `<` `>`, 0 to 4,095: how many the Avatar carries, containers included. It is the Quantity of the first match: 1 for a single thing without that property, 0 when there is none, and two separate keys still give 1. With a script's link other than 0 the thing needs that link number too, unless it is inside another; `link = 0` before the test drops that |
| `avatar.mana < 10` | 53 | `<` `>`, 0 to 4,095 |
| `avatar.attribute[2] > 2` | 61 | `<` `>`, 0 to 15; an attribute is never above 3 |
| `avatar.has_panel(BACKPACK \| SPELLBOOK)` | 58 | none: the Avatar has all of these: `HEALTH_BAR MANA_BAR BREATH_BAR COMPASS BACKPACK SPELLBOOK JOURNAL TOOLBELT` |
| `small_install()` | 64 | none: map 40 is missing, a cut-down copy of the game |
| `clock < 18:00` | 3A | `<` `>`, time of day |

A test whose comparison the op cannot encode (`any(sel).variable == 3`) is an error at its line, and the
message says which comparisons work.

## Fields the game ignores

Many shipped ops carry values in fields their command does not read: a class on `link = 21`, a link offset
on a label. They are kept so the bytes stay the same, written after the statement in brackets and shown
dimmed in the editor:

```c
link = 21 [A=Markers]
L1: [A=Statue_1051, L=+1]
movie(MOVIE_AMBUSH) [A=TrgZones]
```

`A=` is the A word (a class name or a number), `L=` the link field (`any`, `+n` or `-n`; `+0` is the usual
value and is not written). A statement only takes the fields it does not set itself.

Some of those fields are bits of a command's number (B) that the game does not look at. Commands written as a call keep
them as `ignored:`, so the bytes stay the same:

```c
each(class == 640, link).conceal(FADE_4S | SIZE_4S, ignored: 0x3000)
```

## Commands by number, and raw ops

Any command can be written by its number, `op_` and two hex digits, or as its three words:

```c
each(class == Statue_1051, link + 1).op_20(21)    // command 0x20 sent to objects, B = 21
op_33(0x2005) [A=TrgZones]                        // command 0x33 that the interpreter does itself
if (op_58(3)) goto L2                             // an interpreter test
raw(0x10FF, 0, 0)                                 // any op as its three words: op, A, B
```

The printer uses `op_XX(B)` only where B has bits the named form does not cover, and for 0x51, which does nothing in the
game; `raw(...)` for an op nothing else can write (end ops that are not the plain last one). In the shipped scripts that
is 127 `op_XX` lines and 15 `raw` lines, of 20,355. The calls are listed in one table, `TriggerForms.cs`, which the
printer, the compiler and the completion all read.

## Time

A script runs from start to end at once, in one game frame; no statement waits. A statement that takes time
starts it and the script goes on at the next statement in the same frame:

```c
each(class == CameraPoints, link + 1).move(2s, GLIDE | THEN_SCRIPT1)
each(class == 640, link).translucency = 0    // happens now, as the glide starts
```

Anything meant to happen after the glide goes in the script the camera point runs when it arrives
(`THEN_SCRIPT1`). That is how a scene chains its moves, and how an orbit is built: one camera point and one
script for each leg.

- **SF1 and SF2 are callbacks.** When a movie the script started ends, the trigger's SF1 runs (SF2 if the
  movie failed or was cut short). Moving an object to a marker and the other running actions run the
  object's SF1 when they finish and SF2 when they are blocked.
- `change_map` ends the script when the arrival is there; the compiler warns about statements after it. `special(21)` ends it
  only while the Avatar or Raven is talking.

**What takes the script's place.** A turn or tilt without a time runs the object's SF1 or SF2 script inside the running
one, and so does `put_at` with `IF_FREE` when the place is taken, and `movie` when the file is missing. The game does not
keep its place then. Afterwards the script's link and trigger are the object's, picked objects are forgotten (after `pick`
only the first one turns), and if the object has such a script, its statements stand where the rest of this one was. Put
these last, give the turn a time, or write `link = n` again after them. The compiler warns when a later statement needs the
link.

## The end of a script

The closing end op is not printed; the compiler always adds it (the game needs it: it reads a fixed 85 ops).
A script that does not end that way (two shipped scripts have no end op; a few others have an end op with
values in it, or more than one) is printed with its ops as they are, any end op among them as `raw(...)`, and
`no_end` as the last line, so it compiles back unchanged. A script
holds at most 84 statements.

## The script editor

Game > Trigger scripts (Ctrl+T) in the main window, or Script editor in the section Scenes.

- **The list** on the left has every script, with its op count and how many objects of the open map run it;
  ◆ marks the selected object's scripts. Filter by number, or show only this map's scripts.
- **New** makes an empty script in the first free slot after the shipped ones; **Delete** frees a slot (it
  says how many objects of this map run the script). **Apply** (Ctrl+Enter) compiles the text into the
  script. All three are undo steps of the open map: Ctrl+Z there takes them back, Ctrl+S saves
  TRIGGERS.FLX (keeping `.orig` the first time).
- **Check as you type:** errors are underlined red, warnings amber, and listed under the text; click one to
  go there, F8 goes to the next.
- **Completion:** after `each(...).` the actions, after `any(...).` the tests, after `class ==` the classes,
  inside the brackets of a command its words, inside `global[` the named globals, in `move(...)`, `options(...)`, `run_script(...)`, `movie(...)` and the flag
  calls their constants, after `goto` the labels, at the start of a line the statements. It opens by
  itself after two letters or a `.`; Ctrl+Space opens it anywhere.
- **Find** (Ctrl+F) and **Replace** (Ctrl+H).
- **Rename** (F2) on a label renames it in the script (Apply stores the name); on a class (after `class ==` or
  `A=`), a global (in `global[...]`) or a flag, it names it for every script and saves the user's names file.
  An empty name takes the user's name of a class away: the one it came with is back, or its number.
- **Globals** lists the globals the scripts set and test, how many scripts do each, and their names;
  double-click inserts one, F2 names it. **Symbols** lists this script's labels, classes and constants and
  every named class; double-click goes to a label or inserts a name.

## Open questions

- Whether to show `if (test) goto L1 ... L1:` patterns as `if (!test) { ... }` blocks once the language can be
  trusted to compile them back exactly.
