> [!IMPORTANT]
> **This is a personal fork, not the original PKForge.** The original app is
> [sofianeelhor/PKForge](https://github.com/sofianeelhor/PKForge). The releases, wiki and Discord
> linked further down belong to the original and don't include this fork's changes, so please
> don't report this fork's problems there.

## About this fork

This fork focuses on one thing: making the Bank a safe place to keep Pokémon from **ROM hacks**,
and showing them the way their own game does.

ROM hacks reuse Pokémon numbers for their own species, so the original app often shows a hack's
Pokémon as whichever official Pokémon has the same number. This fork reads the hack's own ROM
instead.

**What it adds**

- **Exact-byte storage for pokeemerald-expansion hacks.** Their Pokémon are kept in the Bank
  exactly as the save stored them, and sealed: they can't be edited, converted or sent to an
  official game, and they only go back into a save of the same kind.
- **The game's own data, read from its ROM.** Link a save to its game ROM once (from the save's
  long-press menu on Home, or when you first deposit). PKForge only reads the ROM and never changes
  it. That save's Pokémon then show:
  - the game's own species names and box icons
  - their real types, base stats, abilities, level and stats
  - the game's names for moves, abilities and items
  - the Pokédex category and description

  This applies in the Bank, in the open save's boxes and summaries, and in the Poképark.
- **Origins by save name.** A Bank Pokémon shows which save it came from, under the name you gave
  that save on Home.

**Tested hacks**

| Hack | How the Bank keeps it | Shown with the game's own data |
|---|---|---|
| Super Mariomon | sealed, exact bytes | yes, including its "Tattledex" |
| Pokémon Emerald Seaglass | sealed, exact bytes | yes (checked against the ROM only) |
| Pokémon Clover | as a regular FireRed Pokémon | yes |
| Pokémon Unbound | the original app's support | the original app's support |
| Pokémon Odyssey | not supported: misread as Radical Red, so don't move Pokémon from its boxes | no |

**Limits**

- Only pokeemerald-expansion hacks are sealed. Hacks that PKForge reads as a plain Gen 3 game,
  like Clover, are stored as ordinary FireRed or Emerald Pokémon. They can still be sent to other
  games, where they become the official Pokémon with the same number.
- Unbound and Radical Red Pokémon can still be converted for other games, as in the original.
- A sealed Pokémon goes back into any save of the same kind, not only the hack it came from.
- Saves of Emerald Exceeded, Elite Redux, Fire Red Extended, Crystal Advance Redux and Quetzal
  can't send Pokémon to the Bank yet.
- The Poképark daycare and the Pokéwalker work out levels and stats with official data, which is
  wrong for hacks like Clover. Keep their "write back" setting off when you use such hacks.
- Moves a hack changed show their name only.

**Building**

This fork has no releases. Build the APK yourself with the .NET 10 SDK and its `maui-android`
workload, after initializing the git submodules:

```bash
dotnet build src/PKForge.App/PKForge.App.csproj -f net10.0-android -c Debug \
  -p:DiagnosticBuild=true -p:AndroidKeyStore=false \
  -p:AndroidSdkDirectory=<your Android SDK> -p:JavaSdkDirectory=<your JDK 21>
```

`DiagnosticBuild=true` gives the package `org.pkforge.app.debug`, which installs beside the
official app.

*Everything below is the original project's README.*

---

<p align="center"><img src="docs/images/logo-transparent.png" alt="PKForge" width="140" /></p>

<p align="center"><b>A Pokémon save editor and bank for Android, with support for dual-screen handhelds.</b></p>

<p align="center">
  <a href="https://discord.gg/bMtzZmTDfu"><img src="https://img.shields.io/badge/Discord-Join%20the%20server-5865F2?logo=discord&logoColor=white" alt="Discord" /></a>
  <a href="https://github.com/sofianeelhor/PKForge/releases"><img src="https://img.shields.io/badge/Download-APK-2B4E95" alt="Download" /></a>
  <a href="https://github.com/sofianeelhor/PKForge/wiki"><img src="https://img.shields.io/badge/Wiki-Read%20the%20manual-2B4E95" alt="Wiki" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPLv3-blue" alt="License" /></a>
</p>

---

