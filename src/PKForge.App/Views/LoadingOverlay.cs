using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The waiting bar: a small plate in the bottom-right corner over the page it waits on, a
/// Pokémon hopping in its cap, what is happening, how far along, and a thin gauge. While it
/// waits, the legend only says how to stop it. Non-blocking cancel; closes itself when the
/// caller reports completion.
/// </summary>
public sealed partial class LoadingOverlay
{
    private const float Right = 44, Bottom = 12, Cap = 104, TitleSize = 32, NoteSize = 26, MinWidth = 560, MaxWidth = 1100;
    private static readonly int[] Walkers = [25, 133, 175, 39, 52, 54, 7, 4, 1, 152, 158, 255];
    private static readonly Random Pick = new();
    // The EXP bar's blue: the same on every theme, like the games' own.
    private static readonly SKColor FillTop = new(0x58, 0xC8, 0xFF), FillBottom = new(0x28, 0x96, 0xE8);

    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly string _title;
    private readonly string? _note;
    private readonly IDispatcherTimer _timer;
    private readonly PadOverlay _pad;
    private string _count = "";
    private double? _fraction;
    private int _tick;
    private int _species = Walkers[Pick.Next(Walkers.Length)];
    private SKImage? _sprite;
    private int _spriteSpecies = -1;
    private bool _closed;
    private readonly HashSet<Element> _above = [];

    public CancellationTokenSource Cancellation { get; } = new();

    public static LoadingOverlay Show(Grid host, string title, string? subtitle = null) => new(host, title, subtitle);

    private LoadingOverlay(Grid host, string title, string? subtitle)
    {
        _host = host;
        _title = Tidy(title);
        _note = string.IsNullOrWhiteSpace(subtitle) ? null : subtitle.Trim();

        _canvas.PaintSurface += PaintGuard.Wrap("Loading bar", (_, e) => Paint(e.Surface.Canvas, e.Info));
        _canvas.Touch += TouchGuard.Wrap("LoadingOverlay.OnTouch", OnTouch);

        var scrim = Kit.Scrim();
        if (_touch) _overlay = new Grid { Children = { scrim, _canvas } };
        else
        {
            var legend = Kit.HintBar(("B", "Cancel", Cancel));
            _overlay = new Grid
            {
                RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                Children = { scrim, _canvas, legend },
            };
            Grid.SetRowSpan(scrim, 2);
            Grid.SetRow(legend, 1);
        }
        host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(host);
        host.ChildAdded += OnHostChildAdded;
        host.ChildRemoved += OnHostChildRemoved;
        // A fade only: a pop-in scaled from the screen's middle would slide the corner bar.
        if (Services.MotionSetting.Level != Services.MotionLevel.Off)
        {
            _canvas.Opacity = 0;
            _ = _canvas.FadeToAsync(1, 130, Easing.CubicOut);
        }

        // B stops it; A does nothing, so a stray press never throws the work away.
        _pad = new PadOverlay(Cancel, () => { }, silent: true);

        _timer = _canvas.Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(90);
        _timer.Tick += (_, _) =>
        {
            _tick++;
            if (_tick % 60 == 0) _species = Walkers[Pick.Next(Walkers.Length)];
            _canvas.InvalidateSurface();
        };
        _timer.Start();
    }

    public void Report(int done, int total) => MainThread.BeginInvokeOnMainThread(() =>
    {
        _count = $"{done} / {total}";
        _fraction = total == 0 ? 0 : (double)done / total;
        _canvas.InvalidateSurface();
    });

