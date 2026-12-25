using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>Who a list is about: it stands beside the rows on a page for the fingers.</summary>
internal sealed record PickerMon(SpriteLook Look, IReadOnlyList<int> Types);

// The list for the fingers, whole-screen: its rows lean at the right, what cuts it down stands at the left, one touch takes a row.
public sealed partial class PickerMenu
{
    /// <summary>Set while a page about one Pokémon is open: the lists it opens show it.</summary>
    internal static PickerMon? About { get; set; }

    private readonly bool _touch = TouchMode.On;
    private readonly PickerMon? _about = About;
    private readonly int? _currentId;
    private TouchBoard? _board;
    private LeanList? _list;
    private SaveDial? _dial;
    private bool _byPad;

    private void PaintTouch(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        var (h, w) = (p.Height, p.Width);
        // The leaning edge between the two sides: as far across on any height.
        float Z(float y) => 196 + (h - y) * 120 / h;
        _dial ??= new(IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>(), a.Board.Redraw);
        a.Ground();
        var none = _all.Count > 0 && _all[0].Id == 0 && Tidy(_all[0].Name) == "None" ? _all[0] : null;
        var foot = none is null ? h : h - 56;
        a.Layer("side", (_query, _filterOn, _typeFilter, Current?.Id, _filtered.Count), b =>
        {
            Behind(b, Z, foot);
            b.A.Plate([new(Z(-4), -4), new(w + 4, -4), new(w + 4, h + 4), new(Z(h + 4), h + 4)], new(t.Dark, t.Dark, t.GlossTop, 2));
            b.Title(_title, 61, Z(40) - 76);

            var clears = _query.Length > 0;
            DialPoint[] search = [new(-3, 48), new(Z(48) - 11 - (clears ? 45 : 0), 48, 1), new(Z(93) - 11 - (clears ? 45 : 0), 93, 1), new(-3, 93)];
            b.A.Plate(search, new(t.Dark, t.Dark, t.Line, 1));
            SaveDial.Icon(b.A, "art_search", 23, 71, t.ColdInk, 1.6667f);
            var (word, size) = TouchArt.Sized(clears ? _query : "Search", Z(93) - 74 - (clears ? 45 : 0));
            b.A.Text(word, 57, 71, clears ? t.Rim : TouchArt.Soft, size, shade: t.Shade);
            b.Hit(search, () => _ = SearchAsync());
            if (clears)
                b.Button([new(Z(48) - 53, 48, 1), new(Z(48) - 11, 48, 1), new(Z(93) - 11, 93, 1), new(Z(93) - 53, 93, 1)], "", null, () => { _query = ""; Refilter(Current?.Id); });

            var y = 97f;
            if (_filter is { } filter)
            {
                var all = filter.OffLabel == "Show all" ? "All" : filter.OffLabel;
                var (first, second) = (ChipArt.Measure(filter.OnLabel) + 24, ChipArt.Measure(all) + 24);
                float At(float v) => 2 + (Z(v) - 13) * first / (first + second);
                var large = MathF.Min(24, 12 * MathF.Floor((At(y + 44) - 14) / ChipArt.Measure(filter.OnLabel)));
                b.Button([new(4, y, 1), new(At(y), y, 1), new(At(y + 44), y + 44, 1), new(0, y + 44, 1)], filter.OnLabel, null, _filterOn ? null : ToggleFilter, _filterOn ? TouchLook.Lit : TouchLook.Cold, MathF.Max(12, large));
                b.Button([new(At(y) + 3, y, 1), new(Z(y) - 11, y, 1), new(Z(y + 44) - 11, y + 44, 1), new(At(y + 44) + 3, y + 44, 1)], all, null, _filterOn ? ToggleFilter : null, _filterOn ? TouchLook.Cold : TouchLook.Lit, MathF.Max(12, large));
                y += 48;
            }
            if (_hasTypes)
            {
                DialPoint[] shape = [new(-3, y), new(Z(y) - 11, y, 1), new(Z(y + 44) - 11, y + 44, 1), new(-3, y + 44)];
                var ink = _typeFilter is { } type ? InfoKit.TypeColor(type).ToSKColor() : (SKColor?)null;
                b.A.Plate(shape, ink is { } c ? new(PksmPaint.Mix(c, t.Dark, 0.2f), PksmPaint.Mix(c, t.Dark, 0.5f), t.Rim, 1) : DialPlate.Cold);
                b.A.Text(_typeFilter is { } cut ? TypeFacts.Name(cut) : "All types", 14, y + 22, ink is null ? t.ColdInk : SKColors.White, 24, shade: t.Shade);
                b.Hit(shape, () => _ = ChooseTypeAsync());
                y += 48;
            }
            Told(b, Z, y, foot);
            if (none is null) return;
            DialPoint[] last = [new(-3, h - 56), new(Z(h - 56) - 11, h - 56, 1), new(Z(h - 10) - 11, h - 10, 1), new(-3, h - 10)];
            b.A.Plate(last, DialPlate.Cold);
            b.A.Plate([new(-3, h - 55), new(54, h - 55), new(39, h - 11), new(-3, h - 11)], DialPlate.Flat(t.Dark));
            Cross(b.A, 23, h - 33, 10);
            var (name, fit) = TouchArt.Sized(Tidy(none.Name), Z(h - 10) - 74);
            b.A.Text(name, 57, h - 33, t.ColdInk, fit, shade: t.Shade);
            b.Hit(last, () => Close(none));
        });

        if (_filtered.Count == 0)
        {
            var (m, y) = (h / 2, (Z(h / 2) + w - 40) / 2);
            a.A.Say(_query.Length > 0 ? $"Nothing matches \"{_query}\"." : "Nothing to pick here.", y, m, t.Value, SKTextAlign.Center);
        }
        else
        {
            var tall = _detailRows ? 51f : 45;
            _list ??= new(_host.Dispatcher);
            if (_centerPending) _list.Set(_index * tall - (h - tall) / 2 + 3);
            else if (_keepPending) _list.Reveal(_index, tall, h);
            _list.Paint(a, Z, w - 43, _filtered.Count, tall, i => (_filtered[i], Lit(i)), Row, i => { var item = _filtered[i]; return () => Close(item); });
        }
        (_centerPending, _keepPending) = (false, false);
        a.Back(() => Close(null));
    }