A Pokémon save editor and cross-generation Bank for Android, tuned for dual-screen
handhelds like the AYN Thor.
Built on [PKHeX.Core](https://github.com/kwsch/PKHeX) with the
[Auto Legality Mod](https://github.com/santacrab2/PKHeX-Plugins) built in, so
legalizing a Pokémon works fully offline, on device.

<p align="center">
  <img src="docs/screenshots/dual-screen.png" alt="A box on the main screen, the Pokémon inspector on the second screen" width="100%" />
</p>

Every screen, every emulator and every feature is explained with screenshots in the
**[PKForge wiki](https://github.com/sofianeelhor/PKForge/wiki)**.

Not affiliated with Nintendo, Game Freak, or The Pokémon Company.

> [!CAUTION]
> pkforgeapp.com is **not** an official PKForge site and is not run by the maintainer. Do not download anything from it. Only use releases from this repository.

## Features

- **Manage your Pokémon.** Open any save from a linked emulator or a single file and
  take full control of your team and boxes. Edit stats, IVs, EVs, moves, nature,
  ability, held item, Met/Origin, Tera type, Hyper Training, shininess, friendship,
  Pokérus, and more, with a live legality check as you go.
- **One-tap legalize.** The Auto Legality Mod is built into the app, so legalizing a
  Pokémon works fully offline, on device.
- **Move Pokémon between games.** Grab a Pokémon from one save and drop it into another,
  across generations, from Gen 1 to Gen 9 and back. A preview shows every change and
  the legality verdict before anything is written.
- **A Bank like Pokémon Home.** Store your whole collection in a cross-game Bank with
  as many themed boxes as you need. Organize with the gamepad, keep living dexes, and pull
  anything back out into any save whenever you need it.
- **Track your collection.** The Living Dex tracker follows all 1025 Pokémon across
  every generation, including shiny variants, so you always know what you still need.
- **Living Dex Autopilot.** Builds a living dex from the Pokémon you already own across
  all your games and the Bank. It moves Pokémon (never copies them), evolves trade
  evolutions on the way, and writes nothing until you confirm.
- **Browse and inject events.** The full Mystery Gift database is bundled and works
  offline. Browse Wonder Cards from old distributions and inject them straight into
  your save.
- **Edit the bag.** The bag editor handles any pouch, any item, any quantity, with
  presets and one-tap refills.
- **Item Bank.** Keep items across saves and generations in the Bank's Items tab, send
  them to any game that has them, or make items for any game.
- **Edit the trainer.** Change your name, IDs, money, and gender on the trainer card,
  and manage trainer profiles and records.
- **RNG tools.** Inspect PID, IVs, and nature, and reroll a nature while keeping
  shininess.
- **Batch edit.** The organizer handles multi-select operations: copy, move, duplicate,
  delete, release, and send to the Bank or Poképark in bulk.
- **Breed and hatch.** The egg factory and Day Care / Nursery tools generate eggs and
  hatch Pokémon, including one egg of every species.
- **Complete the Pokédex.** Mark everything seen, generate a living dex, and track
  what is missing.
- **Play with your Pokémon.** The Poképark is a living world where up to 30 of your
  Pokémon live by their tempers, friendships and rivalries, act out scenes together and
  have rare events. Feed them, play with them, take photos. The Nuzlocke report tracks
  first encounters and dupes per route, and the encounter browser shows every way to
  catch a species in each game.
- **Pokéwalker.** Take a Poképark resident on walks counted by your phone's step
  counter, with the Poké Radar, Dowsing, catches and HeartGold / SoulSilver sync.
- **Home-screen widgets.** A living Poképark, the Pokéwalker, your partner Pokémon and
  the Day Care egg, set up from Settings.
- **Every save in one place.** The Saves section lists every save with named snapshots,
  comparisons and conversions for another emulator, plus a Hall of Fame museum across
  all your playthroughs. An optional PKForge folder mirrors the Bank as readable files.
- **Share your teams.** Import and export Showdown sets, and generate QR codes to move
  a set between devices.
- **Game-specific editors.** Grand Underground, Poké Beans, Fashion, and more for each
  game.
- **World & events.** Clock repair for Ruby / Sapphire / Emerald, roaming legendaries,
  re-arming one-time encounters, Entralink and Dream World, Apricorn Box and Pokéwalker,
  honey trees, event flags, and key item events such as the Eon Ticket or the GS Ball.
- **Organize boxes.** Box manager (move, lock, copy, rename, wallpapers), sort by dex,
  level, IVs, type or age, and a legality check and audit of the whole save.
- **ROM hacks.** Pokémon Unbound, Radical Red, GS Chronicles, Elite Redux, Origin
  HeartGold, Fire Red Extended, Crystal Advance Redux, Emerald Exceeded, Pokémon
  Recharged Yellow, Pokémon Quetzal, Pokémon Soul Gold, pokeemerald-expansion hacks
  (Heart & Soul, Lazarus, Lucid, Emerald Enhanced, Perfect Emerald, Team Rocket Edition,
  Black Pearl, Fire Emerald and standard expansion saves), Luminescent Platinum and
  Pokémon Compass are supported with their own data. Recognized hacks that can't be
  edited yet open read-only under their own name; unknown hacks open read-only with a
  warning.
- **HaX and Hardcore modes.** HaX lifts the legality limits. Hardcore turns data editing
  off for challenge runs and RetroAchievements players, while moving Pokémon stays
  possible.
- **Built for handhelds.** Fully playable with a gamepad or by touch. On dual-screen
  devices the second screen shows the Pokémon inspector, game art, Pokédex entries or
  the Poképark journal.
- **Keep your saves safe.** Every write is validated, then preceded by a restore point.
  Only the Pokémon you touched may change, and risky saves open read-only. The 20 most
  recent restore points are kept.

## Screenshots

<p align="center">
  <img src="docs/screenshots/home.png" alt="Home" width="49%" />
  <img src="docs/screenshots/editor.png" alt="Editor" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/bank.png" alt="Bank" width="49%" />
  <img src="docs/screenshots/living-dex.png" alt="Living Dex" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/mystery-gift.png" alt="Mystery Gift" width="49%" />
  <img src="docs/screenshots/bag.png" alt="Bag" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/rng.png" alt="RNG tools" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/trainer-card.png" alt="Trainer card" width="49%" />
  <img src="docs/screenshots/showdown-qr.png" alt="Showdown QR" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/nuzlocke.png" alt="Nuzlocke report" width="49%" />
  <img src="docs/screenshots/encounters.png" alt="Encounter browser" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/generate.png" alt="Generate a Pokémon" width="49%" />
  <img src="docs/screenshots/transfer.png" alt="Transfer preview" width="49%" />
</p>

<p align="center">
  <img src="docs/screenshots/autopilot.png" alt="Living Dex Autopilot" width="49%" />
  <img src="docs/screenshots/link.png" alt="Linking an emulator" width="49%" />
</p>

## Supported games

PKForge reads and edits saves from every mainline generation, plus the GameCube side
games and popular romhacks:

- **Generation I:** Red, Blue, Green (JP), Yellow
- **Generation II:** Gold, Silver, Crystal
- **Generation III:** Ruby, Sapphire, Emerald, FireRed, LeafGreen, Pokémon Box: Ruby & Sapphire, Colosseum, XD: Gale of Darkness
- **Generation IV:** Diamond, Pearl, Platinum, HeartGold, SoulSilver
- **Generation V:** Black, White, Black 2, White 2
- **Generation VI:** X, Y, Omega Ruby, Alpha Sapphire
- **Generation VII:** Sun, Moon, Ultra Sun, Ultra Moon, Let's Go Pikachu, Let's Go Eevee
- **Generation VIII:** Sword, Shield, Brilliant Diamond, Shining Pearl, Legends: Arceus
- **Generation IX:** Scarlet, Violet
- **Romhacks:** Pokémon Unbound, Radical Red, GS Chronicles, Elite Redux, Origin HeartGold, Fire Red Extended, Crystal Advance Redux, Emerald Exceeded, Pokémon Recharged Yellow, Pokémon Quetzal, Pokémon Soul Gold, pokeemerald-expansion hacks, Luminescent Platinum, Pokémon Compass

## Supported emulators

Link a storage unit and PKForge finds your saves automatically:

- **Game Boy / Game Boy Color:** RetroArch, Linkboy, Pizza Boy C, My OldBoy!
- **Game Boy Advance:** RetroArch, Linkboy, Pizza Boy A, My Boy!
- **Nintendo DS:** melonDS, DraStic, RetroArch
- **GameCube:** Dolphin
- **Nintendo 3DS:** Azahar, Lime3DS, Citra MMJ
- **Nintendo Switch:** Eden
- **All in one:** PokeDaisy (Game Boy, Game Boy Advance and Nintendo DS)

You can also open a single save file directly.

## Installation

Download the APK from [Releases](https://github.com/sofianeelhor/PKForge/releases) and
allow installs from unknown sources. First run walks you through linking an emulator or
opening a single save file.

New to PKForge? Start with [Getting Started](https://github.com/sofianeelhor/PKForge/wiki/Getting-Started).
If PKForge finds no saves, the folder picked is usually the wrong one: see
[Choosing the right folder](https://github.com/sofianeelhor/PKForge/wiki/Choosing-the-Right-Folder).

## 💬 Discord

Join for updates, support, bug reports, feature requests, or just to chat about the project.

👉 **[Join the PKForge Discord](https://discord.gg/bMtzZmTDfu)**

[![Discord](https://discordapp.com/api/guilds/1542192456018427926/widget.png?style=banner3&time-)](https://discord.gg/XkeD2vKJCZ)

## Building

.NET 10 SDK with the `maui-android` workload, Android SDK (API 36).

```bash
git submodule update --init --recursive
dotnet test tests/PKForge.Domain.Tests/PKForge.Domain.Tests.csproj
dotnet test tests/PKForge.Engine.Tests/PKForge.Engine.Tests.csproj
dotnet build src/PKForge.App/PKForge.App.csproj -f net10.0-android
```

Version tags build and publish the APK from CI.

### Layout

```
src/PKForge.Domain          contracts and DTOs, no engine or Android dependencies
src/PKForge.Engine          adapters over pinned PKHeX.Core
src/PKForge.AutoMod         compiles the Auto Legality Mod against our Core
src/PKForge.Infrastructure  bank, backups, atomic save writer
src/PKForge.App             MAUI app, SkiaSharp UI, gamepad and second screen
src/PKForge.Chrome          the design system: tokens and painters, pure Skia
tools/ChromePreview         renders the design system off-device
docs/                       architecture, bank model, development, art direction
```

## Credits

- [PKHeX](https://github.com/kwsch/PKHeX) by Kaphotics and every contributor over the
  years, the engine everything runs on
- [spritedmistery](https://www.instagram.com/spritedmistery/), the PKForge logo, the app's
  look, its color schemes and logos, its buttons, and the Poképark's map
- AlchemyBats, the tileset the Poképark's map is built on (tiles by AlchemyBats)
- [PKHeX-Plugins / Auto Legality Mod](https://github.com/santacrab2/PKHeX-Plugins), the
  offline legalizer built into the app
- [PKSM](https://github.com/FlagBrew/PKSM), the pixel chrome this UI builds on (GPL-3,
  see [UI attribution](src/PKForge.App/Resources/UI/ATTRIBUTION.md))
- [SteamGridDB](https://www.steamgriddb.com), cartridge icons, second-screen logos, and
  hero banners for the game library (community submissions; see
  [game art attribution](src/PKForge.App/Resources/GameArt/ATTRIBUTION.md))
- [Pokémon Showdown](https://pokemonshowdown.com) by [Smogon](https://www.smogon.com) and
  the artists of its sprite projects, front sprites and box icons
- [PMDCollab SpriteCollab](https://sprites.pmdcollab.org) and its artists, the Poképark's
  animated sprites and portraits (CC BY-NC 4.0), fetched at runtime and credited by name in
  the park
- [PokeAPI](https://pokeapi.co), item art fetched at runtime and cached on device, and the
  evolution data of the Poképark (BSD-3)
- [game-icons.net](https://game-icons.net) (CC-BY 3.0, © Lorc, Delapouite, Guard13007,
  Carl Olsen and other contributing artists), UI symbols
- [Bulbagarden Archives](https://archives.bulbagarden.net), Pokérus status sprites
- Sprites and Pokémon names © Nintendo, Creatures Inc., GAME FREAK inc.

## License

GPLv3 or later, inherited from PKHeX.Core. See [LICENSE](LICENSE).
