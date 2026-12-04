using System.Buffers.Binary;
using PKForge.Domain;
using PKForge.Engine;
using PKForge.Engine.Expansion;
using PKForge.Engine.SoulGold;
using Xunit;
using static PKForge.Engine.SoulGold.SoulGoldFormat;

namespace PKForge.Engine.Tests;

/// <summary>
/// Shininess as the expansion family decides it: <c>(GET_SHINY_VALUE &lt; odds) ^ shinyModifier</c>
/// (src/pokemon.c, MON_DATA_IS_SHINY, every pokeemerald-expansion release 1.8.0-1.17.2 and Soul
/// Gold 1.2.1). The modifier is bit 14 of the header u16 at 0x1E (byte 0x1F, mask 0x40). A shiny
/// the game rolled with boosted odds or the shiny charm keeps its PID and carries the modifier,
/// so a PID-only reader shows it as normal. The same header byte 0x12 / 0x14 holds the nature
/// modifier: the nature is <c>(PID % 25) ^ hiddenNatureModifier</c>.
/// Ground truth: real saves (kept out of the repository).
/// </summary>
public sealed class HackShinyRuleTests
{
    private static byte[]? Local(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        if (directory is null) return null;
        var path = Path.Combine([directory.FullName, ".local-testdata", .. parts]);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static uint ShinyValue(uint pid, uint otid) =>
        (pid >> 16) ^ (pid & 0xFFFF) ^ (otid >> 16) ^ (otid & 0xFFFF);

    private static byte[] Header(ExpansionEngineSession session, int box, int slot) =>
        session.SlotImages().Single(image => image.Slot == new SlotRef(box, slot)).Bytes[..0x20];

    private static void AssertSameApartFromShininess(EntityDetail before, EntityDetail after, bool shiny)
    {
        Assert.Equal(shiny, after.IsShiny);
        Assert.Equal(before with { IsShiny = shiny, IVs = Array.Empty<int>(), EVs = Array.Empty<int>(), Types = null, Stats = null, MoveNames = null },
            after with { IVs = Array.Empty<int>(), EVs = Array.Empty<int>(), Types = null, Stats = null, MoveNames = null });
        Assert.Equal(before.IVs, after.IVs);
        Assert.Equal(before.EVs, after.EVs);
        Assert.Equal(before.Stats, after.Stats);
    }

    // ── pokeemerald-expansion (Lazarus) ──

    [Fact]
    public void LazarusFlagShiniesReadAsShinyEverywhere()
    {
        var bytes = Local("romhacks", "lazarus.sav");
        if (bytes is null) return;
        using var session = (ExpansionEngineSession)new SaveEngine().OpenSession(bytes);

        // Box 1 slot 13: shinyModifier set, PID not shiny on its own (shiny value 145).
        var header = Header(session, 0, 12);
        Assert.Equal(0x40, header[0x1F] & 0x40);
        var rng = session.GetRngInfo(0, 12);
        Assert.Equal(145u, ShinyValue(rng.Pid, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4))));
        Assert.True(rng.Shiny);
        Assert.True(session.ReadEntity(0, 12).IsShiny);
        Assert.True(session.Snapshot.Slots.Single(s => s.Box == 0 && s.Slot == 12).IsShiny);
        Assert.True(new SaveEngine().Open(bytes).Slots.Single(s => s.Box == 0 && s.Slot == 12).IsShiny);

