using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

// Comparing, from the save page: who is picked in its boxes, and what a comparison asks it to do with them.
public sealed partial class BoxBrowserPage : ICompareHost
{
    private static string OpenGameName(string connected) => OpenGame()?.GameLabel ?? connected;

    /// <summary>Let's Go shows a team member in the party and in the boxes: it is the one of the party.</summary>
    private (int Box, int Slot) Stands(int box, int slot) =>
        _viewModel.AllSlots.FirstOrDefault(s => (s.Box, s.Slot) == (box, slot))?.Also is { Box: -1 } team ? (team.Box, team.Slot) : (box, slot);

    /// <summary>Where a Pokémon of this save lives, for <see cref="CompareFlow"/>; null when it can't be read.</summary>
    private ComparePlace? ComparePlaceOf(int box, int slot)
    {
        (box, slot) = Stands(box, slot);
        return _sessionsFor() is { } session ? CompareReader.Place(session, DocumentId, OpenGameName(_viewModel.ConnectedName), box, slot)?.Place : null;
    }

    private Task<CompareEntry?> ReadToCompareAsync(int box, int slot, bool judge)
    {
        if (_sessionsFor() is not { } session || IPlatformApplication.Current?.Services.GetService<IMonSummaryService>() is not { } summaries) return Task.FromResult<CompareEntry?>(null);
        (box, slot) = Stands(box, slot);
        return CompareReader.FromSlotAsync(session, summaries, DocumentId, OpenGameName(_viewModel.ConnectedName), box, slot, judge);
    }

    private async Task CompareSlotAsync(int slot)
    {
        var box = _viewModel.BoxIndex;
        SayCompared(await CompareFlow.ChooseAsync(this, ComparePlaceOf(box, slot), () => ReadToCompareAsync(box, slot, judge: true)));
    }

    /// <summary>A finger on a Pokémon while another waits to be compared: it is the other. False when nobody waits or nobody is there.</summary>
    private bool CompareTouched(int slot)
    {
        if (CompareFlow.Waiting is null || ComparePlaceOf(_viewModel.BoxIndex, slot) is not { } place) return false;
        // The one that waits: the way back stops it, not a second touch.
        if (CompareFlow.Picked.Any(p => p.Place.Is(place))) return true;
        CompareSlotAsync(slot).Observe("compare", ReportScreenError);
        return true;
    }

    /// <summary>The marked ones, all at once; their marks stay.</summary>
    private async Task CompareMarkedAsync() => SayCompared(await CompareFlow.CompareAsync(this, async () =>
    {
        // Their legality is slow to read for six: the comparison opens without it and fills it in.
        var read = new List<CompareEntry>();
        foreach (var (box, slot) in _viewModel.MarkedSlots)
            if (await ReadToCompareAsync(box, slot, judge: false) is { } entry) read.Add(entry);
        return read;
    }));

    private void SayCompared(string? told)
    {
        if (told is not null) _viewModel.Status = told;
        RefreshLockedSlots();
        _canvas.InvalidateSurface();
        RefreshFooter();
    }

    // ── What a comparison asks for ─────────────────────────────────────────

    Grid ICompareHost.CompareGrid => _hostGrid;
    ISpriteService ICompareHost.CompareSprites => _sprites;
    void ICompareHost.Say(string text) => _viewModel.Status = text;

    IReadOnlyList<CompareAction> ICompareHost.ActionsFor(CompareEntry entry) => CompareActions.For(entry.Place, DocumentId, inBank: false, Guard, lockedBox: false, HasLock(entry.Place));

    string? ICompareHost.Elsewhere(CompareEntry entry) => CompareActions.AtHome(entry.Place, DocumentId, inBank: false) ? null
        : CompareActions.Elsewhere(entry.Place, OpenGameName(_viewModel.ConnectedName));

    private bool HasLock(ComparePlace place) => DocumentId is { } document && place.DocumentId == document && _sessionsFor() is { } session
        && Protection.IsMonLocked(document, place.Box, place.Slot, session.GetRngInfo(place.Box, place.Slot).Pid, _viewModel.OneList);

