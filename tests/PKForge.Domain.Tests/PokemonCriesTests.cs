using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class PokemonCriesTests
{
    [Fact]
    public void Generation_1_to_5_saves_hear_the_legacy_cries_and_later_ones_the_latest()
    {
        Assert.Equal(new CryFile(25, true), PokemonCries.Resolve(25, 0, 1, CryStyle.Auto));
        Assert.Equal(new CryFile(25, true), PokemonCries.Resolve(25, 0, 5, CryStyle.Auto));
        Assert.Equal(new CryFile(25, false), PokemonCries.Resolve(25, 0, 6, CryStyle.Auto));
        // No save (the park, the Bank's own menus): the latest.
        Assert.Equal(new CryFile(25, false), PokemonCries.Resolve(25, 0, 0, CryStyle.Auto));
        Assert.Equal(new CryFile(25, false), PokemonCries.Resolve(25, 0, 1, CryStyle.Latest));
        Assert.Equal(new CryFile(25, true), PokemonCries.Resolve(25, 0, 9, CryStyle.Legacy));
    }

    [Fact]
    public void A_species_the_legacy_set_lacks_uses_its_latest_cry()
    {
        Assert.Equal(new CryFile(650, false), PokemonCries.Resolve(650, 0, 5, CryStyle.Legacy));
        Assert.Equal(new CryFile(1025, false), PokemonCries.Resolve(1025, 0, 3, CryStyle.Auto));
    }

    [Fact]
    public void Forms_with_a_cry_of_their_own_use_it_and_the_others_their_species_cry()
    {
        // Mega Charizard X, Gigantamax Charizard: PokeAPI forms with cries of their own.
        Assert.Equal(new CryFile(10034, false), PokemonCries.Resolve(6, 1, 9, CryStyle.Auto));
        Assert.Equal(new CryFile(10196, false), PokemonCries.Resolve(6, 0, 8, CryStyle.Auto, gigantamax: true));
        // Unown B has no PokeAPI pokemon of its own: Unown's cry.
        Assert.Equal(new CryFile(201, true), PokemonCries.Resolve(201, 1, 2, CryStyle.Auto));
        // A form the legacy set lacks falls back on the legacy species cry.
        Assert.Equal(new CryFile(6, true), PokemonCries.Resolve(6, 1, 9, CryStyle.Legacy));
    }

    [Fact]
    public void Eggs_and_unknown_species_stay_silent()
    {
        Assert.Null(PokemonCries.Resolve(25, 0, 3, CryStyle.Auto, egg: true));
        Assert.Null(PokemonCries.Resolve(0, 0, 3, CryStyle.Auto));
        Assert.Null(PokemonCries.Resolve(1300, 0, 3, CryStyle.Auto));
    }

    [Fact]
    public void Every_id_resolved_exists_in_its_set_and_the_sets_match_the_repository()
    {
        Assert.Equal(1351, PokemonCries.All(false).Count());
        Assert.Equal(673, PokemonCries.All(true).Count());
        foreach (var style in new[] { CryStyle.Auto, CryStyle.Latest, CryStyle.Legacy })
            foreach (var (key, _) in SpriteCatalog.Entries)
            {
                if (SpriteCatalog.ParseKey(key) is not { } look) continue;
                var cry = PokemonCries.Resolve(look.Species, look.Form, 3, style, look.Traits.Gigantamax);
                if (cry is null) continue;
                Assert.True(PokemonCries.Exists(cry.ApiId, cry.Legacy), $"{key} {style} → {cry.CachePath}");
            }
        Assert.Equal("https://raw.githubusercontent.com/PokeAPI/cries/main/cries/pokemon/legacy/150.ogg", new CryFile(150, true).Url.ToString());
    }

    [Fact]
    public void The_cache_forgets_the_least_recently_heard_first_but_never_a_kept_set()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        CachedCry[] files =
        [
            new("latest/1.ogg", 400, t.AddMinutes(3)),
            new("latest/2.ogg", 400, t.AddMinutes(1)),
            new("legacy/3.ogg", 400, t),
            new("latest/4.ogg", 400, t.AddMinutes(2)),
        ];
        Assert.Equal(["legacy/3.ogg", "latest/2.ogg"], PokemonCries.Evictions(files, 800));
        Assert.Empty(PokemonCries.Evictions(files, 1600));
        Assert.Equal(["latest/2.ogg", "latest/4.ogg"], PokemonCries.Evictions(files, 400, p => p.StartsWith("legacy/", StringComparison.Ordinal)));
    }
}
