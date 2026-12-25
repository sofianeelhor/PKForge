using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>What changes for a Pokémon that goes to another game: a kept move is never called lost, a value one
/// game doesn't keep is never made up, and nothing a conversion gives up goes unsaid.</summary>
public sealed class CrossingTests
{
    private static MonSummary Mon(int generation = 5, string? item = "Life Orb", string? ability = "Rough Skin", string? nature = "Jolly",
        int[]? moves = null, bool shiny = false, bool egg = false, string form = "", int formId = 0, string ball = "Dusk Ball", int ballId = 13,
        string nickname = "Titan", string trainer = "Lin", string met = "Route 7", int metId = 7, int[]? ivs = null, int ivMax = 31, int evMax = 252,
        string? tera = null, string[]? ribbons = null, int gender = 0, int level = 72, int version = 21, int tid = 12345) =>
        new(445, formId, "Garchomp", form, nickname, egg, shiny, gender, level, [15, 4], generation, $"PK{generation}",
            trainer, tid, 54321, nature is null ? null : 13, nature, ability is null ? null : 24, ability, null,
            item is null ? 0 : 270, item, null, ballId, ball, 70, null, [],
            [], [], ivs ?? [31, 20, 31, 5, 31, 31], [0, 252, 0, 0, 4, 252], new TrainingCaps(ivMax, evMax),
            null, null, tera, null,
            [.. (moves ?? [89, 200, 14, 444]).Select(id => new SummaryMove(id, $"Move {id}", id % 17, MoveCategory.Physical, 100, 100, 10, 10, 0, ""))],
            [], new MetInfo(metId, met, 50, "2011-04-03", true, egg, 0, "", "", false, version, version == 21 ? "Black" : "Emerald", 2, "English", false, tid, 54321),
            ribbons?.Length ?? 0, 0, ribbons ?? [], true, []);

    private static CrossingLine Line(IReadOnlyList<CrossingLine> lines, CrossingTopic topic) => lines.Single(line => line.Topic == topic);

    [Fact]
    public void AKeptMoveIsKeptWhateverItsPlace()
    {
        // A conversion puts the moves it can keep first: read place by place, the one move
        // that stays would be announced as changed twice.
        var lines = Crossing.Of(Mon(moves: [89, 200, 14, 444]), Mon(moves: [444, 337, 82, 89]));
        var moves = lines.Where(line => line.Topic == CrossingTopic.Move).ToList();
        Assert.Equal([CrossingKind.Kept, CrossingKind.Changed, CrossingKind.Changed, CrossingKind.Kept], moves.Select(line => line.Kind));
        Assert.Equal(("Move 200", "Move 337"), (moves[1].Before, moves[1].After));
        Assert.Equal(("Move 14", "Move 82"), (moves[2].Before, moves[2].After));
        Assert.Equal((200 % 17, 337 % 17), (moves[1].TypeBefore, moves[1].TypeAfter));
    }

    [Fact]
    public void AMoveWithNothingInItsPlaceIsForgottenAndANewOneIsGained()
    {
        var fewer = Crossing.Of(Mon(moves: [89, 200]), Mon(moves: [89]));
        Assert.Contains(new CrossingLine(CrossingTopic.Move, CrossingKind.Lost, "Move 200", "Forgotten", 200 % 17), fewer);
        var more = Crossing.Of(Mon(moves: [89]), Mon(moves: [89, 200]));
        Assert.Contains(new CrossingLine(CrossingTopic.Move, CrossingKind.Gained, "No move", "Move 200", TypeAfter: 200 % 17), more);
    }

    [Fact]
    public void TheSameMoveInAHacksSpellingIsTheSameMove()
    {
        var there = Mon(moves: [9]) with { Moves = [new SummaryMove(900, "ThunderPunch", 12, MoveCategory.Physical, 75, 100, 15, 15, 0, "")] };
        var here = there with { Moves = [there.Moves[0] with { Id = 9, Name = "Thunder Punch" }] };
        Assert.Equal(CrossingKind.Kept, Line(Crossing.Of(here, there), CrossingTopic.Move).Kind);
    }

    [Fact]
    public void AnItemIsReadByItsNameNotItsNumber()
    {
        var renumbered = Mon() with { HeldItem = 31 };
        Assert.Equal(CrossingKind.Kept, Line(Crossing.Of(Mon(), renumbered), CrossingTopic.Item).Kind);
        Assert.Equal(new CrossingLine(CrossingTopic.Item, CrossingKind.Lost, "Life Orb", "Lost for good"),
            Line(Crossing.Of(Mon(), Mon(item: null)), CrossingTopic.Item));
        Assert.DoesNotContain(Crossing.Of(Mon(item: null), Mon(item: null)), line => line.Topic == CrossingTopic.Item);
    }

