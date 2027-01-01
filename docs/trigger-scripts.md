# Trigger scripts: how the game runs them

Findings from reading u9.exe (GOG build) in Ghidra and capstone, checked by a second, independent reading
(2026-11-25). Groundwork for the trigger language (`trigger-language.md`). Everything here follows from the code. Addresses are virtual addresses in u9.exe.

Entries marked † come from a later reading, with the command forced in the running game through `tools/u9mon.py`
(`run`, which reports what changed in the records the script touched). On 2026-12-26 two readings made apart from each
other covered every command that had no name until then, and those marked † among the named ones they touch; they agreed
on all that is written here. "Live" means seen in the game: what does not say so has only been read.

## The machine

A script is a list of 6-byte ops `(u16 op, u16 A, u16 B)` in `static/TRIGGERS.FLX`. The interpreter is at
0x54F850; the commands it does not do itself go to 0x5510A0, once for each object that matches.

- **Command:** the op's low byte.
- **Link field:** the high byte's low 5 bits. 0x10 is +0, so offsets run from -15 to +15. 0 means "any link"
  for commands sent to objects, but **the current link** for 0x1F, 0x2A, 0x2F and 0x4B. The high byte's top
  3 bits are ignored (0 in all shipped data).
- **A:** its low 13 bits name the objects the op reaches, as a **usecode class** (0x1FFF: any). The game
  compares it with the usecode field (`TYPES.DAT` +4) of each object's type, not with the type. Most types
  are a class of their own (5,127 have their own number as usecode); class 2032 holds 16 types. On Britannia
  3,064 of 3,266 link-specific ops find an object by class, 2,669 by exact type. Some commands use A
  differently (see "What A means").
- **End:** command 0xFF. It is required: the game copies 0x1FE bytes (85 ops) into its buffer whatever the
  record's length, so a record without an end runs into stale ops. Shipped scripts 58 and 631 have none.

The class is what counts when the script names a link number too: an order to "3645" (a door type whose class is 1096) with
the door's link did nothing in the running port, the same order to 1096 opened it.

State while a script runs:

| State | What it is |
|---|---|
| **link** | starts as the triggering object's link; 0x11, 0x12 and 0x57 (on the trigger) change it |
| **range** | 0x500 object units (10 points) until 0x2C sets it. A square column: an object counts when both its x and its row are within the range of the trigger's (inclusive), at any height. At most 767 objects |
| **flag** (0xAE7C68) | cleared before every op; a test sets it or counts into it, and the same op branches on it |
| **options** (0x14) | which objects ops reach (below) |
| **jump count** | past 50 jumps in one run the game logs "Stopping Endless Trigger Loop!" and ends the script |

**Which objects an op reaches.** Only nonfixed objects (`nonfixed.N`) and NPCs: the search walks the map's
nonfixed list only (0x4C1AD0, mode 1), and fixed objects carry no link anyway. Of those, by default:

- objects with flag 0x10 or flag 0x40000. Flag 0x10 is set at run time when an object gets its live instance
  (0x4CBD80), so it is not in the map files; 0x40000 is on markers and zones, which never get one;
- not objects with both bits of 0x40100;
- **including** the triggering object itself.

Op 0x14 changes that: B & 1 clear leaves the trigger out (any 0x14 without bit 1 does: shipped B = 2, 4, 6,
204); B & 4 also reaches objects without flag 0x10 / 0x40000; B & 2 also reaches 0x40100 objects.

A = 0x1FFF with link field 0 (any class, any link) reaches nothing (0x5504EE).

**Scripts that never run.** An object whose link is 0 and whose type is 0x200 or more does not run its scripts
(0x54F8AB). On Britannia 12 of 1,768 objects with a trigger script have link 0.

**Entry labels.** The interpreter can start at the op 0x16 whose B matches a number it is given (0: the first
op). One caller passes a number: a globe pedestal (type 4817) starts its OO2 at the label (globe type - 4818), 0 to 7
for types 4818 to 4825 (0x637130); without that label nothing runs. All the others pass 0.

## Control flow

- **Labels:** op 0x16, label B. It is also sent to objects, but no object handles it.
- **Goto:** op 0x17 jumps to label B. Label 0, or a label the script lacks, ends the script.
- **Tests branch inside the same op**: when the flag ends up set, the op jumps to a label encoded in B.

