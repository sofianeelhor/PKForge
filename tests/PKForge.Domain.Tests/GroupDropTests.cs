using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class GroupDropTests
{
    private static SlotRef At(int box, int slot) => new(box, slot);

    /// <summary>Plays the steps the way a save does: two places trade what they hold.</summary>
    private static Dictionary<SlotRef, string> Play(Dictionary<SlotRef, string> all, GroupDrop drop)
    {
        var after = new Dictionary<SlotRef, string>(all);
        foreach (var (from, to) in drop.Steps)
        {
            var moving = after[from];
            after.Remove(from);
            if (after.Remove(to, out var there)) after[from] = there;
            after[to] = moving;
        }
        return after;
    }

    private static Dictionary<SlotRef, string> Full(int box, int slots) =>
        Enumerable.Range(0, slots).ToDictionary(i => At(box, i), i => $"{box}.{i}");

    [Fact]
    public void AnEmptySlotTakesTheGroupInTheFreeSlotsFromThereOn()
    {
        var all = new Dictionary<SlotRef, string> { [At(0, 0)] = "a", [At(0, 1)] = "b", [At(1, 4)] = "stays" };
        var drop = GroupDrop.Plan([At(0, 0), At(0, 1)], 1, 30, 3, all.ContainsKey);
        Assert.Equal([3, 5], drop.Landing);
        Assert.Empty(drop.Trades);
        Assert.Equal("stays", Play(all, drop)[At(1, 4)]);
    }

    [Fact]
    public void AFullBoxTradesPlaces()
    {
        var all = Full(1, 30);
        (all[At(0, 7)], all[At(0, 9)]) = ("a", "b");
        var drop = GroupDrop.Plan([At(0, 7), At(0, 9)], 1, 30, 29, all.ContainsKey);
        Assert.Equal([29, 0], drop.Landing);
        Assert.Equal([(At(1, 29), At(0, 7)), (At(1, 0), At(0, 9))], drop.Trades);
        var after = Play(all, drop);
        Assert.Equal(("a", "b", "1.29", "1.0"), (after[At(1, 29)], after[At(1, 0)], after[At(0, 7)], after[At(0, 9)]));
    }

    [Fact]
    public void PointingAtAPokemonTradesEvenWithRoomElsewhere()
    {
        var all = new Dictionary<SlotRef, string> { [At(0, 0)] = "a", [At(0, 1)] = "b", [At(1, 4)] = "x" };
        var drop = GroupDrop.Plan([At(0, 0), At(0, 1)], 1, 30, 4, all.ContainsKey);
        Assert.Equal([4, 5], drop.Landing);
        Assert.Equal([(At(1, 4), At(0, 0))], drop.Trades);
    }

    [Fact]
    public void TooFewFreeSlotsTradeOnlyForTheMissingOnes()
    {
        var all = Full(1, 30);
        all.Remove(At(1, 12));
        (all[At(0, 0)], all[At(0, 1)]) = ("a", "b");
        var drop = GroupDrop.Plan([At(0, 0), At(0, 1)], 1, 30, 12, all.ContainsKey);
        Assert.Equal([12, 13], drop.Landing);
        Assert.Single(drop.Trades);
    }

    [Fact]
    public void AGroupSlidesInsideItsOwnBox()
    {
        var all = Full(0, 30);
        var group = new[] { At(0, 0), At(0, 1), At(0, 2) };
        var drop = GroupDrop.Plan(group, 0, 30, 3, all.ContainsKey);
        var after = Play(all, drop);
        Assert.Equal(("0.0", "0.1", "0.2"), (after[At(0, 3)], after[At(0, 4)], after[At(0, 5)]));
        Assert.Equal(new[] { "0.3", "0.4", "0.5" }, new[] { after[At(0, 0)], after[At(0, 1)], after[At(0, 2)] }.Order());
        foreach (var (from, to) in drop.Trades) Assert.Equal(all[from], after[to]);
    }

    [Fact]
    public void NobodyIsLostWhateverTheGroupAndTheCursor()
    {
        var random = new Random(7);
        for (var round = 0; round < 2000; round++)
        {
            var all = new Dictionary<SlotRef, string>();
            foreach (var box in new[] { 0, 1 })
                for (var i = 0; i < 30; i++)
                    if (random.Next(3) > 0) all[At(box, i)] = $"{box}.{i}";
            for (var i = 0; i < 1 + random.Next(6); i++) all[At(-1, i)] = $"p{i}";
            var group = all.Keys.OrderBy(_ => random.Next()).Take(1 + random.Next(12)).ToArray();
            var drop = GroupDrop.Plan(group, 1, 30, random.Next(30), all.ContainsKey);
            var after = Play(all, drop);
            Assert.Equal(all.Values.Order(), after.Values.Order());
            for (var i = 0; i < group.Length; i++) Assert.Equal(all[group[i]], after[At(1, drop.Landing[i])]);
            foreach (var (from, to) in drop.Trades) Assert.Equal(all[from], after[to]);
            // Whoever is in neither is where it was.
            foreach (var (at, name) in all.Where(p => !group.Contains(p.Key) && drop.Trades.All(t => t.From != p.Key))) Assert.Equal(name, after[at]);
        }
    }

    [Fact]
    public void AGroupLargerThanTheBoxHasNoLanding() =>
        Assert.Empty(GroupDrop.Plan([.. Enumerable.Range(0, 21).Select(i => At(0, i))], 1, 20, 0, _ => false).Landing);
}
