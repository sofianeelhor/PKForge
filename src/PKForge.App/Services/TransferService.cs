using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Services;

/// <summary>
/// What a game would do with a group of Pokémon. Nothing was written anywhere when this returns.
/// </summary>
/// <param name="ReadOnly">Why PKForge doesn't write to that save at all.</param>
/// <param name="Unreadable">Why the save could not even be opened.</param>
public sealed record TransferCheck(string? ReadOnly, string? Unreadable, TransferRehearsal? Rehearsal);

/// <summary>
/// Moves Pokémon into a game save without touching the currently connected session.
/// The target save is opened as a throwaway engine session, the entity is converted to
/// its format by the engine (Gen 1 to Gen 9 either way, downgrades included with
/// warnings), and the write goes through the
/// same validate, backup, atomic-write pipeline as every other mutation.
/// </summary>
public sealed class TransferService(
    ISaveEngine engine, ISafeSaveWriter writer, SaveCopier copier, ISaveSessionService sessions, IMonSummaryService summaries)
{
    // One save opened at a time: each is several megabytes, and a dozen of them can wait their turn.
    private readonly SemaphoreSlim _reading = new(1);

    public DateTimeOffset? WrittenAt(string documentId) => copier.WrittenAt(documentId);

    /// <summary>
    /// Plays the transfer of <paramref name="group"/> in a throwaway copy of the save and says what it would do
    /// to each of them: the same imports, into the same slots, as <see cref="SendManyToGameAsync"/>.
    /// </summary>
    /// <param name="target">The save, null for the open one (its live session, edits included, is what counts then).</param>
    /// <param name="judge">Checks what arrives for legality too.</param>
    public async Task<TransferCheck> CheckAsync(IReadOnlyList<Traveller> group, DetectedSave? target, string game, SlotRef? startAt, bool judge,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(group);
        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var live = target is null ? sessions.CurrentSession?.Serialize().ToArray() ?? throw new InvalidOperationException("No save is open.") : null;
            return await Task.Run(async () =>
            {
                using var scratch = target is null
                    ? engine.OpenSession(live!, sessions.Current?.Document.DisplayName)
                    : await copier.OpenAsync(target, cancellationToken).ConfigureAwait(false);
                // A suspected hack that is open asks its own question at the write.
                var refused = target is null ? null : writer.WhyWritesAreRefused(target.DocumentId, scratch.Snapshot);
                return new TransferCheck(refused, null, TransferRehearsal.Run(scratch, game, group, startAt, summaries, judge, cancellationToken));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            AppLog.Error("transfer", $"{game} could not be read", error);
            return new TransferCheck(null, ErrorText.Plain(error), null);
        }
        finally { _reading.Release(); }
    }

    /// <summary>
    /// Places a whole batch in the target save's <paramref name="rooms"/>, one each, in
    /// one write, or writes nothing and says which Pokémon could not enter and why. Returns the
    /// slots the batch took, for <see cref="ReleaseFromGameAsync"/> to undo it.
    /// </summary>
    /// <param name="rooms">The very slots to take, as they were shown; a slot filled since is refused.</param>
    /// <param name="cancellationToken">Stops it as long as nothing is written.</param>
    public async Task<(string? Refusal, IReadOnlyList<SlotRef> Landed)> SendManyToGameAsync(
        IReadOnlyList<TransferItem> items, DetectedSave target, string changeDescription,
        IReadOnlyList<SlotRef> rooms, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var session = await copier.OpenAsync(target, cancellationToken).ConfigureAwait(false);
        var snapshot = session.Snapshot;
        if (rooms.Count < items.Count) return ($"{target.GameLabel} has room for {rooms.Count} of {items.Count} Pokémon.", []);
        var failed = BankTransfers.ImportAll(session, items, rooms, out var refusal);
        if (failed >= 0)
        {
            var item = items[failed];
            return (refusal is null
                ? Refusal(item.Data, item.Nickname, snapshot, target.GameLabel, item.Format)
                : $"{item.Nickname} can't go to {target.GameLabel}. {refusal}", []);
        }
        var packing = session.PackListBoxes();
        cancellationToken.ThrowIfCancellationRequested();
        await copier.WriteAsync(target, snapshot, session, changeDescription, CancellationToken.None).ConfigureAwait(false);
        return (null, [.. rooms.Select(packing.Of)]);
    }

    /// <summary>Empties <paramref name="slots"/> of the target save in one write: the undo of
    /// a batch that reached it but could not leave its source.</summary>
    public async Task ReleaseFromGameAsync(DetectedSave target, IReadOnlyList<SlotRef> slots, string changeDescription,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var session = await copier.OpenAsync(target, cancellationToken).ConfigureAwait(false);
        var snapshot = session.Snapshot;
        SlotReleases.ReleaseAll(session, [.. slots.Select(slot => (slot.Box, slot.Slot))]);
        await copier.WriteAsync(target, snapshot, session, changeDescription, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens any detected game as a throwaway session (read fresh from its file), for an
    /// edit that is not a Pokémon transfer (the Item Bank's bag moves). The caller disposes it.</summary>
    public Task<ISaveEngineSession> OpenGameAsync(DetectedSave target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        return copier.OpenAsync(target, cancellationToken);
    }

    /// <summary>
    /// Writes a session opened by <see cref="OpenGameAsync"/> through the same safe path as every
    /// transfer (validate, restore point, atomic write). When the game written is the one open in
    /// the app, its live session is reopened from what was written, so it never writes stale bytes back.
    /// A failure once the save is written throws <see cref="SaveAlreadyWrittenException"/>, so a caller
    /// never undoes what went with the write (an Item Bank move) when the save already holds it.
    /// </summary>
    public async Task WriteGameAsync(DetectedSave target, SaveSnapshot snapshot, ISaveEngineSession session, string changeDescription,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        await copier.WriteAsync(target, snapshot, session, changeDescription, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why the entity cannot enter the target (the species or file names itself), else the generic refusal.</summary>
    internal static string Refusal(ReadOnlyMemory<byte> entityBytes, string nickname, SaveSnapshot snapshot, string targetLabel, string? format = null) =>
        TransferCompatibility.ExplainRefusal(entityBytes.ToArray(), nickname, snapshot.Format, snapshot.Generation, targetLabel, format)
            ?? $"{nickname} can't go to {targetLabel}: PKForge can't convert it for that game.";

}
