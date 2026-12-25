#!/usr/bin/env python3
"""Builds the Boundless Black 2 tables that the engine embeds, from the patched ROM.

Usage: python3 -I tools/BoundlessTables/generate.py <Boundless Black 2 .nds>
Writes src/PKForge.Engine/BoundlessBlack2/Data/*.json.

The ROM must be the one whose SHA-1 is PINNED_SHA1 (Boundless Black 2 v1.0.9, the
patch applied to Pokémon Black 2 USA). Any other file is refused, so a table can never
drift from the version its README cites. The national names come from the PKHeX
checkout in external/PKHeX. Output is deterministic: re-running it is a no-op diff.

Read from the ROM (Gen 5 file system, NARC archives, encrypted text banks):
  a/0/0/2   text banks: species 90, abilities 374, items 64, moves 403, form names 450
  a/0/1/6   personal data, 76-byte records (base stats, types, abilities, forms)
  a/0/2/1   move data (PP)
  a/0/2/4   item data (bag pocket)
  a/0/1/9   evolutions, one 42-byte file per personal record
  a/0/1/8   level-up learnsets, one file per personal record
  a/1/2/4   egg moves, one file per species
"""
import hashlib
import json
import re
import struct
import sys
import unicodedata
from pathlib import Path

PINNED_SHA1 = "991eeed0106c972e325f1da3c90b2760769712ff"
GAME_CODE = "IMWE"

REPO = Path(__file__).resolve().parents[2]
OUTPUT = REPO / "src/PKForge.Engine/BoundlessBlack2/Data"
PKHEX_TEXT = REPO / "external/PKHeX/PKHeX.Core/Resources/text"

# Internal species ids: 1-649 are the national ones; 650-709 are Black 2's own extra
# entries (eggs, form records); the hack's species are 710-1085, one per national
# 650-1025 but in the hack's dex order. Their ROM names are cut to 10 characters.
VANILLA_LAST = 649
HACK_FIRST, HACK_LAST = 710, 1085
NATIONAL_LAST = 1025

POCKETS = {0: "Items", 1: "Medicine", 2: "TMs", 3: "Berries", 4: "Key"}

# Items 1-638 are Black 2's, whose ids are the national ones, except the Poké Radar
# slot that the hack turned into the DexNav. Past 638 the items are the hack's own,
# matched to PKHeX by name; these two are named otherwise there.
VANILLA_ITEM_LAST = 638
REPURPOSED_ITEMS = {431}
ITEM_ALIASES = {"Unremarkable Cup": "Unremarkable Teacup", "Darkness Scroll": "Scroll of Darkness"}

# ── Forms ──
#
# A species with forms keeps its form count at personal 0x20 and the personal index of
# its form 1 at 0x1C; form f uses that index + f - 1. The hack names its regional and
# cosmetic forms in text bank 450 from line 1109 on, species by species and form by
# form in personal order. Battle forms (Mega, Primal, Gigantamax, Zen…) and Black 2's
# own forms have no line there. They are listed below, with the PKHeX form each one is:
# a PKHeX form name, "#n" for PKHeX form n itself, "#ng" for form n as a Gigantamax, or
# "Gmax" for form 0 as a Gigantamax. The hack makes Gigantamax a held-item form like a
# Mega (Venusaurite G…), with its own stats. Everything else takes the next bank line.
# Every entry is checked against PKHeX's stats and types by the engine tests.
FORM_NAMES_FIRST, FORM_NAMES_END = 1109, 1271