    [Fact]
    public void WhatAGameDoesNotKeepIsLostOnlyWhenItWasThere()
    {
        var classic = Mon(generation: 2, ability: null, nature: null, ball: "Poké Ball", ballId: 0, met: "#0", metId: 0, ivMax: 15, evMax: 65535, ivs: [15, 10, 15, 2, 2, 15]);
        var back = Crossing.Of(Mon(), classic);
        Assert.Equal("No nature there", Line(back, CrossingTopic.Nature).After);
        Assert.Equal(CrossingKind.Lost, Line(back, CrossingTopic.Ability).Kind);
        Assert.Equal(CrossingKind.Lost, Line(back, CrossingTopic.Ball).Kind);
        Assert.Equal("No place kept", Line(back, CrossingTopic.Met).After);
        Assert.Equal(("IVs", "DVs"), (Line(back, CrossingTopic.Ivs).Before, Line(back, CrossingTopic.Ivs).After));
        var home = Crossing.Of(classic, classic);
        Assert.All(home, line => Assert.Equal(CrossingKind.Kept, line.Kind));
        Assert.DoesNotContain(home, line => line.Topic is CrossingTopic.Nature or CrossingTopic.Ability or CrossingTopic.Met);
        Assert.Equal(CrossingKind.Gained, Line(Crossing.Of(classic, Mon()), CrossingTopic.Nature).Kind);
    }

    [Theory]
    [InlineData("(In-game Trade)")]
    [InlineData("Link trade")]
    [InlineData("a Link Trade")]
    public void EveryGamesWayToWriteATradeReadsTheSame(string place) =>
        Assert.Equal("In a trade", Line(Crossing.Of(Mon(), Mon(met: place, metId: 254)), CrossingTopic.Met).After);

    [Fact]
    public void TheSpeciesNameInCapitalsIsNoNickname()
    {
        Assert.DoesNotContain(Crossing.Of(Mon(nickname: "GARCHOMP"), Mon(nickname: "Garchomp")), line => line.Topic == CrossingTopic.Nickname);
        Assert.Equal("Titanic", Line(Crossing.Of(Mon(nickname: "Titanic Two"), Mon(nickname: "Titanic")), CrossingTopic.Nickname).After);
    }

    [Fact]
    public void AnEggTellsNothingOfWhatIsInIt()
    {
        var hatched = Mon();
        var lines = Crossing.Of(Mon(egg: true, item: null), hatched);
        Assert.Equal(new CrossingLine(CrossingTopic.Egg, CrossingKind.Changed, "Egg", "Hatches"), lines[0]);
        Assert.DoesNotContain(lines, line => line.Topic is CrossingTopic.Move or CrossingTopic.Ability or CrossingTopic.Nature or CrossingTopic.Shiny);
        Assert.Equal([lines[0]], Crossing.Front(lines));
        Assert.Equal("It'll hatch", CrossingWords.Bar("Egg", "Black", lines, true, true, false).First);
    }

    [Fact]
    public void SixPlatesTheItemTheMovesThenTheThingThisGameChanges()
    {
        var lost = Crossing.Front(Crossing.Of(Mon(), Mon(item: null, moves: [89, 337, 14, 82], met: "Link Trade", metId: 30001)));
        Assert.Equal([CrossingTopic.Item, CrossingTopic.Move, CrossingTopic.Move, CrossingTopic.Move, CrossingTopic.Move, CrossingTopic.Met], lost.Select(line => line.Topic));
        var hidden = Crossing.Front(Crossing.Of(Mon(shiny: true), Mon()));
        Assert.Equal(CrossingTopic.Shiny, hidden[^1].Topic);
    }

    [Fact]
    public void TheLeftSideStaysTheSameWhateverTheGame()
    {
        var home = Mon(item: null, moves: [89, 200]);
        var games = new[] { Mon(item: null, moves: [89, 200]), Mon(item: null, moves: [89, 14], ability: "Sand Veil"), Mon(item: null, moves: [89], met: "Poké Transfer") };
        var fronts = games.Select(there => Crossing.Front(Crossing.Of(home, there))).ToList();
        Assert.All(fronts, front => Assert.Equal(fronts[0].Count, front.Count));
        Assert.All(fronts, front => Assert.Equal(fronts[0].Take(5).Select(line => line.Before), front.Take(5).Select(line => line.Before)));
    }

