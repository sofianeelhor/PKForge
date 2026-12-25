using System.Buffers.Binary;
using PKForge.Engine.Expansion;
using PKHeX.Core;

namespace PKForge.Engine.Quetzal;

/// <summary>
/// One of Pokémon Quetzal's three PC record layouts. The game changed the record size
/// between builds without marking the save, so the layout is identified from the data:
/// a wrong stride cannot pass every non-empty record's field-range check. Later builds
/// also re-encoded the nature (<see cref="PackedNature"/>, see <see cref="QuetzalFormat"/>).
/// </summary>
/// <param name="Proven">False for an empty PC, which fits every layout: nothing may be written into it.</param>
internal readonly record struct QuetzalBoxFormat(int RecordSize, int BoxCount, int NicknameOffset, int PpOffset,
    bool PackedNature = false, bool Proven = true)
{
    /// <summary>The layout whose records have <paramref name="size"/> bytes.</summary>
    public static QuetzalBoxFormat Of(int size, bool packedNature) => All.First(f => f.RecordSize == size) with { PackedNature = packedNature };

    public static readonly IReadOnlyList<QuetzalBoxFormat> All = [new(21, 67, -1, -1), new(31, 45, 21, -1), new(38, 37, 28, 24)];

    public const int SlotsPerBox = 30;
}

/// <summary>
/// Raw Quetzal save geometry. A 128 KB flash holds two slots of 16 sectors; the sector id
/// in the footer says where a sector belongs, and the newest slot is the one with the larger
/// save counter. Only the first 0xF80 bytes of each sector carry block data (the tail up to
/// 0xFF4 is empty in every save seen), so the PC is 11 such chunks concatenated. Everything
/// here is pure layout; <see cref="QuetzalEngineSession"/> owns mutation.
/// </summary>
internal static class QuetzalFormat
{
    internal const int FileSize = 0x20000;
    internal const int SectorSize = 0x1000;
    internal const int SectorDataSize = 0xFF4;
    internal const int ChunkSize = 0xF80;
    internal const int SlotsPerSave = 16;

    internal const int FooterIdOffset = 0xFF4;
    internal const int FooterChecksumOffset = 0xFF6;
    internal const uint Signature = 0x08012025;
    internal const int PartyCountOffset = 0x6A4;
    internal const int PartyOffset = 0x6A8;
    internal const int PartyRecordSize = 0x68;
    internal const int PartySize = 6;

    // PC: sections 5-15, first 0xF80 bytes of each, concatenated.
    internal const int PcFirstSection = 5;
    internal const int PcSectionCount = SlotsPerSave - PcFirstSection;
    internal const int PcLength = PcSectionCount * ChunkSize; // 0xAA80
    internal const int RecordsOffset = 0x461;
    internal const int BoxNameOffset = 0x001;
    internal const int BoxNameLength = 9;

    internal const int MaxSpeciesId = 1528;
    internal const int MaxMoveId = 848;
    internal const int MaxExperience = 1_059_860; // level 100
    private const int MaxExpField = MaxExperience / 10;

    /// <summary>Species ids up to this one are the national ones. Past it Quetzal has an order of its own.</summary>
    internal const int LastNationalSpecies = 898;

    private readonly record struct HackSpecies(int National, int Form, string Label);

