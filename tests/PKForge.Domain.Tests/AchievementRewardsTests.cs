using System.Text.RegularExpressions;
using PKForge.Domain.Achievements;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The reward table: stable keys that resolve to real achievements, a reward earned
/// exactly when all its achievements are, the anti-cheat rule on tiers, and the notice that says
/// a reward came with an unlock.</summary>
public sealed partial class AchievementRewardsTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    [GeneratedRegex("^[a-z]+:[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Key();

    [Fact]
    public void Keys_are_unique_kebab_and_named_after_their_kind()
    {
        var keys = AchievementRewards.All.Select(r => r.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, key => Assert.Matches(Key(), key));
        Assert.All(AchievementRewards.All.Where(r => r.Kind == RewardKind.Theme), r => Assert.StartsWith(AchievementRewards.ThemePrefix, r.Key));
        Assert.Equal(AchievementRewards.All.Count, AchievementRewards.All.Select(r => r.Name).Distinct().Count());
    }

    [Fact]
    public void Every_reward_asks_for_real_achievements()
    {
        Assert.All(AchievementRewards.All, r =>
        {
            Assert.NotEmpty(r.Requires);
            Assert.Equal(r.Requires.Count, r.Requires.Distinct(StringComparer.Ordinal).Count());
            Assert.All(r.Requires, id => Assert.True(AchievementCatalog.Find(id) is { Retired: false }, $"{r.Key} asks for {id}"));
            Assert.InRange(r.Name.Length, 3, 32);
            Assert.InRange(r.Hint.Length, 3, 26);
        });
    }

    [Fact]
    public void A_platinum_reward_asks_for_an_activity_achievement()
    {
        // Collection achievements can be faked by an edit: they gate Bronze to Gold rewards only,
        // but for the exceptions the table names on purpose.
        Assert.All(AchievementRewards.All.Where(r => !AchievementRewards.CollectionPlatinum.Contains(r.Key)), r =>
        {
            var gates = r.Requires.Select(id => AchievementCatalog.Find(id)!).ToList();
            if (gates.Any(a => a.Tier == AchievementTier.Platinum))
                Assert.Contains(gates, a => a.Kind == AchievementKind.Activity);
        });
    }

    [Fact]
    public void The_gengar_themes_ask_for_their_gengars()
    {
        Assert.Equal(["bank-gengar"], AchievementRewards.Find("theme:gengar")!.Requires);
        Assert.Equal(["shiny-gengar-gengarite"], AchievementRewards.Find("theme:gengar-shiny-mega")!.Requires);
        Assert.Equal("Gengar theme", AchievementRewards.Find(AchievementRewards.Theme("gengar"))!.Name);
        Assert.Equal(["theme:gengar"], AchievementRewards.For("bank-gengar").Select(r => r.Key));
        Assert.Empty(AchievementRewards.For("dex-kanto"));
    }

    [Fact]
    public void The_shiny_scenes_ask_for_their_shinies()
    {
        Assert.Equal(["shiny-altaria"], AchievementRewards.Find("theme:cloudy-shiny")!.Requires);
        Assert.Equal(["shiny-umbreon"], AchievementRewards.Find("theme:moonlight-shiny")!.Requires);
    }

    [Fact]
    public void The_delta_themes_ask_for_their_rayquazas()
    {
        Assert.Equal(["bank-rayquaza-dragon-ascent"], AchievementRewards.Find("theme:delta")!.Requires);
        Assert.Equal(["shiny-rayquaza"], AchievementRewards.Find("theme:delta-shiny")!.Requires);
    }

    [Fact]
    public void The_collection_platinum_exceptions_are_real_and_few()
    {
        Assert.Equal(["theme:arceus"], AchievementRewards.CollectionPlatinum);
        Assert.All(AchievementRewards.CollectionPlatinum, key => Assert.NotNull(AchievementRewards.Find(key)));
    }

    [Theory]
    [InlineData("pokeball", "starters-all", "Poké Ball theme")]
    [InlineData("masterball", "starters-all-shiny", "Master Ball theme")]
    [InlineData("rainbow", "bank-tin-tower", "Rainbow theme")]
    [InlineData("cloudy", "bank-cloud-pair", "Cloudy theme")]
    [InlineData("seasons", "park-days-30", "Seasons theme")]
    [InlineData("pokewalker", "walker-every-course", "Pokéwalker theme")]
    [InlineData("kindred", "park-inner-circle", "Kindred theme")]
    [InlineData("arceus", "dex-national", "Arceus theme")]
    public void The_22_themes_ask_for_their_achievements(string theme, string achievement, string name)
    {
        var reward = AchievementRewards.Find(AchievementRewards.Theme(theme))!;
        Assert.Equal(RewardKind.Theme, reward.Kind);
        Assert.Equal([achievement], reward.Requires);
        Assert.Equal(name, reward.Name);
        Assert.False(reward.Secret);
        Assert.Contains(reward, AchievementRewards.For(achievement));
        Assert.True(AchievementRewards.IsUnlocked(reward.Key, id => id == achievement));
    }

    [Theory]
    [InlineData("sparkle", "shiny-100", "Sparkle theme", false)]
    [InlineData("underground", "park-archaeologist", "Underground theme", false)]
    [InlineData("origin", "secret-hall-of-origin", "Origin theme", true)]
    [InlineData("best-friend", "secret-best-buddy", "Best Friend theme", true)]
    public void The_23_themes_ask_for_their_achievements(string theme, string achievement, string name, bool secret)
    {
        var reward = AchievementRewards.Find(AchievementRewards.Theme(theme))!;
        Assert.Equal(RewardKind.Theme, reward.Kind);
        Assert.Equal([achievement], reward.Requires);
        Assert.Equal(name, reward.Name);
        Assert.Equal(secret, reward.Secret);
        Assert.True(AchievementRewards.IsUnlocked(reward.Key, id => id == achievement));
    }

    [Theory]
    [InlineData("sakura", "park-day-1")]
    [InlineData("mint", "park-befriend-1")]
    [InlineData("sepia", "explore-gens-3")]
    [InlineData("ocean", "event-first")]
    [InlineData("lavender-town", "bank-mimikyu")]
    [InlineData("viridian", "dex-caught-50")]
    [InlineData("hacker", "explore-romhack")]
    [InlineData("pumpkin", "shiny-first")]
    public void The_palette_themes_are_gentle_bronze_rewards(string theme, string achievement)
    {
        var reward = AchievementRewards.Find(AchievementRewards.Theme(theme))!;
        Assert.Equal([achievement], reward.Requires);
        Assert.Equal(AchievementTier.Bronze, AchievementCatalog.Find(achievement)!.Tier);
        Assert.False(reward.Secret);
        Assert.True(AchievementRewards.IsUnlocked(reward.Key, id => id == achievement));
    }

    public static TheoryData<string> Keys => [.. AchievementRewards.All.Select(r => r.Key)];

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_reward_is_unlocked_iff_all_its_achievements_are(string key)
    {
        var reward = AchievementRewards.Find(key)!;
        var all = reward.Requires.ToHashSet(StringComparer.Ordinal);
        Assert.True(AchievementRewards.IsUnlocked(key, all.Contains));
        Assert.False(AchievementRewards.IsUnlocked(key, _ => false));
        // Every achievement but one: still locked, whichever is missing.
        foreach (var missing in reward.Requires)
            Assert.False(AchievementRewards.IsUnlocked(key, id => id != missing && all.Contains(id)));
        // Everything else earned does not help.
        var others = AchievementCatalog.All.Select(a => a.Id).Where(id => !all.Contains(id)).ToHashSet(StringComparer.Ordinal);
        Assert.False(AchievementRewards.IsUnlocked(key, others.Contains));
    }

    [Fact]
    public void A_reward_of_several_achievements_needs_them_all()
    {
        var pair = new AchievementReward("theme:test", RewardKind.Theme, ["bank-gengar", "bank-mimikyu"], "Test theme", "Have both");
        Assert.False(pair.IsEarned(id => id == "bank-gengar"));
        Assert.False(pair.IsEarned(id => id == "bank-mimikyu"));
        Assert.True(pair.IsEarned(id => id is "bank-gengar" or "bank-mimikyu"));
    }

    [Fact]
    public void An_unknown_key_is_never_unlocked()
    {
        Assert.False(AchievementRewards.IsUnlocked("theme:nothing", _ => true));
        Assert.False(AchievementRewards.IsUnlocked("", _ => true));
        Assert.Null(AchievementRewards.Find(null));
    }

    [Fact]
    public void Evaluate_says_which_rewards_its_unlocks_completed()
    {
        var book = new AchievementBook();
        var gengar = AchievementFacts.Empty with { BankSpecies = new HashSet<int> { AchievementCatalog.Gengar } };
        var result = AchievementRules.Evaluate(book, gengar, At, false);
        Assert.Equal(["theme:gengar"], result.Rewards.Select(r => r.Key));

        // Gengar already earned: a first shiny completes only its own reward.
        var shiny = gengar with { BankShinies = 1, BankShinySpecies = new HashSet<int> { 25 } };
        Assert.Equal(["theme:pumpkin"], AchievementRules.Evaluate(book, shiny, At, false).Rewards.Select(r => r.Key));
        // Everything already earned: the next evaluation completes nothing.
        Assert.Empty(AchievementRules.Evaluate(book, shiny, At, false).Rewards);
        Assert.Empty(AchievementRules.Evaluate(new AchievementBook(), AchievementFacts.Empty with { Walks = 0 }, At, false).Rewards);
    }

    [Fact]
    public void The_notice_says_the_reward_on_the_unlock_line()
    {
        var earned = new AchievementUnlocked(AchievementCatalog.Find("bank-gengar")!, At, false);
        var gengar = AchievementRewards.Find("theme:gengar")!;
        var line = Assert.Single(AchievementNotice.Lines(new AchievementEvaluation([earned], 0, 0, false) { Rewards = [gengar] }));
        Assert.Equal("Achievement: Shadow Friend · Gengar theme unlocked", line.Text);

        // Two unlocks: the reward goes on its own achievement's line only.
        var other = new AchievementUnlocked(AchievementCatalog.Find("shiny-first")!, At, false);
        var lines = AchievementNotice.Lines(new AchievementEvaluation([earned, other], 0, 0, false) { Rewards = [gengar] });
        Assert.Equal(["Achievement: Shadow Friend · Gengar theme unlocked", "Achievement: Something Sparkles"], lines.Select(l => l.Text));

        // A burst, the first run and a newer catalog keep one line, the reward at its end.
        var burst = AchievementNotice.Lines(new AchievementEvaluation([earned, other, other], 0, 0, false) { Rewards = [gengar] });
        Assert.Equal("3 achievements unlocked · Gengar theme unlocked", Assert.Single(burst).Text);
        var first = AchievementNotice.Lines(new AchievementEvaluation([earned], 0, 0, true) { Rewards = [gengar, AchievementRewards.Find("theme:gengar-shiny-mega")!] });
        Assert.Equal("1 achievement already earned · 2 rewards unlocked", Assert.Single(first).Text);
        var grown = AchievementNotice.Lines(new AchievementEvaluation([earned], 17, 1, false) { Rewards = [gengar] });
        Assert.Equal("17 new achievements, 1 already earned · Gengar theme unlocked", Assert.Single(grown).Text);
    }
}
