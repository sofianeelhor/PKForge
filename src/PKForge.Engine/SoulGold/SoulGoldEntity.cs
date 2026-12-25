using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;
using static PKForge.Engine.SoulGold.SoulGoldFormat;

namespace PKForge.Engine.SoulGold;

/// <summary>
/// A Soul Gold Pokémon outside its save (Bank entries, .pk3sg files): the record the game boxes,
/// 76 bytes before version 1.2 and 68 since, its size telling which. Only the shiny bit is
/// normalized: the game reads it against odds each save carries (<see cref="SoulGoldMon.IsShiny"/>),
/// so a stored record is always written for the release odds and an import rewrites it for the save's.
/// </summary>
internal sealed class SoulGoldEntity : IHackRecord
{
    public static readonly SoulGoldEntity Instance = new();

    public const string Format = "PK3SG";
    public const string Game = "Soul Gold";

    private static SoulGoldData Data => SoulGoldData.Instance;

    string IHackRecord.Format => Format;
    string IHackRecord.Game => Game;
    string IHackRecord.SnapshotTag => SoulGoldEngineSession.SnapshotTag;
    public bool Fits(byte[] bytes) => EraOf(bytes) is not null;

    public static StorageEra? EraOf(byte[] bytes) => bytes.Length switch
    {
        BoxMonSizeV19 => StorageEra.LegacyV19,
        BoxMonSizeBx21 => StorageEra.Bx21,
        _ => null,
    };

    /// <summary>The record as a Pokémon (a private copy of the bytes), or null when it is not one.</summary>
    private static SoulGoldMon? Read(byte[] bytes) =>
        EraOf(bytes) is { } era && new SoulGoldMon(bytes.ToArray(), 0, false, era, Data) is { IsEmpty: false, LooksValid: true, Species: > 0 } mon
            ? mon : null;

    /// <summary>The same record with its shiny bit rewritten from one save's odds to another's.</summary>
    public static byte[] ForOdds(byte[] bytes, StorageEra era, int from, int to)
    {
        var copy = bytes.ToArray();
        if (from == to) return copy;
        var shiny = new SoulGoldMon(copy, 0, false, era, Data, from).IsShiny;
        _ = new SoulGoldMon(copy, 0, false, era, Data, to) { IsShiny = shiny };
        return copy;
    }

    /// <summary>
    /// The record a save of <paramref name="era"/> boxes: the same bytes, or the old one converted
    /// as the game does when it updates a save to 1.2. Null with the reason for a 1.2 record and an
    /// older save: that version of the game may lack its species, moves or item.
    /// </summary>
    public static byte[]? Arrive(byte[] bytes, StorageEra era, out string? refusal)
    {
        refusal = null;
        if (Read(bytes) is null) return null;
        if (EraOf(bytes) == era) return bytes;
        if (era == StorageEra.Bx21) return ToBx21(bytes);
        refusal = NeedsUpdate;
        return null;
    }

    private const string NeedsUpdate = "It comes from version 1.2 or later. Save this game once in that version first.";

    // A save takes every record of its own era and older ones: only the version can be in the way.
    public string? HomeRefusal(byte[] bytes) => EraOf(bytes) == StorageEra.Bx21 ? NeedsUpdate : null;

    /// <summary>BoxPokemonV19ToCurrent (src/pokemon_legacy.c @e738033), field by field.</summary>
    internal static byte[] ToBx21(ReadOnlySpan<byte> old)
    {
        const uint ironBall = 484, luxuryBall = 14, pokeBall = 1;
        var result = new byte[BoxMonSizeBx21];
        old[..0x20].CopyTo(result);
        result[0x15] &= 0x7F; // reservedOuter

        var secure = old[0x20..].ToArray();
        uint Word(int index) => BinaryPrimitives.ReadUInt32LittleEndian(secure.AsSpan(4 * index));
        void Put(int index, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0x20 + 4 * index), value);

