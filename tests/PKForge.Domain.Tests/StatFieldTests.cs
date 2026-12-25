using PKForge.Domain;
using PKForge.Domain.Strategy;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>What a stat stands against: the format's most seen Pokémon at the level asked for.</summary>
public sealed class StatFieldTests
{
    private static readonly BaseStats Tusk = new(115, 131, 131, 53, 53, 87);

    private static StatFieldMon One(string format, int stat, int level, BaseStats bases)
    {
        var pack = StrategyData.Default;
        var usage = pack.Usage(format);
        var first = usage[0].Mon;
        return Assert.Single(StatTiers.Field(pack.Format(format)!, usage, mon => mon == first ? bases : null, stat, level));
    }

    [Fact]
    public void Speed_agrees_with_the_speed_screen()
    {
        var pack = StrategyData.Default;
        var format = pack.Format("gen9ou")!;
        BaseStats? Bases(SpeciesForm mon) => mon.Species == 984 ? Tusk : null;
        Assert.Equal(300, Assert.Single(StatTiers.Field(format, pack.Usage("gen9ou"), Bases, 5, 100)).Value); // Jolly 252, base 87
        Assert.Equal(152, Assert.Single(StatTiers.Field(format, pack.Usage("gen9ou"), Bases, 5, 50)).Value);
    }

    [Fact]
    public void Every_stat_follows_the_games_own_formula()
    {
        var pack = StrategyData.Default;
        var usage = pack.Usage("gen9ou");
        var spread = usage[0].Spreads[0].Value;
        var full = NatureStatMath.Compute(Tusk, 63, [31, 31, 31, 31, 31, 31], spread.EVs, spread.Nature);
        for (var stat = 0; stat < 6; stat++) Assert.Equal(full[stat], One("gen9ou", stat, 63, Tusk).Value);
    }

    [Fact]
    public void The_Game_Boy_games_are_taken_at_their_best()
    {
        // Tauros, base 75/100/95/70/70/110 with every DV and all the Stat Exp.
        var tauros = new BaseStats(75, 100, 95, 70, 70, 110);
        Assert.Equal([353, 298, 288, 238, 238, 318], Enumerable.Range(0, 6).Select(stat => One("gen1ou", stat, 100, tauros).Value));
    }

    [Fact]
    public void The_highest_come_first_and_one_the_game_lacks_is_left_out()
    {
        var pack = StrategyData.Default;
        var usage = pack.Usage("gen9ou");
        var list = StatTiers.Field(pack.Format("gen9ou")!, usage, mon => mon == usage[1].Mon ? null : new BaseStats(80, mon.Species % 100, 80, 80, 80, 80), 1, 100, top: 10);
        Assert.Equal(9, list.Count);
        Assert.Equal(list.OrderByDescending(mon => mon.Value).Select(mon => mon.Value), list.Select(mon => mon.Value));
        Assert.DoesNotContain(list, mon => mon.Mon == usage[1].Mon);
    }
}
