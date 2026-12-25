using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Those who wait to be compared: never the same Pokémon twice, never somebody else in its place.</summary>
public sealed class CompareTrayTests
{
    private static CompareEntry InSave(int slot, byte what = 1, int box = 0, string document = "black") =>
        new(MonComparisonTests.Mon() with { Nickname = $"Mon{what}" }, ComparePlace.Words("Black", box),
            new(CompareHome.Save, document, box, slot, null, ComparePlace.Print([what])) { Game = "Black" }, [what], "PK5");

    private static CompareEntry InBank(Guid id, byte what = 1, int box = 2) =>
        new(MonComparisonTests.Mon() with { Nickname = $"Mon{what}" }, ComparePlace.Words(null, box),
            new(CompareHome.Bank, null, box, 0, id, ComparePlace.Print([what])), [what], "PK5");

    [Fact]
    public void TheFirstWaitsAndTheNextIsReady()
    {
        var tray = new CompareTray();
        Assert.Null(tray.Words);
        Assert.Equal(CompareTrayAnswer.Waits, tray.Add(InSave(0, 1)));
        Assert.Equal("Mon1", tray.Words);
        Assert.Equal(CompareTrayAnswer.Ready, tray.Add(InSave(1, 2)));
        Assert.Equal("2 Pokémon", tray.Words);
        var (entries, kept) = tray.Take();
        Assert.Equal(["Mon1", "Mon2"], entries.Select(e => e.Name));
        Assert.Empty(kept);
        Assert.Empty(tray.Waiting);
    }

    [Fact]
    public void TheSameAddressIsNotAnotherPokemon()
    {
        var tray = new CompareTray();
        tray.Add(InSave(0, 1));
        // Edited since it was picked: read again, it still waits alone.
        Assert.Equal(CompareTrayAnswer.Already, tray.Add(InSave(0, 9)));
        Assert.Equal("Mon9", Assert.Single(tray.Waiting).Name);
        var id = Guid.NewGuid();
        tray.Add(InBank(id, 3, box: 2));
        // The Bank knows it by its entry, whichever box it is in now.
        Assert.Equal(CompareTrayAnswer.Already, tray.Add(InBank(id, 3, box: 7)));
        Assert.Equal(2, tray.Waiting.Count);
    }

    [Fact]
    public void WhoeverTookItsPlaceDoesNotWait()
    {
        var tray = new CompareTray();
        tray.Add(InSave(4, 1));
        Assert.True(tray.Holds(InSave(4, 1).Place));
        Assert.False(tray.Holds(InSave(4, 2).Place)); // another one stands there now
        Assert.False(tray.Holds(InSave(5, 1).Place));
        Assert.False(tray.Holds(InSave(4, 1, document: "white").Place));
    }

    [Fact]
    public void SixAtMost()
    {
        var tray = new CompareTray();
        for (var i = 0; i < CompareTray.Most; i++) tray.Add(InSave(i, (byte)i));
        Assert.Equal(CompareTrayAnswer.Full, tray.Add(InSave(6, 6)));
        Assert.Equal(CompareTrayAnswer.Already, tray.Add(InSave(3, 3)));
        Assert.Equal(6, tray.Waiting.Count);
    }

    [Fact]
    public void ALineUpComesBackWithWhoWasKept()
    {
        var tray = new CompareTray();
        tray.Put([InSave(0, 1), InSave(1, 2), InSave(2, 3), InSave(3, 4)], [1, 3, 9]);
        Assert.Equal([1, 3], tray.Kept);
        // One is taken out: the kept ones stay the same Pokémon.
        Assert.True(tray.Remove(InSave(0, 1).Place));
        Assert.Equal([0, 2], tray.Kept);
        Assert.True(tray.Remove(InSave(1, 2).Place));
        Assert.Equal([1], tray.Kept);
        Assert.False(tray.Remove(InSave(1, 2).Place));
        tray.Add(InBank(Guid.NewGuid(), 7));
        Assert.Equal(["Mon3", "Mon4", "Mon7"], tray.Waiting.Select(w => w.Name));
        tray.Clear();
        Assert.Empty(tray.Kept);
    }

