using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class HallHistoryTests
{
    private static HallOfFameMember Mon(ushort species, int? level) =>
        new(0, species, $"#{species}", level, null, null, null, null, null, null, null, null, null, null, null, []);

    private static HallOfFameTeam Team(int index, int? clear, params (ushort Species, int? Level)[] members) =>
        new(index, index == 0 ? "First clear" : $"Clear #{clear}", [.. members.Select(m => Mon(m.Species, m.Level))], null, clear);

    private static HallOfFameInfo Info(int slots, bool numbers, params HallOfFameTeam[] teams) => new(6,
        new HallOfFameCapabilities(slots, 6, 12, true, true, true, true, true, true, numbers, numbers, false, true, true), teams, null);

    [Fact]
    public void APokemonIsFollowedFromVictoryToVictory()
    {
        var history = new HallHistory([Team(0, 1, (260, 54), (282, 52)), Team(1, 2, (282, 60)), Team(2, 3, (260, 70), (282, 71))]);
        var swampert = history.RunnerOf(0, 0);
        Assert.Equal([54, null, 70], Enumerable.Range(0, 3).Select(i => history.LevelOf(swampert, i)));
        Assert.Equal(2, history.TimesOf(swampert));
        Assert.Equal((0, 2), (history.FirstOf(swampert), history.LastOf(swampert)));
        // It skips the victory it was not at, and stays put past the ends.
        Assert.Equal(2, history.Another(swampert, 0, 1));
        Assert.Equal(2, history.Another(swampert, 2, 1));
        Assert.Equal(-1, history.MemberOf(1, swampert));
        Assert.Equal(1, history.MemberOf(2, history.RunnerOf(1, 0)));
    }

    [Fact]
    public void TwoOfAKindAreTwoPokemon()
    {
        var history = new HallHistory([Team(0, 1, (25, 40), (25, 55)), Team(1, 2, (25, 41))]);
        Assert.Equal(2, history.Runners.Count);
        Assert.Equal(55, history.LevelOf(history.RunnerOf(0, 1), 0));
        Assert.False(history.Took(history.RunnerOf(0, 1), 1));
    }

    [Fact]
    public void AGameWithoutLevelsStillSaysWhoWasThere()
    {
        var history = new HallHistory([Team(0, null, (724, null)), Team(1, null, (724, null))]);
        Assert.True(history.Took(history.RunnerOf(0, 0), 1));
        Assert.Null(history.LevelOf(history.RunnerOf(0, 0), 1));
        Assert.Equal("", history.Lost);
    }

    [Theory]
    [InlineData(2, "")]
    [InlineData(3, "2 not kept")]
    [InlineData(9, "2 to 8 not kept")]
    public void VictoriesTheGameDroppedAreSaid(int second, string lost) =>
        Assert.Equal(lost, new HallHistory([Team(0, 1, (1, 5)), Team(1, second, (1, 6))]).Lost);

    [Fact]
    public void TitlesReadAsWords()
    {
        var history = new HallHistory([Team(0, 1, (1, 5)), Team(1, 12, (1, 6))]);
        Assert.Equal(["First clear", "Clear 12"], [history.TitleOf(0), history.TitleOf(1)]);
    }

    [Fact]
    public void WhatThePartyWouldEnterAs()
    {
        Assert.Equal(("First clear", "dated today"), HallHistory.Entering(Info(16, true)));
        Assert.Equal(("Clear 13", "dated today"), HallHistory.Entering(Info(16, true, Team(0, 1, (1, 5)), Team(1, 12, (1, 6)))));
        Assert.Equal(("Clear 13", "dated today; Clear 12 makes room"), HallHistory.Entering(Info(2, true, Team(0, 1, (1, 5)), Team(1, 12, (1, 6)))));
        Assert.Equal(("Team 3", ""), HallHistory.Entering(Info(50, false, Team(0, null, (1, 5)), Team(1, null, (1, 6)))));
        Assert.Equal(("Team 2", "the oldest team makes room"), HallHistory.Entering(Info(2, false, Team(0, null, (1, 5)), Team(1, null, (1, 6)))));
    }
}
