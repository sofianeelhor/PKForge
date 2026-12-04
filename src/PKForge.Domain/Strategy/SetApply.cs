namespace PKForge.Domain.Strategy;

/// <summary>A change the games themselves allow on a Pokémon you already have.</summary>
public enum ApplyKind
{
    /// <summary>Move Reminder, TMs and tutors.</summary>
    Moves,
    /// <summary>EV training, vitamins and EV-reducing berries.</summary>
    EVs,
    /// <summary>Giving an item.</summary>
    Item,
    /// <summary>A mint: the stats follow another nature (Sword/Shield and Scarlet/Violet).</summary>
    Mint,
    /// <summary>Ability Capsule (regular slots, Gen 6+) or Ability Patch (hidden, Sword/Shield and Scarlet/Violet).</summary>
    Ability,
    /// <summary>Bottle Caps: hyper training raises an IV to 31 in battle (Gen 7+).</summary>
    HyperTraining,
    /// <summary>Tera Shards (Scarlet/Violet).</summary>
    TeraType,
}

/// <summary>One allowed change with its new value(s).</summary>
public sealed record ApplyStep(ApplyKind Kind, string Text,
    IReadOnlyList<int>? Moves = null, IReadOnlyList<int>? EVs = null, string? Item = null, int? Nature = null,
    int? Ability = null, IReadOnlyList<bool>? HyperTrain = null, int? TeraType = null);

/// <summary>What applying a set would do: the allowed steps, what only a new Pokémon could have, and side notes.</summary>
public sealed record ApplyPlan(IReadOnlyList<ApplyStep> Steps, IReadOnlyList<string> NeedsNewPokemon, IReadOnlyList<string> Notes);

/// <summary>
/// The Pokémon a set is applied to, as the open game sees it. Names resolve ids for the texts;
/// <see cref="CanLearn"/> answers whether it can legally know a move in this game (relearner,
/// TM, tutor, an egg move it hatched with); <see cref="ItemInGame"/> whether the game has an item.
/// </summary>
public sealed record ApplyTarget(
    StrategyGame Game,
    int Level,
    IReadOnlyList<int> Moves,
    Func<int, bool> CanLearn,
    int Ability,
    IReadOnlyList<int> AbilitySlots,
    int Nature,
    int? StatNature,
    IReadOnlyList<int> IVs,
    IReadOnlyList<bool> HyperTrained,
    IReadOnlyList<int> EVs,
    TrainingCaps Caps,
    string? Item,
    Func<string, bool> ItemInGame,
    int? TeraType,
    Func<int, string> MoveName,
    Func<int, string> AbilityName,
    Func<int, string> NatureName);

/// <summary>
/// Plans "Apply to this Pokémon": keep who it is (PID, trainer, ball, met data, ribbons) and
/// change only what its own game lets a player change. Anything else is listed as needing a
/// new Pokémon. The engine then applies each step on a copy and keeps only the steps PKHeX's
/// legality check accepts.
/// </summary>
public static class SetApply
{
    public static ApplyPlan Plan(BattleSet set, ApplyTarget target)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(target);
        var steps = new List<ApplyStep>();
        var needsNew = new List<string>();
        var notes = new List<string>();
        var game = target.Game;
        var key = game.Key;

        // Moves: the set's moves it can know, in the set's order, then its own moves in the free places.
        var wanted = set.Moves.Select(m => m.Move).Where(m => m > 0).Distinct().ToList();
        var learnable = wanted.Where(target.CanLearn).ToList();
        foreach (var move in wanted.Except(learnable))
            needsNew.Add($"{target.MoveName(move)}: it cannot learn this move in this game (an egg move it did not hatch with, or a move from another game).");
        if (set.Moves.FirstOrDefault(m => m.Move == SetMove.HiddenPower) is { Type: { } hpType } && learnable.Contains(SetMove.HiddenPower))
            notes.Add($"Hidden Power takes its type from the IVs: the set wants {TypeFacts.Name(hpType)}.");
        if (learnable.Count > 0)
        {
            var moves = learnable.Take(4).ToList();
            foreach (var own in target.Moves.Where(m => m > 0))
                if (moves.Count < 4 && !moves.Contains(own)) moves.Add(own);
            while (moves.Count < 4) moves.Add(0);
            var current = target.Moves.Concat(Enumerable.Repeat(0, 4)).Take(4).ToList();
            if (!moves.Order().SequenceEqual(current.Order()))
                steps.Add(new ApplyStep(ApplyKind.Moves, "Moves: " + string.Join(", ", moves.Where(m => m > 0).Select(target.MoveName)), Moves: moves));
        }

        // EVs.
        if (set.EVs is { Count: 6 } evs && game.Generation >= 3 && game.UsesEVs)
        {
            var capped = evs.Select(e => Math.Clamp(e, 0, target.Caps.EvMax)).ToArray();
            var excess = capped.Sum() - 510;
            for (var i = 5; excess > 0 && i >= 0; i--)
            {
                var cut = Math.Min(capped[i], excess);
                capped[i] -= cut;
                excess -= cut;
            }
            if (!capped.SequenceEqual(target.EVs))
                steps.Add(new ApplyStep(ApplyKind.EVs, "EVs: " + EvText(capped), EVs: capped));
        }
        else if (set.EVs is not null && game.Generation <= 2)
            notes.Add("Game Boy stat experience stays as it is.");

