using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The arithmetic behind the tuning window: what each part of a stat brings, how far a number goes, and the sets offered.</summary>
public sealed class TuningTests
{
    private const int Hp = 0, Atk = 1, Def = 2, SpA = 3, SpD = 4, Spe = 5;
    private static readonly TuneLimits Modern = TuneLimits.For(9, new TrainingCaps(31, 252));
    private static readonly TuneLimits Classic = TuneLimits.For(4, new TrainingCaps(31, 255));
    private static readonly TuneLimits GameBoy = TuneLimits.For(2, new TrainingCaps(15, 65535));
    private static readonly BaseStats Flygon = new(80, 100, 80, 80, 80, 100);

    private static TuneValues Values(int[] ivs, int[] training, int level = 78, int nature = 13) => new(level, nature, ivs, training);
    private static int[] All(int value) => [value, value, value, value, value, value];
    private static FormulaBench Bench(TuneValues values, TuneLimits? limits = null) => new(Flygon, values, limits ?? Modern, new(false, 0, 0));

    [Fact]
    public void The_shares_of_a_stat_add_up_to_it_whichever_part_is_counted_last()
    {
        var random = new Random(7);
        for (var i = 0; i < 300; i++)
        {
            var values = Values([.. All(0).Select(_ => random.Next(32))], [.. All(0).Select(_ => random.Next(253))], random.Next(1, 101), random.Next(25));
            var bench = Bench(values);
            foreach (var tuned in Enum.GetValues<TunePart>())
            {
                var shares = TuneMath.Shares(bench, values, tuned);
                Assert.Equal(4, shares.Count);
                Assert.Equal(bench.Stats(values), Enumerable.Range(0, 6).Select(stat => shares.Values.Sum(share => share[stat])));
            }
        }
    }

    [Fact]
    public void The_part_being_tuned_is_what_the_stat_would_lose_without_it()
    {
        var values = Values(All(31), [0, 0, 0, 0, 0, 252], 100);
        var bench = Bench(values);
        var without = bench.Stats(values with { Training = All(0) });
        Assert.Equal(bench.Stats(values)[Spe] - without[Spe], TuneMath.Shares(bench, values, TunePart.Training)[TunePart.Training][Spe]);
        // Jolly multiplies what the training gives too, once it is the last thing counted.
        var nature = TuneMath.Shares(bench, values, TunePart.Nature)[TunePart.Nature][Spe];
        Assert.True(nature > TuneMath.Shares(bench, values, TunePart.Training)[TunePart.Nature][Spe]);
    }

    [Fact]
    public void EVs_step_to_multiples_of_four_and_stop_at_what_is_left()
    {
        var values = Values(All(31), [0, 252, 0, 0, 5, 200]);
        Assert.Equal(53, Modern.Left(values));
        Assert.Equal(204, TuneMath.Step(Modern, values, TunePart.Training, Spe, 1));
        Assert.Equal(212, TuneMath.Step(Modern, values, TunePart.Training, Spe, 3));
        Assert.Equal(196, TuneMath.Step(Modern, values, TunePart.Training, Spe, -1));
        Assert.Equal(8, TuneMath.Step(Modern, values, TunePart.Training, SpD, 1));
        Assert.Equal(4, TuneMath.Step(Modern, values, TunePart.Training, SpD, -1));
        Assert.Equal(252, TuneMath.Step(Modern, values, TunePart.Training, Atk, 1));
        Assert.Equal(0, TuneMath.Step(Modern, values, TunePart.Training, Hp, -1));
        // 53 left: a stat at 0 goes to 53 at most.
        Assert.Equal(53, TuneMath.Reach(Modern, values, TunePart.Training, Hp));
        Assert.Equal(53, TuneMath.Step(Modern, values, TunePart.Training, Hp, 20));
    }

    [Fact]
    public void The_old_games_store_255_and_a_step_stops_at_252()
    {
        var values = Values(All(31), [255, 248, 0, 0, 0, 0]);
        Assert.Equal(252, TuneMath.Step(Classic, values, TunePart.Training, Atk, 1));
        Assert.Equal(255, TuneMath.Step(Classic, values, TunePart.Training, Hp, 1));
        Assert.Equal(252, TuneMath.Step(Classic, values, TunePart.Training, Hp, -1));
        Assert.Equal(0, TuneMath.Round(Classic, values, TunePart.Training, Hp, 1));
    }

