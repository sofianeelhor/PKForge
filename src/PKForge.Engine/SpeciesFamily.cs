using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>One step of a family: who becomes whom, and how in a word or two ("Lv. 20", "Trade").</summary>
public sealed record FamilyStep(int From, int To, string How);

/// <summary>A species' whole family, stage by stage, over every game that has it.</summary>
public sealed record SpeciesFamily(IReadOnlyList<IReadOnlyList<int>> Stages, IReadOnlyList<FamilyStep> Steps)
{
    private static readonly Lazy<(ILookup<int, FamilyStep> From, ILookup<int, FamilyStep> To)> Links = new(Build);

    public static SpeciesFamily Of(int species)
    {
        var (from, to) = Links.Value;
        var root = species;
        for (var i = 0; i < 4 && to[root].FirstOrDefault() is { } step; i++) root = step.From;
        var stages = new List<IReadOnlyList<int>> { new[] { root } };
        var steps = new List<FamilyStep>();
        var known = new HashSet<int> { root };
        while (stages.Count < 4)
        {
            var next = stages[^1].SelectMany(id => from[id]).Where(step => known.Add(step.To)).ToList();
            if (next.Count == 0) break;
            steps.AddRange(next);
            stages.Add([.. next.Select(step => step.To)]);
        }
        return new SpeciesFamily(stages, steps);
    }

    private static (ILookup<int, FamilyStep>, ILookup<int, FamilyStep>) Build()
    {
        var strings = GameInfo.GetStrings("en");
        // The newest game that has the step says how: a stone replaced a few old conditions.
        var steps = new Dictionary<(int From, int To), FamilyStep>();
        foreach (var context in new[] { EntityContext.Gen9, EntityContext.Gen9a, EntityContext.Gen8, EntityContext.Gen8a, EntityContext.Gen8b,
                     EntityContext.Gen7, EntityContext.Gen6, EntityContext.Gen5, EntityContext.Gen4, EntityContext.Gen3 })
        {
            EvolutionTree tree;
            try { tree = EvolutionTree.GetEvolutionTree(context); }
            catch (ArgumentOutOfRangeException) { continue; }
            for (var id = 1; id <= CollectionDex.MaxSpecies; id++)
                for (byte form = 0; form < 4; form++)
                    foreach (var method in tree.Forward.GetForward((ushort)id, form).Span)
                        if (method.Species is > 0 and <= CollectionDex.MaxSpecies && method.Method is not (EvolutionType.None or EvolutionType.Invalid))
                            steps.TryAdd((id, method.Species), new FamilyStep(id, method.Species, How(method, strings)));
        }
        var ordered = steps.Values.OrderBy(step => step.To).ToList();
        return (ordered.ToLookup(step => step.From), ordered.ToLookup(step => step.To));
    }

    private static string How(EvolutionMethod method, GameStrings strings)
    {
        string Item() => method.Argument < strings.itemlist.Length ? strings.itemlist[method.Argument] : "Item";
        return method.Method switch
        {
            EvolutionType.Trade or EvolutionType.TradeShelmetKarrablast => "Trade",
            EvolutionType.TradeHeldItem => Item(),
            EvolutionType.UseItem or EvolutionType.UseItemMale or EvolutionType.UseItemFemale or EvolutionType.UseItemWormhole
                or EvolutionType.UseItemFullMoon or EvolutionType.LevelUpHeldItemDay or EvolutionType.LevelUpHeldItemNight => Item(),
            EvolutionType.LevelUpFriendship or EvolutionType.LevelUpFriendshipMorning or EvolutionType.LevelUpFriendshipNight => "Friendship",
            EvolutionType.LevelUpKnowMove when method.Argument < strings.movelist.Length => strings.movelist[method.Argument],
            _ when method.Level > 1 => $"Lv. {method.Level}",
            _ => "Special",
        };
    }
}

/// <summary>A species' size as the Pokédex says it.</summary>
public static class SpeciesSize
{
    /// <summary>Metres and kilograms; null when no table has them.</summary>
    public static (double Metres, double Kilograms)? Of(int species)
    {
        foreach (var table in new IPersonalTable[] { PersonalTable.SV, PersonalTable.SWSH, PersonalTable.USUM })
        {
            if (species > table.MaxSpeciesID || !table.IsSpeciesInGame((ushort)species)) continue;
            var info = table[(ushort)species, 0];
            if (info is PersonalInfo { Height: > 0, Weight: > 0 } size) return (size.Height / 100.0, size.Weight / 10.0);
        }
        return null;
    }
}
