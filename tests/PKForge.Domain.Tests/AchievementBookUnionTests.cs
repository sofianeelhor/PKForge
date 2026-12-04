using PKForge.Domain.Achievements;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Two achievement books as one: the earlier unlock wins, per-device counters keep their
/// larger side, sets and highs only grow, and merging is idempotent and the same either way round.</summary>
public sealed class AchievementBookUnionTests
{
    private static AchievementBook Phone()
    {
        var book = new AchievementBook { CatalogSeen = 1 };
        book.Unlocks["walker-first"] = new AchievementUnlock { At = 200, CatalogVersion = 1 };
        book.Unlocks["shiny-first"] = new AchievementUnlock { At = 100, CatalogVersion = 1 };
        AchievementRules.CreditSteps(book, "phone", 12_000);
        AchievementRules.CreditSteps(book, "thor", 3_000);
        AchievementRules.RecordWalk(book, "walk:1", new AchievementWalk { Course = 2, Steps = 4_000, Catches = 1, At = 10 });
        AchievementRules.RecordParkDay(book, new DateOnly(2026, 11, 1), hardcore: false);
        AchievementRules.RecordLegend(book, ParkLegend.WeatherClash);
        AchievementRules.RecordBefriend(book, "phone", shiny: true);
        AchievementRules.RecordBond(book, "pikachu", 3);
        AchievementRules.RecordPlaythrough(book, new AchievementPlaythrough("g4|Lyra|1", "HeartGold", 4, 9, false, 0));
        AchievementRules.RecordPurse(book, "g4|Lyra|1", "HeartGold", 4, 400_000);
        AchievementRules.RecordPurse(book, "g5|Hilda|2", "Black", 5, 2_000_000);
        AchievementRules.RecordNight(book, new DateOnly(2026, 11, 1));
        AchievementRules.RecordRealSky(book, RealSky.Snow);
        return book;
    }

    private static AchievementBook Thor()
    {
        var book = new AchievementBook { CatalogSeen = 1 };
        book.Unlocks["walker-first"] = new AchievementUnlock { At = 150, Hardcore = true, CatalogVersion = 1 };
        book.Unlocks["park-day-1"] = new AchievementUnlock { At = 300, CatalogVersion = 1 };
        AchievementRules.CreditSteps(book, "phone", 10_000); // an older copy of the phone's counter
        AchievementRules.CreditSteps(book, "thor", 5_000);
        AchievementRules.RecordWalk(book, "walk:1", new AchievementWalk { Course = 2, Steps = 4_000, Catches = 2, At = 10 });
        AchievementRules.RecordWalk(book, "walk:2", new AchievementWalk { Course = 5, Steps = 11_000, Hearts = 5, At = 20 });
        AchievementRules.RecordParkDay(book, new DateOnly(2026, 11, 1), hardcore: true);
        AchievementRules.RecordParkDay(book, new DateOnly(2026, 11, 2), hardcore: false);
        AchievementRules.RecordLegend(book, ParkLegend.LakeSpirits);
        AchievementRules.RecordBefriend(book, "thor", shiny: false);
        AchievementRules.RecordBond(book, "pikachu", 5);
        AchievementRules.RecordPlaythrough(book, new AchievementPlaythrough("g4|Lyra|1", "HeartGold", 4, 16, true, 0));
        AchievementRules.RecordPurse(book, "g4|Lyra|1", "HeartGold", 4, 250_000);
        AchievementRules.MarkEdited(book, "g5|Hilda|2", "Black", 5); // written by PKForge on the Thor
        AchievementRules.RecordNight(book, new DateOnly(2026, 11, 1));
        AchievementRules.RecordNight(book, new DateOnly(2026, 11, 3));
        AchievementRules.RecordRealSky(book, RealSky.Sun);
        return book;
    }