    [Fact]
    public void OneThatMovedKeepsItsSeat()
    {
        var tray = new CompareTray();
        tray.Add(InSave(0, 1));
        tray.Add(InSave(1, 2));
        tray.Follow(InSave(0, 1).Place, InSave(12, 1, box: 3));
        Assert.Equal((3, 12), (tray.Waiting[0].Place.Box, tray.Waiting[0].Place.Slot));
        Assert.True(tray.Holds(InSave(12, 1, box: 3).Place));
    }

    [Fact]
    public void ItSaysWhomOneWouldBeComparedWith()
    {
        var tray = new CompareTray();
        tray.Add(InSave(0, 1));
        Assert.Equal("Mon1", tray.WordsFor(InSave(1, 2).Place));
        Assert.Null(tray.WordsFor(InSave(0, 5).Place)); // itself, changed since
    }

    [Fact]
    public void PlacesInWords()
    {
        Assert.Equal("Black, Box 1", ComparePlace.Words("Black", 0));
        Assert.Equal("Black, Party", ComparePlace.Words("Black", -1));
        Assert.Equal("Bank, Box 12", ComparePlace.Words(null, 11));
    }

    // ── What can be done with one ──

    private static CompareWish[] Wishes(ComparePlace place, string? open, bool inBank, SaveGuard guard, bool lockedBox = false) =>
        [.. CompareActions.For(place, open, inBank, guard, lockedBox).Select(a => a.Wish)];

    [Fact]
    public void OnlyOneAtHomeCanBeActedOn()
    {
        var (own, other, bank) = (InSave(0).Place, InSave(0, document: "white").Place, InBank(Guid.NewGuid()).Place);
        Assert.Equal([CompareWish.Edit, CompareWish.Send, CompareWish.Move, CompareWish.Lock, CompareWish.Release], Wishes(own, "black", false, SaveGuard.Off));
        Assert.Empty(Wishes(other, "black", false, SaveGuard.Off));
        Assert.Empty(Wishes(bank, "black", false, SaveGuard.Off));
        Assert.Empty(Wishes(own, null, true, SaveGuard.Off));
        Assert.Equal([CompareWish.Edit, CompareWish.Send, CompareWish.Move, CompareWish.Release], Wishes(bank, null, true, SaveGuard.Off));
        // A save without a document can't be told from another one.
        Assert.Empty(Wishes(own with { DocumentId = null }, null, false, SaveGuard.Off));
    }

    [Fact]
    public void HardcoreAndALockedBankBoxTakeRowsAway()
    {
        Assert.Equal([CompareWish.Send, CompareWish.Move, CompareWish.Lock, CompareWish.Release], Wishes(InSave(0).Place, "black", false, SaveGuard.Hardcore));
        Assert.Equal([CompareWish.Edit], Wishes(InBank(Guid.NewGuid()).Place, null, true, SaveGuard.Off, lockedBox: true));
    }

    [Fact]
    public void TheLockSaysWhatItWillDo()
    {
        string Lock(bool locked) => CompareActions.For(InSave(0).Place, "black", false, SaveGuard.Off, false, locked).Single(a => a.Wish == CompareWish.Lock).Name;
        Assert.Equal(("Lock", "Unlock"), (Lock(false), Lock(true)));
    }

    [Fact]
    public void WhereOneLivesThatIsNotHere()
    {
        Assert.Equal("in the Bank", CompareActions.Elsewhere(InBank(Guid.NewGuid()).Place, "Black"));
        Assert.Equal("in Black", CompareActions.Elsewhere(InSave(0).Place, "White 2"));
        Assert.Equal("in another save", CompareActions.Elsewhere(InSave(0).Place, "Black"));
    }

    // ── Those not kept ──

    private static readonly IReadOnlySet<int> NoLocks = new HashSet<int>();

    [Fact]
    public void TheOthersGoFromTheirOwnPlaces()
    {
        var id = Guid.NewGuid();
        ComparePlace[] all = [InSave(0).Place, InSave(1).Place, InBank(id).Place, InSave(3, document: "white").Place];
        var plan = CompareOthers.For(all, [0], "black", (_, _) => null, NoLocks, 6);
        Assert.Equal([(0, 1)], plan.FromSave);
        Assert.Equal([id], plan.FromBank);
        Assert.Equal([(3, "its save isn't open")], plan.Staying);
        Assert.Equal(2, plan.Going);
        Assert.Equal("Released 2 Pokémon. 1 stayed, its save isn't open.", CompareOthers.Told(2, plan));
    }

