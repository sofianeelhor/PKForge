using PKForge.Domain;
using static PKForge.Engine.BoundlessBlack2.BoundlessBlack2Data;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// Evolving in Boundless Black 2, by the hack's own table (<see cref="BoundlessBlack2Data.Evolutions"/>):
/// Black 2's methods 1-27, and the hack's 32-45 read from what each one evolves (Rockruff by day and at
/// night, friendship 160, Sylveon, the Hisuian forms…). The rules are the official games' in PKForge: a
/// trade is always offered (the player has no second console); any other way when its condition holds,
/// when PKForge can make it hold (raise the level or friendship, give the item, teach the move), or
/// anything in HaX mode. The moves it learns on the way are the hack's: its evolution moves (level 0
/// in its learnsets) and the ones the new species learns at the current level.
/// </summary>
internal sealed partial class BoundlessBlack2EngineSession
{
    private const int Everstone = 229;
    private const int Karrablast = 588;
    private const int ShedinjaWay = 15;

    internal EvolutionPlan PlanEvolution(int box, int slot, bool hax)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var detail = ReadEntity(box, slot);
        if (TryMon(box, slot) is not { LooksValid: true } mon)
            return new EvolutionPlan(0, 0, string.Empty, string.Empty, false, 0, 5, [], [], "This slot is empty.") { Bar = EvolutionBar.Empty };
        var moves = mon.Moves.Where(move => move != 0).Select(_tables.MoveName).ToList();
        if (mon.IsEgg)
            return new EvolutionPlan(detail.Species, detail.Form, detail.SpeciesName, detail.Nickname, mon.IsShiny, detail.Level, 5,
                moves, [], "Eggs have to hatch before they can evolve.") { Bar = EvolutionBar.Egg };
        // Shedinja comes with Ninjask, as in the games: it is not a way of its own.
        var options = _tables.Evolutions(mon.Species, mon.Form).Select((way, id) => (way, id)).Where(entry => entry.way.Method != ShedinjaWay)
            .Select(entry => Describe(mon, entry.way, entry.id, hax)).ToList();
        return new EvolutionPlan(detail.Species, detail.Form, detail.SpeciesName, detail.Nickname, mon.IsShiny, detail.Level, 5,
            moves, options, options.Count == 0 ? $"{detail.SpeciesName} does not evolve in {GameName}." : null, detail.Traits)
        {
            Types = _tables.Types(mon.Species, mon.Form), Nicknamed = mon.IsNicknamed, Ability = AbilityOf(mon),
            Bar = options.Count == 0 ? EvolutionBar.NoEvolution : EvolutionBar.None,
        };
    }

    internal GenerationOutcome Evolve(int box, int slot, EvolutionRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        if (TryMon(box, slot) is not { LooksValid: true, IsEgg: false } original)
            return new GenerationOutcome(false, "Nothing here can evolve.");
        var ways = _tables.Evolutions(original.Species, original.Form);
        if ((uint)request.OptionId >= (uint)ways.Count || ways[request.OptionId].Method == ShedinjaWay)
            return new GenerationOutcome(false, "That evolution is no longer available.");
        RequireWritable();
        var way = ways[request.OptionId];
        var mon = Copy(original);
        var option = Describe(mon, way, request.OptionId, request.Hax);
        Met? met = null;
        if (!option.Available && request.MeetCondition && (met = Meet(mon, way)) is not null)
        {
            mon = met.Prepared;
            option = Describe(mon, way, request.OptionId, request.Hax, met);
        }
        if (!option.Available)
            return new GenerationOutcome(false, option.BlockedReason ?? "That evolution is not possible right now.");

        var before = original.IsNicknamed ? original.Nickname : _tables.SpeciesName(original.Species);
        Become(mon, way);
        var left = LearnMoves(mon, option, request, met?.Taught ?? 0);
        if (IsItemUsed(way) && met is not { BagFree: true }) UseFromBag(way.Parameter);
        // What it was holding before PKForge gave it another, or took it off, goes back into its hand.
        if (met is { ItemBack: > 0 } && mon.HeldItem == 0) mon.HeldItem = met.ItemBack;
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        Register(mon, caught: true);
        var name = _tables.SpeciesName(mon.Species);
        return new GenerationOutcome(true, $"{before} evolved into {name}!"
            + (option.ConsumedItem is { } used ? $" {used} was used up." : string.Empty)
            + (left.Count > 0 && met is not null ? $" There was no room for {string.Join(" and ", left.Select(_tables.MoveName))} beside {_tables.MoveName(met.Taught)}." : string.Empty)
            + (mon.IsNicknamed ? $" It is still called {mon.Nickname}." : string.Empty));
    }

    /// <summary>A copy to work on: the record stays as it was until the evolution is stored.</summary>
    private static BoundlessBlack2Mon Copy(BoundlessBlack2Mon mon) => new(mon.Encrypted());

    /// <summary>The new species and form, the item the evolution takes, the name when it had none of its own.</summary>
    private void Become(BoundlessBlack2Mon mon, Evolution way)
    {
        if (IsHeldItemConsumed(way)) mon.HeldItem = 0;
        ChangeSpecies(mon, way.Species, FormAfter(mon, way));
    }

    /// <summary>The form the table names, else the one it has when the new species has it (Alolan
    /// Graveler, Burmy's cloak), else 0.</summary>
    private int FormAfter(BoundlessBlack2Mon mon, Evolution way) =>
        way.Form >= 0 ? way.Form : mon.Form < _tables.FormCount(way.Species) ? mon.Form : 0;

    private static bool IsHeldItemConsumed(Evolution way) => way.Method is 6 or 19 or 20;

    private static bool IsItemUsed(Evolution way) => way.Method is 8 or 17 or 18 or 41 or 44;

    private EvolutionOption Describe(BoundlessBlack2Mon mon, Evolution way, int id, bool hax, Met? done = null)
    {
        var conditions = Look(mon, way, done is { BagFree: true });
        var available = conditions.Reason is null || hax;
        var requirement = Requirement(mon, way);

        // Not met, but PKForge can meet it: shown as it would happen after the changes, not met until asked.
        if (!available && Meet(mon, way) is { } meet)
        {
            var after = Describe(meet.Prepared, way, id, hax, meet);
            if (after.Available)
                return after with { Requirement = requirement, ConditionMet = false, Available = false, BlockedReason = conditions.Reason,
                    StatsBefore = StatsNow(mon), MeetCondition = string.Join(", ", meet.Steps), Steps = meet.Steps, Needs = conditions.Facts, Ask = Ask(mon, way),
                    ItemBack = meet.ItemBack > 0 ? _tables.ItemName(meet.ItemBack) : null };
        }

        var preview = Copy(mon);
        Become(preview, way);
        var item = IsHeldItemConsumed(way) || IsItemUsed(way) && done is not { BagFree: true } && BagCount(way.Parameter) > 0
            ? _tables.ItemName(way.Parameter) : null;
        var (form, _) = BoundlessBlack2Entity.LookOf(preview);
        var national = _tables.NationalIdOf(way.Species);
        return new EvolutionOption(id, national, Math.Max(0, form), _tables.SpeciesName(way.Species), TriggerOf(way.Method), requirement,
            conditions.Reason is null, available, available ? null : conditions.Reason, item,
            null,
            mon.IsNicknamed ? null : _tables.GameName(way.Species),
            _tables.AbilityName(mon.Ability), _tables.AbilityName(preview.Ability), StatsNow(mon), StatsOf(preview, LevelOf(preview)),
            MoveOffers(mon, way), FormName: PokemonForms.Name(national, Math.Max(0, form)))
        {
            Types = _tables.Types(preview.Species, preview.Form), Ability = AbilityOf(preview), LevelThen = LevelOf(mon),
            MovesThen = MovesOf(mon, done?.Taught ?? 0), Needs = conditions.Facts, Ask = Ask(mon, way),
        };
    }

    private EvolutionAbility AbilityOf(BoundlessBlack2Mon mon)
    {
        var national = _tables.AbilityToNational(mon.Ability);
        return new(national, _tables.AbilityName(mon.Ability), DexFacts.Ability(national) ?? "");
    }

    /// <summary>The moves in their real places, a taught one marked.</summary>
    private List<EvolutionKnownMove> MovesOf(BoundlessBlack2Mon mon, int taught)
    {
        var (moves, ups) = (mon.Moves, mon.PpUps);
        var known = new List<EvolutionKnownMove>(4);
        for (var i = 0; i < 4; i++)
            if (moves[i] != 0)
                known.Add(new(i, _tables.MoveName(moves[i]), FactOf(moves[i]), _tables.MoveBasePp(moves[i]) * (5 + ups[i]) / 5, moves[i] == taught));
        return known;
    }

    /// <summary>The hack's PP; its type, power, accuracy and effect are the reference ones, since its table keeps none.</summary>
    private MoveChoice FactOf(int move)
    {
        var fact = DexFacts.Move(move);
        return new(move, fact?.Type ?? 0, fact?.Category ?? MoveCategory.Status, fact?.Power ?? 0, fact?.Accuracy ?? 0, _tables.MoveBasePp(move), default, fact?.Effect ?? "");
    }

    /// <summary>Evolution moves (level 0 in the new species' learnset) and the moves it learns at the current level.</summary>
    private List<EvolutionMoveOffer> MoveOffers(BoundlessBlack2Mon mon, Evolution way)
    {
        var level = LevelOf(mon);
        var known = mon.Moves;
        var offers = new List<EvolutionMoveOffer>();
        foreach (var (move, at) in _tables.LevelUpMoves(way.Species, FormAfter(mon, way)))
            if ((at == 0 || at == level) && _tables.IsKnownMove(move) && move != 0 && !known.Contains(move) && offers.All(offer => offer.Move != move))
                offers.Add(new EvolutionMoveOffer(move, _tables.MoveName(move), at == 0) { Fact = FactOf(move) });
        return offers;
    }

    /// <summary>
    /// The offered moves asked for, each in its place (or the free ones), at full PP; then no gap before a
    /// filled place, as the games keep them. Not in the place of the move PKForge taught so that it evolves
    /// (<paramref name="taught"/>): that one takes the next free place, or is left. Returns what was left.
    /// </summary>
    private List<int> LearnMoves(BoundlessBlack2Mon mon, EvolutionOption option, EvolutionRequest request, int taught)
    {
        var choices = new List<EvolutionMoveChoice>(request.Moves ?? []);
        var (moves, pp, ups) = (mon.Moves, mon.Pp, mon.PpUps);
        if (request.LearnIntoFreeSlots)
            foreach (var offer in option.Moves.Where(offer => choices.All(choice => choice.Move != offer.Move)))
                if (Enumerable.Range(0, 4).FirstOrDefault(i => moves[i] == 0 && choices.All(choice => choice.Slot != i), -1) is >= 0 and var free)
                    choices.Add(new EvolutionMoveChoice(offer.Move, free));
        var left = new List<int>();
        foreach (var choice in choices)
        {
            if (choice.Slot is < 0 or > 3 || option.Moves.All(offer => offer.Move != choice.Move) || moves.Contains(choice.Move)) continue;
            var slot = taught != 0 && moves[choice.Slot] == taught ? Array.IndexOf(moves, 0) : choice.Slot;
            if (slot < 0) left.Add(choice.Move);
            else (moves[slot], pp[slot], ups[slot]) = (choice.Move, _tables.MoveBasePp(choice.Move), 0);
        }
        var order = Enumerable.Range(0, 4).OrderBy(i => moves[i] == 0).ToArray();
        (mon.Moves, mon.Pp, mon.PpUps) = ([.. order.Select(i => moves[i])], [.. order.Select(i => pp[i])], [.. order.Select(i => ups[i])]);
        return left;
    }

    private int[] StatsNow(BoundlessBlack2Mon mon) => mon.Party ? mon.PartyStats : StatsOf(mon, LevelOf(mon));

    private static EvolutionTrigger TriggerOf(int method) => method switch
    {
        5 => EvolutionTrigger.Trade,
        6 => EvolutionTrigger.TradeHoldingItem,
        7 => EvolutionTrigger.TradeForPartner,
        4 or (>= 9 and <= 14) or 23 or 24 or 32 or 33 or 34 or 35 or 43 or 45 => EvolutionTrigger.LevelUp,
        1 or 2 or 3 or 36 or 37 or 39 => EvolutionTrigger.Friendship,
        8 or 17 or 18 or 41 or 44 => EvolutionTrigger.UseItem,
        19 or 20 => EvolutionTrigger.LevelUpHoldingItem,
        21 => EvolutionTrigger.LevelUpKnowingMove,
        _ => EvolutionTrigger.Special,
    };

    /// <summary>The level a way asks for, 0 when it asks none. Pancham's and Toxel's carry more in the high byte.</summary>
    private static int LevelOfWay(Evolution way) => way.Method switch
    {
        4 or (>= 9 and <= 14) or 23 or 24 or 32 or 33 or 35 or 43 => way.Parameter,
        34 or 45 => way.Parameter & 0xFF,
        _ => 0,
    };

    /// <summary>The friendship a way asks for, 0 when it asks none (Black 2's is 220, the hack's own 160).</summary>
    private static int FriendshipOfWay(Evolution way) => way.Method switch
    {
        1 or 2 or 3 => 220,
        36 or 37 or 39 => way.Parameter,
        _ => 0,
    };

    /// <summary>The requirement in the games' own words.</summary>
    private string Requirement(BoundlessBlack2Mon mon, Evolution way)
    {
        var p = way.Parameter;
        var level = $"Level {LevelOfWay(way)}";
        return way.Method switch
        {
            1 or 39 => "Level up with high friendship",
            2 or 36 => "Level up with high friendship by day",
            3 or 37 => "Level up with high friendship at night",
            4 or 14 => level,
            5 => "Trade",
            6 => $"Trade holding {_tables.ItemName(p)}",
            7 => _tables.NationalIdOf(mon.Species) == Karrablast ? "Trade with Shelmet" : "Trade with Karrablast",
            8 or 44 => $"Use {_tables.ItemName(p)}",
            9 => $"{level} with Attack > Defense",
            10 => $"{level} with Attack = Defense",
            11 => $"{level} with Defense > Attack",
            12 or 13 => $"{level} (personality decides which)",
            16 => "Level up with high Beauty",
            17 => $"Use {_tables.ItemName(p)} (male)",
            18 => $"Use {_tables.ItemName(p)} (female)",
            19 => $"Level up holding {_tables.ItemName(p)} by day",
            20 => $"Level up holding {_tables.ItemName(p)} at night",
            21 => $"Level up knowing {_tables.MoveName(p)}",
            22 => $"Level up with {_tables.SpeciesName(p)} in the party",
            23 => $"{level} (male)",
            24 => $"{level} (female)",
            25 => "Level up at a magnetic field",
            26 => "Level up near a Moss Rock",
            27 => "Level up near an Ice Rock",
            32 => $"{level} by day",
            33 => $"{level} at night",
            34 => $"{level} with a Dark-type in the party",
            35 => $"{level} in the rain",
            38 => $"Level up after walking {p:N0} steps with it",
            41 => $"Use {_tables.ItemName(p)} under a full moon",
            42 => "Level up with high friendship knowing a Fairy move",
            43 => $"{level} at dusk",
            45 => $"{level} (nature decides the form)",
            _ => $"A condition of {GameName}'s own",
        };
    }

    /// <summary>The way's conditions as they stand now. Trades always hold (the partner is simulated); what
    /// PKForge cannot observe (places, weather, time, steps) never does.</summary>
    private EvolutionConditions Look(BoundlessBlack2Mon mon, Evolution way, bool bagFree)
    {
        var p = way.Parameter;
        var trigger = TriggerOf(way.Method);
        var look = new EvolutionConditions();
        if (trigger is EvolutionTrigger.Trade or EvolutionTrigger.TradeHoldingItem or EvolutionTrigger.TradeForPartner)
        {
            look.NoEverstone(mon.HeldItem != Everstone);
            if (way.Method == 6) look.Holding(mon.HeldItem == p, _tables.ItemName(p));
            return look;
        }
        if (way.Method is 17 or 23) look.Gender(mon.Gender, 0);
        if (way.Method is 18 or 24) look.Gender(mon.Gender, 1);
        // The full moon is told, not checked, as the time of day is for friendship and held items.
        if (trigger == EvolutionTrigger.UseItem)
        {
            look.InBag(bagFree || BagCount(p) > 0, _tables.ItemName(p));
            return look;
        }
        if (InTheGame(way) is { } elsewhere) look.OnlyInGame(elsewhere.Kind, elsewhere.Words);
        // Wurmple: the game reads the personality value's high half, mod 10, under 5 or not.
        if (way.Method is 12 or 13) look.Birth((mon.Pid >> 16) % 10 < 5 == (way.Method == 12), "Fixed at birth");
        if (FriendshipOfWay(way) is > 0 and var friendship) look.Friendship(mon.Friendship, friendship);
        if (way.Method is 19 or 20) look.Holding(mon.HeldItem == p, _tables.ItemName(p));
        if (way.Method == 21) look.Knowing(mon.Moves.Contains(p), _tables.MoveName(p));
        var stats = StatsNow(mon);
        if (way.Method is 9 or 10 or 11) look.Balance(stats[1], stats[2], way.Method switch { 9 => 1, 11 => -1, _ => 0 });
        if (LevelOfWay(way) is > 0 and var needed) look.Level(LevelOf(mon) >= needed, LevelOf(mon), needed);
        return look;
    }

    /// <summary>The part of a way only the game can tell, in the words that follow "Level up"; null when PKForge can see all of it.</summary>
    private (EvolutionNeedKind Kind, string Words)? InTheGame(Evolution way) => way.Method switch
    {
        22 => (EvolutionNeedKind.Party, $"with {_tables.SpeciesName(way.Parameter)} along"),
        25 => (EvolutionNeedKind.Place, "at a magnetic field"),
        26 => (EvolutionNeedKind.Place, "near a Moss Rock"),
        27 => (EvolutionNeedKind.Place, "near an Ice Rock"),
        16 => (EvolutionNeedKind.Beauty, "with high Beauty"),
        32 => (EvolutionNeedKind.Time, "by day"),
        33 => (EvolutionNeedKind.Time, "at night"),
        34 => (EvolutionNeedKind.Party, "with a Dark teammate"),
        35 => (EvolutionNeedKind.Time, "in the rain"),
        38 => (EvolutionNeedKind.Other, $"after {way.Parameter:N0} steps"),
        42 => (EvolutionNeedKind.Move, "knowing a Fairy move"),
        43 => (EvolutionNeedKind.Time, "at dusk"),
        45 => (EvolutionNeedKind.Nature, "with the right nature"),
        4 or 14 or (>= 1 and <= 3) or (>= 9 and <= 13) or (>= 19 and <= 21) or 23 or 24 or 36 or 37 or 39 => null,
        _ => (EvolutionNeedKind.Other, "its own way"),
    };

    private EvolutionAsk Ask(BoundlessBlack2Mon mon, Evolution way)
    {
        var p = way.Parameter;
        var elsewhere = InTheGame(way)?.Words ?? "";
        return way.Method switch
        {
            5 => new(EvolutionAskKind.Trade, "Trade"),
            6 => EvolutionAsks.TradeWith(_tables.ItemName(p), _tables.ItemToNational(p)),
            7 => EvolutionAsks.TradeFor(_tables.NationalIdOf(mon.Species) == Karrablast ? "Shelmet" : "Karrablast"),
            8 or 17 or 18 or 41 or 44 => EvolutionAsks.Item(_tables.ItemName(p), way.Method switch { 17 => "males only", 18 => "females only", 41 => "under a full moon", _ => "" },
                _tables.ItemToNational(p), BagCount(p)),
            19 => EvolutionAsks.Holding(_tables.ItemName(p), "by day", _tables.ItemToNational(p)),
            20 => EvolutionAsks.Holding(_tables.ItemName(p), "at night", _tables.ItemToNational(p)),
            21 => EvolutionAsks.Knowing(_tables.MoveName(p)),
            _ => EvolutionAsks.LevelUp(LevelOfWay(way), way.Method switch
            {
                2 or 36 => "by day",
                3 or 37 => "at night",
                9 => "with more Attack",
                10 => "with Attack = Defense",
                11 => "with more Defense",
                23 => "males only",
                24 => "females only",
                _ => elsewhere,
            }),
        };
    }

    /// <param name="Taught">The move taught for it, 0 when none is.</param>
    /// <param name="ItemBack">The item it was holding before another was given or it was taken off; 0 when neither happened.</param>
    private sealed record Met(BoundlessBlack2Mon Prepared, IReadOnlyList<EvolutionStep> Steps, bool BagFree, int Taught, int ItemBack);

    /// <summary>What PKForge changes so the condition holds, the way a player would get there: raise the
    /// level or friendship, give or take off the held item, teach the move, use an item without one in the
    /// bag. Null when that is not enough (gender, personality, stats, places, time).</summary>
    private Met? Meet(BoundlessBlack2Mon mon, Evolution way)
    {
        var p = way.Parameter;
        var prepared = Copy(mon);
        var steps = new List<EvolutionStep>();
        var (bagFree, taught) = (false, 0);
        var trigger = TriggerOf(way.Method);
        if (trigger is EvolutionTrigger.Trade or EvolutionTrigger.TradeHoldingItem or EvolutionTrigger.TradeForPartner)
        {
            var wanted = way.Method == 6 ? p : prepared.HeldItem == Everstone ? 0 : prepared.HeldItem;
            if (wanted != prepared.HeldItem) Give(prepared, wanted, steps);
        }
        else if (trigger == EvolutionTrigger.UseItem)
        {
            if (BagCount(p) == 0)
            {
                bagFree = true;
                steps.Add(new(EvolutionStepKind.FreeItem, Name: _tables.ItemName(p)));
            }
        }
        else
        {
            if (FriendshipOfWay(way) is > 0 and var friendship && prepared.Friendship < friendship)
            {
                prepared.Friendship = friendship;
                steps.Add(new(EvolutionStepKind.Friendship, friendship));
            }
            if (way.Method is 19 or 20 && prepared.HeldItem != p) Give(prepared, p, steps);
            if (way.Method == 21 && !prepared.Moves.Contains(p))
            {
                var (moves, pp, ups) = (prepared.Moves, prepared.Pp, prepared.PpUps);
                var at = Array.IndexOf(moves, 0) is >= 0 and var free ? free : 3;
                var replaced = moves[at];
                (moves[at], pp[at], ups[at]) = (p, _tables.MoveBasePp(p), 0);
                (prepared.Moves, prepared.Pp, prepared.PpUps) = (moves, pp, ups);
                taught = p;
                steps.Add(new(EvolutionStepKind.Teach, Name: _tables.MoveName(p), InPlaceOf: replaced == 0 ? null : _tables.MoveName(replaced)));
            }
            if (LevelOfWay(way) is > 0 and var needed && LevelOf(prepared) < needed)
            {
                prepared.Experience = ExperienceAt(prepared.Species, needed);
                RefreshPartyTail(prepared);
                steps.Add(new(EvolutionStepKind.Level, needed));
            }
        }
        if (steps.Count == 0 || Look(prepared, way, bagFree).Reason is not null) return null;
        return new Met(prepared, steps, bagFree, taught, prepared.HeldItem != mon.HeldItem ? mon.HeldItem : 0);
    }

    private void Give(BoundlessBlack2Mon mon, int item, List<EvolutionStep> steps)
    {
        var old = mon.HeldItem;
        mon.HeldItem = item;
        steps.Add(item == 0 ? new(EvolutionStepKind.TakeItem, Name: _tables.ItemName(old))
            : new(EvolutionStepKind.GiveItem, Name: _tables.ItemName(item), InPlaceOf: old == 0 ? null : _tables.ItemName(old)));
    }

    private int BagCount(int item) =>
        GetBag().SelectMany(pouch => pouch.Items).Where(entry => entry.Id == item).Sum(entry => entry.Count);

    private void UseFromBag(int item)
    {
        foreach (var pouch in GetBag())
            if (pouch.Items.FirstOrDefault(entry => entry.Id == item) is { Count: > 0 } held)
            {
                SetItemCount(pouch.Name, item, held.Count - 1);
                return;
            }
    }
}
