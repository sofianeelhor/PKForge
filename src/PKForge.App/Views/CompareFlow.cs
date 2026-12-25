using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>Where a comparison opens: its page, the one chosen, and those kept so far.</summary>
/// <param name="Side">Who is chosen, by its place in <see cref="CompareTable.Entries"/>.</param>
/// <param name="Again">It comes back after an action: it stands where it was, without its entrance.</param>
internal sealed record CompareStart(ComparePage Page = ComparePage.IVs, int Side = 0, bool Again = false, IReadOnlyList<int>? Kept = null);

/// <summary>What a comparison ends with, and where it was; no answer at all is B.</summary>
/// <param name="Side">Whom the wish is about.</param>
internal sealed record CompareAnswer(CompareWish Wish, int Side, ComparePage Page, IReadOnlyList<int> Kept);

/// <summary>The page a comparison lies over: it reads its own Pokémon again and does what is asked, its usual way.</summary>
internal interface ICompareHost
{
    Grid CompareGrid { get; }
    ISpriteService CompareSprites { get; }

    /// <summary>Another Pokémon can be chosen on the page to join the comparison.</summary>
    bool TakesMore => true;

    /// <summary>A line in the page's own status.</summary>
    void Say(string text);

    /// <summary>What can be done with it from here; nothing when it lives elsewhere.</summary>
    IReadOnlyList<CompareAction> ActionsFor(CompareEntry entry);

    /// <summary>Where it lives when that isn't here ("in the Bank"); null when it is.</summary>
    string? Elsewhere(CompareEntry entry);

    /// <summary>Locks or unlocks it, and says so.</summary>
    string ToggleLock(CompareEntry entry);

    /// <summary>The same Pokémon as it is now, wherever it went on this page; null when it is gone.</summary>
    /// <param name="changed">It was just worked on: whoever stands at its address is it.</param>
    Task<CompareEntry?> FindAsync(CompareEntry entry, bool changed);

    /// <summary>Its summary with its legality.</summary>
    Task<MonSummary?> JudgeAsync(CompareEntry entry);

    /// <summary>Does what was asked with one of its Pokémon. True when the comparison comes back afterwards.</summary>
    Task<bool> DoAsync(CompareEntry entry, CompareWish wish);

    /// <summary>Marks these on the page, for its usual menu.</summary>
    Task MarkAsync(IReadOnlyList<CompareEntry> entries);

    /// <summary>What a release of the others can do from here, and why some stay.</summary>
    OthersPlan PlanOthers(IReadOnlyList<CompareEntry> all, IReadOnlyCollection<int> kept);

    /// <summary>Asks once, then releases those; what came of it, or null when nothing was released.</summary>
    Task<string?> ReleaseAsync(IReadOnlyList<CompareEntry> all, OthersPlan plan);
}

/// <summary>
/// Those compared and all a comparison may ask about them, whichever way it draws them: their
/// values, what can be done with each, its whole summary.
/// </summary>
internal sealed class CompareTable(ICompareHost page, IReadOnlyList<CompareEntry> entries, CompareLevel? oneLevel)
{
    private CompareEntry[] _entries = [.. entries];
    private bool _closed;

    public IReadOnlyList<CompareEntry> Entries => _entries;

    /// <summary>Their stats at one level; null when each stands at its own.</summary>
    public CompareLevel? OneLevel { get; } = oneLevel;

    /// <summary>A legality came in: the values are to be read again. On the UI thread.</summary>
    public event Action? Changed;

    /// <summary>The first two, value by value.</summary>
    public MonComparison Compare() => MonComparison.Build(_entries[0].Summary, _entries[0].Where, _entries[1].Summary, _entries[1].Where, StatsOfTwo);

    /// <summary>What one does better than the other, in words, the best first; empty when it does nothing better.</summary>
    public IReadOnlyList<string> BetterAt(int side) => CompareWords.BetterAt(_entries[side].Summary, _entries[1 - side].Summary, StatsOfTwo, side == 0);

    private CompareStats? StatsOfTwo => OneLevel is { } at ? new(at.Level, at.Stats[0], at.Stats[1]) : null;

    /// <summary>Another one can join them.</summary>
    public bool TakesMore => page.TakesMore;

    /// <summary>What can be done with one of them; nothing when it isn't at home on the page underneath.</summary>
    public IReadOnlyList<CompareAction> ActionsFor(int side) => page.ActionsFor(_entries[side]);

    /// <summary>Where one lives that can't be acted on from here: "in the Bank", "in White 2"; null when it can.</summary>
    public string? Elsewhere(int side) => page.Elsewhere(_entries[side]);

    /// <summary>
    /// Does at once what needs no other page: the lock. Returns what to say, or null when the
    /// comparison must end with the wish and leave it to the page.
    /// </summary>
    public string? DoHere(int side, CompareWish wish) => wish == CompareWish.Lock ? page.ToggleLock(_entries[side]) : null;

