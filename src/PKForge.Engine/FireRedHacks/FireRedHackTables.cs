using PKHeX.Core;

namespace PKForge.Engine.FireRedHacks;

/// <summary>
/// What each hack's ids mean, limited to what the real saves prove (FireRedHacks/Data/README.md
/// lists the evidence). Neither hack publishes its tables and its ROM is not read, so:
/// <list type="bullet">
/// <item>Species 1-251 and 277-411 keep FireRed's internal numbering in both hacks (Fire Red
/// Extended: 30 boxed legendaries and starters, Mew in the party; Crystal Advance Redux: the
/// party Chikorita). Fire Red Extended adds the national dex past Deoxys at internal id
/// national + 53 (Turtwig 440 … Enamorus 958), proven by 87 boxed Pokémon of generations 4-8
/// whose default nickname is their species name and whose ids all fit that rule. Its ids past
/// 958 (forms and new Megas) are shown as "Species #N".</item>
/// <item>Moves 1-354 are FireRed's (the level-10 starters' moves in Fire Red Extended, the
/// Chikorita's in Crystal Advance Redux). Fire Red Extended's moves past 354 follow neither the
/// national nor the CFRU order and stay unnamed: the move pickers offer 1-354 only.</item>
/// <item>Crystal Advance Redux's expanded version adds the CFRU's moves past 354 and species of
/// its own order past 411, of which one is proven (602, Hisuian Voltorb). Base stats, types and
/// abilities are vouched for only where FireRed and the newer games agree.</item>
/// <item>Items keep FireRed's ids, except ids the hacks reuse: the slots FireRed leaves unnamed
/// ("???", Fire Red Extended stores item 91 ×999 in its bag) and, in Crystal Advance Redux, the
/// mail block (Orange Mail, id 121, sits in its Key Items pocket). Those are never offered.</item>
/// <item>Growth rates: FireRed's for species 1-411 (every boxed Fire Red Extended Pokémon of
/// that range holds the exact level-10 EXP of its retail rate). Fire Red Extended changed some
/// past 411 (its Arceus and Eternatus hold Fluctuating level-10 EXP, Type: Null Medium Fast),
/// so their level is never written.</item>
/// <item>Base stats, types and abilities are never assumed for Fire Red Extended. A party
/// Pokémon's stats are only recomputed when its stored stats equal FireRed's formula for its
/// species, which proves the data for that Pokémon (both party Pokémon in the samples pass).</item>
/// </list>
/// </summary>
internal sealed class FireRedHackTables
{
    public static readonly FireRedHackTables FireRedExtended = new(FireRedHackGame.FireRedExtended);
    public static readonly FireRedHackTables CrystalAdvanceRedux = new(FireRedHackGame.CrystalAdvanceRedux);

    public static readonly FireRedHackTables CrystalAdvanceReduxExpanded = new(FireRedHackGame.CrystalAdvanceReduxExpanded);

    public static FireRedHackTables For(FireRedHackGame game) => game switch
    {
        FireRedHackGame.FireRedExtended => FireRedExtended,
        FireRedHackGame.CrystalAdvanceReduxExpanded => CrystalAdvanceReduxExpanded,
        _ => CrystalAdvanceRedux,
    };

    /// <summary>Last FireRed move id.</summary>
    private const int RetailMoveMax = 354;
    /// <summary>Highest CFRU move id the expanded Crystal Advance Redux save proves (Baby-Doll
    /// Eyes): later ids are named from the same table but never written.</summary>
    private const int ExpandedMoveMax = 462;
    /// <summary>The expanded Crystal Advance Redux's added species past Sinnoh's that saves show
    /// (Data/README.md): national species and form by stored id.</summary>
    private static readonly Dictionary<int, (Species National, int Form)> CrystalAdded = new()
    {
        [585] = (Species.Sirfetchd, 0),
        [602] = (Species.Voltorb, 1), // Hisui's
        [623] = (Species.Pikachu, 0), // a second one, whose look only the game knows
        [636] = (Species.Lugia, 0),   // XD001, the Shadow Lugia
    };
    /// <summary>Highest retail Gen 3 internal species id.</summary>
    private const int RetailInternalMax = 411;
    private const int ExtendedFirst = 440;
    private const int ExtendedLast = 958;
    /// <summary>Arceus: up to there, both hacks keep the CFRU's order.</summary>
    private const int SinnohLast = 546;
    private const int ExtendedShift = 53;

    private readonly FireRedHackGame _game;
    private readonly Lazy<string[]> _items;

    private FireRedHackTables(FireRedHackGame game)
    {
        _game = game;
        _items = new(BuildItemNames);
    }

    private static GameStrings Strings => GameInfo.GetStrings("en");

