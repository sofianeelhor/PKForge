using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The side-by-side comparison: which fields, which differ, which side is higher,
/// and a dash (never an invented value) for whatever a format does not store.</summary>
public sealed class MonComparisonTests
{
    internal static MonSummary Mon(int generation = 8, int level = 50, string? nature = "Adamant", int? natureId = 3,
        IReadOnlyList<int>? ivs = null, IReadOnlyList<int>? evs = null, IReadOnlyList<int>? stats = null,
        TrainingCaps? caps = null, bool? legal = true, int ribbons = 2, int ball = 4, string ballName = "Poké Ball",
        IReadOnlyList<int>? moves = null, int heldItem = 0, string? heldItemName = null, MetInfo? met = null) =>
        new(445, 0, "Garchomp", "", "", false, false, 0, level, [16, 5], generation, $"PK{generation}",
            "Sof", 12345, 54321, natureId, nature, generation >= 3 ? 24 : null, generation >= 3 ? "Rough Skin" : null, null,
            heldItem, heldItemName, null, ball, ballName, 70, null, [],
            stats ?? [183, 182, 115, 90, 105, 122], [108, 130, 95, 80, 85, 102],
            ivs ?? [31, 31, 31, 31, 31, 31], evs ?? [0, 252, 0, 0, 4, 252], caps ?? new TrainingCaps(31, 252),
            null, null, null, null,
            [.. (moves ?? [89, 200]).Select(id => new SummaryMove(id, $"Move{id}", 0, MoveCategory.Physical, 100, 100, 10, 10, 0, ""))],
            [], met, ribbons, 0, [], legal, []);

    private static MonComparison Compare(MonSummary a, MonSummary b) => MonComparison.Build(a, "Save", b, "Bank");

    private static CompareRow Row(MonComparison c, string section, string label) =>
        c.Sections.Single(s => s.Title == section).Rows.Single(r => r.Label == label);

    private static CompareBar Bar(MonComparison c, string section, string label) =>
        c.Sections.Single(s => s.Title == section).Bars.Single(b => b.Label == label);

    [Fact]
    public void ListsEverySectionInOrder()
    {
        var c = Compare(Mon(), Mon());
        Assert.Equal(["Profile", "IVs", "EVs", "Stats", "Base", "Moves", "Origin"], c.Sections.Select(s => s.Title));
        Assert.Equal(Enum.GetValues<ComparePage>(), c.Sections.Select(s => s.Page));
        Assert.All(c.Sections.Skip(1).Take(4), s => Assert.Equal(["HP", "Atk", "Def", "SpA", "SpD", "Spe", "Total"], s.Bars.Select(b => b.Label)));
        Assert.Equal(0, c.Differences);
        Assert.Equal("Save", c.Left.Where);
        Assert.Equal("Bank", c.Right.Where);
    }

    [Fact]
    public void TheHigherSideWinsEachStat()
    {
        var c = Compare(Mon(level: 60, stats: [200, 150, 115, 90, 105, 122]), Mon(level: 50));
        Assert.Equal(CompareEdge.Left, Row(c, "Profile", "Level").Edge);
        Assert.Equal(CompareEdge.Left, Bar(c, "Stats", "HP").Edge);
        Assert.Equal(CompareEdge.Right, Bar(c, "Stats", "Atk").Edge);
        Assert.Equal(CompareEdge.Same, Bar(c, "Stats", "Def").Edge);
        Assert.Equal(CompareEdge.Same, Bar(c, "Base", "Total").Edge);
        // Final stats share one scale, so neither bar is full and the higher is longer.
        var hp = Bar(c, "Stats", "HP");
        Assert.Equal(hp.LeftMax, hp.RightMax);
        Assert.True(hp.LeftFraction > hp.RightFraction && hp.LeftFraction < 1f);
    }

    [Fact]
    public void TextFieldsDifferWithoutAWinner()
    {
        var c = Compare(Mon(nature: "Jolly"), Mon(nature: "Adamant"));
        Assert.Equal(CompareEdge.Differs, Row(c, "Profile", "Nature").Edge);
        Assert.True(Row(c, "Profile", "Nature").Differs);
        Assert.Equal(CompareEdge.Same, Row(c, "Profile", "Ability").Edge);
    }

