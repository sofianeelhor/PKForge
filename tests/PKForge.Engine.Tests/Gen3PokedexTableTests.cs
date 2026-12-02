using PKForge.Engine.Roms;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// A Gen 3 ROM's own Pokédex entries (<see cref="Gen3PokedexTable"/>), checked on the real ROMs in
/// PKFORGE_ROM_DIR: the vanilla games' known entries, and the hacks' own (Pokémon Clover's Semdrop
/// is a "Drop" Pokémon, not the Fox its id maps to in vanilla; Super Mariomon's Tattledex).
/// </summary>
public sealed class Gen3PokedexTableTests
{
    [Fact]
    public void RealRomsWhenProvided()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir))
            return;
        foreach (var path in Directory.EnumerateFiles(dir, "*.gba"))
        {
            var file = Path.GetFileName(path);
            var rom = File.ReadAllBytes(path);
            var dex = Gen3PokedexTable.Find(rom, Gen3SpeciesNameTable.Find(rom));
            Assert.True(dex is not null, $"no Pokédex in {file}");

            if (file.Contains("Emerald (U)", StringComparison.Ordinal) || file.Contains("FireRed Version", StringComparison.Ordinal))
            {
                var bulbasaur = dex.EntryOf(1)!;
                Assert.Equal(("SEED", 7, 69), (bulbasaur.Category, bulbasaur.Height, bulbasaur.Weight));
                Assert.Equal("WOOD GECKO", dex.EntryOf(277)!.Category);   // Treecko: species 277, Pokédex 252
                Assert.StartsWith(file.Contains("Emerald") ? "BULBASAUR can be seen napping" : "There is a plant seed", bulbasaur.Description);
                Assert.DoesNotContain("\n", bulbasaur.Description);       // lines joined
            }
            else if (file.Contains("Clover", StringComparison.OrdinalIgnoreCase))
            {
                var semdrop = dex.EntryOf(37)!;
                Assert.Equal("Drop", semdrop.Category);
                Assert.StartsWith("Semdrops are slimy and translucid.", semdrop.Description);
            }
            else if (file.Contains("Seaglass", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("Seed", dex.EntryOf(1)!.Category);
                Assert.StartsWith("Bulbasaur can be seen napping", dex.EntryOf(1)!.Description);
                Assert.Equal("Wood Gecko", dex.EntryOf(252)!.Category);   // national numbering
            }
            else if (file.Contains("Mariomon", StringComparison.OrdinalIgnoreCase))
            {
                // The "Tattledex" holds only the game's own species, from Piranha Plant (906).
                Assert.Equal("Flytrap", dex.EntryOf(906)!.Category);
                Assert.Null(dex.EntryOf(1));
            }
        }
    }
}
