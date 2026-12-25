using PKForge.Domain;
using PKForge.Engine.Exceeded;
using PKForge.Engine.Expansion;
using PKForge.Engine.FireRedHacks;
using PKForge.Engine.Quetzal;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>What each hack's Bank record may and may not do, on the real saves (skipped when absent).</summary>
public sealed class HackRecordRulesTests
{
    private const string Batch = "romhacks/batch-2026-11-12/";
    private readonly SaveEngine _engine = new();

    private ISaveEngineSession? Open(string file) =>
        CfruPk3ConversionTests.TestData(file) is { } bytes ? _engine.OpenSession(bytes, "my save") : null;

    private static IEnumerable<(SlotSummary Slot, SlotExport Export)> Exports(ISaveEngineSession session) =>
        session.Snapshot.Slots.Where(s => s.Species is not null).Select(s => (s, session.ExportSlot(s.Box, s.Slot))).ToList();

    private static (int Box, int Slot) Free(ISaveEngineSession session) =>
        session.Snapshot.Slots.Where(s => s is { Box: >= 0, Species: null }).Select(s => (s.Box, s.Slot)).First();

    [Fact]
    public void EveryHackRecordCanComeBackFromAFolder()
    {
        Assert.Equal(HackEntity.Formats.Count, HackEntity.Formats.Distinct().Count());
        Assert.All(HackEntity.Formats, format => Assert.True(BankArchive.IsPkFileName($"x.{format.ToLowerInvariant()}"), format));
    }

    // ── Species ids that do not mean the same in every hack ──

    [Theory]
    [InlineData(1523, true, false)]
    [InlineData(1540, false, false)] // Lazarus's Pyroar, a Greninja in the pack
    [InlineData(875, true, false)] // Emerald Enhanced's Vulpix, an Eiscue in the pack
    [InlineData(807, true, true)]
    public void OnlySharedSpeciesIdsAreNamed(int id, bool shared, bool enhanced)
    {
        Assert.Equal(shared, ExpansionData.Instance.IsNamedSpecies(id));
        Assert.Equal(enhanced, ExpansionData.EmeraldEnhanced.IsNamedSpecies(id));
        if (!shared) Assert.Equal($"Species {id}", ExpansionData.Instance.SpeciesName(id));
    }

    /// <summary>Read with the usual growth, Growlithe comes out three levels lower.</summary>
    [Fact]
    public void EmeraldEnhancedLevelsFollowItsOwnGrowth()
    {
        Assert.Equal(38, ExpansionData.EmeraldEnhanced.LevelForExperience((int)Species.Growlithe, 54872));
        Assert.Equal(9, ExpansionData.EmeraldEnhanced.LevelForExperience((int)Species.Clefairy, 911));
        Assert.Equal(7, ExpansionData.EmeraldEnhanced.LevelForExperience((int)Species.Gloom, 274));
        Assert.Equal(35, ExpansionData.Instance.LevelForExperience((int)Species.Growlithe, 54872));
    }

    /// <summary>A Pokémon PKForge cannot name is kept as it is: it goes home and nowhere else.</summary>
    [Fact]
    public void AnUnnamedPokemonOnlyGoesHome()
    {
        using var enhanced = Open(Batch + "romhack/romhack saves/Pokemon - Emerald Enhanced.sav");
        if (enhanced is null) return;
        var (slot, export) = Exports(enhanced).Single(e => e.Slot.Species == 0);
        Assert.Equal("Vulpix", slot.Nickname);
        Assert.Equal("Species 875", enhanced.ReadEntity(slot.Box, slot.Slot).SpeciesName);
        using var violet = new SaveEngineSession(BlankSaveFile.Get(GameVersion.VL, "Sof", LanguageID.English), null);
        Assert.False(violet.ImportSlot(0, 0, export.Data, export.Format));
        Assert.Contains("PKForge can't tell which Pokémon this is in Emerald Enhanced, so it can only go back there.",
            TransferCompatibility.ExplainRefusal(export.Data, "Vulpix", violet.Snapshot.Format, 9, "Violet", export.Format));
        var (box, at) = Free(enhanced);
        Assert.True(enhanced.ImportSlot(box, at, export.Data, export.Format));
        Assert.Equal(export.Data, enhanced.ExportSlot(box, at).Data);
    }

