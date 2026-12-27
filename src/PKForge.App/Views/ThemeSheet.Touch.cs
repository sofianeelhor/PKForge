using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Every color scheme for the fingers: one touch wears it. A locked one says what it asks for.</summary>
internal sealed class ThemeSheet : TouchOverlay
{
    private readonly TaskCompletionSource<ColorTheme?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IReadOnlyList<ColorTheme> _themes = ColorThemes.All;
    private readonly LeanGrid _grid;
    private readonly SKTypeface _face = BoxBrowserPage.PixelTypeface();
    private string _told = "";
    private bool _placed;

    private ThemeSheet(Grid host) : base(host)
    {
        _grid = new(host.Dispatcher);
        Open();
    }

    public static Task<ColorTheme?> ShowAsync(Grid host) => new ThemeSheet(host)._result.Task;

    protected override void Leave() => End(null);

    private void End(ColorTheme? chosen)
    {
        if (Closed) return;
        // Told before the sheet goes: closing answers "nothing" for whoever only left.
        _result.TrySetResult(chosen);
        Close();
    }

    protected override void Close()
    {
        base.Close();
        _grid.Free();
        // The page under it is gone: so is the choice.
        _result.TrySetResult(null);
    }

    private void Choose(int index)
    {
        var theme = _themes[index];
        if (RewardGate.IsUnlocked(theme)) { End(theme); return; }
        _told = "Locked · " + (RewardGate.Requirement(theme.RewardKey) ?? "an achievement opens it.");
        Refresh();
    }

    protected override void Paint(TouchArt a)
    {
        var p = a.P;
        a.Ground();
        a.Layer("title", _told, b =>
        {
            b.Title("Color scheme", 62, 200);
            var (told, size) = TouchArt.Sized(_told, p.Width - 330);
            b.A.Text(told, p.Width - 16, 25, DialTone.Current.Rim, size, SKTextAlign.Right, DialTone.Current.Shade);
        });
        const float top = 54;
        var foot = p.Height - 6;
        // Two rows to a page 360 high, and the next one looks in: the rest is under the thumb.
        const int columns = 4;
        float Left(float y) => 22 + (foot - y) / 3;
        var wide = p.Width - 22 - (foot - top) / 3 - LeanGrid.Thumb - 14;
        var tall = MathF.Min(wide / columns * 0.66f + 26, (foot - top) / 2.15f);
        var shape = new LeanGrid.Shape(Left, wide, top, foot, _themes.Count, columns, tall);
        var now = ColorTheme.Current.Id;
        _grid.Paint(a, shape, i => (_themes[i].Id, RewardGate.IsUnlocked(_themes[i]), _themes[i].Id == now), (b, i, x0, x1, y0, y1) => Tile(b, _themes[i], x0, x1 - 8, y0 + 3, y1 - 26, _themes[i].Id == now), i => () => Choose(i));
        if (!_placed)
        {
            // It opens on the one in use.
            _placed = true;
            _grid.Reveal(Math.Max(0, _themes.ToList().FindIndex(t => t.Id == now)));
            Refresh();
        }
        a.Back(Leave);
    }

    private void Tile(TouchArt b, ColorTheme theme, float x0, float x1, float y0, float y1, bool on)
    {
        var (a, t) = (b.A, DialTone.Current);
        var lean = (y1 - y0) / 3;
        DialPoint[] shape = [new(x0, y0, 1), new(x1, y0, 1), new(x1 - lean, y1, 1), new(x0 - lean, y1, 1)];
        var locked = !RewardGate.IsUnlocked(theme);
        using (var path = DialArt.Path(shape))
        {
            a.Canvas.Save();
            a.Canvas.ClipPath(path);
            var room = new SKRect(x0 - lean, y0, x1, y1);
            ThemePreviewPaint.Paint(a.Canvas, room, theme, _face);
            if (locked) a.Rect(room.Left, room.Top, room.Right, room.Bottom, t.Dark.WithAlpha(0xC8));
            a.Canvas.Restore();
            a.Outline(path, on ? t.Rim : t.Edge, on ? 3 : 1);
        }
        if (locked) SaveDial.Icon(a, "art_lock", (x0 + x1 - lean) / 2, (y0 + y1) / 2, TouchArt.Soft, 2);
        var (name, size) = (locked ? ThemePicker.Hint(theme) : theme.Name, 12f);
        a.Text(ChipArt.Fit(name, x1 - x0 - 8, size), (x0 + x1) / 2 - lean, y1 + 12, on ? t.Rim : locked ? TouchArt.Soft : t.ColdInk, size, SKTextAlign.Center, t.Shade);
    }
}
