using System.Text.RegularExpressions;
using PKForge.Domain.Achievements;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The catalog: stable kebab ids, short plain words, nothing earned on an empty book,
/// secrets worth finding, and the rare gates kept for activity.</summary>
public sealed partial class AchievementCatalogTests
{
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Kebab();

    [Fact]
    public void Ids_are_unique_and_kebab_case()
    {
        var ids = AchievementCatalog.All.Select(a => a.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Matches(Kebab(), id));
    }

    [Fact]
    public void The_catalog_keeps_every_achievement()
    {
        // 64 in the first catalog, 17 more in catalog 2 and 13 more in catalog 3 (nights, real weather, languages, the
        // Game Boy pair, six purses, shiny Rayquaza, Altaria and Umbreon).
        Assert.Equal(94, AchievementCatalog.All.Count);
        Assert.Equal(64, AchievementCatalog.All.Count(a => a.Since == 1));
        Assert.Equal(17, AchievementCatalog.All.Count(a => a.Since == 2));
        Assert.Equal(13, AchievementCatalog.All.Count(a => a.Since == 3));
        string[] third = ["park-night-owl", "bank-globetrotter", "park-weather-watcher", "explore-retro-soul",
            "money-100k", "money-999k", "money-7m", "money-9m", "money-77m", "money-99m", "shiny-rayquaza", "shiny-altaria", "shiny-umbreon"];
        Assert.All(third, id => Assert.Equal(3, AchievementCatalog.Find(id)?.Since));
        Assert.Equal(AchievementKind.Activity, AchievementCatalog.Find("park-night-owl")!.Kind);
        Assert.Equal(AchievementKind.Activity, AchievementCatalog.Find("park-weather-watcher")!.Kind);
        Assert.All(third.Where(id => !id.StartsWith("park-", StringComparison.Ordinal)), id => Assert.Equal(AchievementKind.Collection, AchievementCatalog.Find(id)!.Kind));
        Assert.Equal(AchievementCatalog.Version, AchievementCatalog.All.Max(a => a.Since));
        Assert.All(AchievementCatalog.All, a => Assert.False(a.Retired));
    }

    [Fact]
    public void Titles_and_descriptions_are_short_plain_sentences()
    {
        Assert.All(AchievementCatalog.All, a =>
        {
            Assert.InRange(a.Title.Length, 3, 28);
            Assert.InRange(a.Description.Length, 10, 72);
            Assert.EndsWith(".", a.Description);
            Assert.DoesNotContain("  ", a.Description);
            Assert.False(string.IsNullOrWhiteSpace(a.Icon));
            Assert.True(a.Target > 0, a.Id);
        });
        Assert.Equal(AchievementCatalog.All.Count, AchievementCatalog.All.Select(a => a.Title).Distinct().Count());
    }

    [Fact]
    public void Nothing_is_earned_on_empty_facts()
    {
        Assert.All(AchievementCatalog.All, a => Assert.Equal(0, AchievementRules.Value(a, AchievementFacts.Empty)));
        var book = new AchievementBook();
        Assert.Empty(AchievementRules.Evaluate(book, AchievementFacts.Empty, DateTimeOffset.UnixEpoch, false).Unlocked);
        Assert.Empty(book.Unlocks);
    }

    [Fact]
    public void Every_secret_is_at_least_silver()
    {
        var secrets = AchievementCatalog.All.Where(a => a.Secret).ToList();
        Assert.Equal(7, secrets.Count);
        Assert.All(secrets, a => Assert.True(a.Tier >= AchievementTier.Silver, a.Id));
        Assert.All(secrets, a => Assert.Equal(AchievementCategory.Secrets, a.Category));
    }

    [Fact]
    public void No_category_is_empty()
    {
        foreach (var category in Enum.GetValues<AchievementCategory>())
            Assert.NotEmpty(AchievementCatalog.In(category));
    }

    [Theory]
    [InlineData("walker-steps-2m")]
    [InlineData("park-days-365")]
    [InlineData("walker-every-course")]
    [InlineData("secret-all-legends")]
    [InlineData("park-inner-circle")]
    public void The_rare_gates_are_activity_achievements(string id)
    {
        var achievement = AchievementCatalog.Find(id);
        Assert.NotNull(achievement);
        Assert.Equal(AchievementKind.Activity, achievement.Kind);
    }

    [Fact]
    public void The_pokewalker_and_poképark_shelves_hold_only_activity()
    {
        Assert.All(AchievementCatalog.In(AchievementCategory.Pokewalker), a => Assert.Equal(AchievementKind.Activity, a.Kind));
        Assert.All(AchievementCatalog.In(AchievementCategory.Pokepark), a => Assert.Equal(AchievementKind.Activity, a.Kind));
    }

    [Fact]
    public void Targets_follow_the_data_they_count()
    {
        Assert.Equal(20, AchievementCatalog.Find("walker-every-course")!.Target);
        Assert.Equal(7, AchievementCatalog.Find("secret-all-legends")!.Target);
        Assert.Equal(18, AchievementCatalog.Find("secret-hall-of-origin")!.Target);
        Assert.Equal(13, AchievementCatalog.Find("park-archaeologist")!.Target);
        Assert.Equal(1025, AchievementCatalog.Find("dex-national")!.Target);
        Assert.DoesNotContain("a worm", ParkLoot.Treasures);
        Assert.Equal(17, AchievementCatalog.Plates.Distinct().Count());
        Assert.Equal(103, AchievementCatalog.Find("dex-share-10")!.Target);
        Assert.Equal(513, AchievementCatalog.Find("dex-share-50")!.Target);
        Assert.Equal(11, AchievementCatalog.Find("ultra-beasts-all")!.Target);
        Assert.Equal(27, AchievementCatalog.Find("starters-all")!.Target);
    }

    [Fact]
    public void The_starters_are_nine_generations_of_three_lines_of_three()
    {
        Assert.Equal(27, AchievementCatalog.Starters.Distinct().Count());
        // Each line's three stages are numbered one after the other, and no two lines overlap.
        var stages = AchievementCatalog.Starters.SelectMany(first => new[] { first, first + 1, first + 2 }).ToList();
        Assert.Equal(81, stages.Distinct().Count());
        Assert.Contains(6, stages);      // Charizard
        Assert.Contains(914, stages);    // Quaquaval
        Assert.DoesNotContain(25, stages);
        Assert.DoesNotContain(133, stages);
        // Starters of the same generation sit in that generation's range.
        foreach (var (generation, first, last) in CollectionDex.GenRanges)
            Assert.Equal(3, AchievementCatalog.Starters.Count(s => s >= first && s + 2 <= last));
    }

    [Fact]
    public void A_shelf_page_holds_at_most_five_rows_of_stamps()
    {
        // The visa page does not scroll: past 20 stamps they would overlap on a handheld screen.
        foreach (var category in Enum.GetValues<AchievementCategory>())
            Assert.True(AchievementCatalog.In(category).Count <= 20, $"{category}: {AchievementCatalog.In(category).Count}");
    }
}
