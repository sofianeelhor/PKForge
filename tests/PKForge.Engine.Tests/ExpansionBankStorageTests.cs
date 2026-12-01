using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine.Expansion;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The Bank as plain storage for pokeemerald-expansion Pokémon (<see cref="ExpansionEntity"/>):
/// a record leaves the save byte for byte, is kept sealed (no PKHeX reading, no other game),
/// and goes back into its own hack unchanged. Built on a synthetic save, so it runs on CI:
/// the real expansion samples are gitignored.
/// </summary>
public sealed class ExpansionBankStorageTests
{
    private static readonly ExpansionProfile Profile = ExpansionProfile.StandardExpansion;
    private const string Format = "PK3XSTD";

    // Raw expansion species 512 (> 511: a record only the expansion's 11-bit species field can hold).
    private const int ExpansionSpecies = 512;

    [Fact]
    public void ExportIsTheStoredRecordByteForByte()
    {
        var (save, party, boxed) = SyntheticSave();
        using var session = Open(save);

        var fromBox = session.ExportSlot(0, 0);
        Assert.Equal(Format, fromBox.Format);
        Assert.EndsWith(".pk3xstd", fromBox.FileName);
        Assert.Equal(boxed[0], fromBox.Data);

        // A party Pokémon gives its boxed record: the first 80 bytes, exactly as stored.
        var fromParty = session.ExportSlot(-1, 0);
        Assert.Equal(party[..80], fromParty.Data);
    }

    [Fact]
    public void BankRoundTripPutsBackEveryByte()
    {
        var (save, _, boxed) = SyntheticSave();
        var engine = new SaveEngine();
        var bankRoot = Path.Combine(Path.GetTempPath(), "pkforge-sealed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bank = new FileBankService(bankRoot);

            // Save → Bank (a move): the record is described, stored, and the slot emptied.
            byte[] released;
            Guid id;
            using (var game = engine.OpenSession(save, "test.sav"))
            {
                Assert.IsType<ExpansionEngineSession>(game);
                var export = game.ExportSlot(0, 1);
                var info = engine.TryDescribeEntity(export.Data, "test.sav", export.Format);
                Assert.NotNull(info);
                Assert.Equal(Format, info.Format);
                Assert.Equal(ExpansionSpecies, info.Species); // id 512 is national 512 in the tables
                id = bank.Add(export.Data, info).Id;
                game.ReleaseSlot(0, 1);
                Assert.True(game.ReadEntity(0, 1).IsEmpty);
                released = game.Serialize().ToArray();
            }
            Assert.Null(engine.CheckWriteSafety(save, released, WriteScope.Only(new SlotRef(0, 1))));

            // The Bank hands back exactly what it was given.
            var stored = bank.GetData(id);
            Assert.Equal(boxed[1], stored);

            // Bank → the same save: the preview says it goes home unchanged, then it lands.
            using (var scratch = engine.OpenSession(released, "test.sav"))
            {
                var preview = new TransferPreviewService().Preview(scratch, 0, 1, stored, Format);
                Assert.NotNull(preview);
                Assert.Equal("It goes back into its own game exactly as it was stored.", Assert.Single(preview.Changes));
            }
            using var home = engine.OpenSession(released, "test.sav");
            Assert.True(home.ImportSlot(0, 1, stored, Format));
            var restored = home.Serialize().ToArray();

            Assert.Equal(boxed[1], home.ExportSlot(0, 1).Data);
            Assert.Null(engine.CheckWriteSafety(released, restored, WriteScope.Only(new SlotRef(0, 1))));
            // Out and back into the same slot: the whole file is the original again.
            Assert.Equal(save, restored);
        }
        finally
        {
            if (Directory.Exists(bankRoot)) Directory.Delete(bankRoot, recursive: true);
        }
    }

    [Fact]
    public void ImportTakesOnlyItsOwnRecordsIntoEmptyBoxSlots()
    {
        var (save, _, boxed) = SyntheticSave();
        using var session = Open(save);

        Assert.False(session.ImportSlot(-1, 1, boxed[0], Format));                  // never into the party
        Assert.False(session.ImportSlot(0, 0, boxed[0], Format));                   // never over a Pokémon
        Assert.False(session.ImportSlot(0, 5, boxed[0][..79], Format));             // not a whole record
        Assert.False(session.ImportSlot(0, 5, boxed[0], "PK3XLAZ"));                // another hack's record
        var damaged = boxed[0].ToArray();
        damaged[0x30] ^= 0xFF;
        Assert.False(session.ImportSlot(0, 5, damaged, Format));                    // checksum broken
        Assert.Throws<NotSupportedException>(() => session.ImportSlot(0, 5, new byte[100], "PK3"));
        Assert.Equal(save, session.Serialize().ToArray());                          // nothing landed

        Assert.True(session.ImportSlot(0, 5, boxed[0], Format));
        Assert.Equal(boxed[0], session.ExportSlot(0, 5).Data);
    }

