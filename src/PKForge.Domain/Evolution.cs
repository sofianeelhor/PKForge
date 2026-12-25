namespace PKForge.Domain;

/// <summary>How an evolution is triggered, grouped the way the evolution menu explains it.</summary>
public enum EvolutionTrigger
{
    /// <summary>Plain link trade (Machoke, Kadabra, Haunter, Graveler, ...).</summary>
    Trade,
    /// <summary>Link trade while holding an item, which the trade consumes (Onix + Metal Coat).</summary>
    TradeHoldingItem,
    /// <summary>Karrablast and Shelmet evolve only when traded for one another.</summary>
    TradeForPartner,
    /// <summary>Reaching a level.</summary>
    LevelUp,
    /// <summary>Leveling up with high friendship (optionally by day / at night).</summary>
    Friendship,
    /// <summary>Using an item from the bag on it (evolution stones and similar).</summary>
    UseItem,
    /// <summary>Leveling up while holding an item, which is consumed (Razor Fang, Oval Stone...).</summary>
    LevelUpHoldingItem,
    /// <summary>Leveling up knowing a move.</summary>
    LevelUpKnowingMove,
    /// <summary>Anything tied to a place, weather, a teammate, battle counters and so on.</summary>
    Special,
}

/// <summary>A move the new species learns on evolving (evolution moves and moves at its current level).</summary>
public sealed record EvolutionMoveOffer(int Move, string Name, bool EvolutionMove)
{
    /// <summary>Its numbers and effect in this game.</summary>
    public MoveChoice? Fact { get; init; }
}

/// <summary>A move it knows when the question is asked: after what PKForge changes first.</summary>
/// <param name="Slot">Its real place, 0 to 3.</param>
/// <param name="MaxPP">With its PP Ups: what forgetting it loses.</param>
/// <param name="JustTaught">PKForge teaches it for this evolution: it can't be the one to forget.</param>
public sealed record EvolutionKnownMove(int Slot, string Name, MoveChoice Fact, int MaxPP, bool JustTaught = false);

/// <summary>An ability as the menu tells it.</summary>
/// <param name="Id">PKHeX's; 0 when a ROM hack made it up.</param>
public sealed record EvolutionAbility(int Id, string Name, string Effect);

/// <summary>What a way is about, for its picture.</summary>
public enum EvolutionAskKind { LevelUp, Item, Trade, Move, Battle, Other }

/// <summary>What a way asks for, in two parts.</summary>
/// <param name="Headline">"Leaf Stone", "Level up", "Trade".</param>
/// <param name="Detail">"by day", "from Lv. 37", "King's Rock"; empty when there is nothing to add.</param>
/// <param name="Name">The item or the move it takes.</param>
/// <param name="ItemId">PKHeX's modern id, for the item's picture; 0 when there is none.</param>
/// <param name="InBag">How many of the item the bag has; 0 without a bag.</param>
public sealed record EvolutionAsk(EvolutionAskKind Kind, string Headline, string Detail = "", string? Name = null, int ItemId = 0, int InBag = 0);

public enum EvolutionStepKind { Level, Friendship, GiveItem, TakeItem, Teach, FreeItem }

/// <summary>One thing PKForge changes first so that a way's condition holds.</summary>
/// <param name="InPlaceOf">The move or the held item that makes room.</param>
public sealed record EvolutionStep(EvolutionStepKind Kind, int Value = 0, string? Name = null, string? InPlaceOf = null)
{
    public override string ToString() => Kind switch
    {
        EvolutionStepKind.Level => $"Raises it to Lv. {Value}",
        EvolutionStepKind.Friendship => $"Raises friendship to {Value}",
        EvolutionStepKind.GiveItem => $"Gives it {Name} to hold" + (InPlaceOf is null ? "" : $" instead of {InPlaceOf}"),
        EvolutionStepKind.TakeItem => $"Takes off its {Name}",
        EvolutionStepKind.Teach => $"Teaches it {Name}" + (InPlaceOf is null ? "" : $" in place of {InPlaceOf}"),
        _ => $"Uses {Name} without taking one from your bag",
    };
}