    public OthersPlan PlanOthers(IReadOnlyCollection<int> kept) => page.PlanOthers(_entries, kept);

    /// <summary>
    /// One's whole summary over the comparison; L and R there go to the others, in <paramref name="order"/>.
    /// Returns whom it was closed on.
    /// </summary>
    public async Task<int> SummaryAsync(int side, IReadOnlyList<int>? order = null)
    {
        order ??= [.. Enumerable.Range(0, _entries.Length)];
        var at = Math.Max(0, order.ToList().IndexOf(side));
        var deck = new SummaryDeck(order.Count, i => i < order.Count, at, (i, judge) => ReadAsync(order[i], judge),
            _entries.Length == 2 ? "Comparing two" : $"Comparing {_entries.Length}",
            Icon: i => _entries[order[i]].Summary is { IsEgg: false } mon ? new SlotIcon(mon.Species, mon.Form, mon.IsShiny, mon.HeldItem > 0, mon.Traits) : null);
        var closed = await MonSummaryScreen.ShowAsync(page.CompareGrid, page.CompareSprites, deck);
        return order[Math.Clamp(closed.Slot, 0, order.Count - 1)];
    }

    private async Task<MonSummary?> ReadAsync(int side, bool judge)
    {
        if (judge && !_entries[side].Judged) await JudgeAsync(side);
        return _entries[side].Summary;
    }

    /// <summary>Reads the legality of those it is not known of yet, one after the other.</summary>
    public async Task JudgeAllAsync()
    {
        for (var i = 0; i < _entries.Length && !_closed; i++)
            if (!_entries[i].Judged) await JudgeAsync(i);
    }

    private async Task JudgeAsync(int side)
    {
        try
        {
            if (await page.JudgeAsync(_entries[side]) is { } judged) _entries[side] = _entries[side] with { Summary = judged };
            _entries[side] = _entries[side] with { Judged = true };
            if (!_closed) Changed?.Invoke();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Its row keeps its dash; everything else is there.
            AppLog.Error("compare", "a legality could not be read", error);
        }
    }

    public void Close() => _closed = true;
}

/// <summary>
/// "Compare", from a save's boxes and from the Bank: those chosen one after the other wait here,
/// also from one place to the other, and several can be compared at once. Two are drawn as a
/// poster, three to six as a fan; what is asked there is done by the page underneath, and the
/// comparison comes back where it was.
/// </summary>
internal static class CompareFlow
{
    /// <summary>What the menus answer for it.</summary>
    public const string Choice = "Compare";

    private const string Cancelled = "Compare canceled.";
    private static string ChooseAnother => TouchMode.On ? "Now choose the other." : "Choose Compare on another Pokémon, or B to cancel.";

    private static readonly CompareTray Tray = new();
    // Two presses must not read at the same time: the tray is one for the whole app.
    private static bool _busy;

    /// <summary>The menu's row for the Pokémon at <paramref name="place"/>: whom it would be compared with, or that it stops.</summary>
    public static (string Name, string Why) Option(ComparePlace? place)
    {
        if (place is not null && Tray.Holds(place)) return ("Stop comparing", "");
        var with = place is null ? Tray.Words : Tray.WordsFor(place);
        return ("Compare", with is null ? "" : $"with {with}");
    }

    /// <summary>Who waits, for the key bar: "Comparing Pepper", "Comparing 3"; null when nobody does.</summary>
    public static string? Waiting => Tray.Waiting.Count switch { 0 => null, 1 => $"Comparing {Tray.Waiting[0].Name}", var n => $"Comparing {n}" };

    /// <summary>Those who wait for another one, in the order they were chosen.</summary>
    public static IReadOnlyList<CompareEntry> Picked => Tray.Waiting;

    /// <summary>Lets those who wait go. Returns what to say, or null when nobody waited.</summary>
    public static string? Cancel()
    {
        if (Tray.Waiting.Count == 0) return null;
        Tray.Clear();
        return Cancelled;
    }

    /// <summary>
    /// Takes the Pokémon at <paramref name="place"/>: the first waits, the next opens the comparison,
    /// the same one again stops it. Returns what to say, or null.
    /// </summary>
    public static Task<string?> ChooseAsync(ICompareHost page, ComparePlace? place, Func<Task<CompareEntry?>> read) => OnceAsync(async () =>
    {
        if (place is not null && Tray.Holds(place))
        {
            Tray.Remove(place);
            return Tray.Waiting.Count == 0 ? Cancelled : $"{Waiting}. {ChooseAnother}";
        }
        if (await Reading(page, read()) is not { } entry) return "That Pokémon couldn't be read.";
        // Those who wait may have been moved, edited or released since.
        string? gone = null;
        foreach (var one in Tray.Waiting.ToArray())
        {
            if (page.Elsewhere(one) is not null || one.Place.Is(entry.Place)) continue;
            var now = await page.FindAsync(one, changed: false);
            // The one chosen now is the one that waited, moved elsewhere: it isn't compared with itself.
            if (now is null) gone = one.Name;
            if (now is null || now.Place.Is(entry.Place)) Tray.Remove(one.Place);
            else if (!now.Place.Is(one.Place)) Tray.Follow(one.Place, now);
        }
        var answer = Tray.Add(entry);
        if (gone is not null) return Changed(gone);
        if (answer == CompareTrayAnswer.Full) return "Six at most.";
        if (Tray.Waiting.Count < 2) return $"{entry.Name} picked. {ChooseAnother}";
        var (entries, kept) = Tray.Take();
        return await ShowAsync(page, entries, new(Side: entries.Count > 2 ? entries.Count - 1 : 0, Kept: kept));
    });

