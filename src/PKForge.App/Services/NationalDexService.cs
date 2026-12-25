using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// Feeds the National Pokédex (<see cref="NationalDexStore"/>). Three moments: a scan of the
/// shelf (each save's dex was read during the scan's own parse and sits in the scan cache, so
/// nothing is opened again), a save opened or written in PKForge (its dex is read once, while
/// the session is still the opener's), and the Bank (every Pokémon that ever sat in it).
/// Merges and writes run one after another on a background queue: never on the UI thread, and
/// the store writes only when something was added.
/// </summary>
/// <param name="bank">Asked for on the queue only: making the Bank reads its whole index.</param>
public sealed class NationalDexService(NationalDexStore store, Func<IBankService> bank)
{
    private readonly Lock _gate = new();
    private Task _tail = Task.CompletedTask;

    public NationalDexStore Store => store;

    /// <summary>Every save of the shelf, as the scan just described them.</summary>
    public void ObserveScan(IReadOnlyList<DetectedSave> saves)
    {
        var readings = saves.Where(save => save.Dex is not null)
            .Select(save => (Source(save), save.Dex!))
            .ToList();
        Enqueue("scan", () =>
        {
            var changed = store.MergeMany(readings, DateTimeOffset.UtcNow);
            changed |= MergeBank();
            return changed;
        });
    }

    /// <summary>A save just opened or written: its dex is read here, on the opener's thread (cheap: flags
    /// and the slots already listed), and merged on the queue.</summary>
    public void ObserveOpen(PickedDocument document, ISaveEngineSession session)
    {
        var digest = SaveDexDigest.Read(session);
        var trainer = session.GetTrainer();
        var label = ShortLabel(KnownLabel(document.DocumentId) ?? session.GameNames.FirstOrDefault() ?? document.DisplayName);
        var source = new NationalDexSource(NationalDex.GameKey(session.Generation, trainer.Name, trainer.TID, document.DocumentId),
            label, session.Generation, trainer.Name);
        Enqueue("open", () => store.Merge(source, digest, DateTimeOffset.UtcNow));
    }

    /// <summary>The Bank as it is now.</summary>
    public void ObserveBank() => Enqueue("bank", MergeBank);

    /// <summary>Waits for the merges already asked for (the screen reads after them).</summary>
    public Task WhenIdle()
    {
        lock (_gate) return _tail.ContinueWith(_ => { }, TaskScheduler.Default);
    }

    public static NationalDexSource Source(DetectedSave save) => new(
        NationalDex.GameKey(save.Generation, save.TrainerName, save.TrainerId ?? 0, save.DocumentId),
        ShortLabel(save.GameLabel), save.Generation, save.TrainerName ?? "");

    /// <summary>"Platinum", as the shelf's cartridges say it (the label carries "Pokémon " before it).</summary>
    private static string ShortLabel(string label) =>
        label.StartsWith("Pokémon ", StringComparison.Ordinal) && label.Length > "Pokémon ".Length ? label["Pokémon ".Length..] : label;

    private bool MergeBank()
    {
        var held = bank().GetAll().Where(entry => entry.Info.Species > 0).Select(entry => (entry.Info.Species, entry.Info.Form)).ToList();
        return held.Count > 0 && store.Merge(new NationalDexSource(NationalDex.BankId, "Bank", 0), SaveDexDigest.From([], [], held), DateTimeOffset.UtcNow);
    }

    /// <summary>The shelf's name for a save, when the shelf knows it (resolved late: the picker is built after this service).</summary>
    internal static string? KnownLabel(string documentId)
    {
        var picker = IPlatformApplication.Current?.Services.GetService<SavePickerViewModel>();
        try { return picker?.Saves.FirstOrDefault(save => save.DocumentId == documentId)?.GameLabel; }
        catch (InvalidOperationException) { return null; } // the shelf changed under the lookup (a scan): the game's own name will do
    }

    private void Enqueue(string what, Func<bool> merge)
    {
        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ =>
            {
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    if (merge()) AppLog.Info("natdex", $"National Pokédex grew ({what}, {watch.ElapsedMilliseconds} ms)");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
                {
                    AppLog.Warn("natdex", $"National Pokédex merge ({what}) failed: {error.Message}");
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
}
