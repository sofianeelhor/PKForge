using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;
using Xunit;
using Xunit.Abstractions;

namespace PKForge.Engine.Tests;

/// <summary>
/// Sending a Pokémon to the Poképark from a ROM hack. The send asked its met data whether it was an
/// Egg, which Radical Red, Unbound and six other engines refuse: nobody could leave those games.
/// </summary>
public sealed class ParkSourceReaderTests(ITestOutputHelper output)
{
    private const string Batch = "romhacks/batch-2026-11-12/";

    public static TheoryData<string> Saves =>
    [
        "thor/retroarch/mGBA/Radical-red-champ.sav", "thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm",
        Batch + "romhack/romhack saves/Pokemon - GS Chronicles.sav", Batch + "romhack/romhack saves/Pokemon - Crystal Advance - Redux.sav",
        Batch + "loose/Pokemon Fire Red Extended 3.5.3.sav", Batch + "loose/Pokemon - Origin HeartGold Version.sav",
        Batch + "loose/Pokemon Quetzal 9.1.sav", Batch + "saves/saves/Pokemon - Elite Redux.sav", Batch + "saves/saves/Pokemon - Exceeded.sav",
        Batch + "saves/saves/Pokemon - Emerald Exceeded.sav", Batch + "saves/saves/Pokemon - Soul Gold.sav", Batch + "saves/saves/Pokemon - Lazarus.sav",
        "romhacks/recharged-yellow.sav", "thor/nds/Pokemon - Platinum Version (Europe).sav",
    ];

    [Theory]
    [MemberData(nameof(Saves))]
    public void EveryPokemonOfARealSaveCanBeRead(string file)
    {
        if (CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        using var session = new SaveEngine().OpenSession(bytes, file);
        var eggs = ParkSourceReader.Eggs(session);
        var souls = new List<string>();
        foreach (var slot in session.Snapshot.Slots.Where(s => s.Species is > 0 && !eggs.Contains((s.Box, s.Slot))))
        {
            Assert.False(session.ReadEntity(slot.Box, slot.Slot).IsEmpty);
            souls.Add(ParkSourceReader.Soul(session, slot.Box, slot.Slot));
        }
        var clones = BulkBoxActions.FindCloneExtras(session, [.. session.Snapshot.Slots.Where(s => s.Species is > 0).Select(s => (s.Box, s.Slot))]);
        output.WriteLine($"{session.Snapshot.Format}: {souls.Count} Pokémon, {eggs.Count} Eggs, {souls.Distinct().Count()} identities, {souls.Count(s => s.Length == 0)} without, {clones.Count} clones");
        Assert.NotEmpty(souls);
        Assert.Empty(clones); // Fire Red Extended's were all caught with one Shiny cheat: one PID, and no clones
        if (!session.Snapshot.Format.Contains("Quetzal")) Assert.DoesNotContain("", souls);
    }

    /// <summary>A resident kept before this has the identity its Generation 3 view gave it: it is still the same one.</summary>
    [Theory]
    [InlineData("thor/retroarch/mGBA/Radical-red-champ.sav"), InlineData("thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm")]
    public void ARomHackPokemonKeepsTheIdentityItHad(string file)
    {
        if (CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        using var session = new SaveEngine().OpenSession(bytes, file);
        int same = 0, past = 0;
        foreach (var slot in session.Snapshot.Slots.Where(s => s.Species is > 0))
        {
            var export = session.ExportSlot(slot.Box, slot.Slot);
            var soul = ParkSourceReader.Soul(export.Data, export.Format);
            Assert.StartsWith("soul:pid:", soul);
            if (EntityBytes.Parse(export.Data, export.Format) is not { } pk3) { past++; continue; }
            Assert.Equal(PokemonHistoryService.Soul(pk3), soul);
            same++;
        }
        output.WriteLine($"{same} the same, {past} that Generation 3 has no view of");
        Assert.True(past > 0);
    }

    [Fact]
    public void AnEggOfARomHackIsKnownInItsBox()
    {
        if (CfruPk3ConversionTests.TestData("thor/retroarch/mGBA/Radical-red-champ.sav") is not { } bytes) return;
        using var session = new SaveEngine().OpenSession(bytes, "Radical Red");
        var slot = session.Snapshot.Slots.First(s => s is { Box: >= 0, Species: > 0 });
        Assert.DoesNotContain((slot.Box, slot.Slot), ParkSourceReader.Eggs(session));
        var export = session.ExportSlot(slot.Box, slot.Slot);
        _ = new RadicalRedMon(export.Data, 0, false) { IsEgg = true };
        Assert.True(session.ImportSlot(slot.Box, slot.Slot, export.Data, export.Format));
        Assert.Contains((slot.Box, slot.Slot), ParkSourceReader.Eggs(session));
    }

    [Fact]
    public void ACopyInARomHackIsFoundAsAClone()
    {
        if (CfruPk3ConversionTests.TestData("thor/retroarch/mGBA/Radical-red-champ.sav") is not { } bytes) return;
        using var session = new SaveEngine().OpenSession(bytes, "Radical Red");
        var from = session.Snapshot.Slots.First(s => s is { Box: >= 0, Species: > 0 });
        var to = session.Snapshot.Slots.First(s => s is { Box: >= 0, Species: null });
        Assert.True(session.DuplicateSlot(from.Box, from.Slot, to.Box, to.Slot));
        Assert.Equal([(to.Box, to.Slot)], BulkBoxActions.FindCloneExtras(session, [(from.Box, from.Slot), (to.Box, to.Slot)]));
    }
}