        // Box 1 slot 17: no modifier, shiny value 125, not shiny.
        Assert.False(session.ReadEntity(0, 16).IsShiny);
    }

    [Fact]
    public void LazarusPokedexKeepsPidShiniesAndAddsFlagShinies()
    {
        var bytes = Local("romhacks", "lazarus-pokedex.srm");
        if (bytes is null) return;
        using var session = new SaveEngine().OpenSession(bytes);
        var shiny = session.Snapshot.Slots.Where(s => s.Species is not null && s.IsShiny)
            .Select(s => (s.Box, s.Slot)).OrderBy(s => s).ToArray();
        // PID shinies (party 4, box 14 slots 16/23/24) plus the two flag shinies (9-18, 14-1).
        Assert.Equal([(-1, 3), (8, 17), (13, 0), (13, 15), (13, 22), (13, 23)], shiny);
    }

    [Fact]
    public void LazarusMintedNaturesMatchTheStoredStats()
    {
        var bytes = Local("romhacks", "lazarus-pokedex.srm");
        if (bytes is null) return;
        using var session = new SaveEngine().OpenSession(bytes);
        // Party 2: PID nature Sassy (23), modifier 20 → Adamant (3). Party 5: Lonely (1), modifier 14 → Modest (15).
        Assert.Equal(3, session.ReadEntity(-1, 1).Nature);
        Assert.Equal(15, session.ReadEntity(-1, 4).Nature);
        Assert.Equal(3, session.GetRngInfo(-1, 1).Nature);
    }

    [Fact]
    public void ExpansionShinyToggleWritesOnlyTheModifier()
    {
        var bytes = Local("romhacks", "lazarus.sav");
        if (bytes is null) return;
        var engine = new SaveEngine();

        // Clear the flag shiny: the PID, nature and gender stay, only bit 6 of byte 0x1F moves.
        byte[] cleared;
        using (var session = (ExpansionEngineSession)engine.OpenSession(bytes))
        {
            var before = session.ReadEntity(0, 12);
            var pid = session.GetRngInfo(0, 12).Pid;
            var header = Header(session, 0, 12);
            session.ApplyEdit(0, 12, new EntityEdit(IsShiny: false));
            var after = session.ReadEntity(0, 12);
            Assert.False(after.IsShiny);
            Assert.Equal(pid, session.GetRngInfo(0, 12).Pid);
            AssertSameApartFromShininess(before, after, false);
            var expected = header.ToArray();
            expected[0x1F] &= 0xBF;
            Assert.Equal(expected, Header(session, 0, 12));
            cleared = session.Serialize().ToArray();
        }
        Assert.True(engine.Validate(cleared));
        Assert.Null(engine.CheckWriteSafety(bytes, cleared, null));

        // Reopened: still normal; set it back and the save returns to its original bytes.
        byte[] restored;
        using (var session = (ExpansionEngineSession)engine.OpenSession(cleared))
        {
            Assert.False(session.ReadEntity(0, 12).IsShiny);
            session.ApplyEdit(0, 12, new EntityEdit(IsShiny: true));
            restored = session.Serialize().ToArray();
        }
        using (var session = (ExpansionEngineSession)engine.OpenSession(restored))
        {
            Assert.True(session.ReadEntity(0, 12).IsShiny);
            using var original = new ExpansionEngineSession(bytes, null);
            Assert.Equal(Header(original, 0, 12), Header(session, 0, 12));
        }

        // A normal mon made shiny keeps its PID, nature, gender, IVs and moves.
        using (var session = (ExpansionEngineSession)engine.OpenSession(bytes))
        {
            var before = session.ReadEntity(0, 16);
            var pid = session.GetRngInfo(0, 16).Pid;
            Assert.False(before.IsShiny);
            session.ApplyEdit(0, 16, new EntityEdit(IsShiny: true));
            AssertSameApartFromShininess(before, session.ReadEntity(0, 16), true);
            Assert.Equal(pid, session.GetRngInfo(0, 16).Pid);
            using var reopened = engine.OpenSession(session.Serialize());
            Assert.True(reopened.ReadEntity(0, 16).IsShiny);
        }
    }

    [Fact]
    public void ExpansionNatureRerollKeepsAFlagShinyShiny()
    {
        var bytes = Local("romhacks", "lazarus.sav");
        if (bytes is null) return;
        using var session = new SaveEngine().OpenSession(bytes);
        var before = session.ReadEntity(0, 12);
        var nature = (before.Nature + 7) % 25;
        Assert.True(session.RerollNatureKeepShiny(0, 12, nature));
        var after = session.ReadEntity(0, 12);
        Assert.Equal(nature, after.Nature);
        Assert.True(after.IsShiny);
        Assert.Equal(before.Gender, after.Gender);
        Assert.Equal(before.IVs, after.IVs);
        Assert.Equal(before.Move1, after.Move1);
    }

    [Theory]
    [InlineData("romhacks", "lazarus.sav")]
    [InlineData("romhacks", "lazarus-pokedex.srm")]
    [InlineData("romhacks", "soulgold.sav")]
    [InlineData("romhacks", "heart-and-soul.sav")]
    [InlineData("romhacks", "emerald-seaglass.sav")]
    public void UntouchedSaveStaysByteIdentical(string folder, string file)
    {
        var bytes = Local(folder, file);
        if (bytes is null) return;
        using var session = new SaveEngine().OpenSession(bytes);
        _ = session.Snapshot.Slots.Count(s => s.IsShiny);
        for (var slot = 0; slot < 6; slot++)
        {
            var detail = session.ReadEntity(-1, slot);
            _ = session.GetRngInfo(-1, slot);
            // Re-applying what is shown changes nothing.
            if (!detail.IsEmpty)
                session.ApplyEdit(-1, slot, new EntityEdit(IsShiny: detail.IsShiny, Nature: detail.Nature));
        }
        Assert.Equal(bytes, session.Serialize().ToArray());
    }

    // ── Soul Gold ──

    [Fact]
    public void SoulGoldShinyRuleIsPidUnderTheSaveOddsXorTheModifier()
    {
        // A synthetic box record: PID 0 and OT id 300 give a shiny value of 300, between the
        // release odds (256) and the legacy playtest odds (512).
        var record = new byte[BoxMonSizeV19];
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(4), 300);
        var release = new SoulGoldMon(record, 0, false, StorageEra.LegacyV19, SoulGoldData.Instance, ReleaseShinyOdds);
        var legacy = new SoulGoldMon(record, 0, false, StorageEra.LegacyV19, SoulGoldData.Instance, LegacyShinyOdds);
        Assert.False(release.IsShiny);
        Assert.True(legacy.IsShiny);

        // hpLost bit 6 (byte 0x1E) is not the modifier.
        record[0x1E] = 0x40;
        Assert.False(release.IsShiny);
        record[0x1E] = 0;

        // Setting shiny under the release odds writes the modifier (byte 0x1F bit 6) only.
        release.IsShiny = true;
        Assert.Equal(0x40, record[0x1F]);
        Assert.True(release.IsShiny);
        Assert.False(legacy.IsShiny); // 300 < 512 and the modifier flips it back, as in the game
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(record));
        release.IsShiny = false;
        Assert.Equal(0, record[0x1F]);
    }

    [Fact]
    public void SoulGoldSampleUsesTheReleaseOdds()
    {
        var bytes = Local("romhacks", "soulgold.sav");
        if (bytes is null) return;
        var data = SramPadding.Trim(RetroArchSaveContainer.Decode(bytes));
        var slot = NewestSlot(data.AsSpan(0, FileSize))!;
        Assert.Equal(ReleaseShinyOdds, SoulGoldEngineSession.ShinyOddsOf(ReadSaveBlock1(data, slot)));
    }

    [Fact]
    public void SoulGoldShinyToggleRoundTripsThroughTheSave()
    {
        var bytes = Local("romhacks", "soulgold.sav");
        if (bytes is null) return;
        var engine = new SaveEngine();
        foreach (var (box, slot) in new[] { (-1, 0), (0, 3) })
        {
            byte[] shiny;
            using (var session = (SoulGoldEngineSession)engine.OpenSession(bytes))
            {
                var before = session.ReadEntity(box, slot);
                var image = session.SlotImages().Single(i => i.Slot == new SlotRef(box, slot)).Bytes;
                Assert.False(before.IsShiny);
                session.ApplyEdit(box, slot, new EntityEdit(IsShiny: true));
                AssertSameApartFromShininess(before, session.ReadEntity(box, slot), true);
                var expected = image.ToArray();
                expected[0x1F] |= 0x40; // the modifier; hpLost at 0x1E and the PID are untouched
                Assert.Equal(expected, session.SlotImages().Single(i => i.Slot == new SlotRef(box, slot)).Bytes);
                shiny = session.Serialize().ToArray();
            }
            Assert.Null(engine.CheckWriteSafety(bytes, shiny, null));
            using (var session = engine.OpenSession(shiny))
            {
                Assert.True(session.ReadEntity(box, slot).IsShiny);
                Assert.True(session.Snapshot.Slots.Single(s => s.Box == box && s.Slot == slot).IsShiny);
                session.ApplyEdit(box, slot, new EntityEdit(IsShiny: false));
                Assert.Equal(bytes, session.Serialize().ToArray());
            }
        }
    }

    [Fact]
    public void SoulGoldNaturesAndStatsMatchTheStoredPartyStats()
    {
        var bytes = Local("romhacks", "soulgold.sav");
        if (bytes is null) return;
        using var session = (SoulGoldEngineSession)new SaveEngine().OpenSession(bytes);
        // Every party mon's nature is its PID nature (no mint), and the stats the tables
        // compute from it, the IVs and the EVs equal the ones the game stored.
        int[] natures = [2, 9, 19, 21, 0, 23];
        for (var slot = 0; slot < 6; slot++)
        {
            var detail = session.ReadEntity(-1, slot);
            Assert.Equal(natures[slot], detail.Nature);
            Assert.Equal((int)(session.GetRngInfo(-1, slot).Pid % 25), detail.Nature);
            Assert.Equal(detail.Stats,
                SoulGoldData.Instance.ComputeStats(SoulGoldData.Instance.SpeciesFromNational(detail.Species), detail.Level, detail.Nature, detail.IVs, detail.EVs));
        }
    }

    [Fact]
    public void SoulGoldNatureEditWritesTheModifierAndKeepsThePid()
    {
        var bytes = Local("romhacks", "soulgold.sav");
        if (bytes is null) return;
        using var session = new SaveEngine().OpenSession(bytes);
        var pid = session.GetRngInfo(-1, 0).Pid;
        session.ApplyEdit(-1, 0, new EntityEdit(Nature: 15));
        Assert.Equal(15, session.ReadEntity(-1, 0).Nature);
        Assert.Equal(pid, session.GetRngInfo(-1, 0).Pid);
        using var reopened = new SaveEngine().OpenSession(session.Serialize());
        Assert.Equal(15, reopened.ReadEntity(-1, 0).Nature);
        reopened.ApplyEdit(-1, 0, new EntityEdit(Nature: (int)(pid % 25)));
        Assert.Equal(bytes, reopened.Serialize().ToArray());
    }
}