    [Fact]
    public void WhateverIsLostHasAPlate()
    {
        var lines = Crossing.Of(Mon(item: null, moves: [89, 200, 14], tera: "Dragon", ribbons: ["Champion"]), Mon(item: null, moves: [89, 200, 14], ability: "Sand Veil"));
        var front = Crossing.Front(lines);
        Assert.Equal(2, front.Count(line => line.Kind == CrossingKind.Lost));
        Assert.All(lines.Where(line => line.Kind == CrossingKind.Lost), line => Assert.Contains(line, front));
        Assert.Contains(front, line => line.Topic == CrossingTopic.Ability);
        Assert.Equal(("The rest stays", "but it's illegal there."), CrossingWords.Bar("Titan", "Black", lines, true, false, false));
    }

    [Fact]
    public void FewMovesAreFilledWithWhatThePokemonIs()
    {
        var front = Crossing.Front(Crossing.Of(Mon(item: null, moves: [89]), Mon(item: null, moves: [89])));
        Assert.Equal([CrossingTopic.Move, CrossingTopic.Ability, CrossingTopic.Nature, CrossingTopic.Ball, CrossingTopic.Met], front.Select(line => line.Topic));
    }

    [Fact]
    public void NotesAreToldOnceAndNeverDropped()
    {
        string[] notes =
        [
            "Backwards transfer (Gen 5 format → Gen 3): no official route exists, so legality checkers will likely flag this Pokémon even though the game can load it.",
            "Held item Life Orb does not exist in Gen 3 and is removed.",
            "Memories are dropped: Gen 3 does not store them.",
            "Language Korean did not exist in Gen 3: recorded as English.",
            "Only send it back to the hack it came from: in another one its species, moves or item may be something else.",
        ];
        var lines = Crossing.Of(Mon(), Mon(item: null), notes);
        Assert.Single(lines, line => line.Topic == CrossingTopic.Item);
        Assert.Equal([("Memories", "Not kept there"), ("Korean", "English"), ("", notes[^1])],
            lines.Where(line => line.Topic == CrossingTopic.Other).Select(line => (line.Before, line.After)));
        Assert.Equal("One more thing is lost", CrossingWords.Bar("Titan", "Black",
            Crossing.Of(Mon(shiny: true), Mon(item: null), notes), true, true, false).First);
    }

    [Fact]
    public void TheBarSaysWhatStaysAndWhatTheLawThinks()
    {
        var same = Crossing.Of(Mon(), Mon());
        Assert.Equal(("Nothing is lost", "and it stays legal."), CrossingWords.Bar("Titan", "Black", same, true, true, false));
        Assert.Equal(("Nothing is lost", "and it was illegal already."), CrossingWords.Bar("Titan", "Black", same, false, false, false));
        Assert.Equal(("Nothing is lost", "legality unknown."), CrossingWords.Bar("Titan", "Black", same, true, null, false));
        var moves = Crossing.Of(Mon(), Mon(moves: [89, 1, 2, 444]));
        Assert.Equal(("2 moves change", "but it's illegal there."), CrossingWords.Bar("Titan", "Black", moves, true, false, false));
        Assert.Equal(("Titan stays in Black", "with its Life Orb."), CrossingWords.Bar("Titan", "Black", Crossing.Of(Mon(), Mon(item: null)), true, false, true));
        Assert.Equal(("Titan stays in Black", "as it is."), CrossingWords.Bar("Titan", "Black", Crossing.Of(Mon(item: null), Mon(item: null)), true, false, true));
    }

    [Fact]
    public void AListOfGamesSaysTheWorstFirst()
    {
        Assert.Equal("Loses its Life Orb, illegal", CrossingWords.Short(Crossing.Of(Mon(), Mon(item: null)), false, false));
        Assert.Equal("The copy loses its Life Orb", CrossingWords.Short(Crossing.Of(Mon(), Mon(item: null)), true, true));
        Assert.Equal("Loses its Life Orb and 1 more", CrossingWords.Short(Crossing.Of(Mon(shiny: true), Mon(item: null)), null, false));
        Assert.Equal("Nothing lost, but illegal", CrossingWords.Short(Crossing.Of(Mon(), Mon()), false, false));
        Assert.Equal("Nothing lost", CrossingWords.Short(Crossing.Of(Mon(), Mon()), false, false, legalBefore: false));
        Assert.Equal("1 move changes", CrossingWords.Short(Crossing.Of(Mon(), Mon(moves: [89, 200, 14, 5])), true, false));
        Assert.Equal("Takes 5 of 6, 2 lose something", CrossingWords.Group(6, 1, 2, 0));
        Assert.Equal("None of them can go", CrossingWords.Group(6, 6, 0, 0));
        Assert.Equal("Nothing lost", CrossingWords.Group(3, 0, 0, 0));
    }

