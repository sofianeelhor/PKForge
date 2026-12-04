using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The Seasons theme's pick: the calendar's quarters, by month alone.</summary>
public sealed class ThemeSeasonsTests
{
    [Theory]
    [InlineData(1, Season.Winter)]
    [InlineData(2, Season.Winter)]
    [InlineData(3, Season.Spring)]
    [InlineData(4, Season.Spring)]
    [InlineData(5, Season.Spring)]
    [InlineData(6, Season.Summer)]
    [InlineData(7, Season.Summer)]
    [InlineData(8, Season.Summer)]
    [InlineData(9, Season.Autumn)]
    [InlineData(10, Season.Autumn)]
    [InlineData(11, Season.Autumn)]
    [InlineData(12, Season.Winter)]
    public void Each_month_has_its_season(int month, Season season) => Assert.Equal(season, ThemeSeasons.Of(month));

    [Fact]
    public void Every_season_gets_three_months()
    {
        var counts = Enumerable.Range(1, 12).GroupBy(ThemeSeasons.Of).ToDictionary(g => g.Key, g => g.Count());
        Assert.All(Enum.GetValues<Season>(), s => Assert.Equal(3, counts[s]));
    }

    [Fact]
    public void The_backdrop_is_named_after_the_season()
    {
        Assert.Equal("seasons_spring", ThemeSeasons.Backdrop("seasons", 5));
        Assert.Equal("seasons_summer", ThemeSeasons.Backdrop("seasons", 7));
        Assert.Equal("seasons_autumn", ThemeSeasons.Backdrop("seasons", 10));
        Assert.Equal("seasons_winter", ThemeSeasons.Backdrop("seasons", 12));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void A_month_out_of_range_is_refused(int month) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ThemeSeasons.Of(month));
}
