using System.Buffers.Binary;
using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine.Quetzal;

/// <summary>
/// Pokémon Quetzal as a PKForge session. The hack keeps Emerald's sector envelope but
/// widens it to 16 sections per slot; the party and PC are plaintext records of its own
/// shape. The PC record size changed between builds without a marker, so it is identified
/// from the data instead of assumed. Only species/exposed bit fields are interpreted:
/// every other bit (and the gaps between records) is preserved.
///
/// Species, moves and items are translated to PKHeX's ids at this edge (see <see cref="QuetzalFormat"/>).
/// An id nothing proves reads as <c>Species N</c> or <c>Item N</c> and can be kept, never chosen.
/// </summary>
internal sealed class QuetzalEngineSession : ISaveEngineSession
{
    private readonly byte[] _data;
    private readonly byte[] _originalBytes;
    private readonly int[] _sections;
    private readonly string? _displayName;
    private readonly QuetzalBoxFormat? _boxFormat;
    private readonly int _boxCount;
    private bool _dirty;
    private bool _disposed;

    internal const string SnapshotTag = "Pokémon Quetzal";

    /// <summary>True for the Bank's view of a party record: its one Pokémon is in the party and shown as box 1 slot 1.</summary>
    private readonly bool _showsPartyRecord;

    // ── Party record offsets (plaintext, 104 bytes) ──
    internal const int PartyPid = 0x00;
    internal const int PartyOtId = 0x04;
    internal const int PartyNickname = 0x08;
    internal const int PartyNicknameLength = 10;
    internal const int PartyFlags = 0x13;
    internal const int PartyOtName = 0x14;
    internal const int PartyOtNameLength = 7;
    internal const int PartyCurrentHp = 0x23;
    internal const int PartySpecies = 0x28;
    internal const int PartyItem = 0x2A;
    internal const int PartyExperience = 0x2C;
    internal const int PartyFriendship = 0x31;
    internal const int PartyBall = 0x32;
    internal const int PartyMoves = 0x34;
    private const int PartyPp = 0x3C;
    internal const int PartyEvs = 0x40;
    internal const int PartyIvs = 0x50;
    private const int PartyAbilityWord = 0x54;
    internal const int PartyLevel = 0x58;
    internal const int PartyStats = 0x5A;

    private const int PartyPpUps = 0x30;

    internal const int ShinyFlag = 0x08;

    // ── Trainer offsets in section 0 ──
    private const int TrainerName = 0x00;
    internal const int TrainerNameLength = 7;
    private const int TrainerGender = 0x08;
    private const int TrainerId = 0x0A;

    internal QuetzalEngineSession(ReadOnlyMemory<byte> bytes, string? displayName = null)
    {
        _displayName = displayName;
        _originalBytes = bytes.ToArray();
        // Emulator padding and mGBA's RTC footer sit past the flash chip; Serialize re-appends them.
        _data = SramPadding.Trim(RetroArchSaveContainer.Decode(bytes.Span));
        if (_data.Length != QuetzalFormat.FileSize || !QuetzalFormat.TryGetNewestSlot(_data, out _sections))
            throw new InvalidDataException("These bytes are not a Pokémon Quetzal save.");
        _boxFormat = QuetzalFormat.DetectBoxFormat(_data, _sections);
        _boxCount = _boxFormat?.BoxCount ?? 0;
    }

