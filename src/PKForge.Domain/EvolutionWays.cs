namespace PKForge.Domain;

/// <summary>One thing a Pokémon can become, and the best way there.</summary>
/// <param name="Others">The ways to the same Pokémon that can't be taken now; the menu only tells of them.</param>
public sealed record EvolutionWay(EvolutionOption Best, IReadOnlyList<EvolutionOption> Others);

/// <summary>A plan's options as the menu lays them out.</summary>
public static class EvolutionWays
{
    /// <summary>
    /// What can be done comes first: what is ready, then what PKForge has to change something for, then
    /// what only HaX does. The tables reach some Pokémon twice (a Leaf Stone, or a Moss Rock): the way
    /// that can't be taken joins the one that can. Two that both can stay two, since they take different things.
    /// </summary>
    public static IReadOnlyList<EvolutionWay> Of(EvolutionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var ways = new List<EvolutionWay>();
        foreach (var option in plan.Options.OrderBy(Rank))
        {
            var known = option.CanGo ? -1 : ways.FindIndex(way => way.Best.Species == option.Species && way.Best.Form == option.Form);
            if (known < 0) ways.Add(new(option, []));
            else ways[known] = ways[known] with { Others = [.. ways[known].Others, option] };
        }
        return ways;
    }

    private static int Rank(EvolutionOption option) => option.Readiness switch
    {
        EvolutionReadiness.Ready or EvolutionReadiness.Trade => 0,
        EvolutionReadiness.MeetFirst => 1,
        EvolutionReadiness.Hax => 2,
        _ => 3,
    };
}

/// <summary>What the menu says of a way in one sentence: what happens on A, or what is left to do.</summary>
public static class EvolutionWords
{
    public static string Told(EvolutionOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return option.Readiness switch
        {
            EvolutionReadiness.Ready => Already(option),
            EvolutionReadiness.Trade => "PKForge does the trade, then it comes home",
            EvolutionReadiness.MeetFirst => Done(option),
            EvolutionReadiness.Hax => "HaX skips what's missing",
            _ => Never(option) ? "" : option.Hint ?? "Evolve it in the game, or turn on HaX mode in Settings",
        };
    }

    /// <summary>Why a menu's "Evolve" can't be chosen; empty when it can.</summary>
    public static string Why(EvolutionBar bar) => bar switch
    {
        EvolutionBar.None => "",
        EvolutionBar.Empty => "Nothing here",
        EvolutionBar.Egg => "It has to hatch first",
        EvolutionBar.NoEvolution => "Not in this game",
        _ => "Not in this hack yet",
    };

    /// <summary>It can't go that way and never will: its gender, its nature or its personality says no.</summary>
    public static bool Never(EvolutionOption option) => option.Needs.Any(need => need is { Met: false, Lasting: true });

    private static string Already(EvolutionOption option) => option.Trigger switch
    {
        EvolutionTrigger.UseItem when option.Ask.InBag > 1 => $"It takes one of the {option.Ask.InBag} in your bag",
        EvolutionTrigger.UseItem => option.Ask.InBag == 1 ? "It takes the last one in your bag" : "",
        EvolutionTrigger.Friendship => "It likes you enough already",
        EvolutionTrigger.LevelUpHoldingItem => $"It's holding the {Short(option.Ask.Name)} already",
        EvolutionTrigger.LevelUpKnowingMove => $"It knows {option.Ask.Name} already",
        EvolutionTrigger.LevelUp => "It's there already",
        _ => "It has all it needs already",
    };

    private static string Done(EvolutionOption option)
    {
        var done = new List<string>();
        if (option.IsTrade && option.Steps.All(step => step.Kind != EvolutionStepKind.TakeItem)) done.Add("does the trade");
        foreach (var step in option.Steps)
            done.Add(step.Kind switch
            {
                EvolutionStepKind.Level => $"raises it to Lv. {step.Value}",
                EvolutionStepKind.Friendship => "raises its friendship",
                EvolutionStepKind.TakeItem => $"takes its {step.Name} off for the trade",
                EvolutionStepKind.Teach => $"teaches it {step.Name}",
                _ => $"gives it the {Short(step.Name)}",
            });
        return "PKForge " + string.Join(" and ", done.Take(2));
    }

    /// <summary>"stone" for a Leaf Stone; a name of one word, or of three, stays whole.</summary>
    public static string Short(string? item) => item?.Split(' ') is [_, var last] ? last.ToLowerInvariant() : item ?? "item";
}
