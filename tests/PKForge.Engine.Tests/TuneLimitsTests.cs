using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// What a game lets the player tune, against what its session really does: a part that is free is written and
/// reads back with the stats that were promised, a part that is held is refused and leaves the slot as it was.
/// Real hack saves only (.local-testdata, gitignored); a missing one skips.
/// </summary>
public sealed class TuneLimitsTests
{
    private static readonly StatPreviewService Service = new();

    public static TheoryData<string> Hacks =>
    [
        "romhacks/quetzal-9.1.sav", "romhacks/quetzal-bills.sav", "romhacks/soulgold.sav", "romhacks/lazarus.sav", "romhacks/emerald-seaglass.sav",
        "romhacks/perfect-emerald.sav", "romhacks/emerald-enhanced.sav", "romhacks/recharged-yellow.sav",
        "romhacks/boundless-black-2-issue98.sav",
        "romhacks/batch-2026-11-12/loose/Pokemon Fire Red Extended 3.5.3.sav",
        "romhacks/batch-2026-11-12/saves/saves/Pokemon - Elite Redux.sav",
        "romhacks/batch-2026-11-12/saves/saves/Pokemon - Emerald Exceeded.sav",
        "romhacks/batch-2026-11-12/romhack/romhack saves/Pokemon - GS Chronicles.sav",
        "thor/retroarch/mGBA/Radical-red-champ.sav",
        "thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm",
    ];

    /// <summary>The party, and the first filled places of the boxes.</summary>
    private static List<(int Box, int Slot)> Places(ISaveEngineSession session) =>
        [.. session.Snapshot.Slots.Where(slot => slot.Species is not null).OrderBy(slot => slot.Box).Select(slot => (slot.Box, slot.Slot)).Take(24)];

    private static TuneValues Moved(TuneLimits limits, TuneValues now, TunePart part)
    {
        int[] Turned(IReadOnlyList<int> values, Func<int, int> to) => [.. values.Select((value, stat) => limits.Turns(part, stat) || limits.Why(part) is not null ? to(stat) : value)];
        return part switch
        {
            TunePart.Level => now with { Level = now.Level == 63 ? 64 : 63 },
            TunePart.Nature => now with { Nature = (now.Nature + 7) % 25 },
            TunePart.IVs => now with { IVs = Turned(now.IVs, stat => limits.IvChoices is { } choices ? choices[stat].First(iv => iv != now.IVs[stat] || choices[stat].Count == 1) : (now.IVs[stat] + 9) % 32) },
            _ => now with { Training = Turned(now.Training, stat => now.Training[stat] == 80 ? 76 : 80) },
        };
    }

    private static EntityEdit Edit(TuneValues values, TunePart part) => part switch
    {
        TunePart.Level => new(Level: values.Level),
        TunePart.Nature => new(Nature: values.Nature),
        TunePart.IVs => new(IVs: values.IVs),
        _ => new(EVs: values.Training),
    };

    [Theory]
    [MemberData(nameof(Hacks))]
    public void A_hack_takes_what_is_free_and_refuses_what_is_held(string sample)
    {
        using var session = HackSaveDataHubTests.Open(sample);
        if (session is null) return;
        var benches = 0;
        foreach (var (box, slot) in Places(session))
            foreach (var part in Enum.GetValues<TunePart>())
            {
                var where = $"{sample} {box}/{slot} {part}";
                var limits = session.GetTuneLimits(box, slot);
                var detail = session.ReadEntity(box, slot);
                var bench = Service.BenchFor(session, box, slot);
                var now = new TuneValues(detail.Level, detail.Nature, detail.IVs, detail.EVs);
                var next = Moved(limits, now, part);
                if (limits.Why(part) is not null)
                {
                    var before = session.Serialize().ToArray();
                    var refused = Record.Exception(() => session.ApplyEdit(box, slot, Edit(next, part)));
                    Assert.True(refused is InvalidOperationException or NotSupportedException or ArgumentException, $"{where} was not refused");
                    Assert.True(session.Serialize().Span.SequenceEqual(before), $"{where} was refused but written");
                    continue;
                }
                var failed = Record.Exception(() => session.ApplyEdit(box, slot, Edit(next, part)));
                Assert.True(failed is null, $"{where}: {failed?.Message}");
                var after = session.ReadEntity(box, slot);
                Assert.True(next.Matches(new(after.Level, after.Nature, after.IVs, after.EVs)), $"{where} reads back otherwise");
                if (bench is null) continue;
                benches++;
                Assert.True(bench.Stats(next).SequenceEqual(after.Stats!), $"{where}: {string.Join(',', bench.Stats(next))} promised, {string.Join(',', after.Stats!)} written");
            }
        // Exceeded's IVs and EVs aren't read, so nothing can be promised there; everywhere else most can.
        if (session is not Exceeded.ExceededEngineSession && Places(session).Count > 0) Assert.True(benches > 0, sample);
    }

