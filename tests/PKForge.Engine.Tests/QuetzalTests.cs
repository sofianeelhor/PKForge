using PKForge.Domain;
using PKForge.Engine;
using PKForge.Engine.Quetzal;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Pokémon Quetzal: 16-sector slots, plaintext 104-byte party records and a bit-packed PC
/// whose record size (21/31/38 bytes) is identified from the data. The real saves live
/// outside the repository; every test skips when its sample is absent.
/// </summary>
public sealed class QuetzalTests
{
    private static string? LocalArtifact(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", "romhacks", file);
        return path is not null && File.Exists(path) ? path : null;
    }

    private static byte[]? Sample(string file) =>
        LocalArtifact(file) is { } path ? File.ReadAllBytes(path) : null;

    /// <summary>The bills-pc ground-truth dump (0x20010, mGBA RTC footer, trainer John). The
    /// sample archive shipped a different Quetzal save under this name (0x20000, the
    /// archive's "Pokemon - Quetzal.sav"); its contents do not match these assertions, so
    /// the bills-specific tests skip unless the real dump is present.</summary>
    private static byte[]? BillsSample() =>
        Sample("quetzal-bills.sav") is { Length: 0x20010 } bytes ? bytes : null;

    [Fact]
    public void RealSavesLookLikeQuetzal()
    {
        foreach (var file in new[] { "quetzal-9.1.sav", "quetzal-bills.sav" })
        {
            var bytes = Sample(file);
            if (bytes is null) continue;
            Assert.True(QuetzalFormat.LooksLike(bytes), file);
            Assert.False(QuetzalFormat.LooksLike(new byte[0x20000]), $"{file}: a blank image is not a save");
        }
    }

    [Fact]
    public void PartyReadsTheSamplesKnownPokemon()
    {
        var nine = Sample("quetzal-9.1.sav");
        if (nine is not null)
        {
            using var session = new QuetzalEngineSession(nine);
            Assert.Equal(3, session.Generation);
            Assert.Equal("Quetzal", Assert.Single(session.GameNames));
            Assert.Equal(898, session.MaxSpeciesId); // its own order past the national ids
            Assert.Equal(6, session.Snapshot.Slots.Count(s => s.Box == -1));

            int[] species = [286, 281, 34, 256, 475, 522];
            string[] nicknames = ["Breloom", "Kirlia", "Nidoking", "Combusken", "Vergil", "Blitzle"];
            int[] levels = [23, 24, 24, 24, 24, 19];
            for (var slot = 0; slot < 6; slot++)
            {
                var mon = session.ReadEntity(-1, slot);
                Assert.False(mon.IsEmpty);
                Assert.Equal(species[slot], mon.Species);
                Assert.Equal(nicknames[slot], mon.Nickname);
                Assert.Equal(levels[slot], mon.Level);
                Assert.Equal("Camron", mon.OriginalTrainer);
            }

            var trainer = session.GetTrainer();
            Assert.Equal("Camron", trainer.Name);
            Assert.Equal(39314, trainer.TID);
            Assert.Equal(3579, trainer.SID);
        }

        var bills = BillsSample();
        if (bills is not null)
        {
            using var session = new QuetzalEngineSession(bills);
            int[] species = [208, 286, 143, 272, 6, 561];
            string[] nicknames = ["Steelix", "Breloom", "Snorlax", "Ludicolo", "Rayquaza", "Sigilyph"];
            int[] levels = [44, 45, 47, 45, 41, 37];
            for (var slot = 0; slot < 6; slot++)
            {
                var mon = session.ReadEntity(-1, slot);
                Assert.Equal(species[slot], mon.Species);
                Assert.Equal(nicknames[slot], mon.Nickname);
                Assert.Equal(levels[slot], mon.Level);
                Assert.Equal("John", mon.OriginalTrainer);
            }
            var trainer = session.GetTrainer();
            Assert.Equal("John", trainer.Name);
            Assert.Equal(8202, trainer.TID);
            Assert.Equal(54380, trainer.SID);
        }
    }

