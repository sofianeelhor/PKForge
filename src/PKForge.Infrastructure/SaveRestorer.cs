using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>
/// Puts a save back as it was at one of its restore points, whether it is open or not. The file as
/// it is now is kept as a restore point first, so going back can itself be undone.
/// </summary>
public sealed class SaveRestorer(ISaveFileAccess files, IBackupService backups, ISafeSaveWriter writer, ISaveEngine engine, ISaveSessionService sessions)
{
    /// <summary>What the file holds now, read again from it.</summary>
    public async Task<SaveSnapshot> ReadAsync(DetectedSave save, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        var bytes = await files.ReadAsync(save.DocumentId, cancellationToken).ConfigureAwait(false);
        return await ParseAsync(save, bytes, cancellationToken).ConfigureAwait(false);
    }

    private Task<SaveSnapshot> ParseAsync(DetectedSave save, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) => Task.Run(() =>
    {
        using var session = engine.OpenSession(bytes, save.EngineHint, save.Format);
        return session.Snapshot;
    }, cancellationToken);

    /// <summary>Goes back to <paramref name="point"/>; false when the file already holds the same bytes.</summary>
    /// <exception cref="InvalidOperationException">The point is another save's.</exception>
    public async Task<bool> RestoreAsync(DetectedSave save, BackupInfo point, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(save);
        var held = await files.ReadAsync(save.DocumentId, cancellationToken).ConfigureAwait(false);
        SaveSnapshot now;
        try { now = await ParseAsync(save, held, cancellationToken).ConfigureAwait(false); }
        // A damaged file is when going back matters most. The point has to be known as this file's: the bytes can't tell.
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException) && point.DocumentId == save.DocumentId)
        {
            now = new SaveSnapshot(point.Format, point.Generation, held, [], point.DisplayName);
        }
        if (!point.BelongsTo(save.DocumentId, now)) throw new InvalidOperationException("This point belongs to another save.");
        var bytes = await backups.ReadAsync(point.BackupId, cancellationToken).ConfigureAwait(false);
        // A restore is the recovery path: a deliberate whole-file write, never slot-scoped.
        var receipt = await writer.WriteScopedAsync(save.DocumentId, now, bytes, WriteScope.Everything,
            RestorePoints.GoingBackTo(point), cancellationToken).ConfigureAwait(false);
        // Open, it would go on showing (and next write) what was just undone.
        if (receipt.Changed && sessions.Current is { } open && open.Document.DocumentId == save.DocumentId)
        {
            sessions.MarkWritten(save.DocumentId, bytes);
            await sessions.OpenAsync(open.Document, cancellationToken).ConfigureAwait(false);
        }
        return receipt.Changed;
    }
}