public enum EvolutionNeedKind { Level, Friendship, Affection, Item, Everstone, Move, Gender, Stats, Nature, Birth, Beauty, Place, Time, Party, Battle, Other }

/// <summary>One condition of a way, and how it stands.</summary>
/// <param name="Title">What is missing ("A Fairy move"), or what is there ("Friendship").</param>
/// <param name="Detail">How it stands: "It knows none", "High enough".</param>
/// <param name="Lasting">Nothing will change it: its gender, its nature, its personality.</param>
public sealed record EvolutionNeed(EvolutionNeedKind Kind, string Title, string Detail, bool Met, bool Lasting = false);

/// <summary>How a way stands.</summary>
public enum EvolutionReadiness
{
    /// <summary>The game's requirement is met.</summary>
    Ready,
    /// <summary>A trade: PKForge performs it, so it is always ready.</summary>
    Trade,
    /// <summary>Not met, but PKForge can meet it legally first.</summary>
    MeetFirst,
    /// <summary>Not met; HaX evolves it anyway.</summary>
    Hax,
    /// <summary>Not possible right now.</summary>
    Blocked,
}

/// <summary>Teach <paramref name="Move"/> in <paramref name="Slot"/> (0-3); the slot's old move is forgotten.</summary>
public sealed record EvolutionMoveChoice(int Move, int Slot);

/// <summary>One evolution the selected Pokémon has in its own game, with everything the menu shows.</summary>
/// <param name="Id">Stable index to pass back in <see cref="EvolutionRequest"/>.</param>
/// <param name="Requirement">What the game asks for, e.g. "Trade holding Metal Coat".</param>
/// <param name="ConditionMet">True when the requirement is satisfied (always for trades) - offered without HaX.</param>
/// <param name="BlockedReason">Why the evolution cannot happen right now; null when <see cref="Available"/>.</param>
/// <param name="ConsumedItem">The held item, or the one of the bag, that evolving uses up; null when none is.</param>
/// <param name="HandlerNote">How the trade is recorded on the Pokémon (Gen 6+ handling trainer), or null.</param>
/// <param name="NewNickname">The species name it takes, in its own language; null when it keeps a nickname.</param>
/// <param name="StatsBefore">H/A/B/C/D/S now.</param>
/// <param name="StatsAfter">H/A/B/C/D/S after evolving.</param>
/// <param name="MeetCondition">When the requirement is not met but PKForge can meet it legally
/// (raise the level or friendship, give the held item, teach the move...), what it would
/// change, e.g. "Raises it to Lv. 36"; evolving that way needs <see cref="EvolutionRequest.MeetCondition"/>.</param>
public sealed record EvolutionOption(
    int Id,
    int Species,
    int Form,
    string SpeciesName,
    EvolutionTrigger Trigger,
    string Requirement,
    bool ConditionMet,
    bool Available,
    string? BlockedReason,
    string? ConsumedItem,
    string? HandlerNote,
    string? NewNickname,
    string AbilityBefore,
    string AbilityAfter,
    IReadOnlyList<int> StatsBefore,
    IReadOnlyList<int> StatsAfter,
    IReadOnlyList<EvolutionMoveOffer> Moves,
    string? MeetCondition = null,
    string? FormName = null)
{
    /// <summary>The species with the form it takes: "Raichu (Alolan)".</summary>
    public string Called => FormName is { Length: > 0 } form ? $"{SpeciesName} ({form})" : SpeciesName;

    public bool IsTrade => Trigger is EvolutionTrigger.Trade or EvolutionTrigger.TradeHoldingItem or EvolutionTrigger.TradeForPartner;

    /// <summary>The evolved form's types, 0 to 17.</summary>
    public IReadOnlyList<int> Types { get; init; } = [];
    /// <summary>Null in the games before abilities.</summary>
    public EvolutionAbility? Ability { get; init; }
    /// <summary>Its level once PKForge has changed what it must.</summary>
    public int LevelThen { get; init; }
    /// <summary>The moves it knows by then; the places missing here are free.</summary>
    public IReadOnlyList<EvolutionKnownMove> MovesThen { get; init; } = [];
    public EvolutionAsk Ask { get; init; } = new(EvolutionAskKind.Other, "");
    /// <summary>What <see cref="MeetCondition"/> says, one by one; empty without it.</summary>
    public IReadOnlyList<EvolutionStep> Steps { get; init; } = [];
    /// <summary>Every condition of the way as it stands before PKForge changes anything.</summary>
    public IReadOnlyList<EvolutionNeed> Needs { get; init; } = [];
    /// <summary>The link partner the trade records on it; null when there is no trade, or one is recorded already.</summary>
    public string? Trainer { get; init; }
    /// <summary>The item it was holding before PKForge gave it another or took it off, and holds again afterwards.</summary>
    public string? ItemBack { get; init; }
    /// <summary>How the player gets the one move that is missing, when its game has a way.</summary>
    public string? Hint { get; init; }

    public EvolutionReadiness Readiness => this switch
    {
        { Available: false, MeetCondition: not null } => EvolutionReadiness.MeetFirst,
        { Available: false } => EvolutionReadiness.Blocked,
        { IsTrade: true } => EvolutionReadiness.Trade,
        { ConditionMet: false } => EvolutionReadiness.Hax,
        _ => EvolutionReadiness.Ready,
    };

    public bool CanGo => Readiness != EvolutionReadiness.Blocked;
}