    public string GameName => _game == FireRedHackGame.FireRedExtended ? "Fire Red Extended" : "Crystal Advance Redux";

    private bool Expanded => _game == FireRedHackGame.CrystalAdvanceReduxExpanded;

    /// <summary>The national dex number of a stored species id, or 0 when it is not proven.</summary>
    public int NationalOf(int raw)
    {
        if (raw is >= 1 and <= 251 or >= 277 and <= RetailInternalMax)
            return SpeciesConverter.GetNational3((ushort)raw);
        var last = _game == FireRedHackGame.FireRedExtended ? ExtendedLast : Expanded ? SinnohLast : 0;
        if (raw >= ExtendedFirst && raw <= last)
            return raw - ExtendedShift;
        return Expanded && CrystalAdded.TryGetValue(raw, out var added) ? (int)added.National : 0;
    }

    /// <summary>The form behind a stored species id (Hisuian Voltorb has an id of its own; Unown's letter is in its PID), else 0.</summary>
    public int FormOf(int raw, uint pid) =>
        Expanded && CrystalAdded.TryGetValue(raw, out var added) ? added.Form : NationalOf(raw) == (int)Species.Unown ? EntityPID.GetUnownForm3(pid) : 0;

    /// <summary>True when the species' data (growth, base stats) is FireRed's own.</summary>
    public static bool IsRetailSpecies(int raw) => raw is >= 1 and <= 251 or >= 277 and <= RetailInternalMax;

    public string SpeciesName(int raw) =>
        NationalOf(raw) is > 0 and var national ? Strings.specieslist[national] : $"Species #{raw}";

    /// <summary>FireRed's personal data for a retail species, or null when the hack's own data is unknown.</summary>
    public static PersonalInfo3? RetailPersonal(int raw) =>
        IsRetailSpecies(raw) ? PersonalTable.FR[SpeciesConverter.GetNational3((ushort)raw)] : null;

    /// <summary>The same species in the latest games that hold all of FireRed's: what a CFRU hack
    /// may have moved to. Null for an id that is not FireRed's.</summary>
    private static PersonalInfo7? ModernPersonal(int raw) =>
        IsRetailSpecies(raw) ? PersonalTable.USUM[SpeciesConverter.GetNational3((ushort)raw)] : null;

    /// <summary>A species' base stats, when this hack is proven to keep FireRed's. The expanded
    /// Crystal Advance Redux may have taken the newer games' values: a species is only vouched
    /// for where both agree. Fire Red Extended's are never assumed.</summary>
    public PersonalInfo3? ProvenStats(int raw)
    {
        if (_game == FireRedHackGame.FireRedExtended || RetailPersonal(raw) is not { } retail) return null;
        if (!Expanded) return retail;
        var modern = ModernPersonal(raw)!;
        return (retail.HP, retail.ATK, retail.DEF, retail.SPA, retail.SPD, retail.SPE)
            == (modern.HP, modern.ATK, modern.DEF, modern.SPA, modern.SPD, modern.SPE) ? retail : null;
    }

    /// <summary>True when the stats the game gives a boxed Pokémon joining the party can be computed.</summary>
    public bool CanJoinParty(FireRedHackMon mon) => ProvenStats(mon.Species) is not null && Growth(mon.Species) is not null;

    /// <summary>A species' types under the same rule, or null (Togepi may be Fairy now).</summary>
    public int[]? ProvenTypes(int raw)
    {
        if (_game == FireRedHackGame.FireRedExtended || RetailPersonal(raw) is not { } retail) return null;
        return !Expanded || (ModernPersonal(raw)!.Type1, ModernPersonal(raw)!.Type2) == (retail.Type1, retail.Type2)
            ? retail.Type1 == retail.Type2 ? [retail.Type1] : [retail.Type1, retail.Type2] : null;
    }

    /// <summary>The ability behind an ability slot under the same rule, or 0.</summary>
    public int ProvenAbility(int raw, int slot)
    {
        if (_game == FireRedHackGame.FireRedExtended || RetailPersonal(raw) is not { } retail) return 0;
        var ability = retail.GetAbilityAtIndex(slot);
        return !Expanded || ModernPersonal(raw)!.GetAbilityAtIndex(slot) == ability ? ability : 0;
    }

    /// <summary>Growth rate of a species, or null when the hack's rate is not proven.</summary>
    public static byte? Growth(int raw) => RetailPersonal(raw)?.EXPGrowth;

    /// <summary>Level from EXP when the growth rate is proven, else null.</summary>
    public static int? LevelOf(int raw, uint experience) =>
        Growth(raw) is { } growth ? Experience.GetLevel(experience, growth) : null;

