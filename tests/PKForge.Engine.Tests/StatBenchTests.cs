using PKForge.Domain;
using PKForge.Domain.Strategy;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The tuning window's numbers against PKHeX's own: on random Pokémon of every format the calculator gives
/// the stats the game gives, before and after the same change is really written, and never touches the slot.
/// </summary>
public sealed class StatBenchTests
{
    public static TheoryData<GameVersion> Games =>
    [
        GameVersion.RD, GameVersion.C, GameVersion.E, GameVersion.FR, GameVersion.Pt, GameVersion.B2, GameVersion.AS, GameVersion.UM,
        GameVersion.GP, GameVersion.SW, GameVersion.BD, GameVersion.PLA, GameVersion.VL, GameVersion.ZA,
    ];

    private static readonly StatPreviewService Service = new();

    /// <summary>What PKHeX computes for the Pokémon as it is, in display order.</summary>
    private static int[] Truth(PKM stored)
    {
        var pk = stored.Clone();
        pk.ResetPartyStats();
        return [pk.Stat_HPMax, pk.Stat_ATK, pk.Stat_DEF, pk.Stat_SPA, pk.Stat_SPD, pk.Stat_SPE];
    }

    private static int[] Six(Random random, int most) => [.. Enumerable.Range(0, 6).Select(_ => random.Next(most + 1))];

    /// <summary>A Pokémon this game has, with random everything its stats are made of.</summary>
    internal static PKM Random(SaveFile save, Random random)
    {
        var pk = save.BlankPKM;
        ushort species;
        do species = (ushort)random.Next(1, save.MaxSpeciesID + 1);
        while (!save.Personal.IsPresentInGame(species, 0));
        pk.Species = species;
        var forms = save.Personal[species].FormCount;
        var form = (byte)random.Next(Math.Max(1, (int)forms));
        if (pk.Format > 3 && save.Personal.IsPresentInGame(species, form)) pk.Form = form;
        pk.PID = (uint)random.NextInt64(uint.MaxValue);
        pk.EncryptionConstant = (uint)random.NextInt64(uint.MaxValue);
        if (pk.Format >= 4) pk.Gender = pk.GetSaneGender();
        if (pk.Format == 4) pk.RefreshAbility((int)(pk.PID & 1));
        pk.CurrentLevel = (byte)random.Next(1, 101);
        pk.MetLevel = (byte)random.Next(1, pk.CurrentLevel + 1);
        pk.Version = save.Version;
        pk.OriginalTrainerFriendship = (byte)random.Next(256);
        var nature = (Nature)random.Next(25);
        if (pk is not (G3PKM or G4PKM)) pk.Nature = pk.StatAlignment = nature;
        if (pk.Format >= 8 && random.Next(3) == 0) pk.StatAlignment = (Nature)random.Next(25);
        var limits = EntityBench.LimitsOf(pk);
        SaveEngineSession.SetIVsFromAppOrder(pk, Six(random, limits.IvMax));
        if (pk is IHyperTrain trained && random.Next(3) == 0) trained.HyperTrainFlags = (byte)random.Next(64);
        var ivs = SaveEngineSession.GetIVsInAppOrder(pk);
        switch (pk)
        {
            case PB7 a:
                a.AwakeningSetAllTo((byte)random.Next(200));
                a.AV_SPE = (byte)random.Next(201);
                break;
            case PA8 g:
                g.GV_HP = (byte)random.Next(GritMath.Most(ivs[0]) + 1);
                g.GV_SPA = (byte)random.Next(GritMath.Most(ivs[3]) + 1);
                g.GV_SPE = (byte)random.Next(GritMath.Most(ivs[5]) + 1);
                break;
            default:
                SaveEngineSession.SetEVsFromAppOrder(pk, Six(random, limits.TrainingMax / (limits.TrainingTotal is null ? 1 : 3)));
                break;
        }
        pk.RefreshChecksum();
        return pk;
    }

    private static SaveEngineSession Open(GameVersion game) => (SaveEngineSession)new SaveEngine().OpenBlankSession(game);

