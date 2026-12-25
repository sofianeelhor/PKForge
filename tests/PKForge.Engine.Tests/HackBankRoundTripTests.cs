using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine.OriginHeartGold;
using PKForge.Engine.SoulGold;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;
using Xunit.Abstractions;
using static PKForge.Engine.SoulGold.SoulGoldFormat;

namespace PKForge.Engine.Tests;

/// <summary>
/// ROM hack Pokémon in the Bank. An export must name its own format, or nothing can read it again.
/// Every Pokémon of the real saves (gitignored; skipped when absent) goes to the Bank, looks the
/// same there, and comes home byte for byte.
/// </summary>
public sealed class HackBankRoundTripTests(ITestOutputHelper output) : IDisposable
{
    private const string SoulGold12 = "boxes-empty/soulgold-1.2.srm";
    private const string SoulGoldOld = "romhacks/soulgold.sav";
    private const string Batch = "romhacks/batch-2026-11-12/";
    private const string Crystal = Batch + "romhack/romhack saves/Pokemon - Crystal Advance - Redux.sav";
    private const string Quetzal9 = "romhacks/quetzal-9.1.sav";
    private const string QuetzalArchive = "romhacks/quetzal-bills.sav";
    private const string Origin = "romhacks/batch-2026-11-12/loose/Pokemon - Origin HeartGold Version.sav";

    private readonly string _root = Directory.CreateTempSubdirectory("pkforge-hackbank-").FullName;
    private readonly SaveEngine _engine = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    public static TheoryData<string, string> Saves => new()
    {
        { SoulGold12, "PK3SG" }, { SoulGoldOld, "PK3SG" }, { Origin, "PK4OHG" },
        { "romhacks/emerald-seaglass.sav", "PK3EX" }, { "romhacks/lazarus.sav", "PK3EX" }, { "romhacks/lazarus-pokedex.srm", "PK3EX" },
        { Batch + "mgba/mGBA Romhack Saves/Pokemon - Emerald Seaglass.srm", "PK3EX" },
        { Batch + "mgba/mGBA Romhack Saves/Pokemon - Lazarus.srm", "PK3EX" },
        { Batch + "mgba/mGBA Romhack Saves/Pokemon - Lucid.srm", "PK3EX" },
        { Batch + "romhack/romhack saves/Pokemon - Emerald Ex.sav", "PK3EX" },
        { "romhacks/emerald-enhanced.sav", "PK3EE" }, { Batch + "romhack/romhack saves/Pokemon - Emerald Enhanced.sav", "PK3EE" },
        { "romhacks/heart-and-soul.sav", "PK3HNS" }, { Batch + "romhack/romhack saves/Pokemon - Heart and Soul.sav", "PK3HNS" },
        { Batch + "mgba/mGBA Romhack Saves/Pokemon - Team Rocket Edition.srm", "PK3TR" },
        { Batch + "romhack/romhack saves/Pokemon - Black Pearl Emerald.sav", "PK3BP" },
        { Batch + "saves/saves/Pokemon - Fire Emerald.sav", "PK3FE" },
        { Batch + "loose/Pokemon Fire Red Extended 3.5.3.sav", "PK3FX" },
        { Crystal, "PK3CA" }, { "reports/crystal-advance-redux-late.sav", "PK3CA" },
        { Batch + "saves/saves/Pokemon - Emerald Exceeded.sav", "PK3XC" }, { Batch + "saves/saves/Pokemon - Exceeded.sav", "PK3XC" },
        { Batch + "saves/saves/Pokemon - Elite Redux.sav", "PK3ER" },
        { Quetzal9, "PK3QZ" }, { QuetzalArchive, "PK3QZ" }, { "issues/quetzal-pc/PokemonQuetzalEnglishAlpha9v1.srm", "PK3QZ" },
        { Batch + "loose/PokemonQuetzalEnglishAlpha9v0.sav", "PK3QZ" }, { Batch + "loose/PokemonQuetzalSpanishAlpha9v0.sav", "PK3QZ" },
        { "reports/quetzal-9.1-permanent-megas.sav", "PK3QZ" },
    };

