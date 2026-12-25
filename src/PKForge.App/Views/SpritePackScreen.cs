using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The sprite packs, painted by <see cref="SpritePackPaint"/>: each pack with a few of its own
/// pictures shown large, its size, what is on this device and an ACTIVE mark, and the download
/// drawn on its card. Up/Down choose a pack, A downloads or stops it, Y deletes it,
/// B leaves (pausing a download, which resumes where it left off).
/// Touch: a tap selects a pack, a second tap on it does what A does.
/// </summary>
public sealed partial class SpritePackScreen : IPadHandler
{
    private static readonly string[] ItemSamples = ["Master Ball", "Rare Candy", "Leftovers", "Moon Stone"];
    private static readonly int[] OldSamples = [6, 25, 94, 448];
    private static readonly int[] IconSamples = [25, 6, 94, 448, 150];

    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly SpritePackDownloader _downloader;
    private readonly ISpriteService? _sprites;
    private readonly Action<string> _status;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FingerTracker _finger = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<int, SKImage?> _fronts = [];
    private readonly Dictionary<int, SKImage?> _icons = [];
    private readonly Dictionary<string, SKImage?> _items = [];
    private IReadOnlyList<SpritePackDownloader.PackStatus> _packs = [];
    private SpritePackHits? _hits;
    private int _cursor;
    private string? _note = "Reading what is on this device…";
    private string? _running;
    private double _progress;
    private string? _progressText;
    private CancellationTokenSource? _cancel;
    private bool _busyMenu;
    private bool _isClosed;

    /// <summary>Opens the screen over <paramref name="host"/>.</summary>
    public static Task ShowAsync(Grid host, SpritePackDownloader downloader, Action<string> status)
    {
        var screen = new SpritePackScreen(host, downloader, status);
        _ = screen.RefreshAsync();
        return screen._closed.Task;
    }

