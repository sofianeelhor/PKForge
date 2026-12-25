using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class EvolutionWaysTests
{
    private static EvolutionOption Option(int id, int species, EvolutionReadiness state, EvolutionTrigger trigger = EvolutionTrigger.LevelUp, int form = 0) => new(
        id, species, form, $"Species {species}", state == EvolutionReadiness.Trade ? EvolutionTrigger.Trade : trigger, "",
        state is EvolutionReadiness.Ready or EvolutionReadiness.Trade, state is not (EvolutionReadiness.MeetFirst or EvolutionReadiness.Blocked),
        null, null, null, null, "", "", [], [], [], state == EvolutionReadiness.MeetFirst ? "Raises it to Lv. 20" : null);

    private static EvolutionPlan Plan(params EvolutionOption[] options) => new(133, 0, "Eevee", "Eevee", false, 20, 8, [], options, null);

    [Fact]
    public void WhatCanBeDoneComesFirst()
    {
        var plan = Plan(Option(0, 700, EvolutionReadiness.Blocked), Option(1, 134, EvolutionReadiness.MeetFirst), Option(2, 196, EvolutionReadiness.Ready),
            Option(3, 135, EvolutionReadiness.MeetFirst), Option(4, 94, EvolutionReadiness.Trade), Option(5, 471, EvolutionReadiness.Hax));
        Assert.Equal([2, 4, 1, 3, 5, 0], EvolutionWays.Of(plan).Select(way => way.Best.Id));
    }

    [Fact]
    public void ABlockedWayJoinsTheOneThatCanBeDone()
    {
        // A Moss Rock, then a Leaf Stone: one Leafeon. Two ways that can both be done stay two.
        var plan = Plan(Option(0, 470, EvolutionReadiness.Blocked), Option(1, 470, EvolutionReadiness.MeetFirst), Option(2, 470, EvolutionReadiness.Ready), Option(3, 470, EvolutionReadiness.Ready, form: 1));
        var ways = EvolutionWays.Of(plan);
        Assert.Equal([2, 3, 1], ways.Select(way => way.Best.Id));
        Assert.Equal(0, Assert.Single(ways[0].Others).Id);
        Assert.Empty(ways[1].Others);
        // With nothing better, the blocked ones still make one.
        Assert.Single(EvolutionWays.Of(Plan(Option(0, 470, EvolutionReadiness.Blocked), Option(1, 470, EvolutionReadiness.Blocked))));
    }

    [Theory]
    [InlineData(EvolutionReadiness.Ready, true)]
    [InlineData(EvolutionReadiness.Trade, true)]
    [InlineData(EvolutionReadiness.MeetFirst, true)]
    [InlineData(EvolutionReadiness.Hax, true)]
    [InlineData(EvolutionReadiness.Blocked, false)]
    public void AWayKnowsHowItStands(EvolutionReadiness state, bool go) =>
        Assert.Equal((state, go), (Option(0, 1, state).Readiness, Option(0, 1, state).CanGo));

    [Fact]
    public void TheSentenceSaysWhatHappens()
    {
        var stone = Option(0, 470, EvolutionReadiness.Ready, EvolutionTrigger.UseItem) with { Ask = new(EvolutionAskKind.Item, "Leaf Stone", Name: "Leaf Stone", InBag: 3) };
        Assert.Equal("It takes one of the 3 in your bag", EvolutionWords.Told(stone));
        Assert.Equal("It takes the last one in your bag", EvolutionWords.Told(stone with { Ask = stone.Ask with { InBag = 1 } }));
        Assert.Equal("It likes you enough already", EvolutionWords.Told(Option(0, 196, EvolutionReadiness.Ready, EvolutionTrigger.Friendship)));
        Assert.Equal("It's holding the stone already",
            EvolutionWords.Told(Option(0, 113, EvolutionReadiness.Ready, EvolutionTrigger.LevelUpHoldingItem) with { Ask = new(EvolutionAskKind.LevelUp, "Level up", Name: "Oval Stone") }));
        Assert.Equal("PKForge does the trade, then it comes home", EvolutionWords.Told(Option(0, 94, EvolutionReadiness.Trade)));
        Assert.Equal("HaX skips what's missing", EvolutionWords.Told(Option(0, 94, EvolutionReadiness.Hax)));
        Assert.Equal("Evolve it in the game, or turn on HaX mode in Settings", EvolutionWords.Told(Option(0, 94, EvolutionReadiness.Blocked)));
        Assert.Equal("The Move Reminder can teach it one", EvolutionWords.Told(Option(0, 700, EvolutionReadiness.Blocked) with { Hint = "The Move Reminder can teach it one" }));
        // Its gender won't change: nothing to do about it.
        Assert.Equal("", EvolutionWords.Told(Option(0, 478, EvolutionReadiness.Blocked) with { Needs = [new(EvolutionNeedKind.Gender, "A female", "This one is male", false, true)] }));
    }

    public static TheoryData<string, EvolutionTrigger, EvolutionStep[]> Done => new()
    {
        { "PKForge gives it the stone", EvolutionTrigger.UseItem, [new(EvolutionStepKind.FreeItem, Name: "Leaf Stone")] },
        { "PKForge does the trade and gives it the rock", EvolutionTrigger.TradeHoldingItem, [new(EvolutionStepKind.GiveItem, Name: "King's Rock")] },
        { "PKForge takes its Everstone off for the trade", EvolutionTrigger.Trade, [new(EvolutionStepKind.TakeItem, Name: "Everstone")] },
        { "PKForge raises it to Lv. 16", EvolutionTrigger.LevelUp, [new(EvolutionStepKind.Level, 16)] },
        { "PKForge raises its friendship", EvolutionTrigger.Friendship, [new(EvolutionStepKind.Friendship, 160)] },
        { "PKForge raises it to Lv. 32 and teaches it Double Hit", EvolutionTrigger.LevelUpKnowingMove, [new(EvolutionStepKind.Level, 32), new(EvolutionStepKind.Teach, Name: "Double Hit")] },
        { "PKForge gives it the Up-Grade", EvolutionTrigger.LevelUpHoldingItem, [new(EvolutionStepKind.GiveItem, Name: "Up-Grade")] },
    };

    [Theory]
    [MemberData(nameof(Done))]
    public void TheSentenceSaysWhatPKForgeDoesFirst(string said, EvolutionTrigger trigger, EvolutionStep[] steps) =>
        Assert.Equal(said, EvolutionWords.Told(Option(0, 1, EvolutionReadiness.MeetFirst, trigger) with { Steps = steps }));

    [Theory]
    [InlineData(EvolutionBar.None, "")]
    [InlineData(EvolutionBar.Egg, "It has to hatch first")]
    [InlineData(EvolutionBar.NoEvolution, "Not in this game")]
    [InlineData(EvolutionBar.Unsupported, "Not in this hack yet")]
    public void AMenuSaysWhyItCantEvolve(EvolutionBar bar, string said) => Assert.Equal(said, EvolutionWords.Why(bar));
}
