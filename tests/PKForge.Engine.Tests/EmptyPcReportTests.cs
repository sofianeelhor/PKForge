using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine.FireRedHacks;
using PKForge.Engine.SoulGold;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The boxes of two saves (gitignored; skipped when absent): Soul Gold 1.2, whose boxes start
/// 4 bytes later and whose records pack the fourth move, the ability and the met level
/// differently; and Crystal Advance Redux 13-11-26-2, which seals its sectors over the same
/// windows as Radical Red.
/// </summary>
public sealed class EmptyPcReportTests
{
    private const string SoulGold12 = "soulgold-1.2.srm";
    private const string Crystal = "crystal-advance-redux.sav";
    private const string CrystalLate = "../reports/crystal-advance-redux-late.sav";

    private static byte[]? Sample(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", "boxes-empty", file);
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static ISaveEngineSession Open(byte[] bytes) => new SaveEngine().OpenSession(bytes, "test");

    private static int[] Moves(EntityDetail mon) => [mon.Move1, mon.Move2, mon.Move3, mon.Move4];

    private static string Show(EntityDetail mon) =>
        $"{mon.Species}-{mon.Form} {mon.Nickname} {mon.Level} {mon.Nature} {mon.Ability} {mon.HeldItem} {string.Join('/', Moves(mon))} " +
        $"{string.Join('/', mon.IVs)} {string.Join('/', mon.EVs)} {mon.IsShiny} {mon.Ball} {mon.OriginalTrainer} {mon.Friendship} {mon.Gender}";

    private static Dictionary<(int, int), string> Everyone(ISaveEngineSession session) =>
        session.Snapshot.Slots.Where(slot => slot.Species is not null)
            .ToDictionary(slot => (slot.Box, slot.Slot), slot => Show(session.ReadEntity(slot.Box, slot.Slot)));

    // ── Soul Gold 1.2 ──

    [Fact]
    public void SoulGold12ShowsItsPc()
    {
        if (Sample(SoulGold12) is not { } bytes) return;
        Assert.Equal(SaveFormat.SoulGold, SaveParser.HackRoute(bytes));
        using var session = Open(bytes);
        Assert.Equal(21, session.Snapshot.Slots.Max(slot => slot.Box) + 1);
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));

        var boxed = session.Snapshot.Slots.Where(slot => slot.Box >= 0 && slot.Species is not null).ToList();
        Assert.Equal(36, boxed.Count);
        Assert.All(boxed, slot => Assert.True(slot.Species > 0 && slot.IsLegal));
        Assert.Equal((29, 2, 5), (boxed.Count(s => s.Box == 0), boxed.Count(s => s.Box == 1), boxed.Count(s => s.Box == 18)));
        // Box 19 is the player's "Shiny" box: every Pokémon in it is one, and no other box has any.
        Assert.Equal("Shiny", session.GetBoxName(18));
        Assert.All(boxed, slot => Assert.Equal(slot.Box == 18, slot.IsShiny));

