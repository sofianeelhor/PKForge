using System.Buffers.Binary;
using System.Text;
using PKForge.Domain;
using PKForge.Engine.BoundlessBlack2;
using PKHeX.Core;
using Xunit;
using static PKForge.Engine.BoundlessBlack2.BoundlessBlack2Format;

namespace PKForge.Engine.Tests;

/// <summary>
/// Pokémon Boundless Black 2 (v1.0.9). The first part needs no file: a sealed blank save, built the
/// way the game lays one out, carries every write rule. The second reads the save sent with issue #98
/// (kept out of the repository; those cases skip without it): 2 badges and a
/// party of three at level 21. Its expectations were read with an independent Python decoder, and the
/// write rules were checked in the game itself (melonDS core).
/// </summary>
public sealed class BoundlessBlack2Tests
{
    private const string SampleFile = "romhacks/boundless-black-2-issue98.sav";
    private const int LiveSlot = 0x8_0000;

    private static BoundlessBlack2Data Data => BoundlessBlack2Data.Instance;

    private static byte[]? Sample()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", SampleFile);
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static BoundlessBlack2EngineSession Open(byte[] bytes) => new(bytes, "Boundless Black 2");

    /// <summary>A plain 136-byte record, checksum set.</summary>
    private static byte[] Mon(int species, uint pid, int tid = 12345, int sid = 54321, int level = 50, int ability = 0, int nature = 3,
        int form = 0, string nickname = "", int[]? moves = null)
    {
        var plain = new byte[BoundlessBlack2Mon.StoredSize];
        BinaryPrimitives.WriteUInt32LittleEndian(plain, pid);
        BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(0x08), (ushort)species);
        BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(0x0C), (ushort)tid);
        BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(0x0E), (ushort)sid);
        BinaryPrimitives.WriteUInt32LittleEndian(plain.AsSpan(0x10), Experience.GetEXP((byte)level, (byte)Data.GrowthRate(species)));
        plain[0x14] = 70;
        var abilities = Data.Abilities(species, form);
        plain[0x15] = (byte)(ability != 0 ? ability : abilities[pid >> 16 & 1] is var inSlot and not 0 ? inSlot : abilities[0]);
        plain[0x17] = (byte)LanguageID.English;
        moves ??= [33, 0, 0, 0];
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(0x28 + 2 * i), (ushort)moves[i]);
            plain[0x30 + i] = (byte)Data.MoveBasePp(moves[i]);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(plain.AsSpan(0x38), 0x3FFF_FFFF);
        var gender = BoundlessBlack2EngineSession.GenderFromPid(pid, Data.GenderRatio(species));
        plain[0x40] = (byte)(form << 3 | (gender == 2 ? 4 : gender == 1 ? 2 : 0));
        plain[0x41] = (byte)nature;
        Name(plain.AsSpan(0x48, 22), nickname.Length > 0 ? nickname : Data.GameName(species));
        plain[0x5F] = (byte)GameVersion.B2;
        Name(plain.AsSpan(0x68, 16), "Ash");
        plain[0x83] = 4;
        plain[0x84] = 5;
        BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(6), Checksums.Add16(plain.AsSpan(8)));
        return plain;

        static void Name(Span<byte> field, string text)
        {
            field.Clear();
            Encoding.Unicode.GetBytes(text).CopyTo(field);
            BinaryPrimitives.WriteUInt16LittleEndian(field[(text.Length * 2)..], 0xFFFF);
        }
    }

    private static BoundlessBlack2EngineSession WithMon(byte[] mon, int box = 0, int slot = 0)
    {
        var session = Open(BlankImage());
        Assert.True(session.ImportSlot(box, slot, mon, BoundlessBlack2Entity.Format));
        return session;
    }

    /// <summary>Everything the game checks of a save PKForge writes: it opens writable.</summary>
    private static void AssertSealed(ReadOnlySpan<byte> bytes)
    {
        var layout = Read(Image(bytes));
        Assert.NotNull(layout);
        Assert.Null(layout!.ReadOnly);
        Assert.True(Image(bytes)[..CopyEnd].SequenceEqual(Image(bytes).Slice(MirrorOffset, CopyEnd)));
    }

    // ── Without a file ──

    [Fact]
    public void ABlankSaveIsSealedAndOpensWritable()
    {
        var blank = BlankImage();
        Assert.Equal(SaveFormat.BoundlessBlack2, SaveParser.HackRoute(blank));
        AssertSealed(blank);
        using var session = Open(blank);
        Assert.Null(session.ReadOnlyReason);
        Assert.Equal(40 * 30 + 6, session.Snapshot.Slots.Count);
        Assert.All(session.Snapshot.Slots, slot => Assert.Null(slot.Species));
        Assert.Equal("PKForge", session.GetTrainer().Name);
        Assert.Equal("Box 40", session.GetBoxName(39));
        Assert.Equal(new DexProgress(0, 0, 1025), session.GetDexProgress());
        Assert.Equal(blank, session.Serialize().ToArray()); // nothing changed, nothing written
    }

    [Fact]
    public void NoOtherSaveIsTakenForIt()
    {
        var black2 = BlankSaveFile.Get(GameVersion.B2, "PKForge", LanguageID.English).Write().ToArray();
        Assert.Null(SaveParser.HackRoute(black2));
        var doubled = new byte[FileSize];
        black2.CopyTo(doubled, 0);
        Assert.Null(SaveParser.HackRoute(doubled));
        Assert.Null(SaveParser.HackRoute(new byte[FileSize]));
        Assert.False(CarriesTable(doubled));
    }

    [Fact]
    public void ADamagedSaveIsNamedButNotOpened()
    {
        var damaged = BlankImage();
        damaged[Blocks[MiscBlock].Offset] ^= 1;
        damaged[MirrorOffset + Blocks[MiscBlock].Offset] ^= 1;
        Assert.Null(SaveParser.HackRoute(damaged));
        Assert.Equal("Boundless Black 2", RecognizedHacks.Identify(damaged)?.Name);
        Assert.Equal("This Pokémon Boundless Black 2 save looks damaged, so PKForge can't open it.", SaveParser.NotReadable(damaged).Message);
    }

    [Fact]
    public void AWriteChangesBothCopiesAndSealsTheLiveSlot()
    {
        var blank = BlankImage();
        using var session = Open(blank);
        session.SetTrainer(session.GetTrainer() with { Money = 123456, Name = "Hilda" });
        var written = session.Serialize().ToArray();
        AssertSealed(written);
        Assert.Equal(Counter(blank, 0), Counter(written, 0)); // the game's counters stay as they were
        using var reopened = Open(written);
        Assert.Equal(123456u, reopened.GetTrainer().Money);
        Assert.Equal("Hilda", reopened.GetTrainer().Name);
        // Only the trainer's two blocks, their table entries and the live slot's seal changed.
        var changed = Enumerable.Range(0, FileSize).Where(i => blank[i] != written[i]).ToList();
        Assert.All(changed, i => Assert.True(
            BlockAt(i % MirrorOffset) is TrainerBlock or MiscBlock || i % MirrorOffset is >= TableOffset and < CopyEnd
            || i is >= LiveSlot + 0x34 and < LiveSlot + 0x74 || BlockAt(i % MirrorOffset - 4) is TrainerBlock or MiscBlock,
            $"0x{i:X} changed"));
    }

    [Fact]
    public void ASaveWhoseSealDoesNotMatchIsReadOnly()
    {
        var blank = BlankImage();
        using var session = Open(blank);
        session.SetTrainer(session.GetTrainer() with { Money = 5 });
        var unsealed = session.Serialize().ToArray();
        // The blocks changed but the live slot is the old one: what another tool would leave.
        blank.AsSpan(LiveSlot, 0x80).CopyTo(unsealed.AsSpan(LiveSlot));
        Assert.Equal(SaveFormat.BoundlessBlack2, SaveParser.HackRoute(unsealed));
        using var readOnly = Open(unsealed);
        Assert.NotNull(readOnly.ReadOnlyReason);
        Assert.Equal(5u, readOnly.GetTrainer().Money);
        Assert.Throws<NotSupportedException>(() => readOnly.SetTrainer(readOnly.GetTrainer() with { Money = 6 }));
        Assert.Equal(LayoutRiskKind.CorruptingLayout, new SaveEngine().AssessLayoutRisk(unsealed)?.Kind);
    }

    /// <summary>The bytes between the blocks, in one copy: nothing the game writes.</summary>
    private static List<int> Gaps()
    {
        var unused = Enumerable.Repeat(true, CopyEnd).ToArray();
        foreach (var (offset, length) in Blocks) unused.AsSpan(offset, length + 4).Clear();
        unused.AsSpan(TableOffset, CopyEnd - TableOffset).Clear();
        return Enumerable.Range(0, CopyEnd).Where(i => unused[i]).ToList();
    }

    /// <summary>An emulator that made the file 0xFF in its first half and 0 in the second leaves the unused
    /// bytes of the two copies different for good: the game loads such a save and saves over it (checked in
    /// v1.0.9), so it is as writable as any other.</summary>
    [Fact]
    public void UnusedBytesThatDifferDoNotCloseASave()
    {
        var file = BlankImage();
        var gaps = Gaps();
        Assert.Equal(5248, gaps.Count);
        foreach (var i in gaps) (file[i], file[MirrorOffset + i]) = (0xFF, 0);
        Assert.Null(new SaveEngine().AssessLayoutRisk(file));
        using var session = Open(file);
        Assert.Null(session.ReadOnlyReason);
        session.SetTrainer(session.GetTrainer() with { Money = 4321 });
        var written = session.Serialize().ToArray();
        Assert.All(gaps, i => Assert.Equal((0xFF, 0), (written[i], written[MirrorOffset + i])));
        using var reopened = Open(written);
        Assert.Null(reopened.ReadOnlyReason);
        Assert.Equal(4321u, reopened.GetTrainer().Money);
    }

    /// <summary>A save cut off between its copies: the game repairs it at its next save, so PKForge waits.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(MirrorOffset)]
    public void ACopyThatFellBehindClosesTheSave(int behind)
    {
        var before = BlankImage();
        using var session = Open(before);
        session.SetTrainer(session.GetTrainer() with { Money = 99 });
        var file = session.Serialize().ToArray();
        before.AsSpan(behind, CopyEnd).CopyTo(file.AsSpan(behind));
        using var cut = Open(file);
        Assert.NotNull(cut.ReadOnlyReason);
    }

    [Fact]
    public void ADeSmuMEFooterIsKept()
    {
        var footer = new byte[0x7A];
        "|-DESMUME SAVE-|"u8.CopyTo(footer.AsSpan(0x7A - 16));
        var file = BlankImage().Concat(footer).ToArray();
        Assert.Equal(SaveFormat.BoundlessBlack2, SaveParser.HackRoute(file));
        using var session = Open(file);
        session.SetTrainer(session.GetTrainer() with { Money = 777 });
        var written = session.Serialize().ToArray();
        Assert.Equal(file.Length, written.Length);
        Assert.Equal(footer, written[FileSize..]);
        AssertSealed(written);
    }

    [Fact]
    public void APokemonReadsInTheHacksIds()
    {
        // Froakie is the hack's species 710, national 656.
        using var session = WithMon(Mon(710, 0x1234_5678, level: 30, nickname: "Froggy"));
        var froakie = session.ReadEntity(0, 0);
        Assert.Equal(656, froakie.Species);
        Assert.Equal("Froakie", froakie.SpeciesName);
        Assert.Equal("Froggy", froakie.Nickname);
        Assert.Equal(30, froakie.Level);
        Assert.Equal([10], froakie.Types); // Water
        Assert.Equal(5, froakie.StatusFormat);
        Assert.Equal(656, session.Snapshot.Slots.Single(s => s.Box == 0 && s.Slot == 0).Species);
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void AnAbilityPast255IsStoredTheHacksWay()
    {
        using var session = WithMon(Mon(448, 0x0101_0101));
        session.ApplyEdit(0, 0, new EntityEdit(Ability: (int)Ability.NeutralizingGas));
        Assert.Equal((int)Ability.NeutralizingGas, session.ReadEntity(0, 0).Ability);
        var plain = session.ExportSlot(0, 0).Data;
        Assert.Equal(0x00, plain[0x15]);
        Assert.Equal(0x01, plain[0x43]);
        Assert.Equal("B2A\u0001"u8.ToArray(), plain[0x44..0x48]);
        // Back to one of Black 2's: the mark goes.
        session.ApplyEdit(0, 0, new EntityEdit(Ability: (int)Ability.Justified));
        plain = session.ExportSlot(0, 0).Data;
        Assert.Equal((int)Ability.Justified, plain[0x15]);
        Assert.All(plain[0x43..0x48], b => Assert.Equal(0, b));
    }

    [Fact]
    public void GenderAndShininessMoveThePidWithoutTouchingTheRest()
    {
        // Lucario: 1 in 8 female. Low byte 0xC0 is male.
        using var session = WithMon(Mon(448, 0x0001_00C0, tid: 100, sid: 200));
        var before = session.ExportSlot(0, 0).Data;
        var slotBit = BinaryPrimitives.ReadUInt32LittleEndian(before) >> 16 & 1;
        session.ApplyEdit(0, 0, new EntityEdit(Gender: 1));
        var female = BoundlessBlack2Mon.FromPlain(session.ExportSlot(0, 0).Data);
        Assert.Equal(1, female.Gender);
        Assert.Equal(1, BoundlessBlack2EngineSession.GenderFromPid(female.Pid, Data.GenderRatio(448)));
        Assert.Equal(slotBit, female.Pid >> 16 & 1);
        Assert.False(female.IsShiny);

        session.ApplyEdit(0, 0, new EntityEdit(IsShiny: true));
        var shiny = BoundlessBlack2Mon.FromPlain(session.ExportSlot(0, 0).Data);
        Assert.True(shiny.IsShiny);
        Assert.Equal(1, shiny.Gender);
        Assert.Equal(female.Pid & 0xFFFF, shiny.Pid & 0xFFFF);
        Assert.Equal(slotBit, shiny.Pid >> 16 & 1);
        Assert.Equal(3, shiny.Nature);
        Assert.Throws<NotSupportedException>(() => session.ApplyEdit(0, 0, new EntityEdit(Species: 132, Gender: 0))); // Ditto has none
    }

    [Fact]
    public void WhatTheHackLacksIsRefusedAndNothingChanges()
    {
        using var session = WithMon(Mon(448, 0x0101_0101));
        var missingMove = Enumerable.Range(1, 919).First(move => !Data.IsKnownMove(move));
        var before = session.ExportSlot(0, 0).Data;
        Assert.Throws<NotSupportedException>(() => session.ApplyEdit(0, 0, new EntityEdit(Level: 80, Move2: missingMove)));
        Assert.Throws<NotSupportedException>(() => session.ApplyEdit(0, 0, new EntityEdit(Ball: 26)));
        Assert.Equal(before, session.ExportSlot(0, 0).Data);
        Assert.False(session.StoresMove(missingMove));
        Assert.True(session.StoresMove((int)Move.Moonblast));
    }

    [Fact]
    public void ThePartyGetsStatsTheGameWouldCompute()
    {
        using var session = WithMon(Mon(448, 0x0101_0101, level: 50, nature: 13));
        session.MoveSlot(0, 0, -1, 0);
        var lucario = session.ReadEntity(-1, 0);
        Assert.Equal(-1, lucario.Box);
        // Lucario 70/110/70/115/70/90, IVs 31, no EVs, Jolly (+Spe -SpA), level 50.
        Assert.Equal([145, 130, 90, 121, 90, 121], lucario.Stats);
        Assert.Equal(145, lucario.CurrentHp);
        session.ApplyEdit(-1, 0, new EntityEdit(Level: 100));
        Assert.Equal(100, session.ReadEntity(-1, 0).Level);
        Assert.Equal(281, session.ReadEntity(-1, 0).Stats![0]);
        Assert.Equal(281, session.ReadEntity(-1, 0).CurrentHp); // a full Pokémon stays full
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void APokemonPutPastTheUnlockedBoxesUnlocksThem()
    {
        using var session = Open(BlankImage());
        Assert.True(session.ImportSlot(29, 0, Mon(25, 0x0101_0101), BoundlessBlack2Entity.Format));
        var written = session.Serialize().ToArray();
        Assert.Equal(32, written[Blocks[BoxNamesBlock].Offset + 0x3DD]);
        AssertSealed(written);
        using var reopened = Open(written);
        Assert.Equal(25, reopened.ReadEntity(29, 0).Species);
    }

    [Fact]
    public void BoxesMoveWithTheirNamesAndWallpapers()
    {
        using var session = WithMon(Mon(448, 0x0101_0101), box: 1);
        Assert.True(session.CanArrangeBoxes);
        session.SwapBoxes(1, 29); // box 2 (City) with box 30, one of the hack's (Machine)
        Assert.Equal(448, session.ReadEntity(29, 0).Species);
        Assert.Null(session.Snapshot.Slots.Single(s => s.Box == 1 && s.Slot == 0).Species);
        var written = session.Serialize().ToArray();
        AssertSealed(written);
        var names = written.AsSpan(Blocks[BoxNamesBlock].Offset);
        var newNames = written.AsSpan(Blocks[NewBoxNamesBlock].Offset);
        Assert.Equal((13, 1), (names[0x3C4 + 1], newNames[0x280 + 5])); // the wallpapers swapped
        Assert.Equal(32, names[0x3DD]); // box 30 now holds a Pokémon: unlocked with its eight

        session.DeleteBox(0); // box 1 goes last, the rest move up
        Assert.Equal(448, session.ReadEntity(28, 0).Species);
        written = session.Serialize().ToArray();
        AssertSealed(written);
        names = written.AsSpan(Blocks[BoxNamesBlock].Offset);
        newNames = written.AsSpan(Blocks[NewBoxNamesBlock].Offset);
        Assert.Equal(13, names[0x3C4]); // box 1 is the old box 2, Machine since the swap
        Assert.Equal(1, newNames[0x280 + 4]); // box 29 is the old box 30, City
        Assert.Equal(0, newNames[0x280 + 15]); // box 40 is the old box 1, Forest

        // A full storage: what has no room left is released.
        using var full = WithMon(Mon(448, 0x0101_0101));
        var record = full.ExportSlot(0, 0).Data;
        for (var box = 0; box < 40; box++)
        for (var slot = 0; slot < 30; slot++)
            if (box + slot > 0) Assert.True(full.ImportSlot(box, slot, record, BoundlessBlack2Entity.Format));
        full.DeleteBox(3);
        Assert.Equal(39 * 30, full.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is not null));
        AssertSealed(full.Serialize().Span);
    }

    [Fact]
    public void SortingMovesTheRecordsAsStoredAndThePreviewIsWhatLands()
    {
        using var session = Open(BlankImage());
        (int Species, int Box, int Slot, int Level)[] placed = [(448, 0, 5, 30), (25, 1, 3, 80), (1, 0, 9, 5), (150, 2, 0, 70)];
        foreach (var (species, box, slot, level) in placed)
            Assert.True(session.ImportSlot(box, slot, Mon(species, 0x0101_0101, level: level), BoundlessBlack2Entity.Format));
        Assert.True(session.SupportsBoxTools);

        var preview = session.PreviewSortOrder(SortCriteria.DexNumber, [0, 1]);
        Assert.Equal([(0, 9), (1, 3), (0, 5)], preview);
        Assert.Equal(3, session.SortBoxes(SortCriteria.DexNumber, [0, 1]));
        Assert.Equal([1, 25, 448], Enumerable.Range(0, 3).Select(slot => session.ReadEntity(0, slot).Species));
        Assert.True(Enumerable.Range(3, 27).All(slot => session.ReadEntity(0, slot).IsEmpty));
        Assert.True(Enumerable.Range(0, 30).All(slot => session.ReadEntity(1, slot).IsEmpty));
        Assert.Equal(150, session.ReadEntity(2, 0).Species); // not a target: it stays

        session.SortBoxes(SortCriteria.LevelDesc, null);
        Assert.Equal([25, 150, 448, 1], Enumerable.Range(0, 4).Select(slot => session.ReadEntity(0, slot).Species));
        session.SortBoxes(SortCriteria.LevelDesc, null, reverse: true);
        Assert.Equal([5, 30, 70, 80], Enumerable.Range(0, 4).Select(slot => session.ReadEntity(0, slot).Level));

        var written = session.Serialize().ToArray();
        AssertSealed(written);
        using var reopened = Open(written);
        Assert.Equal([1, 448, 150, 25], Enumerable.Range(0, 4).Select(slot => reopened.ReadEntity(0, slot).Species));
        Assert.Equal(4, reopened.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is not null));
    }

    [Fact]
    public void TheBatchEditorWritesBlack2sFieldsAndTheParty()
    {
        using var session = WithMon(Mon(448, 0x0101_0101, level: 50, nickname: "Rex"));
        Assert.True(session.ImportSlot(0, 1, Mon(25, 0x0202_0202, level: 10), BoundlessBlack2Entity.Format));
        session.MoveSlot(0, 1, -1, 0);

        string[] plan = ["Level=100", "IV_ATK=0", "EV_SPE=252", "Nature=10", "Friendship=255", "Shiny=Yes", "IsNicknamed=false",
            "Move1_PPUps=3", "Heal"];
        Assert.Equal(new BatchDryRun(2, 2, 0, 0), session.RehearseBatch(plan, [-1, 0]));
        Assert.Equal(2, session.BatchApply(plan, [-1, 0]));
        foreach (var (box, slot) in new[] { (0, 0), (-1, 0) })
        {
            var mon = session.ReadEntity(box, slot);
            Assert.Equal(100, mon.Level);
            Assert.Equal(0, mon.IVs[1]);
            Assert.Equal(252, mon.EVs[5]);
            Assert.Equal(10, mon.Nature);
            Assert.Equal(255, mon.Friendship);
            Assert.True(mon.IsShiny);
            Assert.Equal(Data.GameName(mon.Species), mon.Nickname);
            var move = session.GetMoveDetails(box, slot).Moves[0];
            Assert.Equal((3, Data.MoveBasePp(33) * 8 / 5), (move.PPUps, move.PP));
        }
        var party = session.ReadEntity(-1, 0);
        Assert.Equal(party.Stats![0], party.CurrentHp); // the party member's stats follow its new level, and it is healed
        Assert.True(party.Stats[0] > 100);

        // Applied twice, nothing is new: nothing is counted.
        Assert.Equal(0, session.BatchApply(plan, [-1, 0]));
        Assert.Equal(new BatchDryRun(2, 0, 0, 0), session.RehearseBatch(plan, [-1, 0]));
        AssertSealed(session.Serialize().Span);
    }

    /// <summary>The marked Pokémon's "Make shiny", "Remove shiny" and "Heal selection" run through the
    /// game's batch reader: no legality to keep, so none is skipped.</summary>
    [Fact]
    public void TheMarkedPokemonCanBeMadeShinyAndHealed()
    {
        using var session = WithMon(Mon(448, 0x0101_0101, level: 50));
        Assert.True(session.ImportSlot(0, 1, Mon(25, 0x0202_0202, level: 10), BoundlessBlack2Entity.Format));
        Assert.True(BulkBoxActions.OwnBatch(session));

        Assert.Equal(2, BulkBoxActions.SetShiny(session, [(0, 0), (0, 1)], true).Changed);
        Assert.True(session.ReadEntity(0, 0).IsShiny && session.ReadEntity(0, 1).IsShiny);
        Assert.Equal(1, BulkBoxActions.SetShiny(session, [(0, 1)], false).Changed);
        Assert.False(session.ReadEntity(0, 1).IsShiny);
        Assert.Equal(0, BulkBoxActions.Heal(session, [(0, 0)]).Changed); // full PP already
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void ABatchWithWhatTheHackLacksChangesNothing()
    {
        using var session = WithMon(Mon(448, 0x0101_0101, level: 50));
        var before = session.Serialize().ToArray();
        Assert.Throws<NotSupportedException>(() => session.BatchApply(["Level=100", "HeldItem=9999"]));
        Assert.Throws<NotSupportedException>(() => session.BatchApply(["Level=100", "Ball=26"]));
        Assert.Throws<NotSupportedException>(() => session.BatchApplySlots([(0, 0)], ["Level=100", "Move2=900"]));
        // A line the game can't take (Hyper Training) or this reader doesn't know is named, not skipped.
        var refused = Assert.Throws<NotSupportedException>(() => session.RehearseBatch(["Level=100", "HyperTrain", "Ability=65"]));
        Assert.Contains("HyperTrain, Ability", refused.Message);
        Assert.Throws<NotSupportedException>(() => session.BatchApply(["Level=100", "HyperTrain"]));
        Assert.Equal(50, session.ReadEntity(0, 0).Level);
        Assert.Equal(before, session.Serialize().ToArray());
    }

    [Fact]
    public void AnEggKeepsItsHatchCounterLevelAndName()
    {
        var egg = Mon(448, 0x0101_0101, level: 1);
        BinaryPrimitives.WriteUInt32LittleEndian(egg.AsSpan(0x38), 0x7FFF_FFFF); // the egg flag, IVs 31
        egg[0x14] = 20; // steps left, in cycles
        BinaryPrimitives.WriteUInt16LittleEndian(egg.AsSpan(6), Checksums.Add16(egg.AsSpan(8)));
        using var session = WithMon(egg);
        Assert.Equal(1, session.BatchApply(["Level=100", "Friendship=255", "IsNicknamed=false", "HeldItem=1", "IV_SPE=0"]));
        var read = session.ReadEntity(0, 0);
        Assert.Equal((1, 0, 0), (read.Level, read.HeldItem, read.IVs[5]));
        Assert.Equal(20, read.Friendship);
    }

    // ── Evolving, by the hack's own table ──

    /// <summary>The record with a held item, a friendship and the nickname flag, checksum set again.</summary>
    private static byte[] With(byte[] mon, int item = 0, int friendship = 70, bool nicknamed = false)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(mon.AsSpan(0x0A), (ushort)item);
        mon[0x14] = (byte)friendship;
        if (nicknamed) mon[0x3B] |= 0x80;
        BinaryPrimitives.WriteUInt16LittleEndian(mon.AsSpan(6), Checksums.Add16(mon.AsSpan(8)));
        return mon;
    }

    private static EvolutionOption Way(EvolutionPlan plan, int species) => plan.Options.Single(option => option.Species == species);

    [Fact]
    public void ATradeEvolvesAndAnEverstoneIsTakenOffWhenAsked()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(With(Mon(64, 0x0101_0101, level: 30, nickname: "Spoon"), nicknamed: true));
        var trade = Way(evolution.Plan(session, 0, 0, hax: false), 65);
        Assert.True(trade.Available && trade.IsTrade);
        var outcome = evolution.Evolve(session, 0, 0, new EvolutionRequest(trade.Id));
        Assert.Equal("Spoon evolved into Alakazam! It is still called Spoon.", outcome.Message);
        var alakazam = session.ReadEntity(0, 0);
        Assert.Equal((65, "Spoon"), (alakazam.Species, alakazam.Nickname));
        Assert.Equal(new DexEntryState(true, true), session.GetDexEntry(65));

        using var held = WithMon(With(Mon(64, 0x0101_0101, level: 30), item: 229)); // Everstone
        var blocked = Way(evolution.Plan(held, 0, 0, hax: false), 65);
        Assert.False(blocked.Available);
        Assert.Equal("Takes off its Everstone", blocked.MeetCondition);
        Assert.False(evolution.Evolve(held, 0, 0, new EvolutionRequest(blocked.Id)).Success);
        Assert.True(evolution.Evolve(held, 0, 0, new EvolutionRequest(blocked.Id, MeetCondition: true)).Success);
        // The Everstone is only off for the trade.
        Assert.Equal((65, 229, Data.GameName(65)), (held.ReadEntity(0, 0).Species, held.ReadEntity(0, 0).HeldItem, held.ReadEntity(0, 0).Nickname));
        AssertSealed(held.Serialize().Span);
    }

    [Fact]
    public void TheItemATradeNeedsIsGivenAndUsedUp()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(95, 0x0101_0101, level: 30));
        var steelix = Way(evolution.Plan(session, 0, 0, hax: false), 208);
        Assert.Equal("Trade holding Metal Coat", steelix.Requirement);
        Assert.Equal("Gives it Metal Coat to hold", steelix.MeetCondition);
        var outcome = evolution.Evolve(session, 0, 0, new EvolutionRequest(steelix.Id, MeetCondition: true));
        Assert.Equal("Onix evolved into Steelix! Metal Coat was used up.", outcome.Message);
        Assert.Equal((208, 0), (session.ReadEntity(0, 0).Species, session.ReadEntity(0, 0).HeldItem));
    }

    [Fact]
    public void AnEvolutionKeepsWhatPKForgeTaughtAndWhatItWasHolding()
    {
        var evolution = new EvolutionService();
        using var onix = WithMon(With(Mon(95, 0x0101_0101, level: 30), item: 234)); // Leftovers
        var steelix = Way(evolution.Plan(onix, 0, 0, hax: false), 208);
        Assert.Equal(("Gives it Metal Coat to hold instead of Leftovers", "Leftovers"), (steelix.MeetCondition, steelix.ItemBack));
        Assert.True(evolution.Evolve(onix, 0, 0, new EvolutionRequest(steelix.Id, MeetCondition: true)).Success);
        Assert.Equal((208, 234), (onix.ReadEntity(0, 0).Species, onix.ReadEntity(0, 0).HeldItem));

        // Piloswine is taught Ancient Power (246) in its last place; the move it learns can't take it.
        int[] own = [33, 45, 316, 246];
        var level = Data.LevelUpMoves(473, 0).First(learned => learned.Level > 20 && !own.Contains(learned.Move)).Level;
        using var piloswine = WithMon(Mon(221, 0x0101_0101, level: level, moves: [33, 45, 316, 0]));
        var mamoswine = Way(evolution.Plan(piloswine, 0, 0, hax: false), 473);
        Assert.Equal(own, mamoswine.MovesThen.Select(move => move.Fact.Id));
        Assert.Equal([false, false, false, true], mamoswine.MovesThen.Select(move => move.JustTaught));
        var offer = mamoswine.Moves[0];
        var outcome = evolution.Evolve(piloswine, 0, 0, new EvolutionRequest(mamoswine.Id, [new EvolutionMoveChoice(offer.Move, 3)], MeetCondition: true));
        Assert.Contains($"There was no room for {offer.Name} beside", outcome.Message);
        var kept = piloswine.ReadEntity(0, 0);
        Assert.Equal(own, new[] { kept.Move1, kept.Move2, kept.Move3, kept.Move4 });
        // Nothing left the bag, so nothing is said to be used up.
        using var pikachu = WithMon(Mon(25, 0x0101_0101, level: 20));
        var raichu = Assert.Single(evolution.Plan(pikachu, 0, 0, hax: true).Options);
        Assert.Equal("Pikachu evolved into Raichu!", evolution.Evolve(pikachu, 0, 0, new EvolutionRequest(raichu.Id, Hax: true)).Message);
    }

    [Fact]
    public void FriendshipIsRaisedAndWhatPKForgeCannotSeeNeedsHax()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(133, 0x0101_0101, level: 20));
        var plan = evolution.Plan(session, 0, 0, hax: false);
        var espeon = Way(plan, 196);
        Assert.Equal("Level up with high friendship by day", espeon.Requirement);
        Assert.Equal("Friendship is 70; it needs 160+ and a level up.", espeon.BlockedReason);
        Assert.Equal("Raises friendship to 160", espeon.MeetCondition);
        // Sylveon: friendship and a Fairy move, the hack's own way.
        var sylveon = Way(plan, 700);
        Assert.False(sylveon.Available);
        Assert.Null(sylveon.MeetCondition);
        Assert.Equal("PKForge can't confirm this condition. Evolve it in-game, or turn on HaX mode.", sylveon.BlockedReason);
        Assert.True(Way(evolution.Plan(session, 0, 0, hax: true), 700).Available);

        Assert.True(evolution.Evolve(session, 0, 0, new EvolutionRequest(espeon.Id, MeetCondition: true)).Success);
        var evolved = session.ReadEntity(0, 0);
        Assert.Equal((196, 160), (evolved.Species, evolved.Friendship));
    }

    [Fact]
    public void RockruffBecomesTheLycanrocOfTheTimeItEvolvesAt()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(723, 0x0101_0101, level: 25)); // Rockruff, the hack's id
        var plan = evolution.Plan(session, 0, 0, hax: false);
        Assert.Equal(744, plan.Species);
        Assert.Equal(["Level 25 by day", "Level 25 at night"], plan.Options.Select(option => option.Requirement));
        Assert.Equal([0, 1], plan.Options.Select(option => option.Form));
        Assert.All(plan.Options, option => Assert.False(option.Available));
        var night = evolution.Plan(session, 0, 0, hax: true).Options[1];
        Assert.True(evolution.Evolve(session, 0, 0, new EvolutionRequest(night.Id, Hax: true)).Success);
        Assert.Equal((745, 1), (session.ReadEntity(0, 0).Species, session.ReadEntity(0, 0).Form));

        // Own Tempo Rockruff has a record of its own: Dusk Lycanroc at dusk.
        using var ownTempo = WithMon(Mon(723, 0x0101_0101, level: 25, form: 1));
        var dusk = evolution.Plan(ownTempo, 0, 0, hax: true).Options[0];
        Assert.Equal("Level 25 at dusk", dusk.Requirement);
        Assert.True(evolution.Evolve(ownTempo, 0, 0, new EvolutionRequest(dusk.Id, Hax: true)).Success);
        Assert.Equal((745, 2), (ownTempo.ReadEntity(0, 0).Species, ownTempo.ReadEntity(0, 0).Form));
    }

    [Fact]
    public void ARegionalFormEvolvesIntoItsOwnForm()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(74, 0x0101_0101, level: 10, form: 1)); // Alolan Geodude
        var graveler = Assert.Single(evolution.Plan(session, 0, 0, hax: false).Options);
        Assert.Equal((75, 1, "Raises it to Lv. 25"), (graveler.Species, graveler.Form, graveler.MeetCondition));
        Assert.True(evolution.Evolve(session, 0, 0, new EvolutionRequest(graveler.Id, MeetCondition: true)).Success);
        var read = session.ReadEntity(0, 0);
        Assert.Equal((75, 1, 25), (read.Species, read.Form, read.Level));
        Assert.Equal(Data.Abilities(75, 1)[1], read.Ability); // PID bit 16 keeps the second slot
        var golem = Assert.Single(evolution.Plan(session, 0, 0, hax: false).Options);
        Assert.Equal((76, 1, true), (golem.Species, golem.Form, golem.Available));
    }

    [Fact]
    public void ALevelIsRaisedAndThePartyStatsFollow()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(4, 0x0101_0101, level: 10));
        session.MoveSlot(0, 0, -1, 0);
        var charmeleon = Assert.Single(evolution.Plan(session, -1, 0, hax: false).Options);
        Assert.Equal("It needs to reach level 16.", charmeleon.BlockedReason);
        Assert.Equal("Raises it to Lv. 16", charmeleon.MeetCondition);
        Assert.True(evolution.Evolve(session, -1, 0, new EvolutionRequest(charmeleon.Id, MeetCondition: true)).Success);
        var read = session.ReadEntity(-1, 0);
        Assert.Equal((5, 16), (read.Species, read.Level));
        Assert.Equal(charmeleon.StatsAfter.ToArray(), read.Stats!.ToArray());
        Assert.Equal(read.Stats![0], read.CurrentHp); // a full Pokémon stays full
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void AnEvolutionTeachesTheHacksEvolutionMoveWhenAsked()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(2, 0x0101_0101, level: 31, moves: [33, 45, 0, 0])); // Ivysaur: Tackle, Growl
        var venusaur = Assert.Single(evolution.Plan(session, 0, 0, hax: false).Options);
        var petalBlizzard = Assert.Single(venusaur.Moves, offer => offer.EvolutionMove);
        Assert.Equal((572, "Petal Blizzard"), (petalBlizzard.Move, petalBlizzard.Name));
        Assert.True(evolution.Evolve(session, 0, 0, new EvolutionRequest(venusaur.Id, MeetCondition: true, LearnIntoFreeSlots: true)).Success);
        var free = session.ReadEntity(0, 0);
        // Petal Dance too: Venusaur learns it at level 32, the level it evolves at.
        Assert.Contains(venusaur.Moves, offer => offer is { Move: 80, EvolutionMove: false });
        Assert.Equal([33, 45, 572, 80], new[] { free.Move1, free.Move2, free.Move3, free.Move4 });

        using var chosen = WithMon(Mon(2, 0x0101_0101, level: 31, moves: [33, 45, 0, 0]));
        Assert.True(evolution.Evolve(chosen, 0, 0, new EvolutionRequest(venusaur.Id, [new EvolutionMoveChoice(572, 0)], MeetCondition: true)).Success);
        var replaced = chosen.ReadEntity(0, 0);
        Assert.Equal([572, 45, 0, 0], new[] { replaced.Move1, replaced.Move2, replaced.Move3, replaced.Move4 });

        using var none = WithMon(Mon(2, 0x0101_0101, level: 31, moves: [33, 45, 0, 0]));
        Assert.True(evolution.Evolve(none, 0, 0, new EvolutionRequest(venusaur.Id, MeetCondition: true)).Success);
        Assert.Equal(0, none.ReadEntity(0, 0).Move3);
    }

    [Fact]
    public void AStoneIsTakenFromTheBagOrUsedWithoutOne()
    {
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(25, 0x0101_0101, level: 20));
        Assert.Equal(2, session.SetItemCount("Items", 83, 2));
        var raichu = Assert.Single(evolution.Plan(session, 0, 0, hax: false).Options);
        Assert.True(raichu.Available);
        Assert.Equal("Thunderstone", raichu.ConsumedItem);
        Assert.Equal("Pikachu evolved into Raichu! Thunderstone was used up.", evolution.Evolve(session, 0, 0, new EvolutionRequest(raichu.Id)).Message);
        Assert.Contains(new BagItem(83, 1), session.GetBag().Single(pouch => pouch.Name == "Items").Items);

        using var without = WithMon(Mon(25, 0x0101_0101, level: 20));
        var free = Assert.Single(evolution.Plan(without, 0, 0, hax: false).Options);
        Assert.False(free.Available);
        Assert.Equal("Uses Thunderstone without taking one from your bag", free.MeetCondition);
        Assert.Equal("Pikachu evolved into Raichu!", evolution.Evolve(without, 0, 0, new EvolutionRequest(free.Id, MeetCondition: true)).Message);
        Assert.Equal((26, 0), (without.ReadEntity(0, 0).Species, without.ReadEntity(0, 0).Form));

        // A costume Pikachu has a record of its own, with no way to evolve.
        using var costume = WithMon(Mon(25, 0x0101_0101, level: 20, form: 1));
        Assert.Equal("Pikachu does not evolve in Boundless Black 2.", evolution.Plan(costume, 0, 0, hax: false).Unavailable);
    }

    [Fact]
    public void EeveeTakesAWaterStoneTheGameHandlesOutsideItsTable()
    {
        // Eevee's record holds seven ways; the eighth, Vaporeon, is the game's code (seen in the game).
        var evolution = new EvolutionService();
        using var session = WithMon(Mon(133, 0x0101_0101, level: 20));
        Assert.Equal(1, session.SetItemCount("Items", 84, 1));
        var plan = evolution.Plan(session, 0, 0, hax: false);
        Assert.Equal([134, 135, 136, 196, 197, 470, 471, 700], plan.Options.Select(option => option.Species).Order());
        var vaporeon = Way(plan, 134);
        Assert.True(vaporeon.Available);
        Assert.Equal("Water Stone", vaporeon.ConsumedItem);
        Assert.Equal("Eevee evolved into Vaporeon! Water Stone was used up.", evolution.Evolve(session, 0, 0, new EvolutionRequest(vaporeon.Id)).Message);
        Assert.Equal(134, session.ReadEntity(0, 0).Species);
        Assert.DoesNotContain(session.GetBag().Single(pouch => pouch.Name == "Items").Items, item => item.Id == 84);
    }

    // ── Form & shiny, Trainers ──

    [Fact]
    public void RotomChangesFormWithItsMoveAndBattleFormsAreSaid()
    {
        using var session = WithMon(Mon(479, 0x0101_0101, level: 30, moves: [84, 33, 0, 0])); // Thunder Shock, Tackle
        Assert.True(MonFieldService.IsSupported(session));
        var rotom = MonFieldService.GetForm(session, 0, 0)!;
        Assert.Equal(["Heat", "Wash", "Frost", "Fan", "Mow"], rotom.Choices.Skip(1).Select(choice => choice.Name));
        Assert.DoesNotContain(rotom.Choices, choice => choice.BattleOnly);
        Assert.Equal(["", "Heat", "Wash", "Frost", "Fan", "Mow"], session.GetFormChoices(479));

        Assert.Equal(["Learned Hydro Pump."], MonFieldService.SetForm(session, 0, 0, 2).Notes);
        Assert.Equal(["Hydro Pump became Overheat."], MonFieldService.SetForm(session, 0, 0, 1).Notes);
        var heat = session.ReadEntity(0, 0);
        Assert.Equal((1, 84, 33, 315), (heat.Form, heat.Move1, heat.Move2, heat.Move3));
        Assert.Equal((int)Ability.Levitate, heat.Ability); // PID bit 16 names a second slot no Rotom has: the first one
        Assert.Equal(["Forgot Overheat."], MonFieldService.SetForm(session, 0, 0, 0).Notes);
        Assert.Equal([84, 33, 0, 0], new[] { session.ReadEntity(0, 0).Move1, session.ReadEntity(0, 0).Move2, session.ReadEntity(0, 0).Move3, session.ReadEntity(0, 0).Move4 });

        // Venusaur's Mega and Gigantamax forms only come in battle: listed, unnamed for the generator, said when set.
        using var venusaur = WithMon(Mon(3, 0x0101_0101, level: 50));
        var forms = MonFieldService.GetForm(venusaur, 0, 0)!;
        Assert.Equal([false, true, true], forms.Choices.Select(choice => choice.BattleOnly));
        Assert.Equal(["", "", ""], venusaur.GetFormChoices(3));
        Assert.Equal("This form only exists during a battle.", MonFieldService.SetForm(venusaur, 0, 0, 2).Warning);
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void TheAbilitySlotsAreListedInSlotOrderAsOfficialSavesDo()
    {
        // Mewtwo has no second ability: its list still reads by slot, and slot 2 holds Pressure as the game reads it.
        using var session = WithMon(Mon(150, 0x0001_0101, level: 70));
        var potential = session.GetPotential(0, 0);
        Assert.Equal(["Slot 1 · Pressure", "Slot 2 · Pressure", "Hidden · Unnerve"], potential.AbilitySlots.Select(choice => choice.Name));
        Assert.Equal("Slot 2 · Pressure", potential.AbilitySlots[potential.AbilitySlot].Name);
        session.ApplyPotentialEdit(0, 0, new PotentialEdit(AbilitySlot: 2));
        Assert.Equal(((int)Ability.Unnerve, 2), (session.ReadEntity(0, 0).Ability, session.GetPotential(0, 0).AbilitySlot));
        session.ApplyPotentialEdit(0, 0, new PotentialEdit(AbilitySlot: 0));
        Assert.Equal(((int)Ability.Pressure, 0), (session.ReadEntity(0, 0).Ability, session.GetPotential(0, 0).AbilitySlot));

        // Rotom has no hidden ability: two slots.
        using var rotom = WithMon(Mon(479, 0x0101_0101));
        Assert.Equal(2, rotom.GetPotential(0, 0).AbilitySlots.Count);

        // The ability picker tags Unnerve hidden, not second.
        Assert.Equal([((int)Ability.Pressure, 0), ((int)Ability.Unnerve, 2)], session.GetAbilitySlots(150, 0));
        Assert.Equal(["1", "Hidden"], new MonInfoService().GetAbilityChoices(session, 150, 0).Select(choice => choice.Slot));
    }

    [Fact]
    public void ShinyPidAndTheOtsGenderAreBlack2sFields()
    {
        using var session = WithMon(Mon(448, 0x0101_0101, level: 50)); // Lucario: female, Inner Focus (PID bit 16)
        var before = session.ReadEntity(0, 0);
        var shiny = MonFieldService.GetShiny(session, 0, 0);
        Assert.Equal((false, false, true, (uint?)null), (shiny.IsShiny, shiny.SupportsKind, shiny.PidLinked, shiny.EncryptionConstant));
        Assert.True(MonFieldService.SetShinyKind(session, 0, 0, ShinyKind.Star));
        var star = session.ReadEntity(0, 0);
        Assert.Equal((true, before.Gender, before.Ability, before.Nature), (star.IsShiny, star.Gender, star.Ability, star.Nature));

        var pid = MonFieldService.SetPid(session, 0, 0, 0x0000_00FF);
        Assert.Equal(["No longer shiny.", "Gender now male.", "Ability now Steadfast."], pid.Changes);
        Assert.Equal((0, (int)Ability.Steadfast), (session.ReadEntity(0, 0).Gender, session.ReadEntity(0, 0).Ability));

        Assert.Null(MonFieldService.GetFormArgument(session, 0, 0));
        Assert.Null(MonFieldService.GetStatNature(session, 0, 0));
        Assert.Null(MonFieldService.GetMemory(session, 0, 0, handler: false));
        Assert.Null(MonFieldService.GetTechRecords(session, 0, 0));
        var trainers = MonFieldService.GetTrainers(session, 0, 0);
        Assert.Equal((0, false), (trainers.OtGender, trainers.HasHandler));
        MonFieldService.ApplyTrainerEdit(session, 0, 0, new TrainerFieldsEdit(OtGender: 1));
        Assert.Equal(1, MonFieldService.GetTrainers(session, 0, 0).OtGender);
        Assert.Throws<InvalidOperationException>(() => MonFieldService.ApplyTrainerEdit(session, 0, 0, new TrainerFieldsEdit(HandlerName: "Ash")));
        AssertSealed(session.Serialize().Span);
    }

    // ── Eggs, by the hack's learnsets, egg moves and egg cycles ──

    [Fact]
    public void APokemonBecomesAnEggOfItsLineWhichHatches()
    {
        using var session = WithMon(Mon(6, 0x0101_0101, level: 50, nature: 13, moves: [53, 0, 0, 0])); // Charizard, Jolly
        Assert.True(MonFieldService.SetShinyKind(session, 0, 0, ShinyKind.Star));
        Assert.True(EggService.IsSupported(session));
        var charizard = EggService.Get(session, 0, 0);
        Assert.Equal((false, false, null), (charizard.IsEgg, charizard.Judged, charizard.MakeEggRefusal));

        Assert.Equal("Charizard is now a Charmander egg, with its nature, IVs and shininess.", EggService.MakeEgg(session, 0, 0).Message);
        var egg = session.ReadEntity(0, 0);
        Assert.Equal((4, 1, 13, true, 0), (egg.Species, egg.Level, egg.Nature, egg.IsShiny, egg.HeldItem));
        Assert.Equal([10, 45, 0, 0], new[] { egg.Move1, egg.Move2, egg.Move3, egg.Move4 }); // Scratch, Growl: its level-1 moves
        Assert.True(session.Snapshot.Slots.Single(s => s.Box == 0 && s.Slot == 0).IsEgg);
        var met = session.GetMetInfo(0, 0);
        Assert.Equal((Locations.Daycare5, 0, (int)GameVersion.B2), (met.EggLocation, met.MetLocation, met.Version));
        var status = EggService.Get(session, 0, 0);
        Assert.Equal((true, 20, 20, 21 * 257), (status.IsEgg, status.HatchCounter, status.MaxHatchCounter, status.StepsLeft));

        // Its egg moves in the hack (Dragon Rush among them) and its level-1 moves; not what it never learns.
        var choices = EggService.GetEggMoveChoices(session, 0, 0);
        Assert.Contains(choices, choice => choice is { Move: 407, Source: "Egg move" });
        Assert.Contains(choices, choice => choice is { Move: 52, Source: "From both parents" }); // Ember, level 7
        Assert.Equal("The egg starts with Dragon Rush, Scratch.", EggService.SetEggMoves(session, 0, 0, [407, 10]).Message);
        Assert.False(EggService.SetEggMoves(session, 0, 0, [57]).Success); // Surf
        Assert.False(EggService.SetHatchCounter(session, 0, 0, 21).Success);
        Assert.True(EggService.SetHatchCounter(session, 0, 0, 1).Success);

        Assert.StartsWith("Charmander hatched", EggService.Hatch(session, 0, 0).Message);
        var charmander = session.ReadEntity(0, 0);
        Assert.Equal((4, 120, Data.GameName(4), true), (charmander.Species, charmander.Friendship, charmander.Nickname, charmander.IsShiny));
        Assert.Equal([407, 10, 0, 0], new[] { charmander.Move1, charmander.Move2, charmander.Move3, charmander.Move4 });
        Assert.Equal((Locations.HatchLocation5, 1), (session.GetMetInfo(0, 0).MetLocation, session.GetMetInfo(0, 0).MetLevel));
        Assert.Equal(new DexEntryState(true, true), session.GetDexEntry(4));
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void AnEggKeepsTheFormItsLineKeepsAndNotOneAnEvolutionChose()
    {
        Assert.Equal((74, 1), Data.BaseOf(76, 1)); // Alolan Golem: Alolan Geodude
        Assert.Equal((723, 0), Data.BaseOf(724, 1)); // Midnight Lycanroc: Rockruff
        Assert.Equal((723, 0), Data.BaseOf(724, 2)); // Dusk Lycanroc: Rockruff, not Own Tempo
        Assert.Equal((172, 0), Data.BaseOf(26, 1)); // Alolan Raichu: Pichu
        Assert.Equal((133, 0), Data.BaseOf(923, 0)); // Sylveon: Eevee

        using var golem = WithMon(Mon(76, 0x0101_0101, level: 50, form: 1));
        Assert.True(EggService.MakeEgg(golem, 0, 0).Success);
        Assert.Equal((74, 1), (golem.ReadEntity(0, 0).Species, golem.ReadEntity(0, 0).Form));

        using var mewtwo = WithMon(Mon(150, 0x0101_0101, level: 70));
        Assert.Equal("Mewtwo never comes from an egg.", EggService.Get(mewtwo, 0, 0).MakeEggRefusal);
        Assert.False(EggService.MakeEgg(mewtwo, 0, 0).Success);

        // The party keeps one Pokémon that is not an egg.
        using var party = WithMon(Mon(6, 0x0101_0101, level: 50));
        party.MoveSlot(0, 0, -1, 0);
        Assert.Equal("The party needs at least one Pokémon that is not an egg.", EggService.Get(party, -1, 0).MakeEggRefusal);
    }

    [Fact]
    public void BlackTwosMysteryGiftsComeInWithTheSavesTrainer()
    {
        const int PerBox = 30;
        using var session = Open(BlankImage());
        var events = new EventDatabaseService();
        Assert.Equal(5, events.GetSaveProfile(session)?.Generation);
        var gifts = events.GetGifts(session);
        Assert.All(gifts, gift => Assert.Equal(5, gift.Generation));

        // Every Pokémon card arrives, box after box, sealed the way the game checks.
        var cards = gifts.Where(g => g.Kind == EventGiftKind.Pokemon).ToList();
        Assert.True(cards.Count > 50);
        var refused = new List<string>();
        for (var i = 0; i < cards.Count; i++)
        {
            var outcome = events.Receive(session, cards[i].Id, i / PerBox, i % PerBox);
            if (!outcome.Success) refused.Add($"{cards[i].Title}: {outcome.Message}");
            else Assert.Equal(cards[i].Species, session.ReadEntity(i / PerBox, i % PerBox).Species);
        }
        Assert.Empty(refused);
        Assert.False(events.Receive(session, cards[0].Id, 0, 0).Success); // the slot is taken

        // An item card goes into the pocket the hack keeps it in.
        var itemCard = gifts.First(g => g.Kind == EventGiftKind.Item && g.Details?.Items is { Count: > 0 } items
            && items.All(item => Data.ItemFromNational(item.ItemId) != 0));
        var received = events.ReceiveItems(session, itemCard.Id);
        Assert.True(received.Success, received.Message);
        var bag = session.GetBag().SelectMany(pouch => pouch.Items).ToList();
        Assert.All(itemCard.Details!.Items, item => Assert.Contains(bag, have => have.Id == Data.ItemFromNational(item.ItemId)));

        var written = session.Serialize().ToArray();
        AssertSealed(written);
        using var reopened = Open(written);
        Assert.Equal(cards[^1].Species, reopened.ReadEntity((cards.Count - 1) / PerBox, (cards.Count - 1) % PerBox).Species);
    }

    [Fact]
    public void TheNuzlockeReportFollowsTheMetData()
    {
        using var session = WithMon(Mon(1, 0x0101_0101));
        session.ApplyEdit(0, 0, new EntityEdit(Nickname: "Bulby"));
        Assert.True(session.ImportSlot(0, 1, Mon(4, 0x0202_0202), BoundlessBlack2Entity.Format));
        Assert.True(session.ImportSlot(1, 0, Mon(7, 0x0303_0303), BoundlessBlack2Entity.Format));
        session.ApplyMetEdit(0, 0, new MetEdit(MetLocation: 8, MetDate: "2026-11-30"));
        session.ApplyMetEdit(0, 1, new MetEdit(MetLocation: 8, MetDate: "2026-11-29"));
        session.ApplyMetEdit(1, 0, new MetEdit(MetLocation: 10, MetDate: "2026-12-01"));

        var report = session.GetNuzlockeReport();
        Assert.Equal(3, report.Count);
        var first = report.Where(c => c.FirstCatch).ToList();
        Assert.Equal(2, first.Count);
        Assert.Equal((4, "Charmander", "2026-11-29"), (first[0].Species, first[0].Name, first[0].MetDate)); // caught first on that route
        Assert.Contains(report, c => c is { Species: 1, Name: "Bulby", FirstCatch: false });
        Assert.All(report, c => Assert.False(string.IsNullOrEmpty(c.Route) || c.Route.StartsWith('#')));
    }

    [Fact]
    public void BoxNamesAndWallpapersAreWrittenForAllFortyBoxes()
    {
        using var session = Open(BlankImage());
        Assert.True(BoxLayoutService.SupportsNames(session) && BoxLayoutService.SupportsWallpapers(session));
        Assert.Equal(24, BoxLayoutService.GetWallpapers(session).Count);
        Assert.Equal("Legends", BoxLayoutService.Rename(session, 3, "  Legends ").Name);
        Assert.Equal("Shinies!", BoxLayoutService.Rename(session, 30, "Shinies!!!").Name); // cut to 8
        Assert.Throws<ArgumentException>(() => BoxLayoutService.Rename(session, 30, "   "));
        Assert.Equal(5, BoxLayoutService.SetWallpaper(session, 30, 5).Wallpaper);
        Assert.Equal(23, BoxLayoutService.SetWallpaper(session, 2, 23).Wallpaper);
        Assert.Throws<ArgumentOutOfRangeException>(() => BoxLayoutService.SetWallpaper(session, 2, 24));

        var written = session.Serialize().ToArray();
        AssertSealed(written);
        using var reopened = Open(written);
        Assert.Equal(("Legends", "Shinies!"), (reopened.GetBoxName(3), reopened.GetBoxName(30)));
        Assert.Equal((5, 23), (BoxLayoutService.GetBox(reopened, 30).Wallpaper, BoxLayoutService.GetBox(reopened, 2).Wallpaper));
        Assert.Equal(session.GetBoxName(31), reopened.GetBoxName(31)); // its neighbours are untouched
    }

    [Fact]
    public void TheTrainerCardSetsUnovasBadges()
    {
        using var session = Open(BlankImage());
        Assert.True(TrainerCardService.IsSupported(session));
        var card = TrainerCardService.Get(session);
        Assert.True(card.SupportsBadges);
        Assert.Equal(8, card.Badges.Count);
        Assert.All(card.Badges, badge => Assert.False(badge.Obtained));

        var owned = new[] { true, true, false, false, false, false, false, true };
        Assert.Equal(owned, TrainerCardService.Apply(session, new TrainerCardEdit(Badges: owned)).Badges.Select(b => b.Obtained));
        var written = session.Serialize().ToArray();
        AssertSealed(written);
        using var reopened = Open(written);
        Assert.Equal(owned, TrainerCardService.Get(reopened).Badges.Select(b => b.Obtained));
        Assert.Equal(0b1000_0011, reopened.BadgeMask);
    }

    [Fact]
    public void TheDayCareIsReadAndAPokemonComesBackToTheBoxes()
    {
        var image = BlankImage();
        var daycare = Blocks[DaycareBlock].Offset;
        var party = new byte[BoundlessBlack2Mon.PartySize];
        Mon(710, 0x0101_0101, level: 30).CopyTo(party, 0); // a Froakie, left at level 30
        party[0x8C] = 30;
        PokeCrypto.Encrypt45(party);
        foreach (var copy in new[] { 0, MirrorOffset })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(copy + daycare + 0xE4), 1); // the second slot
            party.CopyTo(image, copy + daycare + 0xE4 + 4);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(copy + daycare + 0xE4 + 4 + 220), 1234);
            image[copy + daycare + 0x1C8] = 1; // an egg waits
        }
        Write(image, image.AsSpan(0, CopyEnd).ToArray(), [DaycareBlock], LiveSlot, Image(image).Slice(LiveSlot + ExtHeaderSize, PayloadLength(image, LiveSlot)).ToArray());
        using var session = Open(image);
        var info = session.GetDaycare();
        Assert.True(info.Supported);
        var facility = Assert.Single(info.Facilities);
        Assert.True(facility.EggAvailable);
        Assert.False(facility.Slots[0].Occupied);
        Assert.Equal((true, 656, 30, 1234u, "Froakie"), (facility.Slots[1].Occupied, facility.Slots[1].Species, facility.Slots[1].Level,
            facility.Slots[1].Experience ?? 0, facility.Slots[1].SpeciesName));

        var back = session.WithdrawDaycareToFirstEmptyBox(0, 1);
        Assert.Equal((0, 0), (back.Box, back.Slot));
        Assert.Equal(656, session.ReadEntity(0, 0).Species);
        Assert.False(session.GetDaycare().Facilities[0].Slots[1].Occupied);
        Assert.True(session.GetDaycare().Facilities[0].EggAvailable);
        Assert.Throws<InvalidOperationException>(() => session.WithdrawDaycareToFirstEmptyBox(0, 0));
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void ThePokedexIsWrittenWhereTheGameCountsIt()
    {
        using var session = Open(BlankImage());
        session.SetDexEntry(656, true, true); // Froakie: the hack's arrays only
        session.SetDexEntry(1, true, true); // Bulbasaur: the arrays and Black 2's block
        session.SetDexEntry(25, true, false);
        Assert.Equal(new DexProgress(3, 2, 1025), session.GetDexProgress());
        var written = session.Serialize().ToArray();
        AssertSealed(written); // includes the live slot's copy of block 54
        using var reopened = Open(written);
        Assert.Equal(new DexEntryState(true, true), reopened.GetDexEntry(656));
        Assert.Equal(new DexEntryState(true, false), reopened.GetDexEntry(25));
        var dex = written.AsSpan(Blocks[DexBlock].Offset);
        Assert.Equal(1, dex[0x08] & 1); // Bulbasaur caught in Black 2's block
        Assert.Equal(1, dex[0x328] >> 1 & 1); // and its English entry
        reopened.CompleteDex();
        Assert.Equal(new DexProgress(1025, 1025, 1025), reopened.GetDexProgress());
        AssertSealed(reopened.Serialize().Span);
    }

    [Fact]
    public void TheBagHoldsTheHacksItemsInTheirPockets()
    {
        using var session = Open(BlankImage());
        Assert.Equal(999, session.SetItemCount("Medicine", 50, 999)); // Rare Candy
        Assert.Equal(1, session.SetItemCount("Items", 774, 1)); // Rusted Sword, the hack's id
        Assert.Equal(0, session.SetItemCount("Items", 50, 1)); // not that pocket
        Assert.Contains(774, session.GetPouchLegalItems("Items"));
        Assert.Equal("Rusted Sword", session.GetItemNames()[774]);
        var written = session.Serialize().ToArray();
        AssertSealed(written);
        using var reopened = Open(written);
        Assert.Contains(new BagItem(50, 999), reopened.GetBag().Single(p => p.Name == "Medicine").Items);
        Assert.Contains(new BagItem(774, 1), reopened.GetBag().Single(p => p.Name == "Items").Items);
    }

    [Fact]
    public void OriginPokerusRibbonsAndMarkingsAreBlack2sFields()
    {
        using var session = WithMon(Mon(710, 0x0101_0101)); // Froakie, then Neutralizing Gas: the hack's bytes must stay
        session.ApplyEdit(0, 0, new EntityEdit(Ability: (int)Ability.NeutralizingGas));
        var before = session.ExportSlot(0, 0).Data;

        session.ApplyMetEdit(0, 0, new MetEdit(MetLocation: 8, MetLevel: 7, MetDate: "2026-11-29", Language: (int)LanguageID.French,
            Fateful: true, WasEgg: true));
        session.SetPokerus(0, 0, PokerusStatus.Infectious);
        session.SetRibbon(0, 0, "RibbonEffort", 1);
        session.SetRibbon(0, 0, "RibbonFootprint", 1);
        session.ApplyCosmeticEdit(0, 0, new CosmeticEdit(Markings: [1, 0, 0, 1, 0, 0], ContestStats: [10, 20, 30, 40, 50, 60]));

        var met = session.GetMetInfo(0, 0);
        Assert.Equal((8, 7, "2026-11-29", (int)LanguageID.French, true), (met.MetLocation, met.MetLevel, met.MetDate, met.Language, met.Fateful));
        Assert.Equal(Locations.Daycare5, met.EggLocation);
        Assert.False(string.IsNullOrEmpty(met.MetLocationName) || met.MetLocationName.StartsWith('#'));
        Assert.Equal(PokerusStatus.Infectious, session.GetPokerus(0, 0).Status);
        Assert.Equal(["RibbonEffort", "RibbonFootprint"], session.GetRibbons(0, 0).Where(r => r.Value != 0).Select(r => r.Id).Order());
        Assert.Equal([1, 0, 0, 1, 0, 0], session.GetCosmetics(0, 0).Markings.Select(m => m.Value));
        Assert.Equal([10, 20, 30, 40, 50, 60], session.GetCosmetics(0, 0).ContestStats);

        // Only those fields moved: the species, the ability and its B2A mark are the same bytes.
        var after = session.ExportSlot(0, 0).Data;
        Assert.Equal(before[0x08..0x0A], after[0x08..0x0A]);
        Assert.Equal(before[0x15], after[0x15]);
        Assert.Equal(before[0x43..0x48], after[0x43..0x48]);
        Assert.Equal((int)Ability.NeutralizingGas, session.ReadEntity(0, 0).Ability);
        Assert.Equal(new[] { 0x16, 0x17, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x26, 0x3F, 0x40, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F, 0x80, 0x82, 0x84 },
            Enumerable.Range(8, BoundlessBlack2Mon.StoredSize - 8).Where(i => before[i] != after[i]));

        Assert.Equal(2, session.RemoveAllRibbons(0, 0));
        Assert.All(session.GetRibbons(0, 0), r => Assert.Equal(0, r.Value));
        session.SetPokerus(0, 0, PokerusStatus.Cured);
        Assert.Equal((PokerusStatus.Cured, 1, 0), (session.GetPokerus(0, 0).Status, session.GetPokerus(0, 0).Strain, session.GetPokerus(0, 0).Days));
        Assert.Throws<InvalidOperationException>(() => session.ApplyCosmeticEdit(0, 0, new CosmeticEdit(IsFavorite: true)));
        AssertSealed(session.Serialize().Span);
    }

    [Fact]
    public void TheBankKeepsTheRecordAndOfficialGamesReadWhatTheyCan()
    {
        using var session = WithMon(Mon(448, 0x0101_0101));
        var export = session.ExportSlot(0, 0);
        Assert.Equal(BoundlessBlack2Entity.Format, export.Format);
        Assert.Equal(BoundlessBlack2Entity.Format, HackEntity.Recognize(export.Format, export.Data));
        Assert.Equal(448, HackEntity.Describe(export.Data, export.Format!, "test")?.Species);
        Assert.IsType<PK5>(HackEntity.View(export.Data, export.Format!)); // a Lucario Black 2 has whole
        using var hosted = HackEntity.Host(export.Data, export.Format!, null);
        Assert.Equal(448, hosted!.ReadEntity(0, 0).Species);

        using var froakie = WithMon(Mon(710, 0x0101_0101));
        var newer = froakie.ExportSlot(0, 0);
        Assert.IsNotType<PK5>(HackEntity.View(newer.Data, newer.Format!)); // Generation 5 has no Froakie
    }

    // ── The save from issue #98 ──

    [Fact]
    public void TheSampleReadsAsTheGameShowsIt()
    {
        if (Sample() is not { } bytes) return;
        Assert.Equal(SaveFormat.BoundlessBlack2, SaveParser.HackRoute(bytes));
        using var session = Open(bytes);
        Assert.Null(session.ReadOnlyReason);
        var trainer = session.GetTrainer();
        Assert.Equal("B84530CAFA8A", PlayerFacts.Of(trainer.Name, trainer.TID, trainer.SID, trainer.Money, session.PlayTimeText()));
        Assert.Equal(2, session.GetBadges()!.Earned);
        var party = Enumerable.Range(0, 3).Select(slot => session.ReadEntity(-1, slot)).ToList();
        Assert.Equal([448, 496, 700], party.Select(p => p.Species));
        Assert.All(party, p => Assert.Equal(21, p.Level));
        Assert.Equal([false, true, false], party.Select(p => p.IsShiny));
        Assert.Equal((int)Ability.Pixilate, party[2].Ability);
        Assert.Equal([574, 38, 98, 129], new[] { party[2].Move1, party[2].Move2, party[2].Move3, party[2].Move4 });
        Assert.Equal([77, 52, 34, 77, 66, 36], party[2].Stats);
        Assert.Equal(new DexProgress(101, 6, 1025), session.GetDexProgress());
        Assert.Contains(new BagItem(770, 999), session.GetBag().Single(p => p.Name == "Medicine").Items);
        Assert.Null(new SaveEngine().AssessLayoutRisk(bytes));
    }

    [Fact]
    public void TheSamplesPartyStatsAreTheFormulas()
    {
        if (Sample() is not { } bytes) return;
        using var session = Open(bytes);
        for (var slot = 0; slot < 3; slot++)
        {
            var mon = BoundlessBlack2Mon.FromPlain(session.ExportSlot(-1, slot).Data);
            var stored = session.ReadEntity(-1, slot).Stats!;
            var computed = BoundlessBlack2EngineSession.Stats(Data.BaseStats(mon.Species, mon.Form), mon.Ivs, mon.Evs, mon.Nature, 21);
            Assert.Equal(stored, computed);
        }
    }

    [Fact]
    public void TheSampleWritesBackSealed()
    {
        if (Sample() is not { } bytes) return;
        using var session = Open(bytes);
        Assert.Equal(bytes, session.Serialize().ToArray());
        session.SetTrainer(session.GetTrainer() with { Money = 123456 });
        session.ApplyEdit(-1, 0, new EntityEdit(Level: 50, Nature: 13));
        session.MoveSlot(-1, 2, 24, 0); // Sylveon into box 25, one of the hack's
        session.SetDexEntry(656, true, true);
        var written = session.Serialize().ToArray();
        AssertSealed(written);
        Assert.Equal(Counter(bytes, 0), Counter(written, 0));
        using var reopened = Open(written);
        Assert.Equal(50, reopened.ReadEntity(-1, 0).Level);
        Assert.Equal(700, reopened.ReadEntity(24, 0).Species);
        Assert.Equal(2, reopened.Snapshot.Slots.Count(s => s.Box == -1 && s.Species is not null));
        Assert.Null(new SaveEngine().CheckWriteSafety(bytes, written, null));
    }
}
