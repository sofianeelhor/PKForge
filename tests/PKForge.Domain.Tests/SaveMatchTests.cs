using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Who is who between two saves of one game, what the two saves are to each other, and how two files are told apart.</summary>
public sealed class SaveMatchTests
{
    private const int Nincada = 290, Ninjask = 291, Shedinja = 292, Riolu = 447, Lucario = 448;

    private static RosterMon Mon(int box, int slot, int species, string? who = null, string? name = null, bool shiny = false, int form = 0) =>
        new(new SlotSummary(box, slot, species, name, shiny, true, form), who);

    private static bool SameFamily(int a, int b) => a == b || Array.Exists((int[][])[[Nincada, Ninjask, Shedinja], [Riolu, Lucario]], family => family.Contains(a) && family.Contains(b));

    private static SaveMeeting Meet(RosterMon[] first, RosterMon[] second) => SaveMatch.Meet(first, second, SameFamily);

    private static int[] Species(IEnumerable<RosterMon> mons) => [.. mons.Select(mon => mon.Slot.Species!.Value)];

    [Fact]
    public void AMovedRenamedOrChangedFormPokemonIsStillThatOne()
    {
        var meeting = Meet(
            [Mon(-1, 0, 25, "a"), Mon(0, 3, 143, "b"), Mon(2, 9, 492, "c")],
            [Mon(4, 11, 25, "a"), Mon(0, 3, 143, "b", "SNORE"), Mon(2, 9, 492, "c", form: 1)]);

        Assert.Empty(meeting.OnlyInFirst);
        Assert.Empty(meeting.OnlyInSecond);
        Assert.Empty(meeting.Changed);
        Assert.Equal([(-1, 4), (0, 0), (2, 2)], meeting.InBoth.Select(pair => (pair.First.Slot.Box, pair.Second.Slot.Box)));
    }

    [Fact]
    public void AnEvolvedPokemonIsOnBothSidesAndKnownToBeTheSame()
    {
        var meeting = Meet([Mon(1, 4, Lucario, "a", "Titan"), Mon(1, 5, 25, "b")], [Mon(1, 4, Riolu, "a", "Titan"), Mon(1, 5, 25, "b")]);

        Assert.Equal([Lucario], Species(meeting.OnlyInFirst));
        Assert.Equal([Riolu], Species(meeting.OnlyInSecond));
        var changed = Assert.Single(meeting.Changed);
        Assert.Same(meeting.OnlyInFirst[0], changed.First);
        Assert.Same(meeting.OnlyInSecond[0], changed.Second);
        Assert.Single(meeting.InBoth);
    }

    [Fact]
    public void ClonesPairOffOneForOneTheAlikeOnesFirst()
    {
        var meeting = Meet([Mon(0, 0, 25, "a"), Mon(0, 1, 25, "a", "SPARKY")], [Mon(3, 3, 25, "a", "SPARKY")]);

        Assert.Null(Assert.Single(meeting.OnlyInFirst).Slot.Nickname);
        Assert.Equal("SPARKY", Assert.Single(meeting.InBoth).First.Slot.Nickname);
        Assert.Empty(meeting.OnlyInSecond);
    }

    [Fact]
    public void ACopyIsTheNewOneAndItsOriginalIsNot()
    {
        var meeting = Meet([Mon(0, 4, 25, "a")], [Mon(0, 0, 25, "a"), Mon(0, 4, 25, "a")]);
        Assert.Equal(0, Assert.Single(meeting.OnlyInSecond).Slot.Slot);
    }

    [Fact]
    public void NinjaskIsPairedWithNinjaskAndShedinjaIsTheNewOne()
    {
        // Both come out of one Nincada and keep its identity.
        var later = Meet([Mon(0, 0, Shedinja, "a"), Mon(0, 1, Ninjask, "a")], [Mon(0, 0, Ninjask, "a")]);
        Assert.Equal([Shedinja], Species(later.OnlyInFirst));
        Assert.Empty(later.Changed);

        var before = Meet([Mon(0, 0, Shedinja, "a"), Mon(0, 1, Ninjask, "a")], [Mon(0, 0, Nincada, "a")]);
        Assert.Equal([Shedinja, Ninjask], Species(before.OnlyInFirst));
        Assert.Equal(Nincada, Assert.Single(before.Changed).Second.Slot.Species);
    }

    [Fact]
    public void ThirtyCaughtMagikarpAreNotThirtyOthers()
    {
        var meeting = Meet([.. Enumerable.Range(0, 30).Select(i => Mon(0, i, 129, "a" + i))], [.. Enumerable.Range(0, 30).Select(i => Mon(0, i, 129, "b" + i))]);
        Assert.Empty(meeting.InBoth);
        Assert.Equal((30, 30), (meeting.OnlyInFirst.Count, meeting.OnlyInSecond.Count));
    }