        var gengar = session.ReadEntity(0, 28);
        Assert.Equal(("Gengar", 34, 130), (gengar.SpeciesName, gengar.Level, gengar.Ability)); // Cursed Body
        Assert.Equal([109, 325, 174, 506], Moves(gengar)); // Confuse Ray, Shadow Punch, Curse, Hex
        Assert.Equal((30, 33), (session.ReadEntity(0, 29).Level, session.ReadEntity(1, 1).Level)); // Gimmighoul, Diglett
    }

    [Fact]
    public void SoulGold12ReadsTheFourthMoveAbilityAndMetLevel()
    {
        if (Sample(SoulGold12) is not { } bytes) return;
        using var session = Open(bytes);
        var whimsicott = session.ReadEntity(-1, 0);
        Assert.Equal(("Whimsicott", 151), (whimsicott.SpeciesName, whimsicott.Ability)); // Infiltrator
        Assert.Equal([74, 202, 412, 538], Moves(whimsicott)); // Growth, Giga Drain, Energy Ball, Cotton Guard
        Assert.Equal([175, 249, 15, 516], Moves(session.ReadEntity(-1, 2))); // Linoone: Flail, Rock Smash, Cut, Bestow
        // Nobody was met above the level they now have.
        foreach (var slot in session.Snapshot.Slots.Where(slot => slot.Species > 0))
            Assert.InRange(session.GetMetInfo(slot.Box, slot.Slot).MetLevel, 0, session.ReadEntity(slot.Box, slot.Slot).Level);
    }

    [Fact]
    public void SoulGold12EditsTouchOnlyTheEditedPokemon()
    {
        if (Sample(SoulGold12) is not { } bytes) return;
        byte[] written;
        Dictionary<(int, int), string> before;
        using (var session = Open(bytes))
        {
            before = Everyone(session);
            session.ApplyEdit(0, 28, new EntityEdit(Nickname: "Boo", Move4: 247, EVs: [4, 8, 12, 16, 20, 24])); // Shadow Ball
            session.ApplyEdit(-1, 0, new EntityEdit(Move4: 73)); // Leech Seed
            session.MoveSlot(0, 0, 20, 29); // the PC's very last slot
            written = session.Serialize().ToArray();
        }
        Assert.Null(new SaveEngine().CheckWriteSafety(bytes, written, null));
        using var reopened = Open(written);
        var after = Everyone(reopened);
        var gengar = reopened.ReadEntity(0, 28);
        Assert.Equal(("Boo", 130), (gengar.Nickname, gengar.Ability));
        Assert.Equal([109, 325, 174, 247], Moves(gengar));
        Assert.Equal([4, 8, 12, 16, 20, 24], gengar.EVs);
        Assert.Equal([74, 202, 412, 73], Moves(reopened.ReadEntity(-1, 0)));
        Assert.Equal(151, reopened.ReadEntity(-1, 0).Ability);
        Assert.Equal(before[(0, 0)], after[(20, 29)]);
        Assert.False(after.ContainsKey((0, 0)));
        foreach (var (slot, mon) in before)
            if (slot is not ((0, 28) or (-1, 0) or (0, 0)))
                Assert.Equal(mon, after[slot]);

        // The slot the game did not load stays as it was.
        var live = SoulGoldFormat.NewestSlot(bytes)!;
        var owned = live.Sections.Append(live.OverflowSector).Append(live.AuxSector).ToHashSet();
        for (var sector = 0; sector < 32; sector++)
            if (!owned.Contains(sector * 0x1000))
                Assert.True(bytes.AsSpan(sector * 0x1000, 0x1000).SequenceEqual(written.AsSpan(sector * 0x1000, 0x1000)), $"sector {sector}");
    }

    /// <summary>The older layout packs the ability and the met level one bit lower: the same rule on its sample.</summary>
    [Fact]
    public void OlderSoulGoldSavesKeepTheirOwnAbilityAndMetBits()
    {
        var path = Path.Combine("..", "romhacks", "soulgold.sav");
        if (Sample(path) is not { } bytes) return;
        using var session = Open(bytes);
        var fennekin = session.ReadEntity(-1, 0);
        Assert.Equal(("Fennekin", 11), (fennekin.SpeciesName, fennekin.Level));
        Assert.Contains(fennekin.Ability, new[] { 66, 170 }); // Blaze, Magician
        foreach (var slot in session.Snapshot.Slots.Where(slot => slot.Species > 0))
            Assert.InRange(session.GetMetInfo(slot.Box, slot.Slot).MetLevel, 1, session.ReadEntity(slot.Box, slot.Slot).Level);
    }

    // ── Crystal Advance Redux 13-11-26-2 ──

    [Fact]
    public void ExpandedCrystalAdvanceReduxIsNotRadicalRedAndShowsItsPc()
    {
        if (Sample(Crystal) is not { } bytes) return;
        Assert.False(SaveParser.IsPokemonRadicalRed(bytes));
        Assert.Equal(SaveFormat.CrystalAdvanceRedux, SaveParser.HackRoute(bytes));
        Assert.Equal(FireRedHackGame.CrystalAdvanceReduxExpanded, FireRedHackFormat.Identify(bytes));
        var engine = new SaveEngine();
        Assert.Null(engine.AssessLayoutRisk(bytes));
        Assert.Equal("Crystal Advance Redux", engine.TryDescribe(bytes)?.GameName);

        using var session = Open(bytes);
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));
        Assert.Equal(["Quilava", "Donphan", "Gyarados", "Eevee"], Enumerable.Range(0, 4).Select(i => session.ReadEntity(-1, i).SpeciesName));
        Assert.Equal([100, 309, 32, 165, 13, 10, 20, 92, 23, 175, 42, 50, 41, 79, 163],
            Enumerable.Range(0, 15).Select(i => session.ReadEntity(0, i).Species));
        Assert.Equal(15, session.Snapshot.Slots.Count(slot => slot.Box >= 0 && slot.Species is not null));
        Assert.Equal("BOX1", session.GetBoxName(0));

        // Species 602: the one added species the save holds, named Voltorb and knowing Leech Seed.
        var voltorb = session.ReadEntity(0, 0);
        Assert.Equal((100, 1, "Voltorb", 15), (voltorb.Species, voltorb.Form, voltorb.Nickname, voltorb.Level));
        Assert.Equal([73, 269, 527, 72], Moves(voltorb)); // Leech Seed, Taunt, Electroweb, Mega Drain
        Assert.Equal(1, session.Snapshot.Slots.First(slot => slot is { Box: 0, Slot: 0 }).Form);
    }

    [Fact]
    public void ExpandedCrystalAdvanceReduxEditsTouchOnlyTheEditedPokemon()
    {
        if (Sample(Crystal) is not { } bytes) return;
        byte[] written;
        Dictionary<(int, int), string> before;
        using (var session = Open(bytes))
        {
            before = Everyone(session);
            Assert.True(session.StoresMove(527));  // Electroweb, stored as 405
            Assert.False(session.StoresMove(851)); // Tera Blast: not in the hack's table
            session.ApplyEdit(0, 1, new EntityEdit(Nickname: "Sparky", Level: 20, Move4: 527));
            session.ApplyEdit(-1, 0, new EntityEdit(Level: 30));
            session.MoveSlot(0, 2, 13, 29); // the PC's very last slot
            Assert.True(session.DuplicateSlot(0, 8, -1, 4)); // Ekans: the same base stats in every game
            written = session.Serialize().ToArray();
        }
        Assert.Equal(FireRedHackGame.CrystalAdvanceReduxExpanded, FireRedHackFormat.Identify(written));
        Assert.Null(new SaveEngine().CheckWriteSafety(bytes, written, null));
        var live = FireRedHackFormat.LiveSectors(bytes);
        var windows = FireRedHackFormat.Windows(FireRedHackGame.CrystalAdvanceReduxExpanded);
        for (var id = 0; id < 14; id++)
            Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(written.AsSpan(live[id] + 0xFF6)),
                Expansion.ExpansionFormat.Checksum(written.AsSpan(live[id], windows[id]), windows[id]));
        for (var sector = 0; sector < 32; sector++)
            if (!live.Contains(sector * 0x1000))
                Assert.True(bytes.AsSpan(sector * 0x1000, 0x1000).SequenceEqual(written.AsSpan(sector * 0x1000, 0x1000)), $"sector {sector}");

        using var reopened = Open(written);
        var after = Everyone(reopened);
        var electrike = reopened.ReadEntity(0, 1);
        Assert.Equal(("Sparky", 20, 527), (electrike.Nickname, electrike.Level, electrike.Move4));
        Assert.Equal(15, reopened.GetMoveDetails(0, 1).Moves[3].PP);
        var storage = FireRedHackFormat.ReadBlock(written, live, 5, FireRedHackFormat.StorageSize);
        Assert.Equal(405, BinaryPrimitives.ReadUInt16LittleEndian(storage.AsSpan(4 + 80 + 0x32)));
        var quilava = reopened.ReadEntity(-1, 0);
        Assert.Equal(FireRedHackTables.RetailStats(156, 30, quilava.IVs, quilava.EVs, quilava.Nature), quilava.Stats);
        Assert.Equal(before[(0, 2)], after[(13, 29)]);
        Assert.Equal("Ekans", reopened.ReadEntity(-1, 4).SpeciesName);
        foreach (var (slot, mon) in before)
            if (slot is not ((0, 1) or (0, 2) or (-1, 0)))
                Assert.Equal(mon, after[slot]);
    }

    [Fact]
    public void ExpandedCrystalAdvanceReduxOnlyVouchesForWhatEveryGameAgreesOn()
    {
        if (Sample(Crystal) is not { } bytes) return;
        using var session = Open(bytes);
        Assert.Null(session.ReadEntity(0, 9).Types); // Togepi: Normal then, Fairy now
        Assert.NotNull(session.ReadEntity(0, 8).Types); // Ekans: Poison in both
        Assert.Throws<InvalidOperationException>(() => session.ApplyEdit(0, 0, new EntityEdit(Species: 101)));
        Assert.Throws<InvalidOperationException>(() => session.ApplyEdit(0, 0, new EntityEdit(Level: 40))); // 602's growth is the ROM's
        Assert.Throws<InvalidOperationException>(() => session.MoveSlot(0, 0, -1, 4)); // and so are its stats
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));
    }

    /// <summary>A later save of the same version, whose Noctowl holds Hoothoot's id where the others hold
    /// zero: it is not Radical Red's.</summary>
    [Fact]
    public void ExpandedCrystalAdvanceReduxIsRecognisedWithAFormerSpeciesInTheParty()
    {
        if (Sample(CrystalLate) is not { } bytes) return;
        Assert.Equal(SaveFormat.CrystalAdvanceRedux, SaveParser.HackRoute(bytes));
        Assert.False(SaveParser.IsPokemonRadicalRed(bytes));
        Assert.Equal("Crystal Advance Redux", new SaveEngine().TryDescribe(bytes)?.GameName);

        byte[] written;
        using (var session = Open(bytes))
        {
            Assert.True(session.Serialize().Span.SequenceEqual(bytes));
            Assert.Equal(["Bayleef", "Cyndaquil", "Heracross", "Noctowl", "Totodile"], Enumerable.Range(0, 5).Select(i => session.ReadEntity(-1, i).SpeciesName));
            Assert.Equal(55, session.Snapshot.Slots.Count(slot => slot is { Box: >= 0, Species: > 0 }));
            Assert.Equal([451, 442, 445], new[] { 3, 14, 12 }.Select(n => BinaryPrimitives.ReadUInt16LittleEndian(Stored(bytes, 2, n - 1).AsSpan(0x20))));
            Assert.Equal(["Staraptor", "Torterra", "Infernape"], new[] { 3, 14, 12 }.Select(n => session.ReadEntity(2, n - 1).SpeciesName));
            session.ApplyEdit(-1, 3, new EntityEdit(Nickname: "Owl"));
            session.ApplyEdit(2, 7, new EntityEdit(Nickname: "Blaze"));
            written = session.Serialize().ToArray();
        }
        Assert.Null(new SaveEngine().CheckWriteSafety(bytes, written, null));
        Assert.Equal(SaveFormat.CrystalAdvanceRedux, SaveParser.HackRoute(written));
        var party = FireRedHackFormat.ReadBlock(written, FireRedHackFormat.LiveSectors(written), 1, FireRedHackFormat.SaveBlock1Size);
        Assert.Equal(163, BinaryPrimitives.ReadUInt16LittleEndian(party.AsSpan(0x38 + 300 + 0x1C))); // Hoothoot's id stays
        Assert.Equal(6, BinaryPrimitives.ReadUInt16LittleEndian(Stored(written, 2, 7).AsSpan(0x1C)));
        using var reopened = Open(written);
        Assert.Equal(("Owl", "Blaze"), (reopened.ReadEntity(-1, 3).Nickname, reopened.ReadEntity(2, 7).Nickname));
    }

    private static byte[] Stored(byte[] save, int box, int slot) =>
        FireRedHackFormat.ReadBlock(save, FireRedHackFormat.LiveSectors(save), 5, FireRedHackFormat.StorageSize).AsSpan(4 + (box * 30 + slot) * 80, 80).ToArray();

    /// <summary>The same save earlier in the game: an empty PC, then an empty party, then renamed
    /// boxes. Nothing may hand it to Radical Red, whose 58-byte records would wreck its PC.</summary>
    [Fact]
    public void ExpandedCrystalAdvanceReduxIsRecognisedWithAnEmptyPc()
    {
        if (Sample(Crystal) is not { } bytes) return;
        var live = FireRedHackFormat.LiveSectors(bytes);
        var windows = FireRedHackFormat.Windows(FireRedHackGame.CrystalAdvanceReduxExpanded);
        byte[] With(byte[] source, int firstId, int at, byte[] value)
        {
            var data = source.ToArray();
            var size = firstId == 1 ? FireRedHackFormat.SaveBlock1Size : FireRedHackFormat.StorageSize;
            var block = FireRedHackFormat.ReadBlock(data, live, firstId, size);
            value.CopyTo(block, at);
            FireRedHackFormat.WriteBlock(data, live, firstId, block);
            foreach (var id in FireRedHackFormat.SectorsOf(firstId, at, value.Length))
                FireRedHackFormat.WriteChecksum(data, live[id], windows[id]);
            return data;
        }

        var noPc = With(bytes, 5, 4, new byte[14 * 30 * 80]);
        var noParty = With(noPc, 1, 0x34, new byte[4 + 600]);
        var renamed = With(noPc, 5, FireRedHackFormat.BoxNamesOffset, Enumerable.Repeat((byte)0xBB, 14 * 9).ToArray());
        var noKeyItems = With(noPc, 1, 0x3B8, new byte[120]);
        foreach (var (label, variant) in new[] { ("empty PC", noPc), ("empty party", noParty), ("renamed boxes", renamed), ("no key item", noKeyItems) })
        {
            Assert.False(SaveParser.IsPokemonRadicalRed(variant), label);
            Assert.Equal(SaveFormat.CrystalAdvanceRedux, SaveParser.HackRoute(variant));
        }
    }
}
