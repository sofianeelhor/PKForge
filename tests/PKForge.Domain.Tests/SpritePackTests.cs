using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class SpritePackTests
{
    [Theory]
    [InlineData("Poké Ball", "poke-ball")]
    [InlineData("King’s Rock", "kings-rock")]
    [InlineData("King's Rock", "kings-rock")]
    [InlineData("Upgrade", "up-grade")]
    [InlineData("Pretty Feather", "pretty-wing")]
    [InlineData("Pikipek Feather", "pikipek-feather")]
    [InlineData("Normalium Z", "normalium-z--held")]
    [InlineData("Ilima’s Normalium Z", "ilimas-normalium-z")]
    public void ItemSlugIsTheNamePokeApiFilesItUnder(string name, string slug) =>
        Assert.Equal(slug, SpritePack.ItemSlug(name));

    [Theory]
    [InlineData("poke ba", "Poké Ball")]
    [InlineData("kings r", "King’s Rock")]
    [InlineData("upgr", "Upgrade")]
    public void SearchingAnItemOnlyMindsItsLetters(string typed, string name) =>
        Assert.Contains(SpritePack.Letters(typed), SpritePack.Letters(name), StringComparison.Ordinal);

    [Theory]
    [InlineData("bdsp/6-0-s.png", true)]
    [InlineData("home/6-s.png", false)]
    [InlineData("../bdsp/6.png", false)]
    [InlineData("bdsp/../../x.png", false)]
    [InlineData("/bdsp/6.png", false)]
    [InlineData("bdsp/sub/6.png", false)]
    [InlineData("other/6.png", false)]
    [InlineData("bdsp/.hidden.png", false)]
    [InlineData("bdsp/6.exe", false)]
    [InlineData("bdsp\\6.png", false)]
    [InlineData("bdsp/", false)]
    [InlineData("", false)]
    public void TheArchiveNameCheckOnlyAcceptsPlainCacheFiles(string name, bool safe) =>
        Assert.Equal(safe, SpritePack.IsSafeEntryName(name));
}
