# Plan: our own dialogue in any version of the game

> **Given up, 2026-12-27.** A DLL would serve Windows only. Conversations of our own come from the Linux port, which reads them
> from text files; the editor has a window for those files (Game > Conversations). Asked for in the port: a conversation for a character
> who has none, named by NPC number. What follows is kept for its facts about the program's versions.

A small DLL that leads the game's conversations to text files of ours: new lines, new replies, new conditions, without
changing `u9.exe`. Written 2026-12-26. **Nothing of it is built yet.** How the game's dialogue works is in
[exe-research.md](exe-research.md), section 2.

## What is there already

- **Changed wording** needs no code: the Dialogue window edits `static/text.flx`, in every version.
- **Whole conversations as text files** exist in the Linux port: a file replaces one conversation, and an interpreter runs
  it by calling the game's own functions. It is written for 1.19f at fixed addresses, and so also fits GOG's copy.
- Missing is the same for the original program, in all its versions.

## What was measured (reading the files; nothing was run)

Five programs were compared: 1.03, 1.05, 1.07, 1.18 and GOG's 1.19f, the official four in unwrapped copies.

| | 1.03 | 1.05 | 1.07 | 1.18 | 1.19f, GOG |
|---|---|---|---|---|---|
| Fetches a character's line | 0x60A680 | 0x60C7C0 | 0x60EC40 | 0x61EE70 | 0x61DE40 |
| Fetches a line of the interface | 0x60A620 | 0x60C760 | 0x60EBE0 | 0x61EE10 | 0x61DDE0 |
| Of the 94 game functions the interpreter calls: other size than in 1.19f | 6 | 5 | 3 | 0 | – |
| Not found | 1 | 1 | 1 | 0 | – |

- One byte pattern for each of the two functions, with addresses left open, finds it exactly once in all five.
- 0x61A920 (give a character an amount of an item) is another, shorter function there: it only adds to what the person has, gold for the
  Avatar included.
- The conversation object is the same in all five versions. The global variables have other addresses in each.

## How it works

1. **Getting in.** The DLL is a `winmm.dll` in the game folder that passes every call on to Windows' own. All five programs
   load it, and neither GOG's files (`ddraw.dll`, `dshow.dll`) nor U9GL's (`dsound.dll`) use that name. No file of the
   game changes. The official 1.03 to 1.18 are encrypted on disk (SafeDisc), so the DLL waits until the code is readable
   in memory. Windows 10 and later do not run SafeDisc programs at all; there only unwrapped copies matter.
2. **Finding its places.** The version is told by its code, not by the file's name or checksum. A table holds each
   version's addresses, and a byte pattern must match at every one before anything is changed. If one does not match, the
   DLL changes nothing and writes why to its log. A half-fitted version is never run.
3. **Redirecting.** Each conversation is a class with a function that runs one step of it. For a conversation that a mod
   replaces, that function's start leads to the interpreter; all others stay the original code.
4. **The files.** The port's format, unchanged, so one mod works in both: steps, lines, replies, conditions on flags and
   items, actions. It names a conversation by its address in 1.19f; the table turns this into the address in the version
   that is running. A file with a mistake is left out, the original stays, and the log says file and line.
5. **New lines** get no entry in `text.dat`. The game then shows the text it was given, for 10 seconds unless the file
   says otherwise.

## Steps

Each step ends with a test that must pass before the next begins.

| | What | Passes when |
|---|---|---|
| 1 | The DLL loads in GOG's copy, passes calls on, finds the version, writes a log. No redirect | The game starts and plays sound, alone and with U9GL; the log names the version |
| 2 | Redirect one line through the line function | One known character says our sentence; all others are as before |
| 3 | The interpreter in the DLL for 1.19f and GOG | Every extracted conversation, run beside the original from the same state, makes the same calls in the same order (the port's test, 247 conversations) |
| 4 | A conversation of our own, in the game | New text, two new replies, a flag set and kept through save and load |
| 5 | Address table and object layout for 1.18 | Step 3's test on 1.18, then step 4 in that game |
| 6 | The same for 1.07, 1.05, 1.03: each function of other size is read and compared by hand; "give an amount" is replaced by the version's own way or refused with a message | As step 5, for each |
| 7 | Editor and mod manager: dialogue files in `.u9mod` packages, installing and removing the DLL, an editor window for the files | A mod installs and is taken out again without a trace |

Steps 1 to 4 are useful alone. 1.18 is next because all 94 functions have the same size there. The oldest three come last:
they are the most work.

## Limits that stay

- New lines have no voice. A mod could add clips to `Speech.flx` and keys to `text.dat` later (codec 0, untried in the game).
- At most 32 replies at once; the game does not check, so the DLL must refuse more. Two replies of one menu must differ.
- Western European letters only (Windows-1252).
- A conversation is replaced whole, so two mods that change the same one do not mix; the later one wins.
- A character who has no conversation in the program cannot get one this way: there is no class to redirect. Whether the
  general one for guards and passers-by can be used for them is to be looked at in step 4.

## Risks

| Risk | What we do |
|---|---|
| An older version keeps its data elsewhere, and a wrong read crashes the game or spoils a save | Step 5's test compares each call; saves are tried on copies only |
| Another program watches or changes the same code (U9GL checks some before it hooks) | None of our places may be among those it checks; tested together in step 1 |
| A virus scanner objects to a `winmm.dll` beside a game | Source and build are public; the manager says what it installs |
| Windows takes its own `winmm.dll` instead of ours | Seen at once in step 1; then the mod manager starts the game and loads the DLL itself |

## Rules

- No text or code of the game in this repository or in a mod: extracted conversations hold the game's words and stay on the
  player's computer. The DLL holds addresses and patterns only.
- Findings about each version go into `exe-research.md` in prose, and are checked by a second reader before code relies on them.

## To decide before step 1

- A DLL of its own (planned here, works with and without U9GL), or a part offered to U9GL.
- Whether the interpreter's source is shared with the Linux port or copied: shared means one format and one set of tests.
