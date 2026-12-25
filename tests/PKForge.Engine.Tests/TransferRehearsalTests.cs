using PKForge.Domain;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// A transfer played for nothing says exactly what the real one does: who can go, where each one lands, what
/// each one loses, for every one of a group and in a Game Boy save's lists too.
/// </summary>
public sealed class TransferRehearsalTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-rehearsal-" + Guid.NewGuid().ToString("N"));
    private readonly SaveEngine _engine = new();
    private readonly MonSummaryService _summaries = new();

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private static PK6 Six(Species species, params Move[] moves)
    {
        var pk = new PK6
        {
            Species = (ushort)species, CurrentLevel = 40, Version = GameVersion.X, Language = (int)LanguageID.English, OriginalTrainerName = "Serena",
            TID16 = 12345, SID16 = 54321, Ball = (byte)Ball.Poke, MetLocation = 8, MetLevel = 5, PID = 0x1234_5678 + (uint)species,
            EncryptionConstant = 0x8765_4321, Nature = Nature.Adamant, CurrentFriendship = 70,
        };
        pk.Gender = pk.PersonalInfo.Genderless ? (byte)2 : pk.PersonalInfo.OnlyFemale ? (byte)1 : (byte)0;
        pk.ClearNickname();
        Span<ushort> known = stackalloc ushort[4];
        for (var i = 0; i < moves.Length; i++) known[i] = (ushort)moves[i];
        pk.SetMoves(known);
        pk.RefreshAbility(0);
        pk.SetIVs([31, 31, 31, 31, 31, 31]);
        pk.ResetPartyStats();
        pk.HealPP();
        pk.RefreshChecksum();
        return pk;
    }

    /// <summary>The Pokémon as the save it stands in shows it.</summary>
    private Traveller Of(PKM pk)
    {
        using var home = _engine.OpenBlankSession(pk.Format);
        Assert.True(home.ImportSlot(0, 0, pk.Data.ToArray(), pk.GetType().Name));
        return new Traveller(new TransferItem(pk.Data.ToArray(), pk.GetType().Name, pk.Nickname), _summaries.Build(home, 0, 0));
    }

    private TransferRehearsal Run(ISaveEngineSession scratch, SlotRef? startAt, bool judge, params Traveller[] group) =>
        TransferRehearsal.Run(scratch, "Pokémon Emerald", group, startAt, _summaries, judge);

    [Fact]
    public void OneTheGameCannotTakeLeavesItsPlaceToTheNext()
    {
        using var emerald = _engine.OpenBlankSession(3);
        var greninja = Of(Six(Species.Greninja, Move.WaterShuriken));

        var found = Run(emerald, new SlotRef(3, 11), false, Of(Six(Species.Torchic, Move.Scratch)), greninja, Of(Six(Species.Ralts, Move.Growl)));

        Assert.Equal([true, false, true], found.Each.Select(each => each.Goes));
        Assert.Equal([new SlotRef(3, 11), new SlotRef(3, 12)], found.Going.Select(each => each.Lands!.Value));
        Assert.Equal((TransferBarKind.SpeciesTooNew, 386), (found.Each[1].Bar!.Kind, found.Each[1].Bar!.LastSpecies));
        Assert.Equal("Greninja can't go to Pokémon Emerald. Greninja (No. 658) does not exist in Generation 3 games: " +
            "their data only knows species No. 1 to 386, so there is nothing to store it as.", found.Each[1].Bar!.Sentence);
        // The slots shown are the save's own, before anyone came.
        Assert.All(found.Slots.Where(slot => slot.Box >= 0), slot => Assert.Null(slot.Species));
        Assert.Equal(14, found.BoxNames.Count);
        Assert.All(found.Going, each => Assert.True(each.Backwards));
    }

    [Fact]
    public void WhoeverHasNoRoomLeftIsToldSoUnlessTheGameCannotHaveItAnyway()
    {
        using var emerald = _engine.OpenBlankSession(3);
        var found = Run(emerald, new SlotRef(13, 28), false,
            Of(Six(Species.Torchic, Move.Scratch)), Of(Six(Species.Ralts, Move.Growl)), Of(Six(Species.Mudkip, Move.Tackle)), Of(Six(Species.Greninja, Move.WaterShuriken)));
        Assert.Equal(2, found.Going.Count);
        Assert.Equal([TransferBarKind.NoRoom, TransferBarKind.SpeciesTooNew], found.Each.Skip(2).Select(each => each.Bar!.Kind));
    }

    [Fact]
    public void AMoveKeptInTheLastPlaceIsNotCalledChanged()
    {
        // A Generation 6 Charizard whose only move Emerald knows is the last one: it lands first.
        var charizard = Six(Species.Charizard, Move.FlameCharge, Move.Hurricane, Move.HoneClaws, Move.Fly);
        var bytes = charizard.Data.ToArray();
        using var emerald = _engine.OpenBlankSession(3);

        var found = Run(emerald, null, false, Of(charizard));

        var moves = found.Each[0].Lines.Where(line => line.Topic == CrossingTopic.Move).ToList();
        Assert.Equal(new[] { "Flame Charge", "Hurricane", "Hone Claws", "Fly" }, moves.Select(line => line.Before));
        Assert.Equal(CrossingKind.Kept, moves[3].Kind);
        Assert.All(moves.Take(3), line => Assert.Equal(CrossingKind.Changed, line.Kind));
        Assert.Equal(bytes, charizard.Data.ToArray());

        using var again = _engine.OpenBlankSession(3);
        var said = new TransferPreviewService().Preview(again, 0, 0, bytes, nameof(PK6))!.Changes.Where(line => line.StartsWith("Moves:", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, said.Count);
        Assert.DoesNotContain(said, line => line.Contains("Fly", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePlaceToldInAGameBoyBoxIsTheOneItEndsIn()
    {
        var pidgey = Six(Species.Pidgey, Move.Tackle);
        TransferItem[] items = [Of(pidgey).Item, Of(Six(Species.Rattata, Move.Tackle)).Item];
        using var asked = _engine.OpenBlankSession(1);
        var found = Run(asked, new SlotRef(0, 12), false, [.. items.Select(item => new Traveller(item, null))]);

        using var real = _engine.OpenBlankSession(1);
        SlotRef[] rooms = [.. found.Going.Select(each => each.Room!.Value)];
        Assert.Equal(-1, BankTransfers.ImportAll(real, items, rooms, out _));
        var packing = real.PackListBoxes();

        Assert.Equal(new SlotRef(0, 12), rooms[0]);
        Assert.Equal([new SlotRef(0, 0), new SlotRef(0, 1)], found.Going.Select(each => each.Lands!.Value));
        Assert.Equal(rooms.Select(packing.Of), found.Going.Select(each => each.Lands!.Value));
        Assert.Equal((int)Species.Pidgey, real.ReadEntity(0, 0).Species);
        Assert.Equal(StorageShape.ListPerBox, found.Storage);
    }

    [Fact]
    public void TheVerdictIsOnlyGivenWhenAskedFor()
    {
        using var emerald = _engine.OpenBlankSession(3);
        var quick = Run(emerald, null, false, Of(Six(Species.Torchic, Move.Scratch)));
        Assert.Null(quick.Each[0].After!.Legal);
        Assert.True(quick is { Judged: false, Judges: true });

        using var again = _engine.OpenBlankSession(3);
        var judged = Run(again, null, true, Of(Six(Species.Torchic, Move.Scratch)));
        Assert.False(judged.Each[0].After!.Legal);
        Assert.NotNull(judged.Each[0].After!.LegalityChecks);
    }

    [Fact]
    public void ARehearsalStopsWhenNobodyWaitsForItAnyMore()
    {
        using var emerald = _engine.OpenBlankSession(3);
        using var over = new CancellationTokenSource();
        over.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            TransferRehearsal.Run(emerald, "Pokémon Emerald", [Of(Six(Species.Torchic, Move.Scratch))], null, _summaries, false, over.Token));
    }

    [Fact]
    public void ARefusalSaysWhatKindItIs()
    {
        var greninja = Six(Species.Greninja, Move.WaterShuriken).Data.ToArray();
        var snivy = Six(Species.Snivy, Move.Tackle).Data.ToArray();
        TransferBar Judge(byte[] bytes, string tag, int generation) => TransferCompatibility.Judge(bytes, "It", tag, generation, "there", nameof(PK6))!;
        Assert.Equal(TransferBarKind.SpeciesTooNew, Judge(greninja, "Gen3", 3).Kind);
        Assert.Equal(TransferBarKind.SpeciesAbsent, Judge(snivy, "Gen8", 8).Kind); // Sword and Shield never had it
        Assert.Equal(TransferBarKind.OnlyItsOwn, Judge(greninja, "Pokémon Quetzal", 3).Kind);
        // Radical Red has it, whatever its Generation 3 data says.
        Assert.Null(TransferCompatibility.Judge(greninja, "It", RadicalRed.CfruHack.RadicalRed.SnapshotTag, 3, "there", nameof(PK6)));
        var sprigatito = new PK9 { Species = (ushort)Species.Sprigatito, CurrentLevel = 20, Move1 = (ushort)Move.Scratch };
        sprigatito.RefreshChecksum();
        var lacks = TransferCompatibility.Judge(sprigatito.Data.ToArray(), "It", RadicalRed.CfruHack.Unbound.SnapshotTag, 3, "there", nameof(PK9))!;
        Assert.Equal((TransferBarKind.Lacks, "It can't go to there. " + lacks.Reason), (lacks.Kind, lacks.Sentence));
        Assert.Equal(TransferBarKind.Unreadable, TransferCompatibility.Judge(new byte[7], "It", "Gen3", 3, "there")!.Kind);
    }

    [Fact]
    public async Task OnlyThoseThatWentLeaveTheBank()
    {
        var bank = new FileBankService(_root);
        PKM[] mons = [Six(Species.Torchic, Move.Scratch), Six(Species.Greninja, Move.WaterShuriken), Six(Species.Ralts, Move.Growl)];
        var entries = bank.AddMany([.. mons.Select(mon => new BankDeposit(mon.Data.ToArray(), _engine.TryDescribeEntity(mon.Data.ToArray(), "X", nameof(PK6))!))]);
        TransferItem[] items = [.. entries.Select(entry => new TransferItem(bank.GetData(entry.Id), entry.Info.Format, entry.Info.Nickname))];
        using var scratch = _engine.OpenBlankSession(3);
        var found = Run(scratch, null, false, [.. items.Select(item => new Traveller(item, null))]);
        using var emerald = _engine.OpenBlankSession(3);

        var outcome = await BankTransfers.WithdrawAsync(bank, [.. found.Going.Select(each => entries[each.Index].Id)], "Pokémon Emerald",
            () => Task.FromResult(BankTransfers.ImportAll(emerald, [.. found.Going.Select(each => items[each.Index])], [.. found.Going.Select(each => each.Room!.Value)], out var why) < 0 ? null : why),
            () => throw new InvalidOperationException("nothing to undo"));

        Assert.Equal("Moved 2 Pokémon to Pokémon Emerald.", outcome.Message);
        Assert.Equal([(int)Species.Greninja], bank.GetAll().Select(entry => entry.Info.Species));
        Assert.Equal([(int)Species.Torchic, (int)Species.Ralts], emerald.Snapshot.Slots.Where(slot => slot.Species is > 0).Select(slot => slot.Species!.Value));
    }

    [Fact]
    public async Task OnePokemonThatCannotLeaveTheBankIsTakenBackFromTheGame()
    {
        // It is written into the game first: a Bank that can't let go must undo that write.
        var bank = new FileBankService(_root);
        var mon = Six(Species.Torchic, Move.Scratch).Data.ToArray();
        var entry = bank.AddMany([new BankDeposit(mon, _engine.TryDescribeEntity(mon, "X", nameof(PK6))!)])[0];
        Directory.CreateDirectory(Path.Combine(_root, "index.json.tmp")); // the index can no longer be written
        var given = false;

        var outcome = await BankTransfers.WithdrawAsync(bank, [entry.Id], "Pokémon Emerald",
            () => Task.FromResult<string?>(null), () => { given = true; return Task.FromResult<string?>(null); }, "Torchic");

        Assert.False(outcome.Success);
        Assert.True(given);
        Assert.StartsWith("Nothing was sent: Torchic couldn't leave where it was, so ", outcome.Message);
        Assert.Single(bank.GetAll());
    }

    [Fact]
    public async Task ASendThatEndsInBothPlacesSaysSoFirstAndWhy()
    {
        static Task<string?> Says(string? why) => Task.FromResult(why);

        var outcome = await BankTransfers.MoveAsync(1, "the Bank", () => Says(null), () => Says("the card is full"), () => Says("The file is gone."), "Torchic");

        Assert.True(outcome.Duplicated);
        Assert.Equal("Nothing is lost: Torchic is now in both places. It reached the Bank but couldn't leave where it was. The card is full. The Bank couldn't give it back. The file is gone.", outcome.Message);
    }

    [Fact]
    public async Task ACopyLeavesTheBankAsItIsAndOnePokemonIsNamed()
    {
        var bank = new FileBankService(_root);
        var mon = Six(Species.Torchic, Move.Scratch).Data.ToArray();
        var entry = bank.AddMany([new BankDeposit(mon, _engine.TryDescribeEntity(mon, "X", nameof(PK6))!)])[0];
        static Task<string?> Written() => Task.FromResult<string?>(null);

        Assert.Equal("Torchic was copied to Pokémon Emerald.", (await BankTransfers.WithdrawAsync(bank, [entry.Id], "Pokémon Emerald", Written, Written, "Torchic", copy: true)).Message);
        Assert.Single(bank.GetAll());
        Assert.Equal("Torchic moved to Pokémon Emerald.", (await BankTransfers.WithdrawAsync(bank, [entry.Id], "Pokémon Emerald", Written, Written, "Torchic")).Message);
        Assert.Empty(bank.GetAll());
    }

    [Fact]
    public void AHacksHeldItemIsReadWithItsOwnNames()
    {
        // Radical Red gives its held items PKHeX's numbers and keeps the ROM's for the bag: read with
        // the bag's names, every one of them would be called something else.
        using var session = HackSaveDataHubTests.Open("thor/retroarch/mGBA/Radical-red-champ.sav");
        if (session is null) return;
        var names = session.GetHeldItemNames();
        var holders = session.Snapshot.Slots.Where(slot => slot.HeldItem > 0).Take(12).ToList();
        Assert.NotEmpty(holders);
        Assert.All(holders, slot => Assert.Equal(names[session.ReadEntity(slot.Box, slot.Slot).HeldItem], _summaries.Build(session, slot.Box, slot.Slot)!.HeldItemName));
        Assert.Contains(holders, slot => names[slot.HeldItem] != session.GetItemNames().ElementAtOrDefault(slot.HeldItem));
    }

    /// <summary>PKHeX's route into Let's Go gives no moves: a Pikachu sent there still has to get some.</summary>
    [Fact]
    public void WhoeverGoesToLetsGoKnowsMovesThere()
    {
        using var letsGo = _engine.OpenBlankSession(GameVersion.GP);
        var found = TransferRehearsal.Run(letsGo, "Pokémon Let's Go, Pikachu!", [Of(Six(Species.Pikachu, Move.Thunderbolt, Move.IronTail))], null, _summaries, false);
        var after = Assert.Single(found.Going).After!;
        Assert.NotEmpty(after.Moves);
        Assert.All(after.Moves, move => Assert.True(move.PP > 0));
        Assert.DoesNotContain(found.Each[0].Lines, line => line.After == "Forgotten");
    }
}