    private static void Cross(ChipArt a, float x, float y, float k)
    {
        var ink = DialTone.Current.ColdInk;
        a.Poly(ink, new(x - k, y - k), new(x - k + 5, y - k), new(x + k, y + k), new(x + k - 5, y + k));
        a.Poly(ink, new(x + k, y - k), new(x + k - 5, y - k), new(x - k, y + k), new(x - k + 5, y + k));
    }

    // The one it has now, until a pad's cursor goes elsewhere.
    private bool Lit(int i) => _byPad ? i == _index : _currentId is { } id && _filtered[i].Id == id;

    private static string Tidy(string name) => name.Trim('(', ')') is { Length: > 0 } bare ? char.ToUpperInvariant(bare[0]) + bare[1..] : name;

    private void Row(TouchArt a, int i, Func<float, float> z, float right, float y0, float y1)
    {
        var (t, line, on) = (DialTone.Current, LineOf(i), Lit(i));
        var from = on ? -8 : 10;
        DialPoint[] shape = [new(z(y0) + from, y0, 1), new(right + (y1 - y0) / 3, y0, 1), new(right, y1, 1), new(z(y1) + from, y1, 1)];
        a.A.Plate(shape, on ? DialPlate.Gloss : line.Muted ? DialPlate.Rest : DialPlate.Cold, shadow: on);
        var m = (y0 + y1) / 2;
        var (x, end) = (z(m) + 20, right + (y1 - m) / 3 - 10);
        var shade = on ? SaveDial.Under : t.Shade;
        if (_icons)
        {
            if (line.Icon is { } icon)
            {
                using var pale = line.Muted && !on ? new SKPaint { Color = SKColors.White.WithAlpha(130) } : null;
                var most = 34 * a.P.Unit / Math.Max(icon.Width, icon.Height);
                a.A.Picture(icon, new(0, 0, icon.Width, icon.Height), x + 16, m, (most >= 1 ? MathF.Floor(most) : most) * 3 / a.P.Unit, standing: false, pale);
            }
            x += 42;
        }
        if (line.Tag is { Length: > 0 } tag)
        {
            a.A.Text(tag, end, m, on ? t.Ink : line.TagColor ?? t.Best, align: SKTextAlign.Right, shade: shade);
            end -= ChipArt.Measure(tag) + 10;
        }
        if (_filtered[i].Category is { } kind)
        {
            a.A.Canvas.Save();
            a.A.Canvas.Translate(end - 24, m - 7);
            a.A.Canvas.Scale(1 / 3f);
            PickerCard.CategoryPlate(a.A.Canvas, new(0, 0, 72, 42), kind);
            a.A.Canvas.Restore();
            end -= 32;
        }
        if (line.TypeId is { } type)
        {
            var wide = ChipArt.Round(ChipArt.Measure(ChipArt.TypeName(type))) + 12;
            a.A.TypeTag(type, end - wide, m - 7);
            end -= wide + 8;
        }
        var under = line.Detail is { Length: > 0 } || line.Marks is { Count: > 0 };
        var up = m - (under ? 7 : 0);
        var (name, size) = TouchArt.Sized(Tidy(line.Name), end - x);
        a.A.Text(name, x + (m - up) / 3, up, on ? t.Ink : line.Muted ? TouchArt.Soft : t.Rim, size, shade: shade);
        if (under)
        {
            var low = m + 14;
            x = SaveDial.RaisedStats(a.A, line, z(low) + 20 + (_icons ? 42 : 0), low, on);
            if (line.Detail is { Length: > 0 } detail) a.A.Text(ChipArt.Fit(detail, end - x), x, low, on ? t.Ink : TouchArt.Soft, shade: shade);
        }
    }