    string ICompareHost.ToggleLock(CompareEntry entry)
    {
        if (DocumentId is not { } document || _sessionsFor() is not { } session) return "";
        var place = entry.Place;
        var locked = Protection.ToggleMon(document, place.Box, place.Slot, session.GetRngInfo(place.Box, place.Slot).Pid, _viewModel.OneList);
        RefreshLockedSlots();
        return locked ? "Locked: it can't be released." : "Unlocked.";
    }

    async Task<CompareEntry?> ICompareHost.FindAsync(CompareEntry entry, bool changed)
    {
        var place = entry.Place;
        if (changed) return await ReadToCompareAsync(place.Box, place.Slot, judge: false);
        if (_sessionsFor() is not { } session) return null;
        var (document, game) = (DocumentId, place.Game ?? "");
        // Its own place first, then the rest of its box, then everywhere: a list closes up behind whoever leaves.
        var places = _viewModel.AllSlots.Where(s => s.Species is not null && s.Also is not { Box: -1 }).Select(s => (s.Box, s.Slot))
            .OrderBy(s => s == (place.Box, place.Slot) ? 0 : s.Box == place.Box ? 1 : 2).ToList();
        var found = await Task.Run(() => places.Select(p => CompareReader.Place(session, document, game, p.Box, p.Slot)?.Place)
            .FirstOrDefault(p => p?.Fingerprint == place.Fingerprint));
        return found is null ? null : entry with { Place = found, Where = ComparePlace.Words(game, found.Box, CompareReader.BoxOf(session, found.Box)) };
    }

    async Task<MonSummary?> ICompareHost.JudgeAsync(CompareEntry entry) =>
        CompareActions.AtHome(entry.Place, DocumentId, inBank: false) ? (await ReadToCompareAsync(entry.Place.Box, entry.Place.Slot, judge: true))?.Summary : null;

    async Task<bool> ICompareHost.DoAsync(CompareEntry entry, CompareWish wish)
    {
        var (box, slot) = (entry.Place.Box, entry.Place.Slot);
        _viewModel.JumpTo(box, slot);
        _canvas.InvalidateSurface();
        switch (wish)
        {
            case CompareWish.Edit:
                await EditAsync();
                return true;
            case CompareWish.Send:
                await ShowMonActionsAsync(slot, "send");
                break;
            case CompareWish.Move:
                // One Pokémon goes in hand, not the marked ones.
                if (_viewModel.SelectMode) ExitSelectMode();
                if (_viewModel.BeginCarry()) return false;
                break;
            case CompareWish.Release:
                await ReleaseSlotAsync(slot, entry.Name);
                break;
        }
        // It left: the marks around it may point at others now.
        if (_viewModel.SelectMode && ComparePlaceOf(box, slot)?.Fingerprint != entry.Place.Fingerprint)
        {
            _marking = false;
            _viewModel.ClearMarksQuietly();
            EndMarks();
        }
        return true;
    }

    Task ICompareHost.MarkAsync(IReadOnlyList<CompareEntry> entries)
    {
        var here = entries.Where(e => CompareActions.AtHome(e.Place, DocumentId, inBank: false)).Select(e => (e.Place.Box, e.Place.Slot)).ToList();
        if (here.Count == 0) return Task.CompletedTask;
        if (!_viewModel.SelectMode) EnterSelectMode();
        _marking = false; // chosen already: A takes them
        _viewModel.ClearMarksQuietly();
        _viewModel.MarkSlots(here);
        _viewModel.JumpTo(here[0].Box, here[0].Slot);
        return Task.CompletedTask;
    }

    OthersPlan ICompareHost.PlanOthers(IReadOnlyList<CompareEntry> all, IReadOnlyCollection<int> kept) => Releases.Plan(all, kept);

    Task<string?> ICompareHost.ReleaseAsync(IReadOnlyList<CompareEntry> all, OthersPlan plan) => Releases.RunAsync(_hostGrid, plan, OpenGameName(_viewModel.ConnectedName));

    private CompareReleases Releases => new(_viewModel, IPlatformApplication.Current!.Services.GetRequiredService<IBankService>());
}
