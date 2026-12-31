# How NPCs and creatures find their way

From reading the decompile (2026-11-25) and checking the data. The A* search was checked against the source on 2026-12-30. The
`highway.dat` layout is checked against the shipped file in full. Addresses are in
[exe-research.md](../exe-research.md) section 7.

Ultima IX has no navigation mesh and no precomputed walk grid. A creature finds its way by searching on the spot,
against the level's real geometry. Long trips follow a road network of placed markers.

## 1. Moving about: a small A* search for each move

When an NPC or a creature sets off somewhere (to an attack target, a schedule spot, the next marker), the game makes
a pathfinder for that move. It lays a small grid along the straight line from the creature to its goal:
- cells about the creature's width (its radius × √2, at most 64 units);
- at least 10 cells along the line, up to 15 across it.

The creature walks straight at first and uses the grid when something is in the way. The game then runs A* over it:
- moves to the four neighbours cost 1 each;
- the estimate is the number of cells to the goal (Manhattan distance);
- the work is spread over several frames;
- if the goal can't be reached, the creature heads for the closest cell it found when the mover asks for that (strolls and
  detours); otherwise the walk fails.

**What blocks the way is the level itself.** To try a cell, the game puts the creature's own collision body there,
asks the physics code how high the ground is, and takes the body back. A cell is open when:
- the step up or down from the cell before is small enough;
- and the slope isn't too steep.

These limits are the creature's own. The cell where the target object itself stands counts as open.
Flying and swimming creatures don't search: they go straight. Terrain and placed
pieces block alike, so **new levels need no navigation data**: NPCs walk round walls built with the Kit tab as they do
round the originals. The search's state is kept in savegames.

## 2. Long trips: the highway network (`static/highway.dat`)

NPC schedules (going home, to work, to the tavern) send people between places along **highways**: chains of points
the designers placed as markers. The game walks each leg between two points with the search above.

**The points are placed markers.** Each highway point is a marker (type 1134) whose link number is the point's id:
50000 to 64117. The file repeats its position. For example, point 53501 is at (42449, 32328) object units, exactly
where Britannia's marker with link 53501 stands.

**The file**, little-endian:

| Part | Layout |
|---|---|
| Header | u32 point count (815), u32 highway count (149) |
| Points | point count × 12 bytes: u32 id (a marker's link), u32 x, u32 y (object units, 128 per terrain point) |
| Highways | u32 byte size (2,612), then highway count records: u16 from-point, u16 to-point, u16 point count, i32 cost, then the u16 point ids in order (the first is from, the last to) |

- The cost is the path's length in object units divided by 16. For example, highway 53508 → 53501 has 8 points,
  1,318 units long, cost 82.
- 311 of the 815 points lie on a highway. The others are kept in the file all the same.

- The shipped costs differ from the length ÷ 16 by at most 4.
- A highway goes one way. 38 pairs of ends have one each way. Some shipped highways end where they start; the code
  ends such a trip at once, because it looks at each point reached whether it is the end.
- The file doesn't say which map a point is on. The marker does: the highways are on map 9, a few on 40, 44, 140 and 145.
- Schedules ask for all 149 highways, and for no pair that has none.

**How the game uses it** (from the decompiled source; addresses in exe-research.md):
- A schedule entry names the two ends, and the game looks for exactly that pair. It doesn't join highways up.
- The speed is the cost divided by the seconds the schedule allows, kept between 1 and 30. With no time given it is 7.5.
  Only an NPC far from the player uses it; one near the player walks or runs at the normal pace.
- An NPC near the player walks with the search above, one point after another. One far away is moved along the line, up
  to 512 units at a time. A point counts as reached within 64 units.
- A schedule can also put an NPC at a point at once, on another map too. It takes the marker's height and turn, and the
  marker's SF Trigger A script runs, only when the point is on the Avatar's map (and, for the script, loaded).

The limits:
- "HighwayManager : Out of moving npc slots!": it moves 64 NPCs at a time.
- "Npc trying to move on unknown highway (%d to %d)!": a schedule asks for a pair of points with no highway between
  them.

A leftover straight-line mover (`BeeLinePathFind`) is wired to a switch that nothing turns on.

## 3. Scripted routes and patrols

- **Script command 0x39** starts a follower that moves an object from marker to marker (type 1134): the one with the
  current link, then link + 1, link + 2 and so on. A route is a run of markers with consecutive links.
- **Patrols** walk between markers. On reaching one, they run its SF Trigger A script.
- Between markers, both use the search of section 1.

## For editing

- **Walls, rooms and other geometry** need nothing more: the search reads the level as it is.
- **New routes** for scripts and patrols are markers with consecutive links. The editor can place those today.
- **New highways** need entries in `highway.dat` for markers whose links are the new points' ids. The editor's Highways
  tab makes both together. Nobody travels a new highway until a schedule (`static/activity.flx`) names its ends
  ([npc-schedules.md](npc-schedules.md)).
