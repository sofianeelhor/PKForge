#!/usr/bin/env python3
"""Builds the Elite Redux tables that the engine embeds.

Source: https://github.com/Elite-Redux/er-config, the `proto` submodule of
https://github.com/Elite-Redux/eliteredux-source. The pinned commits and what each field means are in
src/PKForge.Engine/EliteRedux/Data/README.md.

Usage: python3 -I tools/EliteReduxTables/generate.py <er-config checkout> <eliteredux-source commit>
Writes src/PKForge.Engine/EliteRedux/Data/eliteredux.json.
"""
import json
import re
import subprocess
import sys
from pathlib import Path

OUTPUT = Path(__file__).resolve().parents[2] / "src/PKForge.Engine/EliteRedux/Data/eliteredux.json"

SAVE_VERSION = 1049  # CURRENT_GAME_VERSION at the pinned commit
LAST_NATIONAL_DEX = 1025

# In the order of the app's type ids, 0 to 17.
TYPES = [
    "NORMAL", "FIGHTING", "FLYING", "POISON", "GROUND", "ROCK", "BUG", "GHOST", "STEEL",
    "FIRE", "WATER", "GRASS", "ELECTRIC", "PSYCHIC", "ICE", "DRAGON", "DARK", "FAIRY",
]
REGIONS = {"ALOLAN": "Alola", "GALARIAN": "Galar", "HISUIAN": "Hisui", "PALDEAN": "Paldea"}

GENDER_GENDERLESS = 255
GENDER_ALWAYS_FEMALE = 254

ESCAPES = {"n": b"\n", "t": b"\t", '"': b'"', "'": b"'", "\\": b"\\"}


def read_enum(path):
    """The `NAME = number;` entries of a .proto enum."""
    entries = re.findall(r"^\s*(\w+)\s*=\s*(\d+);", path.read_text(encoding="utf-8"), re.M)
    return {name: int(number) for name, number in entries}


def unescape(text):
    """Decodes a textproto string. Its octal escapes are the bytes of UTF-8 characters."""
    out = bytearray()
    i = 0
    while i < len(text):
        if text[i] != "\\" or i + 1 == len(text):
            out += text[i].encode("utf-8")
            i += 1
        elif text[i + 1] in "01234567":
            out.append(int(text[i + 1:i + 4], 8))
            i += 4
        else:
            out += ESCAPES.get(text[i + 1], text[i + 1].encode("utf-8"))
            i += 2
    return out.decode("utf-8")


def read_blocks(text, key):
    """The fields of each top-level `key { ... }` block, without those of the blocks nested in it."""
    blocks = []
    lines = None
    depth = 0
    for line in map(str.strip, text.split("\n")):
        if depth == 0:
            if line == key + " {":
                lines = []
                depth = 1
            continue
        if depth == 1:
            lines.append(line)
        unquoted = re.sub(r'"(\\.|[^"\\])*"', "", line)
        depth += unquoted.count("{") - unquoted.count("}")
        if depth == 0:
            blocks.append(read_fields(lines))
    return blocks


def read_fields(lines):
    """The `name: value` lines, as a list of values per name since a field can repeat."""
    fields = {}
    for line in lines:
        match = re.match(r"(\w+): (.*)$", line)
        if match:
            name, value = match.groups()
            if value.startswith('"'):
                value = unescape(value[1:-1])
            fields.setdefault(name, []).append(value)
    return fields


def first(fields, name, default=""):
    return fields.get(name, [default])[0]


def read_dex_entries(text):
    """Dex name and national number per species id, from the `dex` block nested in each species."""
    entries = {}
    for block in text.split("\nspecies {")[1:]:
        species_id = re.search(r"^  id: (SPECIES_\w+)", block, re.M)
        dex = re.search(r"^  dex \{\n(.*?)\n  \}", block, re.M | re.S)
        if species_id and dex:
            name = re.search(r'^    name: "(.*)"', dex[1], re.M)
            number = re.search(r"^    national_dex_num: (\d+)", dex[1], re.M)
            entries[species_id[1]] = (unescape(name[1]) if name else "", int(number[1]) if number else 0)
    return entries


def base_species(species, species_id):
    """Follows `form_of` up to the base species."""
    seen = set()
    while species_id in species and species_id not in seen:
        seen.add(species_id)
        species_id = first(species[species_id], "form_of", species_id)
    return species_id


def form_label(species_id, base):
    """SPECIES_GOLEM_ALOLAN, a form of SPECIES_GOLEM, is labelled "Alola"."""
    if species_id == base:
        return ""
    if species_id.startswith(base + "_"):
        suffix = species_id.removeprefix(base + "_")
    else:
        suffix = species_id.removeprefix("SPECIES_")
    return "-".join(REGIONS.get(word, word.capitalize()) for word in suffix.split("_") if word)


