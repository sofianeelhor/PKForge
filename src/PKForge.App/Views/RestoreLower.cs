using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The restore points' lower screen: the team of the moment under the cursor, as it stood.</summary>
public sealed class RestoreLower(ISpriteService sprites) : ILowerPage
{
    private readonly ChipLayer _layer = new();
    private RestoreState? _then;
    private string _moment = "";
    private bool _waiting = true;
    private int _version;

    public event Action? Changed;

    /// <param name="waiting">The moment isn't read yet: the last team stays rather than an empty page.</param>
    internal void Show(RestoreState? then, string moment, bool waiting)
    {
        if (waiting && _then is not null && moment.Length > 0) return;
        if (ReferenceEquals(then, _then) && moment == _moment && waiting == _waiting) return;
        (_then, _moment, _waiting) = (then, moment, waiting);
        Redraw();
    }

    private void Redraw()
    {
        Interlocked.Increment(ref _version);
        MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

    public void Touch(SKTouchEventArgs args) => args.Handled = true;

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var page = ChipPage.Lower(info);
        _layer.Draw(canvas, info, page, new SKRectI(0, 0, info.Width, info.Height), Volatile.Read(ref _version), Page);
    }

    private void Page(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        var top = -page.Spare;
        a.Ground();
        a.Rect(0, top, page.Width + 1, top + 46, t.Panel);
        a.Rect(0, top + 46, page.Width + 1, top + 47, t.Mid);
        a.Text("Your team then", 16, top + 24, size: 24);
        a.Text(_moment, page.Width - 14, top + 26, t.Keys, align: SKTextAlign.Right);
        if (_then is not { } then)
        {
            if (!_waiting) a.Text("Nothing to show here.", page.Width / 2, 190, t.Soft, align: SKTextAlign.Center);
            return;
        }
        if (then.Team.Count == 0) a.Text("No one was in the party yet.", page.Width / 2, 190, t.Soft, align: SKTextAlign.Center);
        const float w = 106, h = 138;
        var aside = (page.Width - 413) / 2;
        for (var i = 0; i < (then.Team.Count == 0 ? 0 : 6); i++)
        {
            var (row, column) = (i / 3, i % 3);
            var y = 58 + row * 146;
            var x = 66 + aside + column * (w + 4) - row * 8.7f;
            if (i < then.Team.Count) Pane(a, then.Team[i], x, x + w, y, y + h);
            else a.Slab(x, x + w, y, y + h, PksmPaint.Mix(t.Page, t.Panel, 0.55f));
        }
    }

    private void Pane(ChipArt a, RestoreMember mon, float x0, float x1, float y0, float y1)
    {
        var t = a.T;
        float X(float x, float y) => x - (y - y0) / 3;
        var name = y1 - 17;
        a.Slab(x0, x1, y0, y1, PksmPaint.Mix(t.Panel, t.Plate, 0.5f));
        a.Slab(x0, x1, y0, y0 + 1, t.Lit);
        a.Slab(X(x0, name), X(x1, name), name, y1, t.Panel);
        var level = mon.Level is { } at ? $"{at}" : "";
        var line = name + 9;
        a.Text(ChipArt.Fit(mon.Name, x1 - x0 - 20 - ChipArt.Measure(level)), X(x0, line) + 7, line);
        a.Text(level, X(x1, line) - 6, line, t.Soft, align: SKTextAlign.Right);
        var middle = X((x0 + x1) / 2, (y0 + name) / 2);
        if (mon.IsEgg)
        {
            EggSprite.Draw(a.Canvas, SKRect.Create(middle - 30, name - 76, 60, 70));
            return;
        }
        if (!sprites.TryGetShowdownFront(mon.Look, Redraw, out var sprite)) return;
        sprite ??= sprites.GetSprite(mon.Look);
        if (sprite is null) { sprites.Warm(mon.Look, Redraw); return; }
        var from = ChipArt.Bounds(sprite);
        var fit = MathF.Min(100 * 3f / from.Width, 112 * 3f / from.Height);
        a.Picture(SpriteImages.Of(sprite), from, middle, name - 3, fit < 1 ? fit : MathF.Min(3, MathF.Floor(fit)), standing: true);
    }
}
