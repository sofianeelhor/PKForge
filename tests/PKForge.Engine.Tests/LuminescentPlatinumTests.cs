using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Luminescent Platinum uses BDSP's v1.3 layout but marks its save revision
/// FFFF0134. This fixture is generated locally so no player's save is checked in.
/// </summary>
public sealed class LuminescentPlatinumTests
{
    private const uint Revision13Rev1 = 0xFFFF0134;

    private static byte[] LuminescentSave()
    {
        var save = new SAV8BS { OT = "PKForge", Version = GameVersion.BD, TID16 = 12345, SID16 = 54321 };
        var bytes = save.Write().ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, Revision13Rev1);
        // Recalculate the shared BDSP MD5 after changing the revision, exactly as
        // PKForge does when it writes a Luminescent candidate.
        return new SAV8BS(bytes).Write().ToArray();
    }

    /// <summary>
    /// A Pokémon sent from Luminescent Platinum to the Bank and back came home rewritten:
    /// its recorded format was not one PKForge knew, so the bytes were read as a Sword
    /// record and "converted" to the game they had never left.
    /// </summary>
    [Fact]
    public void APokemonComesBackFromTheBankExactlyAsItLeft()
    {
        var engine = new SaveEngine();
        using var home = engine.OpenSession(LuminescentSave());
        var mon = new PB8LUMI
        {
            Species = 25, CurrentLevel = 42, PID = 0xCAFE1234, EncryptionConstant = 0x0BADF00D,
            Version = GameVersion.BD, MetLocation = 197, MetLevel = 5, Ball = 4,
            OriginalTrainerName = "PKForge", TID16 = 12345, SID16 = 54321, Language = (int)LanguageID.English,
            Move1 = 84, Nickname = "PIKACHU",
        };
        mon.RefreshChecksum();
        var stored = new byte[mon.SIZE_STORED];
        mon.WriteDecryptedDataStored(stored);
        Assert.True(home.ImportSlot(0, 0, stored, nameof(PB8LUMI)));

        var banked = home.ExportSlot(0, 0);
        Assert.Equal(nameof(PB8LUMI), banked.Format);
        Assert.IsType<PB8LUMI>(EntityBytes.Parse(banked.Data, banked.Format));

        using var back = engine.OpenSession(LuminescentSave());
        Assert.True(back.ImportSlot(0, 3, banked.Data, banked.Format));

        Assert.Equal(banked.Data, back.ExportSlot(0, 3).Data);
    }

    [Fact]
    public void RecognizesTheReportedLuminescentRevision()
    {
        var bytes = LuminescentSave();

        Assert.True(SaveUtil.TryGetSaveFile(bytes, out var save));
        Assert.IsType<SAV8BSLuminescent>(save);

        var description = new SaveEngine().TryDescribe(bytes);

        Assert.NotNull(description);
        Assert.Equal("Luminescent Platinum", description.GameName);
        Assert.Equal(8, description.Generation);
    }

    [Fact]
    public void OpenSerializePreservesLuminescentHeaderAndRemainsValid()
    {
        var bytes = LuminescentSave();
        var engine = new SaveEngine();

        using var session = engine.OpenSession(bytes);
        var serialized = session.Serialize();

        Assert.Equal(Revision13Rev1, BinaryPrimitives.ReadUInt32LittleEndian(serialized.Span));
        Assert.True(serialized.Span.SequenceEqual(bytes));
        Assert.True(engine.Validate(serialized));
    }

    [Theory]
    [InlineData(0x00000034u)]
    public void DoesNotMistakeRetailRevisionForLuminescent(uint revision)
    {
        var bytes = LuminescentSave();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, revision);

        var description = new SaveEngine().TryDescribe(bytes);

        Assert.NotNull(description);
        Assert.NotEqual("Luminescent Platinum", description.GameName);
    }

    [Fact]
    public void RealFixtureRoundTripsWhenExplicitlyProvided()
    {
        var path = Environment.GetEnvironmentVariable("PKFORGE_LUMI_FIXTURE");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return; // Player saves are intentionally never checked into the repository.

        var original = File.ReadAllBytes(path);
        Assert.True(SaveUtil.TryGetSaveFile(original, out var save));
        Assert.IsType<SAV8BSLuminescent>(save);
        // Luminescent writes a different checksum than retail BDSP. A no-op open must
        // preserve its original bytes rather than "repairing" that mod-specific hash.

        using var session = new SaveEngine().OpenSession(original);
        Assert.True(session.Serialize().Span.SequenceEqual(original));
    }

    [Fact]
    public void GeneratorCanCreateAStarterInLuminescent()
    {
        using var session = new SaveEngine().OpenSession(LuminescentSave());
        var outcome = new LegalizerService().Generate(session, 0, 0,
            new GenerationRequest(25, 20, Shiny: false, Nature: null, Ability: null, Ball: null, Moves: null));

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(25, session.ReadEntity(0, 0).Species);
    }

    [Fact]
    public void LuminescentPokemonAreNeverFlaggedIllegal()
    {
        // PKHeX judges Lumi's own species and forms by retail rules; no verdict beats a false one.
        using var session = new SaveEngine().OpenSession(LuminescentSave());
        Assert.True(new LegalizerService().Generate(session, 0, 0,
            new GenerationRequest(25, 20, Shiny: false, Nature: null, Ability: null, Ball: null, Moves: null)).Success);
        var engine = (SaveEngineSession)session;
        var pk = engine.GetEntity(0, 0);
        pk.Move1 = 0xFFF; // nothing retail would accept
        pk.RefreshChecksum();
        engine.SaveFile.SetBoxSlotAtIndex(pk, 0, 0, EntityImportSettings.None);

        Assert.False(session.SupportsLegalityAnalysis);
        var legality = new LegalityService();
        Assert.True(legality.Analyze(session, 0, 0).Valid);
        Assert.Empty(legality.Sweep(session));
    }

    [Fact]
    public void LuminescentExclusiveItemsHaveNamesPouchesAndRoundTrip()
    {
        using var session = new SaveEngine().OpenSession(LuminescentSave());
        Assert.Contains(1823, session.GetPouchLegalItems("KeyItems"));
        Assert.Equal("GS Ball", session.GetItemNames()[1823]);

        session.SetItemCount("KeyItems", 1823, 1);
        var saved = session.Serialize();
        using var reloaded = new SaveEngine().OpenSession(saved);
        Assert.Contains(reloaded.GetBag().Single(p => p.Name == "KeyItems").Items, i => i.Id == 1823 && i.Count == 1);
    }

    [Fact]
    public void LuminescentDexUsesItsPackedExpandedLayout()
    {
        using var session = new SaveEngine().OpenSession(LuminescentSave());
        session.SetDexEntry(494, seen: true, caught: true);
        var saved = session.Serialize().ToArray();

        const int dex = 0x7A328;
        Assert.Equal(3, saved[dex + 493 / 2] >> 4); // species 494 is the high nibble
        using var reloaded = new SaveEngine().OpenSession(saved);
        Assert.True(reloaded.GetDexEntry(494).Caught);
    }

    [Fact]
    public void LegalityIsOffBecauseRetailDataDoesNotApply()
    {
        using var session = new SaveEngineSession(LuminescentSave());
        Assert.False(session.SupportsLegalityAnalysis);
        using var retail = new SaveEngineSession(new SAV8BS { Version = GameVersion.BD }.Write().ToArray());
        Assert.True(retail.SupportsLegalityAnalysis);
    }

    [Fact]
    public void CustomFormsHaveTheirLumiNames()
    {
        using var session = new SaveEngineSession(LuminescentSave());
        Assert.Equal(["Normal", "Mega", "Gigantamax", "Stitched"], session.GetFormChoices((int)Species.Gengar));
        Assert.Equal(["Normal", "Mega X", "Mega Y", "Armor MK2", "Armor MK1"], session.GetFormChoices((int)Species.Mewtwo));
        Assert.Equal(["Normal", "Crystal"], session.GetFormChoices((int)Species.Onix));
        // Pikachu has 18 forms in Lumi: the one PKHeX cannot name still gets a row.
        var pikachu = session.GetFormChoices((int)Species.Pikachu);
        Assert.Equal(18, pikachu.Count);
        Assert.Equal("Form 17", pikachu[^1]);
        // Every Lumi form list matches the form count its personal table declares.
        foreach (var species in new[] { Species.Venusaur, Species.Charizard, Species.Blastoise, Species.Gengar, Species.Onix, Species.Eevee, Species.Mewtwo })
            Assert.Equal(PersonalTable.BDSPLUMI[(ushort)species].FormCount, session.GetFormChoices((int)species).Count);
    }

    // ── 1.x versus 2.x ──
    // Luminescent's own exefs (github.com/z80rotom/Luminescent, src/patches/save_ser.cpp and
    // save_de.cpp) stamps 0xFFFF0000 in 1.x and 0xFFFF0000 | 0x0100 | 0x34 from 2.0 on; its loader
    // reads the packed national Pokédex only when bit 0x0100 is set, BDSP's 493-entry one otherwise.

    private const uint Revision1x = 0xFFFF0000;
    private const int Dex = 0x7A328;

    /// <summary>A Lumi save at a BDSP size (1.1 = 0xEDC20, 1.3 = 0xEF0A4) stamped with a revision.</summary>
    private static byte[] LumiSave(uint revision, int size = SaveUtil.SIZE_G8BDSP_3)
    {
        var bytes = LuminescentSave().AsSpan(0, size).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, revision);
        return bytes;
    }

    [Fact]
    public void TheTwoPointXStampSelectsThePackedNationalDex()
    {
        Assert.True(SaveUtil.TryGetSaveFile(LumiSave(Revision13Rev1), out var save));
        Assert.True(Assert.IsType<SAV8BSLuminescent>(save).HasNationalDex);
    }

    [Theory]
    [InlineData(SaveUtil.SIZE_G8BDSP_1)]
    [InlineData(SaveUtil.SIZE_G8BDSP_3)]
    public void AOnePointXSaveOpensAsLuminescentAndRoundTripsUntouched(int size)
    {
        var bytes = LumiSave(Revision1x, size);
        Assert.True(SaveUtil.TryGetSaveFile(bytes, out var save));
        Assert.False(Assert.IsType<SAV8BSLuminescent>(save).HasNationalDex);
        Assert.Equal("Luminescent Platinum", new SaveEngine().TryDescribe(bytes)!.GameName);

        using var session = new SaveEngine().OpenSession(bytes);
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));
    }

    /// <summary>
    /// A 1.x save keeps BDSP's u32-per-species Pokédex. Written as the 2.x packed layout,
    /// species 2's state landed in the high nibble of species 1's entry (an invalid state).
    /// </summary>
    [Fact]
    public void AOnePointXDexEntryIsWrittenInBdspLayout()
    {
        using var session = new SaveEngine().OpenSession(LumiSave(Revision1x));
        session.SetDexEntry(2, seen: true, caught: true);
        var saved = session.Serialize().ToArray();

        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(saved.AsSpan(Dex)));       // species 1 untouched
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(saved.AsSpan(Dex + 4)));   // species 2 caught
        using var reloaded = new SaveEngine().OpenSession(saved);
        Assert.True(reloaded.GetDexEntry(2).Caught);
        Assert.False(reloaded.GetDexEntry(1).Seen);
    }

    [Fact]
    public void AOnePointXSaveHasNoDexEntryPast493()
    {
        var bytes = LumiSave(Revision1x);
        using var session = new SaveEngine().OpenSession(bytes);
        Assert.False(session.GetDexEntry(494).Seen);
        session.SetDexEntry(494, seen: true, caught: true);
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));
    }

    [Fact]
    public void ImportingIntoAOnePointXSaveRegistersItInBdspLayout()
    {
        using var session = new SaveEngine().OpenSession(LumiSave(Revision1x));
        var mon = new PB8LUMI
        {
            Species = 2, CurrentLevel = 20, PID = 0x12345678, EncryptionConstant = 0x87654321,
            Version = GameVersion.BD, MetLevel = 5, Ball = 4, Gender = 0,
            OriginalTrainerName = "PKForge", TID16 = 12345, SID16 = 54321, Language = (int)LanguageID.English,
            Move1 = 33, Nickname = "IVYSAUR",
        };
        mon.RefreshChecksum();
        var stored = new byte[mon.SIZE_STORED];
        mon.WriteDecryptedDataStored(stored);
        Assert.True(session.ImportSlot(0, 0, stored, nameof(PB8LUMI)));
        var saved = session.Serialize().ToArray();

        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(saved.AsSpan(Dex)));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(saved.AsSpan(Dex + 4)));
    }

    // ── 3.0 (Re:Lumi) ──

    [Fact]
    public void AReLumiJsonSaveIsNamedAndRefused()
    {
        // The shape TeamLumi/Luminescent_ExLaunch writes (save_hooks.cpp, SaveSystem$$Save).
        var bytes = "{\"playerWork\":{\"_saveData\":{\"version\":52}},\"lumi\":{\"main\":{\"version\":1}}}"u8.ToArray();
        var refusal = Assert.Throws<InvalidDataException>(() => new SaveEngine().OpenSession(bytes));
        Assert.Contains("Pokémon Luminescent Platinum 3.0 (Re:Lumi) save", refusal.Message);
        Assert.Contains("can't open", refusal.Message);
    }

    [Theory]
    [InlineData("{\"playerWork\":{\"_saveData\":{}}}")]           // no Lumi block
    [InlineData("{\"lumi\":{\"main\":{}},\"playerWork\":{}}")]   // not the order Re:Lumi writes
    public void OtherJsonIsNotTakenForReLumi(string json)
    {
        Assert.False(RecognizedHacks.LuminescentReLumi(System.Text.Encoding.UTF8.GetBytes(json)));
        var refusal = Assert.Throws<InvalidDataException>(() => new SaveEngine().OpenSession(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.DoesNotContain("Re:Lumi", refusal.Message);
    }

    [Fact]
    public void ItemsLumiBringsBackCanBeHeld()
    {
        using var session = new SaveEngineSession(LuminescentSave());
        var held = new MonInfoService().GetHeldItems(session);
        Assert.Contains(538, held); // Eviolite
        Assert.Contains(540, held); // Rocky Helmet
        Assert.Equal(held.Count, held.Distinct().Count());
    }
}
