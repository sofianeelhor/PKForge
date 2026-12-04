using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class BankBoxRemapTests
{
    [Fact]
    public void SwapTradesTwoBoxes()
    {
        var swap = BankBoxRemap.Swap(4, 1, 3);
        Assert.Equal([0, 3, 2, 1], swap.NewIndexOf);
        Assert.Equal(4, swap.NewCount);
        Assert.True(BankBoxRemap.Swap(4, 2, 2).IsIdentity);
    }

    [Fact]
    public void MoveSlidesTheBoxesInBetween()
    {
        Assert.Equal([3, 0, 1, 2, 4], BankBoxRemap.Move(5, 0, 3).NewIndexOf);
        Assert.Equal([1, 2, 3, 0, 4], BankBoxRemap.Move(5, 3, 0).NewIndexOf);
        Assert.True(BankBoxRemap.Move(5, 2, 2).IsIdentity);
    }

    [Fact]
    public void InsertAndRemoveShiftTheRest()
    {
        var insert = BankBoxRemap.Insert(3, 1);
        Assert.Equal([0, 2, 3], insert.NewIndexOf);
        Assert.Equal(4, insert.NewCount);
        Assert.Equal([0, 1, 2], BankBoxRemap.Insert(3, 3).NewIndexOf);

        var remove = BankBoxRemap.Remove(4, 1);
        Assert.Equal([0, -1, 1, 2], remove.NewIndexOf);
        Assert.Equal(3, remove.NewCount);
        Assert.Null(remove.Map(1));
        Assert.Equal(1, remove.Map(2));
        Assert.Null(remove.Map(9));
        Assert.Throws<InvalidOperationException>(() => BankBoxRemap.Remove(1, 0));
    }

    [Fact]
    public void EveryBuiltRemapIsAValidPermutation()
    {
        for (var count = 1; count <= 6; count++)
        for (var a = 0; a < count; a++)
        {
            BankBoxRemap.Insert(count, a).Validate(count);
            if (count > 1) BankBoxRemap.Remove(count, a).Validate(count);
            for (var b = 0; b < count; b++)
            {
                BankBoxRemap.Swap(count, a, b).Validate(count);
                BankBoxRemap.Move(count, a, b).Validate(count);
            }
        }
    }

    [Fact]
    public void BoxesSentToTheEndKeepTheirOrderAndTheOthersCloseUp()
    {
        Assert.Equal([0, 4, 1, 5, 2, 3], BankBoxRemap.ToEnd(6, [3, 1]).NewIndexOf);
        Assert.True(BankBoxRemap.ToEnd(4, []).IsIdentity);
        Assert.True(BankBoxRemap.ToEnd(3, [0, 1, 2]).IsIdentity);
        BankBoxRemap.ToEnd(6, [3, 1]).Validate(6);
        Assert.Throws<ArgumentOutOfRangeException>(() => BankBoxRemap.ToEnd(3, [3]));
    }

    [Theory]
    [InlineData("color:3", "color:3")]
    [InlineData("art:box_wp01xy", "art:box_wp01xy")]
    [InlineData("art:../evil", null)]
    [InlineData("art:", null)]
    [InlineData("color:-1", null)]
    [InlineData("color:x", null)]
    [InlineData("paint:1", null)]
    [InlineData(null, null)]
    public void WallpaperIdsRoundTripAndRejectJunk(string? stored, string? expected) =>
        Assert.Equal(expected, BankWallpaper.Parse(stored)?.Id);

    [Fact]
    public void EveryCatalogWallpaperIsABundledAsset()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "PKForge.sln"))) root = Path.GetDirectoryName(root)!;
        var bundled = Directory.EnumerateFiles(Path.Combine(root, "external/PKHeX/PKHeX.Drawing.Misc/Resources/img/box"), "*.png", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension).ToHashSet();
        var listed = BankWallpaper.ArtCatalog.SelectMany(g => g.Assets).ToList();
        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.All(listed, asset => Assert.Contains(asset, bundled));
        Assert.All(listed, asset => Assert.Equal("art:" + asset, BankWallpaper.Art(asset).Id));
        // PKHeX 26.10 (86afdc9f4) bundles 17 more pictures: Emerald's Walda wallpaper, Pokémon Box
        // Ruby & Sapphire's extras (the last one is the empty "My Wallpaper" frame) and Colosseum /
        // XD backdrops at another size (384x320). Offering them in the Bank picker is a visual
        // choice left to the maintainer; every other bundled picture must still be listed.
        Assert.Equal(bundled.Except(NotOfferedYet).Order(), listed.Order());
    }

    private static readonly string[] NotOfferedYet =
    [
        "box_wp17e",
        "box_wp17rs", "box_wp18rs", "box_wp19rs", "box_wp20rs", "box_wp21rs",
        "box_wp01colo", "box_wp02colo", "box_wp03colo",
        "box_wp01xd", "box_wp02xd", "box_wp03xd", "box_wp04xd", "box_wp05xd", "box_wp06xd", "box_wp07xd", "box_wp08xd",
    ];
}
