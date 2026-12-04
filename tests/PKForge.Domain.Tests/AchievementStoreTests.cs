using PKForge.Domain.Achievements;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The achievement book on disk: written atomically and only on change, read back whole,
/// merged as a union from another copy or the PKForge folder, and a damaged file set aside.</summary>
public sealed class AchievementStoreTests : IDisposable
{
    private static readonly DateTimeOffset Day1 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("achievements-").FullName;

    private string Root(string name) => Path.Combine(_root, name);

    [Fact]
    public void It_writes_atomically_only_when_something_changed_and_reads_back()
    {
        var store = new AchievementStore(Root("a"));
        var raised = 0;
        store.Changed += () => raised++;

        Assert.True(store.Update(book => AchievementRules.Evaluate(book, AchievementFacts.Empty with { BankShinies = 1 }, Day1, false).Unlocked.Count > 0));
        var written = File.GetLastWriteTimeUtc(store.FilePath);
        Assert.False(store.Update(book => AchievementRules.RecordBond(book, "eevee", 0)));
        Assert.Equal(written, File.GetLastWriteTimeUtc(store.FilePath));
        Assert.Equal(1, raised);
        Assert.Empty(Directory.EnumerateFiles(Root("a"), "*.tmp"));

        var again = new AchievementStore(Root("a")).Read();
        Assert.Equal(Day1.ToUnixTimeSeconds(), again.Unlocks["shiny-first"].At);
        Assert.Equal(AchievementCatalog.Version, again.CatalogSeen);
        Assert.Equal(Path.Combine(Root("a"), "achievements.json"), store.FilePath);
    }

    [Fact]
    public void A_failed_change_leaves_the_book_as_it_was()
    {
        var store = new AchievementStore(Root("a"));
        store.Update(book => AchievementRules.CreditSteps(book, "phone", 100));
        Assert.Throws<InvalidOperationException>(() => store.Update(book =>
        {
            AchievementRules.CreditSteps(book, "phone", 900);
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal(100, AchievementRules.TotalSteps(store.Read()));
    }

    [Fact]
    public void Readers_get_a_copy_of_their_own()
    {
        var store = new AchievementStore(Root("a"));
        store.Update(book => AchievementRules.CreditSteps(book, "phone", 100));
        var copy = store.Read();
        copy.Ledger.Steps["phone"] = 1_000_000;
        Assert.Equal(100, AchievementRules.TotalSteps(store.Read()));
    }

    [Fact]
    public void It_merges_another_copy_as_a_union_and_refuses_what_is_not_one()
    {
        var store = new AchievementStore(Root("a"));
        store.Update(book => AchievementRules.CreditSteps(book, "phone", 100));
        var elsewhere = new AchievementStore(Root("b"));
        elsewhere.Update(book => AchievementRules.CreditSteps(book, "thor", 50) | AchievementRules.RecordLegend(book, ParkLegend.MewAndMewtwo));

        Assert.True(store.MergeIn(elsewhere.ReadBytes()!));
        Assert.False(store.MergeIn(elsewhere.ReadBytes()!));
        var book = store.Read();
        Assert.Equal(150, AchievementRules.TotalSteps(book));
        Assert.Equal(["MewAndMewtwo"], book.Ledger.Legends);
        Assert.Throws<InvalidDataException>(() => store.MergeIn("[1,2,3]"u8.ToArray()));
        Assert.False(AchievementStore.IsAchievements("not json"u8.ToArray()));
    }

    [Fact]
    public void Nulls_in_a_hand_edited_file_never_reach_a_merge()
    {
        Directory.CreateDirectory(Root("a"));
        File.WriteAllText(Path.Combine(Root("a"), AchievementStore.FileName),
            """{"unlocks":{"shiny-first":{"at":9},"":{"at":1}},"ledger":{"steps":null,"walks":{"w":null},"legends":[null,"TaoClash","TaoClash"],"playthroughs":{"p":{"game":null,"badges":3}}}}""");
        var book = new AchievementStore(Root("a")).Read();

        Assert.Equal(["shiny-first"], book.Unlocks.Keys);
        Assert.Empty(book.Ledger.Steps);
        Assert.Empty(book.Ledger.Walks);
        Assert.Equal(["TaoClash"], book.Ledger.Legends);
        Assert.Equal("", book.Ledger.Playthroughs["p"].Game);
    }

    [Fact]
    public void A_damaged_file_is_set_aside_and_the_book_starts_again()
    {
        Directory.CreateDirectory(Root("a"));
        File.WriteAllText(Path.Combine(Root("a"), AchievementStore.FileName), "{ broken");
        var store = new AchievementStore(Root("a"));

        Assert.True(store.Update(book => AchievementRules.RecordParkDay(book, new DateOnly(2026, 11, 1), false)));
        Assert.True(File.Exists(store.FilePath + ".damaged"));
        Assert.Single(new AchievementStore(Root("a")).Read().Ledger.ParkDays);
    }

    [Fact]
    public async Task The_folder_mirror_merges_a_pulled_copy_and_a_deletion_takes_nothing_away()
    {
        var store = new AchievementStore(Root("a"));
        store.Update(book => AchievementRules.CreditSteps(book, "phone", 100));
        var elsewhere = new AchievementStore(Root("b"));
        elsewhere.Update(book => AchievementRules.RecordBond(book, "eevee", 5));
        var source = new AchievementMirrorSource(store);

        var snapshot = await source.SnapshotAsync(new Dictionary<string, MirrorRecord>(), CancellationToken.None);
        Assert.Equal("Achievements/achievements.json", Assert.Single(snapshot).Path);

        var applied = await source.ApplyAsync([new IncomingFile(AchievementMirrorSource.FolderPath, elsewhere.ReadBytes()!)], [], CancellationToken.None);
        Assert.Empty(applied.LeftAlone);
        await source.ApplyAsync([], [AchievementMirrorSource.FolderPath], CancellationToken.None);
        var refused = await source.ApplyAsync([new IncomingFile(AchievementMirrorSource.FolderPath, "nope"u8.ToArray())], [], CancellationToken.None);
        Assert.Single(refused.LeftAlone);

        var book = store.Read();
        Assert.Equal((100L, 5), (AchievementRules.TotalSteps(book), book.Ledger.BondHigh["eevee"]));
        Assert.NotNull(await source.MergeConflictAsync(AchievementMirrorSource.FolderPath, elsewhere.ReadBytes()!, CancellationToken.None));
        Assert.Null(await source.MergeConflictAsync(AchievementMirrorSource.FolderPath, "nope"u8.ToArray(), CancellationToken.None));
    }

    [Theory]
    [InlineData(DataTransfer.AchievementDeviceKey)]
    [InlineData("pkforge.achievements.backfilled.v1")]
    [InlineData("pkforge.achievements.park-foreground")]
    public void The_achievements_device_id_and_bookkeeping_stay_on_their_device(string key)
    {
        Assert.True(DataTransfer.IsDeviceBound(key));
        Assert.Empty(DataTransfer.ToApply([new(key, "string", "x")]));
        Assert.False(DataTransfer.IsDeviceBound("pkforge.pokepark.goals.v1"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