    // Its types' colours, leaning with the rows.
    private void Behind(TouchArt a, Func<float, float> z, float foot)
    {
        if (_about is not { } mon) return;
        var types = mon.Types.Where(TypeFacts.IsValid).ToList();
        if (types.Count == 0) return;
        var h = a.P.Height;
        var page = DialTone.Current.Page;
        using var ink = new SKPaint { IsAntialias = !PixelArt.On };
        foreach (var (from, to, first) in new[] { (27f, 38f, true), (54, 107, true), (116, 122, false), (139, 195, false) })
        {
            ink.Color = PksmPaint.Mix(InfoKit.TypeColor(first ? types[0] : types[^1]).ToSKColor(), page, 0.35f);
            float At(float k, float y) => k - 196 + z(y);
            using var band = new SKPath();
            band.MoveTo(At(from, 0), 0);
            band.LineTo(At(to, 0), 0);
            band.LineTo(At(to, h), h);
            band.LineTo(At(from, h), h);
            band.Close();
            a.A.Canvas.DrawPath(band, ink);
        }
    }

    /// <summary>Who it is for with what it has now, or what the list says of that.</summary>
    private void Told(TouchArt a, Func<float, float> z, float top, float foot)
    {
        var u = a.P.Unit;
        var on = _byPad ? _index : _currentId is { } id ? _filtered.FindIndex(x => x.Id == id) : -1;
        var icon = on >= 0 && on < _filtered.Count ? LineOf(on).Icon : null;
        var middle = (top + foot) / 2;
        if (_about is { } mon) _dial!.Front(a, mon.Look, icon is null ? z(middle) / 2 - 6 : 95, middle + 6, icon is null ? z(foot) - 40 : 110, MathF.Min(118, foot - top - 16));
        if (icon is null) return;
        var most = MathF.Max(1, MathF.Floor((_about is null ? 96 : 38) * u / Math.Max(icon.Width, icon.Height)));
        a.A.Picture(icon, new(0, 0, icon.Width, icon.Height), _about is null ? z(middle) / 2 : 176, _about is null ? middle : middle + 26, most * 3 / u, standing: false);
    }
}

/// <summary>
/// A list whose rows lean instead of bending: as every row leans alike, one keeps its picture wherever it slides.
/// </summary>
internal sealed class LeanList(IDispatcher dispatcher) : ITouchGrip
{
    private sealed record Strip(SKImage Image, object Key, float Top, float Left, int Stirred, bool Waits);

    private readonly Dictionary<int, Strip> _strips = [];
    private TouchScroller? _scroller;
    private TouchBoard? _board;
    private (float Unit, float Width, float Height, float Tall, int Theme, bool Pixels) _made;
    private float _offset, _most, _view, _right, _grab;
    private bool _onThumb;

    /// <summary>Between which heights the rows are, when the page keeps some of its height for something else.</summary>
    public (float Top, float Bottom)? Room { get; set; }

    private float From => Room?.Top ?? 0;

    public void Set(float offset)
    {
        _scroller?.Stop();
        _offset = offset;
    }

    public void Reveal(int row, float tall, float view) => Set(Math.Clamp(_offset, MathF.Min(row * tall, (row + 1) * tall + 8 - view), row * tall));

    public void Free()
    {
        _scroller?.Stop();
        foreach (var strip in _strips.Values) strip.Image.Dispose();
        _strips.Clear();
    }