    public void Close() => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        _host.ChildAdded -= OnHostChildAdded;
        _host.ChildRemoved -= OnHostChildRemoved;
        _host.Remove(_overlay);
        _pad.Dispose();
        _board?.Free();
        _sprite?.Dispose();
        _sprite = null;
    });

    private void Cancel()
    {
        if (Cancellation.IsCancellationRequested) return;
        MenuSounds.Play(MenuSound.Cancel);
        Cancellation.Cancel();
    }

    // A menu opened over the bar (most often the result, shown before the caller closes the bar)
    // hides it, so its Cancel never sits under the answer; the bar comes back if the work goes on.
    private void OnHostChildAdded(object? sender, ElementEventArgs e)
    {
        if (e.Element == _overlay || e.Element is StatusToast or AchievementAwardView) return;
        _above.Add(e.Element);
        _overlay.IsVisible = false;
    }

    private void OnHostChildRemoved(object? sender, ElementEventArgs e)
    {
        if (!_above.Remove(e.Element) || _above.Count > 0 || _closed) return;
        _overlay.IsVisible = true;
    }

    /// <summary>The bar's title without its trailing ellipsis: the hopping Pokémon already says it's busy.</summary>
    private static string Tidy(string title)
    {
        var t = title.Trim();
        if (t.EndsWith('…')) t = t[..^1];
        else if (t.EndsWith("...", StringComparison.Ordinal)) t = t[..^3];
        return t.TrimEnd();
    }

    private void Paint(SKCanvas c, SKImageInfo info)
    {
        c.Clear(SKColors.Transparent);
        if (_touch) { Board.Paint(c, info, PaintTouch); return; }
        var unit = info.Width / UiScale.DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var count = _count;
        var countWidth = count.Length == 0 ? 0 : SummaryInk.Width(count, TitleSize) + 36;
        var textWidth = MathF.Max(SummaryInk.Width(_title, TitleSize) + countWidth, _note is null ? 0 : SummaryInk.Width(_note, NoteSize));
        var width = Math.Clamp(Cap + 30 + textWidth + 34 + 40, MinWidth, MaxWidth);
        var tall = _note is null ? 104 : 136;
        var r = new SKRect(UiScale.DesignWidth - Right - width, height - Bottom - tall, UiScale.DesignWidth - Right, height - Bottom);
        var box = MenuPaint.Plate(c, r, selected: false, cap: Cap);

        Walker(c, box);

        var x = box.Left + Cap + 12;
        var right = box.Right - 28;
        var title = SummaryInk.Fit(_title, TitleSize, right - x - countWidth);
        MenuPaint.Shadowed(c, title, x, SummaryInk.Center(box.Top + 30, TitleSize), TitleSize, Pksm.Ink);
        if (count.Length > 0)
            MenuPaint.Shadowed(c, count, right, SummaryInk.Center(box.Top + 30, TitleSize), TitleSize, Pksm.Ink, SKTextAlign.Right);
        if (_note is { } note)
            MenuPaint.Shadowed(c, SummaryInk.Fit(note, NoteSize, right - x), x, SummaryInk.Center(box.Top + 64, NoteSize), NoteSize, Pksm.InkSoft);

        var gaugeTop = box.Bottom - 26;
        Gauge(c, new SKRect(x, gaugeTop, right - MenuPaint.Slant, gaugeTop + 10));

        c.Restore();
    }

    /// <summary>The Pokémon in the cap, hopping on its shadow; it changes now and then.</summary>
    private void Walker(SKCanvas c, MenuPaint.PlateBox box)
    {
        if (!Ready() || _sprite is null) return;

        var cx = box.Left + (Cap - MenuPaint.Slant) / 2;
        var feet = box.Bottom - 12;
        using (var shadow = new SKPaint { Color = PksmPaint.Mix(ColorTheme.Current.Well, SKColors.Black, 0.5f), IsAntialias = true })
            c.DrawOval(new SKRect(cx - 24, feet - 6, cx + 24, feet + 4), shadow);

        var fit = MathF.Min(84f / _sprite.Width, 84f / _sprite.Height);
        var w = _sprite.Width * fit;
        var h = _sprite.Height * fit;
        var hop = MathF.Abs(MathF.Sin(_tick / 3f)) * 6;
        var dest = new SKRect(cx - w / 2, feet - h - hop + 6, cx + w / 2, feet - hop + 6);
        // Sprites face left; it faces the way the bar fills.
        c.Save();
        c.Scale(-1, 1, cx, 0);
        c.DrawImage(_sprite, dest, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        c.Restore();
    }

    /// <summary>Its picture is there, or on its way.</summary>
    private bool Ready()
    {
        if (_spriteSpecies == _species) return true;
        var sprites = IPlatformApplication.Current?.Services.GetService<ISpriteService>();
        var bitmap = sprites?.GetSprite(_species, 0, false);
        if (bitmap is null)
        {
            sprites?.Warm(_species, 0, false, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
            return false;
        }
        _sprite?.Dispose();
        _sprite = SKImage.FromBitmap(bitmap);
        _spriteSpecies = _species;
        return true;
    }

    /// <summary>The gauge like the games' EXP bar; before the first report, a block runs back and forth.</summary>
    private void Gauge(SKCanvas c, SKRect track)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(track, 3, 3), edge);
        using (var trough = new SKPaint { Color = PksmPaint.Mix(ColorTheme.Current.Well, SKColors.Black, 0.35f) }) c.DrawRectPx(track, trough);

        SKRect fill;
        if (_fraction is { } f)
        {
            if (f <= 0) return;
            fill = track with { Right = track.Left + MathF.Max(4, track.Width * (float)f) };
        }
        else
        {
            var span = track.Width * 0.22f;
            var phase = _tick % 40 / 20f;
            var t = phase <= 1 ? phase : 2 - phase;
            var left = track.Left + (track.Width - span) * t;
            fill = new SKRect(left, track.Top, left + span, track.Bottom);
        }
        using (var top = new SKPaint { Color = FillTop }) c.DrawRectPx(fill with { Bottom = fill.MidY }, top);
        using (var bottom = new SKPaint { Color = FillBottom }) c.DrawRectPx(fill with { Top = fill.MidY }, bottom);
    }

    // Only Cancel stops it, not a thumb resting beside the bar.
    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        if (_touch) Board.Touch(e);
    }
}
