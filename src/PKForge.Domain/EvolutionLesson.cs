namespace PKForge.Domain;

/// <summary>
/// The moves a Pokémon is offered as it evolves, one question at a time: each is learned in a place or
/// left, and the next one sees what the answers before it made of the four places.
/// </summary>
public sealed class EvolutionLesson
{
    private readonly IReadOnlyList<EvolutionMoveOffer> _offers;
    private readonly EvolutionKnownMove?[] _now = new EvolutionKnownMove?[4];
    // One per question answered: the choice (null when it was left) and what stood in the place before.
    private readonly List<(EvolutionMoveChoice? Choice, EvolutionKnownMove? Before)> _answers = [];

    public EvolutionLesson(EvolutionOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        _offers = option.Moves;
        foreach (var move in option.MovesThen) _now[move.Slot] = move;
    }

    /// <summary>The move in question; null once each has its answer.</summary>
    public EvolutionMoveOffer? Asked => _answers.Count < _offers.Count ? _offers[_answers.Count] : null;

    /// <summary>The ones asked about after it.</summary>
    public IReadOnlyList<EvolutionMoveOffer> Next => [.. _offers.Skip(_answers.Count + 1)];

    /// <summary>The four places as they are by now; null is a free one.</summary>
    public IReadOnlyList<EvolutionKnownMove?> Slots => _now;

    public bool Full => _now.All(move => move is not null);

    /// <summary>A free place is taken as it is; with none left, a move makes room, but not one the evolution needs.</summary>
    public bool CanLearn(int slot) => slot is >= 0 and < 4 && Asked is not null
        && (_now[slot] is { } known ? Full && !known.JustTaught : slot == Array.IndexOf(_now, null));

    /// <summary>It goes without this one.</summary>
    public void Keep()
    {
        if (Asked is null) throw new InvalidOperationException("Every move has its answer.");
        _answers.Add((null, null));
    }

    public void Learn(int slot)
    {
        if (!CanLearn(slot) || Asked is not { } offer) throw new InvalidOperationException("That place can't take the move.");
        _answers.Add((new(offer.Move, slot), _now[slot]));
        _now[slot] = new(slot, offer.Name, offer.Fact ?? new(offer.Move, 0, MoveCategory.Status, 0, 0, 0, default, ""), offer.Fact?.PP ?? 0);
    }

    /// <summary>Back to the question before, its answer undone; false at the first one.</summary>
    public bool Back()
    {
        if (_answers.Count == 0) return false;
        var (choice, before) = _answers[^1];
        _answers.RemoveAt(_answers.Count - 1);
        if (choice is not null) _now[choice.Slot] = before;
        return true;
    }

    public IReadOnlyList<EvolutionMoveChoice> Choices => [.. _answers.Select(answer => answer.Choice).OfType<EvolutionMoveChoice>()];
}
