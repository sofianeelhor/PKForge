using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>What the evolution menu shows of each way: types, abilities, moves, what it asks for and what it lacks.</summary>
public sealed class EvolutionFactsTests
{
    private static readonly EvolutionService Service = new();
    private const int Ground = 4, Ice = 14, Fairy = 17;

    private static SaveEngineSession Legal(int generation, Species species, int level, byte form = 0)
    {
        var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(generation);
        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, level, Shiny: false, Nature: null, Ability: null, Ball: null, Moves: null, Form: form));
        Assert.True(outcome.Success, outcome.Message);
        return session;
    }

    private static void Change(SaveEngineSession session, Action<PKM> change)
    {
        var pk = session.GetEntity(0, 0);
        change(pk);
        pk.RefreshChecksum();
        session.SaveFile.SetBoxSlotAtIndex(pk, 0, 0, EntityImportSettings.None);
    }

    private static EvolutionOption Way(SaveEngineSession session, Species into, bool hax = false) =>
        Service.Plan(session, 0, 0, hax).Options.First(option => option.Species == (int)into);

    [Fact]
    public void TheTypesAreTheOnesOfItsFormAndItsGame()
    {
        using var alola = Legal(7, Species.Sandshrew, 20, form: 1);
        var plan = Service.Plan(alola, 0, 0, hax: false);
        Assert.Equal([Ice, 8], plan.Types);
        Assert.Equal([Ice, 8], plan.Options[0].Types);

        // Gen 1 numbers its types its own way, and has no ability.
        using var first = Legal(1, Species.Kadabra, 30);
        var kadabra = Service.Plan(first, 0, 0, hax: false);
        Assert.Equal([13], kadabra.Types);
        Assert.Null(kadabra.Ability);
        var alakazam = Assert.Single(kadabra.Options);
        Assert.Null(alakazam.Ability);
        Assert.Null(alakazam.Trainer);
        Assert.Equal(EvolutionReadiness.Trade, alakazam.Readiness);
    }

    [Fact]
    public void AbilitiesAndMovesComeWithWhatTheyDo()
    {
        using var session = Legal(8, Species.Eevee, 20);
        var leafeon = Way(session, Species.Leafeon);
        Assert.Equal((leafeon.AbilityAfter, leafeon.Ability!.Name), (leafeon.Ability.Name, leafeon.AbilityAfter));
        Assert.NotEmpty(leafeon.Ability.Effect);
        var razorLeaf = Assert.Single(leafeon.Moves, move => move.Move == (int)Move.RazorLeaf);
        Assert.Equal((55, 95, 25, 11, MoveCategory.Physical), (razorLeaf.Fact!.Power, razorLeaf.Fact.Accuracy, razorLeaf.Fact.PP, razorLeaf.Fact.Type, razorLeaf.Fact.Category));
        var pk = session.GetEntity(0, 0);
        Assert.Equal(leafeon.MovesThen.Select(move => move.Fact.Id), new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 }.Where(move => move != 0).Select(move => (int)move));
        Assert.All(leafeon.MovesThen, move => Assert.False(move.JustTaught));
        Assert.Equal(("Leaf Stone", "", 85, 0), (leafeon.Ask.Headline, leafeon.Ask.Detail, leafeon.Ask.ItemId, leafeon.Ask.InBag));
        Assert.Equal("PKForge gives it the stone", EvolutionWords.Told(leafeon));
    }

    [Fact]
    public void ALevelRaisedCountsForTheMovesAndTheLevelShown()
    {
        using var session = Legal(8, Species.Charmander, 10);
        var charmeleon = Way(session, Species.Charmeleon);
        Assert.Equal((16, "Level up", "from Lv. 16"), (charmeleon.LevelThen, charmeleon.Ask.Headline, charmeleon.Ask.Detail));
        Assert.Equal(new EvolutionStep(EvolutionStepKind.Level, 16), Assert.Single(charmeleon.Steps));
        var level = Assert.Single(charmeleon.Needs);
        Assert.Equal((false, "Level 16", "It's at Lv. 10"), (level.Met, level.Title, level.Detail));
    }

    [Fact]
    public void ATradeNamesItsPartnerOnce()
    {
        using var session = Legal(8, Species.Haunter, 38);
        Assert.Equal("Link Pal", Way(session, Species.Gengar).Trainer);
        Assert.True(Service.Evolve(session, 0, 0, new EvolutionRequest(Way(session, Species.Gengar).Id)).Success);
        // Traded once: nobody new is recorded on it.
        Change(session, pk => pk.Species = (ushort)Species.Haunter);
        Assert.Null(Way(session, Species.Gengar).Trainer);
    }

    // ── Sylveon, Dudunsparce, Milotic: what can be read is checked ──

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void SylveonLacksAFairyMoveAndTheMenuSaysHowToGetIt(int generation)
    {
        using var session = Legal(generation, Species.Eevee, 20);
        Change(session, pk =>
        {
            pk.SetMoves([(ushort)Move.Tackle]);
            if (pk is IAffection affection) affection.OriginalTrainerAffection = 60;
            pk.CurrentFriendship = 200;
        });
        var sylveon = Way(session, Species.Sylveon);
        Assert.Equal(EvolutionReadiness.Blocked, sylveon.Readiness);
        Assert.Null(sylveon.MeetCondition);
        var move = Assert.Single(sylveon.Needs, need => !need.Met);
        Assert.Equal((EvolutionNeedKind.Move, "A Fairy move", "It knows none"), (move.Kind, move.Title, move.Detail));
        Assert.Contains(sylveon.Needs, need => need is { Met: true, Detail: "High enough" });
        Assert.NotNull(sylveon.Hint);

        Change(session, pk => pk.SetMoves([(ushort)Move.BabyDollEyes]));
        var ready = Way(session, Species.Sylveon);
        Assert.Equal(EvolutionReadiness.Ready, ready.Readiness);
        Assert.Equal("Baby-Doll Eyes", ready.Needs.Single(need => need.Kind == EvolutionNeedKind.Move).Detail);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(9)]
    public void ALegalEeveeWithAFairyMoveBecomesALegalSylveon(int generation)
    {
        using var session = Legal(generation, Species.Eevee, 30);
        Change(session, pk =>
        {
            // The fairy move of its own learnset, so that it stays a legal Eevee.
            pk.SetMoves([(ushort)Move.Tackle, (ushort)Move.TailWhip, (ushort)Move.BabyDollEyes, (ushort)Move.Growl]);
            pk.HealPP();
            if (pk is IAffection affection) affection.OriginalTrainerAffection = 60;
            pk.CurrentFriendship = 70;
        });
        var before = new LegalityAnalysis(session.GetEntity(0, 0));
        Assert.True(before.Valid, before.Report());
        var sylveon = Way(session, Species.Sylveon);
        // Friendship can be given; the affection of the older games is there already.
        Assert.Equal(generation >= 8, sylveon.MeetCondition?.StartsWith("Raises friendship to 160", StringComparison.Ordinal) ?? false);
        var done = Service.Evolve(session, 0, 0, new EvolutionRequest(sylveon.Id, MeetCondition: true));
        Assert.True(done.Success, done.Message);
        var after = new LegalityAnalysis(session.GetEntity(0, 0));
        Assert.True(after.Valid, after.Report());
    }

    [Theory]
    [InlineData(100u, 1)] // one in a hundred is born for three segments
    [InlineData(101u, 0)]
    public void DunsparceTakesTheSegmentsItWasBornFor(uint constant, int form)
    {
        using var session = Legal(9, Species.Dunsparce, 40);
        Change(session, pk => pk.EncryptionConstant = constant);
        var ways = Service.Plan(session, 0, 0, hax: false).Options;
        var right = Assert.Single(ways, way => way.Form == form);
        var wrong = Assert.Single(ways, way => way.Form != form);
        Assert.True(right.CanGo, right.BlockedReason);
        Assert.False(wrong.CanGo);
        Assert.True(EvolutionWords.Never(wrong));
        Assert.Equal("", EvolutionWords.Told(wrong));
        var done = Service.Evolve(session, 0, 0, new EvolutionRequest(right.Id, MeetCondition: true));
        Assert.True(done.Success, done.Message);
        var after = new LegalityAnalysis(session.GetEntity(0, 0));
        Assert.True(after.Valid, after.Report());
    }

    [Fact]
    public void FeebasEvolvesByItsBeauty()
    {
        using var session = Legal(4, Species.Feebas, 30);
        Assert.Equal(("More Beauty", "0 of 170"), Way(session, Species.Milotic).Needs.Where(need => !need.Met).Select(need => (need.Title, need.Detail)).First());
        Change(session, pk => ((IContestStats)pk).ContestBeauty = 200);
        Assert.Equal(EvolutionReadiness.Ready, Way(session, Species.Milotic).Readiness);
    }

    // ── Every way of every game ──

    public static TheoryData<EntityContext> Contexts => [.. Enum.GetValues<EntityContext>().Where(HasTable)];

    private static bool HasTable(EntityContext context)
    {
        try { return context.IsValid && EvolutionTree.GetEvolutionTree(context) is not null; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public void EveryWayOfTheGameIsToldInShortWords(EntityContext context)
    {
        var version = context.GetSingleGameVersion();
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(version);
        var save = session.SaveFile;
        var ways = 0;
        for (ushort species = 1; species <= save.MaxSpeciesID; species++)
        {
            var forms = Math.Max((byte)1, save.Personal[species].FormCount);
            for (byte form = 0; form < forms; form++)
            {
                if (!save.Personal.IsPresentInGame(species, form)) continue;
                var pk = save.BlankPKM;
                (pk.Species, pk.Form, pk.CurrentLevel) = (species, form, 20);
                pk.ClearNickname();
                pk.RefreshChecksum();
                save.SetBoxSlotAtIndex(pk, 0, 0, EntityImportSettings.None);
                foreach (var way in Service.Plan(session, 0, 0, hax: false).Options)
                {
                    ways++;
                    var where = $"{context} {species}-{form} to {way.Species}-{way.Form}: {way.Requirement}";
                    Assert.True(way.Ask.Headline.Length is > 0 and <= 21, where + " / " + way.Ask.Headline);
                    Assert.True(way.Ask.Detail.Length <= 36, where + " / " + way.Ask.Detail);
                    // "HaX" alone tells nothing: what it goes past has to be among the missing.
                    Assert.True(way.Ask.Headline != "HaX" || way.Needs.Any(need => !need.Met && need.Title.Length > 0), where);
                    Assert.False(way.Ask.Kind is EvolutionAskKind.Other && way.Ask.Headline != "HaX" && way.Ask.Detail.Length == 0, where);
                    Assert.True(way.Ask.Kind != EvolutionAskKind.Item || way.Ask.ItemId > 0, where + " / " + way.Ask.Name);
                    Assert.NotEmpty(way.Types);
                    Assert.Equal(way.ConditionMet, way.Needs.All(need => need.Met));
                    Assert.Equal(way.ConditionMet, way.BlockedReason is null);
                    Assert.Equal(way.MeetCondition, way.Steps.Count == 0 ? null : string.Join(", ", way.Steps));
                    Assert.True(way.CanGo || way.Needs.Any(need => !need.Met), where);
                }
            }
        }
        Assert.True(ways > 40, $"{context}: {ways}");
    }
}