    private static string Json(AchievementBook book)
    {
        var root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AchievementStore(root);
            store.Update(b => AchievementRules.Union(b, book));
            // A canonical text: the same book, whatever order its keys were added in.
            var read = store.Read();
            return string.Join("\n",
                read.Unlocks.OrderBy(u => u.Key).Select(u => $"{u.Key}:{u.Value.At}:{u.Value.Hardcore}:{u.Value.CatalogVersion}")
                    .Concat(read.Ledger.Steps.OrderBy(s => s.Key).Select(s => $"steps {s.Key}:{s.Value}"))
                    .Concat(read.Ledger.Walks.OrderBy(w => w.Key).Select(w => $"walk {w.Key}:{w.Value.Course}:{w.Value.Steps}:{w.Value.Catches}:{w.Value.Hearts}:{w.Value.At}"))
                    .Concat(read.Ledger.ParkDays.OrderBy(d => d.Key).Select(d => $"day {d.Key}:{d.Value}"))
                    .Concat(read.Ledger.Legends.Order().Select(l => $"legend {l}"))
                    .Concat(read.Ledger.Befriended.OrderBy(b => b.Key).Select(b => $"friend {b.Key}:{b.Value}"))
                    .Concat(read.Ledger.ShinyBefriended.OrderBy(b => b.Key).Select(b => $"shiny {b.Key}:{b.Value}"))
                    .Concat(read.Ledger.BondHigh.OrderBy(b => b.Key).Select(b => $"bond {b.Key}:{b.Value}"))
                    .Concat(read.Ledger.Playthroughs.OrderBy(p => p.Key).Select(p => $"run {p.Key}:{p.Value.Game}:{p.Value.Badges}:{p.Value.Champion}:{p.Value.BestStreak}:{p.Value.Money}:{p.Value.Edited}"))
                    .Concat(read.Ledger.NightDays.Order().Select(n => $"night {n}"))
                    .Concat(read.Ledger.RealSkies.Order().Select(s => $"sky {s}"))
                    .Append($"seen {read.CatalogSeen}"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_earlier_unlock_wins_and_every_unlock_of_both_is_kept()
    {
        var book = Phone();
        Assert.True(AchievementRules.Union(book, Thor()));

        Assert.Equal(["park-day-1", "shiny-first", "walker-first"], book.Unlocks.Keys.Order());
        Assert.Equal(150, book.Unlocks["walker-first"].At);
        Assert.True(book.Unlocks["walker-first"].Hardcore); // the earlier one came with its Hardcore stamp
        Assert.Equal(100, book.Unlocks["shiny-first"].At);
    }

    [Fact]
    public void Per_device_counters_keep_their_larger_side_and_sum_over_devices()
    {
        var book = Phone();
        AchievementRules.Union(book, Thor());

        Assert.Equal(12_000, book.Ledger.Steps["phone"]);
        Assert.Equal(5_000, book.Ledger.Steps["thor"]);
        Assert.Equal(17_000, AchievementRules.TotalSteps(book));
        var facts = AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger);
        Assert.Equal((2, 1), (facts.Befriended, facts.ShinyBefriended));
    }

    [Fact]
    public void Walks_days_legends_bonds_and_playthroughs_merge_without_loss()
    {
        var book = Phone();
        AchievementRules.Union(book, Thor());
        var facts = AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger);

        Assert.Equal(2, facts.Walks);
        Assert.Equal(2, book.Ledger.Walks["walk:1"].Catches); // one homecoming seen twice: its larger reading
        Assert.Equal(2, facts.RadarCatches);
        Assert.True(facts.BuddyWalk);
        Assert.Equal((2, 1), (facts.ParkDays, facts.HardcoreParkDays)); // the same day done in Hardcore on one side stays Hardcore
        Assert.Equal([ParkLegend.WeatherClash, ParkLegend.LakeSpirits], facts.Legends.Order());
        Assert.Equal(5, book.Ledger.BondHigh["pikachu"]);
        var run = Assert.Single(facts.Playthroughs, p => p.Key == "g4|Lyra|1");
        Assert.Equal((16, true, 400_000L), (run.Badges, run.Champion, run.Money));
        Assert.True(book.Ledger.Playthroughs["g5|Hilda|2"].Edited); // edited on one side: edited on both
        Assert.Equal(2_000_000, book.Ledger.Playthroughs["g5|Hilda|2"].Money); // what was read before the edit stays
        Assert.False(AchievementRules.RecordPurse(book, "g5|Hilda|2", "Black", 5, 9_000_000));
        Assert.Equal(2, facts.NightOwlDays);
        Assert.Equal([RealSky.Sun, RealSky.Snow], facts.RealSkies.Order());
    }

    [Fact]
    public void Union_is_idempotent()
    {
        var book = Phone();
        AchievementRules.Union(book, Thor());
        var once = Json(book);

        Assert.False(AchievementRules.Union(book, Thor()));
        Assert.False(AchievementRules.Union(book, Phone()));
        Assert.False(AchievementRules.Union(book, book));
        Assert.Equal(once, Json(book));
    }

    [Fact]
    public void Union_is_the_same_either_way_round()
    {
        var phoneFirst = Phone();
        AchievementRules.Union(phoneFirst, Thor());
        var thorFirst = Thor();
        AchievementRules.Union(thorFirst, Phone());

        Assert.Equal(Json(phoneFirst), Json(thorFirst));
    }

    [Fact]
    public void Union_with_an_empty_or_partial_book_changes_nothing()
    {
        var book = Phone();
        Assert.False(AchievementRules.Union(book, new AchievementBook()));
        var partial = new AchievementBook { Ledger = null! };
        partial.Unlocks[""] = new AchievementUnlock { At = 1 };
        Assert.False(AchievementRules.Union(book, partial));
    }

    [Fact]
    public void A_damaged_file_is_set_aside_and_a_merge_still_lands()
    {
        var root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, AchievementStore.FileName), "{ broken");
            var store = new AchievementStore(root);

            Assert.Empty(store.Read().Unlocks);
            Assert.True(File.Exists(store.FilePath + ".damaged"));
            Assert.True(store.MergeIn(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { unlocks = new Dictionary<string, object> { ["shiny-first"] = new { at = 5 } } }))));
            Assert.Equal(5, new AchievementStore(root).Read().Unlocks["shiny-first"].At);
            Assert.Equal("{ broken", File.ReadAllText(store.FilePath + ".damaged"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