    /// <summary>A display level for a species whose rate is unknown: the level whose threshold
    /// the EXP equals in exactly one of the six Gen 3 rates (a Pokémon generated at a level holds
    /// that threshold), else 0, meaning "unknown". Never written.</summary>
    public static int InferredLevel(uint experience)
    {
        var found = 0;
        for (byte growth = 0; growth < 6; growth++)
        for (byte level = 2; level <= 100; level++)
        {
            if (Experience.GetEXP(level, growth) != experience) continue;
            if (found != 0 && found != level) return 0;
            found = level;
        }
        return found;
    }

    public string MoveName(int move) => move switch
    {
        0 => string.Empty,
        <= RetailMoveMax => Strings.movelist[move],
        _ when MoveToNational(move) is > 0 and var national => Strings.movelist[national],
        _ => $"Move #{move}",
    };

    /// <summary>A stored move as the app's national id: FireRed's ids up to 354, the CFRU's past
    /// them in the expanded Crystal Advance Redux, 0 for a move nothing names.</summary>
    public int MoveToNational(int move) =>
        move is > 0 and <= RetailMoveMax ? move : Expanded ? RadicalRed.RadicalRedData.MoveToNational(move) : 0;

    /// <summary>The id this hack stores a national move under, or 0 when it is not proven to have it.</summary>
    public int MoveFromNational(int national) => national switch
    {
        > 0 and <= RetailMoveMax => national,
        > RetailMoveMax when Expanded && RadicalRed.RadicalRedData.MoveFromNational(national) is > 0 and <= ExpandedMoveMax and var stored => stored,
        _ => 0,
    };

    /// <summary>A stored move's base PP, or 0 when it is not proven. The expanded Crystal Advance
    /// Redux uses the current games' values (its Absorb has 25 PP, its Mega Drain 15).</summary>
    public int BasePp(int move) =>
        MoveToNational(move) is not (> 0 and var national) ? 0
        : MoveInfo.GetPP(Expanded ? EntityContext.Gen9 : EntityContext.Gen3, (ushort)national);

    /// <summary>Gen 3 item names indexed by id, with every id this hack may have reused blanked
    /// (an empty name is "no such item" to every picker).</summary>
    public IReadOnlyList<string> ItemNames => _items.Value;

    public bool IsKnownItem(int item) => item == 0 || ((uint)item < (uint)_items.Value.Length && _items.Value[item].Length > 0);

    /// <summary>The PKHeX id of a stored item: 0 for none, -1 for one the hack may have made its own.</summary>
    public int ItemToNational(int item) =>
        item == 0 ? 0 : IsKnownItem(item) && ItemConverter.GetItemFuture3((ushort)item) is > 0 and var national && national != NoSuchItem ? national : -1;

    /// <summary>What <see cref="ItemConverter"/> answers for an id Generation 3 leaves unused.</summary>
    private const int NoSuchItem = 128;

    public string ItemName(int item) => IsKnownItem(item) ? _items.Value[item] : $"Item #{item}";

    private string[] BuildItemNames()
    {
        var names = Strings.GetItemStrings(EntityContext.Gen3, GameVersion.FR).ToArray();
        for (var id = 0; id < names.Length; id++)
        {
            var name = names[id] ?? string.Empty;
            if (name.Contains('?') || (_game != FireRedHackGame.FireRedExtended && id is >= 121 and <= 132))
                name = string.Empty;
            names[id] = name;
        }
        names[0] = string.Empty;
        return names;
    }

    /// <summary>FireRed's Gen 3 stat formula for a retail species, in app order, or null.</summary>
    public static int[]? RetailStats(int raw, int level, IReadOnlyList<int> ivs, IReadOnlyList<int> evs, int nature)
    {
        if (RetailPersonal(raw) is not { } personal)
            return null;
        int[] bases = [personal.HP, personal.ATK, personal.DEF, personal.SPA, personal.SPD, personal.SPE];
        var stats = new int[6];
        stats[0] = bases[0] == 1 ? 1 : (2 * bases[0] + ivs[0] + evs[0] / 4) * level / 100 + level + 10;
        // Nature order in PID % 25: up = nature / 5, down = nature % 5 over Atk, Def, Spe, SpA, SpD.
        int[] natureIndex = [-1, 0, 1, 3, 4, 2]; // app index → nature stat index (Atk 0, Def 1, Spe 2, SpA 3, SpD 4)
        for (var i = 1; i < 6; i++)
        {
            var value = (2 * bases[i] + ivs[i] + evs[i] / 4) * level / 100 + 5;
            var up = nature / 5;
            var down = nature % 5;
            if (up != down)
            {
                if (natureIndex[i] == up) value = value * 110 / 100;
                else if (natureIndex[i] == down) value = value * 90 / 100;
            }
            stats[i] = value;
        }
        return stats;
    }
}