    /// <summary>It is not called "Egg", it has a summary, and the Living Dex Autopilot does not take its slot for a free one.</summary>
    [Fact]
    public void AnUnnamedPokemonIsNeitherAnEggNorAnEmptySlot()
    {
        Assert.Equal("Unknown", new GameDataService().SpeciesNames[0]);
        Assert.Equal("Bulbasaur", new GameDataService().SpeciesNames[1]);
        using var enhanced = Open(Batch + "romhack/romhack saves/Pokemon - Emerald Enhanced.sav");
        if (enhanced is null) return;
        var slot = enhanced.Snapshot.Slots.Single(s => s.Species == 0);
        var summary = new MonSummaryService().Build(enhanced, slot.Box, slot.Slot);
        Assert.Equal(("Species 875", "Vulpix"), (summary?.SpeciesName, summary?.DisplayName));

        var source = LivingDexSources.FromSession("save", "Enhanced", enhanced, enhanced.Serialize().Span);
        Assert.DoesNotContain(new SlotRef(slot.Box, slot.Slot), source.FreeSlots!);
        Assert.DoesNotContain(source.Holdings, mon => mon.Species == 0);
    }

    /// <summary>The standard record is shared by several hacks: past the ids every release has, it may be something else there.</summary>
    [Fact]
    public void GoingToAnotherExpansionHackWarnsOnlyWhenTheIdsMayDiffer()
    {
        using var lazarus = Open("romhacks/lazarus-pokedex.srm");
        using var seaglass = Open("romhacks/emerald-seaglass.sav");
        if (lazarus is null || seaglass is null) return;
        var preview = new TransferPreviewService(null);
        var warned = 0;
        foreach (var (slot, export) in Exports(lazarus))
        {
            var (box, at) = Free(seaglass);
            using var scratch = _engine.OpenSession(seaglass.Serialize().ToArray(), "Seaglass");
            var told = preview.Preview(scratch, box, at, export.Data, export.Format)!;
            var expected = slot.Species == 0 || ExpansionEntity.HomeWarning(export.Data) is not null;
            Assert.Equal(expected, told.Warnings.Any(w => w.StartsWith("Only send it back to the hack it came from")));
            if (expected) warned++;
        }
        Assert.True(warned > 0);
    }

    // ── Versions of a game that differ ──

    [Fact]
    public void CrystalsFirstVersionRefusesWhatItDoesNotHave()
    {
        using var first = new FireRedHackEngineSession(FireRedHackGame.CrystalAdvanceRedux, "first");
        using var later = new FireRedHackEngineSession(FireRedHackGame.CrystalAdvanceReduxExpanded, "later");
        using var save = Open(Batch + "romhack/romhack saves/Pokemon - Crystal Advance - Redux.sav");
        if (save is null) return;
        var (_, export) = Exports(save).First();
        Assert.True(first.ImportSlot(0, 0, export.Data, export.Format));
        Assert.True(later.ImportSlot(0, 0, export.Data, export.Format));

        var added = new FireRedHackMon(export.Data.ToArray(), false);
        added.Species = 602; // Hisuian Voltorb
        var bytes = added.Commit();
        Assert.True(later.ImportSlot(0, 1, bytes, export.Format));
        Assert.False(first.ImportSlot(0, 1, bytes, export.Format));
        Assert.Contains("The first version of the game doesn't have all of it",
            TransferCompatibility.ExplainRefusal(bytes, "It", first.Snapshot.Format, 3, "Crystal Advance Redux", export.Format));
    }