    [Fact]
    public void PcFormatBoxCountAndNamesAreDetected()
    {
        var bills = BillsSample();
        if (bills is not null)
        {
            using var session = new QuetzalEngineSession(bills);
            Assert.True(session.BoxFormatDetected);
            Assert.Equal(31, session.BoxRecordSize);
            Assert.Equal(45, session.BoxCount);
            Assert.Equal(30, session.BoxSlotCount);
            Assert.Equal("BOX1", session.GetBoxName(0));
            Assert.Equal("BOX45", session.GetBoxName(44));

            var surskit = session.ReadEntity(0, 0);
            Assert.Equal(283, surskit.Species);
            Assert.Equal("Surskit", surskit.Nickname);
            Assert.Equal(153, surskit.HeldItem);
            Assert.Equal(98, surskit.Move1);
            Assert.Equal(21, surskit.Level);
            Assert.False(surskit.IsShiny);
            Assert.True(surskit.Gender is 0 or 1);
            Assert.Equal(45 * 30, session.Snapshot.Slots.Count(s => s.Box >= 0));
        }

        var nine = Sample("quetzal-9.1.sav");
        if (nine is not null)
        {
            using var session = new QuetzalEngineSession(nine);
            Assert.True(session.BoxFormatDetected);
            Assert.Equal(31, session.BoxRecordSize);
            Assert.Equal(45, session.BoxCount);
            Assert.Equal("BOX1", session.GetBoxName(0));

            var first = session.ReadEntity(0, 0);
            Assert.Equal(194, first.Species);
            Assert.Equal(3, first.Level);
            Assert.Equal(55, first.Move1);

            var second = session.ReadEntity(0, 1);
            Assert.Equal(406, second.Species);
            Assert.True(second.IsShiny);
        }
    }

    [Fact]
    public void NoOpSerializeIsByteIdentical()
    {
        foreach (var file in new[] { "quetzal-9.1.sav", "quetzal-bills.sav" })
        {
            var bytes = Sample(file);
            if (bytes is null) continue;
            using var session = new QuetzalEngineSession(bytes);
            _ = session.Snapshot;
            _ = session.ReadEntity(-1, 0);
            Assert.True(bytes.SequenceEqual(session.Serialize().ToArray()), file);
        }
    }

    [Fact]
    public void PartyEditsPersistAndTheBackupSlotIsUntouched()
    {
        var bytes = Sample("quetzal-9.1.sav");
        if (bytes is null) return;

        byte[] edited;
        using (var session = new QuetzalEngineSession(bytes))
        {
            session.ApplyEdit(-1, 0, new EntityEdit(Level: 50, Nickname: "BREL"));
            edited = session.Serialize().ToArray();
        }

        // The 9.1 save's newest slot is the first half (counter 42 vs 41).
        Assert.True(bytes.AsSpan(0x10000, 0x10000).SequenceEqual(edited.AsSpan(0x10000, 0x10000)));
        using var reopened = new QuetzalEngineSession(edited);
        var mon = reopened.ReadEntity(-1, 0);
        Assert.Equal(50, mon.Level);
        Assert.Equal("BREL", mon.Nickname);
    }

    [Fact]
    public void PartyEditsSurviveTheRtcFooterDumpToo()
    {
        var bytes = BillsSample();
        if (bytes is null) return;
        Assert.Equal(0x20010, bytes.Length);

        byte[] edited;
        using (var session = new QuetzalEngineSession(bytes))
        {
            session.ApplyEdit(-1, 0, new EntityEdit(Level: 50, Nickname: "STEEL"));
            edited = session.Serialize().ToArray();
        }
        Assert.Equal(0x20010, edited.Length);
        Assert.True(bytes.AsSpan(^16).SequenceEqual(edited.AsSpan(^16)));

        using var reopened = new QuetzalEngineSession(edited);
        var mon = reopened.ReadEntity(-1, 0);
        Assert.Equal(50, mon.Level);
        Assert.Equal("STEEL", mon.Nickname);
        Assert.Equal(208, mon.Species);
    }

    [Fact]
    public void BoxEditsPersistAndLeaveOtherFieldsAlone()
    {
        var bytes = BillsSample();
        if (bytes is null) return;

        byte[] edited;
        using (var session = new QuetzalEngineSession(bytes))
        {
            session.ApplyEdit(0, 0, new EntityEdit(HeldItem: 200, Move1: 100));
            edited = session.Serialize().ToArray();
        }

        // The bills save's newest slot is the second half (counter 125 vs 124).
        Assert.True(bytes.AsSpan(0, 0x10000).SequenceEqual(edited.AsSpan(0, 0x10000)));
        using var reopened = new QuetzalEngineSession(edited);
        var mon = reopened.ReadEntity(0, 0);
        Assert.Equal(283, mon.Species);
        Assert.Equal("Surskit", mon.Nickname);
        Assert.Equal(200, mon.HeldItem);
        Assert.Equal(100, mon.Move1);
        Assert.Equal(230, mon.Move2);
        Assert.Equal(21, mon.Level);
    }

