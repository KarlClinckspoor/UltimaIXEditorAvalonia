# How strong the creatures are against each other

Measured on 2026-12-28 in the Linux port: 47 creatures, everybody against everybody, four times each (4,324 fights; the
places of the two were exchanged and the random numbers changed). Nothing here is worked out from tables; it is what happened.

| # | Creature (type) | Rating | ± | Won | Lost | Undecided | Typical win (s) |
|---|---|---|---|---|---|---|---|
| 1 | Bloated Demon (33) | 1423 | 37 | 135 | 0 | 45 | 11 |
| 2 | GenericGhost1 (66) | 1418 | 35 | 146 | 12 | 22 | 9 |
| 3 | Demon (184) | 1418 | 28 | 134 | 0 | 46 | 11 |
| 4 | Slasher Demon* (130) | 1413 | 30 | 140 | 7 | 33 | 18 |
| 5 | Stone Demon (134) | 1336 | 32 | 116 | 1 | 63 | 24 |
| 6 | GenericWrongGuard (74) | 1285 | 26 | 115 | 14 | 51 | 13 |
| 7 | Liche (300) | 1257 | 30 | 121 | 28 | 31 | 26 |
| 8 | Gazer (202) | 1247 | 25 | 119 | 29 | 32 | 7 |
| 9 | Goblin Captain (34) | 1244 | 23 | 120 | 31 | 29 | 10 |
| 10 | Hellhound (47) | 1234 | 24 | 116 | 30 | 34 | 7 |
| 11 | Terfin Gargoyle Drone (137) | 1228 | 27 | 116 | 32 | 32 | 10 |
| 12 | Skeleton (203) | 1215 | 31 | 118 | 38 | 24 | 7 |
| 13 | Creeper Plant (45) | 1209 | 25 | 110 | 32 | 38 | 7 |
| 14 | Dragon* (326) | 1127 | 23 | 78 | 28 | 74 | 2 |
| 15 | Blue Dragon* (149) | 1111 | 19 | 70 | 26 | 84 | 2 |
| 16 | Phase Spider (195) | 1102 | 21 | 99 | 58 | 23 | 4 |
| 17 | GargoyleDrone (220) | 1075 | 23 | 92 | 61 | 27 | 7 |
| 18 | Ice Hound (46) | 1065 | 28 | 92 | 65 | 23 | 14 |
| 19 | Crusty (142) | 1054 | 17 | 80 | 57 | 43 | 11 |
| 20 | Amys Gazer (191) | 1017 | 25 | 85 | 76 | 19 | 6 |
| 21 | Arctic Wolf (152) | 1002 | 21 | 76 | 73 | 31 | 8 |
| 22 | Generic Pirate (15) | 950 | 20 | 66 | 83 | 31 | 20 |
| 23 | Giant Spider (242) | 937 | 20 | 69 | 91 | 20 | 6 |
| 24 | Generic Ninja (44) | 929 | 19 | 40 | 65 | 75 | 26 |
| 25 | generic spirits (210) | 909 | 18 | 0 | 33 | 147 | - |
| 26 | Vampire Bat (35) | 906 | 24 | 10 | 44 | 126 | 40 |
| 27 | Giant Bat (193) | 898 | 17 | 0 | 37 | 143 | - |
| 28 | Goblin Grunt (192) | 890 | 24 | 55 | 95 | 30 | 9 |
| 29 | Wolf (198) | 890 | 21 | 56 | 96 | 28 | 8 |
| 30 | Zombie (206) | 888 | 21 | 51 | 92 | 37 | 10 |
| 31 | Vulture (187) | 880 | 16 | 13 | 57 | 110 | 7 |
| 32 | Generic Brute (207) | 869 | 20 | 27 | 75 | 78 | 46 |
| 33 | Terfin Winged Gargoyle (56) | 858 | 17 | 1 | 53 | 126 | 30 |
| 34 | Skeleton Archer (196) | 837 | 20 | 21 | 81 | 78 | 30 |
| 35 | Generic Bandit (19) | 831 | 18 | 46 | 108 | 26 | 14 |
| 36 | Generic Robinhood (50) | 814 | 17 | 29 | 97 | 54 | 29 |
| 37 | SmallSpider (158) | 795 | 26 | 31 | 106 | 43 | 11 |
| 38 | Giant Rat (194) | 780 | 24 | 37 | 117 | 26 | 18 |
| 39 | Goblin Commander (17) | 708 | 19 | 0 | 103 | 77 | - |
| 40 | Winged Gargoyle (16) | 705 | 20 | 0 | 104 | 76 | - |
| 41 | Leggy (204) | 680 | 17 | 0 | 111 | 69 | - |
| 42 | Torsoid (205) | 680 | 22 | 0 | 111 | 69 | - |
| 43 | Generic Thug (288) | 662 | 24 | 8 | 124 | 48 | 16 |
| 44 | Generic Mage (76) | 615 | 22 | 0 | 128 | 52 | - |
| 45 | Dog (304) | 611 | 25 | 1 | 130 | 49 | 52 |

