using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// What an evolution must not take or say: the move PKForge taught for it, the item it was holding, a
/// stone nobody had, a cocoon its personality does not lead to.
/// </summary>
public sealed class EvolutionKeepsTests
{
    private static readonly EvolutionService Service = new();
    private const int Leftovers = 234, Everstone = 229, ThunderStone = 83;

    private static SaveEngineSession Legal(int generation, Species species, int level, params Move[] moves)
    {
        var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(generation);
        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, level, Shiny: false, Nature: null, Ability: null, Ball: null, Moves: null));
        Assert.True(outcome.Success, outcome.Message);
        if (moves.Length > 0)
            Change(session, pk =>
            {
                Span<ushort> four = stackalloc ushort[4];
                for (var i = 0; i < moves.Length; i++) four[i] = (ushort)moves[i];
                pk.SetMoves(four);
                pk.HealPP();
                // The relearn moves of a caught one hold what its level gave it: the four new ones have to fit.
                if (pk is ITechRecord records) records.SetRecordFlags(four);
            });
        var la = new LegalityAnalysis(session.GetEntity(0, 0));
        Assert.True(la.Valid, la.Report());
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
        Assert.Single(Service.Plan(session, 0, 0, hax).Options, o => o.Species == (int)into);

    private static ushort[] Moves(PKM pk) => [pk.Move1, pk.Move2, pk.Move3, pk.Move4];

    // ── Moves ──

    [Fact]
    public void AMoveLearnedOnEvolvingLeavesTheOnePKForgeJustTaught()
    {
        using var session = Legal(8, Species.Bonsly, 20, Move.FakeTears, Move.Copycat);
        var way = Way(session, Species.Sudowoodo);
        Assert.Contains("Mimic", way.MeetCondition);
        var slam = Assert.Single(way.Moves, m => m.Move == (int)Move.Slam);
        // The first free place, as the menu counted it before the move was taught.
        var outcome = Service.Evolve(session, 0, 0, new EvolutionRequest(way.Id, [new EvolutionMoveChoice(slam.Move, 2)], MeetCondition: true));
        Assert.True(outcome.Success, outcome.Message);
        var pk = session.GetEntity(0, 0);
        Assert.Equal([(ushort)Move.FakeTears, (ushort)Move.Copycat, (ushort)Move.Mimic, (ushort)Move.Slam], Moves(pk));
        Assert.True(new LegalityAnalysis(pk).Valid);
    }

    [Fact]
    public void WithNoPlaceLeftTheTaughtMoveStaysAndItIsSaid()
    {
        using var session = Legal(8, Species.Piloswine, 40, Move.IceShard, Move.PowderSnow, Move.MudSlap);
        var way = Way(session, Species.Mamoswine);
        Assert.Contains("Ancient Power", way.MeetCondition);
        var doubleHit = Assert.Single(way.Moves, m => m.Move == (int)Move.DoubleHit);
        var outcome = Service.Evolve(session, 0, 0, new EvolutionRequest(way.Id, [new EvolutionMoveChoice(doubleHit.Move, 3)], MeetCondition: true));
        Assert.True(outcome.Success, outcome.Message);
        Assert.True(session.GetEntity(0, 0).HasMove((ushort)Move.AncientPower));
        Assert.Contains("Double Hit", outcome.Message);
    }

    [Fact]
    public void ATaughtMoveStartsWithoutPPUpsAndTheOthersKeepTheirPP()
    {
        using var session = Legal(4, Species.Aipom, 40, Move.Scratch, Move.TailWhip, Move.SandAttack, Move.Astonish);
        Change(session, pk => { pk.Move4_PPUps = 3; pk.Move4_PP = pk.GetMovePP(pk.Move4, 3); pk.Move1_PP = 5; });
        var way = Way(session, Species.Ambipom);
        Assert.Contains("Double Hit", way.MeetCondition);
        Assert.True(Service.Evolve(session, 0, 0, new EvolutionRequest(way.Id, MeetCondition: true)).Success);
        var pk = session.GetEntity(0, 0);
        Assert.Equal((ushort)Move.DoubleHit, pk.Move4);
        Assert.Equal((0, pk.GetMovePP(pk.Move4, 0), 5), (pk.Move4_PPUps, pk.Move4_PP, pk.Move1_PP));
    }

    // ── Items ──

    [Fact]
    public void TheItemItWasHoldingComesBackIntoItsHand()
    {
        using var session = Legal(8, Species.Onix, 30);
        Change(session, pk => pk.HeldItem = Leftovers);
        var way = Way(session, Species.Steelix);
        Assert.Equal("Gives it Metal Coat to hold instead of Leftovers", way.MeetCondition);
        Assert.True(Service.Evolve(session, 0, 0, new EvolutionRequest(way.Id, MeetCondition: true)).Success);
        Assert.Equal(Leftovers, session.GetEntity(0, 0).HeldItem);
    }

    [Fact]
    public void TheEverstoneTakenOffComesBackAfterTheTrade()
    {
        using var session = Legal(8, Species.Machoke, 40);
        Change(session, pk => pk.HeldItem = Everstone);
        Assert.True(Service.Evolve(session, 0, 0, new EvolutionRequest(Way(session, Species.Machamp).Id, MeetCondition: true)).Success);
        Assert.Equal(Everstone, session.GetEntity(0, 0).HeldItem);
    }

    [Fact]
    public void AStoneNobodyHadIsNotSaidToBeUsedUp()
    {
        using var session = Legal(8, Species.Pikachu, 20);
        var free = Way(session, Species.Raichu);
        Assert.Null(free.ConsumedItem);
        Assert.Equal("Pikachu evolved into Raichu!", Service.Evolve(session, 0, 0, new EvolutionRequest(free.Id, MeetCondition: true)).Message);

        using var hax = Legal(8, Species.Pikachu, 20);
        Assert.Null(Way(hax, Species.Raichu, hax: true).ConsumedItem);
        Assert.Equal("Pikachu evolved into Raichu!", Service.Evolve(hax, 0, 0, new EvolutionRequest(free.Id, Hax: true)).Message);

        using var bag = Legal(8, Species.Pikachu, 20);
        Assert.Equal(1, bag.SetItemCount("Items", ThunderStone, 1));
        var paid = Way(bag, Species.Raichu);
        Assert.True(paid.Available);
        Assert.Equal("Thunder Stone", paid.ConsumedItem);
        Assert.Equal("Pikachu evolved into Raichu! Thunder Stone was used up.", Service.Evolve(bag, 0, 0, new EvolutionRequest(paid.Id)).Message);
    }

    [Fact]
    public void AnArceusPokemonFromTheBankWhoseWayTakesAnItemHasAPlan()
    {
        var bytes = Arceus(Species.Eevee, 20);
        using var session = (SaveEngineSession)new SaveEngine().OpenEntitySession(bytes, format: "PA8")!;
        var plan = Service.Plan(session, 0, 0, hax: false);
        var vaporeon = Assert.Single(plan.Options, o => o.Species == (int)Species.Vaporeon);
        var done = Service.Evolve(session, 0, 0, new EvolutionRequest(vaporeon.Id, MeetCondition: true));
        Assert.True(done.Success, done.Message);
        // Legends: Arceus keeps the size of each one in centimetres: the new species has its own.
        var la = new LegalityAnalysis(session.GetEntity(0, 0));
        Assert.True(la.Valid, la.Report());
        Assert.Equal((ushort)Species.Vaporeon, session.GetEntity(0, 0).Species);
    }

    private static byte[] Arceus(Species species, int level)
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(GameVersion.PLA);
        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, level, false, null, null, null, null));
        Assert.True(outcome.Success, outcome.Message);
        return session.ExportSlot(0, 0).Data;
    }

    // ── What its birth decides ──

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void WurmpleBecomesTheCocoonItsPersonalityLeadsTo(int generation)
    {
        using var session = Legal(generation, Species.Wurmple, 10);
        var silcoon = WurmpleUtil.GetWurmpleEvoVal(session.GetEntity(0, 0).EncryptionConstant) == WurmpleEvolution.Silcoon;
        var (right, wrong) = silcoon ? (Species.Silcoon, Species.Cascoon) : (Species.Cascoon, Species.Silcoon);
        Assert.True(Way(session, right).ConditionMet);
        var other = Way(session, wrong);
        Assert.Equal((false, null), (other.ConditionMet, other.MeetCondition));
        Assert.False(Service.Evolve(session, 0, 0, new EvolutionRequest(other.Id, MeetCondition: true)).Success);
    }

    [Theory]
    [InlineData(Nature.Calm, 1)]
    [InlineData(Nature.Adamant, 0)]
    public void ToxelTakesTheFormItsNatureGives(Nature nature, int form)
    {
        using var session = Legal(8, Species.Toxel, 35);
        Change(session, pk => pk.Nature = pk.StatAlignment = nature);
        var plan = Service.Plan(session, 0, 0, hax: false);
        var way = Assert.Single(plan.Options, o => o.Form == form);
        Assert.True(way.ConditionMet, way.BlockedReason);
        Assert.False(Assert.Single(plan.Options, o => o.Form == 1 - form).ConditionMet);
        var done = Service.Evolve(session, 0, 0, new EvolutionRequest(plan.Options.First(o => o.Form == form).Id));
        Assert.True(done.Success, done.Message);
        var la = new LegalityAnalysis(session.GetEntity(0, 0));
        Assert.True(la.Valid, la.Report());
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    public void TyrogueInABoxEvolvesTheWayItsStatsSay(int generation)
    {
        using var session = Legal(generation, Species.Tyrogue, 20);
        var plan = Service.Plan(session, 0, 0, hax: false);
        var (attack, defense) = (plan.Options[0].StatsBefore[1], plan.Options[0].StatsBefore[2]);
        var into = attack > defense ? Species.Hitmonlee : attack < defense ? Species.Hitmonchan : Species.Hitmontop;
        Assert.Equal((int)into, Assert.Single(plan.Options, o => o.ConditionMet).Species);
    }

    // ── Its own language, its own game ──

    [Fact]
    public void AFrenchNameIsNoNicknameAndTheNewOneIsFrenchToo()
    {
        using var session = Legal(4, Species.Machop, 30);
        Change(session, pk => { pk.Language = (int)LanguageID.French; pk.ClearNickname(); });
        Assert.False(session.GetEntity(0, 0).IsNicknamed);
        var way = Way(session, Species.Machoke);
        Assert.Equal("MACHOPEUR", way.NewNickname?.ToUpperInvariant());
    }

    [Fact]
    public void LuminescentPlatinumIsNotSaidToHaveNoEvolutions()
    {
        var bytes = new SAV8BS { OT = "PKForge", Version = GameVersion.BD, TID16 = 12345, SID16 = 54321 }.Write().ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0xFFFF0134);
        using var session = new SaveEngine().OpenSession(new SAV8BS(bytes).Write().ToArray());
        var machop = new PB8LUMI { Species = (ushort)Species.Machop, CurrentLevel = 30, PID = 0xCAFE1234, EncryptionConstant = 0x0BADF00D, Version = GameVersion.BD, Nickname = "MACHOP" };
        machop.RefreshChecksum();
        var stored = new byte[machop.SIZE_STORED];
        machop.WriteDecryptedDataStored(stored);
        Assert.True(session.ImportSlot(0, 0, stored, nameof(PB8LUMI)));
        Assert.Equal("Evolving is not available for this game yet.", Service.Plan(session, 0, 0, hax: false).Unavailable);
    }
}