    [Fact]
    public void Too_many_EVs_can_only_come_down()
    {
        var values = Values(All(31), [252, 252, 0, 0, 0, 18]);
        Assert.Equal(-12, Modern.Left(values));
        Assert.Equal(18, TuneMath.Step(Modern, values, TunePart.Training, Spe, 1));
        Assert.Equal(16, TuneMath.Step(Modern, values, TunePart.Training, Spe, -1));
        Assert.Null(TuneMath.Round(Modern, values, TunePart.Training, Def, -1));
    }

    [Fact]
    public void An_end_goes_round_but_nothing_left_does_not()
    {
        var values = Values([31, 0, 12, 31, 31, 31], [252, 252, 0, 0, 0, 6]);
        Assert.Equal(0, TuneMath.Round(Modern, values, TunePart.IVs, Hp, 1));
        Assert.Equal(31, TuneMath.Round(Modern, values, TunePart.IVs, Atk, -1));
        Assert.Null(TuneMath.Round(Modern, values, TunePart.IVs, Def, 1));
        // Speed holds 6 and no EV is left: the arrow does nothing.
        Assert.Null(TuneMath.Round(Modern, values, TunePart.Training, Spe, 1));
        Assert.Null(TuneMath.Round(Modern, values, TunePart.Training, Def, -1));
        Assert.Equal(6, TuneMath.Round(Modern, values with { Training = [252, 252, 0, 0, 0, 0] }, TunePart.Training, Def, -1));
    }

    [Fact]
    public void Stat_experience_moves_by_2560_up_to_the_last_point()
    {
        var values = Values(All(15), All(65535), 50, 0);
        Assert.Null(GameBoy.Left(values));
        Assert.Equal(64000, TuneMath.Step(GameBoy, values, TunePart.Training, Atk, -1));
        Assert.Equal(65535, TuneMath.Step(GameBoy, values with { Training = All(64000) }, TunePart.Training, Atk, 1));
        Assert.Equal(393210, GameBoy.Whole(TunePart.Training, values));
        Assert.Equal(90, GameBoy.Whole(TunePart.IVs, values));
    }

    [Fact]
    public void In_the_Game_Boy_games_two_numbers_only_follow()
    {
        Assert.False(GameBoy.HasNature);
        Assert.False(GameBoy.Turns(TunePart.IVs, Hp));
        Assert.True(GameBoy.Turns(TunePart.Training, Hp));
        Assert.False(GameBoy.Turns(TunePart.IVs, SpD));
        Assert.False(GameBoy.Turns(TunePart.Training, SpD));
        var set = TuneMath.Set(GameBoy, Values([0, 0, 0, 0, 0, 0], All(0)), TunePart.IVs, SpA, 15);
        Assert.Equal([1, 0, 0, 15, 15, 0], set.IVs);
        set = TuneMath.Set(GameBoy, set, TunePart.IVs, Atk, 11);
        Assert.Equal([9, 11, 0, 15, 15, 0], set.IVs);
        Assert.Equal([0, 0, 0, 2560, 2560, 0], TuneMath.Set(GameBoy, set, TunePart.Training, SpA, 2560).Training);
    }

    [Fact]
    public void A_better_IV_leaves_less_room_for_Grit()
    {
        Assert.Equal([10, 10, 9, 9, 8, 8, 7], ((int[])[0, 19, 20, 25, 26, 30, 31]).Select(GritMath.Most));
        var values = Values([0, 0, 0, 0, 0, 0], All(10));
        var raised = TuneMath.Set(TuneLimits.Grit, values, TunePart.IVs, SpA, 31);
        Assert.Equal([10, 10, 10, 7, 10, 10], raised.Training);
        Assert.Equal(7, TuneMath.Step(TuneLimits.Grit, raised, TunePart.Training, SpA, 1));
        // Going back down doesn't give it back by itself.
        Assert.Equal(7, TuneMath.Set(TuneLimits.Grit, raised, TunePart.IVs, SpA, 0).Training[SpA]);
    }