    private static byte[]? Sample(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", file);
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    // A damaged record shows as "?" and never moves. Species 0 alone isn't one: Emerald Enhanced names some that PKForge can't number.
    private static List<SlotSummary> Occupied(ISaveEngineSession session) => [.. session.Snapshot.Slots.Where(s => s is { Species: not null } and not { Species: 0, Nickname: "?" })];

    private static (int Box, int Slot) Empty(ISaveEngineSession session) =>
        session.Snapshot.Slots.Where(s => s is { Box: >= 0, Species: null }).Select(s => (s.Box, s.Slot)).First();

    /// <summary>Everything the app shows that a boxed Pokémon keeps (a party one also has stats and a status).</summary>
    private static string Show(EntityDetail mon) =>
        $"{mon.Species}-{mon.Form} {mon.Nickname} {mon.Level} {mon.Nature} {mon.Ability} {mon.HeldItem} {mon.Move1}/{mon.Move2}/{mon.Move3}/{mon.Move4} " +
        $"{string.Join('/', mon.IVs)} {string.Join('/', mon.EVs)} {mon.IsShiny} {mon.Ball} {mon.OriginalTrainer} {mon.Friendship} {mon.Gender}";

    private static byte[] Stored(PKM pk)
    {
        var data = new byte[pk.SIZE_STORED];
        pk.WriteDecryptedDataStored(data);
        return data;
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void EveryPokemonGoesToTheBankAndComesHomeUnchanged(string file, string format)
    {
        if (Sample(file) is not { } bytes) return;
        using var game = _engine.OpenSession(bytes, "my save");
        var bank = new FileBankService(_root);
        var mons = Occupied(game);
        Assert.NotEmpty(mons);
        foreach (var slot in mons)
        {
            var export = game.ExportSlot(slot.Box, slot.Slot);
            Assert.Equal(format, export.Format);
            Assert.True(BankArchive.IsPkFileName(export.FileName), export.FileName);
            Assert.Equal(format, EntityBytes.Normalize(export.FileName));

            var info = _engine.TryDescribeEntity(export.Data, "my save", export.Format);
            Assert.NotNull(info);
            var detail = game.ReadEntity(slot.Box, slot.Slot);
            Assert.Equal((slot.Species, slot.Form, slot.IsShiny, detail.Level), (info.Species, info.Form, info.Shiny, info.Level));
            Assert.Equal(slot.HeldItem, info.HeldItem);

            var entry = bank.Add(export.Data, info);
            var stored = bank.GetData(entry.Id);
            Assert.NotNull(EntityBytes.StoredFacts(entry, stored));
            Assert.Equal(slot.IsEgg, EntityBytes.StoredFacts(entry, stored)!.Value.IsEgg);
            Assert.NotEqual("", ParkSourceReader.Soul(stored, info.Format));

            using (var shown = _engine.OpenEntitySession(stored, "it", info.Format))
            {
                Assert.NotNull(shown);
                Assert.Equal(Show(detail), Show(shown.ReadEntity(0, 0)));
                Assert.Equal(stored, shown.ExportSlot(0, 0).Data);
            }

            using var home = _engine.OpenSession(bytes, "my save");
            var (box, at) = Empty(home);
            var count = mons.Count + 1;
            if (format == "PK3QZ" && slot.Box == -1) // a party record of its own goes back to the party
            {
                (box, at) = (-1, mons.Count(m => m.Box == -1));
                if (at == 6) { home.ReleaseSlot(-1, --at); count--; }
            }
            Assert.True(home.ImportSlot(box, at, stored, info.Format));
            using var reopened = _engine.OpenSession(home.Serialize().ToArray(), "my save");
            Assert.Equal(Show(detail), Show(reopened.ReadEntity(box, at)));
            Assert.Equal(stored, reopened.ExportSlot(box, at).Data);
            Assert.Equal(count, Occupied(reopened).Count);
        }
        output.WriteLine($"{file}: {mons.Count}");
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void EveryPokemonReachesAnOfficialGameAsWhatItIs(string file, string format)
    {
        if (Sample(file) is not { } bytes) return;
        using var game = _engine.OpenSession(bytes, "my save");
        foreach (var slot in Occupied(game))
        {
            var export = game.ExportSlot(slot.Box, slot.Slot);
            var detail = game.ReadEntity(slot.Box, slot.Slot);
            using var violet = new SaveEngineSession(BlankSaveFile.Get(GameVersion.VL, "Sof", LanguageID.English), null);
            var landed = violet.ImportSlotWithReport(0, 0, export.Data, out var refusal, format);
            var told = TransferCompatibility.ExplainRefusal(export.Data, "It", violet.Snapshot.Format, 9, "Violet", format);
            output.WriteLine($"{detail.SpeciesName}-{slot.Form} ({slot.Nickname}): {(landed is null ? refusal : string.Join(" | ", landed.Warnings))}");
            Assert.Equal(landed is null, told is not null);
            if (landed is null) continue;
            var pk = violet.GetEntity(0, 0);
            var notes = HackEntity.For(export.Data, format, violet.SaveFile, out _)!.Notes;
            if (notes.Count > 0) output.WriteLine($"    {string.Join(" | ", notes)}");
            bool Untold(string what) => notes.Any(line => line.Contains($"PKForge can't {what}"));
            Assert.Equal((detail.Species, detail.IsShiny, detail.Nature), (pk.Species, pk.IsShiny, (int)pk.Nature));
            if (!Untold("tell its level")) Assert.Equal(detail.Level, pk.CurrentLevel);
            if (detail.OriginalTrainer.Length > 0) Assert.Equal(detail.OriginalTrainer, pk.OriginalTrainerName);
            Assert.NotEqual("", pk.OriginalTrainerName);
            // Gender ratios of Fire Red Extended, and of Crystal Advance's own species, are in the ROM: the official ones decide.
            if (format is not ("PK3FX" or "PK3CA") || detail.Gender != 2) Assert.Equal(detail.Gender, pk.Gender);
            Assert.True(pk.ChecksumValid);
            if (Untold("read its IVs")) continue;
            Assert.Equal(detail.IVs, [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE]);
            Assert.Equal(detail.EVs, [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE]);
        }
    }

    // ── Soul Gold's two record sizes ──

    private static SoulGoldMon Old(int species = (int)Species.Gengar)
    {
        var data = SoulGoldData.Instance;
        var mon = new SoulGoldMon(new byte[BoxMonSizeV19], 0, false, StorageEra.LegacyV19, data)
        {
            Pid = 0x1234_5678, Otid = 0xD431_3039, Species = species, Nickname = "Casper", OriginalTrainerName = "Sof",
            HeldItem = 484, Ball = 9, Experience = SoulGoldData.ExperienceAtLevel(data.GrowthRate(species), 42), Friendship = 123,
            AbilitySlot = 2, PpBonuses = 0b11_10_01_00, Ivs = [31, 30, 29, 28, 27, 26], Evs = [4, 8, 12, 252, 16, 20],
            OtGender = 1, Nature = (int)Nature.Timid, IsShiny = true,
        };
        mon.MarkOccupied();
        mon.Moves = [247, 188, 95, 94];
        // Hyper Training in HP, Defense and Special Defense, the Defense and Sp. Def bits above a PP.
        var secure = mon.Buffer.AsSpan(0x20);
        secure[0x13] |= 0x40;
        secure[0x14] |= 0x80;
        secure[0x17] |= 0x80;
        secure[0x25] = 77; // met location
        BinaryPrimitives.WriteUInt16LittleEndian(secure[0x26..], 15 | 4 << 7 | 1 << 11);
        return mon;
    }

    private static string Fields(SoulGoldMon m) =>
        $"{m.Pid} {m.Otid} {m.Species} {m.Nickname} {m.OriginalTrainerName} {m.HeldItem} {m.Ball} {m.Experience} {m.Friendship} {m.AbilitySlot} {m.PpBonuses} " +
        $"{string.Join('/', m.Ivs)} {string.Join('/', m.Evs)} {m.OtGender} {m.Nature} {m.IsShiny} {string.Join('/', m.Moves)} {string.Join('/', m.HyperTrained)} " +
        $"{m.MetLevel} {m.MetLocation} {m.IsEggFlag} {m.TeraType}";

    [Fact]
    public void AnOlderRecordEntersA12SaveWithEveryField()
    {
        var old = Old();
        Assert.Equal([true, false, true, false, true, false], old.HyperTrained);
        var updated = new SoulGoldMon(SoulGoldEntity.ToBx21(old.Buffer), 0, false, StorageEra.Bx21, SoulGoldData.Instance);
        Assert.Equal(Fields(old), Fields(updated));

        using var latest = SoulGoldEntity.Instance.Host(updated.Buffer, "1.2")!;
        Assert.True(latest.ImportSlot(1, 0, old.Buffer, "PK3SG"));
        Assert.Equal(updated.Buffer, latest.ExportSlot(1, 0).Data);

        // The other way the older game may not know the species, move or item: refused, with the way out.
        using var older = SoulGoldEntity.Instance.Host(old.Buffer, "1.1")!;
        Assert.False(older.ImportSlot(1, 0, updated.Buffer, "PK3SG"));
        Assert.Contains("version 1.2", TransferCompatibility.ExplainRefusal(updated.Buffer, "Casper", older.Snapshot.Format, 3, "Soul Gold", "PK3SG"));
        Assert.Null(TransferCompatibility.ExplainRefusal(old.Buffer, "Casper", older.Snapshot.Format, 3, "Soul Gold", "PK3SG"));
    }

    [Fact]
    public void ThePreviewSaysWhatHappensToTheRecord()
    {
        var old = Old();
        var preview = new TransferPreviewService(null);
        string Told(byte[] host, int box)
        {
            using var game = SoulGoldEntity.Instance.Host(host, "Soul Gold")!;
            return Assert.Single(preview.Preview(game, box, 0, old.Buffer, "PK3SG")!.Changes);
        }
        Assert.Equal("It goes back into its own game exactly as it was stored.", Told(old.Buffer, 1));
        Assert.Equal("It goes back into its own game exactly as it was stored.", Told(old.Buffer, -1));
        Assert.Equal("It is updated the way the game updates its own boxes.", Told(SoulGoldEntity.ToBx21(old.Buffer), 1));
    }

    [Fact]
    public void EveryOlderPokemonIsUpdatedWhole()
    {
        if (Sample(SoulGoldOld) is not { } bytes || Sample(SoulGold12) is not { } latest) return;
        using var old = _engine.OpenSession(bytes, "1.1");
        foreach (var slot in Occupied(old))
        {
            var export = old.ExportSlot(slot.Box, slot.Slot);
            using var target = _engine.OpenSession(latest, "1.2");
            var (box, at) = Empty(target);
            Assert.True(target.ImportSlot(box, at, export.Data, export.Format));
            using var reopened = _engine.OpenSession(target.Serialize().ToArray(), "1.2");
            Assert.Equal(Show(old.ReadEntity(slot.Box, slot.Slot)), Show(reopened.ReadEntity(box, at)));
        }
    }

    [Fact]
    public void AShinyStaysOneWhateverTheSavesOdds()
    {
        // A PID that is shiny under the playtest odds (512) and not under the release ones (256).
        var data = SoulGoldData.Instance;
        var mon = new SoulGoldMon(new byte[BoxMonSizeV19], 0, false, StorageEra.LegacyV19, data) { Pid = 300, Otid = 0, Species = 25, Nickname = "Pika" };
        mon.MarkOccupied();
        Assert.False(mon.IsShiny);
        var playtest = SoulGoldEntity.ForOdds(mon.Buffer, StorageEra.LegacyV19, ReleaseShinyOdds, LegacyShinyOdds);
        Assert.False(new SoulGoldMon(playtest, 0, false, StorageEra.LegacyV19, data, LegacyShinyOdds).IsShiny);
        Assert.NotEqual(mon.Buffer, playtest);
        Assert.Equal(mon.Buffer, SoulGoldEntity.ForOdds(playtest, StorageEra.LegacyV19, LegacyShinyOdds, ReleaseShinyOdds));
    }

    [Fact]
    public void ASoulGoldPokemonIsReadWholeByAnOfficialGame()
    {
        var old = Old();
        using var violet = new SaveEngineSession(BlankSaveFile.Get(GameVersion.VL, "Sof", LanguageID.English), null);
        Assert.True(violet.ImportSlotWithReport(0, 0, old.Buffer, out var refusal, "PK3SG") is not null, refusal);
        var pk = Assert.IsType<PK9>(violet.GetEntity(0, 0));
        Assert.Equal(((ushort)Species.Gengar, 42, "Casper", "Sof", true), (pk.Species, pk.CurrentLevel, pk.Nickname, pk.OriginalTrainerName, pk.IsShiny));
        Assert.Equal([247, 188, 95, 94], new int[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 });
        Assert.Equal([0, 1, 2, 3], new[] { pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps });
        Assert.Equal((true, false, true, false, true, false), (pk.HT_HP, pk.HT_ATK, pk.HT_DEF, pk.HT_SPA, pk.HT_SPD, pk.HT_SPE));
        Assert.Equal((31, 30, 29, 28, 27, 26), (pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE));
        Assert.Equal(Nature.Timid, pk.Nature);
    }

    [Fact]
    public void OtherGamesPokemonAreRefusedWithTheReason()
    {
        using var soulGold = SoulGoldEntity.Instance.Host(Old().Buffer, "Soul Gold")!;
        var pikachu = new PK3 { Species = 25, PID = 1, CurrentLevel = 5 };
        pikachu.RefreshChecksum();
        var data = Stored(pikachu);
        Assert.False(soulGold.ImportSlot(1, 0, data, "PK3"));
        Assert.Equal("Pika can't go to Soul Gold. PKForge can only bring Soul Gold's own Pokémon into that game.",
            TransferCompatibility.ExplainRefusal(data, "Pika", soulGold.Snapshot.Format, 3, "Soul Gold", "PK3"));
        Assert.Equal("Pika is not a readable Pokémon file.",
            TransferCompatibility.ExplainRefusal(new byte[BoxMonSizeV19], "Pika", "Gen3", 3, "Emerald", "PK3SG"));
    }

    [Theory]
    [InlineData(GameVersion.VL)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.UM)]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.E)]
    public void EverySpeciesAndFormLandsAsOneTheGameHas(GameVersion version)
    {
        var data = SoulGoldData.Instance;
        var landed = 0;
        for (var id = 1; id <= data.MaxSpecies; id++)
        {
            if (!data.IsKnownSpecies(id) || data.NationalIdOf(id) <= 0) continue;
            using var game = new SaveEngineSession(BlankSaveFile.Get(version, "Sof", LanguageID.English), null);
            if (game.ImportSlotWithReport(0, 0, Old(id).Buffer, out var refusal, "PK3SG") is not { } done) { Assert.NotNull(refusal); continue; }
            var pk = game.GetEntity(0, 0);
            Assert.Equal(data.NationalIdOf(id), pk.Species);
            Assert.True(game.SaveFile.Personal.IsPresentInGame(pk.Species, pk.Form) || pk.Format == 3, $"{id} {data.SpeciesName(id)}-{pk.Form} [{data.FormLabel(id)}]");
            if (data.FormOf(id) is var (form, _) && pk.Form != form && pk.Format > 3 && pk.Species != (int)Species.Unown)
            {
                // Said either by the reading or by the conversion, never silent.
                var told = HackEntity.For(Old(id).Buffer, "PK3SG", game.SaveFile, out _)!.Notes.Concat(done.Warnings);
                Assert.True(told.Any(line => line.Contains("form", StringComparison.OrdinalIgnoreCase)), $"{id} {data.SpeciesName(id)} [{data.FormLabel(id)}] {form} -> {pk.Form}");
            }
            landed++;
        }
        output.WriteLine($"{version}: {landed}");
        Assert.True(landed > 200);
    }

