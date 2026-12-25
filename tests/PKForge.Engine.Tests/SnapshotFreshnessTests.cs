using System.Reflection;
using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// <see cref="SaveEngineSession.Snapshot"/> is kept from one read to the next. Whatever writes to the save,
/// through the session, a service or the save itself, the next snapshot must be the one a fresh read gives.
/// </summary>
public sealed class SnapshotFreshnessTests
{
    public static TheoryData<GameVersion> Games =>
    [
        GameVersion.RD, GameVersion.GD, GameVersion.R, GameVersion.E, GameVersion.FR, GameVersion.D, GameVersion.Pt, GameVersion.HG,
        GameVersion.B, GameVersion.B2, GameVersion.X, GameVersion.OR, GameVersion.SN, GameVersion.US, GameVersion.GP,
        GameVersion.SW, GameVersion.BD, GameVersion.PLA, GameVersion.SL, GameVersion.ZA,
    ];

    private const int Pikachu = 25, Magikarp = 129, Eevee = 133;

    /// <summary>What the player can change, by the member that does it. Each runs on a save that holds a few Pokémon.</summary>
    private static readonly (string Member, Action<SaveEngineSession> Change)[] Changes =
    [
        ("ApplyEdit", s => s.ApplyEdit(0, 0, new EntityEdit(Nickname: "SPARKY"))),
        ("ApplyEdit", s => s.ApplyEdit(0, 1, new EntityEdit(Species: Eevee))),
        ("ApplyEdit", s => s.ApplyEdit(0, 0, new EntityEdit(IsShiny: true))),
        ("ApplyEdit", s => s.ApplyEdit(0, 0, new EntityEdit(Level: 42))),
        ("ApplyEdit", s => s.ApplyEdit(-1, 0, new EntityEdit(Nickname: "LEADER"))),
        ("ApplyMetEdit", s => s.ApplyMetEdit(0, 0, new MetEdit(MetLevel: 7, Fateful: true))),
        ("ApplyMetEdit", s => s.ApplyMetEdit(0, 1, new MetEdit(IsEgg: true))),
        ("ApplyPotentialEdit", s => s.ApplyPotentialEdit(0, 0, new PotentialEdit(AbilitySlot: 1))),
        ("ApplyMoveDetails", s => s.ApplyMoveDetails(0, 0, new MoveDetailsEdit(PPUps: [1, 0, 0, 0]))),
        ("ApplyMoveShopEdit", s => s.ApplyMoveShopEdit(0, 0, new MoveShopEdit(0, Purchased: true))),
        ("ApplyCosmeticEdit", s => s.ApplyCosmeticEdit(0, 0, new CosmeticEdit(Markings: [1, 0, 0, 0], IsFavorite: true))),
        ("SetPokerus", s => s.SetPokerus(0, 0, PokerusStatus.Infectious)),
        ("SetRibbon", s => { if (s.GetRibbons(0, 0) is [{ Id: var id }, ..]) s.SetRibbon(0, 0, id, 1); }),
        ("AwardAllObtainableRibbons", s => s.AwardAllObtainableRibbons(0, 0)),
        ("SetAffixedRibbon", s => s.SetAffixedRibbon(0, 0, 0)),
        ("RemoveAllRibbons", s => s.RemoveAllRibbons(0, 0)),
        ("RerollNatureKeepShiny", s => s.RerollNatureKeepShiny(0, 0, 3)),
        ("MakeMine", s => s.MakeMine(0, 0, new TrainerProfile("a", "a", "Lyra", 4242, 0, 1))),
        ("DuplicateSlot", s => s.DuplicateSlot(0, 0, 0, 2)),
        ("MoveSlot", s => s.MoveSlot(0, 0, 0, 1)),
        ("MoveSlot", s => s.MoveSlot(0, 2, 1, 4)),
        ("MoveSlot", s => s.MoveSlot(0, 1, -1, 0)),
        ("MoveSlot", s => s.MoveSlot(0, 0, -1, 1)),
        ("MoveSlot", s => s.MoveSlot(-1, 1, 1, 6)),
        ("PackListBoxes", s => s.PackListBoxes()),
        ("ImportSlot", s => Import(s, 1, 0)),
        ("ImportSlot", s => Import(s, -1, 0)),
        ("ImportSlotWithReport", s => s.ImportSlotWithReport(1, 1, s.ExportSlot(-1, 0).Data, out _)),
        ("PlaceEncounter", s => s.PlaceEncounter(Magikarp, 0, 0, 1, 2)),
        ("PlaceLivingDex", s => s.PlaceLivingDex([])),
        ("BatchApply", s => s.BatchApply([".Nickname=BATCH"])),
        ("BatchApplySlots", s => s.BatchApplySlots([(0, 0), (1, 0)], [".HeldItem=1"])),
        ("SortBoxes", s => s.SortBoxes(SortCriteria.DexNumber)),
        ("SortBoxes", s => s.SortBoxes(SortCriteria.DexNumber, reverse: true)),
        ("SwapBoxes", s => s.SwapBoxes(0, 1)),
        ("DeleteBox", s => s.DeleteBox(0)),
        ("ClearBox", s => s.ClearBox(0)),
        ("ReleaseSlot", s => s.ReleaseSlot(-1, 1)),
        ("ReleaseSlot", s => { Fill(s); s.ReleaseSlot(0, 0); }),
        ("WithdrawDaycareToFirstEmptyBox", s => s.WithdrawDaycareToFirstEmptyBox(0, 0)),
        ("SetTrainer", s => s.SetTrainer(s.GetTrainer() with { Name = "Sof", Money = 1234 })),
        ("SetTrainerStats", s => s.SetTrainerStats(new TrainerStatsEdit(PlayTimeHours: 12))),
        ("SetDexEntry", s => s.SetDexEntry(Pikachu, seen: true, caught: true)),
        ("CompleteDex", s => s.CompleteDex()),
        ("SetItemCount", s => { var pouch = s.GetBag()[0]; s.SetItemCount(pouch.Name, s.GetPouchLegalItems(pouch.Name)[0], 3); }),
        ("SetPokeBeanCount", s => s.SetPokeBeanCount(0, 3)),
        ("SetGrandUndergroundItemCount", s => s.SetGrandUndergroundItemCount(s.GetGrandUndergroundItems()[0].Id, 3)),
        ("UnlockAllLegalFashion", s => s.UnlockAllLegalFashion()),
        ("SetStylePoints", s => s.SetStylePoints(500)),
        ("RepairRTC", s => s.RepairRTC()),
        ("SetCompassSetting", s => s.SetCompassSetting("animrate", 1)),
        ("CommitHistory", s => s.CommitHistory()),
        ("Serialize", s => s.Serialize()),
        ("ValidateUnchangedRoundTrip", s => s.ValidateUnchangedRoundTrip()),
        ("RehearseBatch", s => ((ISaveEngineSession)s).RehearseBatch([".Nickname=NOBODY"])),
        ("MakeActive", s => s.MakeActive()),
    ];

