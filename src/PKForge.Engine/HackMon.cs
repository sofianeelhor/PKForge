using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>A move of a <see cref="HackMon"/>: its PKHeX id (0 when PKHeX has none) and the hack's name
/// for it, null when PKForge cannot name it.</summary>
internal readonly record struct HackMove(int National, string? Name, int PpUps);

/// <summary>
/// A ROM hack's Pokémon in PKHeX's ids, with the hack's own names for what has none there. Null
/// values are the ones the record does not give up. Stats are in the app's order (HP, Atk, Def, SpA, SpD, Spe).
/// </summary>
internal sealed record HackMon
{
    public required string Game { get; init; }

    /// <summary>The species' name, null when PKForge cannot tell which one the hack's id stands for.</summary>
    public required string? Species { get; init; }
    public required int National { get; init; }
    public int Form { get; init; }
    public SpriteTraits Traits { get; init; }

    /// <summary>The hack's name for a form that is not the base one; empty when it has none.</summary>
    public string FormName { get; init; } = "";

    public required uint Pid { get; init; }
    public required uint TrainerId { get; init; }
    public required int Nature { get; init; }

    /// <summary>Null when the hack's gender ratio is unknown: the official one decides, from the PID.</summary>
    public required int? Gender { get; init; }
    public required bool Shiny { get; init; }
    public required string Nickname { get; init; }

    /// <summary>False when the record itself says it has no nickname.</summary>
    public bool MayBeNicknamed { get; init; } = true;
    public required string TrainerName { get; init; }
    public int TrainerGender { get; init; }
    public int Language { get; init; } = (int)LanguageID.English;
    public int Friendship { get; init; }

    /// <summary>The ball's PKHeX id, 0 for one PKHeX does not have; null when unreadable.</summary>
    public required int? Ball { get; init; }

    /// <summary>Null when it depends on a growth rate only the hack's ROM has.</summary>
    public required int? Level { get; init; }
    public required uint Experience { get; init; }
    public int? MetLevel { get; init; }
    public required bool IsEgg { get; init; }

    /// <summary>0 and 1 for the species' own abilities, 2 for the hidden one; null when unreadable.</summary>
    public required int? AbilitySlot { get; init; }

    /// <summary>The ability's PKHeX id, 0 when PKHeX has none or PKForge does not know it.</summary>
    public int Ability { get; init; }

    /// <summary>The name of an ability only the hack has.</summary>
    public string? OwnAbility { get; init; }

    public required IReadOnlyList<HackMove> Moves { get; init; }

    /// <summary>0 for none, -1 for an item PKHeX does not have.</summary>
    public int HeldItem { get; init; }

    /// <summary>The hack's name for the held item, null when PKForge cannot name it.</summary>
    public string? HeldItemName { get; init; }

    public required IReadOnlyList<int>? Ivs { get; init; }
    public required IReadOnlyList<int>? Evs { get; init; }
    public IReadOnlyList<bool> HyperTrained { get; init; } = [false, false, false, false, false, false];

    /// <summary>The Pokémon read whole into the newest format, for <see cref="CrossFormatConverter"/> to fit to
    /// the game taking it. What only the hack has goes into the notes.</summary>
    public CfruTraveler.Reading? Read(GameVersion origin, out string? refusal)
    {
        refusal = Species is null ? $"PKForge can't tell which Pokémon this is in {Game}, so it can only go back there."
            : National is <= 0 or >= (int)PKHeX.Core.Species.MAX_COUNT ? $"{Species} exists only in {Game}."
            : null;
        if (refusal is not null) return null;
        var notes = new List<string>();
        return new CfruTraveler.Reading(Whole(origin, notes), Game, notes);
    }

