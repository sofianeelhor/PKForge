namespace PKForge.Domain;

/// <summary>A party Pokémon's lasting status condition.</summary>
public enum PartyStatus { None, Sleep, Poison, Toxic, Burn, Freeze, Paralysis }

/// <summary>
/// The stored status condition, per format, after PKHeX's StatusCondition / StatusType:
/// through Gen 4 a bitfield (sleep turns in bits 0-2, then poison, burn, freeze, paralysis,
/// bad poison); from Gen 5 on a single id (1 paralysis, 2 sleep, 3 freeze, 4 burn, 5 poison),
/// so a Gen 5 burn (4) is not "sleep, 4 turns".
/// </summary>
public static class PartyStatusCodec
{
    /// <summary>Sleep turns written when a Gen 1-4 Pokémon is put to sleep without a count.</summary>
    public const int DefaultSleepTurns = 3;

    public static PartyStatus Decode(int raw, int format)
    {
        if (format >= 5)
            return (raw & 0xFF) switch
            {
                1 => PartyStatus.Paralysis,
                2 => PartyStatus.Sleep,
                3 => PartyStatus.Freeze,
                4 => PartyStatus.Burn,
                5 => PartyStatus.Poison,
                _ => PartyStatus.None,
            };
        // Same precedence as PKHeX's GetStatusType: sleep, paralysis, burn, poison, freeze.
        if ((raw & 0x07) != 0) return PartyStatus.Sleep;
        if ((raw & 0x40) != 0) return PartyStatus.Paralysis;
        if ((raw & 0x10) != 0) return PartyStatus.Burn;
        if ((raw & 0x80) != 0) return PartyStatus.Toxic;
        if ((raw & 0x08) != 0) return PartyStatus.Poison;
        if ((raw & 0x20) != 0) return PartyStatus.Freeze;
        return PartyStatus.None;
    }

    /// <summary>The raw value for <paramref name="status"/>, keeping any bits above the low byte
    /// of <paramref name="previous"/> (as PKHeX's editor does). Gen 5+ has no stored toxic:
    /// it is written as plain poison.</summary>
    public static int Encode(PartyStatus status, int format, int previous = 0, int sleepTurns = DefaultSleepTurns)
    {
        int low = format >= 5
            ? status switch
            {
                PartyStatus.Paralysis => 1,
                PartyStatus.Sleep => 2,
                PartyStatus.Freeze => 3,
                PartyStatus.Burn => 4,
                PartyStatus.Poison or PartyStatus.Toxic => 5,
                _ => 0,
            }
            : status switch
            {
                PartyStatus.Sleep => Math.Clamp(sleepTurns, 1, 7),
                PartyStatus.Poison => 0x08,
                PartyStatus.Burn => 0x10,
                PartyStatus.Freeze => 0x20,
                PartyStatus.Paralysis => 0x40,
                PartyStatus.Toxic => format >= 3 ? 0x80 : 0x08,
                _ => 0,
            };
        return (previous & ~0xFF) | low;
    }
}