    /// <summary>The party's first Pokémon again, as a file; the first formats can't be told apart by their bytes alone.</summary>
    private static void Import(SaveEngineSession session, int box, int slot)
    {
        var file = session.ExportSlot(-1, 0);
        session.ImportSlot(box, slot, file.Data, Path.GetExtension(file.FileName).TrimStart('.'));
    }

    /// <summary>The members that only read, by how they are named.</summary>
    private static bool OnlyReads(string member) =>
        member.StartsWith("Get", StringComparison.Ordinal) || member is "ReadEntity" or "WhyStays" or "ExportSlot" or "ExportBoxShowdown"
            or "IsDexSpecies" or "StoresMove" or "PreviewSortOrder" or "Dispose";

    [Fact]
    public void EveryPublicMemberOfASessionIsTriedHere()
    {
        var members = typeof(SaveEngineSession).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Concat(typeof(ISaveEngineSession).GetMethods()).Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct()
            .Where(name => !OnlyReads(name)).Order();
        Assert.Equal(members, Changes.Select(c => c.Member).Distinct().Order());
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void NoChangeMadeThroughTheSessionIsMissed(GameVersion game)
    {
        using var session = Open(game);
        var seen = new HashSet<string>();
        foreach (var (member, change) in Changes)
            if (Follow(session, () => change(session), member)) seen.Add(member);

        // Not every game has every edit, but these change a row in all of them.
        foreach (var member in new[] { "ApplyEdit", "MoveSlot", "ImportSlot", "ReleaseSlot" }) Assert.Contains(member, seen);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void NoWriteStraightIntoTheSaveIsMissed(GameVersion game)
    {
        using var session = Open(game);
        var save = session.SaveFile;
        var none = EntityImportSettings.None;
        Assert.True(Follow(session, () => save.SetBoxSlotAtIndex(Make(save, Eevee, "DIRECT"), 1, 3, none)));
        Assert.True(Follow(session, () => session.SetEntity(1, 4, Make(save, Magikarp, "SPLASH"))));
        Assert.True(Follow(session, () => save.SwapBox(0, 1)));
        Assert.True(Follow(session, () => save.SetBoxSlotAtIndex(save.BlankPKM, 0, 3, none)));
        Follow(session, () => save.MoveBox(0, 1));
        Follow(session, () => save.SortBoxes());
        Follow(session, () => save.ModifyBoxes(pk => { if (pk.Species != 0) pk.CurrentLevel = 9; }));
        if (save is not SAV7b)
        {
            Assert.True(Follow(session, () => save.SetPartySlotAtIndex(Make(save, Eevee, "SIXTH"), save.PartyCount, none)));
            Assert.True(Follow(session, () => save.SetPartySlotAtIndex(Make(save, Magikarp, "FIRST"), 0, none)));
            Assert.True(Follow(session, () => save.DeletePartySlot(0)));
        }
        Follow(session, () => save.ClearBoxes());
    }

    [Theory]
    [InlineData(GameVersion.E), InlineData(GameVersion.HG), InlineData(GameVersion.B2), InlineData(GameVersion.X), InlineData(GameVersion.US), InlineData(GameVersion.GP)]
    [InlineData(GameVersion.SW), InlineData(GameVersion.BD), InlineData(GameVersion.PLA), InlineData(GameVersion.SL), InlineData(GameVersion.ZA)]
    public void OneByteChangedInAnySlotIsSeen(GameVersion game)
    {
        using var session = Open(game);
        var save = session.SaveFile;
        var random = new Random(7);
        for (var turn = 0; turn < 60; turn++)
        {
            var (box, slot) = (random.Next(save.BoxCount), random.Next(save.BoxSlotCount));
            var record = save switch
            {
                SAV9ZA s => s.BoxInfo.Data, SAV9SV s => s.BoxInfo.Data, SAV8LA s => s.BoxInfo.Data, SAV8SWSH s => s.BoxInfo.Data,
                SAV3 s => s.Storage, SAV4 => default, _ => save.Data,
            };
            // Gen 4's boxes have no public bytes: the slot is written whole.
            if (record.IsEmpty)
            {
                Assert.True(Follow(session, () => save.SetBoxSlotAtIndex(Make(save, Pikachu, $"N{turn}"), box, slot, EntityImportSettings.None)));
                continue;
            }
            record[save.GetBoxSlotOffset(box, slot) + random.Next(save.SIZE_STORED)] ^= (byte)random.Next(1, 256);
            AssertFresh(session, $"turn {turn}");
        }
    }

    [Fact]
    public void ARealSaveKeepsUpToo()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "PKForge.sln"))) folder = folder.Parent;
        using var session = new SaveEngineSession(File.ReadAllBytes(Path.Combine(folder!.FullName, "external", "PKHeX", "Tests", "PKHeX.Core.Tests", "TestData", "SM Project 802.main")));
        AssertFresh(session, "opened");
        foreach (var (member, change) in Changes) Follow(session, () => change(session), member);
    }

    [Theory]
    [InlineData(GameVersion.E), InlineData(GameVersion.HG), InlineData(GameVersion.GP), InlineData(GameVersion.SL)]
    public void AnUnchangedSaveGivesTheSameSnapshotAgain(GameVersion game)
    {
        using var session = Open(game);
        var first = session.Snapshot;
        // Writing the save's checksums is not a change to its Pokémon. (A blank Gen 3 or 4 save can't be written at all.)
        if (game is GameVersion.GP or GameVersion.SL) session.Serialize();
        Assert.Same(first, session.Snapshot);
    }

    [Fact]
    public void LetsGoRowsFollowTheTeamAndThePartner()
    {
        using var session = Open(GameVersion.GP);
        var save = Assert.IsType<SAV7b>(session.SaveFile);
        // Only the numbers change here, not one byte of a Pokémon.
        Assert.True(Follow(session, () => LetsGoStorage.Move(save, new SlotRef(-1, 0), new SlotRef(-1, 1))));
        Assert.True(Follow(session, () => LetsGoStorage.Move(save, new SlotRef(-1, 1), new SlotRef(0, 0)))
            || Follow(session, () => LetsGoStorage.Move(save, new SlotRef(0, 2), new SlotRef(-1, 0))));
        var numbers = PartyNumbers(save);
        Assert.True(Follow(session, () => numbers[6] = 0));
        Assert.True(session.Snapshot.Slots[0].IsPartner);
        Assert.True(Follow(session, () => numbers[6] = 1));
        Assert.False(session.Snapshot.Slots[0].IsPartner);
    }

    [Theory]
    [InlineData(GameVersion.SL), InlineData(GameVersion.E)]
    public async Task ASnapshotReadWhileSomeoneWritesNeverStays(GameVersion game)
    {
        using var session = Open(game);
        var save = session.SaveFile;
        PKM[] turns = [Make(save, Pikachu, "ONE"), Make(save, Eevee, "OTHER"), save.BlankPKM];
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() => { while (!stop.IsCancellationRequested) _ = session.Snapshot.Slots.Count; });
        for (var round = 0; round < 300; round++)
        {
            save.SetBoxSlotAtIndex(turns[round % 3], 0, round % 20, EntityImportSettings.None);
            if (round % 10 == 0) AssertFresh(session, $"round {round}");
        }
        stop.Cancel();
        await reading;
        AssertFresh(session, "at rest");
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "PokeListInfo")]
    private static extern ref readonly int[] Numbers(PokeListHeader header);

    private static int[] PartyNumbers(SAV7b save) => Numbers(save.Blocks.Storage);

    private static SaveEngineSession Open(GameVersion game)
    {
        var session = new SaveEngineSession(BlankSaveFile.Get(game, "PKForge", LanguageID.English), null);
        Fill(session);
        AssertFresh(session, "opened");
        return session;
    }

    private static void Fill(SaveEngineSession session)
    {
        var save = session.SaveFile;
        session.SetEntity(0, 0, Make(save, Pikachu, "ZIP"));
        session.SetEntity(0, 1, Make(save, Magikarp, "FLOP"));
        session.SetEntity(0, 2, Make(save, Eevee, "VEE"));
        for (var i = 0; i < 2 && save.PartyCount < 2; i++)
        {
            if (save is SAV7b letsGo) LetsGoStorage.Join(letsGo, Make(save, i == 0 ? Pikachu : Eevee, $"TEAM{i}"), EntityImportSettings.None);
            else save.SetPartySlotAtIndex(Make(save, i == 0 ? Pikachu : Eevee, $"TEAM{i}"), save.PartyCount, EntityImportSettings.None);
        }
    }

    private static PKM Make(SaveFile save, int species, string nickname)
    {
        var mon = save.BlankPKM;
        mon.Species = (ushort)species;
        mon.CurrentLevel = 20;
        mon.PID = (uint)(species * 7919 + nickname.Length);
        mon.Nickname = nickname;
        mon.IsNicknamed = true;
        mon.ResetPartyStats();
        mon.RefreshChecksum();
        return mon;
    }

    /// <summary>Changes the save, then checks the snapshot against a fresh read, and the one held before it against itself.
    /// An edit a game refuses may still have begun: it is checked too. True when a row changed.</summary>
    private static bool Follow(SaveEngineSession session, Action change, string? what = null)
    {
        var before = session.Snapshot;
        var rows = before.Slots.ToArray();
        try { change(); }
        catch (Exception refused) when (refused is not Xunit.Sdk.XunitException) { }
        AssertFresh(session, what ?? "a change");
        Assert.Equal(rows, before.Slots);
        return !rows.SequenceEqual(session.Snapshot.Slots);
    }

    private static void AssertFresh(SaveEngineSession session, string after)
    {
        var (kept, fresh) = (session.Snapshot, session.BuildSnapshot());
        Assert.True(fresh.Slots.SequenceEqual(kept.Slots), $"Stale after {after}: "
            + string.Join("; ", fresh.Slots.Zip(kept.Slots).Where(p => p.First != p.Second).Take(3).Select(p => $"{p.First} != {p.Second}")) + $" ({fresh.Slots.Count}/{kept.Slots.Count})");
        Assert.Equal((fresh.Format, fresh.Generation, fresh.DisplayName, fresh.OriginalBytes), (kept.Format, kept.Generation, kept.DisplayName, kept.OriginalBytes));
    }
}
