using PKForge.Domain;

namespace PKForge.Engine;

/// <summary>
/// The conditions of one way, looked at one by one and said the same in every game: each as a line of
/// the menu, and the first one missing as the sentence that refuses the evolution.
/// </summary>
internal sealed class EvolutionConditions
{
    public const string NeedHax = "PKForge can't confirm this condition. Evolve it in-game, or turn on HaX mode.";
    public const string WrongBirth = "Its personality decides a different evolution.";

    private readonly List<EvolutionNeed> _facts = [];

    public IReadOnlyList<EvolutionNeed> Facts => _facts;

    /// <summary>Why it can't go that way now; null when every condition holds.</summary>
    public string? Reason { get; private set; }

    /// <param name="missing">Its title and detail while it is missing.</param>
    /// <param name="there">The same once it holds.</param>
    public void Look(EvolutionNeedKind kind, bool met, (string Title, string Detail) missing, (string Title, string Detail) there, string reason, bool lasting = false)
    {
        var (title, detail) = met ? there : missing;
        _facts.Add(new(kind, title, detail, met, lasting && !met));
        if (!met) Reason ??= reason;
    }

    /// <summary>A place, a time, a count: only the game can tell. <paramref name="words"/> follow "Level up".</summary>
    public void OnlyInGame(EvolutionNeedKind kind, string words) =>
        Look(kind, false, (char.ToUpperInvariant(words[0]) + words[1..], "Only in the game"), default, NeedHax);

    public void NoEverstone(bool met)
    {
        if (!met) Look(EvolutionNeedKind.Everstone, false, ("No Everstone", "It's holding one"), default, "It's holding an Everstone, which stops trade evolution. Take it off first.");
    }

    public void Holding(bool met, string item) =>
        Look(EvolutionNeedKind.Item, met, (item, "It has to hold it"), ("Item", $"Holds {item}"), $"Give it {item} to hold first.");

    public void InBag(bool met, string item) =>
        Look(EvolutionNeedKind.Item, met, (item, "None in your bag"), ("Item", item), $"You need {item} in your bag, or turn on HaX mode.");

    public void Gender(int gender, int wanted) =>
        Look(EvolutionNeedKind.Gender, gender == wanted, (wanted == 0 ? "A male" : "A female", gender switch { 0 => "This one is male", 1 => "This one is female", _ => "It has no gender" }),
            ("Gender", wanted == 0 ? "Male" : "Female"), "This one's gender can't evolve that way.", lasting: true);

    public void Birth(bool met, string other) =>
        Look(EvolutionNeedKind.Birth, met, ("Another one", other), ("Birth", "The right one"), WrongBirth, lasting: true);

    public void Knowing(bool met, string move) =>
        Look(EvolutionNeedKind.Move, met, (move, "It doesn't know it"), ("Knows", move), $"It has to know {move} first.");

    public void Friendship(int now, int wanted) =>
        Look(EvolutionNeedKind.Friendship, now >= wanted, ("More friendship", $"{now} of {wanted}"), ("Friendship", "High enough"), $"Friendship is {now}; it needs {wanted}+ and a level up.");

    /// <param name="sign">Above 0 for more Attack, under 0 for more Defense, 0 for both the same.</param>
    public void Balance(int attack, int defense, int sign)
    {
        var (missing, reason) = sign switch
        {
            > 0 => (("Higher Attack", $"{attack} for {defense} Defense"), "Its Attack has to be higher than its Defense."),
            < 0 => (("Higher Defense", $"{defense} for {attack} Attack"), "Its Defense has to be higher than its Attack."),
            _ => (("Attack = Defense", $"{attack} and {defense}"), "Its Attack and Defense have to be equal."),
        };
        Look(EvolutionNeedKind.Stats, Math.Sign(attack - defense) == sign, missing, ("Stats", "The right ones"), reason);
    }

    /// <param name="wanted">The level asked for; one the Pokémon is at already asks for one more level-up.</param>
    public void Level(bool met, int now, int wanted)
    {
        if (met && wanted <= 1) return;
        var under = wanted > now;
        Look(EvolutionNeedKind.Level, met, (under ? $"Level {wanted}" : "One more level", under ? $"It's at Lv. {now}" : "It has to level up"), ("Level", "High enough"),
            under ? $"It needs to reach level {wanted}." : "It evolves on its next level-up; level it once in-game (or use HaX).");
    }
}

/// <summary>What a way asks for, in its two short lines.</summary>
internal static class EvolutionAsks
{
    public static EvolutionAsk Item(string item, string detail, int id, int inBag) => new(EvolutionAskKind.Item, item, detail, item, id, inBag);

    public static EvolutionAsk TradeWith(string item, int id) => new(EvolutionAskKind.Trade, "Trade", item, item, id);

    public static EvolutionAsk TradeFor(string partner) => new(EvolutionAskKind.Trade, "Trade", $"for a {partner}");

    public static EvolutionAsk Holding(string item, string when, int id) => new(EvolutionAskKind.LevelUp, "Level up", $"holding {item} {when}", item, id);

    public static EvolutionAsk Knowing(string move) => new(EvolutionAskKind.Move, "Level up", $"knowing {move}", move);

    /// <param name="level">Told only when nothing else is asked: a level that is missing has its own line.</param>
    public static EvolutionAsk LevelUp(int level, string rest) =>
        new(EvolutionAskKind.LevelUp, "Level up", rest.Length > 0 ? rest : level > 1 ? $"from Lv. {level}" : "");

    /// <summary>Something only the game can do: here HaX goes past it, and the way says what it skips.</summary>
    public static EvolutionAsk InTheGame(bool battle) => new(battle ? EvolutionAskKind.Battle : EvolutionAskKind.Other, "HaX");
}

/// <summary>The modern number of an evolution item, by its name: each game spells and numbers it its own way.</summary>
internal static class EvolutionItems
{
    private static readonly Lazy<Dictionary<string, int>> Ids = new(() =>
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = PKHeX.Core.GameInfo.GetStrings("en").itemlist;
        for (var id = 1; id < names.Length; id++)
            if (DexFacts.NormalizeName(names[id]) is { Length: > 0 } name) ids.TryAdd(name, id);
        return ids;
    });

    public static int IdOf(string name) => Ids.Value.GetValueOrDefault(DexFacts.NormalizeName(name));
}
