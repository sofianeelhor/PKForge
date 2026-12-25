using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>
/// What the Saves section says about a save without opening it for editing, and how an exported
/// copy is named so that it replaces nothing.
/// </summary>
public sealed class SaveInsightsTests
{
    private static SlotSummary Mon(int box, int slot, int species, string? nickname = null, bool shiny = false, bool egg = false) =>
        new(box, slot, species, nickname, shiny, true, 0, egg);

    private static SaveSnapshot Snapshot(params SlotSummary[] slots) =>
        new("PK4", 4, new byte[] { 1 }, [.. slots, new SlotSummary(0, 29, null, null, false, true)], "save");

    [Fact]
    public void WhatASaveHoldsIsCounted()
    {
        var snapshot = Snapshot(Mon(-1, 0, 25), Mon(-1, 1, 6, shiny: true), Mon(0, 0, 16), Mon(0, 1, 143), Mon(1, 0, 16, egg: true));

        var insight = SaveInsights.From(snapshot, "SOF", new(1234, 0), 3000, "0:48:47", dexSeen: 40, dexCaught: 12, dexTotal: 493);

        Assert.Equal([25, 6], insight.Party);
        Assert.Equal((3, 1, 1), (insight.Boxed, insight.Shiny, insight.Eggs));
        Assert.Equal(("SOF", 3000u, "0:48:47"), (insight.Trainer, insight.Money, insight.PlayTime));
        Assert.Equal((40, 12, 493), (insight.DexSeen, insight.DexCaught, insight.DexTotal));
    }

    [Fact]
    public void AnEmptySaveStillReads()
    {
        var insight = SaveInsights.From(Snapshot(), "RED", new(1, 0), 0, null, 0, 0, 0);

        Assert.Empty(insight.Party);
        Assert.Equal((0, 0, 0), (insight.Boxed, insight.Shiny, insight.Eggs));
    }

    [Theory]
    [InlineData("Platinum.sav", new string[0], "Platinum.sav")]
    [InlineData("Platinum.sav", new[] { "Black.sav" }, "Platinum.sav")]
    [InlineData("Platinum.sav", new[] { "platinum.SAV" }, "Platinum (copy).sav")]
    [InlineData("Platinum.sav", new[] { "Platinum.sav", "Platinum (copy).sav" }, "Platinum (copy 2).sav")]
    [InlineData("main", new[] { "main" }, "main (copy)")]
    public void AnExportedCopyNeverTakesANameInUse(string name, string[] existing, string expected) =>
        Assert.Equal(expected, SaveInsights.FreeFileName(name, existing));

    [Fact]
    public void BadgesAreCountedAndNamedFromTheirBits()
    {
        var badges = SaveBadges.FromMask(BadgeSet.Kanto, 0b0000_0111);
        Assert.Equal(3, badges.Earned);
        Assert.Equal(8, badges.Total);
        Assert.Equal(["Boulder", "Cascade", "Thunder"], badges.Names);
        // Johto first, then Kanto in the next byte.
        Assert.Equal(["Zephyr", "Boulder"], SaveBadges.FromMask(BadgeSet.JohtoKanto, 0x101).Names);
        var counted = SaveBadges.Counted(5, BadgeSet.Sinnoh);
        Assert.Equal((5, 8), (counted.Earned, counted.Total));
        Assert.Empty(counted.Names);
    }
}
