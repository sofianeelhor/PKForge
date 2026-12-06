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
    private const string NeedHax = "PKForge can't confirm this condition. Evolve it in-game, or turn on HaX mode.";

    internal EvolutionPlan PlanEvolution(int box, int slot, bool hax)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var detail = ReadEntity(box, slot);
        if (TryMon(box, slot) is not { LooksValid: true } mon)
            return new EvolutionPlan(0, 0, string.Empty, string.Empty, false, 0, 5, [], [], "This slot is empty.");
        var moves = mon.Moves.Where(move => move != 0).Select(_tables.MoveName).ToList();
        if (mon.IsEgg)
            return new EvolutionPlan(detail.Species, detail.Form, detail.SpeciesName, detail.Nickname, mon.IsShiny, detail.Level, 5,
                moves, [], "Eggs have to hatch before they can evolve.");
        // Shedinja comes with Ninjask, as in the games: it is not a way of its own.
        var options = _tables.Evolutions(mon.Species, mon.Form).Select((way, id) => (way, id)).Where(entry => entry.way.Method != ShedinjaWay)
            .Select(entry => Describe(mon, entry.way, entry.id, hax)).ToList();
        return new EvolutionPlan(detail.Species, detail.Form, detail.SpeciesName, detail.Nickname, mon.IsShiny, detail.Level, 5,
            moves, options, options.Count == 0 ? $"{detail.SpeciesName} does not evolve in {GameName}." : null);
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
        var bagFree = false;
        if (!option.Available && request.MeetCondition && Meet(mon, way) is { } met)
        {
            (mon, bagFree) = (met.Prepared, met.BagFree);
            option = Describe(mon, way, request.OptionId, request.Hax, bagFree);
        }
        if (!option.Available)
            return new GenerationOutcome(false, option.BlockedReason ?? "That evolution is not possible right now.");

        var before = original.IsNicknamed ? original.Nickname : _tables.SpeciesName(original.Species);
        Become(mon, way);
        LearnMoves(mon, option, request);
        if (way.Method is 8 or 17 or 18 or 41 or 44 && !bagFree)
            UseFromBag(way.Parameter);
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        Register(mon, caught: true);
        var name = _tables.SpeciesName(mon.Species);
        return new GenerationOutcome(true, $"{before} evolved into {name}!"
            + (option.ConsumedItem is { } used ? $" {used} was used up." : string.Empty)
            + (mon.IsNicknamed ? $" It is still called {mon.Nickname}." : string.Empty));
    }

    /// <summary>A copy to work on: the record stays as it was until the evolution is stored.</summary>
    private static BoundlessBlack2Mon Copy(BoundlessBlack2Mon mon) => new(mon.Encrypted());

    /// <summary>The new species and form, the item the evolution takes, the name when it had none of its own.</summary>
    private void Become(BoundlessBlack2Mon mon, Evolution way)
    {
        if (way.Method is 6 or 19 or 20) mon.HeldItem = 0;
        ChangeSpecies(mon, way.Species, FormAfter(mon, way));
    }

    /// <summary>The form the table names, else the one it has when the new species has it (Alolan
    /// Graveler, Burmy's cloak), else 0.</summary>
    private int FormAfter(BoundlessBlack2Mon mon, Evolution way) =>
        way.Form >= 0 ? way.Form : mon.Form < _tables.FormCount(way.Species) ? mon.Form : 0;

    private EvolutionOption Describe(BoundlessBlack2Mon mon, Evolution way, int id, bool hax, bool bagFree = false)
    {
        var trigger = TriggerOf(way.Method);
        var trade = trigger is EvolutionTrigger.Trade or EvolutionTrigger.TradeHoldingItem or EvolutionTrigger.TradeForPartner;
        var unmet = Unmet(mon, way, bagFree);
        var available = unmet is null || hax;
        var requirement = Requirement(mon, way);

        // Not met, but PKForge can meet it: shown as it would happen after the changes, not met until asked.
        if (!available && Meet(mon, way) is { } meet)
        {
            var after = Describe(meet.Prepared, way, id, hax, meet.BagFree);
            if (after.Available)
                return after with { Requirement = requirement, ConditionMet = false, Available = false, BlockedReason = unmet,
                    StatsBefore = StatsNow(mon), MeetCondition = meet.Description };
        }

        var preview = Copy(mon);
        Become(preview, way);
        var item = way.Method is 6 or 19 or 20 ? _tables.ItemName(way.Parameter)
            : way.Method is 8 or 17 or 18 or 41 or 44 && !bagFree ? _tables.ItemName(way.Parameter) : null;
        var (form, _) = BoundlessBlack2Entity.LookOf(preview);
        return new EvolutionOption(id, _tables.NationalIdOf(way.Species), Math.Max(0, form), _tables.SpeciesName(way.Species), trigger, requirement,
            unmet is null, available, available ? null : unmet, item,
            null,
            mon.IsNicknamed ? null : _tables.GameName(way.Species),
            _tables.AbilityName(mon.Ability), _tables.AbilityName(preview.Ability), StatsNow(mon), StatsOf(preview, LevelOf(preview)),
            MoveOffers(mon, way));
    }

    /// <summary>Evolution moves (level 0 in the new species' learnset) and the moves it learns at the current level.</summary>
    private List<EvolutionMoveOffer> MoveOffers(BoundlessBlack2Mon mon, Evolution way)
    {
        var level = LevelOf(mon);
        var known = mon.Moves;
        var offers = new List<EvolutionMoveOffer>();
        foreach (var (move, at) in _tables.LevelUpMoves(way.Species, FormAfter(mon, way)))
            if ((at == 0 || at == level) && _tables.IsKnownMove(move) && move != 0 && !known.Contains(move) && offers.All(offer => offer.Move != move))
                offers.Add(new EvolutionMoveOffer(move, _tables.MoveName(move), at == 0));
        return offers;
    }

    /// <summary>The offered moves asked for, each in its slot (or the free slots), at full PP; then no gap
    /// before a filled slot, as the games keep them.</summary>
    private void LearnMoves(BoundlessBlack2Mon mon, EvolutionOption option, EvolutionRequest request)
    {
        var choices = new List<EvolutionMoveChoice>(request.Moves ?? []);
        var (moves, pp, ups) = (mon.Moves, mon.Pp, mon.PpUps);
        if (request.LearnIntoFreeSlots)
            foreach (var offer in option.Moves.Where(offer => choices.All(choice => choice.Move != offer.Move)))
                if (Enumerable.Range(0, 4).FirstOrDefault(i => moves[i] == 0 && choices.All(choice => choice.Slot != i), -1) is >= 0 and var free)
                    choices.Add(new EvolutionMoveChoice(offer.Move, free));
        var learned = false;
        foreach (var choice in choices)
        {
            if (choice.Slot is < 0 or > 3 || option.Moves.All(offer => offer.Move != choice.Move) || moves.Contains(choice.Move)) continue;
            (moves[choice.Slot], pp[choice.Slot], ups[choice.Slot]) = (choice.Move, _tables.MoveBasePp(choice.Move), 0);
            learned = true;
        }
        if (!learned) return;
        var order = Enumerable.Range(0, 4).OrderBy(i => moves[i] == 0).ToArray();
        (mon.Moves, mon.Pp, mon.PpUps) = ([.. order.Select(i => moves[i])], [.. order.Select(i => pp[i])], [.. order.Select(i => ups[i])]);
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

    /// <summary>Why the way's condition does not hold now, or null when it does. Trades always hold (the
    /// partner is simulated); what PKForge cannot observe (places, weather, time, steps) never does.</summary>
    private string? Unmet(BoundlessBlack2Mon mon, Evolution way, bool bagFree)
    {
        var p = way.Parameter;
        var trigger = TriggerOf(way.Method);
        if (trigger is EvolutionTrigger.Trade or EvolutionTrigger.TradeHoldingItem or EvolutionTrigger.TradeForPartner)
        {
            if (mon.HeldItem == Everstone) return "It's holding an Everstone, which stops trade evolution. Take it off first.";
            return way.Method == 6 && mon.HeldItem != p ? $"Give it {_tables.ItemName(p)} to hold first." : null;
        }
        if (way.Method is 17 && mon.Gender != 0 || way.Method is 18 && mon.Gender != 1
            || way.Method is 23 && mon.Gender != 0 || way.Method is 24 && mon.Gender != 1)
            return "This one's gender can't evolve that way.";
        if (trigger == EvolutionTrigger.UseItem)
            return bagFree || BagCount(p) > 0 ? null : $"You need {_tables.ItemName(p)} in your bag, or turn on HaX mode.";
        if (FriendshipOfWay(way) is > 0 and var friendship && mon.Friendship < friendship)
            return $"Friendship is {mon.Friendship}; it needs {friendship}+ and a level up.";
        if (way.Method is 19 or 20 && mon.HeldItem != p)
            return $"Give it {_tables.ItemName(p)} to hold first.";
        if (way.Method == 21 && !mon.Moves.Contains(p))
            return $"It has to know {_tables.MoveName(p)} first.";
        // The time of day is not checked for friendship and held items, as for the official games.
        if (way.Method is not (1 or 2 or 3 or 4 or 9 or 10 or 11 or 12 or 13 or 14 or 19 or 20 or 21 or 23 or 24 or 36 or 37 or 39))
            return NeedHax; // a place, the time for a level, the weather, the party, the steps, a Fairy move
        var stats = StatsNow(mon);
        if (way.Method == 9 && stats[1] <= stats[2]) return "Its Attack has to be higher than its Defense.";
        if (way.Method == 11 && stats[2] <= stats[1]) return "Its Defense has to be higher than its Attack.";
        if (way.Method == 10 && stats[1] != stats[2]) return "Its Attack and Defense have to be equal.";
        // Wurmple: the game reads the personality value's high half, mod 10, under 5 or not.
        if (way.Method is 12 or 13 && (mon.Pid >> 16) % 10 < 5 != (way.Method == 12))
            return "Its personality decides a different evolution.";
        var needed = LevelOfWay(way);
        var current = LevelOf(mon);
        return current < needed ? $"It needs to reach level {needed}." : null;
    }

    private sealed record Met(BoundlessBlack2Mon Prepared, string Description, bool BagFree);

    /// <summary>What PKForge changes so the condition holds, the way a player would get there: raise the
    /// level or friendship, give or take off the held item, teach the move, use an item without one in the
    /// bag. Null when that is not enough (gender, personality, stats, places, time).</summary>
    private Met? Meet(BoundlessBlack2Mon mon, Evolution way)
    {
        var p = way.Parameter;
        var prepared = Copy(mon);
        var steps = new List<string>();
        var bagFree = false;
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
                steps.Add($"Uses {_tables.ItemName(p)} without taking one from your bag");
            }
        }
        else
        {
            if (FriendshipOfWay(way) is > 0 and var friendship && prepared.Friendship < friendship)
            {
                prepared.Friendship = friendship;
                steps.Add($"Raises friendship to {friendship}");
            }
            if (way.Method is 19 or 20 && prepared.HeldItem != p) Give(prepared, p, steps);
            if (way.Method == 21 && !prepared.Moves.Contains(p))
            {
                var moves = prepared.Moves;
                var at = Array.IndexOf(moves, 0) is >= 0 and var free ? free : 3;
                var replaced = moves[at];
                var wanted = new int?[4];
                wanted[at] = p;
                SetMoves(prepared, wanted);
                steps.Add(replaced == 0 ? $"Teaches it {_tables.MoveName(p)}" : $"Teaches it {_tables.MoveName(p)} in place of {_tables.MoveName(replaced)}");
            }
            if (LevelOfWay(way) is > 0 and var needed && LevelOf(prepared) < needed)
            {
                prepared.Experience = ExperienceAt(prepared.Species, needed);
                RefreshPartyTail(prepared);
                steps.Add($"Raises it to Lv. {needed}");
            }
        }
        if (steps.Count == 0 || Unmet(prepared, way, bagFree) is not null) return null;
        return new Met(prepared, string.Join(", ", steps), bagFree);
    }

    private void Give(BoundlessBlack2Mon mon, int item, List<string> steps)
    {
        var old = mon.HeldItem;
        mon.HeldItem = item;
        steps.Add(item == 0 ? $"Takes off its {_tables.ItemName(old)}"
            : old == 0 ? $"Gives it {_tables.ItemName(item)} to hold"
            : $"Gives it {_tables.ItemName(item)} to hold instead of {_tables.ItemName(old)}");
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