    [Fact]
    public void ExceededPokemonStayInTheBuildThatNumbersThemAlike()
    {
        using var older = new ExceededEngineSession(false, "older");
        using var pack = new ExceededEngineSession(true, "pack");
        foreach (var file in new[] { "Emerald Exceeded", "Exceeded" })
        {
            using var save = Open($"{Batch}saves/saves/Pokemon - {file}.sav");
            if (save is null) return;
            foreach (var (_, export) in Exports(save))
            {
                var (mon, follows) = ExceededEntity.Open(export.Data)!.Value;
                var (same, other) = follows ? (pack, older) : (older, pack);
                Assert.True(same.ImportSlot(0, 0, export.Data, export.Format));
                Assert.Equal(ExceededEntity.SameInEveryBuild(mon), other.ImportSlot(0, 0, export.Data, export.Format));
                same.ReleaseSlot(0, 0);
                other.ReleaseSlot(0, 0);
            }
        }
    }

    // ── Quetzal ──

    private const string Quetzal9 = "romhacks/quetzal-9.1.sav";
    private const string QuetzalArchive = "romhacks/quetzal-bills.sav";

    [Theory]
    [InlineData(898, 898, 0)]
    [InlineData(899, (int)Species.Venusaur, 1)]
    [InlineData(980, (int)Species.Zigzagoon, 1)]
    [InlineData(987, (int)Species.Pikachu, 0)]
    [InlineData(992, (int)Species.Pikachu, 1)]
    [InlineData(1000, (int)Species.Pichu, 1)]
    [InlineData(1041, (int)Species.Rotom, 1)]
    [InlineData(1145, (int)Species.Rockruff, 1)]
    [InlineData(1206, (int)Species.Calyrex, 2)]
    [InlineData(1207, (int)Species.Wyrdeer, 0)]
    [InlineData(1215, (int)Species.Floragato, 0)]
    [InlineData(1232, (int)Species.Basculin, 2)]
    [InlineData(1238, 0, 0)]
    [InlineData(1269, (int)Species.Wattrel, 0)]
    [InlineData(1339, (int)Species.IronLeaves, 0)]
    [InlineData(1340, 0, 0)]
    [InlineData(1351, (int)Species.Tauros, 2)]
    [InlineData(1362, (int)Species.Poltchageist, 1)]
    [InlineData(1364, 1017, 0)]
    [InlineData(1366, 1017, 0)]
    [InlineData(1367, 0, 0)]
    [InlineData(1373, (int)Species.GougingFire, 0)]
    [InlineData(1374, (int)Species.RagingBolt, 0)]
    [InlineData(1375, (int)Species.IronBoulder, 0)]
    [InlineData(1376, (int)Species.IronCrown, 0)]
    [InlineData(1469, (int)Species.Pikachu, 8)]
    [InlineData(1470, 0, 0)]
    [InlineData(1471, (int)Species.Clefable, 1)]
    [InlineData(1489, (int)Species.Floette, 6)]
    [InlineData(1494, (int)Species.Zygarde, 5)]
    [InlineData(1519, (int)Species.Baxcalibur, 1)]
    [InlineData(1520, 0, 0)]
    public void QuetzalSpeciesAreOnlyThoseProven(int id, int national, int form) =>
        Assert.Equal((national, form), QuetzalFormat.LookOf(id));

    /// <summary>A permanent Mega is Quetzal's alone: anywhere else it is the regular Pokémon, and a note says so.</summary>
    [Fact]
    public void QuetzalPermanentMegasLeaveAsTheRegularPokemon()
    {
        using var session = Open("reports/quetzal-9.1-permanent-megas.sav");
        if (session is null) return;
        foreach (var slot in new[] { (-1, 0), (-1, 2), (-1, 3), (-1, 5), (0, 26) })
        {
            var export = session.ExportSlot(slot.Item1, slot.Item2);
            using var violet = new SaveEngineSession(BlankSaveFile.Get(GameVersion.VL, "Sof", LanguageID.English), null);
            var reading = HackEntity.For(export.Data, export.Format!, violet.SaveFile, out _);
            Assert.NotNull(reading);
            Assert.Equal(0, reading.Entity.Form);
            Assert.Contains(reading.Notes, note => note.Contains("form") && note.Contains("cannot leave that game"));
        }
    }

    /// <summary>A form PKHeX numbers only in generation 6 is read as the species, with its form's name.</summary>
    [Fact]
    public void QuetzalCosplayPikachuAreReadAsPikachu()
    {
        Assert.Equal("Rock Star", QuetzalFormat.FormLabel(987));
        Assert.Equal("Original", QuetzalFormat.FormLabel(992));
        Assert.Equal("", QuetzalFormat.FormLabel(1207));
    }