| Commands | Test | Jump when the flag is set |
|---|---|---|
| 0x0E 0x3A 0x45 0x46 0x47 0x48 0x4B 0x53 0x58 0x5A 0x5B 0x61 0x64, and 0x29 0x3B | see the tables below | to label `B >> 13` |
| 0x1A | Variable vs `(B >> 4) & 0xFF`: B & 1 `<`, else `>` | to label `(B >> 1) & 7` |
| 0x15 0x2D 0x2F | the flag as a number compared with `B >> 8` by `B & 7`: 0 `==`, 1 `!=`, 2 `>`, 3 `<`, 4 `>=`, 5 `<=` (unsigned) | to label `(B >> 5) & 7` |
| 0x4F | Tint `!=` B & 0x7FFF | B & 0x8000: label 1, else the script ends |

Labels a test can reach are 1 to 7. In the "value vs limit" tests, B & 0x1000 set means `value < limit`, clear
means `value > limit` (checked for 0E/5B, 3A, 45, 46-48, 4B, 53, 5A, 61).

On the shipped TRIGGERS.FLX: of 2,229 jumps (tests and gotos, 0x4F aside), 1,451 name label 0 and 769 a
label the script has; 9 name a label it lacks (they end the script).

## Time

A script runs from start to end at once, in one game frame; no op waits. Anything that takes time is started
and the script goes on: a camera move, a movie (0x37), a sound, the processes of 0x1B, 0x2A, 0x2E, 0x38,
0x39, 0x54 and the timed forms of 0x22/0x24/0x25. Later steps happen through callbacks:

- A camera point runs its own script when its move ends (`CameraMove`, bits 0x2000 and 0x1000). Scenes chain
  this way.
- **SF Trigger 1 and 2 are success and failure callbacks.** When a movie ends (callback 0x54F7B0) the
  triggering object's SF1 runs, or SF2 when B > 12 or the movie failed or was cut short (nothing runs when
  movies are off, path "NONE"). The processes of 0x1B, 0x2E, 0x39 and timed 0x22/0x24/0x25 run the object's
  SF1 when done and SF2 when blocked.

**Nested scripts.** 0x01, 0x28 and 0x3D can run other scripts in the middle of a script. They save the
script's state (the pool at 0xAE7C70) and the outer script goes on afterwards. Two paths do **not** save it:
0x1C when the move is blocked (0x5514C8) and the immediate forms of 0x22/0x24/0x25 (0x550E50). They overwrite
the outer script's link, trigger, options and pick list even when the inner script number is 0 (then only the link for an
object without a link number and of type 512 or more), and its ops when it is not 0: the outer
script then carries on in the other script's bytes. 0x37 with a missing movie file is a third (it runs SF2 at once). The
compiler warns when a later op needs the link.

0x1F (change map), when it finds the arrival, starts the transfer and **ends the script at once**, skipping
the rest and the `once` (0x13) handling. When the map has no class 1134 object with the link, nothing happens and the
script goes on. After the change OO1 of the arrival marker runs, if its link is not 0.

Changes to properties are immediate. The one gradual form is 0x4E with B & 0x8000, which moves the Tint 10%
of the way each run and snaps within 0.05.

## What A means

| Path | A |
|---|---|
| commands sent to objects, by link or any link | usecode class |
| 0x21 gathering | usecode class |
| the op after a 0x21 | ignored (it works on the picked objects) |
| 0x4B | link 0 (effective): exact type; otherwise class (items inside containers: exact type) |
| 0x1F | ignored: the arrival is always class 1134 |
| 0x30 | compared with 0xD7 |
| 0x31 | NPC number |
| 0x2A | the target's class; an exact type counts too |
| the marker helpers of 0x0F, 0x1B, 0x1C, 0x1E (0x4C2DE0) | class 1134, whatever A says |

## Commands the interpreter does itself (38)