    [Fact]
    public void AnIdentityOfAnotherFamilyIsAnotherPokemon()
    {
        var meeting = Meet([Mon(0, 0, 25, "a")], [Mon(0, 0, 143, "a")]);
        Assert.Empty(meeting.InBoth);
        Assert.Empty(meeting.Changed);
    }

    [Fact]
    public void WhoCannotSayWhoTheyAreIsToldByLooksAndName()
    {
        var meeting = Meet(
            [Mon(-1, 0, 25), Mon(0, 0, 16, "x"), Mon(0, 1, 6, name: "BLAZE"), Mon(0, 2, 143, "y")],
            [Mon(0, 0, 25, "z"), Mon(0, 1, 16), Mon(0, 2, 6), Mon(0, 3, 143, "w")]);

        Assert.Equal([25, 16], Species(meeting.InBoth.Select(pair => pair.First)));
        // Another name, and two that both know who they are.
        Assert.Equal([6, 143], Species(meeting.OnlyInFirst));
        Assert.Equal([6, 143], Species(meeting.OnlyInSecond));
    }

    [Fact]
    public void ANicknameOrAShineTellsTwoOfTheSameSpeciesApart()
    {
        var meeting = Meet([Mon(0, 0, 25, name: "SPARKY"), Mon(0, 1, 25)], [Mon(0, 0, 25), Mon(0, 1, 25, shiny: true)]);

        Assert.Single(meeting.InBoth);
        Assert.Equal("SPARKY", Assert.Single(meeting.OnlyInFirst).Slot.Nickname);
        Assert.True(Assert.Single(meeting.OnlyInSecond).Slot.IsShiny);
    }

    [Fact]
    public void EveryoneKeepsTheOrderOfTheirSave()
    {
        var meeting = Meet([Mon(-1, 2, 1, "a"), Mon(0, 0, 4, "b"), Mon(0, 1, 7, "c")], [Mon(0, 0, 7, "c"), Mon(0, 1, 1, "a"), Mon(5, 0, 152, "d"), Mon(6, 0, 155, "e")]);
        Assert.Equal([1, 7], Species(meeting.InBoth.Select(pair => pair.First)));
        Assert.Equal([4], Species(meeting.OnlyInFirst));
        Assert.Equal([152, 155], Species(meeting.OnlyInSecond));
    }

    [Fact]
    public void ATeamMemberKeptInTheBoxesStandsInTheTeam()
    {
        var mon = new RosterMon(new SlotSummary(3, 7, 25, null, false, true) { Also = new SlotRef(-1, 2) }, "a");
        Assert.True(mon.InTeam);
        Assert.Equal(new SlotRef(-1, 2), mon.Place);
        Assert.Equal(new SlotRef(3, 7), Mon(3, 7, 25).Place);
        Assert.False(Mon(3, 7, 25).InTeam);
    }

    // ── What the two saves are to each other ──

    private static SaveFacts Facts(string trainer = "SOF", int tid = 1, uint money = 100, int caught = 5, int? minutes = 60, int? badges = 3) =>
        new(new SaveInsight(trainer, new(tid, 0), money, null, [], 0, 0, 0, caught, caught, 400, null, badges is { } n ? new SaveBadges(n, 8, []) : null), minutes);

    private static readonly SaveMeeting Same = Meet([Mon(0, 0, 25, "a")], [Mon(0, 0, 25, "a")]);
    private static readonly SaveMeeting Apart = Meet([Mon(0, 0, 25, "a")], [Mon(0, 0, 25, "b")]);

    [Fact]
    public void TheSameSaveIsTheSameMomentNotOnlyTheSamePokemon()
    {
        Assert.Equal(SaveKinship.SameSave, SaveMatch.KinshipOf(Facts(), Facts(), Same, false));
        Assert.Equal(SaveKinship.SameSave, SaveMatch.KinshipOf(Facts(), Facts("RED", 9), Apart, true));
        Assert.Equal(SaveKinship.SamePokemon, SaveMatch.KinshipOf(Facts(), Facts(money: 90), Same, false));
        Assert.Equal(SaveKinship.SamePokemon, SaveMatch.KinshipOf(Facts(), Facts(minutes: 61), Same, false));
        Assert.Equal(SaveKinship.SamePokemon, SaveMatch.KinshipOf(Facts(), Facts(badges: 4), Same, false));
        Assert.Equal(SaveKinship.SamePokemon, SaveMatch.KinshipOf(Facts(), Facts(caught: 6), Same, false));
    }

