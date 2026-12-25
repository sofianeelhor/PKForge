using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The restore points of every game. Each save is a pile of what was done to it, the latest on top: whatever
/// lies above the cursor is what going back takes off, so it slides away and is struck through as the cursor
/// goes down. Beside it, the save as it was then, against what it is now.
/// </summary>
public sealed partial class BackupHistoryPage : ContentPage, IPadHandler
{
    /// <summary>One choice of the filter.</summary>
    private sealed record Sort(string Name, int Count, RestorePointKind? Kind = null, bool Kept = false)
    {
        public bool Has(BackupInfo point) => Kept ? point.Pinned : Kind is not { } kind || RestorePoints.KindOf(point.ChangeDescription) == kind;
    }

    private readonly RestoreLibrary _library;
    private readonly ISpriteService _sprites;
    private readonly Grid _host;
    private readonly StatusToast _toast = new(foot: true);
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly RestoreLower _lower;
    private readonly VsyncLoop _timer;
    private readonly FingerTracker _finger = new();
    private readonly TouchScroller _scroller;
    // The finger left the pile away from the cursor.
    private bool _loose;

    private IReadOnlyList<RestoreShelfEntry> _shelf = [];
    private SKImage?[] _icons = [];
    private int _at, _cursor;
    private Sort _sort = new("All", 0);
    private bool _loaded, _busy;
    // What the filter lets through, as places in the save's points; and the filter itself while it is open.
    private IReadOnlyList<int> _rows = [];
    private IReadOnlyList<Sort>? _choices;
    private int _choice;

    private readonly Dictionary<string, RestoreState?> _then = [];
    private readonly Dictionary<string, RestoreState?> _now = [];
    private readonly Dictionary<string, RestoreTale> _tales = [];
    private CancellationTokenSource? _reading;
    private int _version;

    /// <summary>The save shown first; else the one that is open, else the one changed last.</summary>
    public string? StartWith { get; set; }

    public BackupHistoryPage(RestoreLibrary library, ISpriteService sprites)
    {
        (_library, _sprites) = (library, sprites);
        _lower = new RestoreLower(sprites);
        Title = "Restore points";
        BackgroundColor = UiTokens.Housing;
        NavigationPage.SetHasNavigationBar(this, false);
        _canvas.PaintSurface += PaintGuard.Wrap("RestorePoints.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("BackupHistoryPage.OnTouch", OnTouch);
        _host = new Grid { Children = { _canvas, _toast } };
        Content = _host;
        _timer = new VsyncLoop(Follow);
        _scroller = new TouchScroller(Dispatcher, () => _scroll * Unit, offset => Drag(offset / Unit), () => MostScroll * Unit, () => Room * Unit,
            () => SKRect.Empty, FingerTracker.Slop(), grabWidth: 0, at => _choices is null && _page is { } page && page.ToArt(at) is var art && art.X < Edge(page, art.Y));
        Dress();
    }

    private RestoreShelfEntry? Here => _at < _shelf.Count ? _shelf[_at] : null;
    private BackupInfo? Point => _cursor < _rows.Count ? Here!.Points[_rows[_cursor]] : null;

    private SecondScreenClaim? _claim;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        TouchMode.Changed += Dress;
        Dress();
        var services = IPlatformApplication.Current?.Services;
        services?.GetService<GamepadRouter>()?.Push(this);
        if (services?.GetService<SecondScreenState>() is { } second)
        {
            second.RestoreLower = _lower;
            (_claim ??= second.Routes.CreateClaim(SecondScreenOwner.RestorePoints)).Activate();
        }
        _ = GuardAsync(LoadAsync);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _reading?.Cancel();
        _timer.Stop();
        _scroller.Stop();
        TouchMode.Changed -= Dress;
        DropTouch();
        var services = IPlatformApplication.Current?.Services;
        services?.GetService<GamepadRouter>()?.Remove(this);
        _claim?.Release();
        if (services?.GetService<SecondScreenState>() is { } second) second.RestoreLower = null;
    }