    /// <summary>Compares two to six marked ones at once; those who waited go on waiting.</summary>
    public static Task<string?> CompareAsync(ICompareHost page, Func<Task<IReadOnlyList<CompareEntry>>> read) => OnceAsync(async () =>
    {
        var entries = await Reading(page, read());
        return entries.Count < 2 ? "Those Pokémon couldn't be read." : await ShowAsync(page, [.. entries.Take(CompareTray.Most)], new());
    });

    private static async Task<string?> OnceAsync(Func<Task<string?>> compare)
    {
        if (_busy) return null;
        _busy = true;
        try { return await compare(); }
        catch (Exception error) when (error is not (OutOfMemoryException or OperationCanceledException))
        {
            // The Bank's menu waits for nobody: said here, or it would be said nowhere.
            AppLog.Error("compare", "the comparison stopped", error);
            return ErrorText.Plain(error);
        }
        finally { _busy = false; }
    }

    private static string Changed(string name) => $"{name} has changed since. Compare it again.";

    /// <summary>Says "Reading…" when it takes long enough to be noticed.</summary>
    private static async Task<T> Reading<T>(ICompareHost page, Task<T> read)
    {
        if (await Task.WhenAny(read, Task.Delay(300)) != read) page.Say("Reading…");
        return await read;
    }

    private static async Task<string?> ShowAsync(ICompareHost page, IReadOnlyList<CompareEntry> entries, CompareStart start)
    {
        var services = IPlatformApplication.Current!.Services;
        while (true)
        {
            var level = await CompareReader.AtOneLevelAsync(entries, services.GetRequiredService<ISaveEngine>(), services.GetRequiredService<IStatPreviewService>());
            var table = new CompareTable(page, entries, level);
            _ = table.JudgeAllAsync();
            var answer = entries.Count == 2 ? await ComparePoster.ShowAsync(page.CompareGrid, page.CompareSprites, table, start)
                : await CompareFan.ShowAsync(page.CompareGrid, page.CompareSprites, table, start);
            table.Close();
            entries = [.. table.Entries];
            if (answer is null) return null;
            var one = entries[answer.Side];
            var back = true;
            switch (answer.Wish)
            {
                case CompareWish.Another:
                    Tray.Put(entries, answer.Kept);
                    return ChooseAnother;
                case CompareWish.MarkOthers:
                    await page.MarkAsync([.. entries.Where((_, i) => !answer.Kept.Contains(i))]);
                    return null;
                case CompareWish.ReleaseOthers:
                    if (await page.ReleaseAsync(entries, page.PlanOthers(entries, answer.Kept)) is { } done) return done;
                    break;
                default:
                    // Never act on another one than the one that was compared.
                    if (await page.FindAsync(one, changed: false) is not { } now || !now.Place.Is(one.Place)) return Changed(one.Name);
                    back = await page.DoAsync(one, answer.Wish);
                    break;
            }
            if (!back) return null;
            // The boxes may have closed up behind it, or it may have left: then its twin is not taken for it.
            // The others are looked for first, each place counts once, and the one acted on is only itself where it was.
            var found = new CompareEntry?[entries.Count];
            foreach (var i in Enumerable.Range(0, entries.Count).OrderBy(i => i == answer.Side))
            {
                var entry = entries[i];
                var still = page.Elsewhere(entry) is not null ? entry : await page.FindAsync(entry, changed: i == answer.Side && answer.Wish == CompareWish.Edit);
                if (still is null || i == answer.Side && !still.Place.Is(entry.Place) || found.Any(f => f?.Place.Is(still.Place) == true)) continue;
                found[i] = still;
            }
            var seats = Enumerable.Range(0, entries.Count).Where(i => found[i] is not null).ToList();
            var left = seats.Select(i => found[i]!).ToList();
            if (left.Count < 2) return null;
            entries = left;
            var side = seats.IndexOf(answer.Side);
            start = new(answer.Page, side >= 0 ? side : Math.Min(answer.Side, left.Count - 1), true, [.. answer.Kept.Select(k => seats.IndexOf(k)).Where(k => k >= 0)]);
        }
    }
}
