# What u9.exe holds: research notes

Findings about the GOG `u9.exe` (4,593,152 bytes, SHA-256 `83915175…`) that the editor builds on. Each was found by
reading the disassembly and then checked by a second, independent pass before code used it; anything still unchecked
is marked **unaudited**. This file holds descriptions and addresses only, no decompiled code. The working notes,
scripts and disassembly dumps stay out of the repository (`analysis/`, ignored).

Address conventions: virtual addresses (VA) as the game sees them. File offsets: `.text` = VA − 0x400C00, `.rdata` =
VA − 0x401000, `.data` = VA − 0x401A00 (VAs from 0x837C00 up are uninitialised data, not in the file).

Confidence: **high** = read in code or data at the addresses given; **medium** = strong inference; **low** = guess.

## 1. Combat

Used by: `src/U9.Formats/Combat` (tables), `src/U9Editor.Core/CombatMath.cs` (rules), the Combat balance window.

### Where the numbers are

`TYPES.DAT` and the trigger scripts hold no combat stats. Weapon, shield and armour stats are fixed tables in
`u9.exe`; creature damage multipliers are written into memory by start-up code; creature HP and defence are in
`runtime/NPC.FLX`.

| Table | VA | File offset | Layout |
|---|---|---|---|
| Weapons T1 | 0x79F268 | 0x39D868 | 52 × 28 bytes: u32 type (low 16 bits compared), u32 class (0 fist, 1 one-handed, 2 two-handed, 3 staff/pole, 4 bow, 5 shield, 6 light), u32 min, u32 max (shield: block roll), f32 reach (bows: range), f32 hit-sphere radius, u32 effect when the Avatar equips it (0x4F42F0: 1 flames, 2 frost, 3 burst, 4 and 5 a model or glow, 6 lightning, 8 five more mana, 9 nothing, 10 glow, 11 torch) |
| Weapons T2 | 0x79F818 | 0x39DE18 | the blood-stained versions of 13 weapons, searched after T1; not exact twins (Broadsword 3780 has radius 10 against T1's 20; T2[11] is a suit of armour) |
| T1↔T2 pairs | 0x79F988 | 0x39DF88 | 13 pairs of u16: clean type, blood-stained type. The item in the hand is swapped by the first blow that lands on a creature that bleeds, also with 0 damage (0x4BA9E0), and swapped back when it is sheathed; every blow takes the numbers of the type it is then |
| Weapon classes | 0x79F1F8 | 0x39D7F8 | 7 × 16 bytes; field 2 the equipment slot |
| Attack modes | 0x79FA00 | 0x39E000 | 53 × 20 bytes (count u32 at VA 0x79FE24): key (type, or class when < 16), mode 0-3, blockable, damage flags, on-hit special. Looked up by type first, then by class |
| Avatar armour | 0x780C70 | 0x37F270 | 72 × 16 bytes = 6 slots × 12 levels: u32 type, u32 slot (0 helmet, 1 gauntlets, 2 leggings, 3 arms, 4 chest, 5 boots), u32 level, u8 min, u8 max |
| Natural attacks | 0x785738 | 0x383D38 | 28 × 24 bytes: u32 min, u32 max, f32 reach, f32 radius, u32 damage flags, u32 special; bone names at VA 0x7859D8 |
| Multipliers | 0x84E598 (memory) | built by code at VA 0x44A040–0x44B503 (file 0x49440) | 64 kinds × 11 f32, one per damage bit |
| Weapon trails | 0x79FE28 | 0x39E428 | 65 × 64 bytes keyed by type (row 0 for all others): look of the ribbon behind a swung weapon: segments, fades, two RGBA colours as f32 0-255, texture; read by 0x5B61E0. No part in damage |

Damage bits (attack-mode and natural-attack flags, and the multiplier columns): 0x1 slash, 0x2 blunt, 0x4 thrust,
0x8 arrow, 0x10 air, 0x20 earth, 0x40 fire, 0x80 cold (water), 0x100 direct harm, called magic elsewhere (falls, poison,
drowning, the spell Death; no flinch when it comes as environment damage), 0x200 blast (always with another bit, on what
bursts: dragon, gargoyle, gazer, sea monster, cannonball; the name is a guess from its users), 0x400 lightning.

**The multiplier code** is a run of `mov dword [abs], imm32` instructions and of eleven pushes followed by a call
to the helper at VA 0x449EB0 (which stores its eleven arguments, the last pushed first, at `ecx`). Thirty-five values
are pushed as a one-byte `push 0` and cannot change in place. The editor reads the table by walking this code
(checked against an emulation of it), changes the `imm32` constants in place, and, when a one-byte push must change,
rewrites the function (5,316 bytes) as `push esi; push edi; mov esi, table; mov edi, 0x84E598; mov ecx, 704; cld;
rep movsd; pop edi; pop esi; ret` with the 704 floats right after it. Emulating the rewritten function gives exactly
the edited values, with the stack and registers kept. Nothing else jumps into the function (its only reference is
the thunk at VA 0x449E80).

**Combining multipliers** (FUN_00449F10): for each set bit, sum the multipliers and multiply the non-zero ones. A sum
of 0 or less gives 0 (immune); no flags give 0. A creature's row is copied at spawn (FUN_00449FD0) by its kind,
NPC.FLX record +0x44. Kinds range −1..62; the 58 records of kind −1 get no AI object, so they have no row,
take no damage and never attack. A second factor by class and mode (this+0x17C) is always 1.0.

**The class × mode matrix** (2026-11-26; found, then audited by a second independent pass, every claim confirmed):
a second melee factor, per creature kind, by the attacker's weapon class and the attack mode, built but never
connected.

- **The table.** A static initialiser (VA 0x4143F0, reached from the CRT start-up list at .data 0x77F018 through
  the jump at 0x414280) calls a 16-float setter (0x4142B0) 64 times. It fills a global table at VA 0x837F10
  (uninitialised data) with 64 matrices of 4 × 4 floats, one per kind, at 0x837F10 + kind × 64. Every value is
  1.0, pushed as `push 0x3F800000` (1,008 five-byte pushes, editable in place), except kind 16. Kind 16's matrix
  is all 0.0, pushed as 16 `push 0` of two bytes each, and no NPC.FLX record has kind 16.
- **The copy that was dropped.** The AI base constructor (VA 0x43BFF0, also run for the Avatar, kind 0) fills its
  own matrix at +0x17C with 1.0 (0x414290). Near its end, at 0x43C2FB, it calls a loader at VA 0x4143C0 with the
  kind in `ecx` and the matrix in `edx`: the same arguments the next call, the multiplier-row copy at 0x449FD0,
  receives. The loader is a lone `ret` and 15 bytes of padding. A global getter for the table (VA 0x4143D0,
  32 bytes with padding) is never called. So every creature fights with an all-1.0 matrix.
- **The read.** Melee alone reads it, once (0x4F7BE9, getter 0x414330). It uses the defender's matrix: row = the
  attacker's weapon class, with shield 5 counted as one-handed 1; column = the attack mode 0-3 (attacker +0x38).
  It multiplies together with the damage-type multiplier. Bows, natural attacks and environment damage never read
  it.
- **When it is skipped.** Every damage function returns at once when the defender is the Avatar and the current map
  has the number at 0x7494D8 (14).
- **Rows that don't fit.** Bows (class 4) are sent away from melee at 0x4BB115, and unarmed attacks take the
  natural-attack path, so row 0 is unused in practice. Light items (class 6: types 0x23E-0x240 and 0x35F-0x360)
  sit in the bow slot and are not filtered out. Row 6 would read past the matrix into multiplier-row entries 8-10,
  and with mode 3 into the integer 10000 at +0x1E8, which as a float is about 1e-41: zero damage. The game's
  equip code never makes a light the current weapon (0x4BA080), so row 6 is not reached (**medium**). An item type found in neither weapon table
  leaves the class unwritten (whatever was on the stack).
- **Making it work (a proposal, not tested).** The loader slot and the uncalled getter after it are 48 contiguous
  bytes that nothing else references. A 23-byte copy fits there: esi = 0x837F10 + kind × 64, edi = edx, 16 ×
  `movsd` (the caller needs esi and edi kept). Since kind −1 creates no AI object and kinds stop at 62, the index stays inside the table. With the
  shipped all-1.0 values the game plays as before; editing the pushes then gives per-kind weapon resistances.

**`runtime/NPC.FLX`**: record 0 is 352 records × 316 bytes (room for 512 at run time). A creature's type number is its
record number; templates have 0x800 in +0x48 and spawned copies use 511 down to 353 (159 at once; a further one gets no AI). Fields: +0x04 name, +0x26 u8 default
defence, +0x28/+0x2C/+0x30 strength, dexterity, intelligence, +0x34/+0x36/+0x38 u16 HP, maximum, base maximum,
+0x3A/+0x3C/+0x3E mana, +0x44 i32 kind, +0x48 flags (bit 0 invulnerable, 0x20 dead, 0x800
template), +0xC4 flags (bit 2 protected for the moment, set by each hit for the milliseconds at +0xAC; 0x200 undead/demon, 0x400 outgoing damage × 1.1, which no record has: serpent venom sets it while it works, for weapons and natural attacks).
**Saved games carry all 512 NPC records and the TYPES.DAT entries 0 to 511 (people and creatures), so NPC.FLX changes reach
new games only.** Changed values of things (types from 512) act in old saves too. A save holds `nonfixed.N` only for maps
visited in that game, and never terrain or fixed objects.

### The damage rules

Random numbers: random(min, max) is `rand() × (max − min + 1) / 32767 + min` (FUN_005E88A0): uniform over min..max
(max + 1 one time in 32,768).

**Melee** (FUN_004F79D0):
1. Nothing when the defender is the Avatar and the current map is 14, the map of the Avatar's house (constant at VA
   0x7494D8). Natural attacks, bows and damage without a weapon have the same rule.
2. Base: the attacker's property 0x76 (Min/Max Damage: low 16 bits min, high max) when it has one, else random(weapon
   min, max). The property replaces the weapon.
3. × 1.0 (class/mode matrix) × the defender's multiplier for the attack's flags, truncated.
   Special 13 adds its 10 after the test for an invulnerable victim, so it hurts invulnerable undead and demons too.
4. Avatar attacker: + this+0x24C (5 with the Gauntlets of Fury) + 0/2/4/8 for strength 0-3.
5. × 1.1 when the attacker has +0xC4 bit 0x400.
6. − defence: the Avatar's armour (each worn piece's random(min, max), FUN_00413CA0) plus random(shield min, max) ×
   0.1; anyone else: property 0x77 (Min/Max Defense) when present, else random(0, record +0x26). No floor.
7. A block cancels the hit: while it is held, with (shield min + max) / 2 percent, from the front only. But the side of a
   blow is worked out with the attacker's rotation, so an attacker who looks at the victim counts as standing behind it,
   and a block almost never stops a blow. Arrows are never tested; the invulnerable take nothing; special 13 adds 10 against +0xC4 bit 0x200.
8. HP falls by the damage when it is above 0.

**Bows** (FUN_004F86B0): the same, with mode 0, no strength bonus, no × 1.1; specials 4 and 14 only. The range is
the smaller of the bow's reach and (strength + 1) × 1000 units. **Natural
attacks** (FUN_004F82F0): property 0x76, else the row; rows 0-2 (punch, kick, headbutt) are worked out from the
attacker's strength (+0x28): 2·Str+2, 3·(Str+1), 4·Str+4 (their min and max are unused). **Environment damage**
(FUN_004F89E0): multipliers and armour only when its flags have the value 4 (area damage, fire, spikes;
not direct hits of arrows and bolts, Freeze, falls and drowning); 0x77 ignored.

On-hit specials: 4 poison (adds random(0, damage) points, at most the present HP; each costs 1 HP, one every
8 s, 0x4F9850 and 0x4F9920), 12 fire burst, 13 +10 against undead and
demons, 14 damage to mana instead, 15 20% charm, 16 lightning visual, 17 20% freeze, 18 Glass Sword shatters into type
0x12B8. Blocking uses the class row only; the per-weapon "blockable" field is not read. Specials 5 (knocked down, 1 s), 6
(pushed back by two body radii), 7 (turns the crab Crusty over) and 11 (stunned 3 s; shuts a Wyrmguard down) act in the victim's
reaction to the hit (0x4BA7C0, 0x442830, 0x5B5CF0); only 8 has no reader. In the natural rows special 1, 2 and 3 choose punch,
kick and headbutt; a kick then counts as 6 and a headbutt as 11.

**Properties**: 0x10 is a breakable item's HP (else TYPES.DAT +0x0D; 0xFF indestructible) and a hazard's damage; on
NPCs it is the present hit points when they are loaded, at most the maximum (section 24). 0x14 holds a spell number in its high 16 bits. Unique NPCs read
0x76/0x77 from a global store ([[0x91F0E0]+0xD0]).

### Who attacks with what

Research of 2026-11-25, audited the same day (every claim confirmed); the Combat balance's defaults follow it.

- The kind picks an AI class (FUN_004F5DC0, jump table 0x4F6AD4); each class calls FUN_004FA110 with its natural-attack
  row. Kind −1 creates no AI object.
- Humanoid classes share the weapon dispatcher FUN_004BAD10: at start each class takes the first item of its map
  contents whose weapon class matches exactly (FUN_004B7F70), else creates a fixed default type (FUN_004F3B20):
  kind 36 Scimitar 4789; 22 Buckler 753 + Broadsword 1042; 42, 57, 61 Kite Shield 754 + Longsword 5388; 62 Shield
  2661 + Broadsword 1042; 15 Battleaxe 2640; 41 Spiked club 4940; 9 Gargoyle Staff 5389; 40 Staff 3692; 38 Novice bow
  4836. Each attack takes one of the four modes at random for 42, 57, 61 and 62; mode 3 is a bash with the shield (Kite
  Shield 754: 70-100). Kinds 15, 22 and 36 use modes 0-2, 41 only 0, and 40 sometimes kicks (row 13). Kinds 0, 14, 39, 49, 56 and 63 fight unarmed (rows 0-2); mages (39, 56) also cast the spells in their
  properties 0x72/0x73 (bit masks).
- Natural rows by kind: 1 → 26, 2 → 27, 3 and 25 → 6, 4 → 10 and 11 (two hits), 5 → 20, 8/47/48 → 7, 12 → 15, 13 → 17
  (mana only), 14 → 21, 17 → 19, 19 → 14, 20 → 5, 23 and 24 → 12, 52 → 24, 27 → 22, 44 → 23, 30 → 4,
  32 → 9, 55 → 16. No attack: −1, 16, 18, 21, 28, 29, 31, 33, 34, 35, 37, 50, 51, 58-60 (28, 29, 31 and
  51 carry row 4 only as the start value of the base class; 34, the peasants, run away within 500 units).