    private static SaveEngineSession Open(GameVersion game, Random random, int box = 0)
    {
        var session = Open(game);
        session.SetEntity(box, 0, Random(session.SaveFile, random));
        return session;
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void The_stored_numbers_give_the_stats_of_the_game(GameVersion game)
    {
        var random = new Random(101);
        using var session = Open(game);
        for (var i = 0; i < 200; i++)
        {
            session.SetEntity(0, 0, Random(session.SaveFile, random));
            var pk = session.GetEntity(0, 0);
            var bench = Service.BenchFor(session, 0, 0)!;
            Assert.Equal(Truth(pk), bench.Stats(bench.Stored));
            Assert.Equal(session.GetTuneLimits(0, 0).Kind, bench.Limits.Kind);
            Assert.Equal(pk.CurrentLevel, bench.Stored.Level);
        }
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void The_shares_add_up_to_the_stat(GameVersion game)
    {
        var random = new Random(202);
        using var session = Open(game);
        for (var i = 0; i < 200; i++)
        {
            session.SetEntity(0, 0, Random(session.SaveFile, random));
            var bench = Service.BenchFor(session, 0, 0)!;
            var stats = bench.Stats(bench.Stored);
            var best = TuneMath.Best(bench, bench.Stored);
            foreach (var tuned in Enum.GetValues<TunePart>())
            {
                var shares = TuneMath.Shares(bench, bench.Stored, tuned);
                Assert.Equal(stats, Enumerable.Range(0, 6).Select(stat => shares.Values.Sum(share => share[stat])));
                Assert.All(shares[TunePart.IVs].Concat(shares[TunePart.Training]), share => Assert.True(share >= 0));
            }
            Assert.All(Enumerable.Range(0, 6), stat => Assert.True(stats[stat] <= best[stat]));
        }
    }

    /// <summary>Any other numbers its game allows, whole EV total respected.</summary>
    private static TuneValues Other(IStatBench bench, Random random)
    {
        var limits = bench.Limits;
        var values = bench.Stored with { Level = random.Next(1, 101), IVs = Six(random, limits.IvMax), Training = new int[6] };
        if (limits.HasNature) values = values with { Nature = random.Next(25) };
        values = TuneMath.Follow(limits, values);
        for (var stat = 0; stat < 6; stat++)
            values = TuneMath.Set(limits, values, TunePart.Training, stat, random.Next(TuneMath.Reach(limits, values, TunePart.Training, stat) + 1));
        return values;
    }

    /// <summary>The change as the window hands it back: only what differs, AVs and Grit apart.</summary>
    private static void Write(SaveEngineSession session, int box, TuneValues was, TuneValues now, TrainingKind kind)
    {
        var evs = kind is TrainingKind.EVs or TrainingKind.StatExp;
        session.ApplyEdit(box, 0, new EntityEdit(Level: now.Level == was.Level ? null : now.Level, Nature: now.Nature == was.Nature ? null : now.Nature,
            IVs: now.IVs, EVs: evs ? now.Training : null));
        if (!evs) session.ApplyPotentialEdit(box, 0, kind == TrainingKind.Grit ? new PotentialEdit(Ganbaru: now.Training) : new PotentialEdit(Awakening: now.Training));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void New_numbers_give_what_writing_them_gives(GameVersion game)
    {
        var random = new Random(303);
        using var session = Open(game);
        for (var i = 0; i < 60; i++)
        {
            session.SetEntity(0, 0, Random(session.SaveFile, random));
            var bench = Service.BenchFor(session, 0, 0)!;
            var values = Other(bench, random);
            var (stats, side) = (bench.Stats(values), bench.Side(values));
            Write(session, 0, bench.Stored, values, bench.Limits.Kind);

            var after = Service.BenchFor(session, 0, 0)!;
            Assert.True(values.Matches(after.Stored), $"{values} is not {after.Stored}");
            Assert.Equal(stats, session.ReadEntity(0, 0).Stats);
            Assert.Equal(stats, Truth(session.GetEntity(0, 0)));
            Assert.Equal(side, new TuneSide(session.GetEntity(0, 0).IsShiny, session.GetEntity(0, 0).Gender, session.GetEntity(0, 0).Form));
        }
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Asking_never_touches_the_slot(GameVersion game)
    {
        var random = new Random(404);
        using var session = Open(game, random);
        var before = session.ExportSlot(0, 0).Data;
        var bench = Service.BenchFor(session, 0, 0)!;
        for (var i = 0; i < 1000; i++)
        {
            var values = Other(bench, random);
            bench.Stats(values);
            bench.Side(values);
            bench.Least(values);
        }
        Assert.Equal(bench.Stats(bench.Stored), session.ReadEntity(0, 0).Stats);
        Assert.Equal(before, session.ExportSlot(0, 0).Data);
    }

    [Fact]
    public void An_empty_slot_has_no_calculator()
    {
        using var session = Open(GameVersion.VL);
        Assert.Null(Service.BenchFor(session, 0, 3));
    }

    [Fact]
    public void Hyper_training_counts_as_31_and_is_a_share_of_its_own()
    {
        using var session = Open(GameVersion.UM);
        var pk = new PK7 { Species = (int)Species.Garchomp, CurrentLevel = 100, Version = GameVersion.UM, Nature = Nature.Hardy, HT_SPE = true };
        SaveEngineSession.SetIVsFromAppOrder(pk, [31, 31, 31, 31, 31, 0]);
        session.SetEntity(0, 0, pk);
        var bench = Service.BenchFor(session, 0, 0)!;
        Assert.Equal([false, false, false, false, false, true], bench.Limits.Trained);
        Assert.Equal(0, bench.Stored.IVs[5]);
        Assert.Equal(session.ReadEntity(0, 0).Stats, bench.Stats(bench.Stored));
        Assert.Equal(31, TuneMath.Shares(bench, bench.Stored, TunePart.IVs)[TunePart.IVs][5]);
        // Its IV can change all the same: the stat stays.
        Assert.Equal(bench.Stats(bench.Stored), bench.Stats(TuneMath.Set(bench.Limits, bench.Stored, TunePart.IVs, 5, 20)));
    }

    [Fact]
    public void A_mint_holds_the_stats_whatever_the_nature()
    {
        using var session = Open(GameVersion.SW);
        session.SetEntity(0, 0, new PK8 { Species = (int)Species.Garchomp, CurrentLevel = 80, Version = GameVersion.SW, Nature = Nature.Hardy, StatAlignment = Nature.Timid });
        var bench = Service.BenchFor(session, 0, 0)!;
        Assert.Equal((int)Nature.Timid, bench.Mint);
        Assert.All(Enumerable.Range(0, 25), nature => Assert.Equal(bench.Stats(bench.Stored), bench.Stats(bench.Stored with { Nature = nature })));
        Assert.True(TuneMath.Shares(bench, bench.Stored, TunePart.Nature)[TunePart.Nature][5] > 0);
    }

    [Theory]
    [InlineData(Species.Shedinja)]
    [InlineData(Species.Shuckle)]
    [InlineData(Species.Blissey)]
    public void Odd_ones_stay_exact(Species species)
    {
        using var session = Open(GameVersion.Pt);
        session.SetEntity(0, 0, new PK4 { Species = (ushort)species, CurrentLevel = 50, Version = GameVersion.Pt });
        var bench = Service.BenchFor(session, 0, 0)!;
        var full = bench.Stored with { IVs = [31, 31, 31, 31, 31, 31], Training = [252, 0, 252, 0, 0, 0] };
        Write(session, 0, bench.Stored, full, TrainingKind.EVs);
        Assert.Equal(session.ReadEntity(0, 0).Stats, bench.Stats(full));
        if (species == Species.Shedinja) Assert.Equal(1, bench.Stats(full)[0]);
    }

    [Fact]
    public void Lets_Go_levels_bring_their_own_awakening_values()
    {
        using var session = Open(GameVersion.GP);
        session.SetEntity(0, 0, new PB7 { Species = 25, CurrentLevel = 20, MetLevel = 20, Version = GameVersion.GP, EncryptionConstant = 0x12345678 });
        var bench = Service.BenchFor(session, 0, 0)!;
        Assert.Equal(TrainingKind.Awakening, bench.Limits.Kind);
        Assert.Equal(0, bench.Least(bench.Stored)!.Sum());
        // One point a level since it was met.
        Assert.Equal(40, bench.Least(bench.Stored with { Level = 60 })!.Sum());
        Span<byte> least = stackalloc byte[6];
        var pk = (PB7)session.GetEntity(0, 0);
        pk.CurrentLevel = 60;
        AwakeningUtil.SetExpectedMinimumAVs(pk, least);
        Assert.Equal(least.ToArray().Select(v => (int)v), bench.Least(bench.Stored with { Level = 60 }));
        using var other = Open(GameVersion.UM, new Random(1));
        var bare = Service.BenchFor(other, 0, 0)!;
        Assert.Null(bare.Least(bare.Stored));
    }

    [Theory]
    [InlineData(GameVersion.VL, true)]
    [InlineData(GameVersion.Pt, true)]
    [InlineData(GameVersion.C, true)]
    [InlineData(GameVersion.GP, false)]
    [InlineData(GameVersion.PLA, false)]
    [InlineData(GameVersion.ZA, false)]
    public void The_field_stands_at_this_Pokemons_level_without_its_own_kind(GameVersion game, bool known)
    {
        using var session = Open(game);
        var all = StrategyService.FieldOf(session, new SpeciesForm(0, 0), 5, 50);
        Assert.Equal(known, all is not null);
        if (all is null) return;
        Assert.InRange(all.Mons.Count, 10, 40);
        var first = all.Mons[0].Mon;
        var others = StrategyService.FieldOf(session, first, 5, 50)!;
        Assert.DoesNotContain(others.Mons, mon => mon.Mon.Species == first.Species);
        Assert.True(StrategyService.FieldOf(session, first, 5, 100)!.Mons[0].Value > others.Mons[0].Value);
    }

    [Fact]
    public void The_base_stats_of_a_slot_are_its_forms_own()
    {
        using var session = Open(GameVersion.UM);
        session.SetEntity(0, 0, new PK7 { Species = (int)Species.Ninetales, Form = 1, CurrentLevel = 50, Version = GameVersion.UM });
        Assert.Equal(new BaseStats(73, 67, 75, 81, 100, 109), session.GetBaseStatsAt(0, 0));
        Assert.Equal(new BaseStats(73, 76, 75, 81, 100, 100), session.GetBaseStats((int)Species.Ninetales));
    }
}
