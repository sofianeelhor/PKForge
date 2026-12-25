using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class NationalDexTests
{
    private static readonly DateTimeOffset Day1 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = Day1.AddDays(1);
    private static readonly DateTimeOffset Day3 = Day1.AddDays(2);

    private static readonly NationalDexSource Red = new("g1|RED|1234", "Red", 1, "RED");
    private static readonly NationalDexSource Gold = new("g2|GOLD|5678", "Gold", 2, "GOLD");
    private static readonly NationalDexSource HeartGold = new("g4|Lyra|42", "HeartGold", 4, "Lyra");

    private static SaveDexDigest Dex(int[] seen, int[] caught, params (int Species, int Form)[] held) => SaveDexDigest.From(seen, caught, held);

    private static NationalDexEntry Entry(NationalDexBook book, int species) => NationalDex.Compute(book, [species]).Entries[0];

    [Fact]
    public void Digest_round_trips_its_bitsets_and_caught_implies_seen()
    {
        var digest = Dex([1, 4, 1025], [7], (25, 0), (26, 1));

        Assert.Equal([1, 4, 7, 25, 26, 1025], digest.SeenSpecies());
        Assert.Equal([7, 25, 26], digest.CaughtSpecies());
        // Only alternate forms are kept: the base form is the species itself.
        Assert.Equal([SaveDexDigest.FormKey(26, 1)], digest.Forms);
    }

    [Fact]
    public void Digest_leaves_out_species_beyond_the_national_dex()
    {
        var digest = Dex([0, -3, 1026, 2000], [5000], (1500, 2));

        Assert.Empty(digest.SeenSpecies());
        Assert.Empty(digest.Forms);
    }

    [Fact]
    public void Merge_is_the_union_of_every_game()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, Red, Dex([1, 2, 3], [1]), Day1);
        NationalDex.Merge(book, Gold, Dex([152, 3], [3, 152]), Day1);

        var report = NationalDex.Compute(book, Enumerable.Range(1, 251));

        Assert.Equal(4, report.Seen);
        Assert.Equal(3, report.Caught);
        Assert.Equal(NationalDexState.Seen, report.Entries[1].State);   // #2 seen in Red only
        Assert.Equal(NationalDexState.Caught, report.Entries[2].State); // #3 seen in Red, caught in Gold
        Assert.Equal(NationalDexState.Missing, report.Entries[3].State);
        Assert.Equal(251, report.Total);
    }

    [Fact]
    public void Merge_only_grows_a_later_reading_never_takes_a_species_back()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, Red, Dex([4], [4, 5]), Day1);
        // Charmander evolved, the save lost its flags: the National Pokédex keeps them.
        var changed = NationalDex.Merge(book, Red, Dex([], [6]), Day2);

        Assert.True(changed);
        Assert.Equal(NationalDexState.Caught, Entry(book, 4).State);
        Assert.Equal(NationalDexState.Caught, Entry(book, 5).State);
        Assert.Equal(NationalDexState.Caught, Entry(book, 6).State);
    }

    [Fact]
    public void Merging_the_same_reading_again_changes_nothing_and_keeps_the_first_date()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, Red, Dex([1], [4]), Day1);

        Assert.False(NationalDex.Merge(book, Red, Dex([1], [4]), Day2));
        Assert.Equal(Day1, Entry(book, 4).FirstCaught!.At);
    }

    [Fact]
    public void Each_species_remembers_which_game_saw_and_caught_it_first_and_when()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, HeartGold, Dex([25], []), Day1);
        NationalDex.Merge(book, Red, Dex([], [25]), Day2);
        NationalDex.Merge(book, Gold, Dex([], [25]), Day3);

        var pikachu = Entry(book, 25);

        Assert.Equal("HeartGold", pikachu.FirstSeen!.Game.Label);
        Assert.Equal(Day1, pikachu.FirstSeen.At);
        Assert.Equal("Red", pikachu.FirstCaught!.Game.Label);
        Assert.Equal(Day2, pikachu.FirstCaught.At);
        // Every game that has it, the ones that caught it first.
        Assert.Equal(["Red", "Gold", "HeartGold"], pikachu.Sightings.Select(s => s.Game.Label));
        Assert.False(pikachu.Sightings[2].Caught);
    }

    [Fact]
    public void Games_read_at_the_same_moment_count_the_oldest_generation_first()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, HeartGold, Dex([], [1]), Day1);
        NationalDex.Merge(book, Red, Dex([], [1]), Day1);

        Assert.Equal("Red", Entry(book, 1).FirstCaught!.Game.Label);
    }

    [Fact]
    public void Forms_are_tracked_per_game_and_merged()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, HeartGold, Dex([], [], (201, 0), (201, 5)), Day1);
        NationalDex.Merge(book, Gold, Dex([], [], (201, 5), (201, 26)), Day2);

        var unown = Entry(book, 201);

        Assert.Equal([5, 26], unown.Forms);
        Assert.Equal(NationalDexState.Caught, unown.State);
        Assert.Equal(Day1, DateTimeOffset.FromUnixTimeSeconds(book.Games.Single(g => g.Id == HeartGold.Id).Forms[SaveDexDigest.FormKey(201, 5)]));
    }

    [Fact]
    public void The_bank_is_a_source_of_its_own()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, new NationalDexSource(NationalDex.BankId, "Bank", 0), Dex([], [], (151, 0)), Day1);
        NationalDex.Merge(book, Red, Dex([151], []), Day1);

        var mew = Entry(book, 151);

        Assert.True(mew.EverInBank);
        Assert.True(mew.FirstCaught!.Game.IsBank);
        // A game before the Bank when both recorded it together.
        Assert.Equal("Red", mew.FirstSeen!.Game.Label);
    }

    [Fact]
    public void A_game_left_out_is_forgotten_and_never_merged_again_until_counted_back()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, Red, Dex([], [150]), Day1);
        NationalDex.Merge(book, Gold, Dex([], [1]), Day1);

        Assert.True(NationalDex.Exclude(book, Red.Id));
        Assert.Equal(NationalDexState.Missing, Entry(book, 150).State);
        Assert.False(NationalDex.Merge(book, Red, Dex([], [150]), Day2));
        Assert.Equal(NationalDexState.Caught, Entry(book, 1).State);

        Assert.True(NationalDex.Include(book, Red.Id));
        Assert.True(NationalDex.Merge(book, Red, Dex([], [150]), Day3));
        Assert.Equal(Day3, Entry(book, 150).FirstCaught!.At);
    }

    [Fact]
    public void Union_keeps_every_game_and_the_earlier_date()
    {
        var mine = new NationalDexBook();
        NationalDex.Merge(mine, Red, Dex([], [1]), Day2);
        var theirs = new NationalDexBook();
        NationalDex.Merge(theirs, Red, Dex([], [1, 2]), Day1);
        NationalDex.Merge(theirs, Gold, Dex([], [152]), Day3);

        Assert.True(NationalDex.Union(mine, theirs));
        Assert.Equal(Day1, Entry(mine, 1).FirstCaught!.At);
        Assert.Equal(NationalDexState.Caught, Entry(mine, 2).State);
        Assert.Equal(NationalDexState.Caught, Entry(mine, 152).State);
        Assert.False(NationalDex.Union(mine, theirs));
    }

    [Fact]
    public void Union_keeps_a_game_left_out_on_either_side_out()
    {
        var mine = new NationalDexBook();
        NationalDex.Merge(mine, Red, Dex([], [1]), Day1);
        var theirs = new NationalDexBook();
        NationalDex.Exclude(theirs, Red.Id);

        NationalDex.Union(mine, theirs);

        Assert.Equal(NationalDexState.Missing, Entry(mine, 1).State);
        Assert.Contains(Red.Id, mine.Excluded);
    }

    [Fact]
    public void The_playthrough_key_follows_the_trainer_not_the_file()
    {
        Assert.Equal(NationalDex.GameKey(4, "Lyra", 42, "content://a"), NationalDex.GameKey(4, "Lyra", 42, "content://backup/b"));
        Assert.NotEqual(NationalDex.GameKey(4, "Lyra", 42, "x"), NationalDex.GameKey(4, "Lyra", 43, "x"));
        Assert.Equal("file:x", NationalDex.GameKey(3, "", 0, "x"));
    }

    [Fact]
    public void Segments_count_seen_and_caught_per_generation()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, Gold, Dex([1, 152], [153]), Day1);

        var report = NationalDex.Compute(book, Enumerable.Range(1, 251));

        Assert.Equal(new NationalDexSegment(1, 1, 0, 151), report.Segments[0]);
        Assert.Equal(new NationalDexSegment(2, 2, 1, 100), report.Segments[1]);
    }

    [Fact]
    public void Store_writes_atomically_only_when_something_was_added_and_reads_back()
    {
        var root = Directory.CreateTempSubdirectory("natdex-").FullName;
        try
        {
            var store = new NationalDexStore(root);
            Assert.True(store.Merge(Red, Dex([1], [4]), Day1));
            var written = File.GetLastWriteTimeUtc(store.FilePath);
            Assert.False(store.Merge(Red, Dex([1], [4]), Day2));
            Assert.Equal(written, File.GetLastWriteTimeUtc(store.FilePath));
            Assert.Empty(Directory.EnumerateFiles(root, "*.tmp"));

            var again = new NationalDexStore(root).Read();
            Assert.Equal(NationalDexState.Caught, Entry(again, 4).State);
            Assert.Equal(Day1, Entry(again, 4).FirstCaught!.At);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Store_merges_another_copy_as_a_union_and_refuses_what_is_not_one()
    {
        var root = Directory.CreateTempSubdirectory("natdex-").FullName;
        var other = Directory.CreateTempSubdirectory("natdex-").FullName;
        try
        {
            var store = new NationalDexStore(root);
            store.Merge(Red, Dex([], [1]), Day1);
            var elsewhere = new NationalDexStore(other);
            elsewhere.Merge(Gold, Dex([], [152]), Day2);

            Assert.True(store.MergeIn(elsewhere.ReadBytes()!));
            var report = NationalDex.Compute(store.Read(), [1, 152]);
            Assert.All(report.Entries, e => Assert.Equal(NationalDexState.Caught, e.State));
            Assert.Throws<InvalidDataException>(() => store.MergeIn("[1,2,3]"u8.ToArray()));
            Assert.False(NationalDexStore.IsNationalDex("not json"u8.ToArray()));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public void The_export_archive_carries_it_and_an_import_adds_it_to_the_dex_here()
    {
        var root = Directory.CreateTempSubdirectory("natdex-").FullName;
        try
        {
            var old = Path.Combine(root, "old");
            var here = Path.Combine(root, "new");
            new NationalDexStore(Path.Combine(old, NationalDexStore.Folder)).Merge(Red, Dex([], [150]), Day1);
            var mine = new NationalDexStore(Path.Combine(here, NationalDexStore.Folder));
            mine.Merge(Gold, Dex([], [152]), Day2);

            using var archive = new MemoryStream();
            DataArchive.Export(archive, old, [], "3.2.0", Day3);
            using var reader = DataArchive.Open(new MemoryStream(archive.ToArray()));
            var result = DataArchive.Restore(reader, here, new FileBankService(Path.Combine(here, "bank")),
                new JsonSaveIdentityStore(Path.Combine(here, "save-identities.json")), new InjectedGiftHistory(Path.Combine(here, "injected-gifts.json")),
                new BankBoxNames(Path.Combine(here, "bank")), new BankBoxWallpapers(Path.Combine(here, "bank")), nationalDex: mine);

            Assert.True(result.NationalDexGrew);
            var report = NationalDex.Compute(mine.Read(), [150, 152]);
            Assert.All(report.Entries, e => Assert.Equal(NationalDexState.Caught, e.State));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task The_folder_mirror_merges_a_pulled_copy_and_a_deletion_takes_nothing_away()
    {
        var root = Directory.CreateTempSubdirectory("natdex-").FullName;
        var other = Directory.CreateTempSubdirectory("natdex-").FullName;
        try
        {
            var store = new NationalDexStore(root);
            store.Merge(Red, Dex([], [1]), Day1);
            var elsewhere = new NationalDexStore(other);
            elsewhere.Merge(Gold, Dex([], [152]), Day2);
            var source = new NationalDexMirrorSource(store);

            var snapshot = await source.SnapshotAsync(new Dictionary<string, MirrorRecord>(), CancellationToken.None);
            Assert.Equal(NationalDexMirrorSource.FolderPath, Assert.Single(snapshot).Path);

            var applied = await source.ApplyAsync([new IncomingFile(NationalDexMirrorSource.FolderPath, elsewhere.ReadBytes()!)], [], CancellationToken.None);
            Assert.Empty(applied.LeftAlone);
            await source.ApplyAsync([], [NationalDexMirrorSource.FolderPath], CancellationToken.None);
            var refused = await source.ApplyAsync([new IncomingFile(NationalDexMirrorSource.FolderPath, "nope"u8.ToArray())], [], CancellationToken.None);
            Assert.Single(refused.LeftAlone);

            var report = NationalDex.Compute(store.Read(), [1, 152]);
            Assert.All(report.Entries, e => Assert.Equal(NationalDexState.Caught, e.State));
            Assert.NotNull(await source.MergeConflictAsync(NationalDexMirrorSource.FolderPath, elsewhere.ReadBytes()!, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public void Two_files_of_one_game_under_two_names_are_written_once()
    {
        var root = Directory.CreateTempSubdirectory("natdex-").FullName;
        try
        {
            var store = new NationalDexStore(root);
            (NationalDexSource, SaveDexDigest)[] shelf = [(Red, Dex([], [1])), (Red with { Label = "Red, a copy" }, Dex([], [4]))];

            Assert.True(store.MergeMany(shelf, Day1));
            Assert.False(store.MergeMany(shelf, Day1));
            Assert.Equal("Red, a copy", Assert.Single(store.Read().Games).Label);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Store_sets_a_damaged_file_aside_instead_of_refusing_every_merge()
    {
        var root = Directory.CreateTempSubdirectory("natdex-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, NationalDexStore.FileName), "{ broken");
            var store = new NationalDexStore(root);

            Assert.True(store.Merge(Red, Dex([], [1]), Day1));
            Assert.True(File.Exists(store.FilePath + ".damaged"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