- Kinds 6, 7, 10, 11 and 46 (Slasher Demon, dragons, winged gargoyles, Zhah, Liche) attack with spells or effect
  objects. Their damage is rolled in code, with multiplier and armour, and property 0x76 does not change it: dragon breath
  35-55 (0x240, radius 70), winged gargoyle 10-20 (0x210, radius 50), Zhah's egg 10-15 (0x20, radius 70) and spell 47
  (10-20 blunt), Slasher Demon and Liche Lightning Bolt 22-25 (0x410; one that hits its target directly ignores multiplier
  and armour). So do the Gazer's bolts 15-25 (0x210, 0x220, 0x240 or 0x280, radius 50) and Fireball, the Creeper Plant's
  spit 30-40 (arrow, radius 30), the Hellhound's Fireball 30-35 and the Sea Monster's spit 20-35 (0x280, radius 50). Spell damage is a table built by FUN_005ECE90 through FUN_005ECC60 (47 spells,
  min/max bytes at +0x10/+0x11; e.g. Fireball 30-35, Lightning Bolt 22-25, Death 100). A caster adds 1 << Int when
  its record's +0x30 is 1-3 (0x5F0BC0); every NPC caster has 0 there, so only the Avatar gets the bonus.
- Unarmed strength: +0x28 read as a dword, so strength 3 gives 8/12/16. Three unarmed NPCs (Lydia 150, Batista 290,
  Creeper 197) hold byte-filled values there, which make some blows enormous (an instant kill) and others negative
  (medium; the calculator treats such strength as 0).
- Details checked by the audit: the Gazer hits with row 15 on animation 0x3F2 or 0x3F3 (0x4A6160); the Phase Spider's
  constructor writes row 25 (0x506614) but its first update replaces it with 12 (0x4A8842); kind 43 shares kind 33's class. No attack
  path leads from kinds −1, 16, 18, 21, 33, 35, 37, 50 or 58-60 (direct calls traced six levels; virtual calls not).
  No NPC.FLX record has the × 1.1 flag (tested at 0x4F8455 and 0x4F7C70).

## 2. Dialogue

Research of 2026-11-25, audited the same day (confirmed, with the corrections folded in below). Used by: `src/U9.Formats/Text`, the Dialogue window.

### Files

- **`static/text.flx`**: 7,656 records, each a NUL-terminated UTF-16LE line (the game measures it with `wcslen`, so
  the NUL must stay). Records ending "… .cpp : BEGIN FILE" mark where each conversation's source file began (266).
- **`static/text.dat`**: a hash table from a line's key to its text.flx index. `u32` bucket count (7,649), then per
  bucket a `u32` count and that many `{u32 bucket, u32 CRC, u32 index}`. Loaded by FUN_00545580 (FUN_004AF030);
  looked up by FUN_004AF230: bucket = (64·h + byte) mod 7,649 over the key, check = CRC-32/BZIP2 (polynomial
  0x04C11DB7, MSB first, preset 0xFFFFFFFF, inverted) over the key and its NUL. The key is `"<NPC record name> : "`
  or `"UI : "` followed by the 8-bit English literal compiled into the exe (FUN_00615FC0; prefixes from FUN_0061DE40,
  8,621 call sites, and FUN_0061DDE0, 340). Markers are keyed `"C:" + text` and never looked up. Rebuilding the
  file from these rules gives it back byte for byte; 28 records have keys whose literal is no longer in the exe.
  Matching TITAN's description (`titan/u9/text_keys.py`).
