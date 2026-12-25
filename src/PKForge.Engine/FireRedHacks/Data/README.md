# Fire Red Extended and Crystal Advance Redux: where the tables come from

No table file ships here: neither hack publishes its data, and every id PKForge names is
either FireRed's own (PKHeX's Gen 3 tables) or proven by a rule the real saves confirm.
No source repository exists for either hack.

## Fire Red Extended 3.5.3

| Data | Rule | Evidence on the save |
|---|---|---|
| Species 1-251, 277-411 | FireRed internal ids | 30 boxed Pokémon (legendaries, starters) with their default nickname; party Mew (151) |
| Species 440-958 | national + 53 | 87 boxed Pokémon of generations 4-8 whose default nickname is the species name (Turtwig 440, Arceus 546, Genesect 702, Xerneas 769, Melmetal 862, Enamorus 958). The ROM spells Blacephalon "Blacphalon" |
| Species 412-439, 959+ | unnamed ("Species #N") | 959+ are forms and new Megas (1140-1142 nicknamed Deoxys, 1152-1153 Zygarde, 1162 Urshifu, 1181-1183 Galarian birds, 1020-1093 nicknamed Weavile, Dragonite, Torterra, Throh…) whose exact form is not in the save |
| Moves 1-354 | FireRed's | level-10 starters' moves: Ember 52, Water Gun 55, Bubble 145, Lick 122, Howl 336, Odor Sleuth 316, Taunt 269, Smokescreen 108, Vine Whip 22… |
| Moves 355+ | unnamed | 49 distinct ids seen. Neither the national order nor the CFRU (Unbound/Radical Red) order fits all of them: CFRU fits Reshiram/Zekrom's Fire/Thunder Fang 431/433, Victini's Incinerate 474, Heatran's Magma Storm 494, Popplio's Disarming Voice 467, but not Rowlet's 487, Totodile/Mudkip's 498 or the Regis' 393 |
| Items | FireRed's, minus reused ids | FireRed's unnamed "???" ids are reused (item 91 ×999 in the bag); Lum Berry 141, Star Piece 109, Stardust 108 held as expected |
| Growth | FireRed's for 1-411 | every retail-id boxed Pokémon holds the exact level-10 EXP of its retail rate. Past 411 the hack changed rates (Arceus 540 EXP, Type: Null 1000), so those levels are shown when the EXP is a level threshold of exactly one rate and never written |
| Base stats, types, abilities | not assumed | a party Pokémon's stats are recomputed only when its stored stats already equal FireRed's formula (the party Mew does) |

## Crystal Advance Redux

First version: a FireRed (US 1.0) binary hack without a species or move expansion. The party Chikorita (152,
level 5, Oran Berry 139, Tackle 33 / Growl 45 / Vine Whip 22) has exactly the stats FireRed's
base stats give for its IVs, EVs and nature, and its EXP fits Medium Slow. The rest of the
tables are FireRed's, except the mail block 121-132: item 121 (Orange Mail) sits in the Key
Items pocket, so the hack reuses it and those ids are never offered. The save has no boxed
Pokémon: boxes take the party record's first 80 bytes, the form the game itself deposits.

## Crystal Advance Redux, later version (release 13-11-26-2)

The hack moved to the CFRU: its sectors are sealed over the CFRU windows (0xF24, 0xFF0 × 3,
0xD98, 0xFF0 × 8, 0x450), as Radical Red's are, but its Pokémon and its 14 boxes keep the form
above (80-byte records, plain G-A-E-M data, checksum field 0). 4 party and 15 boxed Pokémon:

| Data | Rule | Evidence on the save |
|---|---|---|
| Told from Radical Red | its box records have a zero checksum field at 80-byte steps (a few hold a species of the same family there: a Noctowl Hoothoot's, a Charizard its own); with an empty PC, the Key Items pocket sits at FireRed's SaveBlock1+0x3B8 and holds item 121, or the boxes are named "BOX1" | Radical Red stores 58-byte records, moved its bag and names its boxes "Box1" |
| Species 1-251, 277-411 | FireRed internal ids | 18 Pokémon whose nickname is their species |
| Species 440-546 | national + 53, as in Fire Red Extended | nine Pokémon nicknamed after their species: Torterra 442, Infernape 445, Staraptor 451, Buizel 471, Lucario 501, Gliscor 525, Rotom 532, Phione 542, Shaymin 545 |
| Species 585, 623, 636 | Sirfetch'd, a second Pikachu, the Shadow Lugia | nicknamed SirFetch'd, Pikachu and XD001; the last knows Aeroblast, Safeguard and Recover |
| Species 602 | Hisuian Voltorb | nicknamed Voltorb, knows Leech Seed and Electroweb. Radical Red and Unbound keep Lilligant there, so their table is not used past 411 |
| Moves 1-354 | FireRed's, with the current games' PP | Absorb 25, Mega Drain 15 |
| Moves 355+ | the CFRU's move ids | 405 Electroweb, 406 Flame Charge, 453 Rage Powder, 461 Fairy Wind, 462 Baby-Doll Eyes, each with its PP. Ids past 462 are named but never written |
| Growth | FireRed's for 1-411, unknown past them | every boxed level fits; the level-50 Shaymin and level-5 Phione have the EXP of other rates than the official ones |
| Base stats, types, abilities | FireRed's, only where the newer games kept them | the stats of Quilava, Donphan and Eevee equal the formula; none of the three ever changed, so a species that did change proves nothing |
| Items | as in the first version | |

## What the ROM would unblock

With the hack's ROM (any build of the same version), these tables could be read directly:
Fire Red Extended's move names past 354, its species names past 958, every species' base
stats, types, abilities, growth rate and gender ratio, and both hacks' item names. That would
make species changes, ability editing, withdrawing a boxed Pokémon into the party (Fire Red
Extended) and the bag editable.
