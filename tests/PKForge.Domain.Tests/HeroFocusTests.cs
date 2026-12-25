using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Every bundled banner has a place to look at.</summary>
public sealed class HeroFocusTests
{
    private static IEnumerable<string> Banners()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.slnx")) && !Directory.Exists(Path.Combine(directory.FullName, "src", "PKForge.App"))) directory = directory.Parent;
        return Directory.EnumerateFiles(Path.Combine(directory!.FullName, "src", "PKForge.App", "Resources", "GameHero"), "*.png").Select(file => Path.GetFileNameWithoutExtension(file)!);
    }

    [Fact]
    public void EveryBannerWasLookedAt()
    {
        var places = (Dictionary<string, float>)typeof(HeroFocus).GetField("Places", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        Assert.Equal(Banners().Order(StringComparer.Ordinal), places.Keys.Order(StringComparer.Ordinal));
        Assert.All(places.Values, at => Assert.InRange(at, 0f, 1f));
    }

    [Theory]
    [InlineData("Pokémon Platinum", .485f)]
    [InlineData("Platinum", .485f)]
    [InlineData("FireRed / LeafGreen", .64f)]
    [InlineData("Pokémon Blue", .72f)]
    [InlineData("Let's Go, Eevee!", .5f)]
    [InlineData("Pokémon Lazarus", .5f)]
    [InlineData(null, .5f)]
    public void AGameIsFoundByTheNameItsPicturesAreAskedFor(string? label, float at) => Assert.Equal(at, HeroFocus.Of(label));
}
