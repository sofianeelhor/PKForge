using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The open save's Pokémon as their files show them, built off the UI thread once per edit
/// generation and shared by the save page and the lower screen. UI thread only.
/// </summary>
internal static class SlotSummaries
{
    private static readonly Dictionary<(long Generation, int Box, int Slot), Task<MonSummary?>> Built = [];
    private static WeakReference<ISaveEngineSession>? _of;

    public static Task<MonSummary?> Of(IMonSummaryService summaries, ISaveEngineSession session, long generation, int box, int slot)
    {
        if (_of is null || !_of.TryGetTarget(out var open) || !ReferenceEquals(open, session))
        {
            Built.Clear();
            _of = new(session);
        }
        var key = (generation, box, slot);
        if (Built.TryGetValue(key, out var known)) return known;
        if (Built.Count > 96) Built.Clear();
        return Built[key] = Task.Run(MonSummary? () =>
        {
            try { return summaries.Build(session, box, slot); }
            catch (Exception error)
            {
                Services.AppLog.Error("box", "A Pokémon's file could not be read", error);
                return null;
            }
        });
    }

    /// <summary>The file with the verdict the view model holds for the cursor's slot.</summary>
    public static MonSummary? WithVerdict(MonSummary? built, BoxBrowserViewModel viewModel, ISaveEngineSession session, out bool pending)
    {
        pending = false;
        if (built is null) return null;
        if (viewModel.LegalityBadge is "✓" or "✗")
            return built.WithLegality(viewModel.LegalityBadge == "✓",
                (viewModel.LegalityText ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries), viewModel.LegalityChecks);
        pending = session.SupportsLegalityAnalysis;
        return built;
    }
}
