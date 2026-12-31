# How strong the creatures are against each other

Measured on 2026-12-28 and 2026-12-29 in the Linux port: 46 creatures, everybody against everybody, 20 times each (20,415 usable
fights; the places of the two were exchanged and the random numbers changed). Nothing here is worked out from tables; it is what
happened.

| # | Creature (type) | Rating | ± | Won | Lost | Undecided | Typical win (s) |
|---|---|---|---|---|---|---|---|
| 1 | Slasher Demon* (130) | 1495 | 15 | 762 | 45 | 84 | 15 |
| 2 | Bloated Demon (33) | 1472 | 14 | 703 | 0 | 197 | 11 |
| 3 | Demon (184) | 1456 | 11 | 688 | 0 | 212 | 11 |
| 4 | GenericGhost1 (66) | 1411 | 17 | 722 | 79 | 99 | 10 |
| 5 | Stone Demon (134) | 1365 | 11 | 592 | 0 | 308 | 25 |
| 6 | GenericWrongGuard (74) | 1310 | 15 | 605 | 82 | 213 | 15 |
| 7 | Liche (300) | 1275 | 10 | 600 | 134 | 138 | 26 |
| 8 | Hellhound (47) | 1272 | 13 | 602 | 132 | 166 | 7 |
| 9 | Gazer (202) | 1267 | 14 | 627 | 162 | 101 | 8 |
| 10 | Skeleton (203) | 1258 | 20 | 623 | 172 | 105 | 8 |
| 11 | Goblin Captain (34) | 1228 | 11 | 582 | 176 | 142 | 10 |
| 12 | Terfin Gargoyle Drone (137) | 1216 | 14 | 557 | 169 | 173 | 9 |
| 13 | Creeper Plant (45) | 1195 | 11 | 546 | 190 | 162 | 7 |
| 14 | Blue Dragon* (149) | 1132 | 7 | 395 | 146 | 351 | 2 |
| 15 | Dragon* (326) | 1126 | 10 | 391 | 152 | 349 | 2 |
| 16 | Phase Spider (195) | 1106 | 8 | 506 | 301 | 93 | 5 |
| 17 | GargoyleDrone (220) | 1069 | 10 | 452 | 311 | 136 | 7 |
| 18 | Ice Hound (46) | 1062 | 10 | 473 | 345 | 82 | 15 |
| 19 | Amys Gazer (191) | 1042 | 10 | 463 | 368 | 63 | 7 |
| 20 | Crusty (142) | 1040 | 9 | 393 | 306 | 201 | 12 |
| 21 | Red Dragon* (212) | 1031 | 9 | 197 | 124 | 571 | 2 |
| 22 | Arctic Wolf (152) | 981 | 10 | 362 | 383 | 155 | 8 |
| 23 | Generic Pirate (15) | 945 | 11 | 328 | 416 | 156 | 18 |
| 24 | generic spirits (210) | 940 | 5 | 0 | 153 | 667 | - |
| 25 | Generic Ninja (44) | 937 | 10 | 216 | 319 | 365 | 27 |
| 26 | Giant Spider (242) | 927 | 11 | 346 | 468 | 86 | 6 |
| 27 | Vampire Bat (35) | 904 | 8 | 62 | 227 | 611 | 38 |
| 28 | Giant Bat (193) | 893 | 10 | 1 | 186 | 713 | 70 |
| 29 | Zombie (206) | 888 | 10 | 270 | 462 | 166 | 9 |
| 30 | Goblin Grunt (192) | 877 | 13 | 274 | 488 | 138 | 7 |
| 31 | Vulture (187) | 872 | 7 | 60 | 283 | 557 | 7 |
| 32 | Wolf (198) | 859 | 9 | 264 | 510 | 126 | 8 |
| 33 | Generic Brute (207) | 859 | 8 | 131 | 376 | 391 | 19 |
| 34 | Terfin Winged Gargoyle (56) | 853 | 11 | 1 | 257 | 640 | 30 |
| 35 | Skeleton Archer (196) | 826 | 10 | 102 | 407 | 391 | 35 |
| 36 | Generic Bandit (19) | 822 | 11 | 240 | 553 | 107 | 14 |
| 37 | Generic Robinhood (50) | 817 | 9 | 144 | 465 | 291 | 37 |
| 38 | Giant Rat (194) | 758 | 12 | 183 | 602 | 115 | 18 |
| 39 | SmallSpider (158) | 750 | 10 | 143 | 575 | 182 | 12 |
| 40 | Goblin Commander (17) | 690 | 12 | 0 | 522 | 298 | - |
| 41 | Winged Gargoyle (16) | 671 | 11 | 1 | 543 | 275 | 46 |
| 42 | Torsoid (205) | 653 | 11 | 1 | 563 | 255 | 85 |
| 43 | Leggy (204) | 651 | 10 | 2 | 566 | 251 | 56 |
| 44 | Generic Thug (288) | 634 | 11 | 48 | 646 | 206 | 16 |
| 45 | Generic Mage (76) | 594 | 16 | 0 | 620 | 200 | - |
| 46 | Dog (304) | 568 | 11 | 1 | 675 | 224 | 52 |