    [Fact]
    public void RoutingValidatesDescribesAndRejectsTheWrongRoute()
    {
        var bytes = Sample("quetzal-9.1.sav");
        if (bytes is null) return;

        var engine = new SaveEngine();
        Assert.True(SaveParser.IsPokemonQuetzal(bytes));
        Assert.True(engine.Validate(bytes));
        Assert.Null(engine.AssessLayoutRisk(bytes));

        using var session = engine.OpenSession(bytes);
        Assert.IsType<QuetzalEngineSession>(session);

        var description = engine.TryDescribe(bytes);
        Assert.NotNull(description);
        Assert.Equal("Quetzal", description.GameName);
        var guess = SaveIdentityRules.Guess(description.GameName, description.Generation, "q.sav", null, "Save");
        Assert.Equal(SaveFormat.Quetzal, guess.Format);
        Assert.Equal(SaveLayoutFamily.Quetzal, guess.Family);

        Assert.Throws<InvalidDataException>(() => engine.OpenSession(bytes, null, SaveFormat.Standard));
        using var explicitSession = engine.OpenSession(bytes, null, SaveFormat.Quetzal);
        Assert.IsType<QuetzalEngineSession>(explicitSession);
    }

    /// <summary>Any sample under .local-testdata, by its path there (null when absent).</summary>
    private static byte[]? TestData(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", relative);
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private const string IssueSave = "issues/quetzal-pc/PokemonQuetzalEnglishAlpha9v1.srm";
    private const string ArchiveSave = "romhacks/quetzal-bills.sav";
    private const string Batch = "romhacks/batch-2026-11-12/loose/";
    private const string BirdmanSave = "issues/quetzal-pc-birdman/PokemonQuetzalEnglishAlpha9v1.sav";

    /// <summary>The 3.2.0 report: one Pokémon in the PC, at box 1 slot 1, where all three
    /// record strides read the same bytes. The PC used to stay hidden as ambiguous.</summary>
    [Fact]
    public void ASinglePokemonAtTheStartOfThePcIsShown()
    {
        var bytes = TestData(IssueSave);
        if (bytes is null) return;
        using var session = new QuetzalEngineSession(bytes);
        Assert.True(session.BoxFormatDetected);
        Assert.Equal(21, session.BoxRecordSize); // the layout whose writes every stride shares
        Assert.Equal(67, session.BoxCount);
        Assert.True(session.BoxNatureIsPacked);
        Assert.Equal("BOX1", session.GetBoxName(0));

        var zigzagoon = session.ReadEntity(0, 0);
        Assert.False(zigzagoon.IsEmpty);
        Assert.Equal(263, zigzagoon.Species);
        Assert.Equal("Zigzagoon", zigzagoon.Nickname);
        Assert.Equal(2, zigzagoon.Level);
        Assert.Equal(23, zigzagoon.Nature);
        Assert.Equal(1, session.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is > 0));
        Assert.Equal(704, session.ReadEntity(-1, 0).Species);
    }

    /// <summary>The archive save's newest slot was rewritten by a later build that stores
    /// nature x 5: eight records read a nature above 24 the old way, which hid the whole PC.
    /// Every record's nature must match the one the backup slot (the older build) keeps.</summary>
    [Fact]
    public void PackedNaturesMatchTheOlderBuildsBackupSlot()
    {
        var bytes = TestData(ArchiveSave);
        if (bytes is null || bytes.Length != 0x20000) return;
        using var session = new QuetzalEngineSession(bytes);
        Assert.True(session.BoxFormatDetected);
        Assert.Equal(21, session.BoxRecordSize);
        Assert.Equal(67, session.BoxCount);
        Assert.True(session.BoxNatureIsPacked);
        Assert.Equal(448, session.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is not null));

        // The backup slot (the first half here) as its own save: the older, plain encoding.
        var older = bytes.ToArray();
        for (var sector = 0; sector < 16; sector++)
            older.AsSpan(0x10000 + sector * 0x1000 + 0xFF8, 4).Clear(); // break the newest slot's signature
        using var backup = new QuetzalEngineSession(older);
        Assert.True(backup.BoxFormatDetected);
        Assert.False(backup.BoxNatureIsPacked);

