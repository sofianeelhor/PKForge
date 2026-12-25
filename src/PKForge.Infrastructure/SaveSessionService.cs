using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>
/// Loads a platform document into an isolated engine snapshot. When the user told PKForge
/// which game a save is (<see cref="ISaveIdentityStore"/>), that choice picks the engine route.
/// <paramref name="observed"/> is told of every save opened or written, on the thread that opened it or
/// marked it written, while the session is still the caller's alone (the National Pokédex reads its dex
/// there); a failing observer never fails the open.
/// </summary>
public sealed class SaveSessionService(ISaveFileAccess access, ISaveEngine engine, ISaveIdentityStore? identities = null,
    Action<PickedDocument, ISaveEngineSession>? observed = null) : ISaveSessionService
{
    // A save is opened on one thread and marked written on another: the file and the session change together.
    private readonly Lock _gate = new();
    private int _marks;

    public SaveSession? Current { get; private set; }

    /// <summary>The live engine session backing <see cref="Current"/>; used by editor and legality flows.</summary>
    public ISaveEngineSession? CurrentSession { get; private set; }

    public async ValueTask<SaveSession> OpenAsync(PickedDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        while (true)
        {
            int marks;
            lock (_gate) marks = _marks;
            var bytes = await access.ReadAsync(document.DocumentId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var format = SaveIdentityRules.FormatOfChoice(identities?.Get(document.DocumentId)?.GameChoiceId);
            var engineSession = engine.OpenSession(bytes, document.DisplayName, format);
            engineSession.MakeActive();
            var session = new SaveSession(document, engineSession.Snapshot);
            lock (_gate)
            {
                // Written since it was read: these are the bytes before that edit, and keeping them would undo it.
                if (marks != _marks && Current?.Document.DocumentId == document.DocumentId)
                {
                    engineSession.Dispose();
                    continue;
                }
                CurrentSession?.Dispose();
                CurrentSession = engineSession;
                Current = session;
            }
            Observe(document, engineSession);
            return session;
        }
    }

    public void MarkWritten(string documentId, ReadOnlyMemory<byte> written)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        SaveSession current;
        ISaveEngineSession? live;
        lock (_gate)
        {
            if (Current is not { } open || open.Document.DocumentId != documentId) return;
            // The baseline is a private copy: later engine mutations can never bleed into it.
            Current = current = open with { Snapshot = open.Snapshot with { OriginalBytes = written.ToArray() } };
            live = CurrentSession;
            _marks++;
        }
        if (live is not null) Observe(current.Document, live);
    }

    private void Observe(PickedDocument document, ISaveEngineSession session)
    {
        if (observed is null) return;
        try { observed(document, session); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Bookkeeping beside the open (the National Pokédex): never a reason to refuse the save.
        }
    }

    public void RevertToBaseline()
    {
        lock (_gate)
        {
            if (Current is not { } current) return;
            var format = SaveIdentityRules.FormatOfChoice(identities?.Get(current.Document.DocumentId)?.GameChoiceId);
            ISaveEngineSession reopened;
            try { reopened = engine.OpenSession(current.Snapshot.OriginalBytes, current.Document.DisplayName, format); }
            catch
            {
                // The baseline no longer opens: a session that cannot be trusted is not kept.
                Close();
                throw;
            }
            reopened.MakeActive();
            CurrentSession?.Dispose();
            CurrentSession = reopened;
            Current = current with { Snapshot = reopened.Snapshot with { OriginalBytes = current.Snapshot.OriginalBytes } };
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            CurrentSession?.Dispose();
            CurrentSession = null;
            Current = null;
        }
    }
}
