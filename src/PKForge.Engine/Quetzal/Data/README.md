# Pokémon Quetzal species table

`species.txt` gives the species ids Quetzal stores past the national 898 as PKHeX reads them:
`id national form [form name]`. Ids up to 898 are the national ones. An id it does not list
stays `Species N`: it can be kept in the Bank and go back to Quetzal, nowhere else.

The proof comes from real saves, which are not shipped: a Pokémon the game never nicknamed
stores its species' name, or none when that name is longer than 10 letters.
`QuetzalTests.DefaultNicknamesAgreeWithEveryProvenSpecies` reads every such Pokémon in the
local samples against this table.

## 899-1206: pokeemerald-expansion's forms

Quetzal keeps the forms list pokeemerald-expansion had before Legends Arceus, with
`FORMS_START` at `SPECIES_CALYREX`: rh-hideout/pokeemerald-expansion commit `84d713a50f`
(2022-04-14), `include/constants/species.h`. 74 default nicknames across the range name the
species this list gives, and none differs. Rotom's five forms and White Kyurem also know their
form's own move.

Forms take PKHeX's numbers. The cosplay Pikachu (986-991) are form 0 with their name, since
PKHeX numbers them only in generation 6; Battle Bond Greninja is form 0, as in Soul Gold's table.

## 1207-1469: Quetzal's own order

Quetzal's source is not public. Each run below follows the national order, and default
nicknames on both sides of every gap leave one species for each id in it:

- 1207-1213: national 899-905.
- 1214-1222: national 906-914. 1216 also knows Flower Trick.
- 1223-1237: Hisui's forms in national order, Basculin's white stripes (1232) and Zorua (1233)
  between Lilligant (1231) and Zoroark (1234).
- 1241-1243: Enamorus Therian, Dialga and Palkia Origin.
- 1244-1339: national 915-1010. 1252 knows Revival Blessing; the 13 ids with no name all have
  one longer than 10 letters (Scream Tail, Iron Valiant, Walking Wake…).
- 1351-1353: Paldea's Tauros (Blaze knows Flare Blitz, Aqua Wave Crash) and Wooper.
- 1354-1360: national 1011-1017.
- 1361-1363: Bloodmoon Ursaluna (knows Blood Moon), Artisan Poltchageist (Poltchageist's moves)
  and Masterpiece Sinistcha.
- 1364-1366: three Ogerpon, named so in one save, and the stored stats of a party 1365 are Ogerpon's.
  Which mask each wears isn't known (that 1365 holds the Cornerstone Mask, the others hold nothing), so
  they are read as Ogerpon with no mask named.
- 1374: Raging Bolt. It has no name, and knows Draco Meteor, Volt Switch, Thunderbolt and
  Solar Beam, which only Mew, Miraidon and Raging Bolt all learn in the official games.
- 1373, 1375, 1376: Gouging Fire, Iron Boulder and Iron Crown, named by a player who has them (issue 113).
  They are around Raging Bolt in national order, as here.
- 1469: Partner Pikachu. A party one has Let's Go's stats (45/80/50/75/60/120), another knows
  Splishy Splash.
- 1471-1519: the Megas of Legends: Z-A, then those of its Mega Dimension, each group in national
  order. A finished 9.1 save with permanent Megas names 1476 Feraligatr, 1489 Floette, 1513 Zeraora
  and 1519 Baxcalibur; 1494 is named Zygarde and 1512 knows Fleur Cannon (Magearna). Between those,
  the official Megas are exactly as many as the ids, and the next one, 1520, is Browt. The party's
  stored stats equal the formula on Legends: Z-A's base stats. Their abilities are not known.

## Not listed

- 1238-1240: three ids for the two Hisui forms left (Avalugg, Decidueye).
- 1340-1350: Paldea's other forms; no sample is nicknamed.
- 1367 onwards, but for 1373-1376, 1469 and the Megas: 1520 (Browt) and 1524 are generation 10 species PKHeX does not have.
