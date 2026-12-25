using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.ViewModels;

/// <summary>
/// A save read whole to stand beside another: a session of its own on the bytes as they were, that is
/// asked and never changed. A session answers one question at a time, off the UI thread.
/// </summary>
public sealed class ReadSave(DetectedSave save, ISaveEngineSession session, IReadOnlyList<RosterMon> mons, IReadOnlyList<string> boxes, SaveFacts facts) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _gone;

    /// <summary>The file, dated from when it was written last.</summary>
    public DetectedSave Save { get; set; } = save;
    public SaveSnapshot Snapshot { get; } = session.Snapshot;
    public IReadOnlyList<RosterMon> Mons { get; } = mons;
    public SaveFacts Facts { get; } = facts;

    /// <summary>A box as the player named it, or null when it only has its number.</summary>
    public string? OwnNameOf(int box) =>
        box >= 0 && box < boxes.Count && boxes[box] is { Length: > 0 } name && !string.Equals(name, $"Box {box + 1}", StringComparison.OrdinalIgnoreCase) ? name : null;

    /// <exception cref="OperationCanceledException">The save was let go meanwhile.</exception>
    public async Task<T> AskAsync<T>(Func<ISaveEngineSession, T> question)
    {
        await _gate.WaitAsync();
        try
        {
            if (_gone) throw new OperationCanceledException();
            return await Task.Run(() => question(session));
        }
        finally { _gate.Release(); }
    }

    /// <summary>Lets the session go, once it has answered.</summary>
    public void Dispose()
    {
        if (_gone) return;
        _gone = true;
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync();
            try { session.Dispose(); }
            // Whoever still waits is told it was let go.
            finally { _gate.Release(); }
        });
    }

    /// <summary>Reads everything there is to compare from an open session.</summary>
    public static ReadSave Of(DetectedSave save, ISaveEngineSession session, SaveInsight insight)
    {
        int? minutes = session.GetTrainerStats() is { SupportsPlayTime: true } stats ? stats.PlayTimeHours * 60 + stats.PlayTimeMinutes : null;
        var last = session.Snapshot.Slots.Count == 0 ? -1 : session.Snapshot.Slots.Max(slot => slot.Box);
        return new ReadSave(save, session, SaveRosters.Read(session), [.. Enumerable.Range(0, last + 1).Select(session.GetBoxName)], new SaveFacts(insight, minutes));
    }
}
