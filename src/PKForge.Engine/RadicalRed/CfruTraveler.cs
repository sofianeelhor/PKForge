using PKHeX.Core;

namespace PKForge.Engine.RadicalRed;

/// <summary>
/// A CFRU Pokémon on its way to an official game. Its PK3 (<see cref="CfruPk3"/>) follows the
/// official route when Generation 3 holds all of it. Anything else used to be refused, or lost
/// its ball and hidden ability, even for a game that has them: a Radical Red Heatran could not go
/// to Platinum. Such a Pokémon is read whole into the newest format, and
/// <see cref="CrossFormatConverter"/> fits that to the game taking it, with its warnings.
/// </summary>
internal static class CfruTraveler
{
    /// <param name="Entity">What the import reads.</param>
    /// <param name="Hack">The hack it comes from when it was read whole, null for a PK3 on the official route.</param>
    /// <param name="Notes">What was left behind already: shown with the conversion's own warnings.</param>
    internal sealed record Reading(PKM Entity, string? Hack, IReadOnlyList<string> Notes);

    /// <summary>Species a hack gives a second id for their female, which is no form elsewhere.</summary>
    private static readonly HashSet<int> FemaleIds =
        [(int)Species.Unfezant, (int)Species.Frillish, (int)Species.Jellicent, (int)Species.Hippopotas, (int)Species.Hippowdon, (int)Species.Pyroar];

    /// <summary>How <paramref name="target"/> reads a record of <paramref name="format"/>'s game, or
    /// null with the reason when no official game has that Pokémon (null too for unreadable bytes).</summary>
    public static Reading? For(byte[] record, string format, SaveFile target, out string? refusal)
    {
        refusal = null;
        var notes = new List<string>();
        if (CfruEntity.ToPk3(record, format, notes) is { } pk3 && (target.Generation <= 3 || notes.Count == 0))
            return new Reading(pk3, null, notes);
        notes.Clear();
        var hack = CfruHack.ByFormat(format)!;
        return Whole(record, hack, target, notes, out refusal) is { } whole ? new Reading(whole, hack.Name, notes) : null;
    }

