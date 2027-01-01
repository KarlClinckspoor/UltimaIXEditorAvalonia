# Modding Ultima IX: what can change, and how

Much of Ultima IX is hard-coded in `u9.exe`. This page sorts what a mod can change through data, what needs the
executable, and how executable changes can grow beyond swapping a few bytes. The facts behind it (addresses, layout)
are in [exe-research.md](exe-research.md); the mod package and manager in [mod-format.md](mod-format.md).

## What data can change (no executable work)

| Area | Files | Editor |
|---|---|---|
| Maps, objects, their properties and links | `static/fixed.N`, `runtime/nonfixed.N` | the editor |
| Terrain | `static/terrain.N` | the editor |
| Trigger scripts | `static/TRIGGERS.FLX` | the script editor (trigger language) |
| New maps | `static/terrain.N`, `static/fixed.N`, `runtime/nonfixed.N` with a free number up to 255 | Map > New map |
| Item types (weight, hit points, model…) | `static/TYPES.DAT` | Selected object panel |
| Characters and creatures (HP, defence, kind) | `runtime/NPC.FLX` | Combat balance window |
| Whole conversations (Linux port only) | `mods/<mod>/dialogue/*.txt`, also inside a `.u9mod` | Conversations window |
| Characters' names and homes | `runtime/NPC.FLX` | Characters and schedules window |
| What characters do through the day | `static/activity.flx` | Characters and schedules window |
| Which spells an NPC casts (only attacks, control and movement spells are ever chosen; not 23, which works on the player's crosshair) | properties 0x72 / 0x73 on the placed NPC | Properties panel |
| Dialogue text, books, item names, interface text | `static/text.flx`, `BOOKS-*.FLX`, `TYPENAME.FLX`, `misctext.flx` | Dialogue window, books in the section Properties, type names in Contents |
| Voices | `sound/Speech.flx` | Dialogue window (WAV import) |
| Models, textures, fonts | `static/sappear.flx`, `bitmap*.flx` | glTF round trip for models |

Saved games keep their own copies of the nonfixed objects of the maps visited, the NPC records, and the type values of people
and creatures (below 512), so changes there reach new games only. The types of things act in old saves too.

Textures exist three times: `bitmapsh.flx`, `bitmap16.flx` and `bitmapC.flx`, for 8-bit, 16-bit and compressed pictures. Each has a table of
headers (`sdInfo.flx`, `sdInfo16.flx`, `sdInfoC.flx`), from which the game takes size and number of frames. A changed texture must be written
into all of them, or it shows only in some of the video modes. Without an entry in the table of sizes the game draws its picture "default".

**New numbers.** A thing need not replace one of the game's. Tried on 2027-01-01 with the unchanged program in the Linux port: a type, a model and a texture with
numbers that were empty before were drawn, and the Avatar was stopped by the walls and stood on floor and roof. Needed: the type's entry in `TYPES.DAT` (class and flags
as a type of the same kind), its name, the model in `sappear.flx` and its size in `dimension.dat`, the texture and its entry in the table of sizes. Free are 338 types
(no name, no model, on no map; the game loads only types below 5,784), 4,236 models and 1,401 textures (both below 8,000). A game saved beside a new piece and loaded again has it as before.
The editor does all of this: Map > Add a piece from Blender.

## What is code

Conversation flow (which lines exist and where replies lead), creature AI per kind, what each spell does (one
C++ class per spell), the weapon, armour and natural-attack tables, damage multipliers, the spell table, font
choices, subtitle timing, and most quest logic.

## Changing the executable

`u9.exe` itself is never changed: U9GL recognises the game by its hash. Executable changes go into a copy,
`u9-mod.exe`, which the mod manager writes and starts.

The exe has no relocation table: it always loads at 0x400000 and every call, jump and data reference is a fixed
address. **Nothing can be moved or inserted**: one byte inserted in the middle would shift everything after it and
break thousands of references. Every technique below leaves existing code where it is.

1. **Change a value in place.** A constant in an instruction or a table entry is overwritten with a value of the
   same size. This is what the Combat balance window does for weapons, armour and natural attacks, and what mods
   carry today as executable patches (offset, old bytes, new bytes, note). Limits: the value must fit its
   encoding. A one-byte push (`6A xx`) holds −128..127, so a spell's damage written that way cannot become 200
   in place.
2. **Rewrite a function inside its own bytes.** When a function is only a long list of constants (the damage
   multipliers, the spell table), it can be replaced by a short copy loop plus a table of the values, in the same
   space. Every value then becomes a plain number of full size. The editor already does this for the damage
   multipliers, checked by emulating the rewritten code.
3. **Add a section and detour.** For new behaviour:
   - new code and data go into a **new section appended to the file** (the header has room for nine more section
     entries; the new section's address starts after 0xF38000). The file grows; no existing address moves;
   - the chosen spot in the old code gets a **5-byte jump or call** to the new code, which runs the instructions it
     replaced and jumps back. Only those 5 bytes of old code change;
   - the new code calls the game's functions and reads its globals at their fixed addresses, which never change.

   The game has almost no free space inside its code (one run of 352 filler bytes), so this is the only way to add
   more than a few instructions to the executable itself. It needs a 32-bit x86 compiler or assembler that builds
   for a fixed address, and an extension of the mod format: today's executable patches must keep the file the same
   length.
4. **Use the Linux port.** It reads tables, texts and conversations from text files, and its own code can be extended.
   What the original program cannot do belongs there; see below.

Techniques 1 and 2 stack well between mods (the manager merges non-overlapping patches). Technique 3 needs
care when two mods detour the same function.

## New behaviour: the port, not a DLL

A DLL loaded into the original program would work on Windows and under Wine only, so this project does not make one. New
behaviour comes from the Linux port, and the editor writes the text files the port reads (File > Export changes as text
mod). Mods of data files and small patches still work in the original program and in the port's loader.

## What every approach must respect

- **U9GL's signature sites** (six short code ranges it checks before hooking, listed in `src/U9.Mods/ExePatches.cs`):
  never patch them.
- **Saved games**: they store objects and NPC records. A mod that changes how saved objects are laid out, or adds
  objects of new kinds, breaks old saves; one that only changes behaviour does not.
- **New content needs its interface too.** A new spell needs a table entry, a class (its behaviour), a spellbook
  page and icon, reagents, a way to learn it, and the AI choosing it if creatures should cast it.