\* Only roughly comparable, see below.

**Reading it.** The average is 1000. 100 points more means winning about 64 of 100 decided fights, 200 points about 76, 400
points about 91. An undecided fight counts as half a win for each. The third column is one standard deviation, from drawing
the fights again at random; two creatures closer than that are equal. "Typical win" is the median length of the won fights.
Names are those of `NPC.FLX`.

## How it was done

- An empty flat map of 256 x 256 points. Two creatures stand about 280 units apart (dragons and their opponents 520 or more)
  and come out of monster generators with a link number of their own each, which makes them enemies.
- The Avatar stands by, and the creatures leave them alone (bit 0x2000 of record +0xC4).
- A fight lasts at most 90 seconds of game time (120 for dragon against dragon). Whose own body falls first has lost,
  whatever it leaves behind or has called up. A demon's Hellhound and a Liche's undead do fight on its side.
- Strength is a Bradley-Terry fit with one drawn fight against an average creature added for each.
- The program was changed in a private copy so that blows of creatures out of view count
  ([exe-research.md](../exe-research.md), section 19). In view, changed and unchanged gave the same winners for eight pairs.

## What to know about single creatures

- **About a third of the fights stay undecided.** In two thirds of those nobody was hurt at all.
- **Dragons and the Slasher Demon are made for the Avatar.** They measure the distance to the Avatar, not to their opponent
  (0x4507B0, 0x528E70), and a dragon turns towards the Avatar and breathes only if it then sees its target (0x450B10). Their
  rating depends on where everybody stands. The Slasher Demon hurt nobody in 170 fights, nearly all 2,100 units from the Avatar, and won
  140 of 180 at 700 units.
- **The Red Dragon (212) has no rating.** Its range is 500 units (the Blue Dragon's 1000, the Dragon's 1800); it stood about
  700 from the Avatar and hardly fought.
- **The Chest Mimic (186) has no rating** either: it stays a closed chest until somebody opens it. All its fights were draws.
- **Never hurt anybody:** Goblin Commander, Winged Gargoyle, Generic Mage, Leggy, Torsoid and the generic spirits (whose
  blow drains mana only). The Giant Bat, the Terfin Winged Gargoyle and the Dog did so once or twice in some 180 fights.
- **The Zombie** falls into a Leggy and a Torsoid. They have no link number, so its opponent does not take them for enemies.
- **Not in the table:** Magic Dart, Pirate Ship, Predatory Fish, Sea Monster (needs water), Bills Mage, Demon Triumvirate
  (cannot be hurt), Bandit 296 (never attacks), Hariam, GenericWyrmguard and a second ghost (69).

## Against the numbers on paper

`u9 combat-balance` reckons the blows the Avatar needs for each creature, and the damage of its own blow. For the 39 rated
creatures with both numbers the rank correlation with the rating is 0.77 for the first, 0.76 for the second and 0.85 for their
product. So the tables give a fair idea of the order. They miss what depends on behaviour: who circles, who waits, who cannot
reach.