    /// <param name="z">Where the list's left edge is at a height.</param>
    /// <param name="row">Paints a row between two heights.</param>
    /// <param name="act">What a touch on it does.</param>
    public void Paint(TouchArt a, Func<float, float> z, float right, int count, float tall, Func<int, object> key, Action<TouchArt, int, Func<float, float>, float, float, float> row, Func<int, Action?> act)
    {
        var (p, c) = (a.P, a.A.Canvas);
        var (h, u) = (p.Height, p.Unit);
        var (top, foot) = Room ?? (0, h);
        var view = foot - top;
        (_board, _view, _right) = (a.Board, view, right);
        _scroller ??= new TouchScroller(dispatcher, () => _offset, To, () => _most, () => _view, static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / u), 0);
        var made = (u, p.Width, h, tall, ColorTheme.Version, PixelArt.On);
        if (_made != made) { Free(); _made = made; }
        _most = MathF.Max(0, count * tall + 8 - view);
        _offset = Math.Clamp(_offset, 0, _most);
        var lean = (z(0) - z(h)) / h;
        var (first, last) = (Math.Max(0, (int)((_offset - 5) / tall)), Math.Min(count - 1, (int)((_offset + view) / tall)));
        foreach (var gone in _strips.Keys.Where(i => i < first - 3 || i > last + 3).ToList()) { _strips[gone].Image.Dispose(); _strips.Remove(gone); }
        c.Save();
        if (Room is not null) c.ClipRect(new(0, top, p.Width, foot));
        for (var i = first; i <= last; i++)
        {
            var now = key(i);
            var y = top + 5 + i * tall - _offset;
            if (!_strips.TryGetValue(i, out var strip) || !strip.Key.Equals(now) || strip.Waits && strip.Stirred != a.Board.Stirred) strip = Again(i, now, y);
            if (strip is null) continue;
            // By whole screen pixels, or its letters would shiver.
            var dy = MathF.Round((y - strip.Top) * u);
            c.Save();
            c.SetMatrix(a.Board.Base);
            c.DrawImage(strip.Image, strip.Left - MathF.Round((y - strip.Top) * lean * u), MathF.Floor((strip.Top - 4) * u) + dy);
            c.Restore();
            // Only what of it is in sight.
            var (y0, y1) = (MathF.Max(top, y - 1), MathF.Min(foot, y + tall - 2));
            if (y1 > y0) a.Hit([new(z(y0) + 4, y0), new(right + (y + tall - 2 - y0) / 3, y0), new(right + (y + tall - 2 - y1) / 3, y1), new(z(y1) + 4, y1)], act(i));
        }
        c.Restore();
        if (_most > 0)
        {
            var t = DialTone.Current;
            var (at, thumb) = Held();
            var x = right + 23;
            a.A.Rect(x, top, x + 1, foot, t.Line);
            a.A.Rect(x + 10, top, x + 11, foot, t.Line);
            a.A.Plate([new(x - 5 + 16, at, 1), new(x + 21 + 3, at, 1), new(x + 8, at + thumb, 1), new(x - 13, at + thumb, 1)], DialPlate.Gloss, shadow: true);
            for (var i = -1; i <= 1; i++)
            {
                var y = at + thumb / 2 + i * 5;
                a.A.Rect(x - i * 2, y, x + 13 - i * 2, y + 1, t.Ink);
            }
            a.Grip([new(z(top) - 8, top), new(p.Width, top), new(p.Width, foot), new(z(foot) - 8, foot)], this);
        }

        Strip? Again(int i, object now, float y)
        {
            if (_strips.Remove(i, out var was)) was.Image.Dispose();
            var up = MathF.Floor((y - 4) * u);
            var left = MathF.Floor((z(y + tall) - 14) * u);
            var info = new SKImageInfo((int)MathF.Ceiling((right + tall / 3 + 10) * u - left), (int)MathF.Ceiling((tall + 8) * u), SKImageInfo.PlatformColorType, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface is null) return null;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Translate(-left, -up);
            p.Chip.Enter(surface.Canvas);
            a.Board.Waiting = false;
            row(new TouchArt(a.Board, new ChipArt(surface.Canvas, p.Chip), p, [], null), i, z, right, y, y + tall - 3);
            return _strips[i] = new(surface.Snapshot(), now, y, left, a.Board.Stirred, a.Board.Waiting);
        }
    }

    private (float At, float Tall) Held()
    {
        var tall = MathF.Max(48, _view * _view / (_view + _most));
        return (From + 5 + (_view - 15 - tall) * (_most > 0 ? Math.Clamp(_offset / _most, 0, 1) : 0), tall);
    }

    private void To(float offset)
    {
        _offset = offset;
        _board?.Redraw();
    }

    private void Slide(float y)
    {
        var (_, tall) = Held();
        if (_view - 15 - tall is > 0 and var room) To(Math.Clamp((y - _grab - From - 5) / room, 0, 1) * _most);
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_scroller is not { } scroller) return false;
        var gliding = scroller.Gliding;
        // The thumb is wider for the finger than it is painted.
        if (_onThumb = at.X > _right + 8)
        {
            scroller.Stop();
            var (from, tall) = Held();
            _grab = at.Y >= from && at.Y <= from + tall ? at.Y - from : tall / 2;
            Slide(at.Y);
            return true;
        }
        scroller.Handle(SKTouchAction.Pressed, at);
        return gliding;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _onThumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (_onThumb) Slide(to.Y);
        else _scroller?.Handle(SKTouchAction.Moved, to);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_onThumb) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        _onThumb = false;
        _board?.Redraw();
    }
}
