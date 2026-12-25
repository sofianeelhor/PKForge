using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>The comparison over real summaries from two generations: a Gen 3 slot against a
/// Gen 8 one, and a Gen 1 one against a Gen 9 one, built in memory.</summary>
public sealed class MonComparisonEngineTests
{
    private static readonly MonSummaryService Summaries = new();

    [Fact]
    public void ComparesAGen3PokemonWithAGen8One()
    {
        using var g3 = Legal(3, 25);
        using var g8 = Legal(8, 25);
        var a = Summaries.Build(g3, 0, 0, analyzeLegality: true)!;
        var b = Summaries.Build(g8, 0, 0, analyzeLegality: true)!;
        var c = MonComparison.Build(a, "Emerald", b, "Bank");

        Assert.Equal("PK3", c.Left.Format);
        Assert.Equal("PK8", c.Right.Format);
        var profile = c.Sections.Single(s => s.Title == "Profile").Rows;
        Assert.Equal(CompareEdge.Same, profile.Single(r => r.Label == "Species").Edge);
        Assert.NotEqual(MonComparison.Missing, profile.Single(r => r.Label == "Nature").Left);
        Assert.NotEqual(MonComparison.Missing, profile.Single(r => r.Label == "Ability").Right);
        var origin = c.Sections.Single(s => s.Title == "Origin").Rows;
        Assert.Equal("Legal", origin.Single(r => r.Label == "Legality").Left);
        Assert.Equal("Legal", origin.Single(r => r.Label == "Legality").Right);
        // Gen 3 keeps no met date; Gen 8 does.
        Assert.Equal(MonComparison.Missing, origin.Single(r => r.Label == "Met on").Left);
        Assert.NotEqual(MonComparison.Missing, origin.Single(r => r.Label == "Met on").Right);
        // Each game's own base stats: Pikachu's defenses were raised in Gen 6.
        var bases = c.Sections.Single(s => s.Title == "Base").Bars;
        Assert.Equal(CompareEdge.Same, bases.Single(b => b.Label == "HP").Edge);
        Assert.Equal(CompareEdge.Right, bases.Single(b => b.Label == "Def").Edge);
        Assert.Equal(CompareEdge.Right, bases.Single(b => b.Label == "Total").Edge);
        Assert.All(c.Sections.Single(s => s.Title == "Stats").Bars, bar => Assert.True(bar.Left > 0 && bar.Right > 0));
    }

    [Fact]
    public void AGen1PokemonShowsDashesWhereItStoresNothing()
    {
        using var g1 = Legal(1, 25);
        using var g9 = Legal(9, 445);
        var c = MonComparison.Build(Summaries.Build(g1, 0, 0)!, "Red", Summaries.Build(g9, 0, 0)!, "Bank");
        var profile = c.Sections.Single(s => s.Title == "Profile").Rows;
        foreach (var label in new[] { "Nature", "Ability", "Item", "Ball" })
        {
            var row = profile.Single(r => r.Label == label);
            Assert.Equal(MonComparison.Missing, row.Left);
            Assert.NotEqual(MonComparison.Missing, row.Right);
            Assert.Equal(CompareEdge.None, row.Edge);
        }
        Assert.Equal(CompareEdge.Differs, profile.Single(r => r.Label == "Species").Edge);
        // DVs against IVs: never ranked.
        Assert.All(c.Sections.Single(s => s.Title == "IVs").Bars, bar => Assert.Equal(CompareEdge.None, bar.Edge));
        var origin = c.Sections.Single(s => s.Title == "Origin").Rows;
        Assert.Equal(MonComparison.Missing, origin.Single(r => r.Label == "Ribbons").Left);
        // Its game keeps no place: that is not a place called "#0".
        Assert.Equal(MonComparison.Missing, origin.Single(r => r.Label == "Met at").Left);
        Assert.Equal(CompareEdge.None, origin.Single(r => r.Label == "Met at").Edge);
    }