    [Fact]
    public void WhyItIsIllegalNamesTheFirstReason()
    {
        Assert.Equal("Real games only send forward", CrossingWords.Why(true, false, null));
        LegalityCheck[] checks = [new("Encounter", LegalityJudgement.Valid, []), new("Moves", LegalityJudgement.Invalid, ["Can't know Outrage at level 12."])];
        Assert.Equal("Can't know Outrage at level 12.", CrossingWords.Why(false, false, checks));
        Assert.Equal("PKForge can't check legality in this game.", CrossingWords.Why(false, null, null));
    }

    [Fact]
    public void WhatIsLostIsListedFirst()
    {
        var kinds = Crossing.InOrder(Crossing.Of(Mon(shiny: true), Mon(item: null, moves: [1, 89, 14, 444]))).Select(line => line.Kind).ToList();
        Assert.Equal(kinds.OrderBy(kind => kind switch { CrossingKind.Lost => 0, CrossingKind.Changed => 1, CrossingKind.Gained => 2, _ => 3 }), kinds);
        Assert.Equal(2, kinds.Count(kind => kind == CrossingKind.Lost));
    }

    [Fact]
    public void OneOfSeveralIsToldInTwoLines()
    {
        Assert.Equal(["Loses its Life Orb", "Two new moves"], CrossingWords.Pair(Crossing.Of(Mon(), Mon(item: null, moves: [89, 1, 2, 444])), false));
        Assert.Equal(["Without its Life Orb", "One new move"], CrossingWords.Pair(Crossing.Of(Mon(), Mon(item: null, moves: [89, 1, 14, 444])), true));
        Assert.Equal(["Loses Rough Skin", "Gets Sand Veil"], CrossingWords.Pair(Crossing.Of(Mon(), Mon(ability: "Sand Veil")), false));
        Assert.Equal(["Has Sand Veil", "instead of Rough Skin"], CrossingWords.Pair(Crossing.Of(Mon(), Mon(ability: "Sand Veil")), true));
        Assert.Equal(["Loses Move 14", "Gets Move 5"], CrossingWords.Pair(Crossing.Of(Mon(), Mon(moves: [89, 200, 5, 444])), false));
        Assert.Equal(["Nothing changes"], CrossingWords.Pair(Crossing.Of(Mon(), Mon()), false));

        CrossingLine[] three =
        [
            new(CrossingTopic.Item, CrossingKind.Lost, "Life Orb", "Lost for good"), new(CrossingTopic.Other, CrossingKind.Lost, "15 ribbons", "Not kept there"),
            new(CrossingTopic.Other, CrossingKind.Lost, "Memories", "Not kept there"), new(CrossingTopic.Move, CrossingKind.Changed, "Scald", "Surf"),
        ];
        Assert.Equal(["Loses its Life Orb", "and 2 more things"], CrossingWords.Pair(three, false));
        Assert.Equal(["Loses its Life Orb", "and 15 ribbons"], CrossingWords.Pair([.. three.Take(2)], false));
        Assert.Equal(["Loses 3 things"], CrossingWords.Pair(three, false, single: true));
        Assert.Equal(["Without its Life Orb"], CrossingWords.Pair([.. three.Take(1)], true, single: true));
    }

    [Theory]
    [InlineData("(None)")]
    [InlineData("------")]
    [InlineData("")]
    public void APlaceNoGameWroteDownIsNotOneThatGetsLost(string blank)
    {
        Assert.DoesNotContain(Crossing.Of(Mon(met: blank), Mon(met: "")), line => line.Topic == CrossingTopic.Met);
        Assert.Equal(CrossingKind.Gained, Line(Crossing.Of(Mon(met: blank), Mon(met: "Route 7")), CrossingTopic.Met).Kind);
    }

    [Fact]
    public void TheGameBoyGamesNameNoGameToComeFrom()
    {
        var crystal = Mon(generation: 2, ivMax: 15, evMax: 65535, version: 41);
        Assert.Equal(new CrossingLine(CrossingTopic.Origin, CrossingKind.Gained, "No game yet", "From Black"), Line(Crossing.Of(crystal, Mon()), CrossingTopic.Origin));
        Assert.DoesNotContain(Crossing.Of(crystal, crystal with { Met = crystal.Met! with { Version = 35, VersionName = "RBY" } }), line => line.Topic == CrossingTopic.Origin);
        Assert.Equal(("Stat Exp", "EVs"), Line(Crossing.Of(crystal, Mon()), CrossingTopic.Evs) is var line ? (line.Before, line.After) : default);
    }
}