UNNAMED_FORMS = {
    3: {1: "Mega", 2: "Gmax"},  # Venusaur
    6: {1: "Mega X", 2: "Mega Y", 3: "Gmax"},  # Charizard
    9: {1: "Mega", 2: "Gmax"},  # Blastoise
    12: {1: "Gmax"},  # Butterfree
    15: {1: "Mega"},  # Beedrill
    18: {1: "Mega"},  # Pidgeot
    25: {15: "Gmax"},  # Pikachu
    26: {2: "Mega X", 3: "Mega Y"},  # Raichu
    36: {1: "Mega"},  # Clefable
    52: {3: "Gmax"},  # Meowth
    65: {1: "Mega"},  # Alakazam
    68: {1: "Gmax"},  # Machamp
    71: {1: "Mega"},  # Victreebel
    80: {2: "Mega"},  # Slowbro
    94: {1: "Mega", 2: "Gmax"},  # Gengar
    99: {1: "Gmax"},  # Kingler
    115: {1: "Mega"},  # Kangaskhan
    121: {1: "Mega"},  # Starmie
    127: {1: "Mega"},  # Pinsir
    130: {1: "Mega"},  # Gyarados
    131: {1: "Gmax"},  # Lapras
    133: {1: "Gmax"},  # Eevee
    142: {1: "Mega"},  # Aerodactyl
    143: {1: "Gmax"},  # Snorlax
    149: {1: "Mega"},  # Dragonite
    150: {1: "Mega X", 2: "Mega Y"},  # Mewtwo
    154: {1: "Mega"},  # Meganium
    160: {1: "Mega"},  # Feraligatr
    181: {1: "Mega"},  # Ampharos
    201: {f: f"#{f}" for f in range(1, 28)},  # Unown
    208: {1: "Mega"},  # Steelix
    212: {1: "Mega"},  # Scizor
    214: {1: "Mega"},  # Heracross
    227: {1: "Mega"},  # Skarmory
    229: {1: "Mega"},  # Houndoom
    248: {1: "Mega"},  # Tyranitar
    254: {1: "Mega"},  # Sceptile
    257: {1: "Mega"},  # Blaziken
    260: {1: "Mega"},  # Swampert
    282: {1: "Mega"},  # Gardevoir
    302: {1: "Mega"},  # Sableye
    303: {1: "Mega"},  # Mawile
    306: {1: "Mega"},  # Aggron
    308: {1: "Mega"},  # Medicham
    310: {1: "Mega"},  # Manectric
    319: {1: "Mega"},  # Sharpedo
    323: {1: "Mega"},  # Camerupt
    334: {1: "Mega"},  # Altaria
    351: {1: "Sunny", 2: "Rainy", 3: "Snowy"},  # Castform
    354: {1: "Mega"},  # Banette
    358: {1: "Mega"},  # Chimecho
    359: {1: "Mega", 2: "Mega Z"},  # Absol
    362: {1: "Mega"},  # Glalie
    373: {1: "Mega"},  # Salamence
    376: {1: "Mega"},  # Metagross
    380: {1: "Mega"},  # Latias
    381: {1: "Mega"},  # Latios
    382: {1: "Primal"},  # Kyogre
    383: {1: "Primal"},  # Groudon
    384: {1: "Mega"},  # Rayquaza
    386: {1: "Attack", 2: "Defense", 3: "Speed"},  # Deoxys
    398: {1: "Mega"},  # Staraptor
    412: {1: "#1", 2: "#2"},  # Burmy
    413: {1: "Sandy", 2: "Trash"},  # Wormadam
    421: {1: "#1"},  # Cherrim
    422: {1: "#1"},  # Shellos
    423: {1: "#1"},  # Gastrodon
    428: {1: "Mega"},  # Lopunny
    445: {1: "Mega", 2: "Mega Z"},  # Garchomp
    448: {1: "Mega", 2: "Mega Z"},  # Lucario
    460: {1: "Mega"},  # Abomasnow
    475: {1: "Mega"},  # Gallade
    478: {1: "Mega"},  # Froslass
    479: {1: "Heat", 2: "Wash", 3: "Frost", 4: "Fan", 5: "Mow"},  # Rotom
    485: {1: "Mega"},  # Heatran
    487: {1: "Origin"},  # Giratina
    491: {1: "Mega"},  # Darkrai
    492: {1: "Sky"},  # Shaymin
    493: {f: f"#{f}" for f in range(1, 17)},  # Arceus; 17 (Fairy) is named
    500: {1: "Mega"},  # Emboar
    530: {1: "Mega"},  # Excadrill
    531: {1: "Mega"},  # Audino
    545: {1: "Mega"},  # Scolipede
    550: {1: "#1"},  # Basculin
    555: {1: "Zen", 3: "Galar Zen"},  # Darmanitan
    560: {1: "Mega"},  # Scrafty
    569: {1: "Gmax"},  # Garbodor
    585: {1: "#1", 2: "#2", 3: "#3"},  # Deerling
    586: {1: "#1", 2: "#2", 3: "#3"},  # Sawsbuck
    604: {1: "Mega"},  # Eelektross
    609: {1: "Mega"},  # Chandelure
    623: {1: "Mega"},  # Golurk
    641: {1: "Therian"},  # Tornadus
    642: {1: "Therian"},  # Thundurus
    645: {1: "Therian"},  # Landorus
    646: {1: "White", 2: "Black"},  # Kyurem
    647: {1: "Resolute"},  # Keldeo
    648: {1: "Pirouette"},  # Meloetta
    649: {1: "#1", 2: "#2", 3: "#3", 4: "#4"},  # Genesect
    712: {1: "Mega", 3: "#2"},  # Greninja: 3 is Ash-Greninja
    717: {6: "Mega"},  # Floette
    738: {1: "Mega"},  # Dragalge
    742: {1: "Mega"},  # Golisopod
    744: {1: "Gmax"},  # Drednaw
    757: {1: "Gmax"},  # Corviknight
    786: {1: "Gmax"},  # Coalossal
    795: {1: "Gmax"},  # Sandaconda
    802: {1: "Mega"},  # Pyroar
    811: {1: "Mega"},  # Chesnaught
    814: {1: "Mega"},  # Delphox
    816: {1: "Mega"},  # Malamar
    828: {1: "Gmax"},  # Copperajah
    830: {2: "Gmax"},  # Toxtricity
    842: {1: "Gmax"},  # Hatterene
    846: {1: "Gmax"},  # Centiskorch
    852: {1: "Mega"},  # Glimmora
    856: {1: "Gmax"},  # Grimmsnarl
    864: {1: "Mega"},  # Falinks
    865: {1: "#1", 2: "#2"},  # Cramorant
    868: {2: "#2", 3: "#3"},  # Meowstic
    873: {1: "Busted"},  # Mimikyu
    889: {1: "Gmax"},  # Orbeetle
    890: {1: "Hangry"},  # Morpeko
    903: {1: "Blade"},  # Aegislash
    908: {1: "Mega"},  # Crabominable
    912: {1: "Gmax"},  # Cinderace
    914: {1: "Gmax"},  # Alcremie
    921: {1: "Mega"},  # Scovillain
    922: {1: "Mega"},  # Hawlucha
    932: {1: "Gmax"},  # Duraludon
    938: {1: "Hero"},  # Palafin
    939: {1: "School"},  # Wishiwashi
    941: {3: "#3", 4: "#4", 5: "#5"},  # Tatsugiri
    945: {1: "Noice Face"},  # Eiscue
    946: {1: "Mega"},  # Drampa
    948: {1: "Mega"},  # Barbaracle
    962: {2: "Gmax", 3: "#1g"},  # Urshifu
    967: {1: "Mega"},  # Diancie
    987: {1: "Gmax"},  # Rillaboom
    990: {1: "Gmax"},  # Inteleon
    1003: {1: "Crowned"},  # Zacian
    1004: {1: "Crowned"},  # Zamazenta
    1005: {1: "Mega"},  # Baxcalibur
    1008: {4: "Complete", 5: "Mega"},  # Zygarde
    1013: {1: "#2"},  # Magearna: its Mega (the hack has no Original Color)
    1032: {1: "Mega"},  # Zeraora
    1046: {1: "Gmax"},  # Melmetal
    1054: {3: "Ultra"},  # Necrozma
    1084: {1: "Terastal", 2: "Stellar"},  # Terapagos
}

