using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class FileBankServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void FormatPersistsAndUpdateInfoRewritesFactsInOneIndexWrite()
    {
        var bank = new FileBankService(_root);
        var mesprit = bank.Add([1, 2, 3], new BankEntryInfo(481, 0, false, "Mesprit", 50, 8, "BD", "PB8"));
        var legacy = bank.Add([4, 5, 6], new BankEntryInfo(25, 0, false, "Pika", 30, 7, "Y"));
        Assert.Equal("PB8", new FileBankService(_root).GetAll().Single(e => e.Id == mesprit.Id).Info.Format);

        var changed = bank.UpdateInfo([
            (legacy.Id, legacy.Info with { Format = "PK6", Generation = 6 }),
            (mesprit.Id, mesprit.Info), // unchanged: not counted
            (Guid.NewGuid(), legacy.Info), // unknown: ignored
        ]);

        Assert.Equal(1, changed);
        var reloaded = new FileBankService(_root).GetAll().Single(e => e.Id == legacy.Id);
        Assert.Equal(("PK6", 6), (reloaded.Info.Format, reloaded.Info.Generation));
        Assert.Equal([4, 5, 6], bank.GetData(legacy.Id)); // bytes untouched
        Assert.Equal((legacy.Box, legacy.Slot), (reloaded.Box, reloaded.Slot));
    }

    [Fact]
    public void BoxRemapsMoveEveryEntryWithItsBoxInOneWrite()
    {
        var bank = new FileBankService(_root);
        while (bank.BoxCount < 4) bank.AddBox();
        var a = bank.Add([1], new BankEntryInfo(25, 0, false, "A", 5, 8, "t", "PK8"));
        var b = bank.Add([2], new BankEntryInfo(26, 0, false, "B", 5, 8, "t", "PK8"));
        bank.Move(b.Id, 3, 7);
        (int, int) At(IBankService source, Guid id) => source.GetAll().Single(e => e.Id == id) is var e ? (e.Box, e.Slot) : default;

        bank.RemapBoxes(BankBoxRemap.Swap(bank.BoxCount, 0, 3));
        Assert.Equal((3, a.Slot), At(bank, a.Id));
        Assert.Equal((0, 7), At(bank, b.Id));

        bank.RemapBoxes(BankBoxRemap.Move(bank.BoxCount, 3, 1));
        Assert.Equal((1, a.Slot), At(bank, a.Id));

        bank.RemapBoxes(BankBoxRemap.Insert(bank.BoxCount, 0));
        Assert.Equal(5, bank.BoxCount);
        Assert.Equal((1, 7), At(bank, b.Id));
        Assert.Equal((2, a.Slot), At(bank, a.Id));

        Assert.Throws<InvalidOperationException>(() => bank.RemapBoxes(BankBoxRemap.Remove(bank.BoxCount, 2)));
        bank.RemapBoxes(BankBoxRemap.Remove(bank.BoxCount, 0));

        var reloaded = new FileBankService(_root);
        Assert.Equal(4, reloaded.BoxCount);
        Assert.Equal((0, 7), At(reloaded, b.Id));
        Assert.Equal((1, a.Slot), At(reloaded, a.Id));
        Assert.Equal([2], reloaded.GetData(b.Id));
    }

    [Fact]
    public void ABadRemapIsRefusedAndWritesNothing()
    {
        var bank = new FileBankService(_root);
        bank.AddBox(); // writes the index
        var count = bank.BoxCount;
        var index = Path.Combine(_root, "index.json");
        var before = File.ReadAllText(index);
        var same = Enumerable.Range(0, count).Select(box => box == 1 ? 0 : box).ToArray();
        var outside = Enumerable.Range(0, count).Select(box => box == 1 ? count + 5 : box).ToArray();
        Assert.Throws<ArgumentException>(() => bank.RemapBoxes(new BankBoxRemap(same, count)));
        Assert.Throws<ArgumentException>(() => bank.RemapBoxes(new BankBoxRemap([0], 1)));
        Assert.Throws<ArgumentException>(() => bank.RemapBoxes(new BankBoxRemap(outside, count)));
        Assert.Equal(before, File.ReadAllText(index));
    }

    [Fact]
    public void NamesAndWallpapersFollowTheirBoxes()
    {
        var names = new BankBoxNames(_root);
        var wallpapers = new BankBoxWallpapers(_root);
        names.SetMany([(0, "Kanto"), (1, "Gone"), (2, "Johto")]);
        wallpapers.Set(2, BankWallpaper.Art("box_wp01xy"));
        wallpapers.Set(0, BankWallpaper.Color(3));

        var remove = BankBoxRemap.Remove(3, 1);
        names.Remap(remove);
        wallpapers.Remap(remove);
        var swap = BankBoxRemap.Swap(2, 0, 1);
        names.Remap(swap);
        wallpapers.Remap(swap);

        var reloadedNames = new BankBoxNames(_root);
        var reloadedWallpapers = new BankBoxWallpapers(_root);
        Assert.Equal(("Johto", "Kanto", (string?)null), (reloadedNames.Get(0), reloadedNames.Get(1), reloadedNames.Get(2)));
        Assert.Equal("art:box_wp01xy", reloadedWallpapers.Get(0)?.Id);
        Assert.Equal("color:3", reloadedWallpapers.Get(1)?.Id);
        reloadedWallpapers.Set(1, null);
        Assert.Null(new BankBoxWallpapers(_root).Get(1));
    }

    private static BankEntryInfo Info(int species) => new(species, 0, false, $"#{species}", 5, 8, "t", "PK8");

    [Fact]
    public void AddManyLandsTheWholeBatchInOneWrite()
    {
        var bank = new FileBankService(_root);
        var held = bank.Add([9], Info(9)); // box 1 slot 1
        var added = bank.AddMany(
        [
            new BankDeposit([1], Info(1)),
            new BankDeposit([2], Info(2), Box: 0, Slot: 2), // a chosen slot the free scan then skips
            new BankDeposit([3], Info(3)),
            new BankDeposit([4], Info(4), Box: 5, Slot: 29), // past the last box: the bank grows
        ]);

        Assert.Equal([(0, 1), (0, 2), (0, 3), (5, 29)], added.Select(e => (e.Box, e.Slot)));
        Assert.Equal(6, bank.BoxCount);
        var reloaded = new FileBankService(_root);
        Assert.Equal([held, .. added], reloaded.GetAll());
        Assert.Equal([3], reloaded.GetData(added[2].Id));
    }

    [Fact]
    public void AddManyFailingMidBatchLeavesTheBankAsItWas()
    {
        var bank = new FileBankService(_root);
        var held = bank.Add([9], Info(9));

        // The third deposit's bytes cannot be written, after two others already were.
        Assert.ThrowsAny<Exception>(() => bank.AddMany(
            [new BankDeposit([1], Info(1)), new BankDeposit([2], Info(2)), new BankDeposit(null!, Info(3)), new BankDeposit([4], Info(4))]));
        // A placement on a taken slot or outside a box refuses the batch before anything is written.
        Assert.Throws<InvalidOperationException>(() => bank.AddMany([new BankDeposit([1], Info(1)), new BankDeposit([2], Info(2), 0, 0)]));
        Assert.Throws<InvalidOperationException>(() => bank.AddMany([new BankDeposit([1], Info(1), 1, 4), new BankDeposit([2], Info(2), 1, 4)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => bank.AddMany([new BankDeposit([1], Info(1), 0, 30)]));
        // The index write fails after every byte is down.
        var blocker = Path.Combine(_root, "index.json.tmp");
        Directory.CreateDirectory(blocker);
        Assert.ThrowsAny<Exception>(() => bank.AddMany([new BankDeposit([1], Info(1)), new BankDeposit([2], Info(2), 7, 0)]));
        Directory.Delete(blocker);

        Assert.Equal([held], bank.GetAll());
        Assert.Equal(3, bank.BoxCount);
        Assert.Single(Directory.GetFiles(_root, "*.bin")); // no orphan bytes from any failed batch
        Assert.Equal([held], new FileBankService(_root).GetAll());
    }

    [Fact]
    public void AFailedIndexWriteLeavesEveryMutationUndone()
    {
        var bank = new FileBankService(_root);
        var a = bank.Add([1], new BankEntryInfo(25, 0, false, "A", 5, 8, "t", "PK8"));
        var b = bank.Add([2], new BankEntryInfo(26, 0, false, "B", 5, 8, "t", "PK8"));
        var blocker = Path.Combine(_root, "index.json.tmp");
        Directory.CreateDirectory(blocker); // the index can no longer be written

        Assert.ThrowsAny<Exception>(() => bank.RemoveMany([a.Id, b.Id]));
        Assert.ThrowsAny<Exception>(() => bank.Add([3], new BankEntryInfo(27, 0, false, "C", 5, 8, "t", "PK8")));
        Assert.ThrowsAny<Exception>(() => bank.Move(a.Id, 2, 5));

        Assert.Equal([a, b], bank.GetAll());
        Assert.Equal([1], bank.GetData(a.Id));
        Assert.Equal([2], bank.GetData(b.Id));
        Assert.Equal(2, Directory.GetFiles(_root, "*.bin").Length); // no orphan from the failed Add
        Directory.Delete(blocker);
        Assert.Equal([a, b], new FileBankService(_root).GetAll());
    }

    [Fact]
    public void ALargeBatchLandsWholeOrNotAtAll()
    {
        var bank = new FileBankService(_root);
        var added = bank.AddMany([.. Enumerable.Range(0, 200).Select(i => new BankDeposit([(byte)i, 7], Info(i + 1)))]);
        var reloaded = new FileBankService(_root);
        Assert.Equal(added, reloaded.GetAll());
        for (var i = 0; i < 200; i++) Assert.Equal([(byte)i, 7], reloaded.GetData(added[i].Id));

        Assert.Throws<ArgumentNullException>(() => bank.AddMany(
            [.. Enumerable.Range(0, 60).Select(i => new BankDeposit(i == 41 ? null! : [1], Info(1)))]));
        Assert.Equal(200, bank.Count);
        Assert.Equal(200, Directory.GetFiles(_root, "*.bin").Length);
    }

    [Fact]
    public void TheContentHashFollowsAnEdit()
    {
        var bank = new FileBankService(_root);
        var entry = bank.Add([1, 2], Info(1));
        Assert.Equal(MirrorPlan.Hash([1, 2]), bank.DataHash(entry.Id));
        bank.Replace(entry.Id, [3, 4], Info(2));
        Assert.Equal(MirrorPlan.Hash([3, 4]), bank.DataHash(entry.Id));
        bank.Remove(entry.Id);
        Assert.Throws<InvalidOperationException>(() => bank.DataHash(entry.Id));
    }

    [Fact]
    public void ADamagedIndexNeverReplacesTheGoodBackup()
    {
        var bank = new FileBankService(_root);
        var a = bank.Add([1], Info(1));
        bank.Add([2], Info(2));
        var index = Path.Combine(_root, "index.json");
        File.WriteAllText(index, "{ not json");

        bank = new FileBankService(_root);
        Assert.True(bank.LoadedFromBackup);
        Assert.Equal([a], bank.GetAll());
        Assert.Equal(1, bank.CountUnlistedFiles()); // the deposit the backup does not list

        // A write that fails leaves the backup as good as it was.
        var blocker = index + ".tmp";
        Directory.CreateDirectory(blocker);
        Assert.ThrowsAny<Exception>(() => bank.Add([3], Info(3)));
        Directory.Delete(blocker);
        Assert.Equal([a], new FileBankService(_root).GetAll());

        var c = bank.Add([3], Info(3));
        Assert.Equal("{ not json", File.ReadAllText(index + ".damaged"));
        Assert.Contains(a.Id.ToString(), File.ReadAllText(index + ".bak"));
        var reopened = new FileBankService(_root);
        Assert.Equal([a, c], reopened.GetAll());
        Assert.True(reopened.LoadedFromBackup); // until the folder was asked for what is missing
        reopened.SettleBackup();
        Assert.False(new FileBankService(_root).LoadedFromBackup);
    }

    [Fact]
    public void AnUnreadableIndexIsNeverOverwrittenByTheEmptyFallback()
    {
        Directory.CreateDirectory(_root);
        var index = Path.Combine(_root, "index.json");
        File.WriteAllText(index, "{ not json");

        var bank = new FileBankService(_root);
        Assert.Empty(bank.GetAll());
        Assert.Throws<InvalidOperationException>(() => bank.Add([1], new BankEntryInfo(25, 0, false, "A", 5, 8, "t")));
        Assert.Throws<InvalidOperationException>(bank.AddBox);
        Assert.Equal("{ not json", File.ReadAllText(index));
        Assert.False(File.Exists(index + ".bak"));
    }

    [Fact]
    public void TheMigrationMarkerPersistsWithTheFixesAndOlderIndexesReadAsZero()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.json"), """{"BoxCount":3,"Entries":[]}""");
        var bank = new FileBankService(_root);
        Assert.Equal(0, bank.MigrationVersion);
        var entry = bank.Add([1], new BankEntryInfo(25, 0, false, "A", 5, 8, "t"));
        var edited = entry.Info with { Nickname = "edited meanwhile" };
        var other = bank.Add([2], new BankEntryInfo(26, 0, false, "B", 5, 8, "t"));
        bank.Replace(entry.Id, [1], edited);

        var changed = bank.CompleteMigration(1, [
            (entry.Id, entry.Info, entry.Info with { Format = "PK8" }), // stale: the edit wins
            (other.Id, other.Info, other.Info with { Format = "PK8" }),
        ]);

        Assert.Equal(1, changed);
        var reloaded = new FileBankService(_root);
        Assert.Equal(1, reloaded.MigrationVersion);
        Assert.Equal(edited, reloaded.GetAll().Single(e => e.Id == entry.Id).Info);
        Assert.Equal("PK8", reloaded.GetAll().Single(e => e.Id == other.Id).Info.Format);
        Assert.Equal(0, reloaded.CompleteMigration(1, [(other.Id, other.Info, other.Info)])); // done once
    }

    [Fact]
    public void ExportFileNamesCarryTheRecordedFormat()
    {
        Assert.Equal(".pb8", BankEntryFiles.ExtensionFor(new BankEntryInfo(481, 0, false, "M", 50, 8, "BD", "PB8")));
        Assert.Equal(".pk6", BankEntryFiles.ExtensionFor(new BankEntryInfo(25, 0, false, "P", 5, 6, "Y", "PK6")));
        Assert.Equal(".pk7", BankEntryFiles.ExtensionFor(new BankEntryInfo(25, 0, false, "P", 5, 7, "old")));
        var bank = new FileBankService(_root);
        var entry = bank.Add([1], new BankEntryInfo(481, 0, false, "Mesprit", 50, 8, "BD", "PB8"));
        Assert.EndsWith(".pb8", BankArchive.FileNameFor(entry));
        Assert.True(BankArchive.IsPkFileName(BankArchive.FileNameFor(entry)));
    }

    [Fact]
    public void OldIndexStillLoads()
    {
        // The exact on-disk shape written before the search/archive features shipped:
        // raw JSON, PascalCase, one entry per stored mon. A user's bank must never
        // need re-creating because a feature touched the index schema.
        var id = Guid.NewGuid();
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.json"), $$"""
            {
              "BoxCount": 5,
              "Entries": [
                {
                  "Id": "{{id}}",
                  "Box": 2,
                  "Slot": 7,
                  "Info": {
                    "Species": 25,
                    "Form": 1,
                    "Shiny": true,
                    "Nickname": "Sparky",
                    "Level": 50,
                    "Generation": 7,
                    "SourceName": "Emerald"
                  },
                  "AddedUtc": "2026-01-02T03:04:05+00:00"
                }
              ]
            }
            """);

        var bank = new FileBankService(_root);

        Assert.Equal(5, bank.BoxCount);
        var entry = Assert.Single(bank.GetAll());
        Assert.Equal(id, entry.Id);
        Assert.Equal(2, entry.Box);
        Assert.Equal(7, entry.Slot);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), entry.AddedUtc);
        Assert.Equal(25, entry.Info.Species);
        Assert.Equal(1, entry.Info.Form);
        Assert.True(entry.Info.Shiny);
        Assert.Equal("Sparky", entry.Info.Nickname);
        Assert.Equal("Emerald", entry.Info.SourceName);
        Assert.Null(entry.Info.Format); // written before the field existed: optional, awaits migration

        // And the loaded bank keeps working: mutations rewrite the index in today's shape.
        bank.Add([9, 9, 9], new BankEntryInfo(133, 0, false, "Eevee", 30, 4, "HeartGold"));
        Assert.Equal(2, new FileBankService(_root).GetAll().Count);
    }

    [Fact]
    public void IndexMissingOptionalFieldsStillLoads()
    {
        // Pins additive tolerance: a future field absent from an older index file must
        // not refuse the whole bank. AddedUtc omitted here deserializes to its default.
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.json"), """
            {
              "BoxCount": 2,
              "Entries": [
                {
                  "Id": "01234567-89ab-cdef-0123-456789abcdef",
                  "Box": 0,
                  "Slot": 4,
                  "Info": {
                    "Species": 1,
                    "Form": 0,
                    "Shiny": false,
                    "Nickname": "Bulbasaur",
                    "Level": 5,
                    "Generation": 1,
                    "SourceName": "Red"
                  }
                }
              ]
            }
            """);

        var bank = new FileBankService(_root);

        Assert.Equal(2, bank.BoxCount);
        var entry = Assert.Single(bank.GetAll());
        Assert.Equal(1, entry.Info.Species);
        Assert.Equal(default, entry.AddedUtc);
    }

    [Fact]
    public void PlacePersistsASortThroughTheIndexAndReloadsIt()
    {
        // The organizer's write path end to end: an old-shape index (no fields the
        // search era added) loads, a sort's placements land through Place in one write,
        // and a fresh service reads the new layout back off disk.
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToList();
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.json"), $$"""
            {
              "BoxCount": 1,
              "Entries": [
                {
                  "Id": "{{ids[2]}}", "Box": 0, "Slot": 0,
                  "Info": { "Species": 7, "Form": 0, "Shiny": false, "Nickname": "Squirtle", "Level": 9, "Generation": 1, "SourceName": "Blue" },
                  "AddedUtc": "2026-01-03T03:04:05+00:00"
                },
                {
                  "Id": "{{ids[0]}}", "Box": 0, "Slot": 1,
                  "Info": { "Species": 1, "Form": 0, "Shiny": false, "Nickname": "Bulbasaur", "Level": 5, "Generation": 1, "SourceName": "Red" },
                  "AddedUtc": "2026-01-01T03:04:05+00:00"
                },
                {
                  "Id": "{{ids[1]}}", "Box": 0, "Slot": 2,
                  "Info": { "Species": 4, "Form": 0, "Shiny": false, "Nickname": "Charmander", "Level": 7, "Generation": 1, "SourceName": "Red" },
                  "AddedUtc": "2026-01-02T03:04:05+00:00"
                }
              ]
            }
            """);

        var bank = new FileBankService(_root);
        var placements = BankPlacement.Reorder(null,
            BankSorting.Order(bank.GetAll(), BankSortOrder.DexNumber, new SearchFacts()));
        Assert.Equal(3, bank.Place(placements));

        var reloaded = new FileBankService(_root).GetAll().OrderBy(e => e.Info.Species).ToList();
        Assert.Equal(0, reloaded[0].Slot);
        Assert.Equal(1, reloaded[1].Slot);
        Assert.Equal(2, reloaded[2].Slot);
    }

    [Fact]
    public void PlaceRefusesOverlapsAndUnknownIdsWithoutTouchingTheBank()
    {
        var bank = new FileBankService(_root);
        var first = bank.Add([1], new BankEntryInfo(1, 0, false, "Bulbasaur", 5, 1, "Red"));
        var second = bank.Add([2], new BankEntryInfo(4, 0, false, "Charmander", 5, 1, "Red"));

        // Two entries may not share one slot.
        Assert.Throws<InvalidOperationException>(() =>
            bank.Place([(first.Id, 0, 0), (second.Id, 0, 0)]));
        // Unknown ids are a caller bug, not a silent skip.
        Assert.Throws<InvalidOperationException>(() =>
            bank.Place([(Guid.NewGuid(), 0, 0)]));
        // A target held by an entry that is not itself moving is refused: first may not take
        // second's slot while second stays put.
        Assert.Throws<InvalidOperationException>(() =>
            bank.Place([(first.Id, 0, 1)]));
        // Out-of-range slots are refused too.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            bank.Place([(first.Id, 0, FileBankService.SlotsPerBox)]));

        // The rejected batches left the vault exactly as it was.
        // (Looked up by id: ordering by Guid would make the expectation depend on random ids.)
        var intact = new FileBankService(_root).GetAll().ToDictionary(e => e.Id);
        Assert.Equal((first.Box, first.Slot), (intact[first.Id].Box, intact[first.Id].Slot));
        Assert.Equal((second.Box, second.Slot), (intact[second.Id].Box, intact[second.Id].Slot));
    }

    [Fact]
    public void PlaceAcceptsASwapBecauseBothOccupantsAreMoving()
    {
        var bank = new FileBankService(_root);
        var first = bank.Add([1], new BankEntryInfo(1, 0, false, "Bulbasaur", 5, 1, "Red"));
        var second = bank.Add([2], new BankEntryInfo(4, 0, false, "Charmander", 5, 1, "Red"));

        Assert.Equal(2, bank.Place([(first.Id, second.Box, second.Slot), (second.Id, 1, 0)]));
        var moved = new FileBankService(_root).GetAll().ToDictionary(e => e.Id);
        Assert.Equal((second.Box, second.Slot), (moved[first.Id].Box, moved[first.Id].Slot));
        Assert.Equal((1, 0), (moved[second.Id].Box, moved[second.Id].Slot));
    }

    [Fact]
    public void RemoveManyReleasesInOneWriteAndIgnoresUnknownIds()
    {
        var bank = new FileBankService(_root);
        var first = bank.Add([1], new BankEntryInfo(1, 0, false, "Bulbasaur", 5, 1, "Red"));
        var second = bank.Add([2], new BankEntryInfo(4, 0, false, "Charmander", 5, 1, "Red"));
        var keeper = bank.Add([3], new BankEntryInfo(7, 0, false, "Squirtle", 5, 1, "Blue"));

        Assert.Equal(2, bank.RemoveMany([first.Id, second.Id, Guid.NewGuid()]));
        var rest = new FileBankService(_root).GetAll();
        Assert.Equal(keeper.Id, Assert.Single(rest).Id);
        Assert.False(File.Exists(Path.Combine(_root, first.Id.ToString("N") + ".bin")));
    }

    /// <summary>The facts a sort needs over a loaded bank: names only, nothing byte-level.</summary>
    private sealed class SearchFacts : IBankFacts
    {
        public string SpeciesName(int species) => species switch { 1 => "Bulbasaur", 4 => "Charmander", _ => "Squirtle" };
        public bool IsEgg(BankEntry entry) => false;
        public IReadOnlyList<int> Types(int species, int form) => [];
        public int Gender(BankEntry entry) => 2;
        public int Ball(BankEntry entry) => 0;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