    [Theory]
    [InlineData("thor/retroarch/mGBA/Radical-red-champ.sav", 1024)] // Terapagos fought in another form: its stored stats are that form's
    [InlineData("thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm", 0)]
    [InlineData("romhacks/soulgold.sav", 0)]
    [InlineData("romhacks/boundless-black-2-issue98.sav", 0)]
    [InlineData("romhacks/recharged-yellow.sav", 0)]
    public void The_party_stats_the_hack_itself_stored_are_found_again(string sample, int but)
    {
        using var session = HackSaveDataHubTests.Open(sample);
        if (session is null) return;
        foreach (var slot in session.Snapshot.Slots.Where(slot => slot.Box == -1 && slot.Species is not null).Select(slot => slot.Slot))
        {
            var stored = session.ReadEntity(-1, slot);
            if (stored.Species == but) continue;
            var bench = Service.BenchFor(session, -1, slot);
            Assert.NotNull(bench);
            Assert.Equal(stored.Stats, bench.Stats(bench.Stored));
        }
    }

    [Theory]
    [InlineData("thor/retroarch/mGBA/Radical-red-champ.sav")]
    [InlineData("thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm")]
    public void A_nature_on_the_Specials_moves_the_right_one(string sample)
    {
        using var session = HackSaveDataHubTests.Open(sample);
        if (session is null) return;
        IReadOnlyList<int> With(Nature nature)
        {
            session.ApplyEdit(-1, 0, new EntityEdit(Nature: (int)nature));
            return session.ReadEntity(-1, 0).Stats!;
        }
        var (hardy, modest, calm) = (With(Nature.Hardy), With(Nature.Modest), With(Nature.Calm));
        Assert.Equal((hardy[3] * 11 / 10, hardy[4]), (modest[3], modest[4]));
        Assert.Equal((hardy[3], hardy[4] * 11 / 10), (calm[3], calm[4]));
    }

    [Fact]
    public void Exceeded_says_it_cannot_read_the_IVs_instead_of_showing_zeros()
    {
        using var session = HackSaveDataHubTests.Open("romhacks/batch-2026-11-12/saves/saves/Pokemon - Emerald Exceeded.sav");
        if (session is null) return;
        var limits = session.GetTuneLimits(-1, 0);
        Assert.False(limits.ValuesKnown);
        Assert.Equal(TuneLimits.OnlyInABox, limits.LevelWhy);
        Assert.Equal(TuneLimits.CantRead, limits.IvWhy);
        Assert.Null(Service.BenchFor(session, -1, 0));
    }

    [Fact]
    public void Elite_Redux_only_turns_the_Speed_IV()
    {
        using var session = HackSaveDataHubTests.Open("romhacks/batch-2026-11-12/saves/saves/Pokemon - Elite Redux.sav");
        if (session is null) return;
        var limits = session.GetTuneLimits(0, 0);
        Assert.Equal([false, false, false, false, false, true], Enumerable.Range(0, 6).Select(stat => limits.Turns(TunePart.IVs, stat)));
        Assert.True(limits.Turns(TunePart.Training, 1));
    }

