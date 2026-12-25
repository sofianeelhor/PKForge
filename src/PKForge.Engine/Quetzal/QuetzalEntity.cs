using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;
using static PKForge.Engine.Quetzal.QuetzalEngineSession;

namespace PKForge.Engine.Quetzal;

/// <summary>
/// A Quetzal Pokémon outside its save. A party one is its 104-byte record. A boxed one is its PC
/// record, whose size gives the layout, then 13 bytes the record does not have: the nature
/// encoding, and the ID, name and gender of the save's trainer.
/// </summary>
internal sealed class QuetzalEntity : IHackRecord
{
    public static readonly QuetzalEntity Instance = new();
    public const string Format = "PK3QZ";
    private const string Game = "Quetzal";
    private const int OwnerSize = 1 + 4 + TrainerNameLength + 1;

    /// <summary>PP Ups, as every party record of the real saves has them.</summary>
    private const int PpUps = 3;

    string IHackRecord.Format => Format;
    string IHackRecord.Game => Game;
    string IHackRecord.SnapshotTag => QuetzalEngineSession.SnapshotTag;

    public bool Fits(byte[] bytes) => bytes.Length == QuetzalFormat.PartyRecordSize || LayoutSize(bytes) > 0;

    private static int LayoutSize(byte[] bytes) =>
        QuetzalBoxFormat.All.Any(f => f.RecordSize + OwnerSize == bytes.Length) ? bytes.Length - OwnerSize : 0;

    public string? HomeRefusal(byte[] bytes) => bytes.Length == QuetzalFormat.PartyRecordSize
        ? "It left from the party, so it can only go back into a party with a free slot."
        : "It left from a box, so it can only go into a box. The save must be of the same Quetzal version, with at least one Pokémon in its boxes.";

    public static byte[] Pack(QuetzalBoxRecord record, ReadOnlySpan<byte> trainerId, ReadOnlySpan<byte> trainerName, byte trainerGender) =>
        [.. record.Bytes, record.Format.PackedNature ? (byte)1 : (byte)0, .. trainerId, .. trainerName, trainerGender];

    /// <summary>The Pokémon, with its PC record when it has one (a private copy of the bytes), or null when it is not one.</summary>
    public static (QuetzalMon Mon, QuetzalBoxRecord? Record)? Open(byte[] bytes)
    {
        if (bytes.Length == QuetzalFormat.PartyRecordSize)
            return QuetzalMon.FromParty(bytes) is { Species: >= 1 and <= QuetzalFormat.MaxSpeciesId, Level: >= 1 and <= 100 } member ? (member, null) : null;
        if (LayoutSize(bytes) is not (> 0 and var size) || bytes[size] > 1 || !QuetzalFormat.IsValidRecord(bytes.AsSpan(0, size))) return null;
        var record = new QuetzalBoxRecord(bytes[..size], QuetzalBoxFormat.Of(size, bytes[size] == 1));
        var owner = bytes.AsSpan(size + 1);
        return (QuetzalMon.FromBox(record) with
        {
            Pid = PidOf(record),
            TrainerId = BinaryPrimitives.ReadUInt32LittleEndian(owner),
            TrainerName = ReadText(owner.Slice(4, TrainerNameLength)),
        }, record);
    }

    /// <summary>The PC stores no PID: one drawn from what a Pokémon keeps for life, so it stays the same one.</summary>
    private static uint PidOf(QuetzalBoxRecord record)
    {
        var hash = 2166136261u;
        foreach (var value in (int[])[.. record.Ivs(), record.Nature, record.Female ? 1 : 0, record.IsShiny ? 1 : 0, record.Ball, record.AbilitySlot])
            hash = (hash ^ (uint)value) * 16777619u;
        return hash;
    }

    public BankEntryInfo? Describe(byte[] bytes, string sourceName) =>
        Open(bytes) is not var (mon, _) ? null
            : new BankEntryInfo(mon.National, mon.LookForm, mon.IsShiny, mon.Name, mon.Level, 3, sourceName, Format,
                QuetzalFormat.ItemToNational(mon.HeldItem), mon.Traits);

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Open(bytes) is not var (mon, _) ? null
            : (false, mon.Gender, ExpansionBalls.ToNational(mon.Ball), QuetzalFormat.ItemToNational(mon.HeldItem));

    public string? Soul(byte[] bytes) =>
        Open(bytes) is not var (mon, _) ? null : ParkIdentity.Soul(mon.Pid, null, mon.TrainerName, (int)(mon.TrainerId & 0xFFFF));

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Open(bytes) is not var (mon, record)) return null;
        var owner = record is null ? default : bytes.AsSpan(record.Bytes.Length + 1);
        var session = record is null
            ? new QuetzalEngineSession(null, mon.TrainerId, bytes.AsSpan(PartyOtName, PartyOtNameLength), 0, displayName)
            : new QuetzalEngineSession(record.Format, mon.TrainerId, owner.Slice(4, TrainerNameLength), owner[^1], displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Open(bytes) is not var (mon, record)) return null;
        var cap = (uint)QuetzalFormat.ExperienceForLevel(HackMon.LevelCap(maxLevel, mon.Level));
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, cap);
        var grown = bytes.ToArray();
        if (record is not null)
        {
            // The PC keeps EXP by tens and no friendship.
            gained -= gained % 10;
            record.SetExperience(mon.Experience + gained);
            record.Bytes.CopyTo(grown, 0);
            return (grown, mon.Level, record.Level, gained, 0);
        }
        // A party record also holds the stats of its level, so it only grows where they can be worked out.
        var level = QuetzalFormat.LevelForExperience(mon.Experience + gained);
        if (level != mon.Level && mon.National == 0) return null;
        BinaryPrimitives.WriteUInt32LittleEndian(grown.AsSpan(PartyExperience), mon.Experience + gained);
        grown[PartyFriendship] = (byte)(mon.Friendship + closer);
        if (level != mon.Level)
        {
            grown[PartyLevel] = (byte)level;
            RecomputePartyStats(grown);
        }
        return (grown, mon.Level, level, gained, closer);
    }

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Open(bytes) is not var (mon, record)) return null;
        return new HackMon
        {
            Game = Game,
            Species = mon.National > 0 ? QuetzalFormat.SpeciesName(mon.Species) : null,
            National = mon.National,
            Form = mon.Form,
            FormName = QuetzalFormat.FormLabel(mon.Species),
            Traits = mon.Traits,
            Pid = mon.Pid,
            TrainerId = mon.TrainerId,
            Nature = mon.Nature,
            Gender = mon.Gender,
            Shiny = mon.IsShiny,
            Nickname = mon.Name,
            TrainerName = mon.TrainerName,
            TrainerGender = record is null ? 0 : bytes[^1] & 1,
            Friendship = record is null ? mon.Friendship : mon.National > 0 ? HackMon.OfficialPersonal(mon.National, mon.Form).BaseFriendship : 0,
            Ball = ExpansionBalls.ToNational(mon.Ball),
            Level = mon.Level,
            Experience = mon.Experience,
            IsEgg = false,
            AbilitySlot = mon.AbilitySlot,
            Ability = mon.Ability,
            Moves = [.. mon.Moves.Where(move => move != 0).Select(move => new HackMove(QuetzalFormat.MoveToNational(move), QuetzalFormat.MoveName(move), PpUps))],
            HeldItem = QuetzalFormat.ItemToNational(mon.HeldItem),
            HeldItemName = QuetzalFormat.KnownItemName(mon.HeldItem),
            Ivs = mon.Ivs,
            Evs = mon.Evs,
        }.Read(origin, out refusal);
    }
}
