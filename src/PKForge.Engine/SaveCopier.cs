using System.Collections.Concurrent;
using PKForge.Domain;

namespace PKForge.Engine;

/// <summary>What became of a copy sent to a save.</summary>
/// <param name="Landed">Where it stands now; null when nothing was written.</param>
/// <param name="Full">The save had no empty slot for it.</param>
/// <param name="Refusal">Why the game can't hold it, when the game says so itself.</param>
/// <param name="BackupId">The restore point that holds the file as it was.</param>
public sealed record SaveCopy(SaveSnapshot Before, SlotRef? Landed, bool Full = false, string? Refusal = null, string? BackupId = null);

/// <summary>
/// Writes to a save the player hasn't opened for it: read again from its file each time, changed in a
/// session of its own, written through the safe path (checked, a restore point first, then the file).
/// When that save is the one open in the app, the open game is loaded again from what was written.
/// </summary>
public sealed class SaveCopier(ISaveFileAccess files, ISafeSaveWriter writer, ISaveEngine engine, ISaveSessionService sessions)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _written = new(StringComparer.Ordinal);

    /// <summary>When a save was last written here: a file as recent as that wasn't just saved by its emulator.</summary>
    public DateTimeOffset? WrittenAt(string documentId) => _written.TryGetValue(documentId, out var at) ? at : null;

    /// <summary>The save as its file is now; the caller disposes it.</summary>
    public async Task<ISaveEngineSession> OpenAsync(DetectedSave target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var bytes = await files.ReadAsync(target.DocumentId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // The engine sees the chosen game and route, never the custom display name.
        return engine.OpenSession(bytes.ToArray(), target.EngineHint, target.Format);
    }

    /// <summary>
    /// Puts a Pokémon in the first empty box slot of a save (from <paramref name="startAt"/> when the player
    /// chose where). Nothing is written when there is no room or the game refuses it.
    /// </summary>
    public async Task<SaveCopy> CopyAsync(byte[] entity, string? format, string nickname, DetectedSave target, SlotRef? startAt = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        using var session = await OpenAsync(target, cancellationToken).ConfigureAwait(false);
        var before = session.Snapshot;
        if (SlotPlanning.FreeSlotsFrom(before.Slots, startAt).Select(slot => (SlotRef?)slot).FirstOrDefault() is not { } landing)
            return new SaveCopy(before, null, Full: true);
        if (!BankTransfers.TryImport(session, landing.Box, landing.Slot, entity, out var refusal, format))
            return new SaveCopy(before, null, Refusal: refusal);
        landing = session.PackListBoxes().Of(landing); // a game that keeps its boxes as lists moves it up
        var receipt = await WriteAsync(target, before, session, $"{nickname} arrived from a transfer", cancellationToken).ConfigureAwait(false);
        return new SaveCopy(before, landing, BackupId: receipt.BackupId);
    }

    /// <summary>Writes a session opened by <see cref="OpenAsync"/>.</summary>
    /// <param name="before">The save as it was opened.</param>
    /// <exception cref="SaveAlreadyWrittenException">The save is written, but the open game could not be loaded again from it.</exception>
    public async Task<SaveWriteReceipt> WriteAsync(DetectedSave target, SaveSnapshot before, ISaveEngineSession session, string changeDescription, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(session);
        var candidate = session.Serialize();
        var receipt = await writer.WriteAsync(target.DocumentId, before, candidate, changeDescription, cancellationToken).ConfigureAwait(false);
        if (!receipt.Changed) return receipt;
        _written[target.DocumentId] = DateTimeOffset.Now;
        sessions.MarkWritten(target.DocumentId, candidate);
        session.CommitHistory(); // only now that the save holding the trips is written
        try
        {
            // Left as it was, the open game would refuse its next edit, or write the change away.
            if (sessions.Current?.Document.DocumentId == target.DocumentId) sessions.RevertToBaseline();
        }
        catch (Exception error)
        {
            throw new SaveAlreadyWrittenException("The open game could not be reloaded from the file. Reopen it before editing.", error);
        }
        return receipt;
    }
}