    private SpritePackScreen(Grid host, SpritePackDownloader downloader, Action<string> status)
    {
        _host = host;
        _downloader = downloader;
        _status = status;
        _sprites = IPlatformApplication.Current?.Services.GetService<ISpriteService>();
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _canvas.PaintSurface += PaintGuard.Wrap("SpritePackScreen.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("SpritePackScreen.OnTouch", OnTouch);
        _overlay = Kit.AttachOverlay(host, _canvas);
        _router?.Push(this);
    }

    private async Task RefreshAsync(string note = "")
    {
        try
        {
            _packs = await Task.Run(_downloader.Packs);
            _note = note;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _note = $"Couldn't read the packs. {Domain.ErrorText.Plain(error)}";
        }
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _packs.Count - 1));
        _canvas.InvalidateSurface();
    }

    private SKImage? Front(int species)
    {
        if (_fronts.TryGetValue(species, out var cached)) return cached;
        if (_sprites is null || !_sprites.TryGetShowdownFront(new SpriteLook(species, 0, false), Redraw, out var bitmap)) return null;
        return _fronts[species] = bitmap is null ? null : SKImage.FromBitmap(bitmap);
    }

    private SKImage? Item(string name)
    {
        if (_items.TryGetValue(name, out var cached)) return cached;
        _items[name] = null;
        _ = LoadAsync();
        return null;

        async Task LoadAsync()
        {
            if (await ItemArt.GetAsync(name) is not { } path || await Task.Run(() => SKBitmap.Decode(path) is { } read ? SKImage.FromBitmap(GiftArt.Small(read)) : null) is not { } picture) return;
            _items[name] = picture;
            Redraw();
        }
    }

    private SKImage? Icon(int species, bool bdsp)
    {
        if (_icons.TryGetValue(species, out var cached)) return cached;
        if (_sprites is null) return null;
        var look = new SpriteLook(species, 0, false);
        // The add-on's own icon once it is here; Showdown's box icon as a stand-in until then.
        if (bdsp)
        {
            if (!_sprites.TryGetBdspIcon(look, Redraw, out var icon)) return null;
            if (icon is not null) return _icons[species] = SKImage.FromBitmap(icon);
        }
        if (!_sprites.TryGetShowdownIcon(look, Redraw, out var sheet, out var cell)) return null;
        if (sheet is null) return _icons[species] = null;
        var bounds = StoragePaint.OpaqueBounds(sheet, cell);
        using var whole = SKImage.FromBitmap(sheet);
        return _icons[species] = Kit.SubsetOf(whole, bounds.IsEmpty ? cell : bounds);
    }

    private void Redraw() => MainThread.BeginInvokeOnMainThread(() => { _board?.Stir(); _canvas.InvalidateSurface(); });

    private SpritePackCard Card(SpritePackDownloader.PackStatus pack)
    {
        var stateText = pack.Installed ? "Downloaded" : "Not downloaded";
        IReadOnlyList<SKImage?> samples = pack.Name switch
        {
            SpritePackDownloader.ItemIcons => [.. ItemSamples.Select(Item)],
            SpritePackDownloader.OldSprites => [.. OldSamples.Select(Front)],
            _ => [.. IconSamples.Select(s => Icon(s, pack.Installed))],
        };
        var running = _running == pack.Name;
        return new SpritePackCard(pack.Name, pack.About, $"~{Math.Max(1, pack.Bytes >> 20)} MB", pack.Installed, stateText, samples,
            running ? _progress : null, running ? _progressText ?? "Starting…" : null);
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (TouchMode.On) { Board.Paint(canvas, args.Info, PaintTouch); return; }
        PksmPaint.LogoGrid(canvas, new SKRect(0, 0, args.Info.Width, args.Info.Height));
        var scene = new SpritePackScene([.. _packs.Select(Card)], _cursor, _note);
        _hits = SpritePackPaint.Paint(canvas, args.Info, scene, BoxBrowserPage.PixelTypeface());
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (TouchMode.On) { args.Handled = true; _frame?.Hide(); Board.Touch(args); return; }
        if (_finger.Tap(_canvas, args) is not { } at || _hits is not { } hits || _busyMenu) return;
        if (hits.Leave.Contains(at)) { Close(); return; }
        if (hits.Primary.Contains(at)) { Primary(); return; }
        if (hits.Delete.Contains(at)) { _ = DeleteAsync(); return; }
        for (var i = 0; i < hits.Cards.Count; i++)
        {
            if (!hits.Cards[i].Contains(at)) continue;
            var index = hits.First + i;
            // Tap selects; a second tap on the selected pack does what A does.
            if (index == _cursor) Primary();
            else { _cursor = index; _canvas.InvalidateSurface(); }
            return;
        }
    }

    public bool OnPadButton(PadButton button)
    {
        var was = _cursor;
        var taken = Press(button);
        // The cursor is where it was: no tick.
        if (_cursor == was) _router?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        if (_busyMenu) return true;
        if (TouchMode.On)
        {
            Board.Drop();
            if (button == PadButton.B) Close();
            else if (!(_frame ??= new(Board)).Press(button)) _router?.Still();
            return true;
        }
        switch (button)
        {
            case PadButton.Up: Move(-1); return true;
            case PadButton.Down: Move(1); return true;
            case PadButton.A: Primary(); return true;
            case PadButton.X: _ = DeleteAsync(); return true;
            case PadButton.B: Close(); return true;
            default: return true; // the screen owns the pad while open
        }
    }

    private void Move(int delta)
    {
        if (_packs.Count == 0) return;
        _cursor = Math.Clamp(_cursor + delta, 0, _packs.Count - 1);
        _canvas.InvalidateSurface();
    }

    private void Primary()
    {
        if ((uint)_cursor >= (uint)_packs.Count) return;
        var pack = _packs[_cursor];
        if (_running == pack.Name) { _cancel?.Cancel(); return; }
        if (_running is not null)
        {
            _note = $"{_running} is downloading; one pack at a time.";
            _canvas.InvalidateSurface();
            return;
        }
        if (!pack.Installed) Start(pack.Name);
    }

    private void Start(string name) => _ = RunAsync(name);

    private async Task RunAsync(string name)
    {
        _running = name;
        _note = "";
        _progress = 0;
        _progressText = "Starting…";
        _cancel = new CancellationTokenSource();
        _canvas.InvalidateSurface();
        var stopped = "";
        try
        {
            await Task.Run(() => _downloader.RunPackAsync(name, (text, fraction) => MainThread.BeginInvokeOnMainThread(() =>
            {
                _progressText = text;
                _progress = Math.Clamp(fraction, 0, 1);
                if (!_isClosed) _canvas.InvalidateSurface();
            }), _cancel.Token));
            _status($"{name} downloaded.");
        }
        catch (OperationCanceledException)
        {
            _status($"{name} paused.");
        }
        catch (Exception error)
        {
            stopped = Domain.ErrorText.Plain(error);
            _status(stopped);
            AppLog.Warn("sprites", $"{name} stopped: {error.Message}");
        }
        finally
        {
            _running = null;
            _cancel?.Dispose();
            _cancel = null;
            ClearIcons();
        }
        if (!_isClosed) await RefreshAsync(stopped);
    }

    private async Task DeleteAsync()
    {
        if ((uint)_cursor >= (uint)_packs.Count) return;
        var pack = _packs[_cursor];
        if (_running is not null || !pack.Installed) return;
        _busyMenu = true;
        bool sure;
        try
        {
            sure = await PadMenu.ConfirmAsync(_host, $"Delete {pack.Name}?",
                $"Frees about {Math.Max(1, pack.Bytes >> 20)} MB." + pack.Name switch
                {
                    SpritePackDownloader.ItemIcons => " Item icons will need a connection.",
                    SpritePackDownloader.OldSprites => " Nothing in PKForge changes.",
                    _ => " Boxes go back to the pixel sprites.",
                },
                "Delete");
        }
        finally { _busyMenu = false; }
        if (!sure) return;
        await Task.Run(() => _downloader.DeletePack(pack.Name));
        ClearIcons();
        _status($"{pack.Name} deleted.");
        await RefreshAsync();
    }

    private void Close()
    {
        if (_isClosed) return;
        // Leaving pauses a download: it resumes where it left off.
        _isClosed = true;
        _cancel?.Cancel();
        _router?.Remove(this);
        _host.Remove(_overlay);
        ClearIcons();
        _board?.Free();
        foreach (var image in _fronts.Values) image?.Dispose();
        _fronts.Clear();
        _closed.TrySetResult();
    }

    /// <summary>Drops the icons made from the packs (they change with a download or a delete);
    /// each is drawn again, from the new files, on the next frame.</summary>
    private void ClearIcons()
    {
        foreach (var image in _icons.Values) image?.Dispose();
        _icons.Clear();
    }
}