    private static PK9? Whole(byte[] record, CfruHack hack, SaveFile target, List<string> notes, out string? refusal)
    {
        refusal = null;
        if (record.Length != RadicalRedFormat.PcMonSize) return null;
        var mon = new RadicalRedMon(record.ToArray(), 0, false); // the raw fields only: the ids go through the hack's tables
        if (!mon.LooksValid) return null;
        var national = hack.SpeciesToNational(mon.Species);
        if (national <= 0 || national > (int)Species.MAX_COUNT - 1)
        {
            refusal = $"{hack.SpeciesName(mon.Species)} exists only in {hack.Name}.";
            return null;
        }

        var strings = GameInfo.GetStrings("en");
        var female = FemaleIds.Contains(national) && !hack.IsBase(mon.Species);
        var pk = new PK9
        {
            Species = (ushort)national,
            Form = (byte)FormOf(mon, hack, national, female, strings.specieslist[national], notes),
            PID = mon.Pid,
            EncryptionConstant = mon.Pid,
            ID32 = mon.Otid,
            Nature = (Nature)mon.Nature,
            StatAlignment = (Nature)mon.Nature,
            Gender = (byte)(female ? 1 : hack.GenderOf(mon.Pid, mon.Species)),
            Language = (int)LanguageID.English,
            // It names no official game: the one taking it stands in, which its moves are then read from.
            Version = CrossFormatConverter.OriginIn(target),
            OriginalTrainerName = mon.OriginalTrainerName,
            OriginalTrainerGender = (byte)(mon.MetInfo >> 15 & 1),
            OriginalTrainerFriendship = (byte)mon.Friendship,
            MetLocation = Locations.LinkTrade6,
            MetDate = EncounterDate.GetDateSwitch(),
            Ball = (byte)(mon.DisplayBall > 0 ? mon.DisplayBall : (int)Ball.Poke),
        };
        pk.CurrentLevel = (byte)Math.Clamp(hack.LevelForExperience(mon.Species, mon.Experience), 1, Experience.MaxLevel);
        if (Experience.GetLevel(mon.Experience, pk.PersonalInfo.EXPGrowth) == pk.CurrentLevel) pk.EXP = mon.Experience;
        pk.MetLevel = (byte)Math.Min(mon.MetInfo & 0x7F, pk.CurrentLevel);

        var (a1, a2, hidden) = hack.Abilities(mon.Species);
        var second = !mon.HiddenAbility && (mon.Pid & 1) == 1 && a2 != 0;
        pk.Ability = (ushort)(mon.HiddenAbility && hidden != 0 ? hidden : second ? a2 : a1);
        pk.AbilityNumber = mon.HiddenAbility ? 4 : second ? 2 : 1;

        ReadMoves(mon, hack, pk, notes);
        if (mon.HeldItem != 0)
        {
            var item = hack.ItemToNational(mon.HeldItem);
            if (item > 0 && item <= pk.MaxItemID) pk.HeldItem = item;
            else notes.Add($"Held item {hack.ItemName(mon.HeldItem)} exists only in {hack.Name} and is removed.");
        }

        var (ivs, evs) = (mon.IVs, mon.EVs); // app order: HP, Atk, Def, SpA, SpD, Spe
        pk.SetIVs([ivs[0], ivs[1], ivs[2], ivs[5], ivs[3], ivs[4]]);
        pk.SetEVs([evs[0], evs[1], evs[2], evs[5], evs[3], evs[4]]);

        if (mon.IsEgg) notes.Add("The egg hatches: an egg cannot leave its game.");
        pk.IsNicknamed = !mon.IsEgg && IsNicknamed(mon.Nickname, hack.SpeciesName(mon.Species), national);
        if (pk.IsNicknamed) pk.Nickname = mon.Nickname;
        else pk.ClearNickname();
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return pk;
    }

    /// <summary>True when the Pokémon was given a name: these games write the species name, in their
    /// own spelling and cut at ten letters, as the nickname of one that has none.</summary>
    public static bool IsNicknamed(string nickname, string hackName, int national)
    {
        if (nickname.Length == 0) return false;
        ReadOnlySpan<string> names = [hackName, GameInfo.GetStrings("en").specieslist[national]];
        foreach (var name in names)
            if (nickname.Equals(name.Length > 10 ? name[..10] : name, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static int FormOf(RadicalRedMon mon, CfruHack hack, int national, bool female, string name, List<string> notes)
    {
        if (national == (int)Species.Unown && hack.IsBase(mon.Species)) return EntityPID.GetUnownForm3(mon.Pid);
        if (female || hack.IsBase(mon.Species)) return 0;
        var (form, traits) = CfruForms.Of(hack, mon.Species);
        if (form != 0 && traits == default && !FormInfo.IsBattleOnlyForm((ushort)national, (byte)form, Latest.Generation)) return form;
        notes.Add($"Its {hack.Name} form ({hack.SpeciesName(mon.Species)}) cannot leave that game: it becomes a regular {name}.");
        return 0;
    }

    private static void ReadMoves(RadicalRedMon mon, CfruHack hack, PK9 pk, List<string> notes)
    {
        Span<ushort> moves = stackalloc ushort[4];
        Span<int> ups = stackalloc int[4];
        var stored = mon.Moves;
        var count = 0;
        for (var i = 0; i < stored.Length; i++)
        {
            if (stored[i] == 0) continue;
            var national = hack.MoveToNational(stored[i]);
            if (national <= 0 || national > pk.MaxMoveID)
            {
                notes.Add($"{hack.MoveName(stored[i])} exists only in {hack.Name} and is forgotten.");
                continue;
            }
            moves[count] = (ushort)national;
            ups[count++] = mon.PpBonuses >> (2 * i) & 3;
        }
        pk.SetMoves(moves);
        (pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps) = (ups[0], ups[1], ups[2], ups[3]);
    }
}
