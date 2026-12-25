using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class EvolutionLessonTests
{
    private static MoveChoice Fact(int move, int pp = 20) => new(move, 0, MoveCategory.Physical, 40, 100, pp, default, "");

    private static EvolutionKnownMove Known(int slot, int move, bool taught = false) => new(slot, $"Move {move}", Fact(move), 20, taught);

    private static EvolutionLesson Lesson(IReadOnlyList<EvolutionKnownMove> known, params int[] offers) => new(new EvolutionOption(
        0, 470, 0, "Leafeon", EvolutionTrigger.UseItem, "", true, true, null, null, null, null, "", "", [], [],
        [.. offers.Select(move => new EvolutionMoveOffer(move, $"Move {move}", true) { Fact = Fact(move, 25) })]) { MovesThen = known });

    private static int[] Now(EvolutionLesson lesson) => [.. lesson.Slots.Select(move => move?.Fact.Id ?? 0)];

    [Fact]
    public void WithNothingToLearnThereIsNothingToAsk()
    {
        var lesson = Lesson([Known(0, 1)]);
        Assert.Null(lesson.Asked);
        Assert.Empty(lesson.Choices);
        Assert.False(lesson.Back());
        Assert.Throws<InvalidOperationException>(lesson.Keep);
    }

    [Fact]
    public void TheSecondMoveSeesWhatTheFirstOneTook()
    {
        // One free place for two moves: the first takes it, the second has to make room.
        var lesson = Lesson([Known(0, 1), Known(1, 2), Known(2, 3)], 75, 73);
        Assert.Equal((75, 73), (lesson.Asked!.Move, Assert.Single(lesson.Next).Move));
        Assert.False(lesson.CanLearn(0)); // a free place is left
        Assert.True(lesson.CanLearn(3));
        lesson.Learn(3);
        Assert.Equal(73, lesson.Asked!.Move);
        Assert.Empty(lesson.Next);
        Assert.Equal([1, 2, 3, 75], Now(lesson));
        Assert.Equal(25, lesson.Slots[3]!.MaxPP);
        // It may forget the one it has just learned.
        lesson.Learn(3);
        Assert.Null(lesson.Asked);
        Assert.Equal([new(75, 3), new(73, 3)], lesson.Choices);
    }

    [Fact]
    public void GoingBackUndoesTheAnswerBefore()
    {
        var lesson = Lesson([Known(0, 1), Known(1, 2), Known(2, 3), Known(3, 4)], 75, 73);
        lesson.Learn(1);
        lesson.Keep();
        Assert.Null(lesson.Asked);
        Assert.True(lesson.Back());
        Assert.Equal((73, 75), (lesson.Asked!.Move, lesson.Slots[1]!.Fact.Id));
        Assert.True(lesson.Back());
        Assert.Equal([1, 2, 3, 4], Now(lesson));
        Assert.False(lesson.Back());
        Assert.Empty(lesson.Choices);
    }

    [Fact]
    public void TheMoveItNeedsToEvolveStays()
    {
        var lesson = Lesson([Known(0, 1), Known(1, 2), Known(2, 3), Known(3, 246, taught: true)], 458);
        Assert.Equal([true, true, true, false], Enumerable.Range(0, 4).Select(lesson.CanLearn));
        Assert.Throws<InvalidOperationException>(() => lesson.Learn(3));
    }

    [Fact]
    public void AGapInItsMovesIsTheFreePlace()
    {
        // Only an edited save has one; the places are the real ones, never the position in the list.
        var lesson = Lesson([Known(0, 1), Known(2, 3), Known(3, 4)], 75);
        Assert.Equal([false, true, false, false], Enumerable.Range(0, 4).Select(lesson.CanLearn));
        lesson.Learn(1);
        Assert.Equal([1, 75, 3, 4], Now(lesson));
        Assert.Equal(new EvolutionMoveChoice(75, 1), Assert.Single(lesson.Choices));
    }
}
