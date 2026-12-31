# What NPCs do through the day

From reading the decompiled source (2026-12-27) and checking the shipped file in full. Addresses are in
[exe-research.md](../exe-research.md) section 15. The editor shows and edits all of this (Game > Characters and schedules).

## The file

`static/activity.flx` has a record for each NPC number, 0 to 351; 215 of them are used. An NPC's number is its object type.
A record is a u32 number of schedules and a u32 number of bytes that follow. Then the schedules, one after another:

| Part | Layout |
|---|---|
| Head | u8 number, 15 bytes name (ends at the first 0; what follows is garbage) |
| Entries | up to 32 of 9 bytes: u8 kind, u16 A, u16 B, u16 start minute, u16 seconds × 4 |
| End | an entry of kind 0xFF, left out after 32 entries |

The names are only for the makers ("Sequence 1", "Loiter"). The lowest two bits of the seconds' word are dropped.

## The entries

| Kind | What it does |
|---|---|
| 0, 11 | nothing; 11 is a label with number A |
| 1, 2 | walks or runs the highway from point A to point B ([npc-movement.md](npc-movement.md)); the seconds set the speed only while the NPC is far from the Avatar |
| 3 | puts the NPC at highway point A at once, on map B (0: the same map) |
| 4 | starts activity A with target B for so many seconds (0: no end) |
| 5 | uses the NPC with trigger code A |
| 6 | uses the nearest object of usecode class A (TYPES.DAT +4, not the type) within 0x500 units |
| 7, 8 | starts schedule A on top of this one; goes back to the one below |
| 9 | runs the NPC's own trigger script A (0, 1: OO Trigger A, B; 2, 3: SF Trigger A, B) |
| 10 | goes on with schedule A instead |
| 12 | goes to label A in this schedule |

## How a schedule runs

- Every NPC starts with schedule 1, and only when that is the first in its record. If the current number does not exist, the
  game goes back to 1.
- The entries run in order. A trip and an activity take time; everything else happens at once, and the next entry follows.
  After the last, the first comes again.
- **A jump back to a label must have something that takes time in between:** a trip, an activity or another schedule. The
  game works through the other entries in one go (0x4043D0), so a round of only these never ends and the game freezes.
- **An entry with a start time** runs from that minute of the day until the time of the next entry that has another one
  (after the last timed entry: the first one's). Reached outside that span, the NPC waits there and does its Default
  Activity (property 0x44). When a timed entry's span begins, the NPC breaks off what it does and goes on from that
  entry. Minute 0 means no time, and the clock counts midnight as minute 1.
- Activities only run on the map the Avatar is on. Elsewhere they are passed over at once; trips and jumps go on.
- Going back to a schedule (kind 8) starts it from its first entry. The stack is 8 deep.
- A conversation or a fight interrupts the schedule. It goes on afterwards.
- Trigger scripts change schedules with command 0x31: that is how a character's days change in the story. Whether the code
  of conversations does so in another way has not been looked at.

## Activities

The numbers the game knows (0x404D70). Any other number does nothing; 21 shipped entries have such numbers.

| Number | Activity | Target |
|---|---|---|
| 1 | stands | |
| 2 | strolls within 320 units of where it was | |
| 3 | wanders | |
| 4, 36 | walks from marker to marker; 4 looks for a way round when blocked | link of the first marker |
| 35 | the same with pauses, back and forth | link of the first marker |
| 5 | paces straight on and turns round when blocked | direction in degrees |
| 13, 38 | passes the time: strolls, gestures, leans on walls, sits, lies down; 38 ends when out of view | |
| 16 | hammers at an anvil, between strolls | |
| 17 | begs from people within 640 units | |
| 18 | reads a book, between strolls (shopkeepers) | |
| 20 | prays | link of an object to face |
| 23 | listens, with gestures | usecode class of an object to face |
| 24 | makes one gesture | the gesture |
| 25, 26, 27 | touches, takes, puts down | link of the object, or of the marker for 27 |
| 28 | turns to face something | its link; 0 is the Avatar |
| 29 | does what its kind of creature does when idle | |
| 30 | sails a ship from marker to marker | link of the first marker |
| 31 | sits in a free chair | |
| 32 | sleeps in a bed | an odd number changes which beds count |
| 33 | makes random gestures | |
| 34 | drinks, between gestures | |
| 37 | dies | |

Markers and objects are looked for near the NPC (at most 0x580 units away), so an NPC has to be there first.

## For editing

- A new character needs nothing but a record here: put it at a point of its map, then give it something to do.
- The Default Activity property is enough for someone who stays in one place all day.
- Saved games keep how far each NPC is, not the schedules themselves. Try changes in a new game all the same.