- **`sound/Speech.flx`**: record N voices line N (all 7,010). Header 0x3C bytes: u32 line, char[36] clip name
  (`Exferlem_07143.umt`), u32 data length, u32 rate, u32 bits, u32 channels, u32 codec. The codec factory
  FUN_004394A0 takes 0 raw PCM (no prefix: exactly the data length after the header), 1 EA-XA ADPCM, 2 EA MicroTalk
  (the game's own decoder at 0x439B20-0x43AF50). Any other value makes it return NULL, which FUN_00532970 then calls
  through without a check (0x5329C5): **a crash (null pointer), never write one**. Codec-2 data starts with a u32 sample
  count. The DirectSound buffer takes rate, bits and channels from the header (0x5329E1); remarks
  play as 3D sound, so clips must be mono. Every shipped clip is MicroTalk, 22,050 Hz, 16-bit mono: codec 0 is untried in
  the game.
- **`static/misctext.flx`**: interface strings, read by index (FUN_00616120; 145 call sites).
- Languages: `[Game] Language=` picks `text-fr.flx`, `speech-fr.flx` … for fr and de, and the joke translations
  `Tbrk/Mbrk/Tnbrk.<code>` in `static/` for br, vl, ns, fn, bf and jv (same indices).

### How a line reaches the screen

- The conversation logic is compiled C++: 246 `…ConversationProcess` classes (247 conversations with the questions), each a state machine that queues
  lines (FUN_0061DE40) and replies with their next states. Which replies exist and where they lead is code.
  A line for a template record (0x800 in +0x48) of whom nobody takes part crashes the game: 0x61DE40 finds no text and 0x618D90 uses it
  untested (tried on 2026-12-31: signal at 0x618DB9).
- A line object (FUN_00615A10) holds the literal, the text.flx string, its index, the speaker and a duration of 10.
  **What is shown is the text.flx string**, converted with `WideCharToMultiByte(CP_ACP)`: subtitles (SayProcess
  FUN_006175C0), reply choices (TopicsProcessor FUN_00619520) and journal lines. A key missing from text.dat shows
  the exe's English literal for 10 s with no voice.
- The chosen reply is matched back by comparing its displayed text with the queued replies, from the front of the list,
  where each new one is put (0x6161F0): of two alike the one given last wins, the upper one on the screen. So replies in
  one menu must differ after conversion to the code page, not only as literals. A typed answer (mantra, password) is
  compared with the shown text of its line too, without regard to case (0x61A1D0); a changed line changes the word the
  player must type. Only the moongates' words are the program's own.
- **Replies: at most 32 per menu, unchecked.** The copy loop (0x619A6E-0x619AB2) writes every queued reply into
  conv+0x10C / +0x18C; a 33rd overwrites the first line object and the pending typed question (conv+0x20C), which the
  next step deletes: a crash. A 36th overwrites the step number (conv+0x218). The list is emptied only when a menu
  closes, not at the end of a step, so replies given before a jump to another step count there too.
- The speaker's name (NPC.FLX record name) is part of the key but is not drawn. It is formatted into a 36-byte
  buffer, with " : " behind it, so names must stay at 32 characters or fewer.
- A key whose literal differs from the text.flx wording still uses the literal (index 182: "Gargoyles proudest" in
  the exe, "Gargoyles' proudest" in text.flx). An existing key with a record of length 0 behaves like a missing key; a record with only the end
  mark, as the editor writes for an empty line, shows an empty text.

### Text, fonts and limits

- Drawing is single-byte: each byte of the converted string is glyph `byte − 0x20` (0x5C79A3) of a 224-glyph bitmap
  font laid out as Windows-1252. CJK cannot be shown without changing the code; Latin-1 and the cp1252 quotes and
  dashes can (font 0x263 lacks only 7F, 80 €, 81, 8D, 8E Ž, 8F, 90, 9D, 9E ž, A0, A9 ©, AE ®, B5 µ, B6 ¶). What
  reaches the font depends on the player's ANSI code page; U+0092 (in lines 4257 and 5745) becomes "?".
- Pages: when a 14th line is needed, the 13th is cut behind its last ! . ; or ? and the rest goes to the next page. A last page of
  one line gets the last line of the page before. No shipped line is that long.
- Control bytes in the layout (FUN_005C7870, wrapped by 0x5C7E50, drawn by 0x5C5C00): 00 ends the text; 0A a new line;
  0B and 0D a new page; 09 four spaces; 0C nn the font slot (out of range: slot 0); 07 nn both bytes are skipped, no
  colour is kept or drawn. The rest stop the game: 08 counts as a break and as four spaces, but drawing it reads
  through a missing picture; the wrapper never gets past 01-06 and 0E-1F and adds lines to a table of 256 on the stack
  until it hangs or crashes. 07 or 0C as the last character skips the end of the text. No shipped line contains any of
  them.
- On a double-byte Windows code page the conversion buffer is only wcslen + 1 bytes (0x615B58): the conversion
  fails part way (tested with cp932), so a CJK patch would need a larger buffer as well as new fonts.
  What CJK support would take, with the prior work on it: [cjk-u9gl.md](cjk-u9gl.md).
- Fonts: 19 slots (table 0x7A1698, loaded by FUN_005C5940) from records of `bitmapsh.flx`, `bitmap16.flx` or
  `bitmapC.flx`, whichever texture mode is active (record 0x263 has the same metrics in all three). Line spacing
  adds −6 for slots 0-7 and −1 for 10-12 and 15-18. Subtitles and replies use slot 0, record 0x263 (cells up to
  25 × 21, lines 15 px apart; a glyph fits while x + advance < 600); the options screen probably slot 12, record 0x25E. Record layout: u32 max width, u32
  height, u32 count (224), u32 flags, 224 × {u32 offset, u32 size}, glyphs as bitmap frames. No size setting; drawn
  at native pixels, so smaller at higher resolutions. GDI draws only a debug window and a "Waiting for…" dialog.
- The subtitle box is 600 × 200 px (FUN_0041BBB0): lines wrap at 600 px, a page holds 13 lines, a click or Enter
  turns the page. The longest shipped line takes 8 lines. Up to 32 replies.

### Timing and sound

- A line without voice (or with voices off) stays 10 s **per page** unless its conversation gives it a time of its own:
  10 is what a line object starts with (0x615A86), and some conversations set another number of seconds (the timer is re-armed at
  each page turn, FUN_0041BD50), or until a click or Enter.
- A voiced line stays until its sound stops (FUN_0041C2E0 polls the DirectSound buffer), even if later pages were
  never shown: a click or Enter turns the page while the voice goes on, and on the last page ends both. Without one, a voiced
  line longer than 13 lines loses its tail.
- Lines of a conversation, spoken replies and questions play in 2D, remarks in passing in 3D at the speaker (unless said
  "everywhere"), at the SpeechVolume setting. There is no lip-sync data:
  the mouth just moves while the clip plays. `[Conversation] EnableAudio / EnableText / EnableConvoReplies` choose
  text, voice or both, and whether the Avatar speaks his replies.

## 3. Fonts

Read from the code (2026-11-25) and from the font records themselves.

- **Slots.** FUN_005C5940 loads 19 font slots, in order, from the table at VA 0x7A1698, out of whichever of
  `bitmap16.flx`, `bitmapsh.flx` or `bitmapC.flx` the texture mode uses (same metrics in all three):

  | Slot | Record | Cell | What uses it |
  |---|---|---|---|
  | 0-3, 5-9 | 0x263 | 25 × 21 | subtitles and reply menus (slot 0) |
  | 4 | 0x220 | 25 × 21 | the reply under the mouse; same shapes as 0x263 (1 to 7: the sign before the replies, by the character's number) |
  | 10, 11 | 0x25C, 0x25D | 22 × 18 | reagent descriptions in the spellbook (name, body) and the credits |
  | 12 | 0x25E | 21 × 15 | credits headings; probably the options screen labels (0x428970) |
  | 13, 14 | 0x202, 0x203 | 14 × 14, 18 × 17 | not found (see below) |
  | 15 | 0x261 | 18 × 17 | the Britannian rune alphabet (letters only) |
  | 16 | 0x262 | 19 × 19 | the Gargish script, moon phases, ankh, pentagram |
  | 17, 18 | 0x25F, 0x260 | 40 × 40 | illuminated drop capitals A-M and N-Z, drawn in the journal |

- **How a slot is chosen.** A text widget keeps its slot at +0x6C (constructor argument); text can switch slot
  inline with byte 0x0C followed by the slot number. The exe's own strings use 0x0C 0x0A / 0x0B (reagent
  descriptions at VA ~0x7847A4, the credits at ~0x781870), 0x0C 0x0C (credits headings) and 0x0C 0x11 / 0x0C 0x12
  followed by `%c` (journal drop capitals, ~0x7846B4 and ~0x784B98). Book texts switch with `` `f1 `` to
  `` `f5 `` (slots 11, 10, 12, 15 runes, 16 Gargish signs) and start a page with `` `p ``; 0x42E560 turns them into 0C nn and 0B.
  Without a switch a book uses slot 11, a sign or plaque slot 12.
- **Slots 13 and 14** (fonts 0x202 and 0x203) are selected by no inline switch, and no constant 13 or 14 reaches a
  text-widget constructor within three calls. Widgets are mostly created through virtual calls, so this does not
  prove them unused; logging the slot at layout time in the game would settle it.
- **Glyph coverage** (bytes 0x20-0xFF as Windows-1252; a glyph that draws nothing is a 1 × 1 transparent frame):
  - 0x263 and 0x220: everything but 7F, 80 €, 81, 8D, 8E Ž, 8F, 90, 9D, 9E ž, A0, A9 ©, AE ®, B5 µ, B6 ¶. Complete
    for Portuguese, Spanish, French, German and Italian letters.
  - 0x25C / 0x25D and 0x25E: all letters; some punctuation and symbols missing (ª, º, – — •, superscripts).
  - 0x202: no à, ò, ù, ú, Ñ, Ø, Ù, Þ, and almost nothing above `z`; 0x203: letters complete, punctuation above `z`
    mostly missing.
  - 0x261, 0x262, 0x25F, 0x260: special alphabets, letters only.

## 4. Spells: how they are defined (unaudited)

First reading of the decompile, 2026-11-25; the mechanics documents under `docs/mechanics/` go further once
checked.

- **The table.** Spell_BuildTable (VA 0x5ECE90, 1,881 bytes) calls Spell_Define (0x5ECC60) 47 times, every argument
  a constant pushed in the code: spell number, category (0 attack, 2 heal, 5 utility; 1 and 3 also occur),
  targeting flags, damage-type bits, minimum and maximum damage (bytes at +0x10/+0x11), a float (mana per second:
  Time Stop 20, Invisibility 1, Light 1/60), what appears to be the mana cost (Light 5, Fireball 15, Death 35), an
  8-bit mask that appears to be the reagents (Create Reagents 0xFF), a flag set for timed spells, the spell words and
  the name. Examples: Lightning Bolt lightning + 0x10 22-25; Fireball fire 30-35; Death 100; Acid Rain 10-85.
- **Encoding.** Most arguments are one-byte pushes (`6A xx`): a value can change in place within −128..127. Values
  above 127 (most reagent masks, pointers) are four-byte pushes. Changing a one-byte value beyond that range needs
  the same treatment as the damage multipliers: rewrite the builder as a copy from a table (the function is long
  enough for a short copy routine plus 47 records of about 36 bytes).
- **Behaviour.** Each spell is a class derived from `Spell` (vtable 0x754800, 25 virtual methods): 38 classes such
  as `SpellFireball`, `SpellTimeStop`, `SpellSummonDeamon`, named from the strings their constructors pass to
  Process_SetName (0x5DDC40). What a spell does lives in its class's methods, so new behaviour means new code.
- **Who casts.** An NPC's known spells are the bit masks in its properties 0x72 / 0x73 (bit k = spell k; data on
  the placed object). A caster adds 1 << Int to the damage when its record's +0x30 is 1-3; every NPC caster has 0
  there. Which spell an NPC chooses, and when, is AI code.

## 5. The executable as a whole: what patching can and cannot do

- **No relocations.** The image always loads at 0x400000 and its relocation table is stripped: every call, jump and
  data reference is a fixed address. Code can never be moved or have bytes inserted; it can only be overwritten in
  place or detoured.
- **Sections.** `.text` (VA 0x401000, 3.4 MB), `.rdata` (0x740000), `.data` (0x77F000; 12 MB in memory, 0.75 MB in
  the file), `_ADATA` (0x1336000), `.rsrc` (0x1337000). SizeOfImage 0xF38000. The 0x400-byte headers have 376 free
  bytes after the section table: room for 9 more section entries. The PE checksum is not checked by Windows for an
  exe.
- **Free space.** Almost none inside the code: one run of 352 filler bytes in `.text`. New code needs a new section
  at the end of the file (or a DLL).
- **Imports.** dshow.dll, DDRAW.dll, DSOUND.dll, WINMM.dll, KERNEL32.dll (127 functions, including LoadLibraryA and
  GetProcAddress), USER32, GDI32, ADVAPI32, Quartz, comdlg32. Entry point RVA 0x314920. The GOG install already
  puts its own `ddraw.dll` and `dshow.dll` in the game folder, and U9GL's is `dsound.dll`: the common
  "replace a system DLL" loading trick is taken three times over.

How these facts shape mods: [modding.md](modding.md).

## 6. Watching and driving the running game

`tools/u9mon.py` hooks these addresses with Frida (it changes no files). Everything below was checked on the
running game on 2026-11-25, on the test arena (map 91) and on Britannia, unless marked otherwise.

### The frame and the main loop

- The main loop pumps window messages (0x5D6F70) and then calls **Game_FrameUpdate 0x49F610** once a frame, as
  `__thiscall(world = [0x850228], 0)` (GameWindow::RunFrame; 0x5D6F70 is OFCApp::PumpMessages, `[0x850228]` the GameWindow object, `[0x850220]` 1 while
  a game is in play). Code run after it returns sits between two frames, on the game's own thread.
  World_ChangeMap and Trigger_RunScript both ran cleanly from there.
- `[0x850228]` is the world. `world+0xCC` is the current map's manager, and `manager+0x20` is its map number.
- `[0x850220]` is 1 while the game is in play. The interpreter does nothing unless it is 1.

### Map objects in memory

- A loaded map object **is its map-file record**: +4, +6, +8 x, y, z in its chunk, +0x0A type, +0x14 flags, and
  +0x1A link. The engine's link getter (0x4BEE30) returns +0x1A unless flag bit 0 is set. Records sit in 4 KB pages
  laid out like the file's pages. The page header (address & ~0xFFF) holds the chunk origin at +0x0C (x) and +0x10 (y),
  and the position getter (0x4BE730) adds it.
- So a placed object can be found in memory by scanning for its x, y, z and type (8 bytes from +4) plus its link at
  +0x1A. The monitor's `find` and `run` commands do this. Lord British's teleporter (type 2121, link 666) gave exactly
  one match.
- Objects that need it get a handle in a table at `[0x8515D0]`: entries of 12 bytes (+0 count of references, or the next free entry, +4 map slot,
  where −1 means free, +8 object pointer), with the capacity in `[0x8515CC]` (0x800 at first). AI and NPC code refers
  to objects by handle. The handle is the object's property 4. The high bits of +0x14 (`>> 21`) are something else:
  the object's slot among the loaded objects of its 8 x 8 point cell (0, 0x7FE and 0x7FF: none).

### Trigger scripts

- **Trigger_RunScript 0x54F850** is `__thiscall(state = [0xAE7C6C], object, which, label)`. `which` 0 or 1 runs the
  object's property **0x3E** (OO Trigger) slot A or B, and 2 or 3 runs its property **0x3B** (SF Trigger) slot A or B.
  `label` non-zero starts at the op 0x16 whose B matches it. It returns at once unless `[0x850220]` is 1 and state
  +0x38 is 0. During a run, state +8 holds the object and `[state]` the script's ops.
- **What a trigger zone needs to run its script** (type 1111, contact handler 0x632C40; found with a zone that did
  nothing, 2026-12-27, and checked in the Linux port): a link number other than 0 (0x54F850 returns at once for objects of
  type 512 and up without one), its flag 0x4000 clear (set: nothing on entering; 0x8000: nothing on leaving), and a Trigger
  Area property that is not 0. Values 1 and 2 of its lowest two bits let only the Avatar set it off, 3 only objects with the zone's
  link number; with 0 there any moving thing or character sets it off. With flag 0x10000 it is silent while a map change goes on.
  Links above 65,000 belong to the shrines: such a zone looks in a table of theirs and runs its SF scripts for the glyph and the
  relic, or nothing.
- **Command 4B** (what the Avatar carries) reads the Quantity property of the first match: 1 for a thing without that property
  (the default of 0x11, 0x4C9150), 0 when nothing matches. When a thing that is plainly in the pack is not found, the script's
  link is the likely reason: other than 0, the thing needs that link number too.
- **Replies in a conversation** are listed from the last one offered to the first, and the keys 1 to 9 count from the top
  (0x41C8A0). A line without a voice stays 10 seconds; Enter ends it (0x41BF50).
- **The loop head is 0x54F9C3.** There `esi` points at the current 6-byte op (u16 op, A, B), `ebx` is the state, and
  `ebp` holds the command byte. The next instruction clears Trigger_Flag (0xAE7C68). So the flag read at a loop head
  is what the previous op left.
- **Trigger_SendToObject 0x5510A0** is `__thiscall(state, command, op, object)`, called once for each matching object.
- **Command 3E.** Script 1814, the one op `3E` with B = 6 on the Lord British teleporter, called 0x5B7220 with ecx = 6
  (B) and got 1 back. It takes the looks of the armour parts from the model of that set and puts them on the Avatar's model, and sets the six
  armour levels to B where the game has a piece of that part and level, else to 0. The pieces themselves are not given. It always returns 1.
- **Forcing commands (session 3, 2026-11-25, not yet audited).** One short Britannia script for each unknown command
  was run with the monitor's `run`. Afterwards the monitor compared the 16-bit words of every record the script
  touched, the Avatar's NPC record and the globals table. It compared them at the end of the run and again 2 and
  6 seconds later. The commands named that way:
  - 2A fires a missile (`FireMissleProcess`);
  - 30 on an NPC starts a conversation;
  - 49 and 59 cast spells;
  - 50 deals damage, and its table at 0x7931A8 holds damage kinds, not sounds;
  - 52 sets mana;
  - 60 lets the Avatar breathe under water;
  - 2E's `AbsItemMover` moves objects;
  - 22 turns them.

  The details are in `trigger-scripts.md`, marked †. 09, 0A, 0F, 20, 2B, 33, 34, 3C, 55, 5C, 5D and 63 changed
  none of the watched bytes.
- **Watched by a person (session 4).** One command per game, with a sound on the PC at each run, and a person
  describing what they saw. These settled more commands:
  - 0F spawns particle effects (effect 2 at the largest size: bubbles, more with each run);
  - 2B stops an object's processes (an archery target stopped mid-slide);
  - 09 and 0A conceal and reveal dormant objects (flags 0x40100), with fades;
  - 20 plays the object's sound.

  The decompile index names the helpers of 09 and 0A `Trigger_Move` (0x54F350) and `Trigger_Teleport` (0x54EC00),
  but they conceal and reveal objects.
- **What the comparisons also showed:**
  - The Avatar's NPC record holds his position as u32s at +0x5C, +0x60 and +0x64 (object units), and his air at
    +0xB4. The air falls under water from 100 and is refilled while command 60's switch is on.
  - +0x3C is max mana. The word at +0x3E rose with it when command 52 raised the maximum.
  - Bit 0x1000 of +0x4A is set during a conversation.
  - A map object's record +0x10/+0x12 is its rotation: command 22 kept changing it on a windvane.
  - +0x1C (u32), the offset of its properties, got a value when command 2E started a mover on the object (a property was added), and went back to 0 shortly after
    command 10.
- Many scripts run without the Avatar touching anything. Near Lord British's castle, script 3197 (a type 1094 trigger)
  ran every frame, called from 0x654010's class: `cmd 29` to a type 2913 object, then op 0x17. Eight other type
  1094 triggers ran on arrival.

### Travel

- **Map_GetManager 0x4DF250** (`__fastcall(map)`) returns a map's manager and loads the map if needed. The terrain
  height function at 0x4E02A0 (`__thiscall(manager, tileX, tileY)`, tile = object units / 128) gives the ground.
- **World_ChangeMap 0x49ED20** is `__thiscall(world, manager, destObject, relative, location, rotation, sameMap)`.
  `location` is three floats in object units, or null to use `destObject`'s position. `rotation` is a quaternion
  (w, x, y, z), or null to take `destObject`'s. MapChanger::vf004 (0x54A590), the process behind script command 1F,
  calls it and then AllowSaving (0x522150), which lowers the counter that forbids saving and that it raised before, and clears `[0x131F668]+0x50`.
- The same sequence called between frames moved the Avatar from map 91 to Britannia (64516, 67498, 2599). The game
  kept running.

**A new game started somewhere else** (2026-12-26, in the Linux loader and under Wine with U9GL). With no save in the
folder the game starts a new one by itself: it plays movie 0 (`column.dat`), then `intro.dat`, and leaves out either when
its file is missing. The world is up when the first message loop runs; 0x4DF250 (a map by its number) and 0x49ED20 (the
Avatar to a map and point) can be called 2 s later. The Avatar keeps the pose of the opening scene, lying down, until the
first key. On the game's own starting map the clock is put to 6:20 within the first second, whatever start time is set at
0x51EBFA; with another starting map the set time stays (2026-12-28, read back in the Linux loader; what sets it was not looked
for). The clock is at +0xA8 of the object that 0x83D3B0 points to, and 0x42F020 sets it. The game writes and removes files in `runtime/` as it starts. 0x5DFEC0, which joins folder, subfolder and
file name, uses ten static buffers of 80 bytes in turn (0x13335B0) and checks no length: with a longer path (`Z:` and the
end included) it writes over the next buffer and what is behind them, and the game crashes there or later. So the folder's
own path may have some 53 characters; with 46 the game ran, with 57 and more it did not.

**The same without a loader or DLL** (2026-12-27). OFCApp's message loop calls PeekMessageA at 0x5D6FBA (`FF 15`, import
0x740374), and nothing else is on the way there. The editor's Play from here points that call, in the run's copy of u9.exe, at a
routine of its own in an added section. Once `[0x850228]` (world) and `[0x98F31C]` (NPC records) are there for 2 s, it calls
0x4DF250 and 0x49ED20 as above, and 2 s later 0x49B7C0 (invulnerable) and 0x49B7F0 (flying), with the arguments of a pressed
key. The rotation given to 0x49ED20 (w, x, y, z) turns the Avatar and the player's view: tried in the original program, without a turn
the Avatar walks north, turned 90 degrees counter-clockwise west. Under Wine 10 the Avatar stood on Britannia (59776, 64904, 2313) for a start at (59776, 64896), with GOG's ddraw.dll and
with Wine's own, with `Game Rasterizer` 2 and 3. A start straight in a dungeon (map 46) worked too.

**The detector zone's contact handler** (type 5608, 0x632EF0, read only) differs from the trigger zone's. The lowest two bits of
its Trigger Area: 0 runs its scripts, for the Avatar only; 1 runs none and sets a story flag while something is inside, 751 for
the wizard eye (type 234), 752 for the Avatar, 753 for type 5775 (a teleport marker); 2 and 3
do nothing. Flags 0x4000 and 0x8000 switch coming in and
going out off, as on trigger zones. **Medium**.

A zone without flag 0x40000 never goes off. All 89 detector zones and all trigger zones of the game have it, and all but one of its timers. **High**: seven zones that differed in one thing
each, with a standing and a lying Avatar; none ran until the flag was set (running port, 2027-01-01). A zone is also missed by an Avatar who lies, when it begins less than 39 units below the ground.

**Keys.** What is locked (flag 0x8000 on doors, chests and bags) opens when the Avatar who uses it carries a key (class 0x23D) with the same link number, and is then
unlocked. Number 0 is a number like the others: a key with 0 opens a door with 0, and no door with another number. **High**: two locked doors, used without a key, with a key of number 0 and with
a key of the first door's number (running port, 2027-01-01). Of the game's 239 locked things 32 have number 0, and of its 209 keys 89.

**Shop lists.** The trade window is the book window with a text of BOOKS-EN.FLX as its page: 0x42EC40 opens it for buying and 0x42EBC0 for selling, with the book's number. The reader (0x42C830) takes each
line that begins with #: a type number, the name between quotation marks, the price after $; lines with ! are skipped, and so is the first, the shop's name. It reads 100 things at most, and the
window shows six at a time. Which list a merchant opens stands as a number in that merchant's conversation. **High**: read in the decompiled source, and a changed line seen in
the window of the running port, 2027-01-01.

**The screen's fade.** Trigger command 63 (in 0x54F850) works on the weather object at 0x13206D8: it covers the screen at once
(0x5BEBC0), starts a slow change (0x5BE9B0: two rates and a direction) or ends the fade (0x5BEC10); 0x5BEA00 does one frame of
it. A new game's house is made black this way and then fades in. An Avatar who is sent to another map in between never gets
the fade-in and the screen stays black; this happened in about half the runs with the move at 2 s on a busy computer. 0x5BEC10
after the move puts it right. **High**: the object's direction was 0 at full black in the bad runs and -1 in the good ones,
and a screen made black on purpose stayed so without the call and cleared with it, in the original and the rebuilt program
(Linux port, 2026-12-29).

### Combat facts seen live

- **Npc_SubtractHP 0x4F1CC0** is a clamped u16 subtract on any record field. The damage paths use it on +0x34 (HP),
  and the mana code (0x5F0ED0) on +0x3A (mana).
- **SpellManager_Cast 0x5ED950** takes the spell number as its 2nd argument: the Liche cast 10, the Hellhound 15.
  The number is not tested. Tried in the original on 2026-12-31: 0 and 48 crash at 0x5ED993, 46 and 49 return 0 and nothing happens.
- **Hellhound** (Class_0074A458::vf004 0x4AFE40): it bites when the distance (vf084, world units minus both radii)
  is under 15. Otherwise it refills its mana to the maximum and casts Fireball (15) for 15 mana, and sets a 4000 ms
  timer. In the arena it cast every 4 to 40 s and hit about one cast in five to four in five, depending on the range.
- **0x4F97B0** puts a character that does not fight yet (+0x40 is 0) into the combat activity. It is called often, each time the
  notice test finds an enemy, and does nothing while the character fights.
- The friend test showed that creatures with different link numbers see each other as ENEMY in mode 1 (a team
  from the link).

## 7. How NPCs find their way (read in the decompile, 2026-11-25, not yet audited)

There is no navigation mesh and no precomputed grid for moving about. Movement has two layers: a road network for
long trips, and a search made on the spot for each move.

**Local moves: `NewPathfinder` (0x501D50, a process of 0x1C0 bytes).**
- **Who makes one:** the AI's movement calls (`AI_Base::vf0D0`, `vf0D4`, `vf064`) and the highway mover (below).
- **The grid:** each request builds a small grid of its own (0x503F70), laid along the line from the creature to its
  goal:
  - its cells are the creature's radius × √2 across, at most 64 units;
  - it runs at least 10 cells along the line and at most 15 across it;
  - each cell takes 0x28 bytes: grid x and y, flags, cost, f and h, the cell's position, the ground height found
    there, and a link in the open list.
- **The search:** A* (0x5044F0).
  - Each step costs 1. The heuristic is the Manhattan distance in cells to the goal cell. The open list is kept sorted
    by f = g + h. The four neighbours are tried, and a cell's direction bits (0x2, 0x4, 0x8, 0x10) record where it
    came from, so the path can be traced back (0x504390, 0x504840).
  - The search is spread over frames: each call expands a given number of cells.
  - It finishes when it reaches the cell flagged as the goal (0x20). The best cell so far (the smallest h) is kept, for movers that ask for it,
    in case the goal can't be reached.
- **What makes a cell walkable:** the creature's own physics body (+0x50) is moved to the cell's centre, the collision
  code is asked for the ground there (0x565920, 0x56EAB0), and the body is put back.
  - The cell is walkable when the height change from the cell before is under a step height (+0x40), or under a
    larger one (+0x48) where the slope is gentle (under +0x4C), and the slope is no steeper than +0x44. These limits
    come from the creature at construction: a value from its vf0B8 times its +0x1F8, and its +0x200; an angle of 5°
    (0.0873) is also stored.
  - A creature with flag 0x80000 (at +0x4C) treats every cell as walkable, at height 32767. Probably flyers.
  - So the level's geometry, terrain and placed models alike, is what blocks a path.
- The pathfinder's state, grid included, goes into savegames.
- When start and goal are in the same cell, the grid is dropped and the creature walks straight.

**Long trips: the highway network (`static/highway.dat`, loaded at 0x4B5730; `HighwayManager`).** The cost of a highway is a
32-bit number after the point count; what older notes call the unused word after it is its high half.
- **The file** (checked over the whole shipped file):
  - u32 node count (815) and u32 highway count (149);
  - the nodes, 12 bytes each: u32 id, u32 x, u32 y, in object units;
  - u32 size and the highways (2,612 bytes, used up exactly). Each highway is u16 from-node, to-node, node count,
    an i32 cost, then the u16 node ids in order. The first id is always the from-node and the last the to-node, and every
    id is one of the nodes.
  - The cost is the path length in object units divided by 16 (for example, 53508 → 53501: 8 nodes, 1,318 units,
    cost 82).
  - 311 of the 815 nodes lie on a highway.
- **The nodes are placed markers.** Node ids are the links of class 1134 markers, in 50000–64117. Node 53501's
  (42449, 32328) is exactly the position of Britannia's marker with link 53501, (331.63, 252.56) points × 128.
- **Who uses it:** NPC schedules (`NpcSchedule_Replace` 0x404B50, `NpcSchedule_Push` 0x404C40, and the activity
  code at 0x4036A0…0x4043D0) move NPCs between places along highways.
  - "HighwayManager : Out of moving npc slots!" means all of its 64 slots are taken.
  - "Npc trying to move on unknown highway (%d to %d)!" means a schedule names a node pair with no highway.
- **How a trip runs:** starting one (0x4B5B30) looks for the exact pair of ends and sets the speed: the cost divided by
  the wanted seconds, clamped to 1–30, or 7.5 when no time is given. The update (0x4B5E50) walks loaded NPCs with the
  pathfinder from node to node and moves far ones up to 512 units a step; a node is reached within 64 units. The end of a
  walk is handled at 0x4B6770 and a detour begins at 0x4B63D0. 0x4B6870 puts an NPC at a node at once, on another map
  too, and makes it its home. The marker is looked for on the Avatar's map only: elsewhere the NPC keeps its height and
  turn, and the marker's SF script A does not run.
- **Each leg** (0x4B4BA0) runs a pathfinder: `NewPathfinder` normally. `BeeLinePathFind` (0x4B4000), a straight line,
  is used only when `[0xAE7C9C]` is 1. Nothing in the code writes that, so it's a leftover developer switch.

**Scripted paths and patrols.**
- **Script command 0x39** (in `Trigger_SendToObject`) starts a `PathEggFollower` (0x54B8B0). It moves an object from
  marker to marker: the nearest class 1134 marker with the current link, then link + 1, and so on (0x54BA10).
  Markers with consecutive links make the path.
- **Patrols** (`ActivityPatrol::vf054`, 0x407AA0) walk between markers too. On arriving at one, they run its
  SF Trigger A script (seen live).
- In both, the walking between markers is again the pathfinder's job.

## 8. The object files: how the game hands out space (read in the decompile and audited, 2026-12-23)

The layout of `static/fixed.N` and `runtime/nonfixed.N` is in the comment on `ObjectMap`
(`src/U9.Formats/Objects/ObjectMap.cs`). This is what the game does with it. An independent pass read the same code
again, and the claims about the files hold on all 164 fixed and 164 nonfixed files shipped. The editor follows these
rules (`ObjectPages.cs`), because the game goes on from the lists it finds in the file.

**A page's free space** (high).
- Slots lie on a grid from +0x60. Page header +0x04 heads a list of free record slots, linked through each slot's first
  u32. In nonfixed files +0x08 heads a list of free 16-byte property segments, linked through their +0x04. Offsets are
  from the data start and 0 ends a list; page and chunk links are offset + 1.
- Records counted at +0x14, segments counted at +0x18 and the free slots add up to the page's capacity: 166 records of
  24 bytes, or 125 of 32. True of all 6,014 pages that are in a chunk.
- A new page (0x4D1490) has all its slots in the record list, lowest first. Freed slots keep their old bytes. The game
  sets the type 0x1FFF on a freed record, but that is no sign that a slot is free: only the lists say so.

**Handing out.** Records: page by page along the chunk, take the head of +0x04; when there is none, join all pairs of free
segments that make up a slot in that page and look again; then the next page. Segments: the head of +0x08, else split a
free record slot (the lower half is handed out, the upper half goes in the list). When no page has room, a new one goes to
the front of the chunk's chain and takes over the sixteen list heads.

**New pages** (0x4D13A0) come from the free page list; when that is empty the file grows by four pages, up to 0xC00000 bytes.
A page whose counts are both 0 goes back to that list (0x4D1B40), but only while the game is in play (global
0x850220). Shipped files do have empty pages in chunks. Some pages are in neither a chunk nor the free list (174 in the
fixed files, 695 in the nonfixed ones); the game never finds them.

**Loading and saving** (0x4D0DF0) treat pages as raw bytes. The data size in the header counts, not the file's length: in 14
shipped files they differ. A saved game has its own copy of the nonfixed files.

**Containers** (high).
- Property 5 (Contents) holds the first item's offset; the items are linked through +0x00, have flag 0x200, and hold their
  container's offset at +0x0C (all 407 shipped ones).
- An object moved to another chunk takes its property segments and its contents along, into the new chunk. A deleted object's
  contents are freed only when the caller asks for it.
- The offsets of contents can lie in map 0's file: the sign bit of an item's +0x10 says so. A unique NPC (a type below 0x200
  whose NPC.FLX record lacks bit 0x800 at +0x48) keeps its contents in `nonfixed.0` whatever map it stands on, so its
  property 5 must not be followed in that map's own file.
- `NPC.FLX` +0x00 is an offset into `nonfixed.0`, the NPC's own object record (219 are set). Those records must stay where
  they are.

**Links in properties.**
- 0x83, Creature Link Num: a real link. A generator gives it to each creature it makes (0x5E9A30, 0x4BEE10). High.
- 0x48, Path Egg Follow Link: where a `PathEggFollower` keeps its target in a saved game (written at 0x54B9C0, read and
  cleared at 0x54BA10). No shipped object has it. High.
- 0x15, Highway Links: two marker numbers. No code was found that reads it by its number (not proof that none does). NPC
  routes use the coordinates in `static/highway.dat` (0x4B5B30, 0x4B5E50, 0x4B6870), so markers pasted elsewhere do not
  become part of a highway. Medium.
- Property 4 (Handle) is a number of the running game and means nothing in a copy.

**What the editor did wrong up to version 0.0.6:** it took +0x04 for the end of a page's data. New records then lay across
free slots, and in most chunks tried the game's next new object there would have gone over them or over the next page's
header. Copies of containers shared the original's contents, and moved ones left them behind. Such files are recognised and
put right when a map is opened, and written with the next save.

**Seen in the running game** (2026-12-24, map 9, 42 bags copied, moved or pasted into one chunk, the game's own copy of the map
read from its memory soon after arrival). With the file written by the new code, the game had added about 150 records and
the chunk's lists, pages and bags were all in order. With the same kind of edit written by the old code, the game had
overwritten a page header, and the chunk's chain of pages led out of the file; after the repair, the old file held up too.
Tried since: coins taken out of a copied bag lie beside it, and a pasted generator makes its creature. Not tried: saving from the game's journal with such a map.

## 9. How characters move, gesture and speak in scenes (read in the decompile and checked, 2026-12-26)

What the editor's scene player is built on. Tables were compared with the bytes of the exe, speeds and lengths with the
animations themselves, and the speakers of all 581 lines with the names in their voice clips. What the game does with the
same scenes has not been filmed and compared. The code is in `ModelAnimation.cs`, `NpcMotion.cs` and `NpcSchedules.cs`
(`src/U9.Formats`), `SceneRun.cs` and `SceneTalk.cs` (`src/U9Editor.Core`).

### Animations

- `anim.flx` holds 857 animations: a track of turns and places for each limb of a `sappear.flx` model, and events with
  times (the end, the point where it loops and how far back it goes). The layout is in the comment on `ModelAnimation`.
- Models look along their −y. The body's own forward movement is in the root's track (limb 1), and it gives the walking
  speed: the common walk (188) covers about 97 units/s, 705 56, 174 126, and the run 173 274.
- A character's movement controller (`npc.flx` +0xB0) says what it stands and walks with (tables 0x78B330 and 0x78B360).
  Gestures are numbered through a table of 121 entries (0x77F6E8). Conversations have other numbers for theirs, 0 to 126, which one function
  (0x616E30) turns into animations; ten of them pick one of two or three by chance, and 104 ("squirm") is a movement on the back. Touching, taking and putting pick an animation by the
  height of the thing (0x77FFA8, 0x780000, 0x780058).

### Who is there

- Unique characters (types below 0x200) are not in a map's own file. When a map loads, the game makes them from `npc.flx`
  and map 0's file (0x4F2620, 0x4F2310): +0x58 is the map, +0x5C and +0x60 the place, the low 16 bits after it the height,
  +0x24 the sex, +0x6C to +0x6E the size in percent along each axis. So a scene's speaker can be missing in the map file.

### Activities (script command 0x40)

- The number is B & 0x7F and the target (B >> 7) & 0x1FF. A character has one slot for an activity asked for: of several in
  the same frame, the last counts.
- 4, 35 and 36 walk the markers with the target's link, link + 1 and so on, looked for within 0x500 units along x and
  along y (a square); a marker is reached at 64 units, and then its SF Trigger A runs. When the next link is not in sight,
  the first one is looked for again (0x407AA0): with one marker they walk all the way to it and stay, with several they
  go round if the first is in sight of the last, else the activity ends. 24 makes gesture *target*; 25, 26 and 27 touch, take and put; 28 turns
  to the target (when more than 30° off, 180° a second); 20 prays, 23 listens, 30 sails a ship, 31 sits, 32 sleeps, 3 wanders;
  0 goes back to what the schedule says.
- Schedules (`activity.flx`): an entry with tag 9 runs the character's own script of that number, tag 5 uses the character
  with it.

### Talk that scripts start

- Command 0x30 with a number B starts the character's compiled conversation in state B. B = 0 cuts off what is being said.
  With A = 0xD7 the voice is Hawkwind's: the Ankh in the opening speaks this way.
- The conversations are code, so the editor carries a table of what the shipped scripts' numbers lead to: speakers, line
  numbers and seconds, no text (`Data/talk.tsv`). Where a conversation asks about the game so far, the table holds the
  longest way and marks the line; in a new game some of these talks are shorter or silent.
- A line lasts as long as its voice. Lines that are not marked as remarks take the camera to the speaker, which ends the
  scene's running camera move *without* its script (the move's constructor is at 0x546FD0).

### Timers

- An object of type 1094 counts property 0x3F: A holds options (1 repeats, 2 waits for a script to start it, bits 4 to 7 a
  pause in tenths of the time), B × 10 ms the time. Activating it with 0x8000 starts it, otherwise stops it. With a pause, OO
  Trigger A runs after the pause and B after the rest; without one, A after the whole time.

## 10. Sounds (read in the decompile and checked, 2026-12-26)

The decoder was compared with a second one written apart from it. The tables were read whole: every sound that scripts start
in the 519 scenes was looked up and mixed. How loud things are next to the running game has not been compared by ear. The code
is in `src/U9.Formats/Sound` and `SceneSoundtrack.cs` (`src/U9Editor.Core`).

- `sfx.flx` (1,750 sounds) and `music.flx` (40 pieces) have the 0x3C-byte clip header of `Speech.flx`. Codec 0 is plain 16-bit,
  codec 1 is EA-XA ADPCM (0x43B210): 28 samples in 15 bytes a channel; the layout is in the comment on `EaXa`. All are 22,050 Hz.
  Sounds with a place must be mono.
- **From an object to a sound** (0x4C0D30, 0x531D60). The object has a template: its own (property 6, when the top bit is set),
  else that of its type in `sfxassoc.flx`, else that of its type's usecode class. A template (`SFXTMPL.FLX`) has sounds by
  category (`sfxcat.flx`: "Open", "Idle", "Spell FX 1"). Among those for the hour of the day one is picked by weight. Its
  pitch is off by a random part of the sound's spread, within 70 to 130 percent. An object has one sound at a time.
- **How loud** (0x535B20, 0x532970). Volumes are percents, half as many being 6 dB less. A sound with a place uses DirectSound's
  3D with 64 object units to the metre: full up to the template's near distance (at least `MinDist`), then near / distance,
  silent beyond the far distance (25 m, so 12.5 points, for most). The Avatar's own sounds are `AvatarOffset` quieter. The ear is
  at the Avatar's head, during camera moves and talk at the camera (0x53AE60).
- `Options.ini` limits how many play at once: 9 of objects (ASoundCount) and 3 at fixed places (NASoundCount), the nearest first.
  The editor plays them all.
- **Appearing and vanishing** (script commands 09 to 0C, bits 4 to 7 of B) take the template "Appear Disappear", with a category
  for each number (tables 0x792F64 and 0x792FFC). What vanishes with a sound is hidden at once, or when its fade ends. Only its
  record waits until the sound is over, 2, 3 or 5 s at most (by the number).
- **Music** (0x5393F0): each piece has an owner and a priority; the first of the list is heard and loops, the others fade out.

## 11. Effects (read in the decompile and checked, 2026-12-26)

The particle engine behind script commands 0F and 10. The code is in `SceneEffects.cs` (`src/U9Editor.Core`), written from
the behaviour described here. Compared with the decompile by a second reader; not compared side by side with the running game.

- **Pieces** are ordinary typed models. An effect moves in steps of 66 ms (update 0x513FD0, start 0x514AE0, stop 0x5147A0,
  defaults 0x512850). A piece has a life, a speed, a size that can grow or shrink, and fades in and out. It can carry forces
  (0x50C560), a light, and a piece that it sends out in turn; the senders are often not seen themselves. The game stops
  effects that are off the screen; the editor does not.
- **Recipes** (0x60CBE0), by number as commands count them (the byte's low 6 bits, + 1):

| Effect | What is seen |
|---|---|
| 2 | bubbles that rise and burst at the water's surface (0x4B21F0: the water of that cell, local water too, never the ground) and leave a ripple |
| 3 | lightning to the marker: three models for 5 steps, with a pale violet light. Its radius is 1500 for the first step; after that only the lowest byte of the radius worked out is kept, so it is 0 to 255 by chance |
| 6 | fire: 5 pieces a step (type 4493), an orange light. With an odd second size it also smokes after 15 steps. It sits on the model's marker polygon 50 where there is one (the editor uses the object's place) |
| 8 | smoke (type 4494), black by its model's face colour |
| 10 | explosions (type 4253) every second step for 4 steps and 4 more for each step of the size, a light of radius 800 |
| 21 | sparks that fly off and fall |
| 25 | a glow rising in two heights; a third kind the game makes is never visible |
| 27, 28 | pieces that whirl round the object, or into it. When the effect is ended they fly straight on |
| 47 | the object fades in inside a pillar of light (type 3739) with a cyan tint and glitter (4383), and it fades out again when it is more than 99 units from the middle of where its body was. The pillar is as high and wide as the object's body (below); an effect ended by a script leaves the object seen (this depends on which slots of the piece table are free) |
| 4 | the recipe of a spell (140, stage 3); not in the editor |

- **Styles** 1 to 6 pick the piece: types 0x10DF, 0x111F, 0x10A1, 0x10AD, one of 0x11AE to 0x11B0, one of 0x1361 to 0x1363;
  else 0x107E. With the object's own model (B & 0x40) that takes the first place; styles 5 and 6 keep their other two.
- **A model's body** in the game is an upright cylinder, height at +0x14 and radius at +0x18 of its `sappear.flx` record
  (0x5A5830). An object's scale does not change it, except for creatures (0x57C760).
- **Models that face the camera**: in a `sappear.flx` model's level of detail, flag 0x20 at +4 turns it fully to the camera and
  0x80 only about the upright (0x5A6680, 0x5A64B0).
- **Materials** (+4 of a mesh's material): 4 colour key, 8 blended by the texture, 0x10 animated, 0x800 added to what is
  behind (only together with 8 or 0x400, or an opacity below 255). An animated one has its first and last frame at +0xE and +0xF, frames a second at +0x11 and the way at +0x12
  (1 once, 2 round and round) (0x576830).
- **A face's colour** (+0x70, RGBA) multiplies its texture only when bit 0 of the face's flags (+0x54) is set; otherwise the
  face is lit white (0x4DA7B0, 0x4D9EE0). In the shipped `sappear.flx` every untextured face has the bit, 13,925 of 422,593
  textured ones do, and the blue 0xE56633 left over on 113,882 textured faces (dogs, beds, the bag) never comes with it.

## 12. Activated objects (read in the decompile and measured in the game, 2026-12-26)

The handlers stand in lists of pairs (Usecode_AddHandlers, 0x623CB0): event << 16 | type, then the handler's address. The
event is 0 examine, 2 a trigger's order, 3 use, 4 touch, 5 appear and leave, 6 damage, 8 put on or taken off, 10 model shown or hidden, 11 let go by the mouse, 12 dropped, 13 revealed, 14 concealed. So the "use" handlers tell
kinds of types apart, and types that share a usecode class (`TYPES.DAT` +4) share them: 0x63B8E0 opens doors (1096, 1097,
1098), 0x658060 containers (590, 1221, 1887, 1888, 2342, 3321), 0x5E8D40 is eating (40 types). The editor's kinds of types
come from here, the rest from names. High.

Script command 01 sends an object usecode event 2 with B as the order. The handler is that of the object's type, else of
its base type and so on up, else a default one (0x624370). Object flags hold the state. The scene player works out the ones below
(`SceneActivation.cs`, `SceneLift.cs`).

- **A lift with flag 0x4000** runs from the moment it is loaded, at speed 70, so the order "the other way" stops it.
- **Portcullis** (class 0x409, process 0x631910, on appearing 0x6313E0). Order: bit 0 down, else up; bits 1-2 speed, a
  step every 100, 50, 33 or 25 ms; bit 4 the other way than it is. Flag 0x4000 is "raised"; an order for the state it is
  in does nothing. A step is 3.2 units, cut to a whole number from its start; a full rise has 39 (124 units), counted
  from the height it had when it appeared (kept in property 0x3D). A full rise first plays "Open" to its end and only
  then moves, with "Transition" looped; all other moves start at once. "Close" ends the way down.
- **Sliding portcullis** (type 0xCD4, 0x632180, 0x632270, 0x632450). Order: 0 open, 1 shut, 2 the other way; nothing while
  it moves (flag 0x20000). Flags 0x18000 give the way in its own axes: 0 up, 0x8000 down (240 units), 0x10000 +x,
  0x18000 -x; else 180 units; 50 units a second. "Open" or "Close" is looped meanwhile.
- **Doors** (classes 0x448, 0x449, 0x44A; 0x63BD30). Order: 0 open, 1 shut, 2 the other way, + 0x8000 the other half too.
  It turns about its own axis: -z, +z, -y; the other way with flag 0x4000; a quarter turn takes 1 s, 3 s for types 0x13F0
  and 0x13F1, 4 s for 0x125C and 0x125D. An opening door does not stop at the quarter turn: that angle is given to the
  mover, but not the flag (0x10) that makes the mover heed it, so the door turns until it hits something. Measured: 89,
  95, 95, 110, 128, 146 and 175 degrees. A closing door has the flag, and stops when shut. Flag 0x20000 is "open". Flag 0x8000 is the lock: the Avatar's hand leaves the door shut, a script's order
  opens it (tried in the running port with type 3645 and a lever, 2027-01-01). A door with flag 1 and no property 0x3D stays. Order 0
  starts a timer (0x63CC30) that shuts the door after 30 s; order 1 ends it, order 2 does not. "Transition" is cut off
  when the door is open; "Close" is played when it is shut.
- **Lift** (class 0x7F0; 0x62AF30, track 0x505700, 0x506000, 0x5063F0). Order: bits 0-1 stop, start, the other way than it
  is, start on a new track; bits 2-3 at the end of the track 1 stop, 2 back and forth (as without an order), 3 from the
  start again; bits 4-7 speed in tens of units a second (70 without); bits 8-9 forward, back, turned round; bits 10-15
  added to the link of the first marker, which is property 0x3C if set, else the lift's own link. The track goes through
  the markers (class 0x46E) within 0xF00 units whose links count up from there: one Bezier curve over them all, each inner
  marker twice. The lift turns from marker to marker as they are turned. Further than 16 units (24 in height) from the
  track, it goes there first. At an end it runs that marker's script 2. "Reserved 0", then "Spell FX 1" looped.
  The lift runs its own script 1 when someone steps on it. That was seen only with the lift's link equal to its first marker's; with the first marker named in
  property 0x3C it did not start, by stepping or by being used. It carries whoever stands on it (up 500 units and down again, and 5 points along). It starts from 2 units
  above the ground; sunk into the ground it does not move. An Avatar sent from one lift straight onto another does not start the second. **High** for what was seen, in the running port, 2027-01-01.
- **Shooting and hurting by script**, seen there as well: `damage(10, FIRE)` at class 0 took 10 of 30 health, without armour; a fountain (type 0x745, flag 0x4000) gave 6 of 30 back.
  Command 2A aimed at the nearest marker of a link shoots at that marker, which makes shots straight into a place.
- **Force field** (type 0x8EB; 0x635850, 0x635940). 0 waiting (translucency 0xE6), 1 lit up (0x80), 2 gone (0xFF). One that is gone waits again when its area is
  loaded again: order 2 sets flag 0x8000, and the handler for appearing tests 0x10000.
- **Lights** (class 0x240; 0x6247D0). 0 the other way, 1 out, 2 lit, 4 flicker, 8 burnt out, 16 fuel. Flag 0x4000 is "lit".
  Going on runs the light's script 0, going out script 1; the sounds are "Reserved 0" and "Reserved 1" of the template
  "Torch" for every light. The flame hangs where the model marks it: the right-angled corner of a mount face of type 0x32
  (in a part's detail level: number of these faces +0x40, of their points +0x48, offsets +0x58 and +0x60, 0x7C bytes a
  face, type at +0x7A).
- **Area of light or fog** (type 0x1495, 0x5E98B0): 0 on, else off. The view does not draw these, so "off" is as shown.

Where the scene player differs, on purpose or because no shipped scene needs it: nothing stands in the way of what moves,
and what stands on a lift does not ride along; the Avatar near a door does not keep it open. For the same reason an
opening door stops at the quarter turn here, where the game's goes on to the next obstacle.
Fires of type 0x2ED and of torches are effect 6 in the game with `PoofFlames=1`, here the flame model that it has without.
A lamp post's (0x66D) two hanging lanterns do not change. A door with its shut angle stored in property 0x3D goes back to
where it stood. Levers (0x3FE), floating lanterns (0x3F7) and other lights are listed as "not shown".

Measured on 2026-12-26 in the unchanged u9.exe and in a rebuilt one, run without a window at 30 pictures a second, the
objects' records read ten times a second; the two gave the same numbers throughout. Against the scene player: lifts within
6 units on a straight track (map 24) and 2 on a curved one (map 41) for as long as they run; portcullises (maps 35, 46)
at the same height at the end, starting up to 0.3 s later; force fields and braziers in the same state; the trapdoor on
map 9 opens, and after 30 s shuts the short way in a second. Under Wine u9.exe gave the same end places for a lift, a
portcullis going down (it ends 3 units above its place when shut) and a sliding one, the same turn of a door within 2
degrees, and lit the brazier. Not seen: the gate of the scene on map 50 that starts at marker 254; started by hand, the
scene's camera did not get as far as the gate.

## 13. Spells in scenes (read in the decompile and measured in the game, 2026-12-26)

Script command 49 lets an object cast a spell. In the shipped scenes only two are cast: 15, Fireball (map 46), and 8, Light
Heal (map 9). The code is in `SceneSpells.cs` (`src/U9Editor.Core`), written from the behaviour described here.

- **Command.** The target is an object of type 0x6F6 made for 1 s at the marker, or the caster without a marker. For a
  caster of a type below 0x200 the spell is cast with flag 1 (0x5ED950): no mana is needed, and these two spells
  make no gesture then (nor do Stone, Light Heal, Lightning Bolt, Infernal Armor, Cure and Invisibility; all others do); only the effect is seen (0x5F5CB0, by spell and stage).
- **Limbs** that effects hang on, by number in `sappear.flx` and `anim.flx`: 13 torso, 20 left hand, 24 right hand.
- **Fireball** (0x64F840, stage 3). The ball (type 4252, half size, an orange light of radius 800) starts at the right hand
  and flies 60 units a step for 25 steps, towards the marker and past it. Each step leaves a puff of smoke (4494). It bursts
  after the last step or where it hits something: type 4253 for 15 steps, and 20 embers (4257). Then it harms what is within
  70 units and throws things within 150. At a character, instead of a marker, it starts in a direction partly left to
  chance and is drawn to its target; not in the editor.
- **Light Heal** (0x6522E0, stage 2). It gives 30 hit points at once. For 12 steps both hands glow (model 2901) and shed
  glitter (4269), and for the first 8 more of it comes to the body from 80 to 100 units around. After 10 steps the torso
  gets a glow (model 2882) that grows from half to double size in 14 steps, the caster's colours brighten up to 3.5, 4.6 and
  5 times and back over 50 steps, and four pieces of glitter circle the torso. When the glow ends, so does what holds
  them, and they fly straight on.
- **Sounds.** Templates "Spell 3F Fireball" (categories "Spell Pitch 1" in flight, "Spell Strike 1" at the burst), "Spell
  1W Light Heal" and "Spell Summon Water" (both "Spell FX 1", heard everywhere).

Measured by reading the engine's table of pieces (0x992138, 1024 pointers) at each step. Fireball: in the scene of map 46,
in u9.exe and in a rebuilt one, which agreed in every number; the editor's ball starts, flies and bursts within 1 unit of
it, 0.6 s earlier in the scene. Light Heal: command 49 sent to the caster by hand in u9.exe, with everything counted as on
screen; the number of pieces at each of the first steps, the circle and the speed at which the pieces fly off are the
same. Its scene was not seen to come as far as the spell when it was started by hand.

## 14. Ships in scenes (read in the decompile and measured in the game, 2026-12-26)

Activity 30 makes a ship sail (0x40A1C0, 0x40A430). Two characters are ships, both with movement controller 19: Raven's
(type 185) and the pirates' (208). Shipped scenes sail Raven's twice on map 9, and the pirates' in one scene that maps
164, 168, 169 and 230 have. The code is in `SceneShips.cs` (`src/U9Editor.Core`), written from the behaviour described here.

- **Course.** From marker (type 1134) to marker within 2560 units, each with the next link, then again from the first. At
  each, within 64 units, its second script runs. With one marker only that script runs again each second.
- **Motion** (0x61EFE0, 0x6210F0). Straight to the marker at 200 units a second, at least 1 s; at the same time it turns
  there, 45 degrees a second, when it is more than 1 degree off. The next order waits for both. The height is 2008.
- **Already there.** A ship within 64 units of its first marker when the activity starts runs the marker's script at once and
  sails for the next.
- **Waves.** Up and down 8 units, once in 22 s; 6 degrees along its length, once in 27 s; 3.4 degrees across, once in 30 s.
  Each game starts at a random moment of it. By the code it rolls all the time, as the editor's does; in the measured
  game Raven's ship lay still until it was told to sail (cause not known).
- **Casting off** (0x61FB70). Unless the first marker is 407: a ship with something solid above sea level under it moves
  and turns towards the nearest object of type 5455 within 1408 units, at a pace of 4 s for the whole way, until there is only water
  under it. The ship counts as an upright cylinder with the radius and height of its model's header. Measured at the only such quay
  in a scene: 1.07 s; the editor works out 0.94 to 0.96 s there.
- **Mooring.** When the activity ends, a ship goes to the nearest object of type 5454 within 896 units in 4 s and turns as
  that lies. In the second scene the script of marker 407 ends the activity, so the ship moors.
- **At the helm** the Avatar's ship uses types 5780 (quay, 896 units) and 5781 (open water, 1408 units) in the same way, in place
  of 5454 and 5455. A quay for both kinds of voyage needs both.
- **Riders.** What stands on deck is moved with it (0x621C00); not in the editor.

Measured in u9.exe each 0.1 s in both scenes of map 9: the editor's ship is within 7 units (11 where a frame counts), its
height within 1 and its angle within 1.5 degrees on average (5 while it turns fast). The pirates' ship was not on map 164
in a game that starts there, so its scene could not be measured.

## 15. NPC schedules (read in the decompile, 2026-12-27; one schedule tried in the Linux port)

What it means for editing is in [mechanics/npc-schedules.md](mechanics/npc-schedules.md); the file is `static/activity.flx`.

- **Loading:** 0x402EE0, 0x403380, 0x4033D0. The records are read when the game starts and are not in saved games. A save
  has each NPC's stack of schedule numbers and its place in the current one.
- **Times:** 0x403590 gives each timed entry its end, the start of the next one with another time. The current minute
  (0x4043A0) is the world clock divided by 9000, 1 to 1439. 0x4042C0 finds the entry whose span holds now.
- **Running:** 0x403CB0 updates 16 NPCs a frame, 0x4039D0 one of them, and 0x4043D0 runs its entries until one takes
  time. The default activity comes from 0x403760.
- **Changing:** 0x404B50 replaces the current schedule, 0x404C40 puts one on the stack (depth 8).
- **Travel:** 0x4049E0 when a highway is done. 0x4B6870 puts an NPC at a point; map 0 is the same map. It does nothing when
  the point is not in `highway.dat`.
- **Activities:** 0x404AB0 starts one, 0x404D70 makes it from its number. Numbers without a class do nothing.

In the Linux port, the test character of map 140 got "be at point 50003, walk to 50007, stand". They were on the way when the
Avatar came to the map 2 s after the start, strayed from the straight line, and stood at 50007 after 49 s.

## 16. The start of a new game (read in the decompile and tried in the Linux port, 2026-12-27)

- 0x553E70 starts play. It asks 0x51E770 for the saved game to go on with. With none, that function gives the start of a new
  game from five numbers in its own code: x, y and z as floats at 0x51EBD0, 0x51EBD7 and 0x51EBDE (6155, 10125, 1942), the
  map at 0x51EBF3 (14) and the clock at 0x51EBFA (3,240,000, which is 6:00 at 9000 a minute). The direction is always 0.
- Then the opening film plays, unless its file is missing, and the saved objects of the last game are deleted.
- `Start=` in `Options.ini` names a text file with place, belongings and story flags instead (0x554160). With it every launch
  begins anew, also when there is a saved game, so it is for tests only.
- A map is found by its number alone: 1 to 255, with the three files above. 0x4F2620 puts on it the characters whose record
  in `NPC.FLX` names it (map +0x58, place +0x5C to +0x64), if they have an object of their own (+0x00).
- Tried: with those five numbers changed, a new game began at (64, 70) on a new map 91, and a character moved to that map
  was there.

## 17. How the Avatar runs and jumps (read in the decompile, audited, and measured in the Linux port, 2026-12-28)

Lengths are object units (128 a terrain point). Confidence is high unless a line says otherwise. The real slope
limit and the detector zones were found after the audit: the first was measured, the second read in the 50 zones' scripts of
Britannia, all of which show their objects.

**Size.** The Avatar's record in `NPC.FLX` has the size 80 at +0x6C to +0x6E. 0x4E9BA0 and 0x57C870 make that a factor of
0.8 at +0x638 of the movement controller. It scales the speed, the limits of a jump, the radius (20) and height (128) of the
body, the step up and the drop. Numbers below are for full size; the Avatar's own are in brackets.

**Running** (0x582CA0, 0x583450)
- The speed stands in the program (0x582CA0) for animation 173: 201 units in 0.7333 s, 274 a second [219]. A new animation in
  `anim.flx` does not change it. Speeding up takes 0.15 s. With a weapon drawn the Avatar runs with
  the same animation (0x788AA8, five kinds of weapon) but walks with others, 0x3B8 and 0x3CA to 0x3CD (0x7889A0). Those are not in that list, and
  one that is not counts as 64 units in 0.2 s, 320 a second, whatever the size. Read only, not tried: **medium**.
- It is measured along the slope: on a ramp of 20.6 degrees the Avatar ran as fast as on the level, both up and down.
- No item changes it. Only the speed factor at 0x7944EC does (0x584720).
- A step up of more than 50 [40] is refused, a drop of more than 150 [120] is a fall. The 150 is set at 0x4BB83A; the
  base class has 100. (0x580280, 0x57FD10, 0x5805A0)
- The slope limit is meant to be 40 degrees (0.698 rad), but the slope is the arctangent of an angle, so the real limit is
  48.1 degrees. Tried: ramps of 46.7 and 47.6 degrees are climbed, 48.4 and 49.9 are not.

**Jumping** (0x57F310)
- The aim is the point under the crosshair. It is cut to 450 across [360] and 200 up [160]. With armour level 7 in the leg
  slot, which only the Legs of Sentri (type 5425) have, it is 675 [540] and 250 [200] (0x413A50, 0x413860, 0x413880,
  0x413BD0). The limit down is 150 and is not scaled. A cut jump still happens, only shorter.
- The way is tested as two straight legs, to a point 35 [28] over the middle and on to the aim, in steps of the radius. It
  is blocked where the ground found is more than 25 (not scaled) over the leg. Blocked at the first step there is no jump;
  later, the jump ends at the last free step.
- Below the end, a drop over the limit is a fall, too steep a slope a slide; otherwise the Avatar lands or is in the water.
- What is seen is the root movement of animation 479, 480 or 481 (192, 96 and 48 units long), whichever is nearest to the
  distance, stretched to it (0x583870, 0x57CA00, 0x581680). This curve is never tested against anything. A jump takes 1.33 s.

**Jumps in the game's own dungeons** (Linux port, 2027-01-01). 645 jumps planned with the rules above in Wrong, Covetous, the Valley
of Souls and the Abyss, each then made in the running port from a standing Avatar.
- Planned as blocked: 380 of 381 did not arrive. Planned as free: of those with an aim at most 120 below the start, about three of four
  arrived (147 of about 200), in the Valley of Souls 77 of 83. The others stood still or came down early; why is open. The plan counted doors as open and left out
  creatures.
- With an aim more than 120 below, the Avatar mostly did not jump at all (62 of 66), though the limit down was read as a cut to 150.
  **Medium**: seen only on edges of these dungeons, not on a test map.
- A new game begins with the Avatar in bed. Put on another map from there by a call, they still lie: their place reads 39 units lower and to
  the side, and a jump goes only about 26 units. Tests need a start of their own.

**Ground** (0x56EAB0, 0x56E6A0, 0x569D90)
- It is the highest surface at or below the feet, raised to the top of whatever leaves less room than the body is high.
- Objects count with flag 0x2, unless they are hidden (0x40000; with 0x100 as well a script can show
  them). A building's detector zone (type 5608) shows the objects with its link when the Avatar walks in, and hides them
  again (its two scripts reveal and conceal everything with that link), so that furniture does stop the Avatar. A copy
  of such a house without the zone stays empty in the game: seen with Lantern Isle, 2026-12-29. Faces with flag 0x10 do not. Movable objects of one part without type
  flag 0x100 count as a box (0x5650D0).

**Measured against the editor.** `AvatarMoves.cs` gives the same ends as the port on ramps, a platform, a pit and a ridge
(`AvatarMovesTests.cs`). On Britannia the Avatar ran south from 34 points of the highways: at 28 the editor named the place
where they stopped, or that nothing stops them, to within 0.35 of a terrain point. Of the other six, three stopped or never
started with nothing in the way (two of them at shrines, whose scenes may hold them: **medium**), one slid off sideways, one
is a house whose furniture depends on the story, and one is 0.4 of a point off.

## 18. What the ground does (read in the decompile, and measured in the Linux port, 2026-12-28)

**The ground's texture** is looked up (0x4E0BC0) for drawing, footsteps, footprints and one spell. Nothing else depends on it.

**Footsteps** (0x4955D0)
- On the ground, the texture number of the square gives a kind through a table of 58 numbers at 0x786738; -1 is silent. The
  names are at 0x786530: burned, dirt, grass, gravel, leaves, mud, rock, sand, snow, water, wood. A texture above 57 reads
  past the table. Heard in the port over stripes of all textures: 44 of the 46 with a sound gave the sounds of their kind and
  no other kind's, the 12 silent ones gave none; 56 and 57 (grass) were not reached.
- On an object (support found within 5 units, 0x4C0580) the "Stepped On" sounds of its sound template play, else rock's.
- Water higher over the feet than a tenth of the body gives the water step whatever is below (0x4BBFD0).
- Maps with bit 0 of the terrain's flags use the template "Footsteps with Echo", unless environmental audio is on.
- Sliding plays "Footfall - Slide".

**Footprints** (0x4BC0A0) are left on mud, dirt, snow and sand, each with its own opacity, and for 2 to 5 steps after
standing in one of the blood pools 1322, 1324 and 1325.

**Create Reagents** (0x6508D0) is meant to choose the reagent by the ground under the caster, by a table of its own. It hands
the position over in object units where points are expected, without the division by 128, so the square looked at is somewhere
else on the map: the caster's object position modulo the size of the map. **High**; read in the machine code too, not tried in the game.

**Liquids** go by the water of each block of 8 x 8 points (0x4E12F0), which "Water" objects set, not by texture. With the
feet in lava (kind 2) 1 point of magic damage a picture, at most every 15 ms (0x4BC430; none on map 14); in sludge (kind 1) 1
point of poison every 200 ms, except on maps 14 and 22, unless they wear the Swamp Boots (0x418B80, 0x4196A0). Buckets fill only in kinds 0
and 3 (0x5EA410). Flasks do too, and at the fountains 1863 and 1878 (0x5EA590). The sound of the surroundings follows the kind as
well: 1 swamp, 2 lava, 3 river, 0 none of its own (0x52CDF0). **High**: read twice.

**Slides** (0x5805A0, 0x569D90). The limit of 48.1 degrees (section 17) holds for objects as for the ground. The flattest
surface within 2 units of height under the body counts. Tried in the port on roofs of Britain: on four places of 32 degrees
the Avatar stood still; from four of 50 degrees they slid down, 500 to 650 units.

## 19. Blows of creatures out of view (read in the decompile, and tried in the Linux port, 2026-12-28)

**A creature the camera does not see mostly strikes at nothing.** A natural attack (0x4FA110) tests a ball at a bone of the
attacker: head, hand or claw. Three things keep that bone from being where it should be:
- The drawing pass switches the bones' movement on for models in view and off for the others (0x55AFE0, 0x55B010, both
  called from 0x55FB40). A model never drawn starts with it off, and the animation step (0x559CA0) then poses nothing.
- After a pose the bones are only marked as out of date (0x5A7F70). Their places in the world are worked out when the model
  is drawn or tested for collisions (0x5A7FE0).
- Animations, sounds and the moment of the blow go on as usual, so the fight looks and sounds complete in a log.

Tried with four pairs of creatures at four places round the Avatar: Zombie against Thug was decided in view and stayed
without a scratch for 40 seconds at two places out of view. With the three points changed in a private copy of the program
(bones always posed, places worked out after each pose) the same creature won at all four. In view the changed and the
unchanged program gave the same winners for eight pairs. **High.** In play it means that creatures fighting each other,
or the Avatar from behind the camera, do less harm than their numbers say; the second part is a conclusion, not tried.

## 20. The sky (read in the decompile, 2026-12-28; the type numbers read from the exe, 2026-12-31)

The sky is made of ordinary models, loaded at 0x5B7E00 and drawn round the camera at 0x5BB470. Each dome exists twice; the
option HiResSky chooses the finer one, as long as the option GameMipMapLevel is 0 or 1 (0x990C14). The choice is made once, when the
weather is set up.

| Sky | Type, HiResSky=1 (model) | Type, HiResSky=0 (model) |
|---|---|---|
| Day | 3483 (2375) | 3710 (2583) |
| Night | 3675 (2555) | 3741 (1133) |
| Dawn and dusk | 3695 (2579) | 3752 (2616) |
| Storm | 4507 (2004) | 4511 (2340) |

The type numbers stand at 0x7A76FC to 0x7A7710, 0x7A775C and 0x7A7760. A dome has 60 triangles, each group with a texture of
its own (5399 to 5551). The time of day chooses the dome, with a cross-fade; the storm dome lies over it. Every map with a sky
shares them. The colours of the light by time of day are a table in the program (0x5B9F90). **Medium**: not tried in the game.

## 21. What a monster generator counts (read, and tried in the Linux port, 2026-12-28)

A generator (0x5E9A30) makes a creature only while fewer than its limit (property 0x82) of that type are within 1,900 units on
both axes. The count (0x4C23B0) takes in creatures placed by hand and hidden ones; the routine that strips hidden objects from
such a list (0x4C2D30) is not called. Asked in the running game, the count at the Crusty generator near 474,260 on Britannia
was 1 as shipped and 0 with the hidden Crusty deleted. **High** for the count. Deleting hidden creatures alone did not wake
any of five generators tried: at three a visible creature fills the limit too, and at the Crusty's the new creature does not
fit at the generator's place.

## 22. The Avatar below the ground (tried in the Linux port, 2026-12-29)

Put on a map 240 units below flat ground, the Avatar falls to height 0 of the world and stays there unharmed; seen with ground
at 320 and at 1024. From 90 units below ground at 160 the game lifted them back onto it. Dragons and the Slasher Demon, which go
by the Avatar's place, fight other creatures better with the Avatar down there: see
[creature-strengths.md](mechanics/creature-strengths.md). **High** for the fall, which was the same in each game looked at.

## 23. Saved games (read in the decompile, and tried in the original program in a simulator without a window, 2026-12-30)

**The file** `savegame/u9gameN.sav` begins with `U9:008`. Then come, each with its length in front, two texts: the first is empty in games saved in the journal, the second is the title the player typed;
52 bytes (place as three floats, rotation as four, three camera angles, the map at +40, a clock at +44); and, again with
lengths, the picture, the state of the program (`processes.dat`), the journal, and for each map visited its number and its
`nonfixed.N`. The number -1 ends it. **High**: every file tried is written back byte for byte.

**The picture** is 256 by 128 and laid out like a frame of `bitmap16.flx`: 24 bytes, 20 for the frame, the offsets of the 128 rows, then the
pixels. Each is one byte, the number of a colour in `static/ankh.pal` (256 times red, green, blue and an unused byte). When the game draws in 16
bits, it takes the nearest colour of that palette for each pixel (0x51CD70). A game saved outside the journal has no picture, and one saved without a screen
an empty one. **High**: five saved games looked right with it.

**The state** begins with the versions 8 and 2, 1,024 story flags of a byte each, and 512 characters of 316 bytes. The characters
are in it a second time behind the processes, and that table is read last and counts. In a character: strength, dexterity and
intelligence at +0x28, +0x2C and +0x30; health now, largest and base as 16-bit numbers from +0x34, mana from +0x3A; the place
at +0x5C; the mark of the serpent venom, 0x400, at +0xC4; 64 spells as bits at +0x118; five weapon skills from +0x124. Between
the tables are the object handles, the camera, a camera flight if one is going on, and the processes: a type and what the
class writes, without lengths. **High**.

**Where the Avatar is** stands in both character tables, behind the first one, in their object in `nonfixed.N`, in the handle that
points at it, in a table of object offsets behind the second one, and in the record of their movement (process type 0xA6),
which has the last word: with the others changed and this one not, they stand where they were. While the game loads, it looks
for the saved movement of every character in a loaded chunk of the ground, and crashes (0x4E9D26) when a chunk is added in which
somebody stands who had none. **High**, from tries.

**What makes a saved game crash at every load:**

| Saved | Why | What helps |
|---|---|---|
| while silver serpent venom works | its process (type 0xD2) starts anew while it is loaded, before the drinker and the health bar are there; crash at 0x5AF034 | take it out, clear the mark and flag 0x1E3 |
| within 2 seconds of a white potion | the fading in of the armor (type 0x99) looks for the model of a spell that has none; 0x4D5FFD | take it out |
| while Armageddon is cast | its process (type 0x97) writes its type and nothing else; 0x5F3273 | take the type out |
| less than a picture before a blow lands | loading takes away the list of marks where blows were tried (0x98F328); it is made again by 0x4F72F0, after the animations have run once; 0x5E0E98, called by 0x4F5780 | set the animation's time behind the blow. Tried on 2026-12-31 with a save at each of the 36 pictures of a swing of the Avatar's: one crashed, the last before the blow, and loaded after the repair |

The fourth was found here, in a file the game wrote in a fight when its save routine (0x51D250) was called from outside. The
decompile project then made such files through the journal with real keys: opened at 9 single pictures of a fight, 2 of the files
crashed. The journal stops the world, so the blow stays as near as it was. It is rare, about one picture for each blow. With one goblin's attack set to several times, a blow
3, 15 and 30 ms ahead crashed the game and one 50, 80, 120 and 200 ms ahead did not; the simulator shows a picture each 33 ms,
so on a slow computer the time is longer. Blows are events of kind 2 in `anim.flx`; the values 253 to 255 and 994 to 999
are not blows. **High** for the crash and what helps; each of the four was loaded before and after. A file saved during a camera
flight did not crash in the tries but had the interface in a state that made no sense. Of those saved while poisoned a few are
said not to load; that was not seen here.

**Two that stay after loading** (read, not tried: **medium**). The Wizard Eye sets story flag 766 and only its end clears it (0x64EAF0,
0x64EC10); the spell is not loaded again, and with the flag set clicks in the world do nothing. A ship whose object has flag 0x4000 is
taken for the one the player steers (0x622750), whoever steered it.

**Six more**, found by the decompile project with an outside review, and tried here on its files, broken and repaired:

| Saved | What stays | What helps |
|---|---|---|
| while the doors of a wardrobe swing | process type 0x3C: crash at 0x4BF7BC at every load | take it out |
| during Time Stop (possible after choosing another spell) | process type 0x87 writes only its type; the scheduler's run mask is wrong after the load, so in some loads the world stands still (read only), and the next Time Stop puts 0x40 where the process table expects an address: crash at 0x5DD610 (seen by the decompile project only) | take the type out |
| on the way to a chair or bed | the height the Avatar can step over, 290 bytes into the own part of their movement, is 15 instead of 50, for good | set it to 50, and the marks as below |
| in bed or on a chair | in the marks 4 bytes into that part 0x4000 is missing and 0x400 and 0x800 are set (0x0D39 for 0x4139 in bed); who sits or lies is not saved | set 0x4000, clear 0xE00; take flag 0x4000, and on a chair property 0x58, from the piece of furniture, which cannot be used while it is marked |
| within 5 seconds of a purple potion | bit 0 of +0x48 in the Avatar's record: no damage, for good | clear it in both tables |
| after invisibility went through a map change, or a load while it worked | bit 0x200 there: the spell made anew by loading (0x63E850) does not know that it has to clear it (0x63E910) | the same, and take out the process of type 0x84 |

Read in the decompile (2026-12-31), and held against 20 saved games the original wrote. Eight of them, repaired (Time Stop,
Armageddon, invisibility, poison, two blows, the way to a chair, and one with nothing to repair but a cheat), were then loaded in the original by the
decompile project: no crash, no error, the step height 50 again, the Avatar visible, and a new Time Stop worked.

- The process of the poison (type 0xA3) is only the green edge. The poison is in the Avatar's records and goes on without it.
  Loading writes the last 14 bytes of its record where it should read them (0x507DA0). That fails when one of the 4096-byte
  pieces the file is read in ends in them, so the file does say which saved games cannot be loaded.
- A chair or bed in use has flag 0x4000, a chair also property 0x58. Only getting up takes them back (0x5247F0), so after a
  save on the seat nobody can use it again. The editor does not mend that.
- Who is told about an animation's events is the number at 53 of its track: 13 the fighting code, 0x18 a spell, 0x12 a
  conversation. Only 13 makes a blow.
- In front of the common part, the movement of people (types 0x55, 0x60, 0x61) writes 10 bytes, of brutes (0x5F) 18 and of the
  Avatar (0xA6) 45. The Avatar's own part is 1,394 bytes.
- Other records can end in the number 135 or 151, such as the torch's (type 0xD4) with its effect number, and then look like Time Stop
  or Armageddon. What tells them apart is the list of running spells: those two write no record, so their process
  number is in the list and in no record. The repair takes it off the list as well.
- Where that list is: behind the interface (version 3, 8,223 bytes) come the lights (version 1, 16 bytes, two lists of a count and
  70 bytes each, 100 bytes), the weather (version 2, 161 bytes with it, a count and as many numbers, 40 bytes), and then
  the list: 0, a count, the process numbers. The physics follow (version 1, the map).

**High**: loaded and saved again in the original, the broken files kept the fault and the repaired ones were free of it. Things
that are used (0x65D320) write 152 bytes between the common part of a process and their own.

**A trigger zone under the Avatar** in a saved game does nothing until they take a step, and nothing when they fall through it. A map
change with 0x8000 in its B needs a marker (type 1134) on the old map with a link number one less than the arrival's, and
crashes without it (0x4BE730, called by 0x49ED20). **High**, from tries.

## 24. What the properties mean (read in the decompile, audited, and partly tried in the Linux port, 2026-12-30)

The editor's `PropertyGuide` has the meaning of both numbers, A and B, of every property. It comes from the code that reads
them; a second reader compared it with the machine code. Here is what differs from the names, and what was tried.

**Tried in the game**, each beside the same object without the change:

| Property | Seen |
|---|---|
| 0x21 Light Color | a red light reddens the Avatar at midnight; by day nothing of it shows |
| 0x42 Scale, 0x49 Scale X | 50 is half the size; 200 is twice the width |
| 0x43, in fights | 1 sets the mark for "takes no part in fights" in the creature's record (+0xC4, 0x80) |
| 0x10 Hit Points on creatures | only lowers: 1 gave a wolf 1 of 30, 5000 left it at 30 |
| 0x4E Tint | bits 10 to 14 red, 5 to 9 green, 0 to 4 blue: it multiplies the texture, so it can only darken |
| 0x56 Npc Alive Time | minutes of the day, from A to B, over midnight when A is larger. Skeletons with (1080, 360) were there at 22:00 and not at 12:00; pirates with (300, 1000) the other way round |
| 0x82 Max Of Type | without it, or with 0, a generator makes nothing; the same generator with it made a skeleton |
| 0x54 Regeneration | the object is hidden, and when its part of the map is loaded and no thing of the type stands exactly there, a copy without properties and link number is put in its place (0x4C9F60). A new copy should come at every loading of the block when the last is gone. With the copy carried off it did not, after jumps to another map or to the far end of this one and back. **Medium**: a walk away and back was not tried |

**Read only:**

- 0x22: with B = 32 the light takes brightness away (0x659CF0); 562 shipped lights are such.
- 0x10 on things that break is never what breaks them; the eight types that break have code of their own.
- 0x11 Quantity: below 2 the type's own amount counts. That is 1 for coins 1279 and arrows 1298, and 5 to 100 for the heaps.
- 0x49 to 0x4B on creatures are overwritten with their size at loading (0x4E9BA0).
- 0x57 Use Distance: only 2 does something. The thing is then used without the hand's movement (0x525740). The shipped value is 1,
  47 times. **Medium**: the code that compares a distance (0x525F30) was not found to be called.
- 0x3B and 0x3E: no script of a thing (type 0x200 and up) runs while its link number is 0.
- 0x13, 0x15, 0x50, 0x51 and 0x55 are read by nothing.
- A generator whose object flag 0x4000 is set does nothing.

**A container's window** has a picture from `bitmap16.flx` and a grid of squares, both by its type. The X and Y of a thing inside are
its column and row, from 1. **High**: cheese, wine and a chalice lay in a bag's window in the game where the editor had put them.
0xA0 is where the player left the window: A is Y, B is X.

## 25. A new game's things (read in the decompile, and tried in the Linux port and the original program under Wine, 2026-12-30)

- A new game gives the Avatar nothing. Backpack (type 0x148B), compass (0x14B3), journal (0x3B2), spellbook (0x3B1) and toolbelt each
  turn on their part of the screen panel when the Avatar gets them (0x5AE490 turns a part on). The parts have numbers: 0 health,
  1 mana, 2 breath, 3 armour, 4 weapon, 5 compass, 6 backpack, 7 spellbook, 8 journal, 9 belt, 10 map. With the journal comes the
  health bar, with the spellbook the mana bar.
- `Show GUI` in `Options.ini` hides the panel: 0 all, 1 the least, 2 nothing (0x49C880 switches it in the game).
- 0x4F37C0 makes a thing and gives it to a character, as conversations do. The belt takes fitting things before the backpack
  does, so the editor's patch gives it last. Gold joins the gold the Avatar has (class 0x38C, at most 9999: 0x4AD430) and
  arrows those in the quiver (at most 999: 0x4AD820), so the same thing given twice needs one amount.
- 0x554160 reads a character from the text file named by `Start=`, a leftover for tests. The patch puts its own code there
  and is called where both ways into a new game delete the old saved objects (0x5540EE at the program's start, 0x51E618 for
  New Game in the menu).
- **High**: in the port and in the original program all five parts were on after a new game, and nothing was given twice.
- Script command 3D with B = 12 takes the Avatar's things and marks them (property 0x0A). B = 13 gives them back and turns on
  compass, spellbook, mana, backpack and map (0x548900, 0x440220); it cannot choose among them.

## 26. Found while building Lantern Isle's cave and lighthouse (seen in the Linux port, 2026-12-30)

- **Solid** is bit 0x2 of an object's flags, in both kinds of file. 107,101 of the 156,074 fixed objects have it. A thing without
  it is walked and fallen through, whatever its model. **High**: a floating stone without it did not hold the Avatar.
- **Property 0x5A** opens the text whose book number is its A when the Avatar takes the thing. The world stands still until
  Escape closes it; Enter does not. **High**. Only the first time: the game then sets the property to 0.
- **A timer** (type 1094) with property 0x3F runs its two scripts in turn. With A = 0x51 and B = 1000, stones that fade out and in
  were there for about nine seconds and away for one. **High**: measured on two stones.
- **At the top of a lighthouse** the opening between the railing (type 745) and the eaves of the roof (2168) is too low for
  the Avatar's body by a little. The isle's roof stands 20 units higher.
- **`TYPES.DAT` +0xC**: no reader was found in the machine code among the 236 places that take the table's address (54 of them pass
  it on or use it further away and were not followed). 5,106 of the 5,596 types that have it hold the last byte of their
  own number, so it looks like a leftover of the authors' tool. **Medium**.

## 27. What a thing is bumped into with (read in the decompile, and tried in the Linux port, 2026-12-30)

- A body is tested as one of three shapes (0x567350): a sphere (flag 8 at the body's +0x4C), an upright cylinder
  (flag 4), or else the model's own triangles, limb by limb.
- For triangles the contact code (0x56BDB0) walks the record's four sorted lists of faces and reads each face's corners
  with the lowest and highest x and y; it reaches a vertex through the corner's +4, so all these have to be right in
  `sappear.flx`. README describes the fields.
- Tried with the same model of two pillars and a gap, brought in for the record a piece of wall draws, by editor
  0.0.6 and by 0.0.7. With 0.0.6 the game ended at 0x56F19F as soon as the wall was there, also with a second
  model of an odd number of faces. With 0.0.7 the Avatar stopped at both pillars and walked through the gap, from both sides.
- The same model on a barrel (type 534) stopped the Avatar with either version, and also in the gap. So a barrel says
  nothing about a model's collision fields; a wall does.
- A map change with KEEP_OFFSET (0x80) and no marker for it ended the game at 0x4BE730: the door of map 46 led to map
  55 with the flag left in its script. Without the flag the Avatar arrived.

## 28. The link of a script, and the Avatar's animation in a saved game (read in the decompile, and held against the shipped files, 2026-12-30)

- A script's current link starts as its object's. Op 0x11 sets it to B, whatever its own link field holds; 0x12 adds to
  it. Ops 0x02 and 0x57 change it too when they reach the object that runs the script.
- An op with link field 0 has no offset. For a map change (0x1F) and `if (link ...)` (0x2F) that means the current link.
- The arrival is the first object of class 1134 on the whole map with that link; the op's A is never read. By these rules
  586 of the 603 map changes on the shipped maps arrive somewhere.
- The Avatar's animations are saved like everybody's, but as type 0xD5 in place of 0x62 (0x416160). So a save made just
  before the Avatar's own blow lands has the same fault as one before a creature's. This was only read, not tried.

## 29. Ground seen from far away, and what a model's material holds (read in the decompile, and held against the shipped files, 2026-12-30)

- From 24 points (3,072 object units) away the game draws each block of 8 by 8 points of ground with a ready-made picture:
  record x/8 + (width/8) * (y/8) of `static/texture8.N` or `texture16.N` (0x573800, 0x574AE0). Only maps 9 and 14 have
  these files. For an empty record it draws the block with its own textures. Heights and holes are not in the pictures.
- So the editor empties the records of blocks whose texture, frame, turn or diagonal changed when it saves the terrain, and
  puts them back when the ground is as it was. How this looks in the game was not tried.
- A model's material (0x585C90, 0x5624E0): +4 flags (1 no colour key, 0x10 moving texture, 0x408 drawn with the see-through
  things, 0x800 added to what is behind it), +0xD opacity (255 solid), +0xE first and +0xF last frame, +0x11 frames a
  second, +0x12 how they run. The level of detail has flag 0x400 when a material
  has 0x10: so in all 418 shipped ones with a moving texture, and in none of the 11,209 others. The upper half of +4 is left
  over from the tool's memory (0xCDCD, 0xBAAD), and nearly every opacity is 255 (24,471 of 24,476).

## 30. Heights, flags and types of objects (read in the decompile, and held against the shipped files, 2026-12-31)

- An object's height (+0x08) is a signed number (0x4BE730). 168 shipped things lie a little below 0, most on map 143.
- Fixed records have 32 flag bits like nonfixed ones. Flag 0x40000 hides scenery too: the game never enters such a thing in
  the drawing list (0x4CBA30). 3,629 shipped fixed objects have it, 875 of them on Britannia; types 5133, 5134 and 5531 are
  hidden wherever they stand there. On loading the game sets bits 22 to 31 anew (0x4CAB60).
- The first number of a `TYPENAME.FLX` record is a book number: that note opens when the Avatar first takes a thing of the type
  (0x5AEC30). A type without a record is shown with picture 0x1B81.
- Volume in `TYPES.DAT` is not room in a container. A thing in water floats when its weight number is below its volume number
  (0x4ED030). Volume also picks one of three sounds of taking it.
- Type flags (0x566430, 0x53C5B0, 0x4BF410): 0x02 collides only with what can move, 0x04 not with others that have it, 0x10 a
  door between two spaces, 0x40 detail scenery, 0x80 a container. No reader of 0x20 was found.
- What a unique character carries is in map 0's file wherever the character stands (0x4C7250). On another map the offset means
  nothing, and the editor leaves alone what lies there.

## 31. The names of the story flags (read from the program's data and in the decompile, 2026-12-31)

The program keeps a name for each of the story flags 0 to 480: 481 pointers from 0x7A35F0, each to a text that begins with the flag's number
in three digits. Most are in capitals with underscores. **High**: every number matches its place in the table.

Flags 481 to 769 are used without a name there. What they are for was read from the conversations, spells and scripts, and
the names in `names/trigger-names.txt` are the editor's own:

- 512 to 731 and 760 are nearly all "this entry is in the journal": the routine that writes an entry once (0x61E160) sets
  the flag with it. **High**.
- 732 to 749, and 484, 516, 517 and 521, are set when somebody starts a fight, and make them attack at once instead of talking. **High**.
- 751, 752 and 753 are set by the detector areas of the maps, for the Wizard Eye, for the Avatar and for the marker of the Teleport spell. 752 stops
  Levitate, Wizard Eye and Teleport from being cast. **High**.
- 755 and 756 are read but never set for the first time, so they stay 0. **High**.
- 724 and most of 491 to 510 were not seen in use. The others are named by a single place each. **Medium**.

## 32. Animations: keys, events and what an editor has to respect (read in the decompile, and held against the shipped files, 2026-12-31)

- **Keys.** The game looks for the first key at or after the time and turns the limb between it and the one before (0x5570C0, 0x557270), so keys
  need no even distance and tracks may have different numbers of them. The shipped ones all have a key every 33 or 34 ms for each limb. Before the
  first and after the last key the limb holds still. A limb without a track keeps the model's own turn. **High**.
- **Size.** A record above 8 MB is not read (0x55D9D0). Scale is read and never used. **High**.
- **Events** of kind 2 for people (0x4BAD10): 994 the sound of the swing, 995 blood trail off, 996 and 997 weapon trail off and on, 998 nothing, 999 the
  end, 255 the weapon to the hand or away, 253 and 254 an arrow shot and taken. Any other number is the blow itself, and with a bow a
  step of drawing it. **High**. Creatures have routines of their own, which were not read for this.
- **Upper and lower body** can play different animations at once, by two lists of limbs (0x411180), and one is blended into the next. **High**.
- **What the program decides, whatever the file says:** which animation is played when (tables and code, see section 9), the walking speed of the
  known walks (0x582CA0), and for 197 animations on which axes the root moves the object (table 0x780188, its length at 0x780B4C, read by 0x411020). So a record can be changed, but
  a new number is not played by anything without a change to the program. **High**. Changed animations play in the original program: a dance made in Blender,
  put in place of the standing ones, was watched there under Wine (2026-12-31).
- **How the Avatar stands** (0x4196B0): with 172 at first. Every few seconds one of 494, 307, 1115 and 1116 is picked (table 0x781590), and after it the
  stance is one of 172, 1115 and 1116 (0x7815A0). Who changes only 172 soon sees the old stance again. **High**, seen in the game.
- **Which body** an animation is for: its keys hold the places of the limbs of the skeleton it was made with, though the game ignores them but for the hips
  and root. Compared with a model's own limbs they tell which animations suit it. **High**: most kinds of bodies, told by the source folders, match their own models alone; those built like people match one another.
- The program still has routines to insert keys and events (0x556880, 0x556F00) and an empty debug page for animations (0x55BA60), left from the makers' tools.

## 33. Characters and bodies: what is fixed, and what can be reached (read in the decompile and held against the shipped files, 2026-12-31)

- **How many characters:** 352 are loaded (0x4F2620, the number is in the code). Numbers 353 to 511 are for copies the game makes from templates while it runs. A new
  character therefore has to take the place of one of the 352. **High**.
- **Where a map is changed:** the script command 0x1F, the eight moongates (table 0x65B840, maps 9 and 22), the ritual of Pyros (map 54), loading a game and
  the world map cheat. One more routine for gates has no caller. **High**. With the scripts of the maps this reaches 36 maps from the start on map 14; see [characters.md](characters.md).
- **Legs without a body:** a zombie that loses its upper half becomes character 204 (0x5C15C6). No file says so. **High**.
- **Models of several limbs** (sappear.flx): each limb has its own block of faces per level of detail, in its own space, and an empty limb has a size of 0 and nothing more. The
  field after the four counts of a block holds the faces of the whole model at that level (exactly in 175 of 187 models with 9 to 168 limbs, slightly more in 12), not the
  greatest of a limb. The size class in the block's flags goes by the diagonal of the limb's own box, small below 110 units. **High**, measured.
- **The Avatar's body** is not their model alone (598): skin and clothes are laid over the limbs, so a new body put there shows only where it sticks out. Seen in the game.
- **An event after an animation's end** never comes; without its loop the figure stays in the last pose. Seen in the game.
- A body made in Blender on the skeleton of model 598 and given to townspeople walked by the game's own animations in the original program, run by a Linux loader (2026-12-31).

## 34. The two programs of version 1.19f (compared byte by byte, 2026-12-31)

GOG's `u9.exe` (4,593,152 bytes) and the one of the unofficial patch 1.19f (4,592,640 bytes) are the same program. Code, constants and data
lie at the same places in both, in the file and in memory. So every offset in this document holds for both.

They differ in the header (checksum, size of the resources), in the resources at the end, and in a dozen short places of the code
and data. GOG's has some functions and calls switched off there, some short code of its own in the free space at the end of the code section
(file offset 0x33EE3A), and another name for a library. None of these places lies in the combat tables or in the code of the damage multipliers: the editor
reads the same weapons, attacks, armour and multipliers from both.

## New types, models and textures (2027-01-01)

A type, a model and a texture in places that are empty in the shipped files work in the unchanged u9.exe (run in the Linux port, 5522, 7999 and 7999): drawn, and tested for
collisions by its faces like any wall, with the flags of a wall type. What the game needs is in [modding.md](modding.md).

A record of `sdInfo16.flx` (the same in `sdInfo.flx` and `sdInfoC.flx`) has 48 bytes for the texture of the same number: at +0x14 and +0x24 its width and height, a u32 each. All
6,599 agree with their texture's first frame. A texture without a record is drawn as the picture "default".

**The three texture files** hold the same pictures: `bitmap16.flx` in 16 bits, `bitmapsh.flx` in 8 bits with the palette `ankh.pal`, `bitmapC.flx` compressed (DXT1). Records
laid out as below, made from the game's own pictures, equal the shipped ones to the byte but for the pixels of the last two and the colour numbers (hundreds were compared).
Textures made this way were drawn by the unchanged u9.exe in the Linux port, which used one of the three; the other two were compared with shipped ones only.

- Smaller copies follow the picture, each half as wide and high: in 16 and 8 bits down to 4 pixels on the shorter side, but at most five; compressed, down to 1 pixel. The record's
  u16 at +2 counts them.
- The frame's first u32: bits 0 to 7 a colour number, 8 to 11 the format (16 bits: 4 solid, 5 with holes; 8 bits: 0; compressed: 0 solid, 1 with holes), 12 to 27 the key
  colour, bit 29 set, bit 30 set when there is no key.
- Holes have the key colour in 16 bits (5 bits a part, top bit clear), colour 254 in 8 bits, and DXT1's own clear value. The key is 5-5-5 in the 16-bit and compressed files and 5-6-5 in the
  8-bit one.
- A compressed frame's table of rows says where each copy starts; the rest of the table is filler.
- The size record: +0x00 the colour number and, in bit 8, holes; +0x04 the powers of two of width and height, a byte each; +0x08 the number of copies, and bit 16 in `sdInfo16`; +0x0C
  0x1010100, or 0x1000100 with a key; +0x10 the key; +0x2C 1, or 0x10001 when compressed.

**Plain colours.** A face without a texture shows its colour only with flag 1. Every visible plain face of the game's models has it.

## 35. What hello's notes confirm and add (2027-01-02)

**hello** gave this project a list of the original's faults, notes on scripts, and tables of the story flags and of the handlers of things. They were made from the same program without
knowing these notes, so where both say the same it counts as a second reading.

**The same in both:** the commands of scripts (docs/trigger-scripts.md), with the branches, the flag map, the things that run scripts and the paths that overwrite a script under way;
room for 2,045 objects in a cell (0x4CD010); boxes of only the first 2,666 models in `dimension.dat`; 159 creatures at once; and of the faults in saved games those of section 23: poison, Time Stop,
Armageddon, the camera's flight, the purple potion, invisibility and the Wizard Eye. All 61 flags above 480 that they saw in use have a name in `names/trigger-names.txt`.

**New here, by hello:**

- **The zones of `areas.flx` that should bring creatures at random never do.** The draw (0x4135E0, 0x413660) happens while the ground of a cell is being made (0x52A6D0), before the cell
  counts as loaded, and a thing is refused in a cell that is not (0x573480). Creatures come from generators and from those placed on the map. The draw and the refusal were
  read here too; that none ever appears is from hello's runs of the game. **Medium**.
- **Two shipped scripts have no end mark:** 58 and 631. The game goes on into the next record, 59 and 632, and runs that as well.
- **The program itself uses flags outside conversations** in about 30 places, among them 365 to 369 when a spell is cast, 302 for Armageddon and the Life Barrier, 331 for a ship under sail,
  349 for moongates and 766 for the Wizard Eye.
- **Nothing tells the game that somebody died.** The shipped quests find out with a timer (type 1094) whose script counts the victim again and again (command 15) and sets the flag when nobody is left.
- **A saved game keeps the records of the types 0 to 511 only.** Those of things are read from `types.dat` at every start, so a new type of thing should survive saving and loading. Not tried here.
- **The spellbook and the ritual differ:** Telekinesis also takes mandrake, and Lightning Storm blood moss where the book says black pearl.
- **Lines nobody hears:** the Guardian's steps 105 and 111 and Lord British's 105 are started by nothing.
