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
/// The achievements as a Trainer Passport (<see cref="AchievementsPaint"/>), opened from
/// Home and from the Hall of Fame museum (Y): each category a visa page of ink stamps, the
/// stamp under the cursor in the note on the right page (and on the second screen). The d-pad
/// walks the stamps, L/R turn the page, A puts the cursor on the note, B goes back. A tap picks
/// a tab or a stamp, a second tap on the picked stamp focuses the note, a sideways swipe on the
/// book turns the page. Nothing here writes.
/// </summary>
internal sealed class AchievementsScreen : IPadHandler
{
    // Item sprites trimmed to their pixels: decoded once, kept across openings.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKImage?> Sprites = new(StringComparer.Ordinal);
    private static Task? _warming;
    private static int _warmedTheme = -1;

    // The page turn: whole steps, a frame each.
    private const int TurnSteps = 6;
    private const int TurnFrameMs = 36;

    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AchievementService? _service;
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private readonly float _slop;
    private readonly long _opened = Stopwatch.GetTimestamp();
    private IReadOnlyList<AchievementProgress> _all;
    private List<AchievementTile> _tiles = [];
    private AchievementsHits? _hits;
    private int _category;
    private int _cursor;
    private bool _detail;
    private bool _painted;
    private SKPoint? _press;
    private AchievementsScene? _turning;
    private int _turnStep;
    private int _turnDirection;
    private IDispatcherTimer? _turnTimer;

    /// <summary>Shows the achievements over <paramref name="host"/> until the player goes back.</summary>
    public static async Task ShowAsync(Grid host)
    {
        PerfTrace.Mark("achievements.open");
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
    /// Decodes the sprites and bakes every stamp for the current theme off the UI thread (the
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
                PassportArt.Trim();
                foreach (var category in AchievementsPaint.Categories) Sprite(AchievementsPaint.TabSprite(category));
                PassportArt.Warm(snapshot.Select(p => new AchievementTile(p, Sprite(p.Definition.Icon))));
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
        _canvas.Touch += OnTouch;
        _slop = 10 * (float)Math.Max(1, DeviceDisplay.Current.MainDisplayInfo.Density);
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

        // The lower screen shows the stamp under the cursor until the screen closes.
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
        _turnTimer?.Stop();
        if (_service is not null) _service.Unlocked -= OnUnlocked;
        _claim?.Release();
        if (_second is not null) _second.Achievement = null;
        _host.Remove(_overlay);
    }

    private void OnUnlocked(AchievementEvaluation _) => MainThread.BeginInvokeOnMainThread(Reload);

    private void Reload()
    {
        if (_closed.Task.IsCompleted) return;
        _all = Read(_service);
        var at = _cursor;
        Page(_category);
        _cursor = Math.Clamp(at, 0, Math.Max(0, _tiles.Count - 1));
        LoadReward();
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
        LoadReward();
    }

    /// <summary>The scene of the colour scheme the stamp under the cursor gives (kept once read).</summary>
    private void LoadReward()
    {
        if (Current is { Hidden: false, RewardScene: null, Scheme: { } scheme } tile)
            _tiles[_cursor] = tile with { RewardScene = DsChrome.ThemeArt(scheme.BackdropIn(DateTime.Now.Month)) };
    }

    private int Rows => (_tiles.Count + AchievementsPaint.Columns - 1) / AchievementsPaint.Columns;

    /// <summary>Turns to another category, the page flipping over when motion is on.</summary>
    private void TurnPage(int delta)
    {
        if (delta == 0) return;
        var before = Scene();
        Page(_category + delta);
        _detail = false;
        if (MotionSetting.Decorative)
        {
            _turning = before with { Turning = null };
            _turnStep = 1;
            _turnDirection = Math.Sign(delta);
            _turnTimer ??= CreateTurnTimer();
            _turnTimer.Start();
        }
        Publish();
        _canvas.InvalidateSurface();
    }

    private IDispatcherTimer CreateTurnTimer()
    {
        var timer = _canvas.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(TurnFrameMs);
        timer.Tick += (_, _) =>
        {
            if (++_turnStep >= TurnSteps)
            {
                _turning = null;
                timer.Stop();
            }
            _canvas.InvalidateSurface();
        };
        return timer;
    }

    private void Move(int index)
    {
        if (_tiles.Count == 0) return;
        _cursor = Math.Clamp(index, 0, _tiles.Count - 1);
        LoadReward();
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

    /// <summary>The stamp under the cursor, for the second screen.</summary>
    private void Publish()
    {
        if (_second is not null && _claim is not null) _second.Achievement = Current;
    }

    // ── Art ──

    /// <summary>An item sprite trimmed to its pixels; a missing one falls back to the Poké Ball.</summary>
    internal static SKImage? Sprite(string name) =>
        Sprites.GetOrAdd(name, n => Load(n) ?? (n == AchievementCatalog.FallbackIcon ? null : Sprite(AchievementCatalog.FallbackIcon)));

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
            AppLog.Warn("achievements", $"No stamp sprite {name}: {error.Message}");
            return null;
        }
    }

    private static IReadOnlyList<SKImage?> TabIcons => [.. AchievementsPaint.Categories.Select(c => Sprite(AchievementsPaint.TabSprite(c)))];

    // ── Paint and input ──

    private AchievementsScene Scene() => new(_all, TabIcons, _category, _tiles, _cursor, _detail);

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        var scene = Scene();
        if (_turning is not null) scene = scene with { Turning = _turning, Turn = _turnStep / (float)TurnSteps, TurnDirection = _turnDirection };
        _hits = AchievementsPaint.Paint(args.Surface.Canvas, args.Info, scene, BoxBrowserPage.PixelTypeface());
        if (!_painted)
        {
            _painted = true;
            PerfTrace.Log("achievements.first-paint", Stopwatch.GetElapsedTime(_opened).TotalMilliseconds);
            PerfTrace.Since("achievements.open", "achievements.open-to-paint");
        }
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _press = args.Location;
                return;
            case SKTouchAction.Released when _press is { } start:
                _press = null;
                var dx = args.Location.X - start.X;
                // A sideways swipe on the book turns the page, the way a finger would.
                if (Math.Abs(dx) > _slop * 4 && Math.Abs(dx) > 2 * Math.Abs(args.Location.Y - start.Y) && _hits is { } book && book.Book.Contains(start))
                {
                    TurnPage(dx < 0 ? 1 : -1);
                    return;
                }
                if (Math.Abs(dx) <= _slop && Math.Abs(args.Location.Y - start.Y) <= _slop) Tap(start);
                return;
            case SKTouchAction.Cancelled:
                _press = null;
                return;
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
        if (hits.Note.Contains(point)) Focus(true);
    }

    public bool OnPadButton(PadButton button)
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
            case PadButton.A: Focus(true); return true;
            case PadButton.B when _detail: Focus(false); return true;
            case PadButton.B: _closed.TrySetResult(); return true;
            default: return true; // modal while open
        }
    }
}
