using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>A restore point says what it undoes in a few words, and shows the Pokémon it was about.</summary>
public sealed class RestoreTalesTests
{
    private static readonly string[] Names = MakeNames();

    private static string[] MakeNames()
    {
        var names = Enumerable.Range(0, 500).Select(i => $"Mon{i}").ToArray();
        (names[1], names[25], names[29], names[32], names[49], names[92]) = ("Bulbasaur", "Pikachu", "Nidoran♀", "Nidoran♂", "Venomoth", "Gastly");
        return names;
    }

    [Theory]
    [InlineData("Legalize VENOMOTH (Box 1, Slot 2)", "Legalized Venomoth")]
    [InlineData("Legalize 3 flagged Pokémon", "Legalized 3 Pokémon")]
    [InlineData("Move #25: Box 1, Slot 11 -> Box 1, Slot 2", "Moved Pikachu within box 1")]
    [InlineData("Move Nidoran♂: Box 2, Slot 1 -> Box 3, Slot 8", "Moved Nidoran♂ to box 3")]
    [InlineData("Move Zappy: Party 1 -> Box 3, Slot 8", "Moved Zappy to box 3")]
    [InlineData("Move Zappy: Box 3, Slot 8 -> Party 2", "Moved Zappy to the party")]
    [InlineData("Edit ＢＵＬＢＡＳＡＵＲ (Box 1, Slot 1)", "Edited Bulbasaur")]
    [InlineData("Edit Egg (Party 1)", "Edited Egg")]
    [InlineData("Deposit PIKACHU in the Bank (Box 1, Slot 2)", "Sent Pikachu to the Bank")]
    [InlineData("Pikachu arrived from a transfer", "Received Pikachu")]
    [InlineData("4 Pokémon arrived from a transfer", "Received 4 Pokémon")]
    [InlineData("Gastly arrived from the bank", "Took Gastly out of the Bank")]
    [InlineData("Bulbasaur moved to Pokémon Black.", "Sent Bulbasaur to Black")]
    [InlineData("5 Pokémon moved to Pokémon Emerald.", "Sent 5 Pokémon to Emerald")]
    [InlineData("Gastly went back to the bank", "Sent Gastly to the Bank")]
    [InlineData("3 Pokémon sent back: the transfer was undone", "Sent back 3 Pokémon")]
    [InlineData("Gastly sent back: the transfer was undone", "Sent back Gastly")]
    [InlineData("Released 9 Pokémon. Bye-bye!", "Released 9 Pokémon")]
    [InlineData("Gastly was released. Bye-bye!", "Released Gastly")]
    [InlineData("Gastly went to live in the Wilds.", "Released Gastly")]
    [InlineData("Import 1 Showdown set(s)", "Imported 1 Showdown set")]
    [InlineData("Import 4 Showdown set(s)", "Imported 4 Showdown sets")]
    [InlineData("Import 1 Showdown set", "Imported 1 Showdown set")]
    [InlineData("Import 4 Showdown sets", "Imported 4 Showdown sets")]
    [InlineData("Removed 2 box(es) from the order.", "Removed 2 boxes from the order")]
    [InlineData("Make shiny (2 marked)", "Make shiny: 2 Pokémon")]
    [InlineData("Legalize (3 marked)", "Legalize: 3 Pokémon")]
    [InlineData("Safety copy: the state right before this restore", "Went back to an earlier point")]
    [InlineData("Snapshot: before the League", "before the League")]
    [InlineData("Here's your gift. Take good care of it!", "Received a gift")]
    [InlineData("Generated - legal.", "Created a Pokémon")]
    [InlineData(GenerationOutcome.MadeLegal, "Created a Pokémon")]
    [InlineData(GenerationOutcome.MadeLegal + " It comes from Sword.", "Created a Pokémon")]
    [InlineData("Created, but it's not legal.", "Created a Pokémon")]
    [InlineData("Made with HaX mode. This game doesn't have this Pokémon, so it may not work.", "Created a Pokémon")]
    [InlineData("Trainer switched.", "Trainer switched")]
    [InlineData("Place 1 is empty.", "Emptied a Day Care place")]
    [InlineData("Poképark daycare: Gastly grew from level 50 to 51", "Gastly grew from level 50 to 51")]
    [InlineData(null, "A change")]
    public void TheSentenceBecomesWhatWasDone(string? said, string told) => Assert.Equal(told, RestoreTales.Tell(said, Names).Text);

    [Theory]
    [InlineData("Move #25: Box 1, Slot 11 -> Box 1, Slot 2", "Box 1, Slot 11 to Box 1, Slot 2")]
    [InlineData("Legalize VENOMOTH (Box 1, Slot 2)", "Box 1, Slot 2")]
    [InlineData("Edit Egg (Party 1)", "Party 1")]
    [InlineData("Released 9 Pokémon. Bye-bye!", null)]
    [InlineData(null, null)]
    public void TheExactSlotsAreKeptApart(string? said, string? where) => Assert.Equal(where, RestoreTales.Where(said));