    [Theory]
    [InlineData(961, (int)Species.Vulpix, 1, 0)]
    [InlineData(1108, (int)Species.Genesect, 1, 0)]
    [InlineData(1165, (int)Species.Zygarde, 2, 0)]
    [InlineData(1205, (int)Species.Minior, 13, 0)]
    [InlineData(1207, (int)Species.Necrozma, 1, 0)]
    [InlineData(1243, (int)Species.Alcremie, 8, 1)] // Berry Sweet, Rainbow Swirl
    [InlineData(1310, (int)Species.Maushold, 1, 0)]
    [InlineData(1435, (int)Species.Lugia, 0, 0)] // Shadow Lugia exists only there
    public void FormsAreReadFromTheGamesOwnIds(int id, int national, int form, int sweet)
    {
        Assert.Equal(national, SoulGoldData.Instance.NationalIdOf(id));
        var found = SoulGoldData.Instance.FormOf(id);
        Assert.Equal((form, sweet), (found.Form, found.Traits.FormArgument));
        var info = _engine.TryDescribeEntity(Old(id).Buffer, "x", "PK3SG")!;
        Assert.Equal((national, form), (info.Species, info.Form));
    }

    // ── The daycare and the Pokéwalker keep the record ──

    [Fact]
    public void GrowingKeepsTheGamesOwnRecord()
    {
        var record = Old().Buffer;
        Assert.Equal(new ParkDaycareRules(true, false), ParkDaycareService.RulesFor(record, "PK3SG"));
        var grown = ParkDaycareService.GrowBytes(record, "PK3SG", 10_000)!.Value;
        Assert.True(grown.Growth.LevelAfter > 42);
        Assert.Equal(grown.Growth.LevelAfter, _engine.TryDescribeEntity(grown.Data, "x", "PK3SG")!.Level);
        Assert.Equal(record.Length, grown.Data.Length);
        Assert.False(ParkDaycareService.CanBreed(record, "PK3SG", record, "PK3SG"));
        Assert.Null(ParkDaycareService.MakeEgg(record, "PK3SG", record, "PK3SG", out _));

        if (Sample(Origin) is not { } bytes) return;
        using var game = _engine.OpenSession(bytes, "Origin");
        var boxed = Occupied(game).First(s => s.Box >= 0 && !s.IsEgg);
        var export = game.ExportSlot(boxed.Box, boxed.Slot);
        var longer = ParkDaycareService.GrowBytes(export.Data, export.Format, 10_000)!.Value;
        var (box, at) = Empty(game);
        Assert.True(game.ImportSlot(box, at, longer.Data, export.Format));
        Assert.Equal(longer.Growth.LevelAfter, game.ReadEntity(box, at).Level);
    }

