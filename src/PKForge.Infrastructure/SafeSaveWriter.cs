using System.Security.Cryptography;
using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>
/// Validates candidate bytes, creates a backup, and performs one platform write in that order. A file the game
/// wrote since it was read is left alone, and one whose write was cut is put back as it was.
/// </summary>
public sealed class SafeSaveWriter(
    ISaveEngine engine,
    IBackupService backups,
    ISaveFileAccess access,
    ISaveIdentityStore? identities = null,
    SaveWriteLog? written = null,
    Action<string>? warn = null) : ISafeSaveWriter
{
    private readonly HashSet<string> _confirmedLayoutRisk = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    // The layout verdict depends only on the file's bytes, and analysing it re-parses and
    // round-trips the whole save; it is kept per document for the exact bytes it judged.
    private readonly Dictionary<string, (Print Of, LayoutRisk? Risk)> _layoutVerdicts = new(StringComparer.Ordinal);

    // Some providers (a cloud folder) go on serving a file as it was before the last write: what they
    // serve, and what the file really holds.
    private readonly Dictionary<string, (Print Served, byte[] Written)> _servedLate = new(StringComparer.Ordinal);

    /// <summary>Tells a file's bytes apart without keeping a copy of them.</summary>
    private readonly record struct Print(int Length, string Sha256)
    {
        public static Print Of(ReadOnlyMemory<byte> bytes) => new(bytes.Length, Convert.ToHexString(SHA256.HashData(bytes.Span)));
    }

    /// <summary>Accepts the suspected-hack risk for this session and, with an identity
    /// store, for good. A corrupting layout is never lifted.</summary>
    public void ConfirmLayoutRisk(string documentId)
    {
        lock (_gate) _confirmedLayoutRisk.Add(documentId);
        if (identities is not null && identities.Get(documentId) is not { AcceptedHackRisk: true })
            identities.Set((identities.Get(documentId) ?? new SaveIdentity(documentId)) with { AcceptedHackRisk = true });
    }

    public void RevokeLayoutRisk(string documentId)
    {
        lock (_gate) _confirmedLayoutRisk.Remove(documentId);
        if (identities?.Get(documentId) is { AcceptedHackRisk: true } identity)
            identities.Set(identity with { AcceptedHackRisk = false });
    }

    public LayoutRisk? LayoutRiskOf(string documentId, SaveSnapshot original) => LayoutRisk(documentId, original.OriginalBytes);

    public string? WhyWritesAreRefused(string documentId, SaveSnapshot original) => Refusal(documentId, original)?.Message;

    public bool AwaitsHackRisk(string documentId, SaveSnapshot original) => AccessOf(documentId, original).Kind == SaveAccessKind.SuspectedHack;

    public SaveAccess AccessOf(string documentId, SaveSnapshot original)
    {
        var identity = identities?.Get(documentId);
        // Judging the layout reads the whole file again: not for a save that stays closed whatever it says.
        return SaveAccess.Of(identity, SaveAccess.HasNoEditor(identity) ? null : LayoutRisk(documentId, original.OriginalBytes), Accepted(documentId));
    }

    // With an identity store the persisted choice is the only truth, so "Reset to detected"
    // or a revoke on Home takes effect immediately; without one it lasts for this session.
    private bool Accepted(string documentId)
    {
        if (identities is not null) return identities.Get(documentId)?.AcceptedHackRisk == true;
        lock (_gate) return _confirmedLayoutRisk.Contains(documentId);
    }

    /// <summary>The refusal every non-restore write of this document would hit before any
    /// slot is compared, or null when the save accepts writes.</summary>
    private UnsafeSaveWriteException? Refusal(string documentId, SaveSnapshot original) => AccessOf(documentId, original) switch
    {
        { Kind: SaveAccessKind.NoEngine } => new UnsafeSaveWriteException(
            "PKForge can show this ROM hack but can't edit it. Nothing was written."),
        { Kind: SaveAccessKind.Corrupting } access => new UnsafeSaveWriteException(
            $"{Capital(access.Reason)} Nothing was written."),
        { Kind: SaveAccessKind.Locked } => new UnsafeSaveWriteException(
            "Read-only: you turned it on in this save's card. Nothing was written."),
        { Kind: SaveAccessKind.SuspectedHack } access => new UnsafeSaveWriteException(
            $"Read-only: {access.Reason} To edit anyway, choose \"Edit at my own risk\" when PKForge asks, or turn Read-only off on its card. " +
            "The original was not touched.", requiresConfirmation: true),
        _ => null,
    };

    // A reason is written to follow a colon.
    private static string? Capital(string? reason) => reason is { Length: > 0 } ? char.ToUpperInvariant(reason[0]) + reason[1..] : reason;

    private LayoutRisk? LayoutRisk(string documentId, ReadOnlyMemory<byte> bytes)
    {
        var print = Print.Of(bytes);
        lock (_gate)
        {
            if (_layoutVerdicts.TryGetValue(documentId, out var cached) && cached.Of == print)
                return cached.Risk;
        }
        var risk = engine.AssessLayoutRisk(bytes);
        lock (_gate) _layoutVerdicts[documentId] = (print, risk);
        return risk;
    }

    public ValueTask<SaveWriteReceipt> WriteAsync(
        string documentId,
        SaveSnapshot original,
        ReadOnlyMemory<byte> candidate,
        string? changeDescription = null,
        CancellationToken cancellationToken = default)
        => WriteCoreAsync(documentId, original, candidate, scope: null, changeDescription, cancellationToken);

    public ValueTask<SaveWriteReceipt> WriteScopedAsync(
        string documentId,
        SaveSnapshot original,
        ReadOnlyMemory<byte> candidate,
        WriteScope scope,
        string? changeDescription = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return WriteCoreAsync(documentId, original, candidate, scope, changeDescription, cancellationToken);
    }

    private async ValueTask<SaveWriteReceipt> WriteCoreAsync(
        string documentId,
        SaveSnapshot original,
        ReadOnlyMemory<byte> candidate,
        WriteScope? scope,
        string? changeDescription,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        ArgumentNullException.ThrowIfNull(original);
        cancellationToken.ThrowIfCancellationRequested();

        var restoring = scope is { Unrestricted: true };
        // Going back takes off what the file holds now, which is what the restore point must keep.
        if (restoring)
            original = original with { OriginalBytes = await ReadNowAsync(documentId, cancellationToken).ConfigureAwait(false) };
        // Before anything else: even "nothing to change" is wrong of a save opened without its last write.
        else if (ServedLate(documentId) is { } late && late == Print.Of(original.OriginalBytes))
            await RefuseIfBehindAsync(documentId, original.OriginalBytes, cancellationToken).ConfigureAwait(false);

        // An unchanged candidate means the mutation produced identical bytes: writing the
        // same state again would create a meaningless restore point, so nothing happens.
        // Going back is written all the same while the provider doesn't show what the file holds.
        if (candidate.Span.SequenceEqual(original.OriginalBytes.Span) && !(restoring && ServedLate(documentId) is not null))
            return new SaveWriteReceipt(
                string.Empty,
                Convert.ToHexString(SHA256.HashData(original.OriginalBytes.Span)),
                Convert.ToHexString(SHA256.HashData(candidate.Span)),
                DateTimeOffset.UtcNow,
                Changed: false);

        if (!engine.Validate(candidate))
            throw new InvalidDataException("The new save didn't pass PKForge's checks, so nothing was written.");

        // Structural safety net. A whole-file restore (Unrestricted) is the recovery path
        // and must stay open; every other write is refused when the engine is not sure of
        // the layout (a ROM hack parsed as vanilla rewrites checksums and slots in a layout
        // the game does not use) or when the diff touches slots the mutation did not target.
        if (!restoring)
        {
            if (Refusal(documentId, original) is { } refusal)
                throw refusal;
            if (engine.CheckWriteSafety(original.OriginalBytes, candidate, scope) is { } unsafeDiff)
                throw new UnsafeSaveWriteException($"PKForge stopped this write: {unsafeDiff} Nothing was written.");
            // Last, so that as little time as possible is left for the game to save in between.
            await RefuseIfBehindAsync(documentId, original.OriginalBytes, cancellationToken).ConfigureAwait(false);
        }

        // Also before a restore: the owner's unfinished write would undo it just the same.
        if (await access.WhyWriteIsUnsafeAsync(documentId, cancellationToken).ConfigureAwait(false) is { } unsafeNow)
            throw new UnsafeSaveWriteException(unsafeNow);

        var backup = await backups.CreateAsync(original, changeDescription, documentId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // Logged before the write: a write that fails halfway still counts as PKForge's.
        written?.Record(documentId);
        await WriteOrPutBackAsync(documentId, original.OriginalBytes, candidate, cancellationToken).ConfigureAwait(false);
        var print = Print.Of(candidate);
        // A write that passed the checks keeps the file's layout, so the candidate inherits
        // the verdict and the next write skips the whole-file layout analysis. A restore is
        // checked against nothing: its bytes are judged for themselves.
        lock (_gate)
        {
            if (!restoring && _layoutVerdicts.TryGetValue(documentId, out var verdict))
                _layoutVerdicts[documentId] = (print, verdict.Risk);
        }

        return new SaveWriteReceipt(
            backup.BackupId,
            Convert.ToHexString(SHA256.HashData(original.OriginalBytes.Span)),
            print.Sha256,
            DateTimeOffset.UtcNow);
    }

    /// <summary>What the file holds now. A provider that serves the last write late still gives the bytes from
    /// before it: the file holds what was written over them.</summary>
    private async ValueTask<ReadOnlyMemory<byte>> ReadNowAsync(string documentId, CancellationToken cancellationToken)
    {
        var bytes = await access.ReadAsync(documentId, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (!_servedLate.TryGetValue(documentId, out var late)) return bytes;
            if (late.Served == Print.Of(bytes)) return late.Written;
            _servedLate.Remove(documentId);
            return bytes;
        }
    }

    /// <summary>The bytes a provider still served when it was last asked, or null when it serves the last write.</summary>
    private Print? ServedLate(string documentId)
    {
        lock (_gate) return _servedLate.TryGetValue(documentId, out var late) ? late.Served : null;
    }

    /// <summary>Refuses a change made from bytes the file no longer holds: written, it would undo what came after them.</summary>
    private async ValueTask RefuseIfBehindAsync(string documentId, ReadOnlyMemory<byte> original, CancellationToken cancellationToken)
    {
        var now = await ReadNowAsync(documentId, cancellationToken).ConfigureAwait(false);
        if (now.Span.SequenceEqual(original.Span)) return;
        // The write it lacks is PKForge's own, and opening the save again would not show it yet.
        if (ServedLate(documentId) is { } late && late == Print.Of(original))
            throw new InvalidOperationException("This save's last change isn't in its folder yet. Try again in a moment.");
        throw new SaveChangedOutsideException();
    }

    /// <summary>Writes the file. A write that was cut is undone at once, while the bytes from before it are at hand.</summary>
    private async ValueTask WriteOrPutBackAsync(string documentId, ReadOnlyMemory<byte> before, ReadOnlyMemory<byte> candidate, CancellationToken cancellationToken)
    {
        SaveWriteInterruptedException cut;
        try
        {
            await access.WriteAtomicallyAsync(documentId, candidate, cancellationToken).ConfigureAwait(false);
            if (await HoldsAsync(documentId, candidate, before).ConfigureAwait(false)) return;
            cut = new SaveWriteInterruptedException("The save could not be written.");
        }
        catch (SaveWriteInterruptedException error) { cut = error; }

        bool back;
        Exception? second = null;
        try
        {
            await access.WriteAtomicallyAsync(documentId, before, CancellationToken.None).ConfigureAwait(false);
            back = (await access.ReadAsync(documentId, CancellationToken.None).ConfigureAwait(false)).Span.SequenceEqual(before.Span);
        }
        catch (Exception error) { (back, second) = (false, error); }
        if (!back) throw new SaveWriteInterruptedException("The save file may be damaged. Put it back from Restore points.", second ?? cut);
        throw new IOException(cut.Message, cut);
    }

    /// <summary>Whether a write that reported no failure is in the file. One that can't be read back, or that a
    /// provider still serves as it was, is taken at its word: undoing it could undo a good write.</summary>
    private async ValueTask<bool> HoldsAsync(string documentId, ReadOnlyMemory<byte> candidate, ReadOnlyMemory<byte> before)
    {
        ReadOnlyMemory<byte> held;
        try { held = await access.ReadAsync(documentId, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            warn?.Invoke($"A written save could not be read back: {error.Message}");
            return true;
        }
        var written = held.Span.SequenceEqual(candidate.Span);
        var print = written ? default : Print.Of(held);
        bool late;
        lock (_gate)
        {
            late = !written && (held.Span.SequenceEqual(before.Span) || _servedLate.TryGetValue(documentId, out var served) && served.Served == print);
            if (late) _servedLate[documentId] = (print, candidate.ToArray());
            else _servedLate.Remove(documentId);
        }
        if (late) warn?.Invoke("A written save is still served as it was before the write.");
        return written || late;
    }
}
