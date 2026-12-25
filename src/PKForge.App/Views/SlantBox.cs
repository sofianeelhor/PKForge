using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>One place of a leaning box: whom it shows, and how.</summary>
/// <param name="Faint">Not there yet: it stands as a shadow.</param>
internal readonly record struct SlantMon(SpriteLook Look, string? Name = null, bool Egg = false, bool HasItem = false, bool Faint = false)
{
    public static SlantMon Of(SlotSummary s) => new(s.Look, s.Nickname, s.IsEgg, s.HasItem);
}

/// <summary>What a leaning box shows: pages of thirty on one wallpaper.</summary>
/// <param name="Key">All its pages depend on.</param>
/// <param name="On">Whom a page holds at each place.</param>
/// <param name="Chosen">The place on the page that is ringed, or -1.</param>
internal sealed record SlantPages(int Wall, int Page, int Count, object Key, Func<int, IReadOnlyList<SlantMon?>> On, int Chosen, Action<int> Tap, Action<int> Turn, string Empty = "");

/// <summary>
/// Thirty places on a leaning wallpaper, as the Bank's boxes: the finger draws the next page in along the box, and a
/// touch takes whoever stands there.
/// </summary>
internal sealed class SlantBox(ISpriteService sprites) : ITouchGrip
{
    public const int Places = 30;
    private const float Glide = 220;

    private sealed class Leaf
    {
        public readonly ChipLayer Layer = new();
        public object? Key;
        public bool Waits;
        public int Stirred;
    }

    private readonly List<Leaf> _leaves = [];
    private readonly TouchGlide _glide = new();
    private TouchBoard? _board;
    private SlantPages? _shows;
    private float _by, _from, _span = 300;
    private bool _held;

    /// <summary>Another page takes this one's place from its side.</summary>
    public void Bring(int way)
    {
        _held = false;
        if (MotionSetting.Decorative) _glide.Go(_by + way * _span, 0, Glide); else _glide.Set(0);
        _by = 0;
        _board?.Redraw();
    }

    public void Stop()
    {
        (_held, _by) = (false, 0);
        _glide.Set(0);
    }

    public void Free()
    {
        Stop();
        foreach (var leaf in _leaves) leaf.Layer.Free();
        _leaves.Clear();
    }

    private static float Row(SlantPage h) => (h.Foot - SlantPage.Top) / 5;

    private static SKPoint Place(SlantPage h, int i)
    {
        var y = SlantPage.Top + Row(h) * (i / 6 + 0.5f);
        return new(h.L(y) + h.Box * (i % 6 + 0.5f) / 6, y);
    }

    /// <summary>Whole screen pixels to one of a Pokémon's own, on any screen.</summary>
    private static float Grain(SlantPage h) => MathF.Max(1, MathF.Round(5f / 3 * h.P.Unit)) * 3 / h.P.Unit;

    public void Paint(TouchArt a, SKImageInfo info, SlantPage h, SlantPages s)
    {
        (_board, _shows, _span) = (a.Board, s, h.Box + 24);
        if (!_held) _by = _glide.Now(a.Board);
        var bed = SlantPage.Quad(y => h.L(y), y => h.L(y) + h.Box, SlantPage.Top, h.Foot, 1);
        a.Layer("box", (s.Wall, BankBoxArt.Tone(s.Wall), BoxBackground.Style, BankBoxArt.Art(s.Wall, a.Board.Arrived)?.Art), b =>
        {
            b.A.Plate(bed, DialPlate.Flat(DialTone.Current.Panel), shadow: true);
            b.A.Canvas.Save();
            using var body = DialArt.Path(bed);
            b.A.Canvas.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
            BankChip.Wallpaper(b.A, BankBoxArt.Art(s.Wall, b.Board.Arrived), BankBoxArt.Tone(s.Wall), y => h.L(y), h.Box, SlantPage.Top, h.Foot);
            b.A.Canvas.Restore();
            b.A.Outline(body, DialTone.Current.Shade, 5);
            b.A.Outline(body, DialTone.Current.Light ? DialTone.Current.Edge : new SKColor(96, 160, 226), 2);
        }, new(h.L(h.Foot) - 6, SlantPage.Top - 5, h.L(SlantPage.Top) + h.Box + 8, h.Height));
        if (s.Count == 0)
        {
            var y = (SlantPage.Top + h.Foot) / 2;
            var (word, size) = TouchArt.Sized(s.Empty, h.Box - 24);
            a.A.Text(word, h.L(y) + h.Box / 2, y, SKColors.White, size, SKTextAlign.Center, new SKColor(8, 24, 60));
            return;
        }
        var c = a.A.Canvas;
        c.Save();
        using (var body = DialArt.Path(bed)) c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
        Lay(a, info, h, s, s.Page, _by);
        var beside = _by > 0 ? s.Page - 1 : s.Page + 1;
        if (_by != 0 && beside >= 0 && beside < s.Count) Lay(a, info, h, s, beside, _by - MathF.Sign(_by) * _span);
        c.Restore();
        if (_by == 0 && s.Chosen is >= 0 and < Places && s.On(s.Page).ElementAtOrDefault(s.Chosen) is { } chosen)
            a.Layer("chosen", (s.Page, s.Key, s.Chosen), b =>
            {
                var at = Place(h, s.Chosen);
                foreach (var (dx, dy) in ((int, int)[])[(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)])
                    Mon(b.A, chosen, at.X + dx * Grain(h) / 3, at.Y + dy * Grain(h) / 3, Grain(h), b.Board.Arrived, White);
                One(b.A, chosen, at, Grain(h), b.Board.Arrived);
            }, Around(Place(h, s.Chosen)));
        for (var i = 0; i < Places; i++)
        {
            var place = i;
            var (top, wide) = (SlantPage.Top + Row(h) * (i / 6), h.Box / 6);
            a.Hit(SlantPage.Quad(y => h.L(y, wide * (place % 6)), y => h.L(y, wide * (place % 6 + 1)), top, top + Row(h), 0), () => s.Tap(place));
        }
        a.Grip(bed, this);

        static SKRect Around(SKPoint at) => new(at.X - 48, at.Y - 44, at.X + 48, at.Y + 44);
    }