def type_ids(fields):
    names = [first(fields, "type", "TYPE_NONE"), first(fields, "type2", "TYPE_NONE")]
    if names[0] == "TYPE_NONE":
        return []
    if names[1] == "TYPE_NONE":
        names[1] = names[0]
    names = [name.removeprefix("TYPE_") for name in names]
    return [TYPES.index(name) if name in TYPES else -1 for name in names]


def gender_ratio(fields):
    """The game's PERCENT_FEMALE."""
    if first(fields, "genderless") == "true":
        return GENDER_GENDERLESS
    percent = float(first(fields, "percent_female", "0"))
    if percent >= 100:
        return GENDER_ALWAYS_FEMALE
    return min(GENDER_ALWAYS_FEMALE, int(max(percent, 0) * 255 / 100))


def build_species(text, species_ids, ability_ids):
    species = {first(fields, "id"): fields for fields in read_blocks(text, "species") if "id" in fields}
    dex_entries = read_dex_entries(text)
    rows = []
    for species_id, fields in species.items():
        if species_ids.get(species_id, 0) == 0 or species_id == "SPECIES_EGG":
            continue
        base = base_species(species, species_id)
        name, dex = dex_entries.get(base, ("", 0))
        stats = [int(first(fields, stat, "0")) for stat in ("hp", "atk", "def", "spatk", "spdef", "spe")]
        types = type_ids(fields)
        abilities = [ability_ids[ability] for ability in fields.get("ability", [])]
        innates = [ability_ids[innate] for innate in fields.get("innate", [])]
        # The game leaves the whole gBaseStats entry of an empty species at zero.
        empty = not (any(stats) or types or abilities or innates)
        row = {
            "id": species_ids[species_id],
            "c": species_id.removeprefix("SPECIES_"),
            "name": name,
            "form": form_label(species_id, base),
            "nat": dex if dex <= LAST_NATIONAL_DEX else 0,
            "dex": dex,
            "stats": stats,
            "types": types,
            "abilities": abilities + [abilities[-1]] * (3 - len(abilities)) if abilities else [0, 0, 0],
            "innates": innates,
            "gender": 0 if empty else gender_ratio(fields),
        }
        if first(fields, "randomizer_banned") == "SPECIES_HIDDEN":
            row["hidden"] = True
        rows.append(row)
    return by_id(rows)


def build_moves(text, move_ids):
    return by_id(
        {"id": move_ids[first(fields, "id")], "name": first(fields, "name"), "pp": int(first(fields, "pp", "0"))}
        for fields in read_blocks(text, "moves")
        if first(fields, "id") in move_ids)


def build_items(texts, item_ids):
    return by_id(
        {
            "id": item_ids[first(fields, "id")],
            "name": first(fields, "name"),
            "pocket": first(fields, "grouping", "POCKET_NONE").removeprefix("POCKET_"),
            # The game's bag lists an item only when it has both.
            "bag": "image" in fields and "palette" in fields,
        }
        for text in texts
        for fields in read_blocks(text, "item")
        if first(fields, "id") in item_ids)


def build_abilities(text, ability_ids):
    return by_id(
        {"id": ability_ids[first(fields, "id")], "name": first(fields, "name")}
        for fields in read_blocks(text, "ability")
        if first(fields, "id") in ability_ids)


def by_id(rows):
    return sorted(rows, key=lambda row: row["id"])


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    config = Path(sys.argv[1])
    source_revision = sys.argv[2]
    config_revision = subprocess.check_output(["git", "-C", config, "rev-parse", "HEAD"], text=True).strip()

    def read(name):
        return (config / name).read_text(encoding="utf-8")

    species_ids = read_enum(config / "SpeciesEnum.proto")
    move_ids = read_enum(config / "MoveEnum.proto")
    item_ids = read_enum(config / "ItemEnum.proto")
    ability_ids = read_enum(config / "AbilityEnum.proto")
    item_files = sorted((config / "items").glob("*.textproto"))

    pack = {
        "source": {
            "repository": "https://github.com/Elite-Redux/eliteredux-source",
            "revision": source_revision,
            "config": "https://github.com/Elite-Redux/er-config",
            "configRevision": config_revision,
            "saveVersion": SAVE_VERSION,
        },
        "maxSpecies": max(species_ids.values()),
        "maxMove": max(move_ids.values()),
        "maxItem": max(item_ids.values()),
        "maxAbility": max(ability_ids.values()),
        "species": build_species(read("SpeciesList.textproto"), species_ids, ability_ids),
        "moves": build_moves(read("MoveList.textproto"), move_ids),
        "items": build_items([path.read_text(encoding="utf-8") for path in item_files], item_ids),
        "abilities": build_abilities(read("AbilityList.textproto"), ability_ids),
    }
    OUTPUT.write_text(json.dumps(pack, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"wrote {OUTPUT}: " + ", ".join(f"{len(pack[key])} {key}" for key in ("species", "moves", "items", "abilities")))


if __name__ == "__main__":
    main()