    /// <summary>The ids past <see cref="LastNationalSpecies"/> that are proven (Data/species.txt, see its README):
    /// id, national species, PKHeX form and the form's name. A form PKHeX has no number for outside
    /// generation 6 (the cosplay Pikachu) is form 0 with its name.</summary>
    private static readonly Lazy<Dictionary<int, HackSpecies>> ProvenSpecies = new(() =>
    {
        using var stream = typeof(QuetzalFormat).Assembly.GetManifestResourceStream("quetzal.species.txt")
            ?? throw new InvalidOperationException("Missing embedded resource quetzal.species.txt.");
        using var reader = new StreamReader(stream);
        var table = new Dictionary<int, HackSpecies>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Split(' ', 4) is not [var id, var national, var form, .. var label]) continue;
            table[int.Parse(id)] = new(int.Parse(national), int.Parse(form), label is [var name] ? name.Replace('-', ' ') : "");
        }
        return table;
    });

    /// <summary>The national species and PKHeX form of a stored species id, 0 for one nothing proves.</summary>
    internal static (int National, int Form) LookOf(int species) =>
        species is >= 1 and <= LastNationalSpecies ? (species, 0)
        : ProvenSpecies.Value.TryGetValue(species, out var hack) ? (hack.National, hack.Form) : (0, 0);

    /// <summary>The name of the form a stored species id stands for ("Galar"), empty for a national id.</summary>
    internal static string FormLabel(int species) => ProvenSpecies.Value.GetValueOrDefault(species).Label ?? "";

    /// <summary>A save is Quetzal when it has a complete 16-id slot with valid checksums
    /// and a plausible party in the newest slot. An mGBA RTC-footer dump (0x20010) is
    /// trimmed first, exactly as the session does.</summary>
    internal static bool LooksLike(ReadOnlySpan<byte> data)
    {
        var payload = data.Length == FileSize ? data : SramPadding.Trim(data);
        if (payload.Length != FileSize) return false;
        if (!TryGetNewestSlot(payload, out var sections)) return false;
        var count = PartyCount(payload, sections);
        if (count is < 1 or > PartySize) return false;
        for (var slot = 0; slot < count; slot++)
        {
            var offset = PartyRecordOffset(sections, slot);
            var record = payload.Slice(offset, PartyRecordSize);
            var species = BinaryPrimitives.ReadUInt16LittleEndian(record[0x28..]);
            if (species is < 1 or > MaxSpeciesId) continue;
            var experience = BinaryPrimitives.ReadUInt32LittleEndian(record[0x2C..]);
            var level = record[0x58];
            // The game lets EXP run past level 100, up to what a PC record can hold.
            if (experience > BoxExperienceLimit || level is < 1 or > 100) continue;
            if (LevelForExperience(experience) == level) return true;
        }
        return false;
    }

    /// <summary>The 16 file offsets of the newest complete slot's sectors, indexed by
    /// logical section id. Ties and unreadable newest slots fall back like bills-pc:
    /// the second slot wins a tie, and only slots whose checksums all hold compete.</summary>
    internal static bool TryGetNewestSlot(ReadOnlySpan<byte> data, out int[] sections)
    {
        sections = [];
        if (data.Length != FileSize) return false;
        int[]? first = null, second = null;
        if (TryReadSlot(data, 0, out var a, out var firstCount)) first = a;
        if (TryReadSlot(data, SlotsPerSave, out var b, out var secondCount)) second = b;
        if (first is null && second is null) return false;
        sections = first is null ? second! : second is null ? first : secondCount >= firstCount ? second : first;
        return true;
    }

    private static bool TryReadSlot(ReadOnlySpan<byte> data, int firstSector, out int[] sections, out uint counterSum)
    {
        sections = new int[SlotsPerSave];
        Array.Fill(sections, -1);
        counterSum = 0;
        for (var index = firstSector; index < firstSector + SlotsPerSave; index++)
        {
            var offset = index * SectorSize;
            var footer = data.Slice(offset + FooterIdOffset, 12);
            if (BinaryPrimitives.ReadUInt32LittleEndian(footer[4..]) != Signature) return false;
            var id = BinaryPrimitives.ReadUInt16LittleEndian(footer);
            if (id >= SlotsPerSave || sections[id] != -1) return false;
            if (Checksum(data, offset) != BinaryPrimitives.ReadUInt16LittleEndian(footer[2..])) return false;
            sections[id] = offset;
            counterSum = unchecked(counterSum + BinaryPrimitives.ReadUInt32LittleEndian(footer[8..]));
        }
        return Array.IndexOf(sections, -1) < 0;
    }

    /// <summary>Gen 3 section checksum over the full 0xFF4 data window: the folded sum of
    /// its little-endian 32-bit words.</summary>
    internal static ushort Checksum(ReadOnlySpan<byte> data, int sectorOffset)
    {
        uint sum = 0;
        for (var offset = 0; offset < SectorDataSize; offset += 4)
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32LittleEndian(data[(sectorOffset + offset)..]));
        return (ushort)((sum & 0xFFFF) + (sum >> 16));
    }

    internal static void WriteChecksum(Span<byte> data, int sectorOffset) =>
        BinaryPrimitives.WriteUInt16LittleEndian(data[(sectorOffset + FooterChecksumOffset)..], Checksum(data, sectorOffset));

    internal static int PartyCount(ReadOnlySpan<byte> data, int[] sections) =>
        (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data[(sections[1] + PartyCountOffset)..]), (uint)PartySize);

    internal static int PartyRecordOffset(int[] sections, int slot) =>
        sections[1] + PartyOffset + slot * PartyRecordSize;

    /// <summary>File offset of one byte of the logical PC block. A record can straddle two
    /// section chunks, which are not physically adjacent in the file.</summary>
    private static int PcFileOffset(int[] sections, int offset) =>
        sections[PcFirstSection + offset / ChunkSize] + offset % ChunkSize;

    internal static void ReadPc(ReadOnlySpan<byte> data, int[] sections, int offset, Span<byte> destination)
    {
        for (var i = 0; i < destination.Length; i++)
            destination[i] = data[PcFileOffset(sections, offset + i)];
    }

    internal static void WritePc(Span<byte> data, int[] sections, int offset, ReadOnlySpan<byte> source)
    {
        for (var i = 0; i < source.Length; i++)
            data[PcFileOffset(sections, offset + i)] = source[i];
    }

    internal static int RecordOffset(QuetzalBoxFormat format, int box, int slot) =>
        RecordsOffset + (box * QuetzalBoxFormat.SlotsPerBox + slot) * format.RecordSize;

    // ── Nature encodings ──
    //
    // Older builds keep the nature in bits 161-165 and leave bits 155-159 clear. Later ones
    // (Quetzal 9.1 and the archive save's newest slot, which the game rewrote on load: every
    // record's old nature n came back as 5n) store nature x 5 in a 7-bit value split around
    // the female bit: its low 3 bits in 157-159, its high 4 in 161-164. Bit 165 is then a
    // separate flag that is preserved untouched. 9.1 adds 1 to 4 to that value on a few
    // Pokémon (two Aegislash, a Kingambit, a Raging Bolt and a Partner Pikachu in one save,
    // all with a competitive nature at value / 5): what it means is unknown, so it is kept as it is.
    internal const int PlainNatureBit = 161;
    internal const int PackedNatureLowBit = 157;
    internal const int PackedNatureHighBit = 161;

    /// <summary>A byte just past the 21-byte layout's last record: 0x40 in every packed-nature
    /// sample and clear in every plain one. Consulted only when the records themselves fit
    /// both nature encodings (an empty PC, or natures that read the same either way).</summary>
    private const int PackedNatureMarkerOffset = 0xA943;
    private const byte PackedNatureMarkerBit = 0x40;

    internal static int PackedNatureValue(ReadOnlySpan<byte> record) =>
        ReadField(record, PackedNatureLowBit, 3) | ReadField(record, PackedNatureHighBit, 4) << 3;

    internal static void WritePackedNature(Span<byte> record, int nature)
    {
        var value = nature * 5 + PackedNatureValue(record) % 5;
        WriteField(record, PackedNatureLowBit, 3, value & 7);
        WriteField(record, PackedNatureHighBit, 4, value >> 3);
    }

    private static bool PlainNatureFits(ReadOnlySpan<byte> record) =>
        ReadField(record, PackedNatureLowBit, 3) == 0 && ReadField(record, PlainNatureBit, 5) <= 24;

    private static bool PackedNatureFits(ReadOnlySpan<byte> record, bool exact) =>
        PackedNatureValue(record) is var value && (!exact || value % 5 == 0) && value / 5 <= 24;

    /// <summary>Identifies the PC record layout. Each candidate stride must validate every
    /// non-empty record under one nature encoding. When several do, they are told apart only
    /// if they disagree about where the occupied records sit; when they agree (an empty PC,
    /// or Pokémon only at the very start of box 1, where every stride reads the same bytes)
    /// the 21-byte layout is used: it decodes those records identically and writes only the
    /// bits every layout shares, so no edit can reach bytes a longer layout would own. A lone
    /// Pokémon does prove that layout: the longer ones always store a nickname.
    /// The 9.1 additions to a packed nature, and EXP past level 100 (three Pokémon of a finished
    /// 9.1 save), are allowed only when no layout fits without them, so every save read before
    /// reads the same.</summary>
    internal static QuetzalBoxFormat? DetectBoxFormat(ReadOnlySpan<byte> data, int[] sections)
    {
        var markerByte = new byte[1];
        ReadPc(data, sections, PackedNatureMarkerOffset, markerByte);
        var marker = (markerByte[0] & PackedNatureMarkerBit) != 0;
        return DetectBoxFormat(data, sections, marker, exactNature: true, MaxExpField)
            ?? DetectBoxFormat(data, sections, marker, exactNature: false, MaxExpField)
            ?? DetectBoxFormat(data, sections, marker, exactNature: true, int.MaxValue)
            ?? DetectBoxFormat(data, sections, marker, exactNature: false, int.MaxValue);
    }

    private static QuetzalBoxFormat? DetectBoxFormat(ReadOnlySpan<byte> data, int[] sections, bool marker, bool exactNature, int maxExpField)
    {
        var survivors = new List<(QuetzalBoxFormat Format, List<int> Occupied)>();
        Span<byte> record = stackalloc byte[38];
        foreach (var candidate in QuetzalBoxFormat.All)
        {
            if (RecordsOffset + candidate.BoxCount * QuetzalBoxFormat.SlotsPerBox * candidate.RecordSize > PcLength)
                continue;
            var occupied = new List<int>();
            bool valid = true, plain = true, packed = true;
            for (var slot = 0; slot < candidate.BoxCount * QuetzalBoxFormat.SlotsPerBox; slot++)
            {
                var buffer = record[..candidate.RecordSize];
                var offset = slot * candidate.RecordSize;
                ReadPc(data, sections, RecordsOffset + offset, buffer);
                if (buffer.IndexOfAnyExcept((byte)0) < 0) continue;
                if (!IsValidRecord(buffer) || ReadField(buffer, ExpBit, ExpBits) > maxExpField) { valid = false; break; }
                plain &= PlainNatureFits(buffer);
                packed &= PackedNatureFits(buffer, exactNature);
                if (!plain && !packed) { valid = false; break; }
                occupied.Add(offset);
            }
            if (!valid) continue;
            survivors.Add((candidate with { PackedNature = packed && (!plain || marker), Proven = occupied.Count > 0 }, occupied));
        }

        if (survivors.Count == 0) return null;
        if (survivors.Count == 1) return survivors[0].Format;
        var first = survivors[0].Occupied;
        if (survivors.Any(s => !s.Occupied.SequenceEqual(first))) return null; // never guess
        return survivors.MinBy(s => s.Format.RecordSize).Format;
    }

    private const int ExpBit = 21;
    private const int ExpBits = 17;
    /// <summary>The most EXP a PC record can hold: past level 100, but never lost.</summary>
    private const int BoxExperienceLimit = ((1 << ExpBits) - 1) * 10;

    /// <summary>The fields every layout shares. The nature is checked separately, since
    /// its encoding depends on the build, and so is EXP past level 100, which a real
    /// Pokémon can have but a wrong layout has far more often.</summary>
    internal static bool IsValidRecord(ReadOnlySpan<byte> record)
    {
        var species = ReadField(record, 0, 11);
        if (species is < 1 or > MaxSpeciesId) return false;
        if (ReadField(record, 166, 2) > 2) return false;
        for (var move = 0; move < 4; move++)
            if (ReadField(record, 48 + move * 10, 10) > MaxMoveId) return false;
        return true;
    }

    /// <summary>One LSB-first bit field, as the hack's PC records pack them.</summary>
    internal static int ReadField(ReadOnlySpan<byte> record, int startBit, int width)
    {
        var value = 0;
        for (var bit = 0; bit < width; bit++)
        {
            var position = startBit + bit;
            value |= ((record[position >> 3] >> (position & 7)) & 1) << bit;
        }
        return value;
    }

    internal static void WriteField(Span<byte> record, int startBit, int width, int value)
    {
        for (var bit = 0; bit < width; bit++)
        {
            var position = startBit + bit;
            var mask = (byte)(1 << (position & 7));
            var index = position >> 3;
            if (((value >> bit) & 1) != 0) record[index] |= mask;
            else record[index] &= (byte)~mask;
        }
    }

    // ── Experience (Quetzal uses Medium Slow for every species) ──

    internal static int ExperienceForLevel(int level)
    {
        if (level <= 1) return 0;
        long n = Math.Clamp(level, 1, 100);
        var value = 6 * n * n * n / 5 - 15 * n * n + 100 * n - 140;
        return value <= 0 ? 0 : (int)value;
    }

    internal static int LevelForExperience(uint experience)
    {
        var level = 1;
        for (var candidate = 2; candidate <= 100; candidate++)
        {
            if (ExperienceForLevel(candidate) > experience) break;
            level = candidate;
        }
        return level;
    }

    /// <summary>The box stores EXP/10 in 17 bits, so a level's threshold rounds up to the
    /// next multiple of ten: down would decode one level lower.</summary>
    internal static uint BoxExperienceForLevel(int level) =>
        (uint)Math.Min(MaxExperience, (ExperienceForLevel(level) + 9) / 10 * 10);

    // ── Names ──
    //
    // Moves and items follow pokeemerald-expansion's numbering, up to the ids every release
    // shares; the items past them are Quetzal's own.

    private static ExpansionData Tables => ExpansionData.SharedSince18;

    internal static string SpeciesName(int species) => species <= 0 ? string.Empty
        : LookOf(species) is { National: > 0 } look ? GameInfo.GetStrings("en").specieslist[look.National] : $"Species {species}";

    /// <summary>The PKHeX id of a stored move, 0 when PKHeX has none.</summary>
    internal static int MoveToNational(int move) => Tables.IsKnownMove(move) ? Tables.MoveToNational(move) : 0;

    /// <summary>The stored id of a PKHeX move, 0 when the game has none.</summary>
    internal static int MoveFromNational(int national) =>
        Tables.MoveFromNational(national) is > 0 and var move && Tables.IsKnownMove(move) ? move : 0;

    internal static string? MoveName(int move) => Tables.IsKnownMove(move) ? Tables.MoveName(move) : null;

    internal static int ItemToNational(int item) => Tables.ItemToNational(item);

    internal static string? KnownItemName(int item) => Tables.IsKnownItem(item) ? Tables.ItemName(item) : null;

    internal static string ItemName(int item) => Tables.ItemName(item);

    internal static IReadOnlyList<string> ItemNames() => HackNames.WithNoItem(Tables.ItemNames());

    // ── Personal data (Gen 3 table for its own species, the newest official one above it) ──
    //
    // Everything below takes a national species and its form (LookOf).

    /// <summary>
    /// The ability a stored ability slot (0-2) gives a species, as a PKHeX id: the species'
    /// first or second ability (the second falls back to the first when the species has one,
    /// as Gen 3 does), or 0 for a slot the personal data does not name (a Gen 3 species' third)
    /// and for the Megas of Legends: Z-A, whose abilities only Quetzal knows.
    /// </summary>
    internal static int AbilityAt(int species, int form, int slot)
    {
        if (HackMon.OnlyInLegendsZA(species, form)) return 0;
        if (PersonalOf(species, form) is not { AbilityCount: > 0 } personal || slot is < 0 or > 2) return 0;
        var ability = slot < personal.AbilityCount ? personal.GetAbilityAtIndex(slot) : 0;
        return ability == 0 && slot == 1 ? personal.GetAbilityAtIndex(0) : ability;
    }

    /// <summary>The slot that gives <paramref name="ability"/>, or null when none of the three does.</summary>
    internal static int? AbilitySlotOf(int species, int form, int ability)
    {
        if (ability <= 0) return null;
        for (var slot = 0; slot < 3; slot++)
            if (AbilityAt(species, form, slot) == ability) return slot;
        return null;
    }

    internal static PersonalInfo? PersonalOf(int species, int form) =>
        species is < 1 or >= (int)Species.MAX_COUNT ? null
        : species <= (int)Species.Deoxys && form == 0 ? PersonalTable.E[species]
        : HackMon.OfficialPersonal(species, form);

    /// <summary>Base stats in app order: HP, Atk, Def, SpA, SpD, Spe.</summary>
    internal static int[] BaseStats(int species, int form)
    {
        var info = PersonalOf(species, form);
        return info is null
            ? [50, 50, 50, 50, 50, 50]
            : [info.HP, info.ATK, info.DEF, info.SPA, info.SPD, info.SPE];
    }

    internal static int[] TypesOf(int species, int form)
    {
        var info = PersonalOf(species, form);
        if (info is null) return [0];
        return info.Type1 == info.Type2 ? [info.Type1] : [info.Type1, info.Type2];
    }

    /// <summary>The gender a species can only have, else null.</summary>
    internal static int? FixedGender(int species, int form) => GenderThreshold(species, form) switch
    {
        PersonalInfo.RatioMagicGenderless => 2,
        PersonalInfo.RatioMagicFemale => 1,
        PersonalInfo.RatioMagicMale => 0,
        _ => null,
    };

    internal static int GenderOf(uint pid, int species, int form) =>
        FixedGender(species, form) ?? ((pid & 0xFF) < GenderThreshold(species, form) ? 1 : 0);

    internal static int GenderThreshold(int species, int form) =>
        PersonalOf(species, form)?.Gender ?? PersonalInfo.RatioMagicGenderless;

    /// <summary>Gen 3 stat formula with the Quetzal record's IV/EV/nature values; app order.</summary>
    internal static int[]? ComputeStats(int species, int form, int level, IReadOnlyList<int> ivs, IReadOnlyList<int> evs, int nature)
    {
        if (PersonalOf(species, form) is null) return null;
        var baseStats = BaseStats(species, form);
        var result = new int[6];
        for (var stat = 0; stat < 6; stat++)
        {
            var core = (2 * baseStats[stat] + ivs[stat] + evs[stat] / 4) * Math.Clamp(level, 1, 100) / 100;
            if (stat == 0)
            {
                result[stat] = core + Math.Clamp(level, 1, 100) + 10;
                continue;
            }
            var (plus, minus) = NatureModifiers(nature);
            var modifier = plus == stat ? 1.1 : minus == stat ? 0.9 : 1.0;
            result[stat] = (int)((core + 5) * modifier);
        }
        return result;
    }

    /// <summary>A national move's PP with three PP Ups, as the party of every real save has them.</summary>
    internal static int FullPp(int move)
    {
        var table = MoveInfo.GetPPTable(EntityContext.Gen9);
        return (uint)move < (uint)table.Length ? table[move] * 8 / 5 : 0;
    }

    /// <summary>App stat index a nature raises and lowers (HP excluded).</summary>
    internal static (int Plus, int Minus) NatureModifiers(int nature) => nature switch
    {
        1 => (1, 2), 2 => (1, 5), 3 => (1, 3), 4 => (1, 4),
        5 => (2, 1), 7 => (2, 5), 8 => (2, 3), 9 => (2, 4),
        10 => (5, 1), 11 => (5, 2), 13 => (5, 3), 14 => (5, 4),
        15 => (3, 1), 16 => (3, 2), 17 => (3, 5), 19 => (3, 4),
        20 => (4, 1), 21 => (4, 2), 22 => (4, 5), 23 => (4, 3),
        _ => (0, 0),
    };

    /// <summary>App order (HP, Atk, Def, SpA, SpD, Spe) to the record's storage order
    /// (HP, Atk, Def, Spe, SpA, SpD).</summary>
    internal static readonly int[] AppToStorage = [0, 1, 2, 4, 5, 3];
}
