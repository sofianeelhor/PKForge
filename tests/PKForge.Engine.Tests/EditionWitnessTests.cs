using System.Buffers.Binary;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Which of two games that share a layout a save's own Pokémon were met in, counted.</summary>
public sealed class EditionWitnessTests
{
    private static PK3 Met(SaveFile save, GameVersion game, Species species, string? trainer = null)
    {
        var pk = new PK3 { Species = (ushort)species, CurrentLevel = 5, Version = game, ID32 = save.ID32, OriginalTrainerName = trainer ?? save.OT, Language = (int)LanguageID.English };
        pk.RefreshChecksum();
        return pk;
    }

    private static SAV3FRLG FireRed() => new() { OT = "RED", TID16 = 1234, SID16 = 5678 };

    [Fact]
    public void EachGameIsCountedByItsOwnPokemon()
    {
        var save = FireRed();
        save.SetPartySlotAtIndex(Met(save, GameVersion.LG, Species.Bulbasaur), 0);
        save.SetPartySlotAtIndex(Met(save, GameVersion.LG, Species.Pidgey), 1);
        save.SetPartySlotAtIndex(Met(save, GameVersion.FR, Species.Ekans), 2);
        save.SetPartySlotAtIndex(Met(save, GameVersion.LG, Species.Rattata, "BLUE"), 3); // came in a trade
        save.SetPartySlotAtIndex(Met(save, GameVersion.R, Species.Ralts), 4); // from another game altogether

        var counted = SaveParser.OwnPokemonByEdition(save);
        Assert.Equal([(GameVersion.FR, 1), (GameVersion.LG, 2)], counted.Select(own => (own.Key, own.Count())));
        // With both named, the edition is still not guessed.
        Assert.Null(SaveParser.EditionFromOwnPokemon(save));
    }

    [Fact]
    public void ASaveWithNoneOfItsOwnTellsNothing()
    {
        Assert.Empty(SaveParser.OwnPokemonByEdition(FireRed()));
        Assert.Empty(SaveParser.OwnPokemonByEdition(new SAV3E()));
    }

    [Fact]
    public void ABrokenPokemonIsNoWitness()
    {
        var save = FireRed();
        var broken = Met(save, GameVersion.LG, Species.Bulbasaur);
        save.SetPartySlotAtIndex(broken, 0);
        var stored = save.GetPartySlotAtIndex(0);
        Assert.Single(SaveParser.OwnPokemonByEdition(save));
        // Written with a checksum that no longer matches.
        stored.Species = (ushort)Species.Ivysaur;
        ((PK3)stored).Checksum ^= 0xFFFF;
        save.SetPartySlotAtIndex(stored, 0, new EntityImportSettings(UpdateToSaveFile: EntityImportOption.Disable, UpdateRecord: EntityImportOption.Disable, UpdatePokeDex: EntityImportOption.Disable));
        Assert.All(SaveParser.OwnPokemonByEdition(save).SelectMany(own => own), pk => Assert.True(pk.ChecksumValid));
    }

    /// <summary>A FireRed / LeafGreen image with every sector in its place, as a cartridge writes it.</summary>
    private static SAV3FRLG Whole()
    {
        var raw = new byte[0x20000];
        for (var i = 0; i < 14; i++)
        {
            var sector = raw.AsSpan(i * 0x1000, 0x1000);
            BinaryPrimitives.WriteUInt16LittleEndian(sector[0xFF4..], (ushort)i);
            BinaryPrimitives.WriteUInt32LittleEndian(sector[0xFF8..], 0x08012025);
            BinaryPrimitives.WriteUInt32LittleEndian(sector[0xFFC..], 1);
        }
        raw[6] = raw[7] = 0xFF; // an international name area
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0xAC), 1); // the game's own mark
        return new SAV3FRLG(raw) { OT = "RED", TID16 = 1234, SID16 = 5678 };
    }

    [Fact]
    public void TheEngineNamesTheGamesByTheirChoice()
    {
        var save = Whole();
        save.SetPartySlotAtIndex(Met(save, GameVersion.LG, Species.Bulbasaur), 0);
        var witness = Assert.Single(new SaveEngine().EditionWitnesses(save.Write().ToArray()));
        Assert.Equal(("leafgreen", 1), (witness.ChoiceId, witness.Count));
        Assert.Equal((int)Species.Bulbasaur, Assert.Single(witness.Shown).Species);
    }
}