/// <summary>Why nothing here can evolve.</summary>
public enum EvolutionBar { None, Empty, Egg, NoEvolution, Unsupported }

/// <summary>The evolution menu's model: the Pokémon as it is now and every way it can evolve.</summary>
/// <param name="Unavailable">Set when this save/slot cannot evolve anything (romhack, egg, no evolutions).</param>
public sealed record EvolutionPlan(
    int Species,
    int Form,
    string SpeciesName,
    string Nickname,
    bool Shiny,
    int Level,
    int Generation,
    IReadOnlyList<string> CurrentMoves,
    IReadOnlyList<EvolutionOption> Options,
    string? Unavailable,
    SpriteTraits Traits = default)
{
    /// <summary>Its types now, 0 to 17.</summary>
    public IReadOnlyList<int> Types { get; init; } = [];
    /// <summary>It has a name of its own, whatever language its species' name is in.</summary>
    public bool Nicknamed { get; init; }
    public EvolutionAbility? Ability { get; init; }
    /// <summary>Set with <see cref="Unavailable"/>: which of the reasons it is.</summary>
    public EvolutionBar Bar { get; init; }

    /// <summary>What it is called: its nickname, or its species.</summary>
    public string Called => Nicknamed && Nickname.Length > 0 ? Nickname : SpeciesName;

    /// <summary>The Pokémon in another species or form: its colours and its gender stay.</summary>
    public SpriteLook Look(int species, int form) => new(species, form, Shiny, Traits);
}

/// <param name="OptionId">The <see cref="EvolutionOption.Id"/> chosen in the menu.</param>
/// <param name="Moves">Moves to teach on evolving; null or empty learns nothing (a move goes into a free slot on its own when <see cref="LearnIntoFreeSlots"/>).</param>
/// <param name="Hax">HaX mode: requirements that are not met are ignored.</param>
/// <param name="TradePartnerName">Gen 6+: the link partner recorded as handling trainer for an untraded Pokémon.</param>
/// <param name="MeetCondition">Make the changes in <see cref="EvolutionOption.MeetCondition"/> first, then evolve.</param>
public sealed record EvolutionRequest(
    int OptionId,
    IReadOnlyList<EvolutionMoveChoice>? Moves = null,
    bool Hax = false,
    string? TradePartnerName = null,
    bool LearnIntoFreeSlots = false,
    bool MeetCondition = false);

/// <summary>Lists and performs in-game-faithful evolutions for a stored Pokémon.</summary>
public interface IEvolutionService
{
    EvolutionPlan Plan(ISaveEngineSession session, int box, int slot, bool hax);

    /// <summary>Evolves in place; the caller commits the session through its guarded write path.</summary>
    GenerationOutcome Evolve(ISaveEngineSession session, int box, int slot, EvolutionRequest request);
}