| Cmd | Name | B |
|---|---|---|
| 00 | nop | |
| 0D | set global | global B & 0x1FF = (B >> 9) & 0x7F (a 1,024-byte table at [0x1333E64]; scripts reach 0-511) |
| 0E | if global | global B & 0x1FF vs (B >> 9) & 7; jump B >> 13 |
| 5B | if global | as 0E with the value + 8 |
| 11 | link = | B (the op's link offset is ignored) |
| 12 | link += | B < 0x8000: + B, else − (B & 0x7FFF) |
| 13 | once | after the run, the trigger's link becomes 0; that silences it only for types 0x200 and above (see "Scripts that never run") |
| 14 | options | B & 1 keep the trigger, B & 2 also 0x40100 objects, B & 4 also objects without flag 0x10/0x40000 |
| 17 | goto | label B (0 ends) |
| 1F | change map | map B & 0xFF (0: this one); arrival: the class 1134 object with the current link (+ offset), map-wide; ends the script. B & 0x300 = 0x100: the teleport effect 0x3EB on the Avatar before and after; 0x8000: the Avatar arrives as far from the marker as from the marker with link − 1 here, and keeps the direction; 0x4000: on the same map, running processes go on |
| 21 | pick | B from 1 to 1023 (else nothing): gather up to B matching objects (random replacement once full, random(B+1), not uniform). The next **dispatched** op (label and no-op commands included) works on them, ignoring its own A, link and range. Interpreter ops and gotos do not take the list. An empty pick still swallows the next op |
| 2A | fire a missile † | a `FireMissleProcess` (0x657DA0) from the trigger. B >> 11 the kind (4 fireball, 5 arrow; 0 to 3 one family, 1 and 3 explode; the others below); B & 0x600: 0x200 at the nearest object of class A with the op's link within 0x800 units, 0x600 at the Avatar, 0x400 straight ahead, 0 along the direction in B's low 9 bits (three signed 3-bit numbers x, y, z). Live: script 2499 (B 0x2600, at the Avatar) killed the Avatar within 2 s |
| 2C | range | B × 128 units, or B & 0x7FFF with the top bit; 0 = 0x500 |
| 2F | if link | compare as 0x15 |
| 30 | A = 0xD7: use the trigger | needs the trigger's flag 0x10. B 0 silences what it is saying (0x4BDC60); B ≠ 0 starts Hawkwind's conversation in state B, with the trigger as the one who speaks: global 0x837BA4 = B, the trigger retyped to 0xD7 for a moment and used (0x4BEE70). Other A: sent to objects |
| 31 | NPC schedule | NPC A (< 352); B & 0x100: push schedule B & 0xFF on its stack, else replace the current one |
| 33 4C 4D | sound heard everywhere † | 33 once, 4C looped: sound B & 0x1FFF on channel B >> 13 (0: any free one); 4D ends the sound of channel B >> 13 |
| 35 36 | music † | 35: piece B & 0xFF for the trigger's link, faded in over (B >> 8) × 0.1 s; 36: ends the piece of the trigger's link, over B × 0.1 s |
| 34 | NPCs to combat † | every NPC that is not fighting (+0x40 is 0) gets the combat activity (0xFFFF), what the AI asks for when it notices an enemy. B unused. Live: no change seen with no enemy near |
| 37 | play movie | movie B: 0 `Column`, 1 `UAStandinLogoTreatment`, 2 `Intro`, 3 `Ambush`, 4 `Samhayne`, 5 `Raven`, 6 `armageddon`, 7 `goodEndgame`, 8 `maelstrom`, 9 `moongate`, 10 `prison`, 11 `pyros`, 12 `skaraBrae`; SF1 / SF2 run when it ends |
| 3A | if clock | minutes since midnight vs B & 0xFFF; jump B >> 13 |
| 3E | wear a set of armour † | the Avatar wears the whole set B (0x5B7220), without the interface sound. Live: B = 0, 1, 6 and 10 returned 1 |
| 3F | set / add clock | (B & 0x7FFF) × 9000; the top bit adds; clamps at 23:59 |
| 4B | if the Avatar carries | the Avatar's inventory, containers included (see "What A means"); the first match's Quantity (1 when it has none, 0 when nothing matches) vs B & 0xFFF; no range |
| 52 | set Avatar mana | B & 0x3000 = 0: B & 0xFFF, capped by max mana (+0x3C); 0x1000: raises max mana (and mana) by B & 0xFFF; 0x2000 or 0x3000: lowers it. Live †: B 0x1001 took mana, max mana and +0x3E from 10 to 11 |
| 5F | add to it | B & 0xFF; B & 0x8000 adds, clear subtracts; no floor (below 0 ends at the cap) |
| 53 | if it | vs B & 0xFFF; jump B >> 13 |
| 5C | awake during camera scenes † | while a camera scene runs: B & 1, NPCs far from the Avatar go on thinking and moving; B & 2, far objects count as near. Both are set anew each time |
| 5E | player's controls † | `[0x131F668]+0x50` = 1 (the player cannot move the Avatar) when B & 1 is clear, 0 when set: the lock a map change uses. No shipped script uses 5E |
| 60 | Avatar breathes under water † | the Avatar's movement controller (`AvatarMovementCon::vf1E8`) byte +0x68D = 1 when B & 1 is clear, 0 when set; while it is 1 the air (NPC record +0xB4) is not used up. Live: in Britannia's underwater zone (link 1 at 660, 700) 60(0) refilled the air to 100, 60(1) let it fall again (100, 91, 77) |
| 61 | if Avatar attribute | attribute B & 0xF (0-7: three at +0x28.., five at +0x124..) vs (B >> 4) & 0xF |
| 62 | change Avatar attribute | attribute B & 0xF; (B >> 8) & 0xF: 0 +1 (to 3), 1 −1, 2 set (only to 0-3). Attribute 0 also sets the largest health to 30× (30 at 0) and heals, 2 the largest mana to 10× (10 at 0) and fills it, even when nothing changed; 8 and up go through a null pointer |
| 58 | if the Avatar has panel parts † | all parts of the screen panel ticked in B & 0xFF are owned: 1 health bar, 2 mana bar, 4 breath bar, 8 compass, 0x10 backpack, 0x20 spellbook, 0x40 journal, 0x80 toolbelt; none ticked: never |
| 63 | black over the screen † | the opacity goes from 0 to 255 (B & 0x80: back) in steps of B & 0x7F ms in the middle and (B >> 8) & 0x7F ms in the corners; either 0: black, or clear, at once |
| 64 | if the installation is cut down † | the program sets the value once when it starts: `static/fixed.40` is not there |

## Commands sent to objects (0x5510A0)

Property names are the editor's (`ObjectProperties.cs`).

| Cmd | Name | B |
|---|---|---|
| 01 | activate | the object's usecode event 2 with B as the order; camera points: `CameraMove`. Orders of gates, doors, lifts, force fields and lights: [exe-research.md](exe-research.md), section 12 |
| 02 | set link | B; on the trigger it also changes the script's link |
| 03 | set property | property `[Quantity, Hit Points, Owner, Hint Level][B & 0xF]` = B >> 4 (table 0x793138; 0 to 3 are meant, higher ones read what lies behind it; the shipped scripts use Hit Points and Hint Level) |
| 04 | set type | B |
| 05 | set model | the object's model (record +0x18) = B, through 0x4CD290 (`__thiscall(store, object, B, 0)`). Checked in the running game: Deceit 1's lever script 244 switched a Button's model 1222 → 1239 → 1222 |
| 06 07 08 | set / clear / **toggle** flags | B's bits mapped to object flags (below); 08 XORs them |
| 09 0B | conceal / destroy † | B & 3 fades out (1: 4 s, 2: 2 s); B & 0xC shrinks (4: 4 s, 8: 2 s); (B >> 4) & 0xF: one of eight appear / disappear sounds, which without fade or shrink delays it by 2 to 5 s. Types 1111 and 5608 are left out. 0B deletes the object; 09 sets the flags 0x40100 (dormant), and 0A brings it back |
| 0A 0C | reveal / create † | 0x54EC00 (the index's name `Trigger_Teleport` is wrong). 0A: only objects with both flags 0x40100: clears them and creates the live instance, usecode event 0xD; B & 3: 1 fades in over 4 s, 2 over 2 s; B & 0x4000 skips the free-space test; B & 0x8000 waits for the space (`WaitToCreate`) instead of giving up. B & 0xC grows it in (4: 4 s, 8: 2 s); (B >> 4) & 0xF a sound as for 09. 0C leaves the concealed object as a pattern and makes a visible copy of it (0x4C63E0), with the same fades. Watched in the game: at the ring of virtue statues south of Britain, the Compassion zone (link 70 at 540.59, 613.19) swaps a Glyph and a Rune of Compassion with the same link above the statue. Its OO A (617): `09(2)` on the glyph, `0A(0x4002)` on the rune, `20(51)` on the rune. Its OO B (622): the reverse. The flags changed as described at each run. At the pings for 617 (the runs with `20`), the user heard a shimmering "magic appear/disappear" sound. The objects themselves were not seen: the area had not finished loading |
| 0F | spawn an effect † | effect (B & 0x3F) + 1 at the object (`Effect_Spawn2` 0x60C300). When the byte table 0x7A35D8 is non-zero at index B & 0x3F (2, 10 and 12 among the first 16, so effects 3, 11 and 13), the effect is aimed at the class 1134 marker with the object's link + 1 within 0x500 units instead (`Effect_Spawn` 0x60C8E0). Style (B >> 7) & 7, + 1: 1 to 6 are colours and pieces. Two sizes from the table 0x793188 {1, 8, 20, 40, 90, 170, 300, 500}, picked by (B >> 10) & 7 and B >> 13; each effect uses them in its own way. What each effect looks like: [exe-research.md](exe-research.md), section 11. B & 0x40: the effect's pieces have the object's own model. Watched in the game: script 6591 (B 0xFD81: effect 2, style 4, sizes 500 and 500) at a marker on the sea west of Yew gave many bubbles, more with each run. Moonglow's script 918 (B 0x4485: effect 6, sizes 8 and 20) showed nothing visible |
| 10 | end effects † | all particle effects that hang on the object (0x50C2D0) stop sending out pieces; those already out live on. B unused |
| 15 | count | flag += 1 for each object reached (it skips 0x40100 objects, which are only reached with 0x14 B & 2) |
| 2D | count flagged | flag += 1 for each object with flag 0x4000 (not 0x40100) |
| 18 | Variable = | B (property 0x3C) |
| 19 | Variable += 1 | |
| 1A | if Variable | see the branch table |
| 27 | Variable = random | random below B, keeping its top bit |
| 1B | glide to marker | the class 1134 object within 0x500 units whose link is B >> 8, in (B & 0x1F) × 0.5 s, 0 being 0.5 s too; 0x20 waits at an obstacle (else SF2 and end), 0x40 keeps the height, 0x80 goes through everything; SF1 of the object and of the marker at the end |
| 1C | put at a marker | at once at the marker with link B >> 4; B & 3: 0 no test, 1 or 3 only if free (else SF2), 2 looks for a free place 5 to 25 units round it; 4 takes the marker's rotation; 8 keeps the height |
| 1E | push to a marker † | a physical push toward the marker with link B & 0xFF (0: no push, but the object can fall); (B >> 8) & 3: 1 a little random spin, 2 ten times as much; 0x400 level |
| 1D | trigger faces the nearest | the trigger turns to the nearest of the objects, plus B & 0x1FF degrees, in (B >> 11) × 0.5 s; the trigger's SF1 at the end, SF2 when blocked |
| 20 26 32 | sound | the object's sound, B a *category*, looked up through property 6 and `sfxassoc.flx`, not a sound number (exe-research.md, section 10; 20 plays, 26 the same with a last argument 1 (looped), 32 stops the object's sound: 0x538170) †. Heard in the game: 20(51) on the Rune of Compassion, a shimmering "magic" sound (at the same moment as a 0A fade-in, so the sound could also belong to the fade) |
| 22 24 25 | turn | round the upright axis (22), the object's x (24) or y axis (25): B & 0x1FF degrees, 0x200 the other way, in (B >> 11) × 0.5 s; 0 is at once, and then 0x400 makes it the new rotation instead of a turn (a timed turn with 0x400 ends in its constructor: no turn, no SF1 or SF2). SF1 at the end, SF2 when blocked. Live †: 22 on Britannia's windvane (script 1427) kept changing its rotation for the next 6 s |
| 28 | run script | the object's OO1, OO2, SF1 or SF2 (B & 3) |
| 29 | if has any flags | flag set when the object has any of B's mapped flags (B & 0x1FFF) |
| 3B | if has all flags | flag set when it has all of them |
| 2B | stop its processes † | 0x576E50(object, −1): every running process whose vf4C claims the object is ended (vf14), chained ones included. The engine calls it too when it teleports or moves an object and when an AI goes away. Watched in the game: at Yew's archery range the lever's OO A (script 2792, `1B` to the target) set the target sliding toward its marker (record +0x1C, the property chain, went from 0 to a new property). Its OO B (script 2793, `2B`) 1.5 s later stopped it about 74 units short and took the property away again. Pulled again, it moved on |
| 2E 54 | move along the axes † | an `AbsItemMover` (0x54B1D0): B & 3 x (1 +, 2 −), B & 0xC y (4, 8), B & 0x30 z (0x10, 0x20); (B >> 9) × 16 units less one step (the mover ends when its counter reaches 1; at least one step); 4 units every 100 ms, 0x100 twice as fast; 54 is 2E four times as fast. 0x40 goes through everything, 0x80 waits at an obstacle, else SF2 and end; SF1 at the end. Live: 2E (script 4997, B 0x1F60) lowered three objects 232 units within 2 s |
| 38 | float † | the drawn model bobs (once in 3 s) and circles (0.0005 radians a ms) for good, from a random phase; the object itself stays where it is: radius (B & 0x7F) × 0.2 units, 0x80 the other way round, height ((B >> 8) & 0x7F) × 0.2 units |
| 39 | follow a path † | along the class 1134 objects with links B & 0x7FF, + 1, + 2 ..., then round again; B >> 11: ms for each unit of the way. SF1 of marker and object at each, SF2 when blocked |
| 30 | use / talk | objects with flag 0x10 (A ≠ 0xD7): B 0 silences what they are saying (0x4BDC60); B ≠ 0 starts their conversation in state B (used with B in 0x837BA4; exe-research.md, section 9). Live †: 30(100) on Barny (script 6771) started a conversation: global 680 set, the Avatar's record +0x4A gained 0x1000 for about 15 s |
| 3C | storm to the object † | the centre of the storm moves to the object in B & 0x7FF seconds of the game clock (at least 1), changed by (B >> 12) / 15 less the strength felt at the camera (0 far away or underground), so 0 ends only a storm overhead; B & 0x800 halves the fog value; not on map 61 |
| 3D | special function | hard-coded function B of 0x548900 (shipped 0-23); 21 ends the script and all that called it, but only while NPC 0 or 9 is in a conversation |
| 40 | NPC activity | NPCs (types < 0x200): activity B & 0x7F, target (B >> 7) & 0x1FF; the numbers are in exe-research.md, section 9 |
| 41 | Translucency = | B & 0xFF (property 0x20) |
| 43 | Translucency += | B & 0xFF; B & 0x8000 subtracts; 0 to 255 |
| 45 | if Translucency | vs B & 0xFF |
| 42 | scale = | (B & 0xFFF) × 0.01; B & 0x1000 / 0x2000 / 0x4000 leave X / Y / Z out |
| 44 | scale += | the same; B & 0x8000 subtracts |
| 46 47 48 | if scale X / Y / Z | vs (B & 0xFFF) × 0.01 |
| 49 | cast a spell † | the object casts spell B & 0x3F (`SpellManager_Cast` 0x5ED950) at the class 1134 marker with link (B >> 7) & 0x1FF within 0x500 units (else at itself); B & 0x40: stop that spell of the object instead. The number is not tested: B & 0x3F must be 1 to 36, 45 or 47 (0 and 48 to 63 crash, 37 to 44 and 46 do nothing). 23 is made for the Avatar only; 11 needs a person or creature as caster. Live: 49(0xA88) heals Meranthon (spell 8, marker 21). What is seen: [exe-research.md](exe-research.md), section 13 |
| 59 | cast a spell at it † | the reverse of 49: the trigger casts spell B & 0x3F at each object; B & 0x40: stop the trigger's spell B & 0x3F |
| 4A | in every cell it reaches † | property 0x4C (Chunk Crossing) = 1, and the object is entered in each 1,024-unit cell its size reaches into, so a large one is handled from all of them. B unused |
| 4E | Tint = | 5-5-5 colour, red highest; B & 0x8000: 10% of the way toward it |
| 4F | if Tint differs | |
| 50 | damage † | amount B & 0xFF, kind B >> 12 (one bit each, as in `exe-research.md`: 0 slash, 1 blunt, 2 thrust, 3 arrow, 6 fire, 7 cold, 8 magic, 10 lightning), from the trigger; 0x100: nobody counts as the attacker; 0x400: the victim's armour and damage multipliers count; 0x800: an NPC gets the amount as hit points instead. Other objects: usecode event 6 with the amount. Live: 50(0xA064) on a Demon Triumvirate took the Avatar's HP to 0. That demon was probably not a live NPC there, so its record lookup gave record 0, the Avatar |
| 55 | NPC attacks † | B 0: the Avatar; else the nearest NPC with link B, or with B & 0x8000 of type B & 0x7FFF, within 0x580 units |
| 56 | NPC turns to | B 0: the Avatar; else the nearest object with link B within 0x580 units |
| 57 | link += | B & 0xFFF; B & 0x4000 subtracts; B & 0x8000: only on the trigger |
| 5A | if Hit Points | property 0x10 (NPCs: their record) vs B & 0xFFF |
| 5D | NPC's state † | B & 1: out of combat, neither fights nor is attacked; B & 2: cannot be hurt. A bit that is clear takes its state back |
| 51 | nothing | no code for it in either place; four shipped scripts have it, and no placed object runs them |

**Flag map** (0x7930D8 → 0x793108), used by 06, 07, 08, 29 and 3B:

| B bit | 0x1 | 0x2 | 0x4 | 0x8 | 0x20 | 0x100 | 0x200 | 0x400 | 0x800 | 0x1000 |
|---|---|---|---|---|---|---|---|---|---|---|
| object flag | 0x2 | 0x40 | 0x8 | 0x100 | 0x400 | 0x4000 | 0x8000 | 0x10000 | 0x20000 | 0x40000 |

B bits 0x10, 0x40 and 0x80 map to nothing. The flags of an object:

| flag | meaning |
|---|---|
| 0x1 | fixed object: no properties, cannot be used or dragged |
| 0x2 | solid |
| 0x4 | in limbo, on no map (only while running) |
| 0x8 | no reader found |
| 0x10 | has a live instance (only while running) |
| 0x20 | in the drawing list (only while running) |
| 0x40 | cannot be pointed at; a lamp with it gives no light |
| 0x80 | given or equipped by the game; deleted when its owner dies |
| 0x100 | with 0x40000: hidden until a script shows it. Alone on a creature: friend only of others that have it |
| 0x200 | inside a container |
| 0x400 | temporary: deleted when its area is unloaded |
| 0x800 | its window is open |
| 0x1000 | translucent |
| 0x2000 | does not block the camera (from type flag 0x08) |
| 0x4000 | on, open, in use. Generator and fog area: switched off. Zone: nothing on entering. Light source 1510: lit only at night |
| 0x8000 | locked (chest, door), under way (lift, gate). Zone: nothing on leaving |
| 0x10000 | by type. Zone: does not count an arrival by map change. Teleporter: takes everybody |
| 0x20000 | door open; a light that has burned before |
| 0x40000 | not drawn |
| 0x80000 | has a speech or sound playing |
| 0x100000 | entered in several cells |
| 0xFFC00000 | slot number while running; all set: none |

A trigger zone runs OO A once when somebody comes in and OO B once when they leave, nothing in between (0x4CEE60, 0x632C40).
The kinds of damage of command 50 (table 0x7931A8), 0 to 10: 0x1, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0x400.
The sizes of an effect (0F, table 0x793188), 0 to 7: 1, 8, 20, 40, 90, 170, 300, 500; each effect uses its two in its own way.

The missiles of 2A: 0 to 3 are type 2149 with a glow (4252), 1 and 3 explode, 2 and 3 fly at half the speed; 4 fire (4252), 10 to 49 damage;
5 arrow (1298), 5 to 19 damage; 6 and 9 type 2131 at two speeds; 7 type 5244; 8 type 5239; 10 to 13 types 5240 to 5243; 14 to 17 types 5245
to 5248; 18 to 31 nothing. Only 4 and 5 do damage by themselves (0x6569B0).

The special functions of 3D (0x548900): 0 starts a shrine's cleansing scene; 1 marks all lights for new work; 2 camera upside down, 3
upright; 4, 5, 6 a red, white, blue light on the object, 7 takes it away; 8 draws the weapon; 9 to 11 nothing; 12 Raven takes the Avatar's
things (story flag 378), 13 gives them back; 14 deletes everything carried except types 4881 and 5737; 15 lies down in the nearest bed (512
units), 16 gets up; 17 opens the journal and sets the health to 0; 18 a screen effect on the running camera move; 19 ends the camera move; 20
start values from flag 480; 21 ends the scripts; 22 puts the Avatar on the ship; 23 Raven's voyage begins.