    private void Lay(TouchArt a, SKImageInfo info, SlantPage h, SlantPages s, int page, float by)
    {
        var key = (page, s.Key);
        if (_leaves.Find(l => key.Equals(l.Key)) is not { } leaf)
        {
            // Three are enough to go either way: the one longest unused goes.
            if (_leaves.Count < 3) leaf = new Leaf();
            else { leaf = _leaves[0]; _leaves.RemoveAt(0); }
            leaf.Key = key;
        }
        else _leaves.Remove(leaf);
        _leaves.Add(leaf);
        if (leaf.Waits && leaf.Stirred != a.Board.Stirred) leaf.Layer.Drop();
        var (c, u) = (a.A.Canvas, a.P.Unit);
        var area = new SKRectI((int)MathF.Floor((h.L(h.Foot) - 20) * u), (int)MathF.Floor((SlantPage.Top - 20) * u), (int)MathF.Ceiling((h.L(SlantPage.Top) + h.Box + 20) * u), (int)MathF.Ceiling((h.Foot + 20) * u));
        c.Save();
        c.SetMatrix(a.Board.Base);
        c.Translate(MathF.Round(by * u), 0);
        leaf.Layer.Draw(c, info, a.P.Chip, area, key, d =>
        {
            a.Board.Waiting = false;
            leaf.Stirred = a.Board.Stirred;
            var mons = s.On(page);
            for (var i = 0; i < Math.Min(Places, mons.Count); i++)
                if (mons[i] is { } mon) One(d, mon, Place(h, i), Grain(h), a.Board.Arrived);
            leaf.Waits = a.Board.Waiting;
        });
        c.Restore();
    }

    private static readonly SKPaint White = new() { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };
    private static readonly SKPaint Shadow = new() { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(10, 26, 64, 96), SKBlendMode.SrcIn) };

    private void One(ChipArt a, SlantMon mon, SKPoint at, float step, Action ready)
    {
        var tall = Mon(a, mon, at.X, at.Y, step, ready, mon.Faint ? Shadow : null);
        if (mon.Faint) return;
        if (mon.Look.Shiny) a.Glyph(DialArt.Star, at.X + 14, at.Y - MathF.Min(24, tall / 2 + 4), Pksm.ShinyGold);
        if (mon.HasItem) BoxGridRenderer.DrawHeldItemBadge(a.Canvas, SKRect.Create(at.X - 22, at.Y - 22, 44, 44));
    }

    /// <summary>What is seen of a Pokémon's icon, its middle on a point; returns how tall it stands.</summary>
    private float Mon(ChipArt a, SlantMon mon, float x, float y, float step, Action ready, SKPaint? shade) =>
        Mon(a, sprites, mon, x, y, step, ready, shade);

    public static float Mon(ChipArt a, ISpriteService sprites, SlantMon mon, float x, float y, float step, Action ready, SKPaint? shade = null)
    {
        var k = step / 3;
        var (tall, dx, foot) = (24f * k, 0f, y + 14 * k);
        if (mon.Egg) (tall, foot) = (EggSprite.Height * k, y + EggSprite.Height * k / 2);
        else if (sprites.TryGetShowdownIcon(mon.Look, ready, out var sheet, out var cell) && sheet is not null)
        {
            var drawn = BoxGridRenderer.FootprintOf(sheet, cell);
            if (!drawn.IsEmpty)
            {
                tall = drawn.Height * k;
                dx = (cell.MidX - drawn.MidX) * k;
                foot = y + tall / 2 + (cell.Bottom - drawn.Bottom) * k;
            }
        }
        BankChip.Icon(a, mon.Look, mon.Name, mon.Egg, x + dx, foot, step, sprites, ready, shade);
        return tall;
    }

    // ── Under the finger ───────────────────────────────────────────────────

    bool ITouchGrip.Down(SKPoint at)
    {
        var moving = _glide.Moving;
        _from = _by;
        _held = moving;
        return moving;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to)
    {
        if (!_held && MathF.Abs(to.X - from.X) <= MathF.Abs(to.Y - from.Y)) return false;
        _start = from.X;
        return _held = true;
    }

    private float _start;

    void ITouchGrip.Move(SKPoint to)
    {
        if (_shows is not { } s) return;
        var by = _from + to.X - _start;
        // There is nothing beyond the ends: it only gives a little.
        if (by > 0 && s.Page == 0 || by < 0 && s.Page >= s.Count - 1) by *= 0.2f;
        _by = Math.Clamp(by, -_span, _span);
        _board?.Redraw();
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_held) return;
        _held = false;
        var way = _by > 0 ? -1 : 1;
        if (!cut && _shows is { } s && s.Page + way >= 0 && s.Page + way < s.Count && (MathF.Abs(_by) > _span * 0.28f || speed.X * -way > 0.35f))
        {
            var from = _by + way * _span;
            s.Turn(way);
            _by = from;
        }
        if (MotionSetting.Decorative) _glide.Go(_by, 0, Glide); else _glide.Set(0);
        _board?.Redraw();
    }
}
