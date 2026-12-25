using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The games a Pokémon can be sent to: their order, the first one shown, and what to do before writing.</summary>
public sealed class SendPlacesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static DetectedSave Save(string label, int generation, bool copy = false, bool care = false, DateTimeOffset? modified = null) =>
        new(label + (copy ? ".bak" : ""), label, label, care ? EmulatorKind.CitraMmj : EmulatorKind.MelonDS, care, modified, generation, IsCopy: copy);

    [Fact]
    public void LiveSavesStandByYearThenTheBackups()
    {
        var order = GameOrder.ToSendTo([Save("Pokémon Black", 5), Save("Pokémon Emerald", 3, copy: true), Save("Pokémon Emerald", 3), Save("Pokémon Lazarus", 3), Save("Pokémon Red", 1)]);
        Assert.Equal(["Pokémon Red", "Pokémon Emerald", "Pokémon Lazarus", "Pokémon Black", "Pokémon Emerald.bak"], order.Select(save => save.DocumentId));
    }

    [Theory]
    [InlineData("Pokémon FireRed", 2004)]
    [InlineData("Pokémon Red", 1996)]
    [InlineData("Pokémon HeartGold", 2009)]
    [InlineData("Pokémon Omega Ruby", 2014)]
    [InlineData("Pokémon Black 2", 2012)]
    [InlineData("Pokémon Legends: Z-A", 2025)]
    public void ANameWithinAnotherNameIsNotMistaken(string label, int year) => Assert.Equal(year, GameOrder.RankOf(label, 1));

    [Fact]
    public void TheFirstGameIsTheLastOneSentTo()
    {
        var saves = GameOrder.ToSendTo([Save("Pokémon Emerald", 3), Save("Pokémon Platinum", 4), Save("Pokémon X", 6)]);
        Assert.Equal(2, GameOrder.First(saves, "Pokémon X", "Pokémon Platinum", 2008));
        Assert.Equal(1, GameOrder.First(saves, "gone", "Pokémon Platinum", null));
        Assert.Equal(2, GameOrder.First(saves, null, null, GameOrder.RankOf("Pokémon Black", 5)));
        Assert.Equal(0, GameOrder.First(saves, null, null, GameOrder.RankOf("Pokémon Scarlet", 9)));
    }

    [Fact]
    public void AFileSomebodyElseJustWroteAsksForCare()
    {
        var fresh = Save("Pokémon Platinum", 4, modified: Now.AddMinutes(-3));
        Assert.Equal("Close the game first", SaveCautions.Of(fresh, "melonDS", Now));
        // PKForge's own write is no game running.
        Assert.Null(SaveCautions.Of(fresh, "melonDS", Now, Now.AddMinutes(-3)));
        Assert.Equal("Close the game first", SaveCautions.Of(fresh, "melonDS", Now, Now.AddMinutes(-8)));
        Assert.Null(SaveCautions.Of(fresh with { LastModified = Now.AddMinutes(-10) }, "melonDS", Now));
        Assert.Equal("Close Citra MMJ first", SaveCautions.Of(Save("Pokémon X", 6, care: true), "Citra MMJ", Now));
    }
}
