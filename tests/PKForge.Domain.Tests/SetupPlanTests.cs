using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class SetupPlanTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(SetupPlan.Version - 1, true)]
    [InlineData(SetupPlan.Version, false)]
    [InlineData(SetupPlan.Version + 1, false)]
    public void Everyone_goes_through_it_once_a_version(int seen, bool due) => Assert.Equal(due, SetupPlan.Due(seen));

    [Fact]
    public void A_shelf_with_games_is_not_asked_for_emulators()
    {
        Assert.Contains(SetupStep.Link, SetupPlan.Steps(hasGames: false));
        Assert.DoesNotContain(SetupStep.Link, SetupPlan.Steps(hasGames: true));
    }

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 5)]
    public void Forward_goes_through_every_step_and_back_stops_at_the_first_question(bool hasGames, int questions)
    {
        var steps = SetupPlan.Steps(hasGames);
        var seen = new List<SetupStep> { SetupStep.Hello };
        while (seen[^1] != SetupStep.End) seen.Add(SetupPlan.Next(steps, seen[^1]));
        Assert.Equal(steps, seen);

        var back = new List<SetupStep>();
        for (SetupStep? at = SetupStep.End; (at = SetupPlan.Before(steps, at.Value)) is { } step;) back.Add(step);
        Assert.Equal(questions, back.Count);
        Assert.Equal(SetupStep.Play, back[^1]);
        Assert.Equal((questions - 1, questions), SetupPlan.Question(steps, back[0]));
        Assert.Equal((0, questions), SetupPlan.Question(steps, SetupStep.Play));
        Assert.Equal(-1, SetupPlan.Question(steps, SetupStep.Hello).Index);
    }

    [Theory]
    [InlineData(null, false, SetupStep.Hello)]
    [InlineData("", false, SetupStep.Hello)]
    [InlineData("nonsense", false, SetupStep.Hello)]
    [InlineData("99", false, SetupStep.Hello)]
    [InlineData("Colors", false, SetupStep.Colors)]
    [InlineData("Link", false, SetupStep.Link)]
    [InlineData("Link", true, SetupStep.Style)]
    public void It_goes_on_where_it_was_left(string? kept, bool hasGames, SetupStep expected) =>
        Assert.Equal(expected, SetupPlan.Resume(SetupPlan.Steps(hasGames), kept));

    [Fact]
    public void A_link_says_what_it_found()
    {
        Assert.Equal("12 games! Any other one?", SetupPlan.Linked("melonDS", "your .sav folder", 12));
        Assert.Equal("1 game! Any other one?", SetupPlan.Linked("melonDS", "your .sav folder", 1));
        Assert.Equal("No games there. For melonDS, pick your .sav folder.", SetupPlan.Linked("melonDS", "your .sav folder", 0));
        Assert.Equal("No games there. Any other one?", SetupPlan.Linked("One save file", null, 0));
    }
}