    [Fact]
    public void A_game_with_two_Speed_IVs_goes_from_one_to_the_other()
    {
        var limits = Classic with { IvChoices = [[31], [31], [31], [31], [31], [0, 31]] };
        var values = Values(All(31), All(0));
        Assert.False(limits.Turns(TunePart.IVs, Atk));
        Assert.True(limits.Turns(TunePart.IVs, Spe));
        Assert.Equal(0, TuneMath.Step(limits, values, TunePart.IVs, Spe, -1));
        Assert.Equal(31, TuneMath.Step(limits, values with { IVs = [31, 31, 31, 31, 31, 0] }, TunePart.IVs, Spe, 1));
        Assert.Equal(31, TuneMath.Step(limits, values, TunePart.IVs, Atk, -1));
        Assert.Equal(["Full Speed", "No Speed"], ReadySets.IVs(limits, values, _ => values.IVs).Select(set => set.Name));
    }

    [Fact]
    public void A_locked_part_does_not_move()
    {
        var limits = Modern.Locked(TuneLimits.OnlyInABox) with { IvWhy = null };
        var values = Values(All(10), All(0));
        Assert.Equal(TuneLimits.OnlyInABox, limits.Why(TunePart.Training));
        Assert.Equal(0, TuneMath.Step(limits, values, TunePart.Training, Atk, 1));
        Assert.Null(TuneMath.Round(limits, values, TunePart.Training, Atk, -1));
        Assert.Equal(11, TuneMath.Step(limits, values, TunePart.IVs, Atk, 1));
    }

    [Fact]
    public void What_is_needed_to_pass_a_value_is_the_fewest_that_does()
    {
        var values = Values(All(31), [0, 0, 0, 0, 0, 152]);
        var bench = Bench(values);
        var now = bench.Stats(values)[Spe];
        for (var target = now; target < now + 25; target++)
        {
            if (TuneMath.Need(bench, values, TunePart.Training, Spe, target) is not { } need)
            {
                Assert.True(target >= TuneMath.Best(bench, values)[Spe]);
                continue;
            }
            Assert.True(bench.Stats(TuneMath.Set(Modern, values, TunePart.Training, Spe, need))[Spe] > target);
            Assert.True(bench.Stats(TuneMath.Set(Modern, values, TunePart.Training, Spe, need - 4))[Spe] <= target);
        }
        Assert.Null(TuneMath.Need(bench, values, TunePart.Training, Spe, 999));
        // It never asks for less than there is.
        Assert.Equal(152, TuneMath.Need(bench, values, TunePart.Training, Spe, 1));
    }

    [Fact]
    public void The_best_of_each_stat_is_reached_and_never_passed()
    {
        var random = new Random(11);
        for (var i = 0; i < 100; i++)
        {
            var values = Values([.. All(0).Select(_ => random.Next(32))], [.. All(0).Select(_ => random.Next(253))], random.Next(1, 101), random.Next(25));
            var bench = Bench(values);
            var best = TuneMath.Best(bench, values);
            for (var stat = 0; stat < 6; stat++)
            {
                Assert.True(bench.Stats(values)[stat] <= best[stat]);
                var full = TuneMath.Set(Modern, TuneMath.Set(Modern, values, TunePart.IVs, stat, 31), TunePart.Training, stat, 252);
                Assert.Equal(best[stat], bench.Stats(full)[stat]);
            }
        }
    }

    [Fact]
    public void Ready_made_spreads_never_ask_for_more_than_there_is()
    {
        var now = Values(All(31), All(0));
        var spreads = ReadySets.Training(Modern, now);
        Assert.Equal(["Fast strong", "Fast special", "Bulky special", "Bulky strong", "Bulky fast", "Special wall", "Wall", "None at all"], spreads.Select(set => set.Name));
        Assert.All(spreads, set => Assert.True(set.Values.Sum() is 508 or 0 && set.Values.All(ev => ev is 0 or 4 or 252)));
        Assert.Equal([4, 252, 0, 0, 0, 252], spreads[0].Values);

        Assert.Equal(["All of it", "None at all"], ReadySets.Training(GameBoy, now).Select(set => set.Name));
        Assert.Equal(All(65535), ReadySets.Training(GameBoy, now)[0].Values);
        Assert.Equal(All(200), ReadySets.Training(TuneLimits.Awakening, now)[0].Values);
        Assert.Equal([7, 10, 9, 8, 7, 7], ReadySets.Training(TuneLimits.Grit, now with { IVs = [31, 0, 20, 26, 31, 31] })[0].Values);
        var stray = ReadySets.Training(TuneLimits.Awakening with { StrayEVs = true }, now with { Training = All(12) });
        Assert.True(stray[^1].DropsEVs);
        Assert.Equal(All(12), stray[^1].Values);
    }