    private async Task GuardAsync(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("restore", "The restore points page failed", error);
            _toast.Show(ErrorText.Plain(error));
        }
    }

    // ── What is shown ──────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        // Read again after going back or keeping one: the same save, and the same point where it can.
        var (save, point) = (Here?.Save?.DocumentId ?? StartWith, Point?.BackupId);
        _shelf = await _library.ShelfAsync();
        _icons = new SKImage?[_shelf.Count];
        _loaded = true;
        int Find(string? id) => id is null ? -1 : _shelf.ToList().FindIndex(entry => entry.Save?.DocumentId == id);
        var found = Find(save);
        _at = Math.Max(0, found >= 0 ? found : Find(_library.Open));
        Sift(point);
        Settle();
        for (var i = 0; i < _shelf.Count; i++)
        {
            _icons[i] = _shelf[i].Save is { } known ? await GameIcons.OfAsync(known) : await GameIcons.OfAsync(_shelf[i].Game);
            Repaint();
        }
    }

    /// <summary>Lays out the rows the filter lets through, with the cursor on a point when it is one of them.</summary>
    private void Sift(string? point = null, bool atOnce = false)
    {
        var points = Here?.Points ?? [];
        _rows = [.. Enumerable.Range(0, points.Count).Where(i => _sort.Has(points[i]))];
        // Its last point of this kind is gone: everything again.
        if (_rows.Count == 0 && points.Count > 0)
        {
            _sort = new Sort("All", points.Count);
            _rows = [.. Enumerable.Range(0, points.Count)];
        }
        _cursor = point is null ? 0 : Math.Max(0, _rows.ToList().FindIndex(i => points[i].BackupId == point));
        (_loose, _reveal) = (false, true);
        Lay();
        Tell();
        _reading?.Cancel();
        _reading = new CancellationTokenSource();
        var token = _reading.Token;
        _ = GuardAsync(() => ReadAsync(token, atOnce));
    }

    private IReadOnlyList<Sort> Sorts()
    {
        var points = Here?.Points ?? [];
        var sorts = new List<Sort> { new("All", points.Count) };
        if (points.Count(p => p.Pinned) is > 0 and var kept) sorts.Add(new("Kept", kept, Kept: true));
        sorts.AddRange(points.GroupBy(p => RestorePoints.KindOf(p.ChangeDescription)).OrderByDescending(g => g.Count()).Select(g => new Sort(RestorePoints.Label(g.Key), g.Count(), g.Key)));
        return sorts;
    }

    /// <summary>Reads the save at each point, the ones nearest the cursor first: its team and numbers, and who each change was about.</summary>
    private async Task ReadAsync(CancellationToken token, bool atOnce)
    {
        if (Here is not { } entry) return;
        // Going through the games quickly reads none of those passed. A finger chose this one.
        if (!atOnce) await Task.Delay(120, token);
        if (entry.Save is { } save && !_now.ContainsKey(save.DocumentId))
        {
            var now = await _library.NowAsync(save, token);
            token.ThrowIfCancellationRequested();
            _now[save.DocumentId] = now;
            Told(entry, 0);
        }
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var near = _rows.Count > 0 ? _rows[_cursor] : 0;
            var next = Enumerable.Range(0, entry.Points.Count).Where(i => !_then.ContainsKey(entry.Points[i].BackupId)).OrderBy(i => Math.Abs(i - near)).FirstOrDefault(-1);
            if (next < 0) break;
            var state = await _library.ThenAsync(entry.Save, entry.Points[next], token);
            token.ThrowIfCancellationRequested();
            _then[entry.Points[next].BackupId] = state;
            Told(entry, next);
            Told(entry, next + 1);
        }
        // Who each change was about is known: the boxes themselves are not needed any more.
        foreach (var point in entry.Points)
            if (_then[point.BackupId] is { Slots.Count: > 0 } state) _then[point.BackupId] = state with { Slots = [] };
    }

    /// <summary>Tells a point again once the save before and after its change are both read.</summary>
    private void Told(RestoreShelfEntry entry, int index)
    {
        if (index < entry.Points.Count)
        {
            var id = entry.Points[index].BackupId;
            var after = index > 0 ? _then.GetValueOrDefault(entry.Points[index - 1].BackupId) : entry.Save is { } save ? _now.GetValueOrDefault(save.DocumentId) : null;
            if (_then.GetValueOrDefault(id) is { Slots.Count: > 0 } then) _tales[id] = RestoreTales.Tell(entry.Points[index].ChangeDescription, _library.SpeciesNames, then, after is { Slots.Count: > 0 } ? after : null);
        }
        Tell();
    }

    private RestoreTale TaleOf(BackupInfo point)
    {
        if (!_tales.TryGetValue(point.BackupId, out var tale)) _tales[point.BackupId] = tale = RestoreTales.Tell(point.ChangeDescription, _library.SpeciesNames);
        return tale;
    }

    /// <summary>Something shown changed: both screens follow.</summary>
    private void Tell()
    {
        _version++;
        _lower.Show(Point is { } point ? _then.GetValueOrDefault(point.BackupId) : null, Point is { } on ? Moment(on) : "", !_loaded || Point is { } p && !_then.ContainsKey(p.BackupId));
        Repaint();
    }

    private void Repaint()
    {
        if (TouchMode.On) _board?.Redraw(); else _canvas.InvalidateSurface();
    }

    /// <summary>"Today, 15:40"; the date once it is older than yesterday.</summary>
    private static string Moment(BackupInfo point) => $"{Day(point)}, {Hour(point)}";
    private static string Hour(BackupInfo point) => point.CreatedUtc.ToLocalTime().ToString("H:mm", System.Globalization.CultureInfo.InvariantCulture);
    private static string Day(BackupInfo point)
    {
        var (day, today) = (point.CreatedUtc.ToLocalTime().Date, DateTime.Now.Date);
        return (today - day).Days switch
        {
            <= 0 => "Today",
            1 => "Yesterday",
            _ => day.ToString(day.Year == today.Year ? "MMM d" : "MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    // ── What is done ───────────────────────────────────────────────────────

    /// <summary>A point whose bytes are no save: going back to it is always refused, so it isn't offered.</summary>
    private bool Unreadable(BackupInfo point) => _then.TryGetValue(point.BackupId, out var then) && then is null;

    private async Task GoBackAsync()
    {
        if (_busy || Here is not { } entry || Point is not { } point) return;
        if (Unreadable(point))
        {
            _toast.Show("This one can't be read.");
            return;
        }
        if (entry.TargetOf(point) is not { } save)
        {
            _toast.Show("PKForge can't find this save's file.");
            return;
        }
        _busy = true;
        try
        {
            var undone = entry.UndoneBy(_rows[_cursor]);
            var told = undone switch { 0 => "Everything done since then is undone.", 1 => "This undoes 1 change.", _ => $"This undoes {undone} changes." };
            if (!await RestoreQuestions.ConfirmAsync(_host, point, () => _library.ComingBackAsync(save, point), $"{told} {Name(entry)} as it is now stays in the pile, so you can come back to it.", Moment(point), _then.GetValueOrDefault(point.BackupId)?.Team, _sprites)) return;
            var overlay = LoadingOverlay.Show(_host, TouchMode.On ? "Restoring…" : "Going back…");
            bool changed;
            try
            {
                changed = await _library.GoBackAsync(save, point);
                // It can be read again: a scan finds it, and the page stays on it.
                if (changed && entry.Save is null) await _library.FindAgainAsync();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Error("restore", "Going back failed", error);
                _toast.Show($"Not restored. {ErrorText.Plain(error)}");
                return;
            }
            finally { overlay.Close(); }
            if (!changed)
            {
                _toast.Show("Nothing to undo: the save is already like this.");
                return;
            }
            // The first row is now the way back; the others are told against the save as it has become.
            _now.Remove(save.DocumentId);
            _sort = new Sort("All", 0);
            _cursor = _rows.Count;
            if (entry.Save is null) StartWith = save.DocumentId;
            await LoadAsync();
            _toast.Show($"{Name(entry)} is back to {Moment(point)}.");
        }
        finally { _busy = false; }
    }

    private async Task KeepAsync()
    {
        if (_busy || Point is not { } point) return;
        _busy = true;
        try
        {
            await _library.KeepAsync(point, !point.Pinned);
            await LoadAsync();
            _toast.Show(point.Pinned ? "It can make room for newer ones again." : "Kept: newer ones won't push it out.");
        }
        finally { _busy = false; }
    }

    private void Turn(int by, bool atOnce = false)
    {
        if (_shelf.Count < 2) return;
        _scroller.Stop();
        _at = (_at + by + _shelf.Count) % _shelf.Count;
        _sort = new Sort("All", 0);
        Sift(atOnce: atOnce);
        Settle();
    }

    private void Move(int to)
    {
        to = Math.Clamp(to, 0, Math.Max(0, _rows.Count - 1));
        if (to == _cursor && !_loose) return;
        _scroller.Stop();
        (_loose, _reveal) = (false, true);
        _cursor = to;
        Tell();
        if (MotionSetting.Any) _timer.Start(); else Settle();
    }

    public bool OnPadButton(PadButton button)
    {
        DropTouch();
        var was = (_choice, _cursor);
        var taken = Press(button);
        // The cursor is where it was: no tick.
        if ((_choice, _cursor) == was) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        if (_choices is { } choices)
        {
            switch (button)
            {
                case PadButton.Up: _choice = (_choice + choices.Count - 1) % choices.Count; break;
                case PadButton.Down: _choice = (_choice + 1) % choices.Count; break;
                case PadButton.A: Choose(_choice); break;
                case PadButton.B or PadButton.Select: _choices = null; MenuSounds.Closed(choices); break;
            }
            Tell();
            return true;
        }
        switch (button)
        {
            case PadButton.Up: Move(Next(-1)); break;
            case PadButton.Down: Move(Next(1)); break;
            case PadButton.L: Turn(-1); break;
            case PadButton.R: Turn(1); break;
            case PadButton.A: _ = GuardAsync(GoBackAsync); break;
            case PadButton.Y: _ = GuardAsync(KeepAsync); break;
            case PadButton.Select when _rows.Count > 0:
                _choices = Sorts();
                MenuSounds.Play(MenuSound.Open);
                _choice = Math.Max(0, _choices.ToList().FindIndex(s => s.Kind == _sort.Kind && s.Kept == _sort.Kept));
                Tell();
                break;
            case PadButton.B: _ = Navigation.PopAsync(); break;
        }
        return true;
    }

    private void Choose(int choice)
    {
        _sort = _choices![choice];
        MenuSounds.Closed(_choices);
        _choices = null;
        _scroller.Stop();
        Sift(Point?.BackupId);
        Settle();
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    private float Unit => _page?.Unit ?? 1;
    private float Room => _page is { } page ? Foot(page) - First : 0;
    private float MostScroll => _rows.Count == 0 ? 0 : Math.Max(0, _tall - Room);

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_page is not { } page) return;
        // The pile stops where the finger lands on it.
        if (args.ActionType == SKTouchAction.Pressed && _timer.IsRunning && page.ToArt(args.Location) is var on && on.X < Edge(page, on.Y)) Halt();
        var result = _finger.Handle(_canvas, args);
        var tapped = _scroller.Handle(args);
        if (result is FingerResult.SwipeLeft or FingerResult.SwipeRight && _choices is null) Turn(result == FingerResult.SwipeLeft ? 1 : -1, atOnce: true);
        else if (tapped is { } at) Tap(page.ToArt(at));
    }

    /// <summary>The pile moves under the finger; the cursor and the moment beside it stay on their point.</summary>
    private void Drag(float to)
    {
        if (MathF.Abs(to - _scroll) < 0.01f) return;
        if (_timer.IsRunning) Halt();
        (_scroll, _loose) = (to, true);
        Repaint();
    }

    private void Halt()
    {
        _timer.Stop();
        (_undone, _loose) = (_cursor, true);
        Repaint();
    }

    /// <summary>The pile and the line of what is undone go to the cursor, by the time that really passed.</summary>
    private bool Follow(float elapsed)
    {
        var goal = Goal();
        _scroll += (goal - _scroll) * (1 - MathF.Pow(0.7f, elapsed / 16));
        _undone += (_cursor - _undone) * (1 - MathF.Pow(0.66f, elapsed / 16));
        var there = MathF.Abs(goal - _scroll) < 0.4f && MathF.Abs(_cursor - _undone) < 0.02f;
        if (there) Settle(); else Repaint();
        return !there;
    }

    /// <summary>The row after the cursor's, or the nearest in sight when the finger moved the pile away from it.</summary>
    private int Next(int by)
    {
        if (TouchMode.On) return NextInSight(by);
        if (!_loose || _page is not { } page) return _cursor + by;
        var seen = Enumerable.Range(0, _rows.Count).Where(i => TopOf(i) >= Under && TopOf(i) + High <= Foot(page)).ToList();
        return seen.Count == 0 || seen.Contains(_cursor) ? _cursor + by : _cursor < seen[0] ? seen[0] : seen[^1];
    }

    private void Tap(SKPoint at)
    {
        if (HitAt(at) is { } hit)
            switch (hit.Kind)
            {
                case "game": if (hit.Index != _at) Turn(hit.Index - _at, atOnce: true); return;
                case "go": OnPadButton(PadButton.A); return;
                case "sort": Choose(hit.Index); return;
                case "key:A": OnPadButton(PadButton.A); return;
                case "key:B": OnPadButton(PadButton.B); return;
                case "key:Y": OnPadButton(PadButton.Y); return;
                case "key:−": OnPadButton(PadButton.Select); return;
                case "key:L": OnPadButton(PadButton.L); return;
                case "key:LR" when hit.Index < 0: OnPadButton(PadButton.L); return;
                case "key:R" or "key:LR": OnPadButton(PadButton.R); return;
            }
        if (_choices is not null) { OnPadButton(PadButton.B); return; }
        if (RowAt(at) is { } row) Move(row);
    }
}