    [Fact]
    public void QuetzalMovesAndItemsAreTheExpansionsOwn()
    {
        Assert.Equal((int)Move.Leafage, QuetzalFormat.MoveToNational(633));
        Assert.Equal(633, QuetzalFormat.MoveFromNational((int)Move.Leafage));
        Assert.Equal((int)Move.TorchSong, QuetzalFormat.MoveToNational(799));
        Assert.Equal("Latiasite", QuetzalFormat.ItemName(330));
        Assert.Equal("Item 900", QuetzalFormat.ItemName(900));
        Assert.Equal(-1, QuetzalFormat.ItemToNational(900));
    }

    /// <summary>Saving the editor without a change must not turn a form or an unnamed species into what is shown.</summary>
    [Fact]
    public void EchoingWhatQuetzalShowsWritesNothing()
    {
        foreach (var file in new[] { Quetzal9, QuetzalArchive })
        {
            using var save = Open(file);
            if (save is null) return;
            var before = save.Serialize().ToArray();
            foreach (var slot in save.Snapshot.Slots.Where(s => s.Species is not null))
            {
                var mon = save.ReadEntity(slot.Box, slot.Slot);
                save.ApplyEdit(slot.Box, slot.Slot, new EntityEdit(mon.Species, mon.Nickname, mon.Level, mon.Nature, mon.Ability, mon.HeldItem,
                    mon.Move1, mon.Move2, mon.Move3, mon.Move4, mon.IVs, mon.EVs, mon.IsShiny, mon.Ball, Friendship: mon.Friendship, Gender: mon.Gender));
            }
            Assert.Equal(before, save.Serialize().ToArray());
        }
    }

    [Fact]
    public void QuetzalRecordsOnlyEnterTheLayoutTheyLeft()
    {
        using var nine = Open(Quetzal9);
        using var archive = Open(QuetzalArchive);
        using var empty = Open(Batch + "loose/PokemonQuetzalSpanishAlpha9v0.sav");
        if (nine is null || archive is null || empty is null) return;
        var boxed = nine.ExportSlot(0, 0);
        var (box, at) = Free(archive);
        Assert.False(archive.ImportSlot(box, at, boxed.Data, boxed.Format));
        Assert.Contains("The save must be of the same Quetzal version, with at least one Pokémon in its boxes.",
            TransferCompatibility.ExplainRefusal(boxed.Data, "Wooper", archive.Snapshot.Format, 3, "Quetzal", boxed.Format));
        Assert.False(nine.ImportSlot(0, 0, boxed.Data, boxed.Format)); // taken
        Assert.False(nine.ImportSlot(-1, 0, boxed.Data, boxed.Format));

        // An empty PC does not say how its records are stored.
        var twentyOne = archive.ExportSlot(0, 0);
        Assert.False(empty.ImportSlot(0, 0, twentyOne.Data, twentyOne.Format));

        // A party record is the same in every version, and has no place in a box.
        var member = archive.ExportSlot(-1, 0);
        Assert.False(nine.ImportSlot(box, at, member.Data, member.Format));
        Assert.False(nine.ImportSlot(-1, 0, member.Data, member.Format)); // full
        Assert.True(empty.ImportSlot(-1, 5, member.Data, member.Format));
        Assert.Equal(archive.ReadEntity(-1, 0).Nickname, empty.ReadEntity(-1, 5).Nickname);
    }