    [Fact]
    public void ANameInTheSentenceShowsThePokemonAsItWas()
    {
        var then = State(Mon(25, "Zappy", shiny: true), Mon(1, "Bulbasaur"));
        var tale = RestoreTales.Tell("Edit Zappy (Box 1, Slot 1)", Names, then, State());
        Assert.Equal("Edited Zappy", tale.Text);
        Assert.Equal(new SpriteLook(25, 0, true), tale.Look);
        // Not read yet: the species' own picture stands in, from its name alone.
        Assert.Equal(new SpriteLook(1, 0, false), RestoreTales.Tell("Edit BULBASAUR (Box 1, Slot 1)", Names).Look);
        Assert.Null(RestoreTales.Tell("Edit Zappy (Box 1, Slot 1)", Names).Look);
    }

    [Fact]
    public void ARestoreSaysWhenItWentBackTo()
    {
        var point = Point("1", 7, "a");
        var said = RestorePoints.GoingBackTo(point);
        Assert.Equal(RestorePointKind.Restore, RestorePoints.KindOf(said));
        Assert.Equal($"Went back to {point.CreatedUtc.ToLocalTime().ToString("MMM d, H:mm", System.Globalization.CultureInfo.InvariantCulture)}", RestoreTales.Tell(said, Names).Text);
    }

    [Fact]
    public void AGiftIsNamedFromWhoArrived()
    {
        var then = State(Mon(1, "Bulbasaur"));
        var one = RestoreTales.Tell("Here's your gift. Take good care of it!", Names, then, State(Mon(1, "Bulbasaur"), Mon(25, "Pikachu")));
        Assert.Equal(("Received Pikachu", 25), (one.Text, one.Look?.Species));
        // Two came: neither is named.
        var two = RestoreTales.Tell("Here's your gift. Take good care of it!", Names, then, State(Mon(1, "Bulbasaur"), Mon(25, "Pikachu"), Mon(92, "Gastly")));
        Assert.Equal("Received a gift", two.Text);
        // An item came: no Pokémon at all.
        Assert.Null(RestoreTales.Tell("Here's your gift. Take good care of it!", Names, then, then).Look);
    }

    [Fact]
    public void ThoseWhoLeftTogetherShowOneOfThem()
    {
        var tale = RestoreTales.Tell("Released 2 Pokémon. Bye-bye!", Names, State(Mon(1, "Bulbasaur"), Mon(92, "Gastly"), Mon(92, "Gastly")), State(Mon(1, "Bulbasaur")));
        Assert.Equal(("Released 2 Pokémon", 92), (tale.Text, tale.Look?.Species));
    }

    [Fact]
    public void PointsGoToTheirSaveTheLastChangedFirst()
    {
        var saves = new[] { Save("a", "Pokémon Black", 5), Save("b", "Pokémon Platinum", 4) };
        var shelf = RestoreShelf.Build(
        [
            Point("1", 1, "b"), Point("3", 3, "b", "Snapshot: x"), Point("2", 2, "a"), Point("4", 4, "gone"),
            Point("5", 0, null), // made before points recorded their file: by its name and generation
        ], saves);
        Assert.Equal([null, "b", "a"], shelf.Select(entry => entry.Save?.DocumentId));
        Assert.Equal(["3", "1", "5"], shelf[1].Points.Select(point => point.BackupId));
        Assert.Equal([0, 1, 2], Enumerable.Range(0, 3).Select(shelf[1].UndoneBy)); // the snapshot changed nothing

        // A save that isn't found any more goes back by the file its points recorded.
        Assert.Same(saves[1], shelf[1].TargetOf(shelf[1].Points[2]));
        Assert.Equal("gone", shelf[0].TargetOf(shelf[0].Points[0])!.DocumentId);
        Assert.Null(shelf[0].TargetOf(Point("6", 0, null)));
    }

    private static DetectedSave Save(string id, string game, int generation) =>
        new(id, id + ".sav", game, EmulatorKind.MelonDS, false, null, generation);

    private static BackupInfo Point(string id, int minute, string? document, string said = "Edit") =>
        new(id, new DateTimeOffset(2026, 12, 1, 0, minute, 0, TimeSpan.Zero), "", "Pokémon Platinum", "Gen4", 4, 1, said, document);

    private static SlotSummary Mon(int species, string name, bool shiny = false) => new(0, 0, species, name, shiny, true);
    private static RestoreState State(params SlotSummary[] slots) => new(slots.Length, null, null, 0, [], slots);
}