        var (species, item, ball) = (Word(0) & 0x7FF, Word(0) >> 16 & 0x3FF, Word(0) >> 26);
        var secondItem = Word(2) & 0x3FF;
        if (species == (int)PKHeX.Core.Species.Beldum && item == ironBall && secondItem == luxuryBall && ball == pokeBall) ball = luxuryBall;
        if (item == 0) item = secondItem;
        var met = BinaryPrimitives.ReadUInt16LittleEndian(secure.AsSpan(0x26));
        uint trained = (Word(4) >> 30 & 1) | (Word(4) >> 31) << 1;
        for (var i = 0; i < 4; i++) trained |= (uint)(secure[0x14 + i] >> 7) << (2 + i);

        Put(0, (Word(0) & 0xFFFF) | item << 16 | ball << 26);
        Put(1, (Word(1) & 0xFF_FFFF) | (uint)secure[0x0A] << 24);                                                          // EXP, PP Ups
        Put(2, (uint)(secure[0x0B] | secure[0x24] << 8 | secure[0x25] << 16 | (met & 0x7F) << 24) | (uint)(met >> 11 & 1) << 31);
        Put(3, Word(3));                                                                                                  // moves 1 and 2, evolution trackers
        Put(4, (Word(4) & 0x7FF) | (Word(4) >> 16 & 0x7FF) << 11                                                          // moves 3 and 4
            | (Word(2) >> 10 & 1) << 22 | (Word(4) >> 11 & 0x1F) << 23 | (Word(4) >> 27 & 1) << 28                        // met location
            | (Word(4) >> 28 & 3) << 29 | (Word(10) >> 30 & 1) << 31);                                                    // ability, egg
        Put(5, (uint)((secure[0x14] & 0x7F) | (secure[0x15] & 0x7F) << 7 | (secure[0x16] & 0x7F) << 14 | (secure[0x17] & 0x7F) << 21)
            | (uint)(met >> 7 & 0xF) << 28);
        Put(6, Word(6));
        Put(7, (Word(7) & 0xFFFF) | trained << 16);
        Put(8, Word(10) & 0x3FFF_FFFF);
        return result;
    }

    // ── The Bank ──

    public BankEntryInfo? Describe(byte[] bytes, string sourceName)
    {
        if (Read(bytes) is not { } mon) return null;
        var (national, form, traits) = LookOf(mon);
        return new BankEntryInfo(national, form, mon.IsShiny, mon.Nickname, mon.StoredOrDerivedLevel, 3, sourceName, Format, HeldItemId(mon), traits);
    }

    /// <summary>Species, form and sprite traits, the form read from the hack's own name for it.</summary>
    public static (int National, int Form, SpriteTraits Traits) LookOf(SoulGoldMon mon)
    {
        var (form, traits) = Data.FormOf(mon.Species);
        var national = Data.NationalIdOf(mon.Species);
        return (national, form, RomhackForms.Drawn(national, form, traits, Data.FormLabel(mon.Species)) with { Female = GenderOf(mon) == 1 });
    }

    /// <summary>The held item's PKHeX id: 0 for none, -1 for one PKHeX does not have.</summary>
    public static int HeldItemId(SoulGoldMon mon) =>
        mon.HeldItem == 0 ? 0 : Data.ItemToNational(mon.HeldItem) is > 0 and var national ? national : -1;

    private static int GenderOf(SoulGoldMon mon) => SoulGoldData.GenderOf(mon.Pid, Data.GenderRatio(mon.Species));

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Read(bytes) is { } mon ? (mon.IsEggFlag, GenderOf(mon), ExpansionBalls.ToNational(mon.Ball), HeldItemId(mon)) : null;

    public string? Soul(byte[] bytes) =>
        Read(bytes) is { } mon ? ParkIdentity.Soul(mon.Pid, null, mon.OriginalTrainerName, (int)(mon.Otid & 0xFFFF)) : null;

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Read(bytes) is null) return null;
        var session = new SoulGoldEngineSession(BlankImage(EraOf(bytes)!.Value), displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Read(bytes) is not { } mon) return null;
        var growth = Data.GrowthRate(mon.Species);
        var before = mon.StoredOrDerivedLevel;
        if (mon.IsEggFlag) return (mon.Buffer, before, before, 0, 0);
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, SoulGoldData.ExperienceAtLevel(growth, HackMon.LevelCap(maxLevel, before)));
        mon.Experience += gained;
        mon.Friendship += closer;
        return (mon.Buffer, before, mon.StoredOrDerivedLevel, gained, closer);
    }

    // ── Other games ──

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Read(bytes) is not { } mon) return null;
        var (national, form, traits) = LookOf(mon);
        var abilities = Data.Abilities(mon.Species);
        var slot = mon.AbilitySlot is 1 or 2 && abilities[mon.AbilitySlot] != 0 ? mon.AbilitySlot : 0;
        var known = abilities[slot] <= SoulGoldData.LastNationalAbility;
        return new HackMon
        {
            Game = Game,
            Species = Data.SpeciesName(mon.Species),
            National = national,
            Form = form,
            Traits = traits,
            FormName = Data.FormLabel(mon.Species),
            Pid = mon.Pid,
            TrainerId = mon.Otid,
            Nature = mon.Nature,
            Gender = GenderOf(mon),
            Shiny = mon.IsShiny,
            Nickname = mon.Nickname,
            TrainerName = mon.OriginalTrainerName,
            TrainerGender = mon.OtGender,
            Friendship = mon.Friendship,
            Ball = ExpansionBalls.ToNational(mon.Ball),
            Level = mon.StoredOrDerivedLevel,
            Experience = mon.Experience,
            MetLevel = mon.MetLevel,
            IsEgg = mon.IsEggFlag,
            AbilitySlot = slot,
            Ability = known ? abilities[slot] : 0,
            OwnAbility = known ? null : Data.AbilityName(abilities[slot]),
            Moves = [.. mon.Moves.Select((move, i) => (Move: (int)move, Ups: mon.PpBonuses >> (2 * i) & 3)).Where(m => m.Move != 0)
                .Select(m => new HackMove(Data.MoveToNational(m.Move), Data.MoveName(m.Move), m.Ups))],
            HeldItem = HeldItemId(mon),
            HeldItemName = Data.ItemName(mon.HeldItem),
            Ivs = mon.Ivs,
            Evs = mon.Evs,
            HyperTrained = mon.HyperTrained,
        }.Read(origin, out refusal);
    }

    /// <summary>A save with nothing in it, for <see cref="Host"/>: one complete slot and its two tail sectors.</summary>
    private static byte[] BlankImage(StorageEra era)
    {
        var image = new byte[FileSize];
        image.AsSpan().Fill(0xFF);
        for (var id = 0; id < SectionsPerSlot; id++) Sector(id, id);
        Sector(28, 28); // auxiliary
        Sector(30, 30); // storage overflow

        // The storage starts in section 5; its first word names the era. The old one keeps its
        // marker in the overflow-era words at the end of the sectors' part.
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(5 * SectorSize), era == StorageEra.Bx21 ? Bx21Magic : 0);
        if (era == StorageEra.LegacyV19)
        {
            var (section, at) = Math.DivRem(LegacyBoxExtensionMagicOffset, 3968);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan((5 + section) * SectorSize + at), Bx16Magic);
        }
        var (flagSection, flagAt) = Math.DivRem(FlagsOffset + FlagReleaseShinyOdds / 8, 3968);
        image[(1 + flagSection) * SectorSize + flagAt] |= 1 << (FlagReleaseShinyOdds % 8);

        for (var id = 0; id < SectionsPerSlot; id++) WriteChecksum(image, id * SectorSize, Windows[id]);
        WriteChecksum(image, 28 * SectorSize, 3968);
        WriteChecksum(image, 30 * SectorSize, era == StorageEra.Bx21 ? 3968 : LegacyOverflowFooterWindow);
        return image;

        void Sector(int physical, int id)
        {
            var sector = image.AsSpan(physical * SectorSize, SectorSize);
            sector.Clear();
            BinaryPrimitives.WriteUInt16LittleEndian(sector[0xFF4..], (ushort)id);
            BinaryPrimitives.WriteUInt32LittleEndian(sector[0xFF8..], SectorSignature);
            BinaryPrimitives.WriteUInt32LittleEndian(sector[0xFFC..], 1);
        }
    }
}
