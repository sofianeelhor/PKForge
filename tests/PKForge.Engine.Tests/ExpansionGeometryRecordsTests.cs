using PKForge.Engine.Expansion;
using PKForge.Engine.Roms;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Team Rocket Edition's save geometry holding pokeemerald-expansion's own records (Super
/// Mariomon): told apart by the record header, read with the expansion's layout, and still the
/// same game to the Bank, so Pokémon banked before go back.
/// </summary>
public sealed class ExpansionGeometryRecordsTests
{
    [Fact]
    public void TheRecordHeaderTellsTheLayoutsApart()
    {
        var expansion = new byte[80];
        expansion[0x12] = 0x02; // language
        expansion[0x13] = 0x02; // hasSpecies
        Assert.True(ExpansionFormat.HasStandardHeader(expansion));

        var egg = (byte[])expansion.Clone();
        egg[0x13] = 0x86; // hasSpecies, isEgg, the spare bit
        Assert.True(ExpansionFormat.HasStandardHeader(egg));

        var teamRocket = new byte[80];
        teamRocket[0x12] = 0x12; // language and Team Rocket Edition's flag at bit 4
        teamRocket[0x13] = 0xC4; // "J", the first letter of the trainer's name
        Assert.False(ExpansionFormat.HasStandardHeader(teamRocket));

        var badEgg = (byte[])expansion.Clone();
        badEgg[0x13] = 0x03;
        Assert.False(ExpansionFormat.HasStandardHeader(badEgg));
    }

    [Fact]
    public void SuperMariomonReadsAsExpansionRecordsAndKeepsItsTag()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir)
            || Directory.EnumerateFiles(dir, "*Mariomon*.sav").FirstOrDefault() is not { } path)
            return;
        var save = File.ReadAllBytes(path);
        var profile = ExpansionFormat.LooksLike(save)!;
        Assert.Same(ExpansionProfile.TeamRocketEditionGeometry, profile);
        Assert.Equal(ExpansionMonCodec.Standard, profile.Codec);
        Assert.Equal("PK3XTRE", ExpansionEntity.FormatOf(profile)); // Pokémon banked before go back

        var sections = ExpansionFormat.SectionOffsets(save);
        var block = ExpansionFormat.ReadBlock(save, sections, profile, ExpansionFormat.SaveBlock1FirstSection,
            ExpansionFormat.SaveBlock1Sections, profile.SaveBlock1Size);
        var party = Enumerable.Range(0, block[profile.PartyCountOffset])
            .Select(i => new ExpansionMon(block, profile.PartyOffset + i * profile.PartyMonSize, true, profile.TableData, profile.Codec))
            .ToList();
        Assert.All(party, mon => Assert.Contains(mon.OriginalTrainerName, new[] { "Ignica", "SAILOR" }));
        Assert.Contains(party, mon => mon.Friendship > 0);
        Assert.All(party, mon => Assert.InRange(mon.Ball, 1, 30));
        // The traded one: 3 PP Ups on a 20-PP first move, stored at 32 PP.
        var traded = party.Single(mon => mon.OriginalTrainerName == "SAILOR");
        Assert.Equal((3, 32), (traded.MovePpUps[0], traded.MovePp[0]));

        // A banked record of this save reads the same way, by its own header.
        using var session = new SaveEngine().OpenSession(save, "mariomon.sav");
        var slot = session.Snapshot.Slots.First(s => s.Box >= 0 && s.Species > 0 && !s.IsEgg);
        var export = session.ExportSlot(slot.Box, slot.Slot);
        Assert.Equal("PK3XTRE", export.Format);
        var record = Gen3RomRecord.Read(export.Data, export.Format)!;
        Assert.DoesNotContain(record.OriginalTrainer, c => c is 'ェ' or '>' or 'Á');
    }
}
