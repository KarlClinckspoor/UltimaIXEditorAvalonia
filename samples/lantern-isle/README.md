# Lantern Isle

A small adventure to take apart. The light of an island has gone out while boats are at sea. Three people know something
about it, the oil is not where it should be, and the ladder of the lighthouse is broken.

It has one of each thing an adventure needs:

| What | How it is made |
|---|---|
| A map | an empty one, an island raised from the sea, painted, with a house and a lighthouse copied from Britannia |
| A second map | a cave: one chamber of a dungeon and the slope down to it, copied into an empty underground map |
| A way between maps | two squares of ground cut away, a piece of a cave behind them, a zone in it and one in the cave |
| A secret door | two boulders and a [lever](scripts/lever.txt) that sends each to a marker of its own |
| A thing to find | the oil, with a text that opens when it is picked up (its property "Ribbon Text Override", a book number) |
| A climb | seven stones round the tower. One timer runs [two](scripts/stones-1.txt) [scripts](scripts/stones-2.txt) in turn: one half of the stones comes while the other fades |
| Another start | a new game begins on its shore in the evening; a zone there dresses the Avatar |
| Three characters | characters of the game with other names, homes and days |
| Their conversations | [dialogue](dialogue), for the Linux port |
| A scene | a zone at the top of the lighthouse that asks for the oil, three camera views, the fire and the turning beam |
| A story | six flags in [names.txt](dialogue/names.txt), used by the conversations and the scripts |

## Building it

There are no files of the game here. **Open Lantern Isle…** in the editor's Examples menu builds the sample from your game, in a copy of
its own, and opens it at map 91. Then choose Play > **Play from the start**. The conversations need the Linux port.

Or build it from the command line:

    u9 sample <a copy of your game folder>

**Use a copy there.** It changes characters, scripts and the start of the game.

To pass on an adventure made like this, choose File > Export changes as mod and pick its conversations there: one `.u9mod`
holds everything. See "Making a mod" in the manual. A mod made from this sample holds parts of the
game's own house, as every map with copied objects does.

## Playing it

The Avatar looks out to sea at first: turn round and follow the path. Speak to Orla in front of the house. The
rest is told there. (Bram is at the shore, Pip by the fire west of the house. Do not call Pip a thief.)

- **The cave** is south of Pip's fire, by the sea. The lever stands left of the boulders.
- **The oil** opens a text when it is picked up. Escape closes it; time stands still until then.
- **The climb** begins at the west side of the tower. Each stone stays about nine seconds and is away for one. It fades for the
  last four: jump on before it is gone. The next stone comes when the one under you begins to fade. A fall costs a few hit points.
- From the seventh stone, aim at the fire. You land on the railing or inside. Once the light burns, the stones stay.

The texts are free to use and change, under the licence of the editor.