    [Fact]
    public void ASharedMoveInAnotherSlotIsNotADifference()
    {
        var c = Compare(Mon(moves: [89, 200]), Mon(moves: [200, 89]));
        Assert.All(c.Sections.Single(s => s.Title == "Moves").Rows, r => Assert.Equal(CompareEdge.Same, r.Edge));
        var d = Compare(Mon(moves: [89, 200, 14]), Mon(moves: [89, 200]));
        Assert.Equal(CompareEdge.Differs, Row(d, "Moves", "Move 3").Edge);
        Assert.Equal(MonComparison.Missing, Row(d, "Moves", "Move 3").Right);
        Assert.Equal(MonComparison.Missing, Row(d, "Moves", "Move 4").Left);
    }

    [Fact]
    public void WhatAFormatDoesNotStoreIsADashNeverAGuess()
    {
        var gen1 = Mon(generation: 1, nature: null, natureId: null, caps: new TrainingCaps(15, 65535), ball: 0, legal: null, ribbons: 0,
            ivs: [15, 15, 15, 15, 15, 15], evs: [0, 0, 0, 0, 0, 0]);
        var c = Compare(gen1, Mon(heldItem: 1, heldItemName: "Master Ball"));
        Assert.Equal(MonComparison.Missing, Row(c, "Profile", "Nature").Left);
        Assert.Equal(CompareEdge.None, Row(c, "Profile", "Nature").Edge);
        Assert.Equal(MonComparison.Missing, Row(c, "Profile", "Ability").Left);
        Assert.Equal(MonComparison.Missing, Row(c, "Profile", "Item").Left);
        Assert.Equal("Master Ball", Row(c, "Profile", "Item").Right);
        Assert.Equal(MonComparison.Missing, Row(c, "Profile", "Ball").Left);
        Assert.Equal(MonComparison.Missing, Row(c, "Origin", "Ribbons").Left);
        Assert.Equal(CompareEdge.None, Row(c, "Origin", "Ribbons").Edge);
        Assert.Equal(MonComparison.Missing, Row(c, "Origin", "Legality").Left);
        Assert.Equal(MonComparison.Missing, Row(c, "Origin", "Met on").Left);
        // DVs (0-15) and IVs (0-31) are not the same scale: shown, each against its own cap, never ranked.
        var hp = Bar(c, "IVs", "HP");
        Assert.Equal(CompareEdge.None, hp.Edge);
        Assert.Equal(15, hp.Left);
        Assert.Equal(1f, hp.LeftFraction);
        Assert.Equal(1f, hp.RightFraction);
    }

    [Fact]
    public void NatureMarksTheRaisedAndLoweredStat()
    {
        // Adamant: +Atk −SpA (display order HP, Atk, Def, SpA, SpD, Spe).
        var c = Compare(Mon(natureId: 3), Mon(natureId: 0)); // Hardy is neutral
        Assert.Equal(1, Bar(c, "Stats", "Atk").LeftNature);
        Assert.Equal(-1, Bar(c, "Stats", "SpA").LeftNature);
        Assert.All(c[ComparePage.Stats].Bars, b => Assert.Equal(0, b.RightNature));
    }

    [Fact]
    public void StatsMissingOnOneSideCompareToNothing()
    {
        var c = Compare(Mon(stats: []), Mon());
        Assert.Null(Bar(c, "Stats", "HP").Left);
        Assert.Equal(CompareEdge.None, Bar(c, "Stats", "HP").Edge);
        Assert.Equal(0f, Bar(c, "Stats", "HP").LeftFraction);
    }

    [Fact]
    public void EachPageOfNumbersEndsWithItsTotal()
    {
        var c = Compare(Mon(ivs: [31, 0, 0, 0, 0, 0]), Mon(ivs: [10, 10, 10, 0, 0, 0]));
        var total = Bar(c, "IVs", "Total");
        Assert.True(total.IsTotal);
        Assert.Equal((31, 30), (total.Left, total.Right));
        Assert.Equal(CompareEdge.Left, total.Edge);
        Assert.Equal((508, 508), (Bar(c, "EVs", "Total").Left, Bar(c, "EVs", "Total").Right));
    }

