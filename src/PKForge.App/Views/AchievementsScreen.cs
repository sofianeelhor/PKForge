using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Domain.Achievements;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The achievements as a medal box (<see cref="MedalBoxPaint"/>), opened from
/// Home and from the Hall of Fame museum (Y): each category a box of medals in a honeycomb, the
/// medal under the cursor on the sheet on the right (the second screen shows every category). The
/// d-pad walks the medals, L/R change category, A puts the cursor on the sheet, B goes back. A tap
/// picks a category or a medal, a second tap on the picked medal focuses the sheet, a sideways swipe on the
/// box opens the next category. Nothing here writes.
/// </summary>
internal sealed partial class AchievementsScreen : IPadHandler
{
    // Item sprites trimmed to their pixels: decoded once, kept across openings.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKImage?> Sprites = new(StringComparer.Ordinal);
    private static Task? _warming;
    private static int _warmedTheme = -1;

    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AchievementService? _service;
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private readonly FingerTracker _finger = new();
    private readonly long _opened = Stopwatch.GetTimestamp();
    private IReadOnlyList<AchievementProgress> _all;
    private List<AchievementTile> _tiles = [];
    private AchievementsHits? _hits;
    private int _category;
    private int _cursor;
    private bool _detail;
    private bool _painted;

    /// <summary>Shows the achievements over <paramref name="host"/> until the player goes back.</summary>
    public static async Task ShowAsync(Grid host)
    {
        PerfTrace.Mark("achievements.open");
        HomeNews.AchievementsSeen();
        var screen = new AchievementsScreen(host);
        var router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        router?.Push(screen);
        try { await screen._closed.Task; }
        finally
        {
            router?.Remove(screen);
            screen.Close();
        }
    }

    /// <summary>"23/94": earned and shown, for Home's button.</summary>
    public static string Count()
    {
        var all = Read(AchievementService.Current);
        return $"{all.Count(p => p.Unlocked)}/{all.Count}";
    }

    /// <summary>
    /// Decodes the item sprites off the UI thread (the
    /// Home button and the museum call it before the screen can be opened).
    /// </summary>
    public static void Prewarm(IReadOnlyList<AchievementProgress>? all = null)
    {
        // One bake at a time; a later call only finds what is already baked.
        if (_warmedTheme == ColorTheme.Version && _warming is { IsCompleted: false }) return;
        _warmedTheme = ColorTheme.Version;
        all ??= Read(AchievementService.Current);
        var snapshot = all;
        _warming = Task.Run(() =>
        {
            var watch = Stopwatch.StartNew();
            try
            {
                foreach (var category in AchievementsPaint.Categories) Sprite(AchievementsPaint.TabSprite(category));
                foreach (var progress in snapshot) Sprite(progress.Definition.Icon);
                PerfTrace.Log("achievements.prewarm", watch);
            }
            catch (Exception error) { AppLog.Warn("achievements", $"Prewarm failed: {error.Message}"); }
        });
    }

    private AchievementsScreen(Grid host)
    {
        _host = host;
        var services = IPlatformApplication.Current?.Services;
        _service = services?.GetService<AchievementService>();
        _second = services?.GetService<SecondScreenState>();
        _all = Read(_service);
        Prewarm(_all);
        Page(0);

        _canvas.PaintSurface += PaintGuard.Wrap("AchievementsScreen.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("AchievementsScreen.OnTouch", OnTouch);
        if (TouchMode.On) _overlay = Kit.AttachOverlay(host, _canvas);
        else
        {
            var footer = DsChrome.Footer(
                ("◀▶", "Move", null),
                ("LR", "Category", () => OnPadButton(PadButton.R)),
                ("A", "Details", () => OnPadButton(PadButton.A)),
                ("B", "Back", () => OnPadButton(PadButton.B)));
            var screen = new Grid
            {
                Padding = new Thickness(14, 12, 14, 0),
                RowSpacing = 10,
                RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                Children = { _canvas, footer },
            };
            Grid.SetRow(footer, 1);
            _overlay = Kit.AttachOverlay(host, new Grid { Children = { DsChrome.GridBackground(), screen } });
        }

        // The lower screen shows the overview until the screen closes.
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Achievements);
        Publish();
        if (_service is not null)
        {
            _service.Unlocked += OnUnlocked;
            // What the queue is still working on (a scan, a first evaluation) lands a moment later.
            _ = _service.WhenIdle().ContinueWith(_ => MainThread.BeginInvokeOnMainThread(Reload), TaskScheduler.Default);
        }
    }

    private static IReadOnlyList<AchievementProgress> Read(AchievementService? service) =>
        service?.Progress() ?? AchievementRules.Progress(new AchievementBook(), AchievementFacts.Empty);

    private void Close()
    {
        if (_service is not null) _service.Unlocked -= OnUnlocked;
        _claim?.Release();
        if (_second is not null) _second.Achievement = null;
        _host.Remove(_overlay);
        _board?.Free();
    }

    private void OnUnlocked(AchievementEvaluation _) => MainThread.BeginInvokeOnMainThread(Reload);

    private void Reload()
    {
        if (_closed.Task.IsCompleted) return;
        _all = Read(_service);
        var at = _cursor;
        Page(_category);
        _cursor = Math.Clamp(at, 0, Math.Max(0, _tiles.Count - 1));
        Publish();
        _canvas.InvalidateSurface();
    }

    // ── The page and the cursor ──

    private void Page(int category)
    {
        _category = (category + AchievementsPaint.Categories.Count) % AchievementsPaint.Categories.Count;
        var page = AchievementsPaint.Categories[_category];
        _tiles = [.. _all.Where(p => p.Definition.Category == page).Select(p => new AchievementTile(p, Sprite(p.Definition.Icon)))];
        _cursor = 0;
    }