        var compared = 0;
        for (var box = 0; box < session.BoxCount; box++)
        for (var slot = 0; slot < session.BoxSlotCount; slot++)
        {
            var now = session.ReadEntity(box, slot);
            var then = backup.ReadEntity(box, slot);
            if (now.IsEmpty || then.IsEmpty) continue;
            Assert.Equal(then.Species, now.Species);
            Assert.Equal(then.Nature, now.Nature);
            Assert.Equal(then.Gender, now.Gender);
            Assert.Equal(then.IVs, now.IVs);
            compared++;
        }
        Assert.Equal(447, compared);
        Assert.Equal((124, 17), (session.ReadEntity(0, 0).Species, session.ReadEntity(0, 0).Nature));
    }

    [Fact]
    public void EveryQuetzalSampleShowsItsPc()
    {
        (string File, int Size, int Boxes, bool Packed, int Pokemon)[] samples =
        [
            ("romhacks/quetzal-9.1.sav", 31, 45, true, 23),
            (Batch + "Pokemon Quetzal 9.1.sav", 31, 45, true, 23),
            (Batch + "PokemonQuetzalEnglishAlpha9v0.sav", 31, 45, false, 4),
            // An empty PC: no record tells the strides apart, so the safe 21-byte layout shows it.
            (Batch + "PokemonQuetzalSpanishAlpha9v0.sav", 21, 67, false, 0),
            (IssueSave, 21, 67, true, 1),
        ];
        foreach (var (file, size, boxes, packed, pokemon) in samples)
        {
            var bytes = TestData(file);
            if (bytes is null) continue;
            using var session = new QuetzalEngineSession(bytes);
            Assert.True(session.BoxFormatDetected, file);
            Assert.Equal(size, session.BoxRecordSize);
            Assert.Equal(boxes, session.BoxCount);
            Assert.Equal(packed, session.BoxNatureIsPacked);
            Assert.Equal(pokemon, session.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is > 0));
            Assert.True(bytes.SequenceEqual(session.Serialize().ToArray()), file);
        }
    }

    /// <summary>The 21-byte fallback applies only while every stride reads the same records:
    /// a second Pokémon (box 1 slot 2 of the 31-byte layout) already tells them apart.</summary>
    [Fact]
    public void TwoPokemonAreEnoughToTellTheStridesApart()
    {
        var bytes = TestData("romhacks/quetzal-9.1.sav");
        if (bytes is null) return;
        Assert.True(QuetzalFormat.TryGetNewestSlot(bytes, out var sections));
        Assert.Equal(31, QuetzalFormat.DetectBoxFormat(bytes, sections)?.RecordSize);

        // Clear every record but the first two: the 21-byte stride then reads the first
        // record's nickname as a Pokémon and fails, the 38-byte one reads garbage at 38.
        var copy = bytes.ToArray();
        var blank = new byte[QuetzalFormat.PcLength - QuetzalFormat.RecordsOffset - 2 * 31];
        QuetzalFormat.WritePc(copy, sections, QuetzalFormat.RecordsOffset + 2 * 31, blank);
        Assert.Equal(31, QuetzalFormat.DetectBoxFormat(copy, sections)?.RecordSize);
    }

    [Fact]
    public void BoxEditsOnTheIssueSaveSurviveAReopen()
    {
        var bytes = TestData(IssueSave);
        if (bytes is null) return;

        byte[] edited;
        using (var session = new QuetzalEngineSession(bytes))
        {
            session.ApplyEdit(0, 0, new EntityEdit(Level: 30, Nature: 3, HeldItem: 13, Move2: 100));
            edited = session.Serialize().ToArray();
        }
        Assert.Equal(bytes.Length, edited.Length);
        // Only the record's own 21 bytes (and the touched sectors' checksums) change; the
        // bytes a 31- or 38-byte layout would read past them stay as the game left them.
        Assert.True(QuetzalFormat.TryGetNewestSlot(bytes, out var sections));
        var before = new byte[QuetzalFormat.PcLength];
        var after = new byte[QuetzalFormat.PcLength];
        QuetzalFormat.ReadPc(bytes, sections, 0, before);
        QuetzalFormat.ReadPc(edited, sections, 0, after);
        for (var i = 0; i < before.Length; i++)
            if (before[i] != after[i])
                Assert.InRange(i, QuetzalFormat.RecordsOffset, QuetzalFormat.RecordsOffset + 20);

        using var reopened = new QuetzalEngineSession(edited);
        Assert.Equal(21, reopened.BoxRecordSize);
        var mon = reopened.ReadEntity(0, 0);
        Assert.Equal(263, mon.Species);
        Assert.Equal(30, mon.Level);
        Assert.Equal(3, mon.Nature);
        Assert.Equal(13, mon.HeldItem);
        Assert.Equal(100, mon.Move2);
        Assert.Equal(1, reopened.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is > 0));
    }

    /// <summary>A nature edit in the packed encoding writes nature x 5 and leaves the
    /// neighbouring bits (female, the flag at bit 165, the ability) untouched.</summary>
    [Fact]
    public void PackedNatureEditsKeepTheNeighbouringBits()
    {
        var bytes = TestData("romhacks/quetzal-9.1.sav");
        if (bytes is null) return;

        byte[] edited;
        int gender, ability;
        using (var session = new QuetzalEngineSession(bytes))
        {
            Assert.True(session.BoxNatureIsPacked);
            var before = session.ReadEntity(0, 1);
            Assert.Equal(10, before.Nature);
            (gender, ability) = (before.Gender, before.Ability);
            session.ApplyEdit(0, 1, new EntityEdit(Nature: 24));
            edited = session.Serialize().ToArray();
        }

        using var reopened = new QuetzalEngineSession(edited);
        var mon = reopened.ReadEntity(0, 1);
        Assert.Equal(24, mon.Nature);
        Assert.Equal(gender, mon.Gender);
        Assert.Equal(ability, mon.Ability);
        Assert.Equal(406, mon.Species);
        Assert.True(mon.IsShiny);
        Assert.Equal(23, reopened.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is > 0));
    }

    /// <summary>A 9.1 report: five of 681 Pokémon carry 1 to 4 on top of nature x 5, which
    /// hid the whole PC. The nature reads as value / 5 and an edit keeps the addition.</summary>
    [Fact]
    public void NineOneAdditionsToAPackedNatureKeepThePcVisible()
    {
        var bytes = TestData(BirdmanSave);
        if (bytes is null) return;

        byte[] edited;
        using (var session = new QuetzalEngineSession(bytes))
        {
            Assert.True(session.BoxFormatDetected);
            Assert.Equal(31, session.BoxRecordSize);
            Assert.Equal(45, session.BoxCount);
            Assert.True(session.BoxNatureIsPacked);
            Assert.Equal(681, session.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is not null));
            Assert.Equal((681, 2), (session.ReadEntity(22, 22).Species, session.ReadEntity(22, 22).Nature));
            Assert.Equal((681, 3), (session.ReadEntity(22, 24).Species, session.ReadEntity(22, 24).Nature));
            Assert.Equal(10, session.ReadEntity(0, 19).Nature);
            Assert.True(bytes.SequenceEqual(session.Serialize().ToArray()));
            session.ApplyEdit(22, 22, new EntityEdit(Nature: 17));
            edited = session.Serialize().ToArray();
        }

        Assert.True(QuetzalFormat.TryGetNewestSlot(edited, out var sections));
        var record = new byte[31];
        QuetzalFormat.ReadPc(edited, sections, QuetzalFormat.RecordOffset(QuetzalBoxFormat.Of(31, true), 22, 22), record);
        Assert.Equal(17 * 5 + 2, QuetzalFormat.PackedNatureValue(record));
        using var reopened = new QuetzalEngineSession(edited);
        Assert.Equal((681, 17), (reopened.ReadEntity(22, 22).Species, reopened.ReadEntity(22, 22).Nature));
        Assert.Equal(681, reopened.Snapshot.Slots.Count(s => s.Box >= 0 && s.Species is not null));
    }

    /// <summary>A Pokémon the game never nicknamed wears its species' name, or none when that name is
    /// longer than 10 letters: past the national 898 that is the proven species every time. Only the
    /// three Ogerpon masks and a Zygarde whose form nothing tells stay unnamed among those, and six of
    /// Birdman's 681 Pokémon in all.</summary>
    [Fact]
    public void DefaultNicknamesAgreeWithEveryProvenSpecies()
    {
        var names = PKHeX.Core.GameInfo.GetStrings("en").specieslist;
        var byName = Enumerable.Range(1, 1025).ToLookup(n => names[n].Length > 10 ? names[n][..10] : names[n], StringComparer.OrdinalIgnoreCase);
        var unnamed = new SortedSet<int>();
        var (agreeing, unnamedLong) = (0, 0);
        foreach (var file in new[] { "romhacks/quetzal-9.1.sav", "romhacks/quetzal-bills.sav", "reports/quetzal91.srm", IssueSave,
                     Batch + "PokemonQuetzalEnglishAlpha9v0.sav", Batch + "PokemonQuetzalSpanishAlpha9v0.sav", BirdmanSave })
        {
            if (TestData(file) is not { } bytes) continue;
            foreach (var (species, nickname) in StoredPokemon(bytes))
            {
                if (species <= QuetzalFormat.LastNationalSpecies || nickname is null) continue;
                var national = QuetzalFormat.LookOf(species).National;
                if (nickname.Length == 0 && national > 0)
                {
                    Assert.True(names[national].Length > 10, $"Species {species} has no name in {file}, read as {names[national]}.");
                    unnamedLong++;
                }
                if (byName[nickname].SingleOrDefault() is not (> 0 and var named)) continue;
                if (national == 0) unnamed.Add(species);
                else Assert.True(national == named, $"Species {species} is named {nickname} in {file}, read as {names[national]}.");
                agreeing++;
            }
        }
        if (agreeing == 0) return;
        Assert.True(unnamedLong > 0);
        Assert.Equal([1364, 1365, 1366, 1494], unnamed);

        if (TestData(BirdmanSave) is not { } birdman) return;
        var unknown = StoredPokemon(birdman).Where(p => QuetzalFormat.LookOf(p.Species).National == 0).Select(p => p.Species).Order();
        Assert.Equal([1364, 1365, 1366, 1494, 1520, 1524], unknown);
    }

    /// <summary>The stored species and nickname of the party and of every PC Pokémon (null for a layout that stores none).</summary>
    private static List<(int Species, string? Nickname)> StoredPokemon(byte[] bytes)
    {
        using var session = new QuetzalEngineSession(bytes);
        var data = bytes.Length == QuetzalFormat.FileSize ? bytes : SramPadding.Trim(bytes);
        Assert.True(QuetzalFormat.TryGetNewestSlot(data, out var sections));
        var pokemon = new List<(int, string?)>();
        for (var slot = 0; slot < QuetzalFormat.PartyCount(data, sections); slot++)
        {
            var mon = QuetzalMon.FromParty(data.AsSpan(QuetzalFormat.PartyRecordOffset(sections, slot), QuetzalFormat.PartyRecordSize));
            pokemon.Add((mon.Species, mon.Nickname));
        }
        if (!session.BoxFormatDetected) return pokemon;
        var format = QuetzalBoxFormat.Of(session.BoxRecordSize, session.BoxNatureIsPacked);
        for (var box = 0; box < session.BoxCount; box++)
        for (var slot = 0; slot < QuetzalBoxFormat.SlotsPerBox; slot++)
        {
            var raw = new byte[format.RecordSize];
            QuetzalFormat.ReadPc(data, sections, QuetzalFormat.RecordOffset(format, box, slot), raw);
            var record = new QuetzalBoxRecord(raw, format);
            if (record.Species != 0) pokemon.Add((record.Species, record.HasNickname ? record.Nickname : null));
        }
        return pokemon;
    }

    [Fact]
    public void OutOfRangeEditsAreRefused()
    {
        var bytes = Sample("quetzal-9.1.sav");
        if (bytes is null) return;
        using var session = new QuetzalEngineSession(bytes);

        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(-1, 0, new EntityEdit(Species: 1529)));
        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(-1, 0, new EntityEdit(Level: 0)));
        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(-1, 0, new EntityEdit(Move1: 622)));
        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(-1, 0, new EntityEdit(IVs: [32, 0, 0, 0, 0, 0])));
        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(-1, 0, new EntityEdit(EVs: [0, 0, 0, 0, 0, 256])));
        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(0, 0, new EntityEdit(HeldItem: 1024)));
        Assert.Throws<InvalidOperationException>(() =>
            session.ApplyEdit(0, 0, new EntityEdit(Ball: 64)));
    }
}