    [Theory]
    [InlineData(GameVersion.RD, TrainingKind.StatExp, 15, 65535, null)]
    [InlineData(GameVersion.C, TrainingKind.StatExp, 15, 65535, null)]
    [InlineData(GameVersion.E, TrainingKind.EVs, 31, 255, 510)]
    [InlineData(GameVersion.B2, TrainingKind.EVs, 31, 255, 510)]
    [InlineData(GameVersion.UM, TrainingKind.EVs, 31, 252, 510)]
    [InlineData(GameVersion.GP, TrainingKind.Awakening, 31, 200, null)]
    [InlineData(GameVersion.PLA, TrainingKind.Grit, 31, 10, null)]
    [InlineData(GameVersion.ZA, TrainingKind.EVs, 31, 252, 510)]
    public void Each_official_game_trains_its_own_way(GameVersion game, TrainingKind kind, int iv, int most, int? total)
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(game);
        session.SetEntity(0, 0, StatBenchTests.Random(session.SaveFile, new Random(5)));
        var limits = session.GetTuneLimits(0, 0);
        Assert.Equal((kind, iv, most, total), (limits.Kind, limits.IvMax, limits.TrainingMax, limits.TrainingTotal));
        Assert.Equal(session.GetEntity(0, 0).MetLevel, limits.MetLevel);
        Assert.All(Enum.GetValues<TunePart>(), part => Assert.Null(limits.Why(part)));
        Assert.Equal(game is not (GameVersion.RD or GameVersion.C), limits.HasNature);
    }

    /// <summary>A number of the editor's page, turned to its most, to its least, one step, and put back: the slot holds just what the page says.</summary>
    [Theory]
    [InlineData(GameVersion.RD)]
    [InlineData(GameVersion.C)]
    [InlineData(GameVersion.E)]
    [InlineData(GameVersion.UM)]
    [InlineData(GameVersion.GP)]
    [InlineData(GameVersion.PLA)]
    [InlineData(GameVersion.VL)]
    public void A_cell_turned_and_put_back_leaves_the_numbers_it_showed(GameVersion game)
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(game);
        var random = new Random(23);
        for (var round = 0; round < 12; round++)
        {
            session.SetEntity(0, 0, StatBenchTests.Random(session.SaveFile, random));
            var limits = session.GetTuneLimits(0, 0);
            TuneValues Now() => TuneValues.Of(session, 0, 0, session.ReadEntity(0, 0), limits.Kind);
            void Apply(TuneChange change)
            {
                if (change.Edit is { } edit) session.ApplyEdit(0, 0, edit);
                if (change.Potential is { } potential) session.ApplyPotentialEdit(0, 0, potential);
            }
            var before = Now();
            foreach (var part in new[] { TunePart.IVs, TunePart.Training })
                for (var stat = 0; stat < 6; stat++)
                    foreach (var by in new[] { 2, -2, 1 })
                    {
                        var now = Now();
                        var next = TuneMath.Set(limits, now, part, stat, TuneMath.Turn(limits, now, part, stat, by));
                        if (!limits.Turns(part, stat)) continue;
                        Apply(TuneChange.Between(limits, now, next));
                        Assert.True(next.Matches(Now()), $"{game} {part} {stat} {by}: {string.Join(',', next.IVs)} {string.Join(',', next.Training)}, held {string.Join(',', Now().IVs)} {string.Join(',', Now().Training)}");
                    }
            Apply(TuneChange.Between(limits, Now(), before));
            Assert.True(before.Matches(Now()));
        }
    }

    // ── What an edit must take along ───────────────────────────────────────

    private static SaveEngineSession Hold(PKM pk, GameVersion game, int box = 0)
    {
        var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(game);
        pk.Version = game;
        pk.RefreshChecksum();
        session.SetEntity(box, 0, pk);
        return session;
    }

    [Fact]
    public void Grit_is_held_by_the_IV_of_its_own_stat()
    {
        var pk = new PA8 { Species = 25, CurrentLevel = 50 };
        SaveEngineSession.SetIVsFromAppOrder(pk, [31, 26, 20, 31, 0, 25]);
        using var session = Hold(pk, GameVersion.PLA);
        Assert.Equal([7, 8, 9, 7, 10, 9], session.GetPotential(0, 0).GanbaruMaximums);
        session.ApplyPotentialEdit(0, 0, new PotentialEdit(Ganbaru: [10, 10, 10, 10, 10, 10]));
        var after = (PA8)session.GetEntity(0, 0);
        Assert.Equal([7, 8, 9, 7, 10, 9], session.GetPotential(0, 0).Ganbaru);
        // PKHeX's own indexes put Speed before the two Specials.
        Assert.Equal([after.GV_HP, after.GV_ATK, after.GV_DEF, after.GV_SPE, after.GV_SPA, after.GV_SPD], Enumerable.Range(0, 6).Select(after.GetMaxGanbaru));
    }

    [Fact]
    public void A_better_IV_lowers_the_Grit_it_leaves_no_room_for()
    {
        using var session = Hold(new PA8 { Species = 25, CurrentLevel = 50, GV_SPA = 10, GV_SPE = 4, GV_HP = 10 }, GameVersion.PLA);
        session.ApplyEdit(0, 0, new EntityEdit(IVs: [0, 0, 0, 31, 0, 31]));
        Assert.Equal([10, 0, 0, 7, 0, 4], session.GetPotential(0, 0).Ganbaru);
    }

    [Fact]
    public void Lets_Go_keeps_its_CP_right_after_any_change()
    {
        using var session = Hold(new PB7 { Species = 25, CurrentLevel = 20 }, GameVersion.GP);
        void Right() => Assert.Equal(((PB7)session.GetEntity(0, 0)).CalcCP, ((PB7)session.GetEntity(0, 0)).Stat_CP);
        session.ApplyEdit(0, 0, new EntityEdit(Level: 60));
        Right();
        session.ApplyEdit(0, 0, new EntityEdit(IVs: [31, 31, 31, 31, 31, 31]));
        Right();
        session.ApplyEdit(0, 0, new EntityEdit(Nature: (int)Nature.Timid));
        Right();
        session.ApplyEdit(0, 0, new EntityEdit(Friendship: 255));
        Right();
        session.ApplyPotentialEdit(0, 0, new PotentialEdit(Awakening: [200, 200, 200, 200, 200, 200]));
        Right();
        Assert.True(((PB7)session.GetEntity(0, 0)).Stat_CP > 0);
    }

    [Fact]
    public void Awakening_and_hyper_training_reach_the_stored_stats()
    {
        using var letsGo = Hold(new PB7 { Species = 25, CurrentLevel = 50 }, GameVersion.GP);
        letsGo.ApplyPotentialEdit(0, 0, new PotentialEdit(Awakening: [0, 100, 0, 0, 0, 0]));
        Assert.Equal(letsGo.ReadEntity(0, 0).Stats![1], letsGo.GetEntity(0, 0).Stat_ATK);

        using var sword = Hold(new PK8 { Species = 25, CurrentLevel = 100 }, GameVersion.SW);
        sword.ApplyPotentialEdit(0, 0, new PotentialEdit(HyperTrained: [true, false, false, false, false, true]));
        Assert.Equal(sword.ReadEntity(0, 0).Stats![5], sword.GetEntity(0, 0).Stat_SPE);
    }

    [Fact]
    public void A_nature_no_personality_gives_is_refused_and_nothing_else_is_written()
    {
        // A genderless Pokémon stored as male: no personality can keep that.
        using var session = Hold(new PK4 { Species = (int)Species.Magnemite, Gender = 0, CurrentLevel = 30, PID = 0x1234_5678 }, GameVersion.Pt);
        var before = session.ExportSlot(0, 0).Data;
        var nature = (session.ReadEntity(0, 0).Nature + 1) % 25;
        var refused = Assert.Throws<InvalidOperationException>(() => session.ApplyEdit(0, 0, new EntityEdit(Level: 50, Nature: nature)));
        Assert.Contains("No personality", refused.Message);
        Assert.Equal(before, session.ExportSlot(0, 0).Data);
    }

    [Fact]
    public void Rerolling_a_nature_takes_the_stats_along_and_leaves_no_mint()
    {
        using var sword = Hold(new PK8 { Species = 25, CurrentLevel = 100, Nature = Nature.Hardy, StatAlignment = Nature.Hardy }, GameVersion.SW);
        Assert.True(sword.RerollNatureKeepShiny(0, 0, (int)Nature.Timid));
        var pk = sword.GetEntity(0, 0);
        Assert.Equal((Nature.Timid, Nature.Timid), (pk.Nature, pk.StatAlignment));
        Assert.Equal(sword.ReadEntity(0, 0).Stats![5], pk.Stat_SPE);

        sword.SetEntity(0, 0, new PK8 { Species = 25, CurrentLevel = 100, Nature = Nature.Hardy, StatAlignment = Nature.Jolly, Version = GameVersion.SW });
        Assert.True(sword.RerollNatureKeepShiny(0, 0, (int)Nature.Timid));
        Assert.Equal(Nature.Jolly, sword.GetEntity(0, 0).StatAlignment);
    }

    [Fact]
    public void Lets_Go_has_no_Hidden_Power()
    {
        using var letsGo = Hold(new PB7 { Species = 25, CurrentLevel = 20 }, GameVersion.GP);
        using var moon = Hold(new PK7 { Species = 25, CurrentLevel = 20 }, GameVersion.UM);
        int[] perfect = [31, 31, 31, 31, 31, 31];
        Assert.Null(new MonInfoService().GetHiddenPowerType(letsGo, perfect));
        Assert.Null(new MonInfoService().GetIVsForHiddenPower(letsGo, perfect, 9));
        Assert.Equal(16, new MonInfoService().GetHiddenPowerType(moon, perfect));
    }

    [Fact]
    public void The_level_knows_the_points_the_Pokemon_really_has()
    {
        using var session = Hold(new PK9 { Species = 25, EXP = 130_000 }, GameVersion.VL);
        var level = session.ReadEntity(0, 0).Level;
        var info = new MonInfoService().GetLevelInfo(session, 0, 0, level)!;
        Assert.Equal(130_000, info.ExpNow);
        Assert.InRange(info.ExpNow, info.ExpAtLevel, info.ExpForNext - 1);
        Assert.Equal(info.ExpForNext - 130_000, info.ExpLeft);
    }
}
