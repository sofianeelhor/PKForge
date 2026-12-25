using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class ColorReducerTests
{
    [Fact]
    public void AnyPictureComesDownToThePalette()
    {
        var random = new Random(4);
        var pixels = Enumerable.Range(0, 20000).Select(_ => 0xFF000000 | (uint)random.Next(1 << 24)).ToArray();
        ColorReducer.Reduce(pixels, 56);
        Assert.InRange(pixels.Distinct().Count(), 40, 56);
        Assert.All(pixels, pixel => Assert.Equal(0xFFu, pixel >> 24));
    }

    [Fact]
    public void ASmallVividMarkKeepsItsColour()
    {
        // A wide ground of near greys, and a gold mark of one pixel in five hundred.
        var pixels = Enumerable.Range(0, 100_000).Select(i => i % 500 == 0 ? 0xFFE8B010u : 0xFF000000 | (uint)(64 + i % 96) * 0x010101u).ToArray();
        ColorReducer.Reduce(pixels, 8);
        var gold = pixels[0];
        Assert.InRange((int)(gold >> 16 & 255), 215, 245);
        Assert.InRange((int)(gold & 255), 5, 50);
    }

    [Fact]
    public void APictureOfOneColourStaysWhole()
    {
        var pixels = Enumerable.Repeat(0xFF204080u, 64).ToArray();
        ColorReducer.Reduce(pixels, 56);
        Assert.Equal(0xFF244484u, Assert.Single(pixels.Distinct()));
        ColorReducer.Reduce([], 56);
    }
}