    // ── Origin HeartGold's entries already filed as PK4 ──

    [Fact]
    public void OriginHeartGoldEntriesFiledAsPk4GetTheirLabelBack()
    {
        if (Sample(Origin) is not { } bytes) return;
        using var game = _engine.OpenSession(bytes, "Origin");
        var expected = new Dictionary<Guid, int>();
        var bank = new FileBankService(_root);
        foreach (var slot in Occupied(game))
        {
            var export = game.ExportSlot(slot.Box, slot.Slot);
            var asPk4 = _engine.TryDescribeEntity(export.Data, "Origin", "PK4")!; // what 3.2.1 recorded
            expected[bank.Add(export.Data, asPk4).Id] = slot.Species!.Value;
        }
        var retail = new PK4 { Species = (ushort)Species.Gastly, PID = 5, Ability = (int)Ability.Levitate, CurrentLevel = 20, OriginalTrainerName = "Sof" };
        retail.RefreshChecksum();
        var own = bank.Add(Stored(retail), _engine.TryDescribeEntity(Stored(retail), "HeartGold", "PK4")!);

        EntityBytes.MigrateBank(bank);
        var after = bank.GetAll().ToDictionary(e => e.Id);
        Assert.Equal("PK4", after[own.Id].Info.Format);
        output.WriteLine(string.Join('\n', expected.Keys.Where(id => after[id].Info.Format != "PK4OHG").Select(id => after[id].Info.Nickname)));
        Assert.All(expected, e => Assert.Equal(("PK4OHG", e.Value), (after[e.Key].Info.Format, after[e.Key].Info.Species)));
    }
}