    private int Rows => (_tiles.Count + AchievementsPaint.Columns - 1) / AchievementsPaint.Columns;

    /// <summary>Opens another category.</summary>
    private void TurnPage(int delta)
    {
        if (delta == 0) return;
        Page(_category + delta);
        _detail = false;
        Publish();
        _canvas.InvalidateSurface();
    }

    private void Move(int index)
    {
        if (_tiles.Count == 0) return;
        _cursor = Math.Clamp(index, 0, _tiles.Count - 1);
        Publish();
        _canvas.InvalidateSurface();
    }

    private void Focus(bool detail)
    {
        if (_detail == detail) return;
        _detail = detail;
        _canvas.InvalidateSurface();
    }

    private AchievementTile? Current => _tiles.Count == 0 ? null : _tiles[Math.Clamp(_cursor, 0, _tiles.Count - 1)];

    /// <summary>The medal under the cursor, for the second screen.</summary>
    private void Publish()
    {
        if (_second is not null && _claim is not null) _second.Achievement = Current;
    }

    // ── Art ──

    /// <summary>An item sprite trimmed to its pixels; a missing one falls back to the Poké Ball.</summary>
    internal static SKImage? Sprite(string name) =>
        // The Pokédex's own sprite reads badly on a medal: the blue recorder stands for it.
        Sprites.GetOrAdd(name == "pokedex" ? "vs-recorder" : name, n => Load(n) ?? (n == AchievementCatalog.FallbackIcon ? null : Sprite(AchievementCatalog.FallbackIcon)));

    private static SKImage? Load(string name)
    {
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync($"ui/items/{name}.png").GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            if (bitmap is null) return null;
            var bounds = StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));
            using var whole = SKImage.FromBitmap(bitmap);
            return bounds.Width > 0 ? Kit.SubsetOf(whole, bounds) : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException)
        {
            AppLog.Warn("achievements", $"No medal sprite {name}: {error.Message}");
            return null;
        }
    }

    private static IReadOnlyList<SKImage?> TabIcons => [.. AchievementsPaint.Categories.Select(c => Sprite(AchievementsPaint.TabSprite(c)))];

    /// <summary>The second screen's overview, the category of <paramref name="current"/> lit.</summary>
    internal static void PaintOverview(SKCanvas c, SKImageInfo info, AchievementTile? current)
    {
        var category = current is null ? -1 : AchievementsPaint.Categories.ToList().IndexOf(current.Progress.Definition.Category);
        MedalBoxPaint.PaintOverview(c, info, Read(AchievementService.Current), TabIcons, category);
    }

    // ── Paint and input ──

    private AchievementsScene Scene() => new(_all, TabIcons, _category, _tiles, _cursor, _detail);

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        if (TouchMode.On) Board.Paint(args.Surface.Canvas, args.Info, PaintTouch);
        else _hits = MedalBoxPaint.Paint(args.Surface.Canvas, args.Info, Scene(), BoxBrowserPage.PixelTypeface());
        if (!_painted)
        {
            _painted = true;
            PerfTrace.Log("achievements.first-paint", Stopwatch.GetElapsedTime(_opened).TotalMilliseconds);
            PerfTrace.Since("achievements.open", "achievements.open-to-paint");
        }
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (TouchMode.On) { args.Handled = true; Board.Touch(args); return; }
        switch (_finger.Handle(_canvas, args))
        {
            case FingerResult.Tap: Tap(_finger.Start); return;
            // A sideways swipe on the box opens the next category.
            case FingerResult.SwipeLeft when _hits?.Box.Contains(_finger.Start) == true: TurnPage(1); return;
            case FingerResult.SwipeRight when _hits?.Box.Contains(_finger.Start) == true: TurnPage(-1); return;
        }
    }

    private void Tap(SKPoint point)
    {
        if (_hits is not { } hits) return;
        if (hits.Previous.Contains(point)) { TurnPage(-1); return; }
        if (hits.Next.Contains(point)) { TurnPage(1); return; }
        for (var i = 0; i < hits.Tabs.Count; i++)
            if (hits.Tabs[i].Contains(point)) { if (i != _category) TurnPage(i - _category); return; }
        foreach (var (index, rect) in hits.Tiles)
        {
            if (!rect.Contains(point)) continue;
            if (index == _cursor) Focus(true);
            else { Move(index); Focus(false); }
            return;
        }
        if (hits.Sheet.Contains(point)) Focus(true);
    }

    public bool OnPadButton(PadButton button)
    {
        _board?.Drop();
        var was = _cursor;
        var taken = Press(button);
        // The cursor is where it was: no tick.
        if (_cursor == was) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        const int columns = AchievementsPaint.Columns;
        switch (button)
        {
            case PadButton.Left: Move(_cursor - 1); return true;
            case PadButton.Right: Move(_cursor + 1); return true;
            case PadButton.Up when _cursor >= columns: Move(_cursor - columns); return true;
            case PadButton.Down when _cursor / columns < Rows - 1: Move(_cursor + columns); return true;
            case PadButton.L: TurnPage(-1); return true;
            case PadButton.R: TurnPage(1); return true;
            case PadButton.A when TouchMode.On: return true; // the sheet is never out of reach
            case PadButton.A: Focus(true); return true;
            case PadButton.B when _detail: Focus(false); return true;
            case PadButton.B: _closed.TrySetResult(); return true;
            default: return true; // modal while open
        }
    }
}
