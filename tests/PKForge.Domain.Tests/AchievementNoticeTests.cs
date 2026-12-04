using PKForge.Domain.Achievements;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The unlock notice: one line per achievement, one line for a burst, the first run and a
/// newer catalog said once; and every badge's item sprite is bundled with the app.</summary>
public sealed class AchievementNoticeTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    private static AchievementUnlocked U(string id) => new(AchievementCatalog.Find(id)!, At, false);

    private static AchievementEvaluation E(int newInCatalog = 0, int alreadyEarned = 0, bool firstRun = false, params string[] ids) =>
        new([.. ids.Select(U)], newInCatalog, alreadyEarned, firstRun);

    [Fact]
    public void One_or_two_unlocks_are_one_line_each_in_their_tier()
    {
        var lines = AchievementNotice.Lines(E(ids: ["shiny-first", "champ-every-gen"]));
        Assert.Equal(["Achievement: Something Sparkles", "Achievement: Champion of Every Era"], lines.Select(l => l.Text));
        Assert.Equal([AchievementTier.Bronze, AchievementTier.Platinum], lines.Select(l => l.Tier));
        Assert.Equal(["BRONZE ACHIEVEMENT", "PLATINUM ACHIEVEMENT"], lines.Select(l => l.Caption));
        Assert.Equal(["Something Sparkles", "Champion of Every Era"], lines.Select(l => l.Title));
        Assert.Equal(lines.Select(l => AchievementCatalog.All.First(a => a.Title == l.Title).Icon), lines.Select(l => l.Icon));
        Assert.All(lines, l => Assert.Null(l.RewardTag));
    }

    [Fact]
    public void More_than_two_unlocks_collapse_into_one_line_in_the_highest_tier()
    {
        var line = Assert.Single(AchievementNotice.Lines(E(ids: ["shiny-first", "shiny-100", "dex-kanto"])));
        Assert.Equal("3 achievements unlocked", line.Text);
        Assert.Equal("ACHIEVEMENTS", line.Caption);
        Assert.Equal("3 unlocked", line.Title);
        Assert.Equal(AchievementTier.Gold, line.Tier);
    }

    [Fact]
    public void The_first_run_is_one_summary_line()
    {
        var line = Assert.Single(AchievementNotice.Lines(E(firstRun: true, ids: ["shiny-first", "shiny-25"])));
        Assert.Equal("2 achievements already earned", line.Text);
        Assert.Equal("1 achievement already earned", Assert.Single(AchievementNotice.Lines(E(firstRun: true, ids: ["shiny-first"]))).Text);
        Assert.Empty(AchievementNotice.Lines(E(firstRun: true)));
    }

    [Fact]
    public void A_newer_catalog_is_one_line()
    {
        var line = Assert.Single(AchievementNotice.Lines(E(newInCatalog: 4, alreadyEarned: 1, ids: ["shiny-first", "dex-kanto"])));
        Assert.Equal("4 new achievements, 1 already earned", line.Text);
        Assert.Equal("4 new, 1 earned", line.Title);
        var quiet = Assert.Single(AchievementNotice.Lines(E(newInCatalog: 1)));
        Assert.Equal("1 new", quiet.Title);
        Assert.Equal(AchievementCatalog.FallbackIcon, quiet.Icon);
        Assert.Equal("1 new achievement, 0 already earned", Assert.Single(AchievementNotice.Lines(E(newInCatalog: 1))).Text);
    }

    [Fact]
    public void Every_badge_icon_is_a_bundled_item_sprite()
    {
        var items = Path.Combine(RepoRoot(), "src", "PKForge.App", "Resources", "UI", "items");
        Assert.All(AchievementCatalog.All, a => Assert.True(File.Exists(Path.Combine(items, a.Icon + ".png")), $"{a.Id}: {a.Icon}.png"));
        // What the screen falls back to when an icon is missing must be bundled too.
        Assert.True(File.Exists(Path.Combine(items, AchievementCatalog.FallbackIcon + ".png")));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "PKForge.sln"))) return dir.FullName;
        throw new InvalidOperationException("repo root not found");
    }
}
