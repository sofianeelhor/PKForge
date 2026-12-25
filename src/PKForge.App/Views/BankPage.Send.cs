using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

// Sending Pokémon of the Bank to a game: the send screen asks, the game takes them all in one safe write, and
// only then do they leave the Bank in one index write; if the Bank can't let go, the game gives them back.
public sealed partial class BankPage
{
    private Task SendSelectionToGameAsync(List<BankEntry> selection) => SendFlow.GuardAsync(() => SendAsync(selection, copy: false), text => _boxViewModel.Status = text);

    /// <summary>Sends one Pokémon to any linked game, no need to connect its save first.</summary>
    private async Task SendToGamePickerAsync(BankEntry entry, bool keepOriginal = false)
    {
        // A send leaves the bank (a move); keeping the original is a copy, which Hardcore refuses
        // here as well - the transfer service writes other games without the save-side guard.
        if (keepOriginal && await DeniedAsync(SaveAction.Duplicate)) return;
        await SendFlow.GuardAsync(() => SendAsync([entry], keepOriginal), text => _boxViewModel.Status = text);
    }

    private async Task SendAsync(List<BankEntry> entries, bool copy)
    {
        var services = IPlatformApplication.Current?.Services;
        if (entries.Count == 0 || services?.GetService<TransferService>() is not { } transfer) return;
        var (engine, summaries) = (services.GetRequiredService<ISaveEngine>(), services.GetRequiredService<IMonSummaryService>());
        var mayCopy = Allowed(SaveAction.Duplicate);
        // What stands in a locked box can still be copied out of it.
        var locked = entries.Find(entry => IsLocked(entry.Box)) is { } held ? BankBoxLocks.Refusal(held.Box) : null;
        if (locked is not null && !copy)
        {
            if (!mayCopy) { _boxViewModel.Status = locked; return; }
            copy = true;
        }
        var places = SendFlow.Places(transfer, open: true);
        if (places.Count == 0)
        {
            _boxViewModel.Status = "No games linked. Link an emulator on Home first.";
            return;
        }

        var group = await SendFlow.ReadAsync(_hostGrid, entries.Count, async () =>
        {
            var read = new List<Traveller>(entries.Count);
            foreach (var entry in entries)
                read.Add(new(new TransferItem(_bank.GetData(entry.Id), entry.Info.Format, entry.Info.Nickname),
                    await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: false).ConfigureAwait(false)));
            return read;
        });
        var boxes = entries.Select(entry => entry.Box).Distinct().ToList();
        var drawn = entries.Select((entry, i) => group[i].Before?.Look.Traits.Own is not null ? null
            : BankSpriteChoices.Applied(entry.Id, default)?.Game ?? VersionSprites.Own(entry.Info.SourceName, entry.Info.Generation)).ToArray();
        var answer = await SendFlow.AskAsync(_hostGrid, _sprites, new SendRequest(group, places, SendFlow.First(places, null, bank: true))
        {
            From = "the Bank", Where = boxes.Count > 1 ? $"Bank, {boxes.Count} boxes" : $"Bank, Box {boxes[0] + 1}",
            Art = entries[0].Info.SourceName, Drawn = i => drawn[i], Copy = copy, MayCopy = mayCopy, WhyNotMove = locked, OneScreen = SendFlow.OneScreen,
            Check = SendFlow.Checks(transfer, group),
            Judge = i => SummaryLoaders.FromBank(_bank, engine, summaries, entries[i], analyzeLegality: true),
        });
        if (answer is null) return;

        copy = answer.Copy;
        BankEntry[] going = [.. answer.Going.Select(i => entries[i])];
        TransferItem[] items = [.. answer.Going.Select(i => group[i].Item)];
        var (label, who) = (SendFlow.Label(answer.To), items.Length == 1 ? items[0].Nickname : null);
        var subject = who ?? $"{items.Length} Pokémon";
        var leaving = PortalSources(going);
        var overlay = LoadingOverlay.Show(_hostGrid, "Sending…");
        BatchTransferOutcome outcome;
        try
        {
            outcome = answer.To is { Open: false, Save: { } target }
                ? await SendAwayAsync(transfer, target, label, going, items, answer.Rooms, subject, who, copy, overlay.Cancellation.Token)
                : await JoinOpenGameAsync(label, going, items, answer.Rooms, subject, who, copy);
        }
        finally { overlay.Close(); }
        if (!outcome.Success && !outcome.Duplicated)
        {
            _boxViewModel.Status = overlay.Cancellation.IsCancellationRequested ? "Nothing was sent." : outcome.Message;
            if (!overlay.Cancellation.IsCancellationRequested) await SendFlow.RefusedAsync(_hostGrid, outcome);
            return;
        }
        foreach (var entry in going) _marked.Remove((entry.Box, entry.Slot));
        FinishOrganizer(outcome.Message + SendFlow.Left([.. Enumerable.Range(0, entries.Count).Except(answer.Going).Select(i => group[i].Item.Nickname)]));
        if (outcome.Success) PlayPortal(leaving);
        else await SendFlow.RefusedAsync(_hostGrid, outcome);
    }

    private async Task<BatchTransferOutcome> SendAwayAsync(TransferService transfer, DetectedSave target, string label, BankEntry[] going, TransferItem[] items,
        IReadOnlyList<SlotRef> rooms, string subject, string? who, bool copy, CancellationToken cancel)
    {
        IReadOnlyList<SlotRef> landed = [];
        return await BankTransfers.WithdrawAsync(_bank, [.. going.Select(entry => entry.Id)], label,
            async () =>
            {
                (var refusal, landed) = await transfer.SendManyToGameAsync(items, target, $"{subject} arrived from the Bank", rooms, cancel);
                return refusal;
            },
            async () =>
            {
                await transfer.ReleaseFromGameAsync(target, landed, $"{subject} went back to the Bank");
                return null;
            }, who, copy);
    }

    /// <summary>The open save takes them through its live session, like any other edit of it.</summary>
    private Task<BatchTransferOutcome> JoinOpenGameAsync(string label, BankEntry[] going, TransferItem[] items, IReadOnlyList<SlotRef> rooms, string subject, string? who, bool copy)
    {
        var action = copy ? SaveAction.Duplicate : SaveAction.Move;
        IReadOnlyList<SlotRef> landed = rooms;
        return BankTransfers.WithdrawAsync(_bank, [.. going.Select(entry => entry.Id)], label,
            async () =>
            {
                var joined = await _boxViewModel.RunMutationAsync(session =>
                    BankTransfers.ImportAll(session, items, rooms, out var refusal) is var failed and >= 0
                        ? new GenerationOutcome(false, refusal is null
                            ? TransferService.Refusal(items[failed].Data, items[failed].Nickname, session.Snapshot, label, items[failed].Format)
                            : $"{items[failed].Nickname} can't go to {label}. {refusal}")
                        : new GenerationOutcome(true, $"{subject} joined the game."),
                    rooms[0].Slot, refreshSlot: items.Length == 1, action: action, lands: rooms[0]);
                if (!joined) return _boxViewModel.Status;
                landed = [.. rooms.Select(_boxViewModel.Now)];
                return null;
            },
            async () => await _boxViewModel.RunMutationAsync(session =>
            {
                SlotReleases.ReleaseAll(session, [.. landed.Select(place => (place.Box, place.Slot))]);
                return new GenerationOutcome(true, $"{subject} went back to the Bank.");
            }, landed[0].Slot, refreshSlot: false, action: action) ? null : _boxViewModel.Status,
            who, copy);
    }
}