    /// <summary>An otherwise empty save of one trainer, for <see cref="QuetzalEntity"/> to show a Pokémon in.
    /// Without a box format it shows a party record.</summary>
    internal QuetzalEngineSession(QuetzalBoxFormat? format, uint trainerId, ReadOnlySpan<byte> trainerName, byte trainerGender, string? displayName)
    {
        _displayName = displayName;
        _originalBytes = new byte[QuetzalFormat.FileSize];
        _data = _originalBytes.ToArray();
        _sections = [.. Enumerable.Range(0, QuetzalFormat.SlotsPerSave).Select(id => id * QuetzalFormat.SectorSize)];
        trainerName.CopyTo(_data.AsSpan(TrainerName));
        _data[TrainerGender] = trainerGender;
        BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(TrainerId), trainerId);
        _showsPartyRecord = format is null;
        _boxFormat = format;
        _boxCount = format?.BoxCount ?? 1;
    }

    public SaveSnapshot Snapshot => BuildSnapshot(_displayName);

    public int Generation => 3;
    public IReadOnlyList<string> GameNames => ["Quetzal"];
    public int MaxSpeciesId => QuetzalFormat.LastNationalSpecies;
    public int BoxCount => _boxCount;
    public int BoxSlotCount => QuetzalBoxFormat.SlotsPerBox;
    public bool SupportsBoxTools => false;
    public bool SupportsLegalityAnalysis => false;
    /// <summary>Abilities are stored as a slot, never as a free id: HaX cannot pick an arbitrary one.</summary>
    public bool StoresAnyAbility => false;

    public bool StoresMove(int move) => move == 0 || QuetzalFormat.MoveFromNational(move) > 0;
    public bool SupportsLegalFashionUnlock => false;
    public bool SupportsStylePoints => false;
    public bool SupportsCompassSettings => false;

    /// <summary>Whether the PC record layout was identified. A session still opens for
    /// party editing when it was not; the box surfaces stay empty rather than guessed.</summary>
    internal bool BoxFormatDetected => _boxFormat is not null;

    /// <summary>The detected record size (21, 31 or 38), or 0 when none was identified.</summary>
    internal int BoxRecordSize => _boxFormat?.RecordSize ?? 0;

    /// <summary>Whether the PC stores natures in the later builds' packed encoding (nature x 5).</summary>
    internal bool BoxNatureIsPacked => _boxFormat?.PackedNature ?? false;

    private int PartyCount => QuetzalFormat.PartyCount(_data, _sections);

    // ── Slot plumbing ──

    private QuetzalBoxRecord? ReadBoxRecord(int box, int slot)
    {
        if (_boxFormat is not { } format || (uint)box >= (uint)_boxCount || (uint)slot >= BoxSlotCount)
            return null;
        var bytes = new byte[format.RecordSize];
        QuetzalFormat.ReadPc(_data, _sections, QuetzalFormat.RecordOffset(format, box, slot), bytes);
        return new QuetzalBoxRecord(bytes, format);
    }

    private QuetzalBoxRecord BoxRecordForEdit(int box, int slot)
    {
        var record = ReadBoxRecord(box, slot)
            ?? throw new InvalidOperationException("That PC slot does not exist.");
        if (record.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");
        return record;
    }

    private void WriteBoxRecord(int box, int slot, QuetzalBoxRecord record)
    {
        if (_boxFormat is not { } format) return;
        QuetzalFormat.WritePc(_data, _sections, QuetzalFormat.RecordOffset(format, box, slot), record.Bytes);
    }

    private bool IsParty(int box) => box == -1 || _showsPartyRecord;

    private Span<byte> PartyRecord(int slot) => _data.AsSpan(PartyRecordOffset(slot), QuetzalFormat.PartyRecordSize);

    private int PartyRecordOffset(int slot) => QuetzalFormat.PartyRecordOffset(_sections, slot);

    // ── Reading ──

    /// <summary>Raw bytes of every slot (party first, then every detected box record) for
    /// the write-safety structural diff (see <see cref="WriteSafety"/>).</summary>
    internal IEnumerable<SlotImage> SlotImages()
    {
        var count = PartyCount;
        for (var slot = 0; slot < QuetzalFormat.PartySize; slot++)
        {
            var occupied = slot < count;
            var bytes = occupied
                ? _data.AsSpan(PartyRecordOffset(slot), QuetzalFormat.PartyRecordSize).ToArray()
                : new byte[QuetzalFormat.PartyRecordSize];
            yield return new SlotImage(new SlotRef(-1, slot), bytes, Empty: !occupied, Valid: true);
        }
        for (var box = 0; box < _boxCount; box++)
        for (var slot = 0; slot < BoxSlotCount; slot++)
        {
            var record = ReadBoxRecord(box, slot);
            yield return record is null
                ? new SlotImage(new SlotRef(box, slot), [], Empty: true, Valid: true)
                : new SlotImage(new SlotRef(box, slot), record.Bytes, record.Species == 0, Valid: true);
        }
    }

    public EntityDetail ReadEntity(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsParty(box))
            return (uint)slot < (uint)PartyCount ? Detail(box, slot, QuetzalMon.FromParty(PartyRecord(slot))) : EmptyDetail(box, slot);
        var record = ReadBoxRecord(box, slot);
        return record is null || record.Species == 0 ? EmptyDetail(box, slot) : Detail(box, slot, QuetzalMon.FromBox(record));
    }

    private static EntityDetail Detail(int box, int slot, QuetzalMon mon) => new(
        box, slot, false, mon.National, QuetzalFormat.SpeciesName(mon.Species), mon.LookForm, mon.Name,
        mon.Level, mon.Nature, mon.Ability, mon.HeldItem,
        QuetzalFormat.MoveToNational(mon.Moves[0]), QuetzalFormat.MoveToNational(mon.Moves[1]),
        QuetzalFormat.MoveToNational(mon.Moves[2]), QuetzalFormat.MoveToNational(mon.Moves[3]),
        mon.Ivs, mon.Evs, mon.IsShiny, ExpansionBalls.ToNational(mon.Ball), mon.TrainerName,
        QuetzalFormat.TypesOf(mon.National, mon.Form), mon.Gender, mon.Friendship, mon.Stats, mon.CurrentHp, 0,
        // A slot the personal data cannot name (a Gen 3 species' third, a species of the hack's own) never reads "(None)".
        AbilityName: mon.Ability == 0 ? $"Ability slot {mon.AbilitySlot + 1}" : null,
        Traits: mon.Traits,
        FormName: RadicalRed.RomhackForms.Word(mon.National, mon.LookForm, mon.Traits, QuetzalFormat.FormLabel(mon.Species)));

    internal static int PartyAbilitySlot(ReadOnlySpan<byte> record) =>
        (int)((BinaryPrimitives.ReadUInt32LittleEndian(record[PartyAbilityWord..]) >> 28) & 3);

    /// <summary>The stored ability slot (0-2) of a filled slot.</summary>
    private int AbilitySlotAt(int box, int slot) =>
        IsParty(box) ? PartyAbilitySlot(PartyRecord(slot)) : ReadBoxRecord(box, slot)?.AbilitySlot ?? 0;

    private static EntityDetail EmptyDetail(int box, int slot) =>
        new(box, slot, true, 0, string.Empty, 0, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0,
            [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], false, 0, string.Empty);

    // ── Editing ──

    public void ApplyEdit(int box, int slot, EntityEdit edit)
    {
        edit = NameCharset.FitGen3Edit(edit); // charset first: a name the game cannot hold is refused, not emptied
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsParty(box))
        {
            if ((uint)slot >= (uint)PartyCount) throw new InvalidOperationException("Cannot edit an empty slot.");
            ApplyPartyEdit(slot, Stored(edit with { Ability = AbilitySlotFor(box, slot, edit) }, QuetzalMon.FromParty(PartyRecord(slot))));
            return;
        }
        var record = BoxRecordForEdit(box, slot);
        ApplyBoxEdit(box, slot, record, Stored(edit with { Ability = AbilitySlotFor(box, slot, edit) }, QuetzalMon.FromBox(record)));
    }

    /// <summary>The edit in the game's own ids. The species, name and moves shown are left as stored: several
    /// ids may show the same Pokémon, some stand for nothing PKHeX has, and the smallest PC record has no nickname.</summary>
    private static EntityEdit Stored(EntityEdit edit, QuetzalMon mon) => edit with
    {
        Species = edit.Species is not { } species || species == mon.National ? null
            : RequireRange(species, 1, QuetzalFormat.LastNationalSpecies, "Species"),
        Nickname = edit.Nickname == mon.Name ? null : edit.Nickname,
        Move1 = StoredMove(edit.Move1, mon.Moves[0]),
        Move2 = StoredMove(edit.Move2, mon.Moves[1]),
        Move3 = StoredMove(edit.Move3, mon.Moves[2]),
        Move4 = StoredMove(edit.Move4, mon.Moves[3]),
    };

    private static int? StoredMove(int? wanted, int current) =>
        wanted is not { } move || move == QuetzalFormat.MoveToNational(current) ? null
        : move == 0 ? 0
        : QuetzalFormat.MoveFromNational(move) is > 0 and var stored ? stored
        : throw new InvalidOperationException($"Pokémon Quetzal does not have move {move}.");

    /// <summary>
    /// The editor speaks ability ids; the record keeps a slot. The id shown is a no-op, any
    /// other id must be one of the (new) species' three slots.
    /// </summary>
    private int? AbilitySlotFor(int box, int slot, EntityEdit edit)
    {
        if (edit.Ability is not { } ability) return null;
        var shown = ReadEntity(box, slot);
        var species = edit.Species ?? shown.Species;
        if (ability == shown.Ability && species == shown.Species) return null;
        return QuetzalFormat.AbilitySlotOf(species, species == shown.Species ? shown.Form : 0, ability)
            ?? throw new ArgumentOutOfRangeException(nameof(edit), $"Ability {ability} is not one of this Pokémon's abilities.");
    }

    private void ApplyPartyEdit(int slot, EntityEdit edit)
    {
        var start = PartyRecordOffset(slot);
        var before = _data.AsSpan(start, QuetzalFormat.PartyRecordSize).ToArray();
        var record = _data.AsSpan(start, QuetzalFormat.PartyRecordSize);

        // Validate every supplied field before touching a byte, so a refused edit is atomic.
        if (edit.Nickname is { } nickname) RequireText(nickname, PartyNicknameLength, "Nickname");
        if (edit.Level is { } level) RequireRange(level, 1, 100, "Level");
        if (edit.Nature is { } nature) RequireRange(nature, 0, 24, "Nature");
        if (edit.Ability is { } ability) RequireRange(ability, 0, 2, "Ability slot");
        if (edit.HeldItem is { } item) RequireRange(item, 0, ushort.MaxValue, "Held item");
        int? newBall = edit.Ball is { } ball && ball != ExpansionBalls.ToNational(record[PartyBall]) ? ExpansionBalls.FromNational(ball, "Quetzal") : null;
        if (edit.OriginalTrainer is { } ot) RequireText(ot, PartyOtNameLength, "Original trainer");
        if (edit.Friendship is { } friendship) RequireRange(friendship, 0, byte.MaxValue, "Friendship");
        if (edit.Gender is { } gender) RequireRange(gender, 0, 2, "Gender");
        RequireIvsEvs(edit);

        var statsAffected = false;

        if (edit.Species is { } wantedSpecies &&
            BinaryPrimitives.ReadUInt16LittleEndian(record[PartySpecies..]) != wantedSpecies)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(record[PartySpecies..], (ushort)wantedSpecies);
            statsAffected = true;
        }
        if (edit.Nickname is { Length: > 0 } wantedNickname &&
            wantedNickname != ReadText(record.Slice(PartyNickname, PartyNicknameLength)))
        {
            WriteText(record.Slice(PartyNickname, PartyNicknameLength), wantedNickname);
        }
        if (edit.Level is { } wantedLevel && record[PartyLevel] != wantedLevel)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record[PartyExperience..],
                (uint)QuetzalFormat.ExperienceForLevel(wantedLevel));
            record[PartyLevel] = (byte)wantedLevel;
            statsAffected = true;
        }
        if (edit.Nature is { } wantedNature)
        {
            var pid = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyPid..]);
            if ((int)(pid & 0xFF) % 25 != wantedNature)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(record[PartyPid..], RerollLowByte(pid, wantedNature));
                statsAffected = true;
            }
        }
        if (edit.Ability is { } wantedAbility)
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyAbilityWord..]);
            if ((int)((word >> 28) & 3) != wantedAbility)
            {
                word = (word & ~(3u << 28)) | ((uint)wantedAbility << 28);
                BinaryPrimitives.WriteUInt32LittleEndian(record[PartyAbilityWord..], word);
            }
        }
        if (edit.HeldItem is { } wantedItem &&
            BinaryPrimitives.ReadUInt16LittleEndian(record[PartyItem..]) != wantedItem)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(record[PartyItem..], (ushort)wantedItem);
        }
        WriteMoves(record, edit);
        if (edit.IVs is { Count: 6 } wantedIvs && !IvsMatch(record, wantedIvs))
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyIvs..]);
            for (var i = 0; i < 6; i++)
            {
                var storage = QuetzalFormat.AppToStorage[i];
                word = (word & ~(0x1Fu << (storage * 5))) | ((uint)wantedIvs[i] << (storage * 5));
            }
            BinaryPrimitives.WriteUInt32LittleEndian(record[PartyIvs..], word);
            statsAffected = true;
        }
        if (edit.EVs is { Count: 6 } wantedEvs && !EvsMatch(record, wantedEvs))
        {
            for (var i = 0; i < 6; i++)
                record[PartyEvs + QuetzalFormat.AppToStorage[i]] = (byte)wantedEvs[i];
            statsAffected = true;
        }
        if (edit.IsShiny is { } shiny && ((record[PartyFlags] & ShinyFlag) != 0) != shiny)
        {
            record[PartyFlags] = shiny
                ? (byte)(record[PartyFlags] | ShinyFlag)
                : (byte)(record[PartyFlags] & ~ShinyFlag);
        }
        if (newBall is { } wantedBall)
            record[PartyBall] = (byte)wantedBall;
        if (edit.OriginalTrainer is { Length: > 0 } wantedOt &&
            wantedOt != ReadText(record.Slice(PartyOtName, PartyOtNameLength)))
        {
            WriteText(record.Slice(PartyOtName, PartyOtNameLength), wantedOt);
        }
        if (edit.Gender is 0 or 1 && QuetzalMon.FromParty(record) is var now && edit.Gender != now.Gender)
        {
            if (TryRerollGender(now.Pid, now.National, now.Form, edit.Gender.Value, out var rerolled))
                BinaryPrimitives.WriteUInt32LittleEndian(record[PartyPid..], rerolled);
        }
        // The editor echoes the stored byte it was shown, so an untouched value writes nothing.
        if (edit.Friendship is { } wantedFriendship &&
            record[PartyFriendship] != wantedFriendship)
            record[PartyFriendship] = (byte)wantedFriendship;

        if (statsAffected) RecomputePartyStats(record);

        if (!before.AsSpan().SequenceEqual(_data.AsSpan(start, QuetzalFormat.PartyRecordSize)))
            _dirty = true;
    }

    private void ApplyBoxEdit(int box, int slot, QuetzalBoxRecord record, EntityEdit edit)
    {
        if (edit.Nickname is { } nickname) RequireText(nickname, 10, "Nickname");
        if (edit.Level is { } level) RequireRange(level, 1, 100, "Level");
        if (edit.Nature is { } nature) RequireRange(nature, 0, 24, "Nature");
        if (edit.Ability is { } ability) RequireRange(ability, 0, 2, "Ability slot");
        if (edit.HeldItem is { } item) RequireRange(item, 0, 1023, "Held item");
        int? newBall = edit.Ball is { } ball && ball != ExpansionBalls.ToNational(record.Ball) ? ExpansionBalls.FromNational(ball, "Quetzal") : null;
        if (edit.Gender is { } gender) RequireRange(gender, 0, 2, "Gender");
        RequireIvsEvs(edit);

        var before = record.Bytes.ToArray();

        if (edit.Species is { } wantedSpecies && record.Species != wantedSpecies)
            record.Species = wantedSpecies;
        if (edit.Nickname is { Length: > 0 } wantedNickname && record.HasNickname &&
            wantedNickname != record.Nickname)
        {
            record.Nickname = wantedNickname;
        }
        if (edit.Level is { } wantedLevel && record.Level != wantedLevel)
            record.SetExperience(QuetzalFormat.BoxExperienceForLevel(wantedLevel));
        if (edit.Nature is { } wantedNature && record.Nature != wantedNature)
            record.Nature = wantedNature;
        if (edit.Ability is { } wantedAbility && record.AbilitySlot != wantedAbility)
            record.AbilitySlot = wantedAbility;
        if (edit.HeldItem is { } wantedItem && record.HeldItem != wantedItem)
            record.HeldItem = wantedItem;
        for (var i = 0; i < 4; i++)
        {
            int? wanted = i switch { 0 => edit.Move1, 1 => edit.Move2, 2 => edit.Move3, _ => edit.Move4 };
            if (wanted is { } move && record.Move(i) != move) record.SetMove(i, move);
        }
        if (edit.IVs is { Count: 6 } wantedIvs)
            for (var i = 0; i < 6; i++)
                if (record.Iv(i) != wantedIvs[i]) record.SetIv(i, wantedIvs[i]);
        if (edit.EVs is { Count: 6 } wantedEvs)
            for (var i = 0; i < 6; i++)
                if (record.Ev(i) != wantedEvs[i]) record.SetEv(i, wantedEvs[i]);
        if (edit.IsShiny is { } shiny && record.IsShiny != shiny)
            record.IsShiny = shiny;
        if (newBall is { } wantedBall)
            record.Ball = wantedBall;
        if (edit.Gender is 0 or 1 && record.Female != (edit.Gender == 1))
            record.Female = edit.Gender == 1;

        if (!before.AsSpan().SequenceEqual(record.Bytes))
        {
            WriteBoxRecord(box, slot, record);
            _dirty = true;
        }
    }

    private void WriteMoves(Span<byte> record, EntityEdit edit)
    {
        for (var i = 0; i < 4; i++)
        {
            int? wanted = i switch { 0 => edit.Move1, 1 => edit.Move2, 2 => edit.Move3, _ => edit.Move4 };
            if (wanted is not { } move) continue;
            var offset = PartyMoves + i * 2;
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[offset..]) != move)
                BinaryPrimitives.WriteUInt16LittleEndian(record[offset..], (ushort)move);
        }
    }

    private static void RequireIvsEvs(EntityEdit edit)
    {
        if (edit.IVs is { } ivs)
        {
            if (ivs.Count != 6) throw new InvalidOperationException("IVs must have six values.");
            foreach (var iv in ivs) RequireRange(iv, 0, 31, "IV");
        }
        if (edit.EVs is { } evs)
        {
            if (evs.Count != 6) throw new InvalidOperationException("EVs must have six values.");
            foreach (var ev in evs) RequireRange(ev, 0, 255, "EV");
        }
    }

    private static int RequireRange(int value, int minimum, int maximum, string what)
    {
        if (value < minimum || value > maximum)
            throw new InvalidOperationException($"{what} {value} is outside Pokémon Quetzal's {minimum}-{maximum} range.");
        return value;
    }

    private static void RequireText(string value, int maximum, string what)
    {
        if (value.Length > maximum)
            throw new InvalidOperationException($"{what} is longer than the {maximum} characters this record stores.");
    }

    /// <summary>Keeps the nature remainder and rewrites only the PID's low byte.</summary>
    private static uint RerollLowByte(uint pid, int nature)
    {
        var quotient = (pid & 0xFF) / 25;
        var low = quotient * 25 + nature;
        if (low > 0xFF) low -= 25;
        return (pid & 0xFFFF_FF00) | (uint)low;
    }

    /// <summary>Finds a low byte with the requested gender that keeps the PID's nature.</summary>
    private static bool TryRerollGender(uint pid, int species, int form, int gender, out uint rerolled)
    {
        rerolled = pid;
        var threshold = QuetzalFormat.GenderThreshold(species, form);
        if (threshold is PersonalInfo.RatioMagicGenderless or PersonalInfo.RatioMagicFemale or PersonalInfo.RatioMagicMale)
            return false;
        var nature = (int)(pid & 0xFF) % 25;
        var current = (int)(pid & 0xFF);
        var best = -1;
        for (var quotient = 0; quotient <= 10; quotient++)
        {
            var low = quotient * 25 + nature;
            if (low > 0xFF) break;
            if ((low < threshold ? 1 : 0) != gender) continue;
            if (best < 0 || Math.Abs(low - current) < Math.Abs(best - current)) best = low;
        }
        if (best < 0) return false;
        rerolled = (pid & 0xFFFF_FF00) | (uint)best;
        return true;
    }

    /// <summary>Gen 3 stats from the record's own level/IV/EV/nature after an edit, plus HP
    /// clamped to the new maximum.</summary>
    internal static void RecomputePartyStats(Span<byte> record)
    {
        var mon = QuetzalMon.FromParty(record);
        var stats = QuetzalFormat.ComputeStats(mon.National, mon.Form, mon.Level, mon.Ivs, mon.Evs, mon.Nature);
        if (stats is null) return;
        var current = BinaryPrimitives.ReadUInt16LittleEndian(record[PartyCurrentHp..]);
        for (var i = 0; i < 6; i++)
        {
            var storage = QuetzalFormat.AppToStorage[i];
            BinaryPrimitives.WriteUInt16LittleEndian(record[(PartyStats + storage * 2)..], (ushort)stats[i]);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(record[PartyCurrentHp..], (ushort)Math.Min(current, stats[0]));
    }

    private static bool IvsMatch(ReadOnlySpan<byte> record, IReadOnlyList<int> wanted)
    {
        var word = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyIvs..]);
        for (var i = 0; i < 6; i++)
            if (((int)(word >> (QuetzalFormat.AppToStorage[i] * 5)) & 0x1F) != wanted[i]) return false;
        return true;
    }

    private static bool EvsMatch(ReadOnlySpan<byte> record, IReadOnlyList<int> wanted)
    {
        for (var i = 0; i < 6; i++)
            if (record[PartyEvs + QuetzalFormat.AppToStorage[i]] != wanted[i]) return false;
        return true;
    }

    // ── Text ──

    internal static string ReadText(ReadOnlySpan<byte> span)
    {
        var terminator = span.IndexOf((byte)0xFF);
        return StringConverter3.GetString(terminator < 0 ? span : span[..terminator], jp: false);
    }

    private static void WriteText(Span<byte> span, string value)
    {
        span.Fill(0xFF);
        if (value.Length > 0) StringConverter3.SetString(span, value, span.Length, jp: false);
    }

    // ── Snapshot / write-out ──

    private SaveSnapshot BuildSnapshot(string? displayName)
    {
        var slots = new List<SlotSummary>(_boxCount * BoxSlotCount + QuetzalFormat.PartySize);
        for (var box = 0; box < _boxCount; box++)
        for (var slot = 0; slot < BoxSlotCount; slot++)
            slots.Add(Summary(box, slot));
        for (var slot = 0; slot < QuetzalFormat.PartySize; slot++)
            slots.Add(_showsPartyRecord ? new SlotSummary(-1, slot, null, null, false, true) : Summary(-1, slot));
        return new SaveSnapshot(SnapshotTag, 3, _originalBytes.ToArray(), slots, displayName);
    }

    private SlotSummary Summary(int box, int slot)
    {
        QuetzalMon? mon = IsParty(box) ? slot < PartyCount ? QuetzalMon.FromParty(PartyRecord(slot)) : null
            : ReadBoxRecord(box, slot) is { Species: > 0 } record ? QuetzalMon.FromBox(record) : null;
        return mon is null ? new SlotSummary(box, slot, null, null, false, true)
            : new SlotSummary(box, slot, mon.National, mon.Name, mon.IsShiny, true, mon.LookForm,
                HeldItem: QuetzalFormat.ItemToNational(mon.HeldItem), Traits: mon.Traits);
    }

    public ReadOnlyMemory<byte> Serialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_dirty) return _originalBytes;
        // Only the live slot's sectors are rewritten; the backup slot, every footer id,
        // signature and save counter stay exactly as the game left them.
        for (var id = 0; id < QuetzalFormat.SlotsPerSave; id++)
            QuetzalFormat.WriteChecksum(_data, _sections[id]);
        return SramPadding.Restore(_data, _originalBytes);
    }

    // ── Trainer card ──

    public TrainerInfo GetTrainer()
    {
        var sec = _sections[0];
        var name = StringConverter3.GetString(_data.AsSpan(sec, 7), jp: false);
        return new TrainerInfo(
            name.Length > 0 ? name : "PKForge",
            BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0xA)),
            BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0xC)),
            0,
            _data[sec + 0x8]);
    }

    public void SetTrainer(TrainerInfo trainer)
    {
        if (trainer.Name is { Length: > 0 } typedName)
            trainer = trainer with { Name = NameCharset.FitGen3(typedName, 0, NameField.TrainerName) };
        var sec = _sections[0];
        if (trainer.Name.Length > 0 && trainer.Name != StringConverter3.GetString(_data.AsSpan(sec, 7), jp: false))
            WriteText(_data.AsSpan(sec, 7), trainer.Name);
        if (trainer.TID is >= 0 and <= ushort.MaxValue &&
            BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0xA)) != trainer.TID)
            BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(sec + 0xA), (ushort)trainer.TID);
        if (trainer.SID is >= 0 and <= ushort.MaxValue &&
            BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0xC)) != trainer.SID)
            BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(sec + 0xC), (ushort)trainer.SID);
        var gender = (byte)Math.Clamp(trainer.Gender, 0, byte.MaxValue);
        if (_data[sec + 0x8] != gender) _data[sec + 0x8] = gender;
        _dirty = true;
    }

    /// <summary>Play time as "h:mm:ss", the form every other save shows on the shelf.</summary>
    internal string PlayTimeText()
    {
        var sec = _sections[0];
        return $"{BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0x10))}:{_data[sec + 0x14]:00}:{_data[sec + 0x15]:00}";
    }

    public TrainerStats GetTrainerStats()
    {
        var sec = _sections[0];
        return new TrainerStats(
            true,
            BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0x10)),
            _data[sec + 0x14],
            ushort.MaxValue,
            false, 0, 0,
            false, 0, 0);
    }

    public void SetTrainerStats(TrainerStatsEdit edit)
    {
        var sec = _sections[0];
        if (edit.PlayTimeHours is { } hours)
        {
            var value = (ushort)Math.Clamp(hours, 0, ushort.MaxValue);
            if (BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(sec + 0x10)) != value)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(sec + 0x10), value);
                _dirty = true;
            }
        }
        if (edit.PlayTimeMinutes is { } minutes)
        {
            var value = (byte)Math.Clamp(minutes, 0, 59);
            if (_data[sec + 0x14] != value)
            {
                _data[sec + 0x14] = value;
                _dirty = true;
            }
        }
    }

    public GenerationOutcome MakeMine(int box, int slot, TrainerProfile? profile = null)
    {
        if (!IsParty(box))
            return new GenerationOutcome(false, "Boxed Pokémon in Pokémon Quetzal do not store an original trainer.");
        if ((uint)slot >= (uint)PartyCount) return new GenerationOutcome(false, "That slot is empty.");
        var trainer = GetTrainer();
        var name = profile?.OriginalTrainer ?? trainer.Name;
        var tid = profile?.TID ?? trainer.TID;
        var sid = profile?.SID ?? trainer.SID;
        var start = PartyRecordOffset(slot);
        var record = _data.AsSpan(start, QuetzalFormat.PartyRecordSize);
        BinaryPrimitives.WriteUInt32LittleEndian(record[PartyOtId..], (uint)((sid << 16) | (tid & 0xFFFF)));
        WriteText(record.Slice(PartyOtName, PartyOtNameLength), name);
        _dirty = true;
        return new GenerationOutcome(true,
            $"{ReadText(record.Slice(PartyNickname, PartyNicknameLength))} now belongs to {name}.");
    }

    // ── Box metadata ──

    public string GetBoxName(int box)
    {
        if (_boxFormat is null || (uint)box >= (uint)_boxCount) return string.Empty;
        Span<byte> name = stackalloc byte[QuetzalFormat.BoxNameLength];
        QuetzalFormat.ReadPc(_data, _sections,
            QuetzalFormat.BoxNameOffset + box * QuetzalFormat.BoxNameLength, name);
        var text = ReadText(name);
        return string.IsNullOrWhiteSpace(text) ? $"BOX {box + 1}" : text;
    }

    // ── Species facts ──

    public IReadOnlyList<int> GetAbilityChoices(int species, int form) =>
        [.. Enumerable.Range(0, 3).Select(slot => QuetzalFormat.AbilityAt(species, form, slot)).Where(id => id > 0).Distinct()];
    public IReadOnlyList<string> GetItemNames() => QuetzalFormat.ItemNames();
    public IReadOnlyList<string> GetFormChoices(int species) => [""];
    public IReadOnlyList<int> GetSpeciesTypes(int species) => QuetzalFormat.TypesOf(species, 0);

    public BaseStats GetBaseStats(int species)
    {
        var stats = QuetzalFormat.BaseStats(species, 0);
        return new BaseStats(stats[0], stats[1], stats[2], stats[3], stats[4], stats[5]);
    }

    public TrainingCaps GetTrainingCaps() => new(31, 255);

    public BaseStats GetBaseStatsAt(int box, int slot)
    {
        var mon = IsParty(box)
            ? (uint)slot < (uint)PartyCount ? QuetzalMon.FromParty(PartyRecord(slot)) : null
            : ReadBoxRecord(box, slot) is { Species: > 0 } record ? QuetzalMon.FromBox(record) : null;
        return mon is null ? BaseStats.None : BaseStats.Of(QuetzalFormat.BaseStats(mon.National, mon.Form));
    }

    public RngInfo GetRngInfo(int box, int slot)
    {
        var detail = ReadEntity(box, slot);
        if (detail.IsEmpty)
            return new RngInfo(0, null, 0, false, false, [0, 0, 0, 0, 0, 0], 0, 2);
        // A boxed Pokémon has no PID.
        return new RngInfo(IsParty(box) ? BinaryPrimitives.ReadUInt32LittleEndian(PartyRecord(slot)) : 0,
            null, detail.Nature, detail.IsShiny, IsParty(box), detail.IVs, AbilitySlotAt(box, slot), detail.Gender);
    }

    public bool RerollNatureKeepShiny(int box, int slot, int nature)
    {
        if (nature is < 0 or > 24) return false;
        if (ReadEntity(box, slot).IsEmpty) return false;
        ApplyEdit(box, slot, new EntityEdit(Nature: nature));
        return true;
    }

    public IReadOnlyList<int> GetMissingSpecies() => [];

    // ── Pokédex (layout not established) ──
    public DexEntryState GetDexEntry(int species) => new(false, false);
    public void SetDexEntry(int species, bool seen, bool caught) { }
    public bool IsDexSpecies(int species) => false;
    public DexProgress GetDexProgress() => new(0, 0, 0);
    public IReadOnlyList<NuzlockeCatch> GetNuzlockeReport() => [];

    // ── Showdown / export ──

    public string GetShowdownText(int box, int slot)
    {
        var mon = ReadEntity(box, slot);
        if (mon.IsEmpty) return string.Empty;
        var text = $"{mon.SpeciesName}\nLevel: {mon.Level}\n{NatureName(mon.Nature)} Nature";
        if (mon.HeldItem > 0) text += $"\nItem: {QuetzalFormat.ItemName(mon.HeldItem)}";
        var names = GameInfo.GetStrings("en").movelist;
        int[] moves = [mon.Move1, mon.Move2, mon.Move3, mon.Move4];
        foreach (var move in moves)
            if (move > 0) text += $"\n- {names[move]}";
        return text;
    }

    public string ExportBoxShowdown(int box)
    {
        var parts = new List<string>();
        for (var slot = 0; slot < BoxSlotCount; slot++)
        {
            var text = GetShowdownText(box, slot);
            if (text.Length > 0) parts.Add(text);
        }
        return string.Join("\n\n", parts);
    }

    private static string NatureName(int nature) => nature switch
    {
        0 => "Hardy", 1 => "Lonely", 2 => "Brave", 3 => "Adamant", 4 => "Naughty",
        5 => "Bold", 6 => "Docile", 7 => "Relaxed", 8 => "Impish", 9 => "Lax",
        10 => "Timid", 11 => "Hasty", 12 => "Serious", 13 => "Jolly", 14 => "Naive",
        15 => "Modest", 16 => "Mild", 17 => "Quiet", 18 => "Bashful", 19 => "Rash",
        20 => "Calm", 21 => "Gentle", 22 => "Sassy", 23 => "Careful", _ => "Quirky",
    };

    // ── Potential: ability slot is the only stored choice ──

    public PotentialInfo GetPotential(int box, int slot)
    {
        var mon = ReadEntity(box, slot);
        var slots = new List<NamedChoice>();
        if (!mon.IsEmpty)
        {
            var personal = QuetzalFormat.PersonalOf(mon.Species, mon.Form);
            if (personal is not null)
            {
                var names = GameInfo.GetStrings("en").abilitylist;
                for (var i = 0; i < Math.Min(3, personal.AbilityCount); i++)
                {
                    var ability = personal.GetAbilityAtIndex(i);
                    var label = (uint)ability < (uint)names.Length && names[ability].Length > 0
                        ? names[ability]
                        : $"Ability {ability}";
                    slots.Add(new NamedChoice(i, label));
                }
            }
        }
        return new PotentialInfo(
            SupportsTera: false, TeraType: 0, TeraTypeName: "", TeraTypeOriginalName: "", TeraLocked: false,
            SupportsHyperTrain: false, HyperTrained: [false, false, false, false, false, false],
            SupportsAbilitySlot: slots.Count > 0,
            AbilitySlot: mon.IsEmpty ? 0 : AbilitySlotAt(box, slot),
            AbilitySlots: slots,
            SupportsAwakening: false, Awakening: [], SupportsGanbaru: false, Ganbaru: [], GanbaruMaximums: []);
    }

    public void ApplyPotentialEdit(int box, int slot, PotentialEdit edit)
    {
        if (edit.AbilitySlot is not { } ability) return;
        // A slot, not an id: written as is (a Gen 3 species' third slot has no PKHeX id to pass).
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsParty(box))
        {
            if ((uint)slot >= (uint)PartyCount) throw new InvalidOperationException("Cannot edit an empty slot.");
            ApplyPartyEdit(slot, new EntityEdit(Ability: ability));
        }
        else ApplyBoxEdit(box, slot, BoxRecordForEdit(box, slot), new EntityEdit(Ability: ability));
    }

    public IReadOnlyList<NamedChoice> GetTeraTypeChoices() => [];

    // ── Move details ──

    public MoveDetails GetMoveDetails(int box, int slot)
    {
        var mon = ReadEntity(box, slot);
        if (mon.IsEmpty) return new MoveDetails([], false, []);
        int[] moves = [mon.Move1, mon.Move2, mon.Move3, mon.Move4];
        var pp = new int[4];
        if (IsParty(box))
        {
            var start = PartyRecordOffset(slot);
            for (var i = 0; i < 4; i++) pp[i] = _data[start + PartyPp + i];
        }
        else if (ReadBoxRecord(box, slot) is { } record)
        {
            // Most PC layouts store no PP: the game gives it back full, with the three PP Ups its party has.
            for (var i = 0; i < 4; i++) pp[i] = record.HasStoredPp ? record.Pp(i) : QuetzalFormat.FullPp(moves[i]);
        }
        var slots = new List<MoveSlotDetail>(4);
        for (var i = 0; i < 4; i++)
            slots.Add(new MoveSlotDetail(moves[i], pp[i], pp[i], 0));
        return new MoveDetails(slots, false, []);
    }

    public void ApplyMoveDetails(int box, int slot, MoveDetailsEdit edit)
    {
        if (edit.PP is not { Count: 4 } pp) return;
        if (IsParty(box))
        {
            if ((uint)slot >= (uint)PartyCount) throw new InvalidOperationException("Cannot edit an empty slot.");
            var start = PartyRecordOffset(slot);
            for (var i = 0; i < 4; i++) _data[start + PartyPp + i] = (byte)Math.Clamp(pp[i], 0, 255);
            _dirty = true;
            return;
        }
        var record = BoxRecordForEdit(box, slot);
        if (!record.HasStoredPp)
            throw NotYet("current-PP editing for this PC record size (it stores no PP)");
        for (var i = 0; i < 4; i++) record.SetPp(i, pp[i]);
        WriteBoxRecord(box, slot, record);
        _dirty = true;
    }

    // ── Bank, move, copy, release ──

    /// <summary>The slot's own record. A boxed one takes its trainer along, whom only the save knows.</summary>
    public SlotExport ExportSlot(int box, int slot)
    {
        if (ReadEntity(box, slot) is not { IsEmpty: false } mon)
            throw new InvalidOperationException("That slot is empty.");
        var data = IsParty(box) ? PartyRecord(slot).ToArray()
            : QuetzalEntity.Pack(ReadBoxRecord(box, slot)!, _data.AsSpan(_sections[0] + TrainerId, 4),
                _data.AsSpan(_sections[0] + TrainerName, TrainerNameLength), _data[_sections[0] + TrainerGender]);
        return new SlotExport(data, $"{mon.SpeciesName}.pk3qz", QuetzalEntity.Format);
    }

    /// <summary>Takes a record back where its kind goes: the party's at the end of the party, a box's into an
    /// empty box slot of the same layout.</summary>
    public bool ImportSlot(int box, int slot, byte[] fileBytes, string? format = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (HackEntity.Recognize(format, fileBytes) != QuetzalEntity.Format || QuetzalEntity.Open(fileBytes) is not { } incoming)
            return false;
        if (IsParty(box))
        {
            if (incoming.Record is not null || PartyCount >= QuetzalFormat.PartySize) return false;
            AddToParty(fileBytes);
            return true;
        }
        if (incoming.Record is not { } record || _boxFormat is not { Proven: true } layout
            || (record.Format.RecordSize, record.Format.PackedNature) != (layout.RecordSize, layout.PackedNature)
            || ReadBoxRecord(box, slot) is not { IsEmpty: true })
            return false;
        WriteBoxRecord(box, slot, record);
        _dirty = true;
        return true;
    }

    public void MoveSlot(int fromBox, int fromSlot, int toBox, int toSlot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireSameStorage(fromBox, toBox);
        if (ReadEntity(fromBox, fromSlot).IsEmpty) throw new InvalidOperationException("The source slot is empty.");
        if ((fromBox, fromSlot) == (toBox, toSlot)) return;
        if (fromBox != -1)
        {
            var source = ReadBoxRecord(fromBox, fromSlot)!;
            var target = ReadBoxRecord(toBox, toSlot) ?? throw new InvalidOperationException("The destination slot does not exist.");
            WriteBoxRecord(toBox, toSlot, source);
            WriteBoxRecord(fromBox, fromSlot, target);
        }
        else if ((uint)toSlot < (uint)PartyCount)
        {
            var source = PartyRecord(fromSlot).ToArray();
            PartyRecord(toSlot).CopyTo(PartyRecord(fromSlot));
            source.CopyTo(PartyRecord(toSlot));
        }
        else
        {
            var last = PartyRecord(fromSlot).ToArray();
            CloseParty(fromSlot);
            AddToParty(last);
        }
        _dirty = true;
    }

    public bool DuplicateSlot(int fromBox, int fromSlot, int toBox, int toSlot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireSameStorage(fromBox, toBox);
        if (ReadEntity(fromBox, fromSlot).IsEmpty) return false;
        if (fromBox == -1)
        {
            if (PartyCount >= QuetzalFormat.PartySize) return false;
            AddToParty(PartyRecord(fromSlot).ToArray());
            return true;
        }
        if (ReadBoxRecord(toBox, toSlot) is not { IsEmpty: true }) return false;
        WriteBoxRecord(toBox, toSlot, ReadBoxRecord(fromBox, fromSlot)!);
        _dirty = true;
        return true;
    }

    public void ReleaseSlot(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReadEntity(box, slot).IsEmpty) return;
        if (box == -1)
        {
            if (PartyCount == 1) throw new InvalidOperationException("The party needs at least one Pokémon.");
            CloseParty(slot);
        }
        else if (_boxFormat is { } layout)
            WriteBoxRecord(box, slot, new QuetzalBoxRecord(new byte[layout.RecordSize], layout));
        _dirty = true;
    }

    /// <summary>The party and the PC store different things (the PC has no PID, friendship or trainer), and how
    /// the game fills them in is not known.</summary>
    private static void RequireSameStorage(int fromBox, int toBox)
    {
        if (fromBox == -1 != (toBox == -1))
            throw NotYet("Moving Pokémon between the party and the boxes");
    }

    private void AddToParty(ReadOnlySpan<byte> record)
    {
        var count = PartyCount;
        record.CopyTo(PartyRecord(count));
        SetPartyCount(count + 1);
    }

    /// <summary>Removes a member and leaves the last slot as the game keeps an empty one.</summary>
    private void CloseParty(int slot)
    {
        var count = PartyCount;
        for (; slot < count - 1; slot++) PartyRecord(slot + 1).CopyTo(PartyRecord(slot));
        var empty = PartyRecord(count - 1);
        empty.Clear();
        (empty[PartyPpUps], empty[PartyLevel + 1]) = (0xFF, 0xFF);
        SetPartyCount(count - 1);
    }

    private void SetPartyCount(int count)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(_sections[1] + QuetzalFormat.PartyCountOffset), (uint)count);
        _dirty = true;
    }

    // ── Refused surfaces ──

    public int PlaceLivingDex(byte[] compressedBundle) => throw NotYet("The living dex");
    public int SortBoxes(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false) => throw NotYet("Box sorting");
    public int BatchApply(IReadOnlyList<string> instructions, IReadOnlyList<int>? boxes = null) => throw NotYet("The batch editor");
    public int BatchApplySlots(IReadOnlyList<(int Box, int Slot)> slots, IReadOnlyList<string> instructions) => throw NotYet("The batch editor");
    public bool CanArrangeBoxes => false;
    public void SwapBoxes(int a, int b) => throw NotYet("Box swapping");
    public void DeleteBox(int box) => throw NotYet("Box management");
    public void ClearBox(int box) => throw NotYet("Box management");
    public IReadOnlyList<BagPouch> GetBag() => [];
    public IReadOnlyList<int> GetPouchLegalItems(string pouchName) => [];
    public int SetItemCount(string pouchName, int itemId, int count) => 0;
    public IReadOnlyList<CountedEntry> GetPokeBeans() => [];
    public int SetPokeBeanCount(int index, int count) => 0;
    public IReadOnlyList<UndergroundItem> GetGrandUndergroundItems() => [];
    public int SetGrandUndergroundItemCount(int itemId, int count) => 0;
    public DaycareInfo GetDaycare() => new(false, []);
    public DaycareWithdrawal WithdrawDaycareToFirstEmptyBox(int facility, int slot) => throw NotYet("The Day Care");
    public void UnlockAllLegalFashion() { }
    public int GetStylePoints() => 0;
    public void SetStylePoints(int value) { }
    public MysteryGiftInbox GetMysteryGiftInbox() => new(false, []);
    public TrainerRecordsInfo GetTrainerRecords() => new(false, []);
    public MetInfo GetMetInfo(int box, int slot) => throw NotYet("Met/origin editing");
    public void ApplyMetEdit(int box, int slot, MetEdit edit) => throw NotYet("Met/origin editing");
    public IReadOnlyList<NamedChoice> GetLocationChoices(int box, int slot, bool egg) => [];
    public IReadOnlyList<NamedChoice> GetVersionChoices() => [];
    public IReadOnlyList<NamedChoice> GetLanguageChoices(int box, int slot) => [];
    public MoveShopInfo GetMoveShop(int box, int slot) => new(false, []);
    public void ApplyMoveShopEdit(int box, int slot, MoveShopEdit edit) { }
    public CosmeticInfo GetCosmetics(int box, int slot) => new(
        [], [], false, 0, 0, false, 0, false, 0, 0, false, 0, 0, false, false,
        false, 0, false, false, false, false, 0);
    public void ApplyCosmeticEdit(int box, int slot, CosmeticEdit edit) { }
    public PokerusInfo GetPokerus(int box, int slot) => new(false, PokerusStatus.Susceptible, 0, 0);
    public void SetPokerus(int box, int slot, PokerusStatus status) { }
    public IReadOnlyList<RibbonEntry> GetRibbons(int box, int slot) => [];
    public bool KeepsRibbons => false;
    public void SetRibbon(int box, int slot, string id, int value) { }
    public AffixedRibbonInfo GetAffixedRibbon(int box, int slot) => new(false, -1, string.Empty, []);
    public void SetAffixedRibbon(int box, int slot, int ribbonIndex) { }
    public int AwardAllObtainableRibbons(int box, int slot) => 0;
    public IReadOnlyList<CompassSetting> GetCompassSettings() => [];
    public bool SetCompassSetting(string id, int choiceIndex) => false;
    public IReadOnlyList<EncounterCard> GetEncounterCards(int species, int form) => [];
    public GenerationOutcome PlaceEncounter(int species, int form, int cardIndex, int targetBox, int targetSlot) =>
        throw NotYet("Encounter cards");

    public void MakeActive() { }

    public void Dispose() => _disposed = true;

    private static NotSupportedException NotYet(string what) =>
        HackRefusal.NotYet($"{what} is not available for Pokémon Quetzal yet.");
}