# The hack's form names, as PKHeX names the same form.
FORM_NAME_TO_PKHEX = {
    "Alolan Form": "Alola", "Galarian Form": "Galar", "Hisuian Form": "Hisui", "Paldean Form": "Paldea",
    "Cosplay Pikachu": "Cosplay", "Combat Breed": "Paldea Combat", "Blaze Breed": "Paldea Blaze",
    "Aqua Breed": "Paldea Aqua", "White-Striped": "White", "Own Tempo": "Dusk", "Female": "F",
    "Hoopa Unbound": "Unbound", "Dusk Mane": "Dusk", "Dawn Wings": "Dawn", "Ice Rider": "Ice",
    "Shadow Rider": "Shadow", "Fairy Type": "Fairy", "Battle Bond": "#1",
}

# Named forms whose name alone doesn't say which PKHeX form they are. Zygarde's forms
# 1-3 are 10% Power Construct, 50% Power Construct and 10% Aura Break (their abilities);
# Vivillon's Icy Snow (its form 4 here) is PKHeX's form 0, which no name resolves to.
FORM_PKHEX_OVERRIDES = {(1008, 1): "10%-C", (1008, 2): "50%-C", (1008, 3): "10%", (885, 4): "#0"}

# Form 0 where it isn't PKHeX's form 0. The hack names Vivillon's forms 1-19 Meadow,
# Modern, Fancy, Icy Snow… Poké Ball: every pattern but Archipelago, so form 0 is
# Archipelago. Inferred from the names, not checked in the game.
FORM_ZERO = {885: "Archipelago"}