    [Fact]
    public void Ready_made_IVs_end_with_the_Hidden_Power_types()
    {
        var now = Values([30, 31, 30, 31, 30, 31], All(0));
        var sets = ReadySets.IVs(Modern, now, type => type == 3 ? null : All(type));
        Assert.Equal(19, sets.Count);
        Assert.Equal(["All 31", "No Attack", "No Speed", "Fighting"], sets.Take(4).Select(set => set.Name));
        Assert.Equal([31, 0, 31, 31, 31, 31], sets[1].Values);
        Assert.Equal([31, 31, 31, 31, 31, 0], sets[2].Values);
        Assert.Equal(Enumerable.Range(1, 16).Select(type => (int?)type), sets.Skip(3).Select(set => set.Type));
        // One that can't be reached stays in its place, and changes nothing.
        Assert.False(sets[5].Reachable);
        Assert.Equal(now.IVs, sets[5].Values);
        Assert.Equal(3, ReadySets.IVs(Modern, now, null).Count);

        var old = ReadySets.IVs(GameBoy, now with { IVs = All(4) }, _ => [0, 15, 14, 13, 2, 11]);
        Assert.Equal(17, old.Count);
        Assert.Equal("All 15", old[0].Name);
        // The HP DV and Sp. Def are made of the others.
        Assert.Equal([11, 15, 14, 13, 13, 11], old[1].Values);
    }

    [Fact]
    public void A_number_turned_in_place_goes_to_what_is_left_and_back_to_its_least()
    {
        var now = Values(All(20), [252, 200, 0, 0, 0, 0]);
        Assert.Equal(58, TuneMath.Turn(Modern, now, TunePart.Training, 5, 2));
        Assert.Equal(200, TuneMath.Turn(Modern, now with { Training = [252, 200, 58, 0, 0, 0] }, TunePart.Training, 1, 2));
        Assert.Equal(0, TuneMath.Turn(Modern, now, TunePart.Training, 1, -2));
        Assert.Equal((31, 21, 19), (TuneMath.Turn(Modern, now, TunePart.IVs, 1, 2), TuneMath.Turn(Modern, now, TunePart.IVs, 1, 1), TuneMath.Turn(Modern, now, TunePart.IVs, 1, -1)));
        // What only follows doesn't turn.
        Assert.Equal(8, TuneMath.Turn(GameBoy, now with { IVs = All(8) }, TunePart.IVs, 0, 2));
        Assert.Equal(8, TuneMath.Turn(GameBoy, now with { IVs = All(8) }, TunePart.IVs, 4, 2));
    }

    [Fact]
    public void Only_what_changed_is_handed_back()
    {
        var before = Values(All(20), All(4), 50, 3);
        Assert.Equal(new TuneChange(null, null), TuneChange.Between(Modern, before, before with { IVs = All(20) }));
        var level = TuneChange.Between(Modern, before, before with { Level = 51 });
        Assert.Equal((new EntityEdit(Level: 51), null), (level.Edit, level.Potential));
        var evs = TuneChange.Between(Modern, before, before with { Training = All(8) });
        Assert.Equal(All(8), evs.Edit!.EVs);
        Assert.Null(evs.Edit.IVs);

        // AVs and Grit have a place of their own, and the EVs stay out of it.
        var candies = TuneChange.Between(TuneLimits.Awakening, before, before with { Training = All(8) });
        Assert.Null(candies.Edit);
        Assert.Equal(All(8), candies.Potential!.Awakening);
        var grit = TuneChange.Between(TuneLimits.Grit, before, before with { IVs = All(31), Training = All(7) });
        Assert.Equal(All(31), grit.Edit!.IVs);
        Assert.Null(grit.Edit.EVs);
        Assert.Equal(All(7), grit.Potential!.Ganbaru);
        Assert.Equal(All(0), TuneChange.Between(TuneLimits.Awakening, before, before, dropsEVs: true).Edit!.EVs);
    }
}
