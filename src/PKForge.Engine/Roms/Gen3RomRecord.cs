using PKHeX.Core;

namespace PKForge.Engine.Roms;

/// <summary>
/// What a Gen 3 Pokémon's own record says, by the game's own ids (raw species, moves, item): the
/// half of its summary that never depends on the game's tables. Read from a PK3 (a vanilla-layout
/// game, Pokémon Clover) or a sealed pokeemerald-expansion record. IVs and EVs in PKForge's order:
/// HP, Atk, Def, SpA, SpD, Spe.
/// </summary>
/// <param name="AbilitySlot">0 or 1 in vanilla-style games; 2 is pokeemerald-expansion's hidden ability.</param>
public sealed record Gen3RomRecord(
    int Species, string Nickname, string OriginalTrainer, int TrainerId, int SecretId, uint Pid, uint Experience,
    IReadOnlyList<int> Ivs, IReadOnlyList<int> Evs, IReadOnlyList<int> Moves, IReadOnlyList<int> MovePp,
    int HeldItem, int Friendship, int Ball, int AbilitySlot, bool IsEgg)
{
    /// <summary>The record, or null when the bytes are neither a readable PK3 nor a sealed expansion record.</summary>
    public static Gen3RomRecord? Read(byte[] data, string? format)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Expansion.ExpansionEntity.Mon(data, format) is { } mon)
        {
            return new Gen3RomRecord(mon.Species, mon.Nickname, mon.OriginalTrainerName, (int)(mon.Otid & 0xFFFF), (int)(mon.Otid >> 16),
                mon.Pid, mon.Experience, mon.Ivs, mon.Evs, mon.Moves, mon.MovePp, mon.HeldItem, mon.Friendship, mon.Ball,
                mon.AbilitySlot, mon.IsEgg);
        }
        if (Expansion.ExpansionEntity.Recognize(format) is not null || RadicalRed.CfruEntity.Recognize(format) is not null)
            return null; // a sealed record that does not read, or a CFRU record (its own engine knows its game)
        if (EntityBytes.Parse(data, format) is not PK3 { ChecksumValid: true } pk || pk.SpeciesInternal == 0)
            return null;
        return new Gen3RomRecord(pk.SpeciesInternal, pk.Nickname, pk.OriginalTrainerName, pk.TID16, pk.SID16, pk.PID, pk.EXP,
            [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE],
            [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE],
            [pk.Move1, pk.Move2, pk.Move3, pk.Move4], [pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP],
            pk.HeldItem, pk.OriginalTrainerFriendship, pk.Ball, pk.AbilityBit ? 1 : 0, pk.IsEgg);
    }
}