\* With the Avatar below the floor under the fight, see below.

**Reading it.** The average is 1000. 100 points more means winning about 64 of 100 decided fights, 200 points about 76, 400
points about 91. An undecided fight counts as half a win for each. The third column is one standard deviation, from drawing
the fights again at random; two creatures closer than that are equal. "Typical win" is the median length of the won fights.
Names are those of `NPC.FLX`.

## How it was done

- An empty flat map of 256 x 256 points. Two creatures stand about 280 units apart (dragons and their opponents 520 or more)
  and come out of monster generators with a link number of their own each, which makes them enemies.
- The Avatar stands by, and the creatures leave them alone (bit 0x2000 of record +0xC4). In fights with a dragon or the Slasher
  Demon they lie about 280 units below the floor instead, under the middle of the fight.
- 15 pairs among six creatures that hurt hardly anybody fought only 4 times; 17 other pairs have 12 to 19 usable fights.
- A fight lasts at most 90 seconds of game time (120 for dragon against dragon). Whose own body falls first has lost,
  whatever it leaves behind or has called up. A demon's Hellhound and a Liche's undead do fight on its side.
- Strength is a Bradley-Terry fit with one drawn fight against an average creature added for each.
- The program was changed in a private copy so that blows of creatures out of view count
  ([exe-research.md](../exe-research.md), section 19). In view, changed and unchanged gave the same winners for eight pairs.

## What to know about single creatures

- **28 of 100 fights stay undecided.** In six out of ten of those nobody was hurt at all.
- **Dragons and the Slasher Demon are made for the Avatar.** They measure the distance to the Avatar, not to their opponent
  (0x4507B0, 0x528E70), and a dragon turns towards the Avatar and breathes only if it then sees its target (0x450B10). So their
  rating depends on where the Avatar is. From under the fight, "towards the Avatar" is roughly "towards the opponent". The same 29
  pairs fought once each way: 14 fights were decided with the Avatar about 700 units aside, 22 with them below, and none only
  aside. In 30 pairs of other creatures that had mostly stayed undecided it did not help (8 aside, 4 below).
- **The Red Dragon (212)** attacks only while the Avatar is within 400 units (0.8 of its notice range of 500), the Blue Dragon
  within 800, the Dragon within 1440. With the
  Avatar further away it hardly fights; its rating holds for the Avatar close by.
- **The Chest Mimic (186) has no rating:** it stays a closed chest until somebody opens it. All its fights were draws.
- **Hardly ever hurt anybody:** the opponents of the Goblin Commander, Winged Gargoyle, Generic Mage, Leggy, Torsoid and the
  generic spirits (whose blow drains mana only) were hurt in one or two of some 820 fights each. For the Giant Bat, the Terfin
  Winged Gargoyle and the Dog it was 4 to 9 of 900.
- **The Zombie** falls into a Leggy and a Torsoid. They have no link number, so its opponent does not take them for enemies.
- **Not in the table:** Magic Dart, Pirate Ship, Predatory Fish, Sea Monster (needs water), Bills Mage, Demon Triumvirate
  (cannot be hurt), Bandit 296 (never attacks), Hariam, GenericWyrmguard and a second ghost (69).

## Against the numbers on paper

`u9 combat-balance` reckons the blows the Avatar needs for each creature, and the damage of its own blow. For the 38 rated
creatures with both numbers the rank correlation with the rating is 0.79 for the first, 0.77 for the second and 0.86 for their
product. So the tables give a fair idea of the order. They miss what depends on behaviour: who circles, who waits, who cannot
reach.