        // Item.
        if (set.Item is { Length: > 0 } item && game.Generation >= 2 && !string.Equals(item, target.Item, StringComparison.OrdinalIgnoreCase))
        {
            if (target.ItemInGame(item)) steps.Add(new ApplyStep(ApplyKind.Item, $"Item: {item}", Item: item));
            else notes.Add($"{item} is not in this game: the item stays.");
        }

        // Nature: a mint where the game has them.
        var statNature = target.StatNature ?? target.Nature;
        if (set.Nature is { } nature && NatureFacts.IsValid(nature) && nature != statNature)
        {
            if (key is "8" or "9")
                steps.Add(new ApplyStep(ApplyKind.Mint, $"{target.NatureName(nature)} Mint: stats follow {target.NatureName(nature)}", Nature: nature));
            else
                needsNew.Add($"Nature {target.NatureName(nature)}: its nature is fixed in this game (mints arrive in Sword and Shield).");
        }

        // Ability: capsule between the regular slots, patch to (or, in Scarlet/Violet, from) the hidden one.
        if (set.Ability is { } ability && ability != target.Ability && game.Generation >= 3)
        {
            var to = IndexOf(target.AbilitySlots, ability);
            var from = IndexOf(target.AbilitySlots, target.Ability);
            var allowed = to switch
            {
                < 0 => false,
                2 => key is "8" or "9",
                _ when from == 2 => key == "9",
                _ => key is "6" or "7" or "8" or "8b" or "9",
            };
            if (allowed)
                steps.Add(new ApplyStep(ApplyKind.Ability, $"Ability: {target.AbilityName(ability)} ({(to == 2 || from == 2 ? "Ability Patch" : "Ability Capsule")})", Ability: ability));
            else if (to < 0)
                needsNew.Add($"Ability {target.AbilityName(ability)}: this Pokémon cannot have it.");
            else
                needsNew.Add($"Ability {target.AbilityName(ability)}: this game cannot switch its ability {(to == 2 || from == 2 ? "to or from the hidden one" : "")}".TrimEnd() + ".");
        }

        // IVs: hyper training can only raise them to 31, and only from Sun and Moon on.
        if (set.IVs is { Count: 6 } ivs && game.Generation >= 3)
        {
            var raise = new bool[6];
            var lower = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                var have = i < target.IVs.Count ? target.IVs[i] : 0;
                var trained = i < target.HyperTrained.Count && target.HyperTrained[i];
                if (ivs[i] >= 31 && have < 31 && !trained) raise[i] = true;
                else if (ivs[i] < 31 && (have > ivs[i] || trained)) lower.Add($"{NatureFacts.StatNames[i]} {ivs[i]}");
            }
            if (raise.Any(r => r))
            {
                var stats = string.Join(", ", Enumerable.Range(0, 6).Where(i => raise[i]).Select(i => NatureFacts.StatNames[i]));
                var minLevel = key == "9" ? 50 : 100;
                if (key is not ("7" or "8" or "9"))
                    needsNew.Add($"IVs of 31 in {stats}: they are fixed in this game (Bottle Caps arrive in Sun and Moon).");
                else if (target.Level < minLevel)
                    notes.Add($"Hyper training ({stats}) needs level {minLevel}: it is level {target.Level}.");
                else
                    steps.Add(new ApplyStep(ApplyKind.HyperTraining, $"Hyper training: {stats}",
                        HyperTrain: [.. Enumerable.Range(0, 6).Select(i => raise[i] || (i < target.HyperTrained.Count && target.HyperTrained[i]))]));
            }
            if (lower.Count > 0)
                needsNew.Add($"IVs {string.Join(", ", lower)}: IVs can only be raised, never lowered.");
        }

        // Tera Type: Tera Shards in Scarlet/Violet.
        if (set.TeraType is { } tera && key == "9" && tera != target.TeraType)
            steps.Add(new ApplyStep(ApplyKind.TeraType, $"Tera Type: {TypeFacts.Name(tera)} (50 Tera Shards)", TeraType: tera));

        return new ApplyPlan(steps, needsNew, notes);
    }

    private static int IndexOf(IReadOnlyList<int> slots, int ability)
    {
        // Two identical regular slots (Lapras: Water Absorb / Shell Armor are distinct, Ditto's are not)
        // count as the first; the hidden slot is index 2.
        for (var i = 0; i < slots.Count; i++) if (slots[i] == ability) return i;
        return -1;
    }

    /// <summary>"252 Atk / 4 Def / 252 Spe".</summary>
    public static string EvText(IReadOnlyList<int> evs)
    {
        ArgumentNullException.ThrowIfNull(evs);
        if (evs.Count == 6 && evs[0] > 0 && evs.All(e => e == evs[0])) return $"{evs[0]} in every stat";
        var parts = Enumerable.Range(0, Math.Min(6, evs.Count)).Where(i => evs[i] > 0).Select(i => $"{evs[i]} {NatureFacts.StatNames[i]}").ToList();
        return parts.Count == 0 ? "none" : string.Join(" / ", parts);
    }
}