def fail(message):
    sys.exit(f"generate.py: {message}")


# ── NDS file system ──

class Rom:
    def __init__(self, data):
        self.data = data
        fnt_offset, fnt_size, fat_offset, fat_size = struct.unpack_from("<IIII", data, 0x40)
        self.fnt = data[fnt_offset:fnt_offset + fnt_size]
        fat = data[fat_offset:fat_offset + fat_size]
        self.fat = [struct.unpack_from("<II", fat, i * 8) for i in range(fat_size // 8)]
        self.paths = {}
        self._walk(0xF000, "")

    def _walk(self, directory, prefix):
        offset, file_id, _ = struct.unpack_from("<IHH", self.fnt, (directory & 0xFFF) * 8)
        while (length := self.fnt[offset]) != 0:
            offset += 1
            name = self.fnt[offset:offset + (length & 0x7F)].decode("ascii")
            offset += length & 0x7F
            if length & 0x80:
                self._walk(struct.unpack_from("<H", self.fnt, offset)[0], f"{prefix}{name}/")
                offset += 2
            else:
                self.paths[prefix + name] = file_id
                file_id += 1

    def narc(self, path):
        start, end = self.fat[self.paths[path]]
        data = self.data[start:end]
        if data[:4] != b"NARC":
            fail(f"{path} is not a NARC")
        offset = struct.unpack_from("<H", data, 0xC)[0]
        entries, image = [], None
        for _ in range(3):
            magic, size = data[offset:offset + 4], struct.unpack_from("<I", data, offset + 4)[0]
            if magic == b"BTAF":
                count = struct.unpack_from("<H", data, offset + 8)[0]
                entries = [struct.unpack_from("<II", data, offset + 12 + i * 8) for i in range(count)]
            elif magic == b"GMIF":
                image = offset + 8
            offset += size
        return [data[image + a:image + b] for a, b in entries]


TEXT_SPECIAL = {0x246D: "♂", 0x246E: "♀", 0x2486: "PK", 0x2487: "MN", 0x2467: "×"}


def text_bank(data):
    """A Gen 5 text bank, decrypted: one string per line."""
    _, lines, _, _ = struct.unpack_from("<HHII", data, 0)
    section = struct.unpack_from("<I", data, 12)[0]
    out = []
    for i in range(lines):
        relative, count, _ = struct.unpack_from("<IHH", data, section + 4 + i * 8)
        encrypted = struct.unpack_from(f"<{count}H", data, section + relative)
        if not encrypted:
            out.append("")
            continue
        key = encrypted[-1] ^ 0xFFFF
        chars = [0] * count
        for j in range(count - 1, -1, -1):
            chars[j] = encrypted[j] ^ key
            key = ((key >> 3) | (key << 13)) & 0xFFFF
        text, j = [], 0
        while j < count and chars[j] != 0xFFFF:
            c = chars[j]
            if c == 0xFFFE:
                text.append("\n")
            elif c == 0xF000:
                j += 2 + chars[j + 2] if j + 2 < count else 0
            else:
                text.append(TEXT_SPECIAL.get(c, chr(c)))
            j += 1
        out.append("".join(text))
    return out


# ── Records ──

def personal(record):
    hp, attack, defense, speed, sp_attack, sp_defense = record[0:6]
    abilities = list(record[0x18:0x1B])
    if record[0x39:0x3B] == b"B2":  # the hack's mark: one high bit per ability slot at 0x35-0x37
        abilities = [abilities[k] | ((record[0x35 + k] & 1) << 8) for k in range(3)]
    types = [record[6]] if record[6] == record[7] else [record[6], record[7]]
    return {
        "base": [hp, attack, defense, sp_attack, sp_defense, speed],
        "types": types,
        "gender": record[0x12],
        "growth": record[0x15],
        "abilities": abilities,
        "form_index": struct.unpack_from("<H", record, 0x1C)[0],
        "form_count": record[0x20],
    }


def key(name):
    """Case-, accent- and punctuation-blind."""
    return "".join(c for c in unicodedata.normalize("NFKD", name.lower()) if c.isalnum())


def is_subsequence(short, long):
    letters = iter(long)
    return all(c in letters for c in short)


def read_list(path):
    return path.read_text(encoding="utf-8-sig").split("\n")


def map_by_name(names, reference, first_reference=1):
    """Each name's id in reference, by exact name; None where there is none."""
    index = {}
    for i, name in enumerate(reference):
        if i >= first_reference and name and name != "???":
            index.setdefault(key(name), i)
    return {i: index.get(key(name)) for i, name in enumerate(names) if name and key(name)}


def map_species(rom_names, national_names):
    """Hack species 710-1085 to national 650-1025. The ROM cuts names to 10 characters
    ("Corvknight"), so a name matches the one national name it is a subsequence of."""
    mapping, used = {}, set()
    for i in range(HACK_FIRST, HACK_LAST + 1):
        name = key(rom_names[i])
        exact = [n for n in range(VANILLA_LAST + 1, NATIONAL_LAST + 1) if key(national_names[n]) == name]
        if len(exact) == 1:
            mapping[i] = exact[0]
            used.add(exact[0])
    for i in range(HACK_FIRST, HACK_LAST + 1):
        if i in mapping:
            continue
        name = key(rom_names[i])
        found = [n for n in range(VANILLA_LAST + 1, NATIONAL_LAST + 1)
                 if n not in used and key(national_names[n])[:1] == name[:1]
                 and is_subsequence(name, key(national_names[n]))]
        if len(found) != 1:
            fail(f"species {i} {rom_names[i]!r} matches {found}")
        mapping[i] = found[0]
        used.add(found[0])
    if sorted(mapping.values()) != list(range(VANILLA_LAST + 1, NATIONAL_LAST + 1)):
        fail("the hack's species don't cover national 650-1025 one to one")
    return mapping


def form_name_to_pkhex(name):
    if name in FORM_NAME_TO_PKHEX:
        return FORM_NAME_TO_PKHEX[name]
    name = name.replace("’", "'")
    for pattern, template in ((r"Pikachu (.+)", r"\1"), (r"Type: (.+)", r"\1"), (r"(.+) Core", r"C-\1"),
                              (r"(.+?) (?:Cap|Forme|Form|Pattern|Flower|Plumage|Style|Mask)", r"\1")):
        if re.fullmatch(pattern, name):
            return re.sub(pattern, template, name)
    return name


def write_json(name, table):
    lines = [f"{json.dumps(str(k))}:{json.dumps(v, ensure_ascii=False, separators=(',', ':'))}" for k, v in table]
    (OUTPUT / name).write_text("{\n" + ",\n".join(lines) + "\n}\n", encoding="utf-8")


def main():
    if len(sys.argv) != 2:
        fail("usage: generate.py <Boundless Black 2 .nds>")
    data = Path(sys.argv[1]).read_bytes()
    if hashlib.sha1(data).hexdigest() != PINNED_SHA1 or data[12:16] != GAME_CODE.encode():
        fail(f"not Boundless Black 2 v1.0.9 (SHA-1 {PINNED_SHA1})")
    rom = Rom(data)

    texts = rom.narc("a/0/0/2")
    species_names, move_names = text_bank(texts[90]), text_bank(texts[403])
    ability_names, item_names = text_bank(texts[374]), text_bank(texts[64])
    form_names = text_bank(texts[450])
    records = rom.narc("a/0/1/6")
    moves_data, items_data = rom.narc("a/0/2/1"), rom.narc("a/0/2/4")

    national_species = read_list(PKHEX_TEXT / "other/en/text_Species_en.txt")
    national_abilities = read_list(PKHEX_TEXT / "other/en/text_Abilities_en.txt")
    national_items = read_list(PKHEX_TEXT / "items/text_Items_en.txt")
    national_moves = read_list(PKHEX_TEXT / "other/en/text_Moves_en.txt")

    to_national = {i: i for i in range(1, VANILLA_LAST + 1)}
    to_national |= map_species(species_names, national_species)

    # Species
    species = []
    for i in sorted(to_national):
        p = personal(records[i])
        entry = {"name": national_species[to_national[i]], "natDex": to_national[i], "base": p["base"],
                 "growth": p["growth"], "types": p["types"], "gender": p["gender"], "abilities": p["abilities"]}
        if species_names[i] != entry["name"]:
            entry["rom"] = species_names[i]  # the name the game writes in a Pokémon's nickname field
        if p["form_count"] > 1:
            entry["forms"] = p["form_count"]
        species.append((i, entry))

    # Forms
    forms, line = [], FORM_NAMES_FIRST
    for i in sorted(to_national):
        p = personal(records[i])
        if i in FORM_ZERO:
            forms.append((f"{i}-0", {"pk": FORM_ZERO[i], "base": p["base"], "types": p["types"],
                                     "abilities": p["abilities"]}))
        unnamed = UNNAMED_FORMS.get(i, {})
        if any(f >= max(p["form_count"], 1) for f in unnamed):
            fail(f"species {i} has {p['form_count']} forms, the table lists {sorted(unnamed)}")
        for f in range(1, p["form_count"]):
            q = personal(records[p["form_index"] + f - 1]) if p["form_index"] else p
            entry = {}
            if f in unnamed:
                entry["pk"] = unnamed[f]
            else:
                if line >= FORM_NAMES_END or not form_names[line]:
                    fail(f"no form name left for species {i} form {f}")
                entry["name"] = form_names[line]
                entry["pk"] = FORM_PKHEX_OVERRIDES.get((i, f), form_name_to_pkhex(form_names[line]))
                line += 1
            entry |= {"base": q["base"], "types": q["types"], "abilities": q["abilities"]}
            forms.append((f"{i}-{f}", entry))
    if line != FORM_NAMES_END or any(form_names[FORM_NAMES_END:]):
        fail(f"form names used up to line {line}, the bank has them up to {FORM_NAMES_END}")

    # Moves: the national ids; the hack leaves the ones it doesn't implement as "-----".
    moves = []
    for i in range(1, len(move_names)):
        name = move_names[i]
        if not name or set(name) == {"-"}:
            continue
        moves.append((i, {"name": name, "pp": moves_data[i][5]}))
    if len(move_names) - 1 >= len(national_moves):
        fail("more moves than PKHeX knows")

    # Abilities: the national id by name; the hack's own have none.
    ability_national = map_by_name(ability_names, national_abilities)
    abilities = []
    for i in range(1, len(ability_names)):
        name = ability_names[i]
        if not name or set(name) == {"-"}:
            continue
        entry = {"name": name}
        if ability_national.get(i):
            entry["national"] = ability_national[i]
        abilities.append((i, entry))

    # Items: the bag pocket is bits 7-10 of the u16 at 8 of the item record.
    item_national = map_by_name([ITEM_ALIASES.get(n, n) for n in item_names], national_items)
    for i in range(1, VANILLA_ITEM_LAST + 1):
        item_national[i] = None if i in REPURPOSED_ITEMS else i
    items = []
    for i in range(1, len(item_names)):
        name = item_names[i]
        if not name or name == "???":
            continue
        pocket = (struct.unpack_from("<H", items_data[i], 8)[0] >> 7) & 0xF
        if pocket not in POCKETS:
            fail(f"item {i} {name!r} has pocket {pocket}")
        entry = {"name": name, "pocket": POCKETS[pocket]}
        if item_national.get(i):
            entry["national"] = item_national[i]
        items.append((i, entry))

    # Evolutions: one file per personal record, 7 entries of u16 method, u16 parameter, u16 target
    # (species | (form + 1) << 11 in the hack's form numbering; 0 there keeps the form it has, so
    # Own Tempo Rockruff names Lycanroc's form 0 as 1). Written as [method, parameter, species, form],
    # form -1 for "keeps its form". Methods 1-27 are Black 2's, 32-45 the hack's own. Keyed like the
    # forms: "species" for form 0, "species-form" for a form record.
    evolution_data = rom.narc("a/0/1/9")
    record_of = {i: (i, 0) for i in to_national}
    for i in sorted(to_national):
        p = personal(records[i])
        if p["form_index"]:
            for f in range(1, p["form_count"]):
                record_of.setdefault(p["form_index"] + f - 1, (i, f))
    evolutions = []
    for index, (i, f) in sorted(record_of.items(), key=lambda item: item[1]):
        ways = []
        for k in range(7):
            method, parameter, target = struct.unpack_from("<HHH", evolution_data[index], k * 6)
            if not method:
                continue
            if target & 0x7FF not in to_national:
                fail(f"record {index} evolves into unknown species {target & 0x7FF}")
            ways.append([method, parameter, target & 0x7FF, (target >> 11) - 1])
        # Eevee has eight evolutions and its record holds seven: the game's code evolves it into
        # Vaporeon with a Water Stone (seen in the game: "ABLE!", then Vaporeon). Added here, and
        # checked, so another version of the table fails instead of being guessed at.
        if (i, f) == (133, 0):
            if len(ways) != 7 or any(target == 134 for _, _, target, _ in ways):
                fail("Eevee's evolutions changed: check the Water Stone in the game")
            ways.append([8, 84, 134, -1])  # 8: an item used on it, as its other stones
        # A form with a record of its own is listed even when it does not evolve (a costume
        # Pikachu): a form without one evolves as its species does.
        if ways or f:
            evolutions.append((f"{i}-{f}" if f else i, ways))

    # Learnsets: [u16 move, u16 level] pairs up to 0xFFFF, one file per personal record, written
    # flat [move, level, move, level, ...]; level 0 is a move learned on evolving into it, as in
    # the newer games. A form record is kept only when its list is not its species'. Every move
    # must be one the hack implements.
    known_moves = {i for i, _ in moves}
    learn_data = rom.narc("a/0/1/8")

    def learnset(index):
        pairs, d = [], learn_data[index]
        for k in range(0, len(d) - 3, 4):
            move, level = struct.unpack_from("<HH", d, k)
            if move == 0xFFFF:
                break
            if move not in known_moves or not 0 <= level <= 100:  # 0: learned on evolving
                fail(f"learnset {index} has move {move} at level {level}")
            pairs += [move, level]
        return pairs

    learnsets = []
    for index, (i, f) in sorted(record_of.items(), key=lambda item: item[1]):
        pairs = learnset(index)
        if not f or pairs != learnset(i):
            learnsets.append((f"{i}-{f}" if f else i, pairs))

    # Egg moves: u16 count, then the moves, one file per species (none for a form).
    egg_data = rom.narc("a/1/2/4")
    egg_moves = []
    for i in sorted(to_national):
        d = egg_data[i]
        count = struct.unpack_from("<H", d)[0] if len(d) >= 2 else 0
        listed = list(struct.unpack_from(f"<{count}H", d, 2))
        if any(move not in known_moves for move in listed):
            fail(f"species {i} has an egg move the hack lacks: {listed}")
        if listed:
            egg_moves.append((i, listed))

    # Breeding: hatch cycles, base friendship and the two egg groups (personal 0x13, 0x14, 0x16, 0x17).
    breeding = [(i, [records[i][0x13], records[i][0x14], records[i][0x16], records[i][0x17]]) for i in sorted(to_national)]

    OUTPUT.mkdir(parents=True, exist_ok=True)
    write_json("species.json", species)
    write_json("forms.json", forms)
    write_json("moves.json", moves)
    write_json("abilities.json", abilities)
    write_json("items.json", items)
    write_json("evolutions.json", evolutions)
    write_json("learnsets.json", learnsets)
    write_json("eggmoves.json", egg_moves)
    write_json("breeding.json", breeding)
    print(f"{len(species)} species, {len(forms)} forms, {len(moves)} moves, "
          f"{len(abilities)} abilities, {len(items)} items, {len(evolutions)} evolving records, "
          f"{len(learnsets)} learnsets, {len(egg_moves)} species with egg moves")


if __name__ == "__main__":
    main()