    [Fact]
    public void TheLeadSaysHowFarOneIsAhead()
    {
        CompareBar Hp(int left, int right) => Bar(Compare(Mon(ivs: [left, 0, 0, 0, 0, 0]), Mon(ivs: [right, 0, 0, 0, 0, 0])), "IVs", "HP");
        Assert.Equal(0, Hp(20, 20).Lead);
        Assert.Equal(1, Hp(31, 0).Lead);
        Assert.Equal(-1, Hp(0, 31).Lead);
        Assert.Equal(0.3f, Hp(31, 30).Lead, 3); // one point is still seen
        Assert.Equal(-20f / 31, Hp(5, 25).Lead, 3);
    }

    [Fact]
    public void AnEggHidesWhatIsInIt()
    {
        var egg = Mon(level: 1, heldItem: 1, heldItemName: "Life Orb") with { IsEgg = true, Nickname = "Tamago" };
        var c = Compare(egg, Mon());
        Assert.Equal("Egg", c.Left.Name);
        Assert.True(c.Left.IsEgg);
        Assert.Null(c.Left.Level);
        Assert.Empty(c.Left.Types);
        Assert.Equal(2, c.Left.Gender);
        foreach (var hidden in new[] { "Species", "Form", "Level", "Ability", "Item" })
        {
            Assert.Equal(MonComparison.Missing, Row(c, "Profile", hidden).Left);
            Assert.Equal(CompareEdge.None, Row(c, "Profile", hidden).Edge);
        }
        Assert.All(c[ComparePage.Base].Bars, b => Assert.Null(b.Left));
        Assert.False(c.ShowsBase);
        Assert.Null(c.StatsLevel);
        Assert.Equal(31, Bar(c, "IVs", "HP").Left); // what the summary of an egg shows too
    }

    [Fact]
    public void AMintIsTheNatureItsStatsFollow()
    {
        // Born Adamant (+Atk -SpA), minted Timid (+Spe -Atk).
        var minted = Mon(natureId: 3) with { Fields = Fields(10, "Timid") };
        var c = Compare(minted, Mon(natureId: 3));
        Assert.Equal("Timid", Row(c, "Profile", "Nature").Left);
        Assert.Equal(CompareEdge.Differs, Row(c, "Profile", "Nature").Edge);
        Assert.Equal((-1, 1, 0), (Bar(c, "Stats", "Atk").LeftNature, Bar(c, "Stats", "Spe").LeftNature, Bar(c, "Stats", "SpA").LeftNature));
        Assert.Equal((1, 0, -1), (Bar(c, "Stats", "Atk").RightNature, Bar(c, "Stats", "Spe").RightNature, Bar(c, "Stats", "SpA").RightNature));
    }

    [Fact]
    public void UnreadRibbonsAreNotNone()
    {
        var c = Compare(Mon(ribbons: 0) with { KeepsRibbons = false }, Mon(ribbons: 1));
        Assert.Equal(MonComparison.Missing, Row(c, "Origin", "Ribbons").Left);
        Assert.Equal(CompareEdge.None, Row(c, "Origin", "Ribbons").Edge);
        Assert.Equal(CompareEdge.Right, Row(Compare(Mon(ribbons: 0), Mon(ribbons: 1)), "Origin", "Ribbons").Edge);
    }

    [Fact]
    public void MovesBothKnowStandAcrossFromEachOther()
    {
        var c = Compare(Mon(moves: [89, 200]), Mon(moves: [89, 14, 200]));
        Assert.Equal(4, c.MovePairs.Count);
        Assert.Equal([(89, 89, true), (200, 200, true), (0, 14, false), (0, 0, false)],
            c.MovePairs.Select(p => (p.Left?.Id ?? 0, p.Right?.Id ?? 0, p.Shared)));
        Assert.Equal(1, c[ComparePage.Moves].Differences); // only the one the other doesn't know
    }

    [Fact]
    public void AHacksOwnMovesGoByTheirNames()
    {
        SummaryMove Own(string name) => new(0, name, -1, MoveCategory.Status, 0, 0, 0, 0, 0, "");
        var a = Mon() with { AllMoves = [Own("Scorched Sands"), Own("Venom Bolt")] };
        var b = Mon() with { AllMoves = [Own("Venom Bolt"), Own("Snipe Shot")] };
        Assert.Equal([("Venom Bolt", "Venom Bolt"), ("Scorched Sands", "Snipe Shot"), ("", ""), ("", "")],
            Compare(a, b).MovePairs.Select(p => (p.Left?.Name ?? "", p.Right?.Name ?? "")));
    }

