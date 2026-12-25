using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

// Comparing, from the Bank: who is picked in its boxes, and what a comparison asks it to do with them.
public sealed partial class BankPage : ICompareHost
{
    /// <summary>Where <paramref name="entry"/> lives, for <see cref="CompareFlow"/>: its id follows it from box to box.</summary>
    private ComparePlace ComparePlaceOf(BankEntry entry) => CompareReader.Place(entry, _bank.GetData(entry.Id));

    /// <summary>The same, null when its file can't be read: a menu opens without Compare then, and it can still be released.</summary>
    private ComparePlace? ReadablePlaceOf(BankEntry entry)
    {
        try { return ComparePlaceOf(entry); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    private Task<CompareEntry?> ReadToCompareAsync(Guid id, bool judge) =>
        CompareReader.FromBankAsync(_bank, IPlatformApplication.Current!.Services.GetRequiredService<ISaveEngine>(),
            IPlatformApplication.Current.Services.GetRequiredService<IMonSummaryService>(), id, judge);

    private async Task CompareEntryAsync(BankEntry entry) =>
        SayCompared(await CompareFlow.ChooseAsync(this, ComparePlaceOf(entry), () => ReadToCompareAsync(entry.Id, judge: true)));

    /// <summary>The marked ones, all at once; their marks stay.</summary>
    private async Task CompareMarkedAsync(IReadOnlyList<BankEntry> marked) => SayCompared(await CompareFlow.CompareAsync(this, async () =>
    {
        // Their legality is slow to read for six: the comparison opens without it and fills it in.
        var read = new List<CompareEntry>();
        foreach (var entry in marked)
            if (await ReadToCompareAsync(entry.Id, judge: false) is { } one) read.Add(one);
        return read;
    }));

    private void SayCompared(string? told)
    {
        if (told is not null) _boxViewModel.Status = told;
        RepaintGrid();
    }

    // ── What a comparison asks for ─────────────────────────────────────────

    Grid ICompareHost.CompareGrid => _hostGrid;
    ISpriteService ICompareHost.CompareSprites => _sprites;
    void ICompareHost.Say(string text) => _boxViewModel.Status = text;

    private BankEntry? EntryOf(CompareEntry entry) => _bank.GetAll().FirstOrDefault(e => e.Id == entry.Place.EntryId);

    IReadOnlyList<CompareAction> ICompareHost.ActionsFor(CompareEntry entry) =>
        CompareActions.For(entry.Place, null, inBank: true, HardcoreMode.Guard, EntryOf(entry) is { } own && IsLocked(own.Box));

    string? ICompareHost.Elsewhere(CompareEntry entry) => CompareActions.AtHome(entry.Place, null, inBank: true) ? null : CompareActions.Elsewhere(entry.Place, null);

    string ICompareHost.ToggleLock(CompareEntry entry) => "";

    async Task<CompareEntry?> ICompareHost.FindAsync(CompareEntry entry, bool changed)
    {
        if (EntryOf(entry) is not { } own) return null;
        if (changed) return await ReadToCompareAsync(own.Id, judge: false);
        var place = ComparePlaceOf(own);
        return place.Fingerprint == entry.Place.Fingerprint ? entry with { Place = place, Where = ComparePlace.Words(null, own.Box) } : null;
    }

    async Task<MonSummary?> ICompareHost.JudgeAsync(CompareEntry entry) => entry.Place.EntryId is { } id ? (await ReadToCompareAsync(id, judge: true))?.Summary : null;

    async Task<bool> ICompareHost.DoAsync(CompareEntry entry, CompareWish wish)
    {
        if (EntryOf(entry) is not { } own) return true;
        JumpTo(own);
        switch (wish)
        {
            case CompareWish.Edit:
                await EditEntryAsync(own);
                break;
            case CompareWish.Send:
                await SendToGamePickerAsync(own);
                break;
            case CompareWish.Move:
                await MoveSelectionToBoxAsync([own]);
                break;
            case CompareWish.Release:
                await ReleaseSelectionAsync([own]);
                break;
        }
        return true;
    }

    Task ICompareHost.MarkAsync(IReadOnlyList<CompareEntry> entries)
    {
        var here = entries.Select(EntryOf).OfType<BankEntry>().ToList();
        if (here.Count == 0) return Task.CompletedTask;
        _selecting = false;
        _marked.Clear();
        _anchor = null;
        foreach (var entry in here) _marked.Add((entry.Box, entry.Slot));
        JumpTo(here[0]);
        _boxViewModel.Status = $"{here.Count} marked.";
        return Task.CompletedTask;
    }

    OthersPlan ICompareHost.PlanOthers(IReadOnlyList<CompareEntry> all, IReadOnlyCollection<int> kept) => new CompareReleases(_boxViewModel, _bank).Plan(all, kept);

    async Task<string?> ICompareHost.ReleaseAsync(IReadOnlyList<CompareEntry> all, OthersPlan plan)
    {
        var game = all.Select(e => e.Place.Game).FirstOrDefault(g => g is not null) ?? "the save";
        var told = await new CompareReleases(_boxViewModel, _bank).RunAsync(_hostGrid, plan, game);
        RefreshBoxEntries();
        UpdatePageLabel();
        UpdatePreview();
        return told;
    }
}