    [Fact]
    public void QuetzalPokemonCanBeMovedCopiedAndReleased()
    {
        using var save = Open(Quetzal9);
        if (save is null) return;
        string[] Party() => [.. save.Snapshot.Slots.Where(s => s is { Box: -1, Species: not null }).Select(s => s.Nickname!)];
        var bytes = save.Serialize().ToArray();

        // In the boxes: a move, a swap and both back give the same save.
        var (wooper, budew) = (save.ExportSlot(0, 0).Data, save.ExportSlot(0, 1).Data);
        save.MoveSlot(0, 0, 10, 5);
        Assert.Null(save.Snapshot.Slots.Single(s => s is { Box: 0, Slot: 0 }).Species);
        save.MoveSlot(10, 5, 0, 1);
        Assert.Equal(wooper, save.ExportSlot(0, 1).Data);
        Assert.Equal(budew, save.ExportSlot(10, 5).Data);
        save.MoveSlot(0, 1, 0, 0);
        save.MoveSlot(10, 5, 0, 1);
        Assert.Equal(bytes, save.Serialize().ToArray());
        Assert.True(save.DuplicateSlot(0, 0, 10, 5));
        Assert.False(save.DuplicateSlot(0, 0, 10, 5));
        save.ReleaseSlot(10, 5);
        Assert.Equal(bytes, save.Serialize().ToArray());

        // In the party: the others close up, and it can come back.
        Assert.Throws<NotSupportedException>(() => save.MoveSlot(-1, 0, 10, 5));
        Assert.Throws<NotSupportedException>(() => save.MoveSlot(0, 0, -1, 5));
        var names = Party();
        var last = save.ExportSlot(-1, 5);
        save.ReleaseSlot(-1, 5);
        Assert.Equal(names[..5], Party());
        Assert.True(save.ImportSlot(-1, 5, last.Data, last.Format));
        Assert.Equal(bytes, save.Serialize().ToArray());
        save.MoveSlot(-1, 0, -1, 2);
        Assert.Equal([names[2], names[1], names[0], .. names[3..]], Party());
        while (Party().Length > 1) save.ReleaseSlot(-1, 0);
        Assert.Throws<InvalidOperationException>(() => save.ReleaseSlot(-1, 0));
        Assert.True(SaveParser.IsPokemonQuetzal(save.Serialize().Span));
    }

    [Fact]
    public void AReleasedQuetzalMemberLeavesTheSlotAsTheGameDoes()
    {
        using var save = Open(Batch + "loose/PokemonQuetzalSpanishAlpha9v0.sav");
        if (save is null) return;
        Assert.True(save.DuplicateSlot(-1, 0, -1, 5));
        save.ReleaseSlot(-1, 5);
        using var again = Open(Batch + "loose/PokemonQuetzalSpanishAlpha9v0.sav");
        Assert.Equal(again!.Serialize().ToArray(), save.Serialize().ToArray()); // the sixth slot was empty there
    }

    // ── The daycare and the Pokéwalker ──

    [Theory]
    [InlineData("romhacks/lazarus.sav")]
    [InlineData(Batch + "loose/Pokemon Fire Red Extended 3.5.3.sav")]
    [InlineData(Batch + "romhack/romhack saves/Pokemon - Crystal Advance - Redux.sav")]
    [InlineData(Batch + "saves/saves/Pokemon - Emerald Exceeded.sav")]
    [InlineData(Batch + "saves/saves/Pokemon - Elite Redux.sav")]
    [InlineData(Quetzal9)]
    public void GrowingGivesALongerLivedPokemonTheGameStillReads(string file)
    {
        using var save = Open(file);
        if (save is null) return;
        var grew = 0;
        foreach (var (_, export) in Exports(save))
        {
            if (HackEntity.Grow(export.Data, export.Format!, 5000, 3) is not { } grown) continue;
            Assert.Equal(export.Data.Length, grown.Data.Length);
            var (before, after) = (_engine.TryDescribeEntity(export.Data, "x", export.Format)!, _engine.TryDescribeEntity(grown.Data, "x", export.Format)!);
            Assert.Equal((grown.LevelBefore, grown.LevelAfter), (before.Level, after.Level));
            Assert.Equal((before.Species, before.Form, before.Nickname, before.Shiny), (after.Species, after.Form, after.Nickname, after.Shiny));
            Assert.Equal(HackEntity.Soul(export.Data, export.Format!), HackEntity.Soul(grown.Data, export.Format!));
            Assert.InRange(grown.Exp, 0u, 5000u);
            if (grown.LevelAfter > grown.LevelBefore) grew++;
        }
        Assert.True(grew > 0, file);
    }
}