    private PK9 Whole(GameVersion origin, List<string> notes)
    {
        var form = Form;
        var lost = FormName.Length > 0 ? form == 0 || Traits.Cosplay
            : form >= Math.Max(1, FormConverter.GetFormList((ushort)National, GameInfo.Strings.types, GameInfo.Strings.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen9).Length);
        if (lost || (form != 0 && FormInfo.IsBattleOnlyForm((ushort)National, (byte)form, Latest.Generation)))
        {
            form = 0;
            notes.Add($"Its {Game} form{(FormName.Length > 0 ? $" ({FormName})" : "")} cannot leave that game: it becomes a regular {Species}.");
        }

        var pk = new PK9
        {
            Species = (ushort)National,
            Form = (byte)form,
            FormArgument = (uint)Traits.FormArgument,
            PID = Pid,
            EncryptionConstant = Pid,
            ID32 = TrainerId,
            Nature = (Nature)Nature,
            StatAlignment = (Nature)Nature,
            Gender = (byte)(Gender ?? GenderOf(Pid, OfficialPersonal(National, form))),
            Language = Language,
            Version = origin,
            OriginalTrainerName = TrainerName,
            OriginalTrainerGender = (byte)TrainerGender,
            OriginalTrainerFriendship = (byte)Friendship,
            MetLocation = Locations.LinkTrade6,
            MetDate = EncounterDate.GetDateSwitch(),
            Ball = (byte)(Ball is > 0 and <= (int)PKHeX.Core.Ball.LAOrigin ? Ball.Value : (int)PKHeX.Core.Ball.Poke),
        };
        if (Ball is null) notes.Add($"PKForge can't tell its ball in {Game}: it becomes a Poké Ball.");
        // A hack may mark its shinies by another bit than the PID, or judge the PID by other odds.
        if (Shiny && !pk.IsShiny) pk.SetShiny();
        else if (!Shiny) ShinySwitch.TurnOff(pk);

        var personal = OfficialPersonal(National, form);
        var level = Level ?? PKHeX.Core.Experience.GetLevel(Experience, personal.EXPGrowth);
        if (Level is null) notes.Add($"PKForge can't tell its level in {Game}: it is read as level {level}.");
        pk.CurrentLevel = (byte)level;
        if (PKHeX.Core.Experience.GetLevel(Experience, pk.PersonalInfo.EXPGrowth) == level) pk.EXP = Experience;
        pk.MetLevel = (byte)Math.Min(MetLevel ?? level, level);

        ReadAbility(pk, personal, notes);
        ReadMoves(pk, notes);
        if (HeldItem > 0 && HeldItem <= pk.MaxItemID) pk.HeldItem = HeldItem;
        else if (HeldItem != 0)
            notes.Add(HeldItemName is null ? $"PKForge can't tell which item it holds in {Game}: it is removed."
                : $"Held item {HeldItemName} exists only in {Game} and is removed.");

        var ivs = Ivs ?? DrawnIvs();
        var evs = Evs ?? [0, 0, 0, 0, 0, 0];
        if (Ivs is null || Evs is null) notes.Add($"PKForge can't read its IVs and EVs in {Game}: it gets random IVs and no EVs.");
        pk.SetIVs([ivs[0], ivs[1], ivs[2], ivs[5], ivs[3], ivs[4]]);
        pk.SetEVs([evs[0], evs[1], evs[2], evs[5], evs[3], evs[4]]);
        (pk.HT_HP, pk.HT_ATK, pk.HT_DEF, pk.HT_SPA, pk.HT_SPD, pk.HT_SPE) =
            (HyperTrained[0], HyperTrained[1], HyperTrained[2], HyperTrained[3], HyperTrained[4], HyperTrained[5]);

        if (IsEgg) notes.Add("The egg hatches: an egg cannot leave its game.");
        pk.IsNicknamed = !IsEgg && MayBeNicknamed && CfruTraveler.IsNicknamed(Nickname, Species!, National);
        if (pk.IsNicknamed) pk.Nickname = Nickname;
        else pk.ClearNickname();
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return pk;
    }

