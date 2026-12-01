using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Which ROM belongs to which save (<see cref="JsonRomLinkStore"/>), and the Bank's in-game name.</summary>
public sealed class RomLinkStoreTests
{
    [Fact]
    public void LinksAndDeclinesSurviveAReload()
    {
        var path = Path.Combine(Path.GetTempPath(), "pkforge-romlinks-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new JsonRomLinkStore(path);
            store.Set(new RomLink("save-a", "rom-a"));
            store.Set(new RomLink("save-b", null, Declined: true));
            store.Set(new RomLink("save-c", null)); // nothing to remember: not kept

            var reloaded = new JsonRomLinkStore(path);
            Assert.Equal("rom-a", reloaded.Get("save-a")?.RomDocumentId);
            Assert.True(reloaded.Get("save-b")?.Declined);
            Assert.Null(reloaded.Get("save-c"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void TheGamesOwnNameWinsOverTheNationalOne()
    {
        var info = new BankEntryInfo(906, 0, false, "PIRANHA P.", 20, 3, "test");
        Assert.Equal("Pecharunt", info.SpeciesNameOr("Pecharunt"));

        var named = info with { Rom = new RomOrigin("ABC", "MARIOMON 1.5", 906, "PIRANHA P.", NameMatchesNickname: true) };
        Assert.Equal("PIRANHA P.", named.SpeciesNameOr("Pecharunt"));

        var unnamed = info with { Rom = new RomOrigin("ABC", null, 906, null, false) };
        Assert.Equal("Pecharunt", unnamed.SpeciesNameOr("Pecharunt"));
    }
}
