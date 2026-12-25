using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class EmulatorSaveHeuristicsTests
{
    [Fact]
    public void Emulator_kinds_keep_their_persisted_numbers()
    {
        // Watched roots and scan caches store these numbers: new emulators only append.
        Assert.Equal(10, (int)EmulatorKind.LinkedFile);
        Assert.Equal(11, (int)EmulatorKind.MyBoy);
        Assert.Equal(12, (int)EmulatorKind.MyOldBoy);
        Assert.Equal(13, (int)EmulatorKind.PokeDaisy);
    }

    [Theory]
    [InlineData("Pokemon - Emerald Version (USA, Europe).sav", EmulatorKind.MyBoy, true)]
    [InlineData("Pokemon - Crystal Version (USA).sav", EmulatorKind.MyOldBoy, true)]
    [InlineData("Pokemon - Emerald Version (USA, Europe).srm", EmulatorKind.PokeDaisy, true)]
    [InlineData("Pokemon - Emerald Version (USA, Europe).gba", EmulatorKind.MyBoy, false)]
    public void New_emulators_take_their_battery_saves(string name, EmulatorKind kind, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsCandidateFileName(name, kind));

    [Theory]
    [InlineData("pokemon.srm", true)]
    [InlineData("Pokemon Platinum.sav", true)]
    [InlineData("main", true)]
    [InlineData("game.dsv", true)]
    [InlineData("backup.BAK", true)]
    [InlineData("rom.gba", false)]
    [InlineData("screenshot.png", false)]
    public void CandidateFileNameFilter(string name, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsCandidateFileName(name));

    [Theory]
    [InlineData("01-GC6E-PokemonColosseum.gci", true)]
    [InlineData("01-GXXP-PokemonXD.GCI", true)]
    [InlineData("MemoryCardA.USA.raw", false)]
    [InlineData("game.sav", false)]
    [InlineData("game.s01", false)]
    public void DolphinLinksOnlyIndividualGciSaves(string name, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsCandidateFileName(name, EmulatorKind.Dolphin));

    [Theory]
    [InlineData("MemoryCardA.USA.raw", true)]
    [InlineData("MemoryCardB.GCP", true)]
    [InlineData("PokemonXD.gci", false)]
    public void DolphinCardsAreRecognizedForExportGuidance(string name, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsDolphinMemoryCard(name));

    [Theory]
    [InlineData(EmulatorKind.DraStic, "Pokemon Platinum.dsv", true)]
    [InlineData(EmulatorKind.DraStic, "Pokemon Platinum.dss", false)]
    [InlineData(EmulatorKind.PizzaBoyGba, "Pokemon Ruby.sav", true)]
    [InlineData(EmulatorKind.PizzaBoyGbc, "Pokemon Crystal.sav", true)]
    [InlineData(EmulatorKind.PizzaBoyGba, "Pokemon Ruby.stat", false)]
    public void HandheldEmulatorsFindBatterySavesNotStates(EmulatorKind emulator, string name, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsCandidateFileName(name, emulator));

    [Theory]
    [InlineData("main", true)]
    [InlineData("save.bin", true)]
    [InlineData("main.txt", false)]
    [InlineData("mainx", false)]
    public void EdenSaveFileNameFilter(string name, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsEdenSaveFileName(name));

    [Theory]
    [InlineData("PbrSaveData", true)]
    [InlineData("PBRSAVEDATA", true)]
    [InlineData("banner.bin", false)]
    [InlineData("PbrSaveData.bak", false)]
    public void DolphinLinksBattleRevolutionsFile(string name, bool expected) =>
        Assert.Equal(expected, EmulatorSaveHeuristics.IsCandidateFileName(name, EmulatorKind.Dolphin));

    [Fact]
    public void OnlyBattleRevolutionsFoldersAreOpenedInTheWiisStorage()
    {
        const string titles = "primary:dolphin-emu/Wii/title";
        Assert.False(EmulatorSaveHeuristics.IsOtherWiiTitle(titles, "00010000"));
        foreach (var disc in "52504245,52504250,5250424a".Split(','))
            Assert.False(EmulatorSaveHeuristics.IsOtherWiiTitle(titles + "/00010000", disc), disc);
        // The console's own titles and downloaded games, then Wii Sports.
        foreach (var kind in "00000001,00010001".Split(','))
            Assert.True(EmulatorSaveHeuristics.IsOtherWiiTitle(titles, kind), kind);
        Assert.True(EmulatorSaveHeuristics.IsOtherWiiTitle(titles + "/00010000", "52535045"));
        // The folder linked can be the storage itself.
        Assert.True(EmulatorSaveHeuristics.IsOtherWiiTitle("primary:Wii/title", "00000001"));
    }

    [Theory]
    [InlineData("primary:dolphin-emu/GC/USA")]
    [InlineData("primary:dolphin-emu/GC/USA/Card A")]
    [InlineData("primary:dolphin-emu/Wii")]
    [InlineData("primary:Saves")]
    [InlineData("primary:")]
    [InlineData("")]
    public void AFolderNamedByDateIsStillOpened(string parent)
    {
        foreach (var folder in "20241224,20260101,12345678,52535045".Split(','))
            Assert.False(EmulatorSaveHeuristics.IsOtherWiiTitle(parent, folder), folder);
    }

    [Fact]
    public void GuessesSwitchGameFromTitleIdSegment()
    {
        var docId = "primary:Android/data/dev.eden.eden_emulator/files/nand/user/save/0000/uid/0100ABF008968000/main";
        Assert.Equal("Sword", EmulatorSaveHeuristics.GuessSwitchGameLabel(docId));
    }

    [Fact]
    public void UnknownTitleFallsBack() =>
        Assert.Equal("Switch save", EmulatorSaveHeuristics.GuessSwitchGameLabel("a/b/DEADBEEF/main"));

    [Fact]
    public void NandBasedEmulatorsRequireExtraCare()
    {
        Assert.True(EmulatorSaveHeuristics.RequiresExtraCare(EmulatorKind.Eden));
        Assert.True(EmulatorSaveHeuristics.RequiresExtraCare(EmulatorKind.Azahar));
        Assert.False(EmulatorSaveHeuristics.RequiresExtraCare(EmulatorKind.RetroArch));
        Assert.False(EmulatorSaveHeuristics.RequiresExtraCare(EmulatorKind.MelonDS));
    }
}