    private void ReadAbility(PK9 pk, PersonalInfo personal, List<string> notes)
    {
        var slot = AbilitySlot is 1 or 2 ? AbilitySlot.Value : 0;
        if (Ability > 0) pk.Ability = (ushort)Ability;
        else
        {
            var official = slot < personal.AbilityCount ? personal.GetAbilityAtIndex(slot) : 0;
            pk.Ability = (ushort)(official != 0 ? official : personal.GetAbilityAtIndex(0));
            var name = GameInfo.GetStrings("en").abilitylist[pk.Ability];
            notes.Add(OwnAbility is not null ? $"{OwnAbility} exists only in {Game}: its ability becomes {name}."
                : $"PKForge can't tell its ability in {Game}: it becomes {name}.");
        }
        pk.AbilityNumber = 1 << slot;
    }

    private void ReadMoves(PK9 pk, List<string> notes)
    {
        Span<ushort> moves = stackalloc ushort[4];
        Span<int> ups = stackalloc int[4];
        var count = 0;
        foreach (var move in Moves)
        {
            if (move.National is <= 0 || move.National > pk.MaxMoveID)
            {
                notes.Add(move.Name is null ? $"PKForge can't name one of its moves in {Game}: it is forgotten."
                    : $"{move.Name} exists only in {Game} and is forgotten.");
                continue;
            }
            moves[count] = (ushort)move.National;
            ups[count++] = Math.Min(move.PpUps, 3);
        }
        pk.SetMoves(moves);
        (pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps) = (ups[0], ups[1], ups[2], ups[3]);
        pk.HealPP();
    }

    /// <summary>IVs drawn from the record itself, so a preview and the transfer it announces give the same ones.</summary>
    private int[] DrawnIvs()
    {
        var random = new Random(unchecked((int)(Pid * 2654435761u ^ TrainerId)));
        return [.. Enumerable.Range(0, 6).Select(_ => random.Next(32))];
    }

    private static int GenderOf(uint pid, PersonalInfo personal) => personal.Gender switch
    {
        PersonalInfo.RatioMagicGenderless => 2,
        PersonalInfo.RatioMagicFemale => 1,
        PersonalInfo.RatioMagicMale => 0,
        var ratio => (pid & 0xFF) < ratio ? 1 : 0,
    };

    /// <summary>What a Pokémon gains from <paramref name="exp"/> and <paramref name="friendship"/>, its EXP never past <paramref name="cap"/>.</summary>
    internal static (uint Exp, int Friendship) Gain(uint current, int friends, uint exp, int friendship, uint cap) =>
        ((uint)Math.Max(0, (long)Math.Min(cap, (ulong)current + exp) - current), Math.Clamp(friendship, 0, 255 - friends));

    /// <summary>The level a growing Pokémon may reach.</summary>
    internal static int LevelCap(Func<int, int>? maxLevel, int level) =>
        Math.Min(PKHeX.Core.Experience.MaxLevel, maxLevel?.Invoke(level) ?? PKHeX.Core.Experience.MaxLevel);

    /// <summary>The species' data in the newest official game that has it.</summary>
    internal static PersonalInfo OfficialPersonal(int national, int form)
    {
        foreach (var table in Tables)
            if (table.IsPresentInGame((ushort)national, (byte)form)) return table.GetFormEntry((ushort)national, (byte)form);
        foreach (var table in Tables)
            if (table.IsPresentInGame((ushort)national, 0)) return table.GetFormEntry((ushort)national, 0);
        return PersonalTable.USUM.GetFormEntry((ushort)national, 0);
    }

    /// <summary>True for a form only Legends: Z-A has: that game has no abilities, so nothing tells the form's.</summary>
    internal static bool OnlyInLegendsZA(int national, int form) => form != 0
        && PersonalTable.ZA.IsPresentInGame((ushort)national, (byte)form)
        && !Tables.Any(table => table != PersonalTable.ZA && table.IsPresentInGame((ushort)national, (byte)form));

    // Legends: Z-A and Let's Go come last: only the newest Megas, and the partner Pikachu and Eevee, are found nowhere before them.
    private static readonly IPersonalTable[] Tables = [PersonalTable.SV, PersonalTable.SWSH, PersonalTable.BDSP, PersonalTable.LA, PersonalTable.USUM, PersonalTable.ZA, PersonalTable.GG];
}