    [Fact]
    public void OneAdventureIsTheSameTrainerOrMostlyTheSamePokemon()
    {
        Assert.Equal(SaveKinship.SameAdventure, SaveMatch.KinshipOf(Facts(), Facts(money: 7), Apart, false));
        Assert.Equal(SaveKinship.TwoAdventures, SaveMatch.KinshipOf(Facts(), Facts(tid: 2), Apart, false));
        Assert.Equal(SaveKinship.TwoAdventures, SaveMatch.KinshipOf(Facts(), Facts("RED"), Apart, false));
        Assert.Equal(SaveKinship.TwoAdventures, SaveMatch.KinshipOf(Facts(""), Facts(""), Apart, false));

        // Renamed in one copy: two of the smaller save's four are in both, one of them grown up.
        var renamed = Meet([Mon(0, 0, 25, "a"), Mon(0, 1, Lucario, "b"), Mon(0, 2, 1, "c"), Mon(0, 3, 4, "d")],
            [Mon(0, 0, 25, "a"), Mon(0, 1, Riolu, "b"), Mon(0, 2, 7, "e"), Mon(0, 3, 10, "f"), Mon(0, 4, 13, "g")]);
        Assert.Equal(SaveKinship.SameAdventure, SaveMatch.KinshipOf(Facts(), Facts("RED", 9), renamed, false));
        // One traded Pokémon does not make two adventures one.
        var traded = Meet([Mon(0, 0, 25, "a"), Mon(0, 1, 1, "b"), Mon(0, 2, 4, "c")], [Mon(0, 0, 25, "a"), Mon(0, 1, 7, "e"), Mon(0, 2, 10, "f")]);
        Assert.Equal(SaveKinship.TwoAdventures, SaveMatch.KinshipOf(Facts(), Facts("RED", 9), traded, false));
    }

    [Fact]
    public void SavesWithoutPokemonGoByTheirTrainer()
    {
        var nobody = Meet([], []);
        Assert.Equal(SaveKinship.SameSave, SaveMatch.KinshipOf(Facts(), Facts(), nobody, false));
        Assert.Equal(SaveKinship.SameAdventure, SaveMatch.KinshipOf(Facts(), Facts(money: 1), nobody, false));
        Assert.Equal(SaveKinship.TwoAdventures, SaveMatch.KinshipOf(Facts(), Facts("RED"), nobody, false));
    }

    // ── Two files, two names ──

    private static DetectedSave Save(EmulatorKind emulator, string file, string? folder = null) =>
        new($"{folder}/{file}", file, "Pokémon Platinum", emulator, false, null, FolderHint: folder);

    [Theory]
    [InlineData(EmulatorKind.MelonDS, "nds", "a.sav", EmulatorKind.RetroArch, "saves", "a.sav", "MelonDS", "RetroArch")]
    [InlineData(EmulatorKind.MelonDS, "roms/nds", "a.sav", EmulatorKind.MelonDS, "nds/backup", "a.sav", "nds", "backup")]
    [InlineData(EmulatorKind.MelonDS, "nds", "Fire Red.sav", EmulatorKind.MelonDS, "nds", "Fire Red 2.sav", "Fire Red", "Fire Red 2")]
    [InlineData(EmulatorKind.MelonDS, "nds", "a.sav", EmulatorKind.MelonDS, "nds", "a.srm", "a.sav", "a.srm")]
    [InlineData(EmulatorKind.MelonDS, "old/nds", "a.sav", EmulatorKind.MelonDS, "new/nds", "a.sav", "old", "new")]
    [InlineData(EmulatorKind.MelonDS, null, "a.sav", EmulatorKind.MelonDS, "nds", "b.sav", "a", "b")]
    [InlineData(EmulatorKind.MelonDS, "nds", "Pokemon - Platinum (USA) Lucas.sav", EmulatorKind.MelonDS, "nds", "Pokemon - Platinum (USA) Dawn.sav", "Lucas", "Dawn")]
    [InlineData(EmulatorKind.MelonDS, "nds", "Pokemon - Platinum (USA).sav", EmulatorKind.MelonDS, "nds", "Pokemon - Platinum (USA) 2.sav", "Pokemon - Platinum (USA)", "Pokemon - Platinum (USA) 2")]
    public void TwoFilesAreCalledByWhatTellsThemApart(EmulatorKind emulator, string? folder, string file, EmulatorKind emulator2, string? folder2, string file2, string first, string second) =>
        Assert.Equal((first, second), SaveTargets.ShortNames(Save(emulator, file, folder), Save(emulator2, file2, folder2), kind => kind.ToString()));

    [Fact]
    public void ABackupIsCalledSoBesideItsSave()
    {
        var save = Save(EmulatorKind.MelonDS, "Pokemon - Version Noire (France).sav", "nds");
        var copy = Save(EmulatorKind.MelonDS, "Pokemon - Version Noire (France) (copy).sav", "nds") with { IsCopy = true };
        Assert.Equal(("MelonDS", "Backup"), SaveTargets.ShortNames(save, copy, kind => kind.ToString()));
        Assert.Equal(("Backup", "MelonDS"), SaveTargets.ShortNames(copy, save, kind => kind.ToString()));
    }
}
