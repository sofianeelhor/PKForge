using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The Pokédex pages' lower screen: the family of the Pokémon under the cursor, side by side with
/// how each becomes the next (a shape for one you lack), and its Pokédex entry. A tap on a
/// relative goes to it above.
/// </summary>
internal sealed class DexLower(ISpriteService sprites, Func<int, string> name, Action<int> tapped) : ILowerPage
{
    private const float Foot = 240;

    private readonly ChipLayer _layer = new();
    private ChipPage? _page;
    private int _species;
    private SpeciesFamily? _family;
    private Func<int, bool> _have = _ => true;
    private string _haveKey = "";
    private SKPoint? _press;

    public event Action? Changed;

    public void Show(int species, Func<int, bool> have)
    {
        if (species <= 0) return;
        if (species != _species) (_species, _family) = (species, SpeciesFamily.Of(species));
        var key = string.Concat(_family!.Stages.SelectMany(stage => stage).Select(id => have(id) ? '1' : '0')) + species;
        if (key == _haveKey) return;
        (_have, _haveKey) = (have, key);
        Changed?.Invoke();
    }

    private void Redraw()
    {
        _layer.Drop();
        MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

    public void Touch(SKTouchEventArgs args)
    {
        args.Handled = true;
        if (args.ActionType == SKTouchAction.Pressed) _press = args.Location;
        if (args.ActionType != SKTouchAction.Released || _press is not { } from || _page is not { } page) return;
        _press = null;
        if (SKPoint.Distance(from, args.Location) > 40) return;
        var at = page.ToArt(args.Location);
        foreach (var hit in _layer.Hits.Reverse())
            if (hit.Contains(at.X, at.Y, 2)) { tapped(hit.Index); return; }
    }

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var page = _page = ChipPage.Lower(info);
        _layer.Draw(canvas, info, page, new SKRectI(0, 0, info.Width, info.Height), _haveKey, Whole);
    }

    private void Whole(ChipArt a)
    {
        a.Ground();
        if (_family is not { } family) return;
        var (page, t) = (a.Page, a.T);
        var top = -page.Spare;
        var n = family.Stages.Count;
        var each = page.Width / n;
        // Panes that share their leaning edges; the one the cursor is on is the lit one.
        for (var i = 0; i < n; i++)
        {
            var here = family.Stages[i].Contains(_species);
            float X(float y, int k) => k == 0 ? -4 : k == n ? page.Width + 4 : ChipArt.Round(each * k) + (120 - y) / 3;
            var ground = here ? PksmPaint.Mix(t.WindowHigh, t.Mid, t.Light ? 0.2f : 0.45f) : t.WindowLow;
            a.Poly(ground, new(X(top, i), top), new(X(top, i + 1), top), new(X(Foot, i + 1), Foot), new(X(Foot, i), Foot));
            if (i > 0) a.Poly(t.Soft, new(X(top, i), top), new(X(top, i) + 1, top), new(X(Foot, i) + 1, Foot), new(X(Foot, i), Foot));
        }
        for (var i = 0; i < n; i++)
        {
            var left = i == 0 ? 0 : ChipArt.Round(each * i);
            if (family.Stages[i].Count == 1) One(a, family, family.Stages[i][0], left, each, i == 0, i == n - 1);
            else Several(a, family, family.Stages[i], left, each, i == 0);
        }
        for (var i = 1; i < n; i++)
        {
            if (family.Stages[i].Count > 1 || family.Steps.FirstOrDefault(s => s.To == family.Stages[i][0]) is not { } step) continue;
            // On the edge between the two: how, and the way it goes.
            var x = ChipArt.Round(each * i);
            const float y = 128;
            var w = MathF.Max(30, ChipArt.Measure(step.How) + 14);
            a.Slab(x - w / 2 + 4, x + w / 2 + 6, y - 9, y + 22, t.Panel);
            a.Slab(x - w / 2 + 4, x + w / 2 + 6, y - 9, y - 8, t.On);
            a.Text(step.How, x + 1, y, align: SKTextAlign.Center);
            a.Rect(x - 10, y + 12, x + 4, y + 14, t.On);
            for (var j = 0; j < 4; j++) a.Rect(x + 4 + j, y + 9 + j, x + 5 + j, y + 17 - j, t.On);
        }
        Entry(a);
    }

