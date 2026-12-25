using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What a Pokédex page says of itself on the page for two thumbs, beside what both show.</summary>
/// <param name="Kinds">What stands under Normal and under Shiny, and which of them counts; null where there is no choice.</param>
internal sealed record DexTouch(IReadOnlyList<SlantTool> Tools, (string Normal, string Shiny, bool Shines, Action<bool> Pick)? Kinds)
{
    /// <summary>How far one is, where no plate says it.</summary>
    public string Count { get; init; } = "";
    /// <summary>The boxes planned, in place of the grid.</summary>
    public DexPlan? Plan { get; init; }
}

/// <param name="Wall">The Bank's box that lends its wallpaper.</param>
internal sealed record DexPlan(int Box, int Count, string Title, object Key, Func<int, IReadOnlyList<DexCell?>> On, int Wall);

// The Pokédex for two thumbs: the grid follows the finger, one touch shows somebody, and what can be done stands
// under the right thumb. "How to get" takes the grid's place, its ways the card's.
public abstract partial class DexScreen
{
    private const float Head = 26, Cell = 42, Line = 44, Rail = 34;

    private TouchBoard? _board;
    private SlantList? _list, _gamesList, _waysList;
    private SlantBox? _plan;
    private List<int>? _order;
    private int _across = 8;
    private (object? Of, int Cursor) _revealed;
    private (object? Of, int Game, int Way) _hunted;

    private TouchBoard Board => _board ??= new TouchBoard(_canvas, _frame.Request)
    {
        Busy = () => !Loaded || Busy || Router?.IsTop(this) == false,
        Swiped = way => { if (_hunter.Open) NextMissing(way); else if (_choices is null) TurnTouch(way); },
    };

    private protected abstract DexTouch Touching(DexPageScene scene);

    private void FreeTouch()
    {
        _board?.Free();
        _list?.Free();
        _gamesList?.Free();
        _waysList?.Free();
        _plan?.Free();
    }

    private void OnStyleChanged()
    {
        StopLists();
        _finger.Drop();
        _board?.Drop();
        _list?.Stop();
        _plan?.Stop();
        (_choices, _choice, _loose) = (null, 0, null);
        Repaint();
    }

    // ── The grid's own order ───────────────────────────────────────────────

    /// <summary>Everybody in sight, one after the other; while something is looked for, only what is found. Null: there is no such list.</summary>
    private List<int>? Ordered
    {
        get
        {
            if (_order is not null) return _order;
            if (!Loaded || Columns < 10) return null;
            var (first, last) = Range;
            var found = Found;
            _order = [];
            for (var i = first; i <= last; i++)
                if (At(i) is not null && found?.Invoke(i) != false) _order.Add(i);
            return _order;
        }
    }

    private void WalkTouch(List<int> order, int dx, int dy)
    {
        var at = order.IndexOf(Cursor);
        var to = at < 0 ? 0 : at + dx + dy * _across;
        if (to >= 0 && to < order.Count) Go(order[to]);
        else if (dy > 0 && at / _across < (order.Count - 1) / _across) Go(order[^1]);
        else if (Found is not null || !Beyond(dx + dy, -1)) Router?.Still();
    }

    private void TurnTouch(int way)
    {
        if (_plan is not null && Columns < 10) _plan.Bring(way);
        Turn(way);
    }

