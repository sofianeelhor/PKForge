using System.Buffers.Binary;
using PKForge.Domain;
using static PKForge.Engine.Quetzal.QuetzalEngineSession;

namespace PKForge.Engine.Quetzal;

/// <summary>What a Quetzal Pokémon is, whichever of the game's two records it comes from. Moves and the
/// held item keep the game's own ids.</summary>
internal sealed record QuetzalMon
{
    public required int Species { get; init; }
    public required string Nickname { get; init; }
    public required int Level { get; init; }
    public required uint Experience { get; init; }
    public required int Nature { get; init; }
    public required int Gender { get; init; }
    public required int AbilitySlot { get; init; }
    public required int HeldItem { get; init; }
    public required int[] Moves { get; init; }
    public required int[] Ivs { get; init; }
    public required int[] Evs { get; init; }
    public required bool IsShiny { get; init; }
    public required int Ball { get; init; }
    public int CurrentHp { get; init; }

    // Only the party's record has these.
    public uint Pid { get; init; }
    public uint TrainerId { get; init; }
    public string TrainerName { get; init; } = string.Empty;
    public int Friendship { get; init; }
    public int[] Stats { get; init; } = [0, 0, 0, 0, 0, 0];

    public int National => QuetzalFormat.LookOf(Species).National;
    public int Form => QuetzalFormat.LookOf(Species).Form;
    public SpriteTraits Traits => new(Female: Gender == 1);

    /// <summary>The nickname, or the species' name for the layout that stores none.</summary>
    public string Name => Nickname.Length > 0 ? Nickname : QuetzalFormat.SpeciesName(Species);
    public int Ability => QuetzalFormat.AbilityAt(National, Form, AbilitySlot);

    public static QuetzalMon FromParty(ReadOnlySpan<byte> record)
    {
        var pid = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyPid..]);
        var species = BinaryPrimitives.ReadUInt16LittleEndian(record[PartySpecies..]);
        var ivWord = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyIvs..]);
        var (moves, ivs, evs, stats) = (new int[4], new int[6], new int[6], new int[6]);
        for (var i = 0; i < 4; i++) moves[i] = BinaryPrimitives.ReadUInt16LittleEndian(record[(PartyMoves + i * 2)..]);
        for (var i = 0; i < 6; i++)
        {
            var storage = QuetzalFormat.AppToStorage[i];
            ivs[i] = (int)(ivWord >> (storage * 5)) & 0x1F;
            evs[i] = record[PartyEvs + storage];
            stats[i] = BinaryPrimitives.ReadUInt16LittleEndian(record[(PartyStats + storage * 2)..]);
        }
        var (national, form) = QuetzalFormat.LookOf(species);
        return new QuetzalMon
        {
            Species = species,
            Nickname = ReadText(record.Slice(PartyNickname, PartyNicknameLength)),
            Level = record[PartyLevel],
            Experience = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyExperience..]),
            Nature = (int)(pid & 0xFF) % 25,
            Gender = QuetzalFormat.GenderOf(pid, national, form),
            AbilitySlot = PartyAbilitySlot(record),
            HeldItem = BinaryPrimitives.ReadUInt16LittleEndian(record[PartyItem..]),
            Moves = moves,
            Ivs = ivs,
            Evs = evs,
            IsShiny = (record[PartyFlags] & ShinyFlag) != 0,
            Ball = record[PartyBall],
            CurrentHp = BinaryPrimitives.ReadUInt16LittleEndian(record[PartyCurrentHp..]),
            Pid = pid,
            TrainerId = BinaryPrimitives.ReadUInt32LittleEndian(record[PartyOtId..]),
            TrainerName = ReadText(record.Slice(PartyOtName, PartyOtNameLength)),
            Friendship = record[PartyFriendship],
            Stats = stats,
        };
    }

    public static QuetzalMon FromBox(QuetzalBoxRecord record)
    {
        var (national, form) = QuetzalFormat.LookOf(record.Species);
        return new QuetzalMon
        {
            Species = record.Species,
            Nickname = record.Nickname,
            Level = record.Level,
            Experience = record.Experience,
            Nature = record.Nature,
            Gender = (national > 0 ? QuetzalFormat.FixedGender(national, form) : null) ?? (record.Female ? 1 : 0),
            AbilitySlot = record.AbilitySlot,
            HeldItem = record.HeldItem,
            Moves = [record.Move(0), record.Move(1), record.Move(2), record.Move(3)],
            Ivs = record.Ivs(),
            Evs = record.Evs(),
            IsShiny = record.IsShiny,
            Ball = record.Ball,
            CurrentHp = record.CurrentHp,
        };
    }
}