    [Fact]
    public void EvsOfAnyModernGameAreRanked()
    {
        // 255 at most until Gen 5, 252 since: the same points.
        var c = Compare(Mon(generation: 4, evs: [255, 0, 0, 0, 0, 0], caps: new TrainingCaps(31, 255)), Mon(evs: [252, 0, 0, 0, 0, 0]));
        Assert.True(c[ComparePage.EVs].OneScale);
        Assert.Equal(CompareEdge.Left, Bar(c, "EVs", "HP").Edge);
    }

    [Fact]
    public void WhatIsCountedAnotherWayIsShownButNotRanked()
    {
        var candies = Mon() with { Effort = new(EffortKind.Awakening, [200, 0, 0, 0, 0, 0], 200) };
        var c = Compare(candies, Mon());
        Assert.False(c[ComparePage.EVs].OneScale);
        Assert.All(c[ComparePage.EVs].Bars, b => Assert.Equal(CompareEdge.None, b.Edge));
        Assert.Equal(200, Bar(c, "EVs", "HP").Left);
        Assert.Equal(["AVs", "Grit", "EVs"], new[] { Compare(candies, candies),
            Compare(Mon() with { Effort = new(EffortKind.Levels, [10, 0, 0, 0, 0, 0], 10) }, Mon() with { Effort = new(EffortKind.Levels, [3, 0, 0, 0, 0, 0], 10) }), c }
            .Select(x => x[ComparePage.EVs].Title));
        var old = Mon(generation: 2, caps: new TrainingCaps(15, 65535), ivs: [15, 1, 1, 1, 1, 1]);
        Assert.Equal(("DVs", "Exp"), (Compare(old, old)[ComparePage.IVs].Title, Compare(old, old)[ComparePage.EVs].Title));
        Assert.Equal(("IVs", "EVs"), (Compare(old, Mon())[ComparePage.IVs].Title, Compare(old, Mon())[ComparePage.EVs].Title));
        Assert.False(Compare(old, Mon())[ComparePage.IVs].OneScale);
    }

    [Fact]
    public void StatsCanBeCountedAtOneLevel()
    {
        var c = MonComparison.Build(Mon(level: 78), "Save", Mon(level: 50), "Bank", new CompareStats(50, [1, 2, 3, 4, 5, 6], [6, 5, 4, 3, 2, 1]));
        Assert.Equal(50, c.StatsLevel);
        Assert.Equal((1, 6), (Bar(c, "Stats", "HP").Left, Bar(c, "Stats", "HP").Right));
        Assert.Null(Compare(Mon(level: 78), Mon(level: 50)).StatsLevel);
        Assert.Equal(50, Compare(Mon(), Mon()).StatsLevel);
    }

    [Fact]
    public void BaseHasAPageOnlyWhenItSaysSomething()
    {
        Assert.DoesNotContain(ComparePage.Base, Compare(Mon(), Mon(level: 3)).Pages);
        Assert.Contains(ComparePage.Base, Compare(Mon(), Mon() with { BaseStats = [108, 130, 95, 80, 85, 103] }).Pages); // another game's numbers
        Assert.Contains(ComparePage.Base, Compare(Mon(), Mon() with { Species = 25, SpeciesName = "Pikachu" }).Pages);
    }

    [Fact]
    public void ExactCopiesAreToldFromTwins()
    {
        Assert.True(Compare(Mon(), Mon()).Copies);
        Assert.False(Compare(Mon(), Mon(level: 51)).Copies);
        // The same values, but another Pokémon by its personality.
        Assert.False(Compare(Mon() with { Fields = Fields(3, "Adamant", 1) }, Mon() with { Fields = Fields(3, "Adamant", 2) }).Copies);
        Assert.True(Compare(Mon() with { Fields = Fields(3, "Adamant", 7) }, Mon() with { Fields = Fields(3, "Adamant", 7) }).Copies);
    }

    internal static MonFieldSummary Fields(int statNature, string name, uint pid = 1) =>
        new(null, statNature, name, default, pid, null, null, null, null, null, null, null, null, null, null, null, []);
}