    [Fact]
    public void WhoIsLockedStays()
    {
        ComparePlace[] all = [InSave(0).Place, InSave(1).Place, InBank(Guid.NewGuid(), box: 5).Place];
        var plan = CompareOthers.For(all, [], "black", (_, slot) => slot == 1 ? "it's locked" : null, new HashSet<int> { 5 }, 6);
        Assert.Equal([(0, 0)], plan.FromSave);
        Assert.Empty(plan.FromBank);
        Assert.Equal([(1, "it's locked"), (2, "its box is locked")], plan.Staying);
        Assert.Equal("Released 1 Pokémon. 2 stayed.", CompareOthers.Told(1, plan));
    }

    [Fact]
    public void ThePartyKeepsOne()
    {
        ComparePlace[] party = [InSave(0, box: -1).Place, InSave(1, box: -1).Place, InSave(2, box: -1).Place];
        var plan = CompareOthers.For(party, [], "black", (_, _) => null, NoLocks, 3);
        Assert.Equal([(-1, 0), (-1, 1)], plan.FromSave);
        Assert.Equal([(2, "your party needs it")], plan.Staying);
        Assert.Equal(3, CompareOthers.For(party, [], "black", (_, _) => null, NoLocks, 6).Going);
    }

    [Fact]
    public void AllKeptLeavesNothingToRelease() =>
        Assert.Equal(0, CompareOthers.For([InSave(0).Place, InSave(1).Place], [0, 1], "black", (_, _) => null, NoLocks, 6).Going);

    [Theory]
    [InlineData("it's locked", "Released 1 Pokémon. 2 stayed, they're locked.")]
    [InlineData("its box is locked", "Released 1 Pokémon. 2 stayed, their box is locked.")]
    [InlineData("it has changed", "Released 1 Pokémon. 2 stayed, they have changed.")]
    [InlineData("your party needs it", "Released 1 Pokémon. 2 stayed, your party needs them.")]
    public void SeveralWhoStayAreSaidTogether(string why, string said) =>
        Assert.Equal(said, CompareOthers.Told(1, new([], [], [(0, why), (1, why)])));

    [Fact]
    public void WhoStaysIsSaidBeforeAnybodyGoes()
    {
        string Said(params (int, string)[] staying) => CompareOthers.Stays(new([], [], staying), i => i == 0 ? "Mochi" : "Brick");
        Assert.Equal("", Said());
        Assert.Equal("Brick stays, it's locked", Said((1, "it's locked")));
        Assert.Equal("2 stay, they're locked", Said((0, "it's locked"), (1, "it's locked")));
        Assert.Equal("2 stay", Said((0, "it's locked"), (1, "its box is locked")));
    }

    // ── In words ──

    [Fact]
    public void WhatOneDoesBetter()
    {
        var pepper = MonComparisonTests.Mon(level: 50, ivs: [31, 31, 31, 31, 31, 11], heldItem: 1, heldItemName: "Life Orb", ribbons: 0) with { IsShiny = true };
        var brick = MonComparisonTests.Mon(level: 55, ivs: [31, 17, 31, 2, 31, 11], ribbons: 3);
        var stats = new CompareStats(50, [183, 182, 115, 90, 105, 169], [183, 150, 120, 80, 105, 154]);
        Assert.Equal(["Shiny", "43 IVs more", "Faster, 169 to 154", "Hits harder, 182 to 150"], CompareWords.BetterAt(pepper, brick, stats, first: true));
        Assert.Equal(["5 levels ahead", "Tougher, 113 to 110", "3 ribbons more"], CompareWords.BetterAt(brick, pepper, stats, first: false));
        Assert.Contains("Holds a Life Orb", CompareWords.BetterAt(pepper, brick, stats, first: true, most: 9));
    }

    [Fact]
    public void NothingBetterIsNothingSaid() =>
        Assert.Empty(CompareWords.BetterAt(MonComparisonTests.Mon(), MonComparisonTests.Mon(), null, true));

    [Fact]
    public void AnEggOnlyShowsWhatItWillHatchWith()
    {
        var egg = MonComparisonTests.Mon(level: 1, heldItem: 1, heldItemName: "Life Orb") with { IsEgg = true };
        Assert.Equal(["6 IVs more"], CompareWords.BetterAt(egg, MonComparisonTests.Mon(ivs: [30, 30, 30, 30, 30, 30]), null, true));
    }
}
