using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

// Sending Pokémon of this save to another one: the send screen asks, then the other game takes them all in
// one write, this save lets them go in one more, and if it can't the other game gives them back.
public sealed partial class BoxBrowserPage
{
    /// <summary>Sends or copies every marked Pokémon to another linked game.</summary>
    private async Task SendSelectionToGameAsync(bool copy)
    {
        if (copy && Denied(SaveAction.Duplicate)) return;
        // A move releases them after landing: this save must accept that write.
        if (!copy && (_viewModel.OpenSaveRefusesWrites() || MarksMustStay())) return;
        await SendAsync([.. _viewModel.MarkedSlots], copy, marked: true);
    }

    /// <summary>Sends or copies one Pokémon to another linked game.</summary>
    private async Task SendSlotToAnotherGameAsync(int slot, bool copyInsteadOfMove = false)
    {
        if (copyInsteadOfMove && Denied(SaveAction.Duplicate)) return;
        // The original must be able to leave before the other game is written.
        if (!copyInsteadOfMove && (_viewModel.OpenSaveRefusesWrites() || MustStay(slot))) return;
        await SendAsync([(_viewModel.BoxIndex, slot)], copyInsteadOfMove, marked: false);
    }

    private Task SendAsync(IReadOnlyList<(int Box, int Slot)> slots, bool copy, bool marked) =>
        SendFlow.GuardAsync(() => SendNowAsync(slots, copy, marked), text => _viewModel.Status = text);

    private async Task SendNowAsync(IReadOnlyList<(int Box, int Slot)> slots, bool copy, bool marked)
    {
        var services = IPlatformApplication.Current?.Services;
        if (slots.Count == 0 || _sessionsFor() is not { } session || services?.GetService<TransferService>() is not { } transfer
            || services.GetService<IMonSummaryService>() is not { } summaries) return;
        var places = SendFlow.Places(transfer, open: false);
        if (places.Count == 0)
        {
            _viewModel.Status = "No other games linked. Link another emulator or save on Home.";
            return;
        }

        string[] names = [.. slots.Select(at => MonName(at.Box, at.Slot))];
        var group = await SendFlow.ReadAsync(_hostGrid, slots.Count, () => Task.FromResult<IReadOnlyList<Traveller>>([.. slots.Select((at, i) =>
        {
            var export = session.ExportSlot(at.Box, at.Slot);
            return new Traveller(new TransferItem(export.Data, export.Format, names[i]), Summary(summaries, session, at.Box, at.Slot));
        })]));
        var from = OpenGame();
        var name = SendFlow.OpenName();
        var boxes = slots.Select(at => at.Box).Distinct().ToList();
        var drawn = Drawing(from?.ArtLabel ?? from?.GameLabel ?? name, _viewModel.Save?.Generation ?? 0);
        var answer = await SendFlow.AskAsync(_hostGrid, _sprites, new SendRequest(group, places, SendFlow.First(places, from, bank: false))
        {
            From = name, Where = boxes.Count > 1 ? $"{name}, {boxes.Count} boxes" : $"{name}, {(boxes[0] < 0 ? "Party" : BoxTitle(session, boxes[0]))}",
            Save = from, Art = from?.ArtLabel ?? name, Drawn = _ => drawn, Copy = copy, MayCopy = HardcoreMode.Guard.Allows(SaveAction.Duplicate),
            WhyNotMove = copy ? WhyTheyStay(session, slots, marked) : null, OneScreen = SendFlow.OneScreen,
            Check = SendFlow.Checks(transfer, group),
            Judge = i => SummaryLoaders.FromSlot(session, summaries, slots[i].Box, slots[i].Slot, analyzeLegality: true),
        });
        if (answer?.To.Save is not { } target) return;

        copy = answer.Copy;
        (int Box, int Slot)[] going = [.. answer.Going.Select(i => slots[i])];
        TransferItem[] items = [.. answer.Going.Select(i => group[i].Item)];
        var (label, who) = (SendFlow.Label(answer.To), items.Length == 1 ? items[0].Nickname : null);
        var arrived = who is null ? $"{items.Length} Pokémon arrived from a transfer" : $"{who} arrived from a transfer";
        using var trip = PlanTrip(copy, target, going);
        var overlay = trip is null ? LoadingOverlay.Show(_hostGrid, "Sending…") : null;
        IReadOnlyList<SlotRef> landed = [];
        BatchTransferOutcome outcome;
        try
        {
            outcome = await BankTransfers.MoveAsync(items.Length, label,
                async () =>
                {
                    (var refusal, landed) = await transfer.SendManyToGameAsync(items, target, arrived, answer.Rooms, overlay?.Cancellation.Token ?? default);
                    return refusal;
                },
                copy ? null : () => LetGoAsync(going, who is null ? $"{items.Length} Pokémon moved to {label}." : $"{who} moved to {label}."),
                async () =>
                {
                    await transfer.ReleaseFromGameAsync(target, landed, $"{(who is null ? $"{items.Length} Pokémon" : who)} sent back: the transfer was undone");
                    return null;
                }, who);
        }
        finally { overlay?.Close(); }
        if (!outcome.Success)
        {
            var stopped = !outcome.Duplicated && overlay?.Cancellation.IsCancellationRequested == true;
            _viewModel.Status = stopped ? "Nothing was sent." : outcome.Message;
            // The page stops waiting for the trip before it says why there is none.
            trip?.Dispose();
            if (!stopped) await SendFlow.RefusedAsync(_hostGrid, outcome);
            return;
        }
        string[] left = [.. Enumerable.Range(0, slots.Count).Except(answer.Going).Select(i => names[i])];
        var message = outcome.Message + SendFlow.Left(left);
        if (marked)
        {
            // The ones that could not go stay marked; with nobody left to mark, the page comes back lit.
            if (left.Length == 0) ExitSelectMode();
            else if (copy) _viewModel.UnmarkQuietly(going);
        }
        _viewModel.ReportWrite(message);
        // The emptied box, then the trip over it.
        _canvas.InvalidateSurface();
        await PlayTripAsync(trip, landed, message);
    }

    /// <summary>Lets Pokémon that went elsewhere leave this save, in one write; null when they did, else why not. Once
    /// that write is made they are gone from here, whatever goes wrong after it: to call it a failure would
    /// take them back from where they went too.</summary>
    private async Task<string?> LetGoAsync(IReadOnlyList<(int Box, int Slot)> slots, string? said = null)
    {
        if (await _viewModel.BulkReleaseAsync(slots, said)) return null;
        // "Nothing was sent" says that much already.
        const string unsaved = "Not saved. ";
        return _viewModel.Status.StartsWith(unsaved, StringComparison.Ordinal) ? _viewModel.Status[unsaved.Length..] : _viewModel.Status;
    }

    /// <summary>Why a copy can't be turned into a move; null when it can.</summary>
    private string? WhyTheyStay(ISaveEngineSession session, IReadOnlyList<(int Box, int Slot)> slots, bool marked) =>
        _viewModel.OpenSaveIsReadOnly ? "This save is read-only."
        : marked && _viewModel.MarksEmptyTheParty() ? "Your party needs at least one Pokémon."
        : slots.Select(at => session.WhyStays(at.Box, at.Slot)).FirstOrDefault(why => why is not null);

    private static string BoxTitle(ISaveEngineSession session, int box)
    {
        try { return session.GetBoxName(box); }
        catch (ArgumentException) { return $"Box {box + 1}"; }
    }
}
