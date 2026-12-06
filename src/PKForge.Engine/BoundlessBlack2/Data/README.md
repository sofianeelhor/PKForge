# Boundless Black 2 data pack

Tables for Pokémon Boundless Black 2 (magickappy's binary hack of Black 2), read from the
patched ROM by `tools/BoundlessTables/generate.py`. Embedded as `boundlessblack2.<name>.json`
by `PKForge.Engine.csproj`.

## Source pin

Boundless Black 2 **v1.0.9** applied to Pokémon Black 2 USA (game code `IMWE`, ROM SHA-1
`991eeed0106c972e325f1da3c90b2760769712ff`). The script refuses any other ROM. A newer
patch may move ids, so each version gets regenerated and checked again.

- `a/0/0/2` text banks: species 90, abilities 374, items 64, moves 403, form names 450
- `a/0/1/6` personal data: base stats, types, gender ratio, growth, abilities, forms
- `a/0/2/1` move data (PP), `a/0/2/4` item data (bag pocket)
- `a/0/1/9` evolutions, one 42-byte file per personal record
- `a/0/1/8` level-up moves, `a/1/2/4` egg moves, both one file per personal record

National names come from the PKHeX checkout in `external/PKHeX`.

## Ids

- **Species**: the game's internal ids. 1-649 are the national ones. The hack's 376 newer
  species are 710-1085, one for each of national 650-1025, in the hack's own dex order
  (710 Froakie is national 656, 809 Chespin is 650). The ROM cuts names to 10 characters
  ("Corvknight"), so they are matched to the one national name they are a subsequence
  of, and the tables carry PKHeX's full names. `rom` keeps the game's own name when it
  differs: PKForge writes it as the default nickname, the way the game does.
- **Forms**: the game's own form numbers, keyed `species-form`. A species' form f uses
  personal record (index at 0x1C) + f - 1. `pk` is the PKHeX form it is: a PKHeX form
  name, `#n` for PKHeX form n, `#ng` for form n as a Gigantamax, `Gmax` for form 0 as one.
  The hack's own form names (bank 450 from line 1109, in species and form order) are kept
  in `name`. Battle forms and Black 2's forms have no name there: they are listed in the
  script, which fails if the names don't come out exactly at the bank's end.
  The hack makes Gigantamax a held-item form, like a Mega (Venusaurite G…), with its
  own stats (+100). Vivillon's form 0 is Archipelago: forms 1-19 name every other pattern,
  and the game draws form 0 with Archipelago's wings.
- **Moves**: the national ids. The hack implements 672 of 919; the others are `-----`
  in the ROM and left out here.
- **Abilities**: the national id is in `national`. Up to 298 the ids are the national ones;
  past it they shift (299 Mind's Eye is national 300), and 308-314 and 400-413 are the
  hack's own (Piercing Drill, Canopy…). Personal data keeps the low byte in the vanilla
  slot and marks the record "B2" at 0x39, with one high bit per slot at 0x35-0x37.
- **Items**: 1-638 are Black 2's, whose ids are the national ones, except 431 (the Poké
  Radar's slot, now the DexNav). Past 638 they are the hack's own, matched by name;
  the "…ite G" stones, the costumes and a few key items have no PKHeX id. `pocket` is bits
  7-10 of the u16 at 8 of the item record.

- **Evolutions**: `[method, parameter, species, form]`, keyed like the forms ("species" or
  "species-form" for a form with a record of its own; a costume Pikachu's list is empty). The
  ROM's target is species | (form + 1) << 11, 0 there keeping the form the Pokémon has: it is
  written as form -1. Methods 1-27 are Black 2's. 32-45 are the hack's own, read from what
  each one evolves: 32 / 33 / 43 level by day / at night / at dusk (Rockruff), 34 level with a
  Dark-type in the party (Pancham, level in the low byte), 35 level in the rain (Sliggoo),
  36 / 37 / 39 friendship of at least the parameter by day / at night / any time, 38 steps
  (Pawmo), 41 an item under a full moon (Ursaring), 42 friendship (high byte) with a move of
  a type (low byte, 17 Fairy: Sylveon), 44 an item into a form (the Hisuian evolutions,
  Kubfu), 45 level with the nature deciding the form (Toxel, bit 8 for Low Key).
  Eevee's record holds 7 ways and Eevee has 8: the game's code evolves it into Vaporeon with
  a Water Stone (seen in the game), so the script adds `[8, 84, 134, -1]` and fails if the
  record ever changes.
- **Learnsets**: `learnsets.json`, flat `[move, level, move, level, ...]` keyed like the
  evolutions; level 0 is a move learned on evolving into it. A form is listed only when its
  list differs from its species'.
- **Egg moves**: `eggmoves.json`, the moves by species. **Breeding**: `breeding.json`, by
  species `[hatch cycles, base friendship, egg group 1, egg group 2]` (personal data 0x13,
  0x14, 0x16, 0x17).

## Checks

`tests/PKForge.Engine.Tests/BoundlessBlack2DataTests.cs` checks every species' base stats
and types against the newest game that has it, and every form against the PKHeX form its
`pk` names, except Gigantamax forms and the forms the hack changes itself (Pikachu's
costumes and caps, Mega Starmie, Terapagos' Terastal and Stellar forms).

## Source

These tables are names and numbers read from the game so PKForge can read its saves.
Credit goes to the hack's author.