    /// <summary>A setting was touched: whoever is chosen is somebody still in sight.</summary>
    private void Take(DexChoice choice)
    {
        Chosen(choice);
        _order = null;
        if (Ordered is { Count: > 0 } order && !order.Contains(Cursor)) Go(order[0]);
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(SKCanvas c, SKImageInfo info) => Board.Paint(c, info, a =>
    {
        var h = new SlantPage(a.P);
        _across = 8 + (int)(h.Extra * 0.45f / Cell);
        var scene = Compose();
        var page = Touching(scene);
        var hunts = _hunter.Open;
        var hunt = hunts ? _hunter.Scene(PictureReady) : null;
        var wide = page.Plan is null || hunts ? Head + _across * Cell + 18 : h.Box;
        float Side(float y) => h.L(y) + wide + 16;
        a.Ground();
        a.Layer("side", wide, b => SlantArt.Ground(b, Side, SlantArt.Low), new(Side(h.Height) - 6, 0, h.Width + 1, h.Height));
        if (hunt is not null)
        {
            Asked(a, h, wide);
            Games(a, h, hunt, wide);
            Ways(a, h, hunt, Side);
        }
        else
        {
            if (page.Plan is { } plan) Planned(a, info, h, plan);
            else
            {
                Lands(a, h, scene, Side);
                Cells(a, h, scene, wide);
            }
            if (_choices is { } choices) Settings(a, h, Side, choices);
            else Card(a, h, Side, scene, page);
        }
        // Over the Bank its halls stay in reach; elsewhere the page only says its name.
        if (scene.Halls is { } halls) SlantArt.Halls(a, h, "Bank", 2, [halls.Pokemon.ToString(CultureInfo.InvariantCulture), halls.Items.ToString(CultureInfo.InvariantCulture), ""], Hall);
        else a.Layer("title", scene.Title, b =>
        {
            var t = DialTone.Current;
            var words = scene.Title.Split(' ', 2);
            for (var i = 0; i < words.Length; i++) b.A.Text(words[i], 60, words.Length > 1 ? 14 + i * 15 : 21, t.Rim, shade: t.Shade);
        }, new(54, 0, 124, 44));
        SlantArt.Tools(a, h, hunts ? _hunter.HasForms ? [new("Form", "px_palette", () => _ = AfterHunt(_hunter.PressAsync(PadButton.X)))] : [] : page.Tools);
        a.Back(Leave);
    });

    private void Leave()
    {
        if (_hunter.Open) _hunter.Close();
        else if (_choices is not null) ShowChoices(null);
        else Press(PadButton.B);
    }

    // ── The regions ────────────────────────────────────────────────────────

    private void Lands(TouchArt a, SlantPage h, DexPageScene s, Func<float, float> side)
    {
        var (left, right) = (119f, side(43) - 9);
        a.Layer("regions", (string.Join('|', s.Tabs.Select(x => x.Name + x.Done)), s.Tab, right), b =>
        {
            var t = DialTone.Current;
            var words = s.Tabs.Select(x => ChipArt.Measure(x.Name)).ToList();
            // As much air around each word; the shortest keeps a finger's room.
            var air = (right - left + 3 - words.Sum()) / words.Count - 3;
            var few = words.Count(w => w + air < TouchPage.Finger);
            if (few > 0 && few < words.Count) { air = (right - left + 3 - few * (TouchPage.Finger + 3) - words.OrderBy(w => w).Skip(few).Sum()) / (words.Count - few) - 3; }
            var x = left;
            for (var i = 0; i < words.Count; i++)
            {
                var (to, wide) = (i, MathF.Max(TouchPage.Finger, words[i] + air));
                var shape = h.Lean(x, x + wide, 1, 43);
                var on = i == s.Tab;
                b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                b.A.Text(s.Tabs[i].Name, x + wide / 2 + 20 * h.K, 23, on ? t.Ink : t.ColdInk, align: SKTextAlign.Center, shade: on ? SaveDial.Under : t.Shade);
                if (s.Tabs[i].Done) b.A.Glyph(DialArt.Star, x + wide / 2 + 32 * h.K, 9, Pksm.ShinyGold);
                if (!on) b.Hit(shape, () => { ShowChoices(null); Tab(to); });
                x += wide + 3;
            }
        }, new(left - 4, 0, side(0), 47));
    }

    // ── The grid ───────────────────────────────────────────────────────────

    private void Cells(TouchArt a, SlantPage h, DexPageScene s, float wide)
    {
        var t = DialTone.Current;
        var order = Ordered ?? [];
        var gw = Head + _across * Cell;
        a.A.Plate(SlantPage.Quad(y => h.L(y, -4), y => h.L(y, gw + 25), SlantPage.Top - 3, h.Height + 2, 0), DialPlate.Flat(t.Shade));
        if (!Loaded) return;
        if (order.Count == 0)
        {
            var y = h.Height * 0.45f;
            a.A.Text("Nobody here", h.L(y, gw / 2), y, t.ColdInk, 24, SKTextAlign.Center, t.Shade);
            return;
        }
        var at = order.IndexOf(Cursor);
        var rows = new SlantRows(y => h.L(y), y => h.L(y, gw - 1), SlantPage.Top, h.Height, (order.Count + _across - 1) / _across, Line,
            row => (order, row, at / _across == row ? at : -1, at % _across, at < 0), (b, row, y) => Row(b, h, order, row, at, y)) { Tail = 6 };
        _list ??= new SlantList(_canvas.Dispatcher);
        var of = (Range, order.Count, Found is null);
        if (!of.Equals(_revealed.Of)) _list.Set(0);
        if ((!of.Equals(_revealed.Of) || _revealed.Cursor != Cursor) && at >= 0) _list.Reveal(rows, at / _across);
        _revealed = (of, Cursor);
        _list.Paint(a, h, rows);
    }

    private static readonly SKPaint Hole = new() { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(6, 18, 50), SKBlendMode.SrcIn) };
    private static readonly SKPaint PaleHole = new() { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(150, 172, 206), SKBlendMode.SrcIn) };
    private static readonly SKPaint Seen = new() { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(96, 132, 190, 210), SKBlendMode.SrcATop) };
    private static readonly SKPaint Ring = new() { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };

    private static SKPaint? ShadeOf(DexState state) => state switch { DexState.Owned => null, DexState.Seen => Seen, _ => DialTone.Current.Light ? PaleHole : Hole };

    private void Row(TouchArt b, SlantPage h, List<int> order, int row, int at, float y)
    {
        var t = DialTone.Current;
        var (foot, m) = (y + Line - 1, y + Line / 2 - 0.5f);
        var here = at >= 0 && at / _across == row;
        var step = MathF.Max(1, MathF.Round(4f / 3 * h.P.Unit)) * 3 / h.P.Unit;
        b.A.Plate(SlantPage.Quad(v => h.L(v), v => h.L(v, Head - 2), y, foot, 0), here ? DialPlate.Gloss with { Line = null, Width = 0 } : DialPlate.Flat(t.Light ? t.PlaceTop : PksmPaint.Mix(t.Panel, t.ColdTop, 0.42f)));
        b.A.Text(At(order[row * _across])!.Value.Look.Species.ToString("000", CultureInfo.InvariantCulture), h.L(m, 12), m + 1, here ? t.Ink : TouchArt.Soft, align: SKTextAlign.Center, shade: here ? SaveDial.Under : null);
        var (low, near) = (t.Light ? t.Panel : PksmPaint.Mix(t.Panel, t.ColdTop, 0.24f), t.Light ? t.PlaceTop : PksmPaint.Mix(t.Panel, t.ColdTop, 0.6f));
        for (var c = 0; c < _across; c++)
        {
            var i = row * _across + c;
            float Left(float v) => h.L(v, Head + c * Cell);
            var shape = SlantPage.Quad(Left, v => Left(v) + Cell - 1.5f, y, foot, 0);
            var on = i == at;
            var ground = here || at >= 0 && at % _across == c ? near : low;
            b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Flat(ground));
            if (i >= order.Count || At(order[i]) is not { } cell) continue;
            var (x, place) = (Left(m) + Cell / 2 - 1, order[i]);
            var mon = new SlantMon(cell.Look);
            if (on)
                foreach (var (dx, dy) in ((int, int)[])[(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)])
                    SlantBox.Mon(b.A, Sprites, mon, x + dx * step / 3, m + 1 + dy * step / 3, step, b.Board.Arrived, Ring);
            SlantBox.Mon(b.A, Sprites, mon, x, m + 1, step, b.Board.Arrived, ShadeOf(cell.State));
            if (cell.Star) b.A.Glyph(DialArt.Star, x + 17, m - 15, Pksm.ShinyGold);
            b.Hit(shape, () =>
            {
                if (_choices is not null) ShowChoices(null);
                Go(place);
            });
        }
    }

    private void Planned(TouchArt a, SKImageInfo info, SlantPage h, DexPlan plan)
    {
        _plan ??= new SlantBox(Sprites);
        _plan.Paint(a, info, h, new SlantPages(plan.Wall, plan.Box, plan.Count, plan.Key,
            box => [.. plan.On(box).Select(cell => cell is { } on ? new SlantMon(on.Look, Faint: on.State != DexState.Owned) : (SlantMon?)null)],
            Cursor, place => { if (_choices is not null) ShowChoices(null); Go(place); }, Turn, "Nothing to plan"));
        SlantArt.Bar(a, h, "bar", (plan.Title, plan.Box, plan.Count), plan.Box > 0, plan.Box + 1 < plan.Count, TurnTouch, null, (b, left, right, y) =>
        {
            var t = DialTone.Current;
            var count = $"{plan.Box + 1} of {plan.Count}";
            b.A.Text(count, right, y, t.Light ? t.Ink : t.ColdInk, align: SKTextAlign.Right, shade: SaveDial.Under);
            b.A.Text(ChipArt.Fit(plan.Title, right - ChipArt.Measure(count) - 10 - left), left, y, t.Ink, shade: SaveDial.Under);
        });
    }

    // ── Who is chosen ──────────────────────────────────────────────────────

    private void Card(TouchArt a, SlantPage h, Func<float, float> side, DexPageScene s, DexTouch page)
    {
        if (!Loaded) return;
        var pair = s.Mons.Count > 1;
        var split = (pair ? 196 : 172) + MathF.Round((h.Height - TouchPage.Tall) * 0.45f);
        var crying = Cry() is not null;
        var key = ((s.Number, s.Name, s.Under), string.Join('|', s.Mons), string.Join('|', s.Homes), (s.StampHead, string.Join('|', s.Stamps)), (string.Join('|', s.Notes), s.Empty), (page.Kinds?.Normal, page.Kinds?.Shiny, page.Kinds?.Shines, page.Count), (split, Busy, crying));
        a.Layer("card", key, b =>
        {
            var t = DialTone.Current;
            Stage(b, h, side, s, split, pair, crying);
            var right = h.Width - 10;
            var y = split + 8;
            if (page.Kinds is { } kinds)
            {
                var tall = pair ? 58 : 42;
                for (var i = 0; i < 2; i++)
                {
                    var (shines, on) = (i == 1, kinds.Shines == (i == 1));
                    float From(float v) => side(v) + 12;
                    var shape = i == 0 ? SlantPage.Quad(From, v => (From(v) + h.Width + 6) / 2 - 3, y, y + tall) : SlantPage.Quad(v => (From(v) + h.Width + 6) / 2, _ => h.Width + 6, y, y + tall);
                    b.Button(shape, i == 0 ? "Normal" : "Shiny", null, () => { if (!on) kinds.Pick(shines); }, on ? TouchLook.Lit : TouchLook.Cold, pair ? 24 : 12, small: i == 0 ? kinds.Normal : kinds.Shiny);
                }
                y += tall + 8;
            }
            var foot = pair ? h.Height - 90 : h.Height - 52;
            // What there is to say between them, a line each.
            void Say(string text, SKColor ink)
            {
                if (y + 7 > foot) return;
                b.A.Text(ChipArt.Fit(text, right - side(y + 7) - 14), side(y + 7) + 14, y + 7, ink);
                y += 15;
            }
            if (!pair)
            {
                if (page.Count.Length > 0) Say(page.Count, TouchArt.Soft);
                if (s.Under.Length > 0) Say(s.Under, t.Value);
                if (s.Empty is { } empty) Say(empty, TouchArt.Soft);
                foreach (var home in s.Homes)
                {
                    if (y + 9 > foot) break;
                    var x = side(y + 9) + 14;
                    if (home.Label.Length > 0) { b.A.Text(home.Label, x, y + 9, t.Label); x += MathF.Max(40, ChipArt.Measure(home.Label) + 10); }
                    if (home.Game is { } icon) { b.A.Canvas.DrawImage(SpriteImages.Of(icon), SKRect.Create(ChipArt.Round(x), y, 18, 18), ChipArt.Soft); x += 24; }
                    b.A.Text(ChipArt.Fit(home.Place ?? home.Without, right - x), x, y + 9, home.Place is null ? t.Faint : t.Value);
                    y += 21;
                }
                if (s.StampHead is { } head) Say(head, t.Value);
                if (s.Stamps.Count > 0) y = Stamps(b, side, s.Stamps, y + 2, foot - (s.Notes.Count > 0 ? 17 : 0), right);
                foreach (var note in s.Notes) Say(note, TouchArt.Soft);
            }
            if (s.Number == 0) return;
            var how = SlantPage.Quad(v => side(v) + 12, _ => h.Width + 6, foot + 2, h.Height - 6);
            if (Busy) b.Button(how, "Counting again…", null, null, TouchLook.Read);
            else b.Button(how, "How to get", "art_howtoget", ShowHunt, size: 24, scale: pair ? 2 : 1);
        }, new(side(h.Height) - 4, 0, h.Width + 1, h.Height));
    }

    private void Stage(TouchArt b, SlantPage h, Func<float, float> side, DexPageScene s, float split, bool pair, bool crying)
    {
        var (t, d) = (DialTone.Current, b.A);
        float X(float y) => side(y) + 12;
        var sight = SlantPage.Quad(side, _ => h.Width + 2, -2, split, 0);
        d.Plate(sight, DialPlate.Flat(SlantArt.High));
        if (s.Mons.Any(m => m.Have))
        {
            d.Canvas.Save();
            using var path = DialArt.Path(sight);
            d.Canvas.ClipPath(path);
            d.HeadBeamsOf(side, -2, split, [.. s.Types.Select(x => InfoKit.TypeColor(x).ToSKColor())], DialArt.AtRest);
            d.Canvas.Restore();
        }
        d.Plate(SlantPage.Quad(side, _ => h.Width + 2, split, split + 1, 0), DialPlate.Flat(SlantArt.Edge));
        if (s.Number == 0) return;
        for (var i = 0; i < s.Mons.Count; i++)
        {
            var (look, have) = s.Mons[i];
            var feet = split - (pair ? 22 : 6);
            var from = side(feet) + 12;
            var room = (h.Width - from) / s.Mons.Count;
            var cx = pair ? from + room * (i + 0.5f) : h.Width - 86;
            if (Sprites.TryGetShowdownFront(look, b.Board.Arrived, out var sprite))
            {
                sprite ??= Sprites.GetSprite(look);
                if (sprite is null) Sprites.Warm(look, b.Board.Arrived);
            }
            if (sprite is not null)
            {
                var corner = SlantFile.Stand(b, sprite, cx, feet, pair ? room - 14 : 150, feet - (pair ? 74 : 48), have ? null : t.Light ? PaleHole : Hole, pair ? 4 : 6);
                if (look.Shiny && have) d.Glyph(DialArt.Star, MathF.Min(corner.X + 4, h.Width - 10), MathF.Max(58, corner.Y - 2), Pksm.ShinyGold);
            }
            if (!pair) continue;
            var home = s.Homes.ElementAtOrDefault(i);
            d.Text(ChipArt.Fit(home?.Place ?? home?.Without ?? "", room - 8), cx, split - 11, home?.Place is null ? TouchArt.Soft : t.Value, align: SKTextAlign.Center, shade: t.Shade);
        }
        d.Text($"No. {s.Number:000}", X(18), 18, t.Value, shade: t.Shade);
        var (name, size) = TouchArt.Sized(s.Name, h.Width - 48 - X(39));
        d.Text(name, X(39), 39, t.Rim, size, shade: t.Shade);
        var y = 55f;
        if (pair && s.Under.Length > 0) { d.Text(ChipArt.Fit(s.Under, h.Width - 12 - X(59)), X(59), 59, TouchArt.Soft, shade: t.Shade); y = 69; }
        var at = X(y + 7);
        foreach (var type in s.Types) at = d.TypeTag(type, at, y) + 4;
        if (!CryButton.Shows(s.Number, Here?.Form ?? 0, Session?.Generation ?? 0, false, false)) return;
        DialPoint[] cry = [new(h.Width - 32, 2, 2), new(h.Width + 4, 2), new(h.Width + 4, 44), new(h.Width - 44, 44, 2)];
        d.Plate(cry, crying ? DialPlate.Gloss : DialPlate.Cold);
        SaveDial.Icon(d, "art_cry", h.Width - 18, 23, crying ? t.Ink : t.ColdInk, 1);
        b.Hit(cry, () => _ = CryAsync());
    }

    /// <summary>Every game you have: lit where it was caught, pale where it was only seen.</summary>
    private static float Stamps(TouchArt b, Func<float, float> side, IReadOnlyList<DexStamp> stamps, float top, float foot, float right)
    {
        const float pitch = 23, tall = 24;
        var t = DialTone.Current;
        var across = Math.Max(1, (int)((right - side(top) - 14) / pitch));
        var rows = Math.Max(1, (int)((foot - top) / tall));
        var most = across * rows;
        var shown = Math.Min(stamps.Count, most);
        for (var i = 0; i < shown; i++)
        {
            var y = top + i / across * tall;
            var x = side(y + 10) + 14 + i % across * pitch;
            var box = SKRect.Create(ChipArt.Round(x), y, 20, 20);
            if (i == most - 1 && stamps.Count > most) { b.A.Text($"+{stamps.Count - most + 1}", x + 10, y + 11, TouchArt.Soft, align: SKTextAlign.Center); continue; }
            var stamp = stamps[i];
            b.A.Rect(box.Left, box.Top, box.Right, box.Bottom, stamp.State == DexState.Owned ? t.GlossBottom : t.Page);
            var inside = SKRect.Inflate(box, -1.5f, -1.5f);
            if (stamp.Icon is not { } icon) { b.A.Icon(stamp.Art, inside.Left, inside.Top, stamp.State == DexState.Owned ? t.Rim : t.Faint, 17); continue; }
            b.A.Canvas.DrawImage(SpriteImages.Of(icon), inside, ChipArt.Soft);
            if (stamp.State == DexState.Owned) continue;
            using var veil = new SKPaint { Color = t.Page.WithAlpha((byte)(stamp.State == DexState.Seen ? 140 : 219)) };
            b.A.Canvas.DrawRect(inside, veil);
        }
        return top + (shown + across - 1) / across * tall + 2;
    }

    // ── What is shown ──────────────────────────────────────────────────────

    /// <summary>The settings in the card's place: a switch each, or one of several; the grid answers behind them.</summary>
    private void Settings(TouchArt a, SlantPage h, Func<float, float> side, IReadOnlyList<DexChoice> choices)
    {
        var t = DialTone.Current;
        var pitch = MathF.Min(56, MathF.Floor((h.Height - 62) / choices.Count));
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var y = 4 + i * pitch;
            var shape = SlantPage.Quad(v => side(v) + 12, _ => h.Width + 6, y, y + pitch - 3);
            var m = y + (pitch - 3) / 2;
            var one = choice.Id.Contains(':');
            var on = one && IsOn(choice);
            a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            // A pad's cursor among them.
            if (i == _choice && _byPad) { using var ring = DialArt.Path(shape); a.A.Outline(ring, t.Rim, 2); }
            var (ink, shade) = (on ? t.Ink : t.ColdInk, on ? SaveDial.Under : t.Shade);
            var said = choice.Value is null or "On" or "Off" ? "" : choice.Value.Replace(" / ", " of ");
            var up = said.Length == 0 ? 0 : one ? 8 : 7;
            a.A.Text(choice.Label, side(m) + 28, m + 1 - up, ink, one ? 24 : 12, shade: shade);
            if (up > 0) a.A.Text(said, side(m) + 28, m + 1 + up + (one ? 6 : 1), on ? t.Ink : TouchArt.Soft, shade: shade);
            if (!one) a.Chip(h.Width - 10, m, choice.Value != "Off");
            a.Hit(shape, on ? () => ShowChoices(null) : () => Take(choice));
        }
        var done = SlantPage.Quad(v => side(v) + 12, _ => h.Width + 6, h.Height - 50, h.Height - 6);
        a.Button(done, "Done", null, () => ShowChoices(null), TouchLook.Lit, 24);
    }

    // The last thing pressed was a pad's.
    private bool _byPad;
    private protected virtual bool IsOn(DexChoice choice) => false;

    // ── How to get ─────────────────────────────────────────────────────────

    /// <summary>Who it is about, between the ones missing before and after.</summary>
    private void Asked(TouchArt a, SlantPage h, float wide)
    {
        var (species, form) = _hunter.Of;
        var t = DialTone.Current;
        foreach (var way in (int[])[-1, 1])
        {
            var x = way < 0 ? h.L(43, 2) : h.L(43, wide - 50);
            var shape = h.Lean(x, x + 48, 1, 43);
            a.A.Plate(shape, DialPlate.Cold);
            TouchArt.Chevron(a.A, x + 24 + 21 * h.K, 22, way, t.Light ? t.ColdInk : SKColors.White, 6);
            a.Hit(shape, () => NextMissing(way));
        }
        a.Layer("asked", (species, form, _hunter.FormName, wide), b =>
        {
            var plate = h.Lean(h.L(43, 54), h.L(43, wide - 54), 1, 43);
            b.A.Plate(plate, DialPlate.Gloss, shadow: true);
            var x = h.L(24, 66);
            SlantBox.Mon(b.A, Sprites, new SlantMon(new SpriteLook(species, form, false)), x + 14, 22, MathF.Max(1, MathF.Round(4f / 3 * h.P.Unit)) * 3 / h.P.Unit, b.Board.Arrived);
            var room = h.L(24, wide - 66) - x - 36;
            var (word, size) = TouchArt.Sized(NameOf(species, form), room);
            b.A.Text(word, x + 36, 23, t.Ink, size, shade: SaveDial.Under);
        }, new(h.L(43), 0, h.L(0) + wide, 47));
    }

    private void Games(TouchArt a, SlantPage h, DexHunt hunt, float wide)
    {
        var t = DialTone.Current;
        var gw = wide - 18;
        a.A.Plate(SlantPage.Quad(y => h.L(y, -4), y => h.L(y, gw + 25), SlantPage.Top - 3, h.Height + 2, 0), DialPlate.Flat(t.Shade));
        if (hunt.Games.Count == 0)
        {
            var lines = TouchArt.Words(hunt.Empty ?? "", gw - 40, 3);
            for (var i = 0; i < lines.Count; i++) { var y = h.Height * 0.42f + i * 15; a.A.Text(lines[i], h.L(y, gw / 2), y, t.ColdInk, align: SKTextAlign.Center); }
            return;
        }
        // Yours first, then every other: two words head them.
        var rows = new List<int>();
        for (var i = 0; i < hunt.Games.Count; i++)
        {
            if (i == 0 || hunt.Games[i].Own != hunt.Games[i - 1].Own) rows.Add(hunt.Games[i].Own ? -1 : -2);
            rows.Add(i);
        }
        var slant = new SlantRows(y => h.L(y), y => h.L(y, gw - 1), SlantPage.Top, h.Height, rows.Count, 38, row => (rows[row] < 0 ? rows[row] : (object)hunt.Games[rows[row]], rows[row] == hunt.Game, _hunter.Of), (b, row, y) =>
        {
            var i = rows[row];
            var m = y + 18;
            if (i < 0) { b.A.Text(i == -1 ? "Your games" : "Other games", h.L(m, 14), y + 25, TouchArt.Soft); return; }
            var game = hunt.Games[i];
            var on = i == hunt.Game;
            var shape = SlantPage.Quad(v => h.L(v), v => h.L(v, gw - 1), y, y + 36);
            var none = game.Ways == 0;
            b.A.Plate(shape, on ? DialPlate.Gloss : none ? DialPlate.Rest : DialPlate.Cold);
            var (ink, shade) = (on ? t.Ink : none ? t.Faint : t.ColdInk, on ? SaveDial.Under : t.Shade);
            if (game.Icon is { } icon) b.A.Canvas.DrawImage(SpriteImages.Of(icon), SKRect.Create(ChipArt.Round(h.L(m, 14)), y + 4, 28, 28), ChipArt.Soft);
            else { SaveDial.Icon(b.A, "px_game", h.L(m, 28), m, ink, 1); b.Board.Waits(); }
            var ways = none ? "No way" : game.Ways == 1 ? "1 way" : $"{game.Ways} ways";
            b.A.Text(ways, h.L(m, gw - 14), m + 1, on ? t.Ink : none ? t.Faint : TouchArt.Soft, align: SKTextAlign.Right, shade: shade);
            var (word, size) = TouchArt.Sized(game.Name, gw - 80 - ChipArt.Measure(ways));
            b.A.Text(word, h.L(m, 54), m + 1, ink, size, shade: shade);
            b.Hit(shape, () => _hunter.Look(i, -1));
        });
        _gamesList ??= new SlantList(_canvas.Dispatcher);
        if (!_hunter.Of.Equals(_hunted.Of) || _hunted.Game != hunt.Game)
        {
            if (!_hunter.Of.Equals(_hunted.Of)) _gamesList.Set(0);
            _gamesList.Reveal(slant, Math.Max(0, rows.IndexOf(hunt.Game) - (hunt.Game == 0 ? 1 : 0)));
        }
        _gamesList.Paint(a, h, slant);
    }

    private void Ways(TouchArt a, SlantPage h, DexHunt hunt, Func<float, float> side)
    {
        var t = DialTone.Current;
        var chosen = hunt.AtWays ? hunt.Way : -1;
        var moved = !_hunter.Of.Equals(_hunted.Of) || _hunted.Game != hunt.Game;
        _waysList ??= new SlantList(_canvas.Dispatcher);
        if (hunt.Games.Count == 0) { _hunted = (_hunter.Of, hunt.Game, chosen); return; }
        var game = hunt.Games[hunt.Game];
        var (name, size) = TouchArt.Sized(game.Name, h.Width - 12 - side(22) - 14);
        a.A.Text(name, side(22) + 14, 22, t.Rim, size, shade: t.Shade);
        var catches = _hunter.Catches;
        var left = _hunter.Left is { } said && chosen >= 0 ? TouchArt.Words(said, h.Width - 20 - side(h.Height - 60) - 14, 2) : [];
        var foot = h.Height - (catches ? 54 : 6) - (left.Count > 0 ? 8 + left.Count * 15 : 0);
        if (hunt.Ways.Count == 0) a.A.Text(hunt.Empty ?? "", side(60) + 14, 60, TouchArt.Soft);
        var fits = hunt.Ways.Count * 45 <= foot - 42;
        // The screen's edge stands upright; beside a thumb the rows end leaning as they begin.
        float To(float v) => fits ? h.Width - 6 : side(v) + h.Width - side(42) - 40;
        void Way(TouchArt b, int i, float y)
        {
            var way = hunt.Ways[i];
            var on = i == chosen;
            var shape = SlantPage.Quad(v => side(v) + 12, To, y, y + 42);
            var m = y + 21;
            b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var shade = on ? SaveDial.Under : t.Shade;
            if (HowToGetPaint.KindIcon(way.Kind) is { } kind) b.A.Canvas.DrawImage(kind, SKRect.Create(ChipArt.Round(side(m) + 20), y + 5, 32, 32), ChipArt.Nearest);
            var x = side(m) + 60;
            var end = To(m) - 10;
            if (way.Star) { b.A.Glyph(DialArt.Star, end - 4, m - 8, Pksm.ShinyGold); end -= 14; }
            var (word, large) = TouchArt.Sized(way.Title, end - x, 16);
            b.A.Text(word, x + 3, m - 8, on ? t.Ink : t.ColdInk, large, shade: shade);
            b.A.Text(ChipArt.Fit(way.Under, To(m) - 10 - x), x - 1, m + 10, on ? t.Ink : TouchArt.Soft, shade: shade);
            b.Hit(shape, () => _hunter.Look(hunt.Game, i));
        }
        if (moved) _waysList.Set(0);
        if (fits) a.Layer("ways", (string.Join('|', hunt.Ways), chosen, _hunter.Of, hunt.Game), b => { for (var i = 0; i < hunt.Ways.Count; i++) Way(b, i, 42 + i * 45); }, new(side(foot), 38, h.Width + 1, foot + 3));
        else
        {
            var slant = new SlantRows(v => side(v) + 12, To, 42, foot, hunt.Ways.Count, 45, i => (hunt.Ways[i], i == chosen, _hunter.Of, hunt.Game), Way) { Tail = 4 };
            if (chosen >= 0 && (moved || _hunted.Way != chosen)) _waysList.Reveal(slant, chosen);
            _waysList.Paint(a, h, slant);
        }
        _hunted = (_hunter.Of, hunt.Game, chosen);
        var line = foot + 12f;
        foreach (var row in left) { a.A.Text(row, side(line) + 14, line, t.Value); line += 15; }
        if (!catches) return;
        var plate = SlantPage.Quad(v => side(v) + 12, _ => h.Width + 6, h.Height - 50, h.Height - 6);
        var (of, inGame, at) = (_hunter.Of, hunt.Game, chosen);
        a.Button(plate, "Catch it here", null, () =>
        {
            // Only the way that stood there as the finger came down.
            var now = _hunter.Scene(PictureReady);
            if (_hunter.Of == of && now.Game == inGame && now.AtWays && now.Way == at) _ = AfterHunt(_hunter.PressAsync(PadButton.A));
        }, TouchLook.Lit, 24);
    }
}