    [Fact]
    public void SealedRecordsNeverReachPkhexOrAnotherGame()
    {
        var (save, _, boxed) = SyntheticSave();
        var engine = new SaveEngine();

        Assert.Equal(Format, EntityBytes.Normalize("Pikachu.pk3xstd"));
        Assert.True(EntityBytes.IsSealed(Format));
        Assert.False(EntityBytes.IsSealed("PK3"));
        Assert.Null(EntityBytes.Parse(boxed[0], Format));
        Assert.Equal("pokeemerald-expansion", EntityBytes.RomHackGame(Format));
        Assert.Null(engine.OpenEntitySession(boxed[0], "test", Format));

        // A retail Emerald save refuses it, and says which game can take it.
        using var emerald = engine.OpenBlankSession(3);
        Assert.False(emerald.ImportSlot(0, 0, boxed[0], Format));
        var why = TransferCompatibility.ExplainRefusal(boxed[0], "Test", emerald.Snapshot.Format, 3, "Emerald", Format);
        Assert.Contains("only a pokeemerald-expansion save can take it back", why);

        // The Living Dex Autopilot never plans a sealed Bank entry.
        var bankRoot = Path.Combine(Path.GetTempPath(), "pkforge-sealed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bank = new FileBankService(bankRoot);
            using (var game = Open(save))
            {
                var export = game.ExportSlot(0, 0);
                bank.Add(export.Data, engine.TryDescribeEntity(export.Data, "test.sav", export.Format)!);
            }
            Assert.Single(bank.GetAll());
            Assert.Empty(LivingDexSources.FromBank(bank).Holdings);
        }
        finally
        {
            if (Directory.Exists(bankRoot)) Directory.Delete(bankRoot, recursive: true);
        }
    }

    // ── Synthetic save ──

    private static ExpansionEngineSession Open(byte[] bytes) => new(bytes, "test");

    /// <summary>
    /// A minimal standard pokeemerald-expansion save: both rotating slots stamped (slot 0 live),
    /// one party Pokémon and two boxed ones of an expansion-only species, every sector
    /// checksummed over the profile's windows. Returns the save, the stored party record and
    /// the stored records of box 1 slots 1 and 2.
    /// </summary>
    private static (byte[] Save, byte[] Party, byte[][] Boxed) SyntheticSave()
    {
        var party = Record(0x1234_5671, party: true);
        byte[][] boxed = [Record(0x2345_6782, party: false), Record(0x3456_7893, party: false)];

        var saveBlock1 = new byte[Profile.SaveBlock1Size];
        saveBlock1[Profile.PartyCountOffset] = 1;
        party.CopyTo(saveBlock1, Profile.PartyOffset);
        var storage = new byte[Profile.StorageSize];
        for (var slot = 0; slot < boxed.Length; slot++)
            boxed[slot].CopyTo(storage, Profile.StorageBoxOffset + slot * Profile.BoxMonSize);

        var data = new byte[ExpansionFormat.FileSize];
        for (var rotation = 0; rotation < 2; rotation++)
        for (var id = 0; id < ExpansionFormat.SectionCount; id++)
        {
            var offset = (rotation * ExpansionFormat.SectionCount + id) * ExpansionFormat.SectorSize;
            if (rotation == 0)
            {
                var (block, first) = id switch
                {
                    >= 1 and <= 4 => (saveBlock1, 1),
                    >= 5 => (storage, 5),
                    _ => ((byte[]?)null, 0),
                };
                if (block is not null)
                {
                    var start = (id - first) * Profile.SectorDataSize;
                    var length = Math.Min(Profile.SectorDataSize, block.Length - start);
                    if (length > 0) block.AsSpan(start, length).CopyTo(data.AsSpan(offset));
                }
            }
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset + 0xFF4), (ushort)id);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 0xFF8), ExpansionFormat.Signature);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 0xFFC), rotation == 0 ? 2u : 1u);
            ExpansionFormat.WriteChecksum(data, offset, ExpansionFormat.Window(Profile, id));
        }

        Assert.Equal(ExpansionGame.StandardExpansion, ExpansionFormat.LooksLike(data)?.Game);
        return (data, party, boxed);
    }

    /// <summary>An encrypted expansion record of <see cref="ExpansionSpecies"/>, as the game stores it.</summary>
    private static byte[] Record(uint pid, bool party)
    {
        var pk = new PK3
        {
            PID = pid,
            ID32 = 0x0BAD_F00D,
            Nickname = "SEALED",
            OriginalTrainerName = "TEST",
            Language = 2,
        };
        // The expansion's growth substruct: 11-bit species at 0x20, 21-bit EXP at 0x24.
        BinaryPrimitives.WriteUInt16LittleEndian(pk.Data[0x20..], ExpansionSpecies);
        BinaryPrimitives.WriteUInt32LittleEndian(pk.Data[0x24..], 1000);
        pk.RefreshChecksum();
        var record = new byte[party ? 100 : 80];
        if (party)
        {
            pk.Data[0x54] = 10; // level: party tail, never part of the boxed record
            pk.WriteEncryptedDataParty(record);
        }
        else
        {
            pk.WriteEncryptedDataStored(record);
        }
        return record;
    }
}