    private void One(ChipArt a, SpeciesFamily family, int id, float left, float width, bool first, bool last)
    {
        var (page, t) = (a.Page, a.T);
        var top = 16 - page.Spare;
        // The name stands clear of the leaning edge at its left.
        var x = left + (first ? 12 : 48);
        var room = left + width + (last ? -8 : 28) - x;
        a.Text($"No. {id:000}", x, top);
        var called = name(id);
        a.Text(ChipArt.Fit(called, room, ChipArt.Measure(called, 24) <= room ? 24 : 12), x, top + 19, size: ChipArt.Measure(called, 24) <= room ? 24 : 12);
        var most = MathF.Min(width - (family.Stages.Count > 2 ? 30 : 24), 180);
        Mon(a, id, left + width / 2 - 8 + (first ? 0 : 4), Foot - 8, most, 178);
        a.Hits.Add(new ChipHit("mon", id, left, left + width, 0, Foot));
    }

    private void Mon(ChipArt a, int id, float cx, float feet, float most, float tall)
    {
        var look = new SpriteLook(id, 0, false);
        if (!sprites.TryGetShowdownFront(look, Redraw, out var sprite)) return;
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) { sprites.Warm(look, Redraw); return; }
        var from = ChipArt.Bounds(sprite);
        var step = 6f;
        while (step > 1 && (from.Width * step / 3 > most || from.Height * step / 3 > tall)) step--;
        using var shape = _have(id) ? null : Shape(a.T);
        a.Picture(SpriteImages.Of(sprite), from, cx, feet, step, standing: true, shape);
    }

    private static SKPaint Shape(ChipTone t) =>
        new() { ColorFilter = SKColorFilter.CreateBlendMode(t.Light ? PksmPaint.Mix(t.Soft, t.Mid, 0.6f) : PksmPaint.Mix(t.Panel, t.Plate, 0.35f), SKBlendMode.SrcIn) };

    /// <summary>A stage with several: one line each, its icon, its name and how it comes.</summary>
    private void Several(ChipArt a, SpeciesFamily family, IReadOnlyList<int> stage, float left, float width, bool first)
    {
        var t = a.T;
        var top = 8 - a.Page.Spare;
        var pitch = MathF.Min(34, MathF.Floor((Foot - 6 - top) / stage.Count));
        for (var i = 0; i < stage.Count; i++)
        {
            var id = stage[i];
            var y = top + i * pitch;
            float K(float at) => (120 - at) / 3;
            var x = left + (first ? 12 : 8);
            var w = width - 20;
            var on = id == _species;
            void Part(float y0, float y1, SKColor color) => a.Poly(color, new(x + K(y0), y0), new(x + w + K(y0), y0), new(x + w + K(y1), y1), new(x + K(y1), y1));
            Part(y, y + pitch - 3, on ? t.Mid : t.Plate);
            Part(y, y, on ? t.On : t.Lit);
            var mid = y + pitch / 2 - 1;
            using var shape = _have(id) ? null : Shape(t);
            BankChip.Icon(a, new SpriteLook(id, 0, false), null, false, x + 24 + K(mid), mid + 14, 3, sprites, Redraw, shape);
            var how = family.Steps.FirstOrDefault(s => s.To == id)?.How ?? "";
            var words = x + 46 + K(mid);
            var room = x + w + K(mid) - 6 - words;
            var both = ChipArt.Measure(name(id)) + ChipArt.Measure(how) + 8 <= room;
            a.Text(ChipArt.Fit(name(id), room), words, both || pitch < 28 ? mid : mid - 6);
            if (both) a.Text(how, x + w + K(mid) - 6, mid, t.Soft, align: SKTextAlign.Right);
            else if (pitch >= 28) a.Text(ChipArt.Fit(how, room), words - 2, mid + 7, t.Soft);
            a.Hits.Add(new ChipHit("mon", id, x + K(y), x + w + K(y), y, y + pitch));
        }
    }

    private void Entry(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        a.Rect(0, Foot, page.Width + 1, 361 + page.Spare, t.Panel);
        a.Rect(0, Foot, page.Width + 1, Foot + 2, t.On);
        var y = Foot + 20;
        a.Text($"{name(_species)}{(DexFacts.Default.Genus(_species) is { } genus ? $", the {genus}" : "")}", 16, y);
        if (SpeciesSize.Of(_species) is { } size)
            a.Text(string.Create(CultureInfo.InvariantCulture, $"{size.Metres:0.0} m    {size.Kilograms:0.0} kg"), page.Width - 16, y, t.Soft, align: SKTextAlign.Right);
        var (lines, version) = BankChip.DexLines(_species, 0, page.Width - 32);
        y += 24;
        for (var i = 0; i < lines.Count; i++, y += 16)
        {
            a.Text(lines[i], 16, y);
            if (i == lines.Count - 1) a.Text(version, page.Width - 16, y, t.Soft, align: SKTextAlign.Right);
        }
    }
}