    [Fact]
    public void LetsGoAndLegendsCountTheirTrainingTheirOwnWay()
    {
        using var letsGo = Seed(new PB7 { Version = GameVersion.GP });
        letsGo.ApplyPotentialEdit(0, 0, new PotentialEdit(Awakening: [1, 2, 3, 4, 5, 6]));
        var candies = Summaries.Build(letsGo, 0, 0)!.Effort;
        Assert.Equal((EffortKind.Awakening, 200), (candies.Kind, candies.Most));
        Assert.Equal([1, 2, 3, 4, 5, 6], candies.Values); // HP, Atk, Def, SpA, SpD, Spe

        using var legends = Seed(new PA8 { Version = GameVersion.PLA });
        legends.ApplyPotentialEdit(0, 0, new PotentialEdit(Ganbaru: [1, 2, 3, 2, 1, 0]));
        var levels = Summaries.Build(legends, 0, 0)!.Effort;
        Assert.Equal((EffortKind.Levels, 10), (levels.Kind, levels.Most));
        Assert.Equal([1, 2, 3, 2, 1, 0], levels.Values);

        using var g8 = Legal(8, 25);
        using var g1 = Legal(1, 25);
        Assert.Equal(EffortKind.Evs, Summaries.Build(g8, 0, 0)!.Effort.Kind);
        Assert.Equal((EffortKind.StatExp, 65535), (Summaries.Build(g1, 0, 0)!.Effort.Kind, Summaries.Build(g1, 0, 0)!.Effort.Most));
    }

    [Fact]
    public void AHacksOwnAbilityAndMovesAreNamed()
    {
        using var session = HackSaveDataHubTests.Open("romhacks/batch-2026-11-12/saves/saves/Pokemon - Elite Redux.sav");
        if (session is null) return;
        var staraptor = Summaries.Build(session, 0, 1)!;
        Assert.Null(staraptor.Ability);
        Assert.Equal("Fatal Precision", staraptor.AbilityName);
        Assert.Empty(staraptor.Moves); // no page looks up a move that has no number
        Assert.Equal(4, staraptor.AllMoves.Count);
        Assert.Equal(("Requiem", 0, -1), (staraptor.AllMoves[0].Name, staraptor.AllMoves[0].Id, staraptor.AllMoves[0].Type));
        Assert.False(staraptor.KeepsRibbons);

        var weavile = Summaries.Build(session, 0, 7)!;
        Assert.Contains(weavile.AllMoves, m => m.Id == (int)Move.VoltSwitch);
        Assert.Equal(weavile.Moves, weavile.AllMoves.Where(m => m.Id > 0));

        var c = MonComparison.Build(staraptor, "Elite Redux", weavile, "Elite Redux");
        Assert.Contains(c.MovePairs, p => p.Left?.Name == "Requiem");
        Assert.Equal(MonComparison.Missing, c[ComparePage.Origin].Rows.Single(r => r.Label == "Ribbons").Left);
    }

    [Fact]
    public void AnEditGivesAnotherFingerprintAndAReadingDoesNot()
    {
        using var session = Legal(8, 25);
        string Print() => ComparePlace.Print(session.ExportSlot(0, 0).Data);
        var before = Print();
        _ = Summaries.Build(session, 0, 0, analyzeLegality: true);
        Assert.Equal(before, Print());
        session.ApplyEdit(0, 0, new EntityEdit(Nickname: "Pepper"));
        Assert.NotEqual(before, Print());
    }

    [Fact]
    public void WhenAListClosesUpTheOthersAreFoundAgain()
    {
        // Let's Go keeps one list: once written, whoever left has pulled all those behind it one place forward.
        using var session = new SaveEngine().OpenSession(LetsGoPartyTests.File(1, 1, 4, 7));
        static string Print(ISaveEngineSession of, int slot) => ComparePlace.Print(of.ExportSlot(0, slot).Data);
        var (charmander, squirtle) = (Print(session, 2), Print(session, 3));
        session.ReleaseSlot(0, 2);
        using var after = new SaveEngine().OpenSession(session.Serialize().ToArray());
        var left = after.Snapshot.Slots.Where(s => s is { Box: 0, Species: not null }).ToDictionary(s => s.Slot, s => Print(after, s.Slot));
        Assert.Equal(squirtle, left[2]);
        Assert.DoesNotContain(charmander, left.Values);
    }

    private static ISaveEngineSession Seed(PKM mon)
    {
        mon.Species = 25;
        mon.CurrentLevel = 20;
        mon.RefreshChecksum();
        var bytes = new byte[mon.SIZE_STORED];
        mon.WriteDecryptedDataStored(bytes);
        return new SaveEngine().OpenEntitySession(bytes)!;
    }

    private static SaveEngineSession Legal(int generation, int species)
    {
        var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(generation);
        var outcome = new LegalizerService().Generate(session, 0, 0,
            new GenerationRequest(species, 50, Shiny: false, Nature: null, Ability: null, Ball: null, Moves: null, Form: 0));
        Assert.True(outcome.Success, outcome.Message);
        return session;
    }
}
