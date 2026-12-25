using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// The pieces of the wound ribbon: a turn of it, the gift's own ribbon that crosses it, the Pokémon
/// standing where they cross, and the header and key bar around them.
/// </summary>
internal sealed partial class MysteryGiftPage
{
    // Where the chosen turn lies, how tall it and the others are, and how far apart they lie.
    private float Sel => _touch ? 228 : 266;
    private float ChosenTall => _touch ? 54 : 46;
    private float TurnTall => _touch ? 44 : 34;
    private float Pitch => _touch ? 48 : 47;
    private float Edge => _touch ? 46 : 18;
    private const float First = 22, Place = 42, CrossWide = 208, FootTop = 333;

    /// <summary>What a turn shows once it's turned over; it draws at the height it's given.</summary>
    private delegate void Back(GiftCloth g, float v);

    private float Cross(GiftCloth g, float v) => 408 + g.Extra + (v - Sel) * GiftCloth.Slope;
    private float TurnAt(float j) => Sel + j * Pitch + (ChosenTall - TurnTall) / 2 * Math.Clamp(j, -1, 1);
    private static SKPoint P(float x, float y) => new(x, y);
    private static string Number(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    private static string Count(int n, string one) => n == 1 ? $"1 {one}" : $"{Number(n)} {one}s";

    // ── The ground ─────────────────────────────────────────────────────────

    /// <summary>One colour falling into another, wide leaning lights, the grid barely there.</summary>
    private void Ground(GiftCloth g, float at, float darker = 0)
    {
        // The colours turn slowly through the four grounds, starting from a page's own.
        var turn = at + (MotionSetting.Decorative ? (Environment.TickCount64 - _openedAt) / 24000f : 0);
        var step = MathF.Floor(turn);
        var into = Ease((turn - step - 0.55f) / 0.45f);
        var (a, b) = (Grounds[(int)step % 4], Grounds[((int)step + 1) % 4]);
        var (top, foot, light) = (Mix(Mix(a.Top, b.Top, into), Dark, darker), Mix(Mix(a.Foot, b.Foot, into), Dark, darker), Mix(Mix(a.Light, b.Light, into), Dark, darker));
        g.On(GiftPlane.Flat);
        var band = g.Pixel ? 4f : 2f;
        for (var y = 0f; y < g.H; y += band) g.Rect(0, y, g.W, y + band, Mix(top, foot, y / g.H));
        foreach (var (x, w, alpha) in new[] { (30f, 90f, 22), (150, 14, 30), (250, 46, 16), (420, 170, 26), (604, 10, 34) })
        {
            var left = x * g.W / 640;
            g.Poly(light.WithAlpha((byte)alpha), P(left + 45, 0), P(left + 45 + w, 0), P(left + w, g.H), P(left, g.H));
        }
        var line = g.Pixel ? 1 : 1 / 3f;
        for (var x = 0; x < g.W; x += 16) g.Rect(x, 0, x + line, g.H, light.WithAlpha((byte)(x % 32 == 0 ? 26 : 16)));
        for (var y = 0; y < g.H; y += 16) g.Rect(0, y, g.W, y + line, light.WithAlpha((byte)(y % 32 == 0 ? 26 : 16)));
    }

    // ── The ribbon ─────────────────────────────────────────────────────────

    /// <summary>A length of ribbon: its cloth, a lit top edge, a shaded foot, a running stitch along both sides.</summary>
    private static void Band(GiftCloth g, float x0, float x1, float v, float tall, SKColor cloth, SKColor? stitch = null, bool cutStart = false, bool cutEnd = false, float alpha = 1)
    {
        if (x1 <= x0) return;
        const float notch = 9;
        SKColor A(SKColor c) => c.WithAlpha((byte)(255 * alpha));
        if (g.Pixel) v = MathF.Round(v);
        var (t, b) = (v - tall / 2, v + tall / 2);
        if (cutStart && cutEnd) g.Poly(A(cloth), P(x0, t), P(x1, t), P(x1 - notch, v), P(x1, b), P(x0, b), P(x0 + notch, v));
        else if (cutEnd) g.Poly(A(cloth), P(x0, t), P(x1, t), P(x1 - notch, v), P(x1, b), P(x0, b));
        else if (cutStart) g.Poly(A(cloth), P(x0, t), P(x1, t), P(x1, b), P(x0, b), P(x0 + notch, v));
        else g.Rect(x0, t, x1, b, A(cloth));
        (float From, float To) Along(float y, float inside)
        {
            var into = notch * (1 - Math.Abs(y - v) / (tall / 2));
            return (x0 + (cutStart ? into : 0) + inside, x1 - (cutEnd ? into : 0) - inside);
        }
        var (from, to) = Along(t + 0.5f, 0);
        g.Rect(from, t, to, t + 1, A(Mix(cloth, White, 0.35f)));
        (from, to) = Along(b - 1, 0);
        g.Rect(from, b - 2, to, b, A(Mix(cloth, Dark, 0.35f)));
        if (tall < 14) return;
        g.Stitches(A(stitch ?? Mix(cloth, White, 0.3f)), path =>
        {
            foreach (var y in new[] { t + 3, b - 5 })
            {
                var (start, end) = Along(y, 4);
                var at = g.Pixel ? MathF.Round(y) : y;
                for (var x = MathF.Floor(start / 6) * 6 + 6; x < end - 3; x += 6) path.AddRect(SKRect.Create(x, at, 3, 1));
            }
        });
    }

    /// <summary>The gift's own ribbon, across the others: one stripe per colour, from <paramref name="v0"/> to <paramref name="v1"/>.</summary>
    private static void Tall(GiftCloth g, Func<float, float> x, float v0, float v1, IReadOnlyList<SKColor> colours, float wide)
    {
        if (v1 <= v0 || wide < 1) return;
        var n = colours.Count;
        for (var i = 0; i < n; i++)
        {
            var (a, b) = (wide * i / n, wide * (i + 1) / n);
            g.Poly(colours[i], P(x(v0) + a, v0), P(x(v0) + b, v0), P(x(v1) + b, v1), P(x(v1) + a, v1));
        }
        if (wide < 12) return;
        foreach (var (at, c) in new[] { (0f, Mix(colours[0], White, 0.3f)), (wide - 2, Mix(colours[^1], Dark, 0.3f)) })
            g.Poly(c, P(x(v0) + at, v0), P(x(v0) + at + 2, v0), P(x(v1) + at + 2, v1), P(x(v1) + at, v1));
        foreach (var (at, c) in new[] { (5f, Mix(colours[0], White, 0.38f)), (wide - 6, Mix(colours[^1], White, 0.38f)) })
            g.Stitches(c, path =>
            {
                for (var v = MathF.Floor(v0 / 6) * 6 + 3; v < v1 - 3; v += 6) path.AddRect(SKRect.Create(x(v) + at, v, 1, 3));
            });
    }

    // The ribbon crosses the whole sheet, however tall it is.
    private static float Above(GiftCloth g) => -10 - g.Down - g.Extra * GiftCloth.Slope;
    private static float Below(GiftCloth g) => g.H + 90;

    private void OwnRibbon(GiftCloth g, IReadOnlyList<SKColor> colours, float share = 1)
    {
        g.On(GiftPlane.Lean);
        var inset = (1 - share) * CrossWide / 2;
        Tall(g, v => Cross(g, v) + inset, Above(g), Below(g), colours, CrossWide * share);
    }

    /// <summary>Received: the running stitch closes up and turns gold.</summary>
    private static void GoldThread(GiftCloth g, float x0, float x1, float v, float tall)
    {
        g.Rect(x0, v + tall / 2 - 6, x1, v + tall / 2 - 3, new SKColor(238, 164, 32));
        g.Rect(x0, v + tall / 2 - 6, x1, v + tall / 2 - 5, new SKColor(255, 220, 120));
    }

    private static void Gem(GiftCloth g, float x, float v) => g.Poly(Hot, P(x, v - 3.5f), P(x + 3.5f, v), P(x, v + 3.5f), P(x - 3.5f, v));

    private static readonly string[] StarRows = ["....#....", "...###...", "...###...", "#########", ".#######.", "..#####..", "..#####..", ".###.###.", ".#.....#."];

    private static void Star(GiftCloth g, float x, float v, SKColor? colour = null)
    {
        if (g.Pixel) (x, v) = (MathF.Round(x), MathF.Round(v));
        g.Stitches(colour ?? new SKColor(226, 150, 20), path =>
        {
            for (var j = 0; j < 9; j++)
                for (var i = 0; i < 9; i++)
                    if (StarRows[j][i] == '#') path.AddRect(SKRect.Create(x + i, v + j, 1, 1));
        });
    }

    private static void Corners(GiftCloth g, float x, float v, float wide, float tall, SKColor c)
    {
        if (g.Pixel) (x, v) = (MathF.Round(x), MathF.Round(v));
        foreach (var sx in new[] { -1, 1 })
            foreach (var sy in new[] { -1, 1 })
            {
                var (a, b) = (x + sx * wide / 2, v + sy * tall / 2);
                g.Rect(Math.Min(a, a - 9 * sx), Math.Min(b, b - 2 * sy), Math.Max(a, a - 9 * sx), Math.Max(b, b - 2 * sy), c);
                g.Rect(Math.Min(a, a - 2 * sx), Math.Min(b, b - 9 * sy), Math.Max(a, a - 2 * sx), Math.Max(b, b - 9 * sy), c);
            }
    }

    private SKColor DyeOf(Spool s, int turn) => Dyes[s.Turns[s.Around(turn)].Group % Dyes.Length];

    /// <summary>The far side of the ribbon, going from the end of a turn to the start of the next.</summary>
    private void Behind(GiftCloth g, Spool s, int at, float shift, int more)
    {
        g.On(GiftPlane.Lean);
        for (var j = -3 - more; j <= 3 + more; j++)
        {
            if (!s.Endless && (at + j < 0 || at + j >= s.Turns.Count - 1)) continue;
            var (a, b) = (TurnAt(j - shift), TurnAt(j + 1 - shift));
            g.Poly(Mix(DyeOf(s, at + j), Dark, 0.66f), P(g.W + 6, a - 15), P(g.W + 6, a + 15), P(Edge + 2, b + 12), P(Edge + 2, b - 12));
        }
    }

    /// <summary>One turn of the ribbon and the gifts on it, or what is written on its back.</summary>
    private void Turn(GiftCloth g, Spool? s, int turn, float v, float tall, float lit, SKColor dye, Look o, bool cutEnd, bool chosen, float dx, float flip, Back? back)
    {
        if (_touch) { TouchTurn(g, s, turn, v, tall, lit, dye, o, cutEnd, chosen, dx, flip, back); return; }
        var pass = s?.Turns[s.Around(turn)];
        if (g.Pixel) v = MathF.Round(v);
        g.On(GiftPlane.Lean, dx);
        var cloth = Mix(dye, Cloth, MathF.Pow(lit, 1.4f));
        if (back is not null && lit == 0) cloth = Mix(dye, Dark, 0.3f);
        var places = pass is null ? 0 : pass.Count + (pass.Head ? 1 : 0);
        Band(g, Edge, cutEnd ? First + Place * places + 14 : g.W + 6, v, tall * Math.Max(0.06f, flip), cloth, Mix(Mix(dye, White, 0.3f), Seam, lit), cutEnd: cutEnd);
        if (flip <= 0.9f) return;
        if (back is not null) { back(g, v); return; }
        if (s is null || pass is null) return;
        if (pass.Head)
        {
            var x = First + Place / 2;
            g.Rect(Edge, v - tall / 2, x + 19, v + tall / 2, lit < 0.5f ? Mix(cloth, Dark, 0.45f) : Ink);
            // A longer title takes both lines; how many there are is said at the top anyway.
            var (one, two) = GiftCloth.Two(s.TitleOf(pass.Group) is var title && GiftCloth.Wide(title) > 38 ? GiftArt.Initials(title) : title, 38);
            g.Text(x - 1, v - 6, one, White, align: SKTextAlign.Center);
            g.Text(x - 1, v + 8, two.Length > 0 ? two : Number(s.CountOf(pass.Group)), two.Length > 0 ? White : Soft, align: SKTextAlign.Center);
        }
        for (var i = 0; i < pass.Count; i++)
        {
            var e = s.Page.Items[pass.Start + i];
            var x = First + Place * (i + (pass.Head ? 1 : 0) + 0.5f);
            if (Got(e)) GoldThread(g, x - 18, x + 18, v, tall);
            if (Lacks(e)) Gem(g, x - 15, v - tall / 2 + 9);
        }
        if (chosen) Corners(g, First + Place * (_column + 0.5f), v, Place - 2, ChosenTall - 5, Hot);
        g.On(GiftPlane.Flat);
        for (var i = 0; i < pass.Count; i++)
        {
            var index = pass.Start + i;
            var x = First + Place * (i + (pass.Head ? 1 : 0) + 0.5f);
            Mini(g, s.Page.Items[index], x - dx, g.Y(x, v) - 1);
            if (o.Live) g.Hit(new SKRect(x - Place / 2, g.Y(x, v) - tall / 2, x + Place / 2, g.Y(x, v) + tall / 2), () => TapGift(index, turn));
        }
    }

    // ── What stands on it ──────────────────────────────────────────────────

    /// <summary>A gift small, on its turn: its box icon, its egg, or its item.</summary>
    private void Mini(GiftCloth g, WonderCardEntry e, float x, float y, float alpha = 1, SKColor? bare = null)
    {
        if (e.Gift.Kind == EventGiftKind.Item)
        {
            if (e.Gift.Details?.Items.FirstOrDefault()?.Name is { } name && ItemOf(name) is { } item) g.Picture(item.Image, item.Drawn, x, y, 1, alpha: alpha);
            else if (GiftCloth.IconOf("art_gift") is { } gift) g.Picture(gift, SKRect.Create(gift.Width, gift.Height), x, y, 1, alpha: alpha, tint: bare ?? Pale);
            return;
        }
        if (e.Gift.Details?.IsEgg == true && EggArt() is { } egg) { g.Picture(egg.Image, egg.Drawn, x, y, 1, alpha: alpha); return; }
        Mini(g, LookOf(e.Gift), x, y, alpha);
    }

    private void Mini(GiftCloth g, SpriteLook look, float x, float y, float alpha = 1)
    {
        if (!_sprites.TryGetShowdownIcon(look, Repaint, out var sheet, out var cell)) return;
        if (sheet is not null) { g.Picture(ImageOf(sheet), cell, x, y, 1, alpha: alpha); return; }
        if (_sprites.GetSprite(look) is not { } own) { _sprites.Warm(look, Repaint); return; }
        g.Picture(ImageOf(own), SKRect.Create(own.Width, own.Height), x, y, Math.Min(1, 30f / own.Height), alpha: alpha);
    }

    /// <summary>The gift large, standing on the crossing: <paramref name="y"/> is where its feet are.</summary>
    private void Portrait(GiftCloth g, WonderCardEntry e, float x, float y, float k = 2, float alpha = 1, float dark = 0)
    {
        if (alpha <= 0) return;
        g.On(GiftPlane.Flat);
        var d = e.Gift.Details;
        var hidden = new SKColor(30, 10, 40);
        if (e.Gift.Kind == EventGiftKind.Item)
        {
            var items = d?.Items.Take(5).ToArray() ?? [];
            var places = new[] { (0f, -88f), (-70, -128), (72, -104), (-64, -44), (56, -34) };
            // A card with nothing to hand over keeps the present.
            for (var i = 0; i < Math.Max(1, items.Length); i++)
            {
                var (px, py) = places[i];
                // Lying higher on the screen, they stand closer together.
                if (_touch) py *= 0.82f;
                if (i < items.Length && ItemOf(items[i].Name) is { } item)
                    g.Picture(item.Image, item.Drawn, x + px, y + py, i > 0 ? 3 : items.Length > 1 ? _touch ? 4 : 5 : 6, alpha: alpha, dark: dark, shadow: hidden);
                else if (i == 0 && GiftCloth.IconOf("art_gift") is { } gift)
                    g.Picture(gift, SKRect.Create(gift.Width, gift.Height), x + px, y + py, _touch ? 3 : 4, alpha: alpha, tint: Pale);
            }
            return;
        }
        var big = BigOf(LookOf(e.Gift));
        if (d?.IsEgg == true && EggArt() is { } egg)
        {
            // What will hatch, only as a shape behind its egg.
            if (big is { } inside) g.Picture(inside.Image, inside.Drawn, x + 14, y + 6, inside.Drawn.Height * (k + 1) <= y ? k + 1 : k, feet: true, alpha: alpha, tint: Mix(Colours(e)[0], White, 0.24f));
            g.Picture(egg.Image, egg.Drawn, x, y - 8, k >= 3 ? 9 : 6, feet: true, alpha: alpha, dark: dark, shadow: hidden);
            return;
        }
        if (big is { } art) g.Picture(art.Image, art.Drawn, x, y, art.Large ? k / 2 : k, feet: true, alpha: alpha, dark: dark, shadow: hidden);
    }

    private float PortraitX(GiftCloth g) => Cross(g, 180) + CrossWide / 2;
    /// <summary>Its feet are just behind the white ribbon; the tallest go down further behind it, so that their heads stay on the screen.</summary>
    private float PortraitFeet(GiftCloth g, WonderCardEntry e)
    {
        var feet = g.Y(PortraitX(g), Sel) - ChosenTall / 2 + 14;
        if (IsItem(e) || e.Gift.Details?.IsEgg == true || BigOf(LookOf(e.Gift)) is not { } art) return feet;
        return Math.Clamp(art.Drawn.Height * 2 + 4, feet, feet + ChosenTall - 20);
    }

    private void Flags(GiftCloth g, WonderCardEntry e, float right, float v)
    {
        var tags = LanguagesOf(e);
        if (tags.Count == 0) return;
        var row = tags.Count > 6 ? (tags.Count + 1) / 2 : tags.Count > 4 ? 3 : tags.Count > 3 ? 2 : tags.Count;
        var x0 = right - (row - 1) * 19;
        for (var i = 0; i < tags.Count; i++)
            if (FlagOf(tags[i]) is { } flag) g.Detailed(flag, x0 + i % row * 19, v + (tags.Count > row ? -7 : 0) + i / row * 14, 52 / 3f);
    }

    /// <summary>How far the flags reach in from the right.</summary>
    private float FlagsWide(WonderCardEntry e)
    {
        var n = LanguagesOf(e).Count;
        return n == 0 ? 8 : (n > 6 ? (n + 1) / 2 : n > 4 ? 3 : n > 3 ? 2 : n) * 19 + 10;
    }

    /// <summary>Its name on the white turn, past the crossing's edge.</summary>
    private void NameOn(GiftCloth g, WonderCardEntry e, float alpha = 1)
    {
        g.On(GiftPlane.Lean, alpha: alpha);
        var x = Cross(g, Sel) + 12;
        var item = e.Gift.Kind == EventGiftKind.Item;
        var flags = item ? 8 : FlagsWide(e);
        var level = item || e.Gift.Details?.IsEgg == true ? "" : $"Lv. {e.Gift.Level}";
        var room = g.W - x - flags - (level.Length > 0 ? 8 + GiftCloth.Wide(level) : 0) - 6;
        var name = NameOf(e);
        // A name too long for the large letters takes the small ones, on two lines if it must.
        if (GiftCloth.Wide(name, 6) <= room) x = g.Text(x, Sel + 1, name, Ink, 6) + 8;
        else
        {
            var (one, two) = GiftCloth.Two(name, room);
            g.Text(x, two.Length > 0 ? Sel - 6 : Sel + 1, one, Ink);
            g.Text(x, Sel + 8, two, Ink);
            x += Math.Max(GiftCloth.Wide(one), GiftCloth.Wide(two)) + 8;
        }
        if (e.Gift.Shiny) Star(g, x, Sel - 14);
        g.Text(x, Sel + 6, level, Level);
        if (!item) Flags(g, e, g.W - 16, Sel);
    }

    private static void MoveLine(GiftCloth g, float x, float v, string move, int type, SKColor? shade, float room)
    {
        var c = Type(type);
        g.Rect(x, v - 4, x + 7, v + 4, Mix(c, White, 0.25f));
        g.Rect(x, v + 3, x + 7, v + 4, Mix(c, Dark, 0.4f));
        g.Text(x + 11, v, GiftCloth.Cut(move, room), White, shade: shade);
    }

    /// <summary>What the card fixes, on its own ribbon under the crossing.</summary>
    private void Under(GiftCloth g, WonderCardEntry e, bool open)
    {
        g.On(GiftPlane.Lean);
        var d = e.Gift.Details ?? new EventGiftDetails();
        var colours = Colours(e);
        SKColor Shade(int side) => Mix(colours[Math.Min(side, colours.Count - 1)], Dark, 0.65f);
        var v = Sel + ChosenTall / 2 + 13;
        if (e.Gift.Kind == EventGiftKind.Item)
        {
            if (open) { g.Text(Cross(g, v) + 12, v, GiftCloth.Cut(Printed(e), CrossWide - 24), White, shade: Shade(0)); Games(g, e, Sel + 70); return; }
            foreach (var item in d.Items.Take(5))
            {
                var x = Cross(g, v);
                g.Rect(x + 10, v - 7, x + CrossWide - 10, v + 7, Dark.WithAlpha(150));
                var many = $"×{item.Quantity}";
                g.Text(x + 14, v, GiftCloth.Cut(item.Name, CrossWide - 36 - GiftCloth.Wide(many)), White);
                g.Text(x + CrossWide - 14, v, many, White, align: SKTextAlign.Right);
                v += 15;
            }
            return;
        }
        var facts = new (string Icon, string Text)[]
        {
            ("px_calendar", open ? "" : Given(e)), ("px_ball", d.BallName), ("px_ability", d.FixedAbility), ("px_nature", d.FixedNature),
            ("px_item", d.HeldItemName), ("art_stats", d.PerfectIvs == 0 ? "" : d.PerfectIvs == 1 ? "1 max IV" : $"{d.PerfectIvs} max IVs"),
        }.Where(f => f.Text.Length > 0).Take(open ? 6 : 4).ToArray();
        // Its own title comes under the one shown, or in its place when the facts leave no room for both.
        var (printed, full) = (open ? Printed(e) : "", facts.Length > 4);
        g.Text(Cross(g, v) + 12, v, GiftCloth.Cut(full && printed.Length > 0 ? printed : e.Title, CrossWide - 24), White, shade: Shade(0));
        v += 18;
        // With more than two lines of them they close up: the games come after.
        var rows = (facts.Length + 1) / 2 + (printed.Length > 0 && !full ? 1 : 0);
        var line = open && rows > 2 ? 15 : 18;
        if (line < 18) v -= 2;
        if (printed.Length > 0 && !full)
        {
            g.Text(Cross(g, v) + 12, v, GiftCloth.Cut(printed, CrossWide - 24), White, shade: Shade(0));
            v += line;
        }
        for (var i = 0; i < facts.Length; i++)
        {
            var x = Cross(g, v) + 12 + i % 2 * 98;
            g.Icon(facts[i].Icon, x + 8, v, Pale);
            g.Text(x + 20, v, GiftCloth.Cut(facts[i].Text, i % 2 == 0 && i == facts.Length - 1 ? 172 : 74), White, shade: Shade(i % 2));
            if (i % 2 == 1 || i == facts.Length - 1) v += line;
        }
        if (open) { Games(g, e, rows < 3 ? Sel + 100 : Sel + 107, rows < 3 ? 28 : 24); return; }
        for (var i = 0; i < Math.Min(4, d.Moves.Count); i++)
        {
            var x = Cross(g, v) + 14 + i % 2 * 98;
            // A move that was searched for is the reason this gift was found.
            if (Searched(d.Moves[i])) g.Rect(x - 4, v - 7, x + 92, v + 7, Hot);
            MoveLine(g, x, v, d.Moves[i], TypeOfMove(d, i), Shade(i % 2), 84);
            if (i % 2 == 1) v += 16;
        }
    }

    /// <summary>The games the card was made for.</summary>
    private void Games(GiftCloth g, WonderCardEntry e, float v, float side = 28)
    {
        var games = GiftArt.GamesOf(e.Source?.Games);
        var step = games.Count > 5 ? 31 : 36;
        for (var i = 0; i < Math.Min(6, games.Count); i++)
            if (GiftArt.GameIcon(games[i], Repaint) is { } icon) g.Detailed(icon, Cross(g, v) + 26 + i * step, v, side, smooth: true);
    }

    // ── Around it ──────────────────────────────────────────────────────────

    private void Title(GiftCloth g)
    {
        if (_touch) TouchTitle(g);
        else Named(g);
    }

    private static void Named(GiftCloth g)
    {
        g.On(GiftPlane.Flat);
        g.Text(14, 15, "WONDER CARDS", Soft);
        g.Text(14, 33, "Mystery Gift", White, g.Pixel ? 6 : 5);
    }

    /// <summary>What a page is about, beside its title: a year between L and R, or an icon and a word.</summary>
    private sealed record Heading(string Name, string First = "", string Second = "", bool Keys = false, string? Icon = null, SKColor? Said = null);

    private void Head(GiftCloth g, Heading h)
    {
        Title(g);
        const float x = 178;
        var icon = h.Keys || h.Icon is null ? null : GiftCloth.IconOf(h.Icon);
        var name = x + (h.Keys ? 24 : icon is null ? 0 : icon.Width + 6);
        // Where the crossing passes at this height, over there to the right.
        var right = Cross(g, 76 - g.Down) - 3;
        var notes = Math.Max(GiftCloth.Wide(h.First), GiftCloth.Wide(h.Second));
        var room = right - name - notes - (h.Keys ? 32 : 8);
        float wide;
        if (GiftCloth.Wide(h.Name, 6) <= room) wide = g.Text(name, 24, h.Name, White, 6) - name;
        else
        {
            var (one, two) = GiftCloth.Two(h.Name, Math.Max(60, room));
            g.Text(name, two.Length > 0 ? 17 : 24, one, White);
            g.Text(name, 31, two, White);
            wide = Math.Max(GiftCloth.Wide(one), GiftCloth.Wide(two));
        }
        var at = name + wide + (h.Keys ? 31 : 8);
        g.Text(at, h.Second.Length > 0 ? 17 : 24, h.First, White);
        g.Text(at, 31, h.Second, h.Said ?? Gold);
        if (icon is not null) g.Icon(h.Icon!, x + icon.Width / 2f, 24, Pink);
        if (!h.Keys) return;
        g.Key("L", x + 8, 24);
        g.Key("R", name + wide + 13, 24);
        g.Hit(new SKRect(x - 6, 8, x + 22, 40), () => OnPadButton(PadButton.L));
        g.Hit(new SKRect(name + wide, 8, name + wide + 27, 40), () => OnPadButton(PadButton.R));
    }

    /// <summary>The whole ribbon at the left edge, one thread per turn; the white one is here.</summary>
    private void Threads(GiftCloth g, Spool s, int at)
    {
        g.On(GiftPlane.Lean);
        var n = s.Turns.Count;
        // One turn is all there is: nothing to find one's way in.
        if (n < 2) { _threads = default; return; }
        const float top = 92, foot = 330;
        var step = Math.Min(4, (foot - top) / n);
        g.Rect(2, top - 4, 14, top + n * step + 4, Dark.WithAlpha(150));
        for (var i = 0; i < n; i++)
        {
            var v = top + i * step;
            if (i != at) g.Rect(4, v, 12, v + Math.Max(1, step - 1), Mix(DyeOf(s, i), White, Math.Abs(i - at) < 4 ? 0.4f : 0.12f));
        }
        g.Rect(2, top + at * step, 16, top + at * step + Math.Max(1, step - 1) + 1, White);
        var (y0, y1) = (g.Y(8, top - 4), g.Y(8, top + n * step + 4));
        _threads = (new SKRect(0, y0 * g.Unit, 20 * g.Unit, y1 * g.Unit), n);
    }

    /// <summary>A key of the bar; an empty label leaves the key to the page.</summary>
    private readonly record struct Cap(string Glyph, string Does, PadButton Button);

    private void Foot(GiftCloth g, IReadOnlyList<Cap> keys, string? says)
    {
        // For the fingers every key of the bar is a plate of the page.
        if (_touch) return;
        g.On(GiftPlane.Flat);
        var top = g.H - (360 - FootTop);
        g.Rect(0, top, g.W, g.H, Dark.WithAlpha(235));
        var (x, y) = (g.W - 10, top + 14);
        for (var i = keys.Count - 1; i >= 0; i--)
        {
            var right = x;
            x -= GiftCloth.Wide(keys[i].Does);
            g.Text(x, y, keys[i].Does, White);
            x -= 13;
            g.Key(keys[i].Glyph, x, y);
            var button = keys[i].Button;
            g.Hit(new SKRect(x - 13, top, right + 4, g.H), () => OnPadButton(button));
            x -= 21;
        }
        if (says is { Length: > 0 }) g.Text(12, y, GiftCloth.Cut(says, x - 4), Soft);
    }
}
