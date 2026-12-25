using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;
using static PKForge.Engine.OriginHeartGold.OriginHeartGoldFormat;

namespace PKForge.Engine.OriginHeartGold;

/// <summary>
/// An Origin HeartGold Pokémon outside its save: the decrypted 136-byte record, which only looks
/// like a PK4 (see <see cref="OriginHeartGoldFormat"/> for what differs). An official game reads it
/// as a PK4 when Generation 4 has all of it, else whole in the newest format.
/// </summary>
internal sealed class OriginHeartGoldEntity : IHackRecord
{
    public static readonly OriginHeartGoldEntity Instance = new();
    public const string Format = "PK4OHG";

    string IHackRecord.Format => Format;
    string IHackRecord.Game => OriginHeartGoldEngineSession.GameName;
    string IHackRecord.SnapshotTag => OriginHeartGoldEngineSession.SnapshotTag;
    public bool Fits(byte[] bytes) => bytes.Length == StoredSize;
    public string? HomeRefusal(byte[] bytes) => null;

    private static OriginHeartGoldMon? Open(byte[] bytes) =>
        bytes.Length == StoredSize && OriginHeartGoldMon.FromPlain(bytes) is { IsEmpty: false, LooksValid: true } mon ? mon : null;

    private static int LevelOf(OriginHeartGoldMon mon) => Math.Clamp(OriginHeartGoldData.LevelFor(mon.Species, mon.Experience), 1, Experience.MaxLevel);

    public BankEntryInfo? Describe(byte[] bytes, string sourceName) => Open(bytes) is { } mon
        ? new BankEntryInfo(mon.Species, mon.Form, mon.IsShiny, mon.IsNicknamed ? mon.Nickname : OriginHeartGoldData.SpeciesName(mon.Species),
            LevelOf(mon), 4, sourceName, Format, mon.HeldItem, new SpriteTraits(Female: mon.Gender == 1))
        : null;

    /// <summary>Banks written by older versions hold these records as plain PK4, which sends them to other games
    /// with the wrong ability and keeps them out of their own. Such an entry gets its real label; the bytes are not
    /// touched. No PK4 of an official game is one: its ability is never 0 or 1 at 0x15 with another, one
    /// its species has, in the padding at 0x42. Null for any other.</summary>
    public static BankEntryInfo? Relabelled(BankEntryInfo info, byte[] bytes)
    {
        if (info.Format != nameof(PK4) || Open(bytes) is not { AbilitySlot: 0 or 1, AbilityId: not 0 } mon) return null;
        if (!OriginHeartGoldData.Abilities(mon.Species, mon.Form).Contains(mon.AbilityId)) return null;
        return Instance.Describe(bytes, info.SourceName);
    }

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Open(bytes) is { } mon ? (mon.IsEgg, mon.Gender, mon.Ball, mon.HeldItem) : null;

