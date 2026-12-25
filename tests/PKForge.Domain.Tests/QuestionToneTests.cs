using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class QuestionToneTests
{
    [Theory]
    [InlineData("Release Absol? A Bank release can't be undone.", "Release", true)]
    [InlineData("Larvitar leaves your box for good. It may visit your Poképark.", "Release", true)]
    [InlineData("This Pokémon will likely be flagged.", "Send anyway", true)]
    [InlineData("Restore points can undo it.", "Release", false)]
    [InlineData(null, "OK", false)]
    [InlineData("My preset", "Delete", true)]
    [InlineData("3 Pokémon.\n⚠ 1 would become illegal.", "Apply", true)]
    [InlineData("3 Pokémon.\nNone would become illegal.\n1 is already illegal.", "Apply", false)]
    [InlineData("Pikachu left this save after this point (1 now in the Bank) and would come back. If you still have it elsewhere, it would exist twice. Release that copy yourself.", "Restore", true)]
    [InlineData("PKForge can't tell what this restore brings back. A Pokémon you've moved to the Bank or another game since then would exist twice.", "Restore", true)]
    public void OnlyWhatCantBeTakenBackOrIsAdvisedAgainstWarns(string? message, string answer, bool warns) =>
        Assert.Equal(warns, QuestionTone.Warns(message, [answer, "Cancel"]));

    [Fact]
    public void AMessageToReadIsNotAWarning() => Assert.False(QuestionTone.Warns("Dates are lost.", ["OK"]));

    [Theory]
    [InlineData("Cancel", true)]
    [InlineData(null, true)]
    [InlineData("Release", false)]
    public void CancelAndBCallAQuestionOff(string? answer, bool calledOff) =>
        Assert.Equal(calledOff, QuestionTone.CalledOff(answer, ["Release", "Cancel"]));

    [Fact]
    public void DeleteAmongAMenusChoicesIsNotAWarning() => Assert.False(QuestionTone.Warns(null, ["Rename", "Update", "Delete"]));

    [Fact]
    public void LeavingAMenuCallsNothingOff() => Assert.False(QuestionTone.CalledOff(null, ["Summary", "Edit"]));

    [Fact]
    public void TheCancelThatSaysMoreCountsToo() =>
        Assert.True(QuestionTone.CalledOff("Cancel (keep current save)", ["Cancel (keep current save)", "Restore anyway"]));
}
