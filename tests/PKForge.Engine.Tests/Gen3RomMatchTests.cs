using PKForge.Engine.Roms;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Judging whether a ROM belongs to a save by the save's own Pokémon (<see cref="Gen3RomMatch"/>).</summary>
public sealed class Gen3RomMatchTests
{
    private static readonly string[] Starters = ["??????????", "BULBASAUR", "IVYSAUR", "VENUSAUR"];

    [Fact]
    public void EveryPokemonRenamedStillFitsItsOwnRom()
    {
        // A player who renames everything: no nickname is a species name, coverage decides.
        var hack = Table([.. Starters, "REDMON", "BLUEMON"]);
        (int, string)[] save = [(4, "Sparky"), (5, "Gofu"), (4, "Bombon"), (1, "Leafy")];

        var verdict = Gen3RomMatch.Compare(hack, save);

        Assert.Equal((4, 4, 0), (verdict.Checked, verdict.Covered, verdict.SpeciesNicknames));
        Assert.True(verdict.Fits);
    }

    [Fact]
    public void AnotherGamesRomLeavesTheHacksSpeciesUnnamed()
    {
        var vanilla = Table(Starters); // no names past id 3
        (int, string)[] save = [(4, "Sparky"), (5, "Gofu"), (1, "Leafy")];

        var verdict = Gen3RomMatch.Compare(vanilla, save);

        Assert.Equal((3, 1), (verdict.Checked, verdict.Covered));
        Assert.True(verdict.CoverageShort);
        Assert.False(verdict.Fits);
    }

    [Fact]
    public void SpeciesNameNicknamesCatchARomThatNumbersDifferently()
    {
        // Same id range, other order: coverage is complete, but Pokémon still called by their
        // species name are another species in this ROM.
        var related = Table([.. Starters, "BLUEMON", "REDMON", "GREENMON"]);
        (int, string)[] save = [(4, "REDMON"), (5, "BLUEMON"), (4, "REDMON"), (6, "GREENMON"), (1, "Leafy")];

        var verdict = Gen3RomMatch.Compare(related, save);

        Assert.False(verdict.CoverageShort);
        Assert.Equal((4, 1), (verdict.SpeciesNicknames, verdict.SpeciesNicknamesAgree));
        Assert.True(verdict.NicknamesDisagree);

        // A single coincidence (a Goomba called "MINION") is not enough to speak against a ROM.
        var own = Table([.. Starters, "REDMON", "BLUEMON", "MINION"]);
        var coincidence = Gen3RomMatch.Compare(own, [(4, "MINION"), (5, "Gofu"), (4, "Sparky")]);
        Assert.True(coincidence.Fits);
    }

    [Fact]
    public void NoPokemonMeansUnknownAndNamesCompareLoosely()
    {
        Assert.True(Gen3RomMatch.Compare(Table(Starters), []).Unknown);
        Assert.True(Gen3RomMatch.SameName("Bulbasaur", "BULBASAUR "));
        Assert.False(Gen3RomMatch.SameName(null, "BULBASAUR"));
    }

    [Fact]
    public void RealSaveWhenProvided()
    {
        // PKFORGE_ROM_DIR holding Super Mariomon's ROM and save, plus other Gen 3 ROMs (never in the repo).
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir))
            return;
        var savePath = Directory.EnumerateFiles(dir, "*Mariomon*.sav").FirstOrDefault();
        if (savePath is null) return;
        using var session = new SaveEngine().OpenSession(File.ReadAllBytes(savePath), "mariomon.sav");
        var records = Gen3RomMatch.Records(session, max: 500);
        Assert.NotEmpty(records);
        foreach (var romPath in Directory.EnumerateFiles(dir, "*.gba"))
        {
            var verdict = Gen3RomMatch.Compare(Gen3SpeciesNameTable.Find(File.ReadAllBytes(romPath))!, records);
            var own = Path.GetFileName(romPath).Contains("Mariomon", StringComparison.OrdinalIgnoreCase);
            Assert.True(own == verdict.Fits, $"{Path.GetFileName(romPath)}: {verdict}");
        }
    }

    [Fact]
    public void ReadsRawIdsAndNicknameFieldsFromASave()
    {
        var engine = new SaveEngine();
        using var session = engine.OpenBlankSession(3);
        var pk = new PK3 { Species = (ushort)Species.Treecko, PID = 0x1234_5678, ID32 = 0x0BAD_F00D, Language = 2, OriginalTrainerName = "TEST" };
        pk.Nickname = "TREECKO";
        pk.RefreshChecksum();
        var bytes = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(bytes);
        Assert.True(session.ImportSlot(0, 0, bytes, "PK3"));

        var records = Gen3RomMatch.Records(session);

        // Treecko is national 252 but internal 277: the ROM is indexed by the internal id.
        var record = Assert.Single(records);
        Assert.Equal(277, record.Species);
        Assert.Equal("TREECKO", record.Nickname);
    }

    private static Gen3SpeciesNameTable Table(string[] names)
    {
        var rom = new byte[0x4000];
        for (var i = 0; i < names.Length; i++)
        {
            var at = 0x100 + i * 11;
            for (var c = 0; c < names[i].Length; c++)
                rom[at + c] = StringConverter3.SetG3Char(names[i][c], (int)LanguageID.English);
            rom[at + names[i].Length] = 0xFF;
        }
        return Gen3SpeciesNameTable.Find(rom)!;
    }
}