    public string? Soul(byte[] bytes) =>
        Open(bytes) is { } mon ? ParkIdentity.Soul(mon.Pid, null, mon.OriginalTrainerName, mon.TrainerId) : null;

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Open(bytes) is null) return null;
        var session = new OriginHeartGoldEngineSession(BlankImage(), displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Open(bytes) is not { } mon) return null;
        var before = LevelOf(mon);
        if (mon.IsEgg) return (bytes.ToArray(), before, before, 0, 0);
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, OriginHeartGoldData.ExperienceAt(mon.Species, HackMon.LevelCap(maxLevel, before)));
        mon.Experience += gained;
        mon.Friendship += closer;
        var grown = mon.Plain();
        BinaryPrimitives.WriteUInt16LittleEndian(grown.AsSpan(6), Checksums.Add16(grown.AsSpan(8)));
        return (grown, before, LevelOf(mon), gained, closer);
    }

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Open(bytes) is not { } mon) return null;
        if (Retail(bytes, mon) is { } pk4) return new CfruTraveler.Reading(pk4, null, []);
        return Whole(mon).Read(origin, out refusal);
    }

    /// <summary>The PK4 of a Pokémon that has nothing Generation 4 lacks, its ability back where that
    /// generation keeps it; null for any other.</summary>
    private static PK4? Retail(byte[] bytes, OriginHeartGoldMon mon)
    {
        var pk = new PK4(bytes.ToArray());
        if (mon.Species > pk.MaxSpeciesID || mon.HeldItem > pk.MaxItemID || mon.Moves.Any(move => move > pk.MaxMoveID)) return null;
        if (mon.Form >= Math.Max((int)pk.PersonalInfo.FormCount, 1) && mon.Form != 0 && mon.Species != (int)Species.Unown) return null;
        var slot = pk.PersonalInfo.GetIndexOfAbility(mon.AbilityId);
        if (slot < 0) return null;
        BinaryPrimitives.WriteUInt16LittleEndian(pk.Data[0x42..], 0);
        pk.Ability = mon.AbilityId;
        pk.RefreshChecksum();
        return pk;
    }

    private static HackMon Whole(OriginHeartGoldMon mon)
    {
        var own = OriginHeartGoldData.Abilities(mon.Species, mon.Form);
        var ups = mon.PpUps;
        return new HackMon
        {
            Game = OriginHeartGoldEngineSession.GameName,
            Species = OriginHeartGoldData.SpeciesName(mon.Species),
            National = mon.Species,
            Form = mon.Form,
            Pid = mon.Pid,
            TrainerId = (uint)(mon.SecretId << 16 | mon.TrainerId),
            Nature = mon.Nature,
            Gender = mon.Gender,
            Shiny = mon.IsShiny,
            Nickname = mon.Nickname,
            MayBeNicknamed = mon.IsNicknamed,
            TrainerName = mon.OriginalTrainerName,
            TrainerGender = mon.OriginalTrainerGender,
            Language = mon.Language > 0 ? mon.Language : (int)LanguageID.English,
            Friendship = mon.Friendship,
            Ball = mon.Ball,
            Level = LevelOf(mon),
            Experience = mon.Experience,
            MetLevel = mon.MetLevel,
            IsEgg = mon.IsEgg,
            AbilitySlot = Math.Max(0, HackMon.OfficialPersonal(mon.Species, mon.Form).GetIndexOfAbility(mon.AbilityId)),
            Ability = mon.AbilityId is > 0 and <= SoulGold.SoulGoldData.LastNationalAbility ? mon.AbilityId : own.Count > 0 ? own[0] : 0,
            Moves = [.. mon.Moves.Select((move, i) => new HackMove(move, OriginHeartGoldData.MoveName(move), ups[i])).Where(m => m.National != 0)],
            HeldItem = mon.HeldItem,
            HeldItemName = OriginHeartGoldData.ItemName(mon.HeldItem),
            Ivs = mon.Ivs,
            Evs = mon.Evs,
        };
    }

    /// <summary>A save with nothing in it, for <see cref="Host"/>: one copy of each block.</summary>
    private static byte[] BlankImage()
    {
        var image = new byte[FileSize];
        Block(0, GeneralSize, GeneralBlockId);
        Block(StorageOffset, StorageSize, StorageBlockId);
        return image;

        void Block(int start, int size, ushort id)
        {
            var footer = image.AsSpan(start + size - FooterSize);
            BinaryPrimitives.WriteUInt32LittleEndian(footer, 1);
            BinaryPrimitives.WriteUInt32LittleEndian(footer[4..], (uint)size);
            BinaryPrimitives.WriteUInt32LittleEndian(footer[8..], Magic);
            BinaryPrimitives.WriteUInt16LittleEndian(footer[12..], id);
            if (id == StorageBlockId)
                for (var box = 0; box < BoxCount; box++)
                for (var slot = 0; slot < SlotsPerBox; slot++)
                    OriginHeartGoldMon.EmptyBoxRecord().CopyTo(image.AsSpan(start + box * BoxStride + slot * StoredSize));
            WriteCrc(image, start, size);
        }
    }
}
