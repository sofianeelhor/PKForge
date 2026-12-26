using System.Globalization;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

// The pieces of the pages made for two thumbs. Each paints itself and registers what it does.
internal sealed partial class TouchArt
{
    // ── Looks ──────────────────────────────────────────────────────────────

    /// <summary>Red: what throws something away.</summary>
    public static DialPlate Danger => T.Light ? SaveDial.Bad : new(new(150, 44, 56), new(98, 24, 40), new(236, 112, 112), 1);
    public static DialPlate Fine => T.Light ? SaveDial.Good : new(new(14, 92, 66), new(10, 66, 52), new(86, 206, 126), 1);
    public static SKColor DangerInk => T.Light ? SaveDial.MoodInk(-1) : new(255, 206, 206);
    public static SKColor FineInk => T.Light ? SaveDial.MoodInk(1) : new(190, 250, 210);
    /// <summary>Words beside others, on whatever they stand.</summary>
    public static SKColor Soft => PksmPaint.Mix(T.Label, T.Value, 0.55f);

    public static DialPlate PlateOf(TouchLook look) => look switch
    {
        TouchLook.Lit => DialPlate.Gloss, TouchLook.Red => Danger, TouchLook.Off => DialPlate.Rest, TouchLook.Read => DialPlate.Flat(T.Dark), _ => DialPlate.Cold,
    };

    public static SKColor InkOf(TouchLook look) => look switch
    {
        TouchLook.Lit => T.Ink, TouchLook.Red => DangerInk, TouchLook.Off => T.Faint, TouchLook.Read => T.Value, _ => T.ColdInk,
    };

    private static SKColor ShadeOf(TouchLook look) => look == TouchLook.Lit ? SaveDial.Under : T.Shade;

    /// <summary>Words on as many lines as they are given at most; what is left over is cut.</summary>
    public static IReadOnlyList<string> Words(string text, float room, int most, float size = 12)
    {
        if (text.Length == 0) return [];
        if (ChipArt.Measure(text, size) <= room) return [text];
        var k = size / 12;
        var lines = SaveDial.Wrap(text, room / k).ToList();
        if (lines.Count > most) lines = [.. lines.Take(most - 1), string.Join(' ', lines.Skip(most - 1))];
        return [.. lines.Select(l => ChipArt.Fit(l, room, size))];
    }

    /// <summary>The largest of the page's sizes a text fits in, from one asked for; cut at the smallest.</summary>
    public static (string Text, float Size) Sized(string text, float room, float size = 24)
    {
        while (size > 12 && ChipArt.Measure(text, size) > room) size -= size > 24 ? 12 : size > 16 ? 8 : 4;
        return (ChipArt.Fit(text, room, size), size);
    }

    /// <summary>Between which places a shape stands at a height.</summary>
    public static (float Left, float Right) Across(ReadOnlySpan<DialPoint> shape, float y)
    {
        float left = float.MaxValue, right = float.MinValue;
        for (var i = 0; i < shape.Length; i++)
        {
            var (a, b) = (shape[i], shape[(i + 1) % shape.Length]);
            if (y < MathF.Min(a.Y, b.Y) || y > MathF.Max(a.Y, b.Y)) continue;
            var x = a.Y == b.Y ? a.X : a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y);
            (left, right) = (MathF.Min(left, MathF.Min(x, a.Y == b.Y ? b.X : x)), MathF.Max(right, MathF.Max(x, a.Y == b.Y ? b.X : x)));
        }
        return (left, right);
    }

    // ── The page ───────────────────────────────────────────────────────────

    /// <summary>Between these heights a row runs off the right side: beside a phone's camera it isn't carried on.</summary>
    public void Cut(float top, float foot) => ScreenEdge.Cut(top * page.Unit, foot * page.Unit);

    /// <summary>The page's own ground, to every edge of the screen.</summary>
    public void Ground()
    {
        ScreenEdge.Grid(page.Unit, 4, 11, T.Page, T.Grid);
        Layer("ground", 0, b =>
        {
            var (w, h) = (b.P.Width, b.P.Height);
            b.A.Rect(0, 0, w + 1, h + 1, T.Page);
            for (var x = 4f; x < w; x += 11) b.A.Rect(x, 0, x + 1, h + 1, T.Grid);
            for (var y = 4f; y < h; y += 11) b.A.Rect(0, y, w + 1, y + 1, T.Grid);
        });
    }

    /// <summary>The way back, in the corner.</summary>
    public void Back(Action act)
    {
        Layer("back", 0, b =>
        {
            b.A.Plate([new(-2, -2), new(50, -2), new(44, 38, 1), new(-2, 38)], DialPlate.Cold);
            Arrow(b.A, 12, 19, 21, T.Light ? T.ColdInk : SKColors.White);
        }, new(0, 0, 54, 42));
        Hit([new(0, 0), new(54, 0), new(48, 42), new(0, 42)], act);
    }

    /// <summary>An arrow that points left, from its tip.</summary>
    public static void Arrow(ChipArt a, float x, float y, float wide, SKColor ink)
    {
        var k = wide / 21;
        a.Poly(ink, new(x, y), new(x + 10 * k, y - 10 * k), new(x + 10 * k, y - 4 * k), new(x + wide, y - 4 * k), new(x + wide, y + 4 * k), new(x + 10 * k, y + 4 * k), new(x + 10 * k, y + 10 * k));
    }

    /// <summary>Two strokes that point left (-1) or right (1); up (-2) or down (2).</summary>
    /// <param name="single">One stroke: a step inside something, not from one thing to the next.</param>
    public static void Chevron(ChipArt a, float x, float y, int way, SKColor ink, float tall = 7, bool single = false)
    {
        for (var j = single ? 0 : -1; j <= 1; j += 2)
            for (var q = -tall; q <= tall; q++)
            {
                var along = Math.Sign(way) * (tall - MathF.Abs(q)) - Math.Sign(way) * tall / 2 + j * 4;
                if (Math.Abs(way) == 1) a.Rect(x + along - 1, y + q, x + along + 2, y + q + 1, ink);
                else a.Rect(x + q, y + along - 1, x + q + 1, y + along + 2, ink);
            }
    }

    private static readonly (string Icon, string Word)[] Faces = [("boxes", "Boxes"), ("card", "Trainer"), ("art_misctools", "Tools")];

    /// <summary>The left wheel's middle: the save's three sides.</summary>
    /// <param name="rest">The other sides can't be turned to now.</param>
    public void Hub(int face, Action<int> turn, IReadOnlyList<(string Icon, string Word)>? faces = null, bool rest = false)
    {
        faces ??= Faces;
        var pitch = page.Height < 420 ? 72f : 76f;
        var first = page.Height < 420 ? 76f : page.Cy - pitch * 1.5f + 3;
        Layer("hub", (face, rest, string.Join('|', faces)), b =>
        {
            for (var i = 0; i < faces.Count; i++)
            {
                var y = first + i * pitch;
                var look = i == face ? TouchLook.Lit : rest ? TouchLook.Off : TouchLook.Cold;
                b.A.Plate(Face(y, pitch - 8), PlateOf(look));
                SaveDial.Icon(b.A, faces[i].Icon, 22, y + 24, InkOf(look), 1);
                b.A.Text(faces[i].Word, 23, y + 47, InkOf(look), align: SKTextAlign.Center, shade: ShadeOf(look));
            }
        }, new(0, first - 4, 54, first + faces.Count * pitch));
        for (var i = 0; i < faces.Count; i++)
        {
            var to = i;
            Hit(Face(first + i * pitch, pitch - 8), i == face || rest ? null : () => turn(to));
        }

        static DialPoint[] Face(float y, float tall) => [new(-3, y), new(42, y), new(46, y + 6), new(46, y + tall - 6), new(42, y + tall), new(-3, y + tall)];
    }

    /// <summary>The page's name, plain, right of the way back; a small line under it. Returns where it ends.</summary>
    public float Title(string text, float x, float room, string small = "")
    {
        var (word, size) = Sized(text, room);
        var wide = ChipArt.Measure(word, size);
        if (small.Length > 0 && wide + 9 + ChipArt.Measure(small) <= room)
        {
            art.Text(word, x, 24, T.Rim, size, shade: T.Shade);
            art.Text(small, x + wide + 9, size > 12 ? 27 : 24, Soft, shade: T.Shade);
            return x + wide + 9 + ChipArt.Measure(small);
        }
        var y = small.Length > 0 ? 17 : 24;
        art.Text(word, x, y, T.Rim, size, shade: T.Shade);
        if (small.Length > 0) art.Text(ChipArt.Fit(small, room), x + 1, 36, Soft, shade: T.Shade);
        return x + MathF.Max(wide, MathF.Min(room, ChipArt.Measure(small)));
    }

    /// <summary>A name on its iced plate, bent like the wheel from <paramref name="left"/>; a long one is written smaller, then cut. Returns where the plate ends.</summary>
    public float NamePlate(string text, float left, float room, string aside = "", Action? act = null, float top = 4, float bottom = 36)
    {
        var more = aside.Length > 0 ? ChipArt.Measure(aside) + 12 : 0;
        var (word, size) = Sized(text, room - 34 - more);
        float X(float y, float k = 0) => left + page.E(y) + k;
        var middle = (top + bottom) / 2 + 1;
        var end = X(middle, 12) + ChipArt.Measure(word, size) + more + 10;
        DialPoint[] shape = [new(X(top + 2), top, 2), new(end, top, 2), new(end + 8, bottom, 2), new(X(bottom), bottom, 2)];
        art.Plate(shape, DialPlate.Gloss, shadow: true);
        art.Text(word, X(middle, 12), middle, T.Ink, size, shade: SaveDial.Under);
        if (more > 0) art.Text(aside, X(middle, 12) + ChipArt.Measure(word, size) + 12, middle + 1, T.Light ? T.Ink : T.ColdInk, shade: SaveDial.Under);
        if (act is not null) Hit(shape, act);
        return end + 8;
    }

    // ── Plates ─────────────────────────────────────────────────────────────

    /// <summary>A plate that does something: its icon and its word in its middle.</summary>
    /// <param name="stacked">The icon stands over the word, not before it.</param>
    /// <param name="scale">Art units to one of the icon's pixels.</param>
    public void Button(ReadOnlySpan<DialPoint> shape, string word, string? icon, Action? act, TouchLook look = TouchLook.Cold, float size = 12, bool stacked = false, float scale = 1, string small = "", object? tag = null, Func<SKPoint, ITouchGrip?>? hold = null)
    {
        art.Plate(shape, PlateOf(look), shadow: look == TouchLook.Lit);
        float top = float.MaxValue, bottom = float.MinValue;
        foreach (var point in shape) (top, bottom) = (MathF.Min(top, point.Y), MathF.Max(bottom, point.Y));
        Say(shape, top, bottom, word, icon, InkOf(look), ShadeOf(look), size, stacked, scale, small);
        if (look is not (TouchLook.Off or TouchLook.Read) && (act is not null || hold is not null) || tag is not null) Hit(shape, look == TouchLook.Off ? null : act, tag, hold);
    }

    private void Say(ReadOnlySpan<DialPoint> shape, float top, float bottom, string word, string? icon, SKColor ink, SKColor shade, float size, bool stacked, float scale, string small)
    {
        var y = (top + bottom) / 2;
        var (left, right) = Across(shape, y);
        var side = icon is null ? 0 : 16 * scale;
        var room = right - left - 12;
        if (stacked && icon is not null)
        {
            var lines = Words(word, room, 2, size);
            var tall = side + 3 + lines.Count * (size + 2);
            var at = y - tall / 2;
            Middle(shape, at + side / 2, out var cx);
            SaveDial.Icon(art, icon, cx, at + side / 2, ink, scale);
            at += side + 3 + size / 2 + 1;
            foreach (var line in lines)
            {
                Middle(shape, at, out cx);
                art.Text(line, cx, at, ink, size, SKTextAlign.Center, shade);
                at += size + 2;
            }
            return;
        }
        var before = icon is null ? 0 : side + (size > 12 ? 9 : 6);
        while (size > 12 && ChipArt.Measure(word, size) > room - before) size = size > 24 ? size - 12 : 12;
        var rows = Words(word, room - before, bottom - top >= 34 && small.Length == 0 ? 2 : 1, size);
        var wide = rows.Count == 0 ? 0 : rows.Max(r => ChipArt.Measure(r, size));
        var x = (left + right) / 2 - (wide + (rows.Count == 0 ? side : before)) / 2;
        if (icon is not null) SaveDial.Icon(art, icon, x + side / 2, y, ink, scale);
        x += before;
        var line0 = y - (rows.Count - 1) * (size + 2) / 2 - (small.Length > 0 ? size > 12 ? 9 : 7 : 0);
        foreach (var row in rows)
        {
            art.Text(row, rows.Count == 1 ? x : x + (wide - ChipArt.Measure(row, size)) / 2, line0, ink, size, shade: shade);
            line0 += size + 2;
        }
        if (small.Length > 0) art.Text(ChipArt.Fit(small, room - before), x, y + (size > 12 ? 14 : 8), PksmPaint.Mix(ink, T.Panel, 0.25f), shade: shade);

        static void Middle(ReadOnlySpan<DialPoint> shape, float at, out float x) { var (l, r) = Across(shape, at); x = (l + r) / 2; }
    }

    /// <summary>On or off: the chip at a row's right end. The row is what is touched.</summary>
    public void Chip(float right, float y, bool on) => SaveDial.Toggle(art, right - 43, y, on, false);

    /// <summary>A row with a name and an on/off chip: a touch anywhere on it flips it.</summary>
    public void Switch(ReadOnlySpan<DialPoint> shape, string name, bool on, Action? flip, string? icon = null, string small = "")
    {
        art.Plate(shape, PlateOf(flip is null ? TouchLook.Read : TouchLook.Cold));
        float top = float.MaxValue, bottom = float.MinValue;
        foreach (var point in shape) (top, bottom) = (MathF.Min(top, point.Y), MathF.Max(bottom, point.Y));
        var y = (top + bottom) / 2;
        var (left, right) = Across(shape, y);
        var x = left + 12;
        var ink = flip is null ? T.Value : T.ColdInk;
        if (icon is not null) { SaveDial.Icon(art, icon, x + 8, y, ink, 1); x += 24; }
        art.Text(ChipArt.Fit(name, right - 56 - x), x, small.Length > 0 ? y - 7 : y, ink, shade: T.Shade);
        if (small.Length > 0) art.Text(ChipArt.Fit(small, right - 56 - x), x, y + 8, Soft);
        Chip(right - 8, y, on);
        if (flip is not null) Hit(shape, flip);
    }

    /// <summary>What a page is cut in, on leaning plates along its top.</summary>
    /// <param name="counts">A number under each name.</param>
    public float Tabs(float left, float right, IReadOnlyList<string> names, int chosen, Action<int> pick, IReadOnlyList<string>? counts = null, float top = 1, float bottom = 43)
    {
        const float lean = 14;
        var spare = right - lean - left + TouchPage.Gap;
        // Each as wide as its word asks, what is left shared.
        var asks = names.Select(n => ChipArt.Measure(n) + 22).ToList();
        var more = (spare - asks.Sum()) / names.Count;
        if (more < 0) { asks = [.. asks.Select(_ => spare / names.Count)]; more = 0; }
        more = MathF.Min(more, 40);
        var x = left;
        for (var i = 0; i < names.Count; i++)
        {
            var to = i;
            var wide = asks[i] + more;
            Button(DialArt.Lean(x, x + wide - TouchPage.Gap, top, bottom, lean, 2), names[i], null, i == chosen ? null : () => pick(to), i == chosen ? TouchLook.Lit : TouchLook.Cold, small: counts?[i] ?? "");
            x += wide;
        }
        return x + lean - TouchPage.Gap;
    }

    /// <summary>One of many at the page's top, a chevron at each side to go to the next; a touch on the name itself opens the lot.</summary>
    public void Turner(float left, float right, string name, Action<int> turn, Action? open = null, string aside = "", int hot = 0)
    {
        const float top = 1, bottom = 43;
        foreach (var way in (int[])[-1, 1])
        {
            var (k0, k1) = way < 0 ? (left, left + 52) : (right - 52, right);
            var look = hot == way ? TouchLook.Lit : TouchLook.Cold;
            var shape = page.Bent(k0, k1, top, bottom);
            art.Plate(shape, PlateOf(look));
            Chevron(art, (k0 + k1) / 2 + page.E(22), 21, way, T.Light ? T.ColdInk : SKColors.White);
            Hit(shape, () => turn(way), way < 0 ? "before" : "after");
        }
        var plate = page.Bent(left + 57, right - 57, top, bottom);
        art.Plate(plate, DialPlate.Gloss, shadow: true);
        var x = left + 57 + page.E(20) + 10;
        var room = right - 57 + page.E(20) - 10 - x - (aside.Length > 0 ? ChipArt.Measure(aside) + 8 : 0);
        var (word, size) = Sized(name, room);
        art.Text(word, x, 22, T.Ink, size, shade: SaveDial.Under);
        if (aside.Length > 0) art.Text(aside, right - 57 + page.E(20) - 10, 23, T.Light ? T.Ink : T.ColdInk, align: SKTextAlign.Right, shade: SaveDial.Under);
        if (open is not null) Hit(plate, open);
    }

    // ── The card ───────────────────────────────────────────────────────────

    /// <summary>The card's own ground, from a height down, between the middle and the right wheel; without a wheel, to the screen's edge.</summary>
    public void Panel(float top, bool wheel = true, float? left = null)
    {
        var from = left ?? page.Card;
        var points = new List<DialPoint>();
        for (var y = page.Height + 6; y > top; y -= 8) points.Add(new(from + page.E(y), y));
        points.Add(new(from + page.E(top), top));
        points.Add(new(wheel ? page.Before(top, 6) : page.Width + 4, top));
        for (var y = top + 8; y < page.Height + 6; y += 8) points.Add(new(wheel ? page.Before(y, 6) : page.Width + 4, y));
        points.Add(new(wheel ? page.Before(page.Height + 6, 6) : page.Width + 4, page.Height + 6));
        art.Plate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(points), new(T.Panel, T.Panel, T.Edge, 1));
    }

    /// <summary>The verdict on a Pokémon; a touch opens the check.</summary>
    public void Verdict(float x, float y, bool? legal, Action? act, float tall = 40)
    {
        DialPoint[] shape = [new(x, y, 2), new(x + 62, y, 2), new(x + 68, y + tall, 2), new(x + 6, y + tall, 2)];
        var plate = legal switch { true => Fine, false => Danger, _ => DialPlate.Rest };
        // Only what can be opened has a rim.
        art.Plate(shape, act is null ? plate with { Line = null, Width = 0 } : plate);
        art.Text(legal switch { true => "Legal", false => "Illegal", _ => "..." }, x + 34, y + tall / 2 + 1, legal switch { true => FineInk, false => DangerInk, _ => T.Faint }, align: SKTextAlign.Center, shade: T.Shade);
        // The finger's room is a little larger than the plate.
        if (act is not null) Hit((DialPoint[])[new(x - 1, y - 2), new(x + 64, y - 2), new(x + 70, y + tall + 2), new(x + 5, y + tall + 2)], act);
    }

    /// <summary>Names and values, a dark band under every other one. Returns where they end.</summary>
    public float Facts(IReadOnlyList<(string Name, string Value)> facts, float top, float pitch = 18, bool wheel = true, float? left = null)
    {
        var from = left ?? page.Card;
        float Until(float y) => wheel ? page.Before(y, 8) : page.Width - 2;
        for (var i = 0; i < facts.Count; i++)
        {
            var (name, value) = facts[i];
            var y = top + i * pitch;
            var m = y + pitch / 2;
            if (i % 2 == 0) art.Plate(TouchPage.Band(v => from + 2 + page.E(v), Until, y, y + pitch, 0), DialPlate.Flat(T.Dark));
            var x = from + 14 + page.E(m);
            art.Text(name, x, m, T.Label);
            art.Text(ChipArt.Fit(value, Until(m) - 15 - x - ChipArt.Measure(name) - 10), Until(m) - 15, m, value is "None" or "-" ? T.Faint : T.Rim, align: SKTextAlign.Right);
        }
        return top + facts.Count * pitch;
    }

    /// <summary>What the card is cut in, along the foot of the page.</summary>
    public void FootTabs(IReadOnlyList<(string Icon, string Word)> tabs, int chosen, Action<int> pick, bool wheel = true)
    {
        var (top, bottom) = (page.Height - 48, page.Height - 6);
        float Left(float y) => page.Card + 6 + page.E(y);
        float Right(float y) => wheel ? page.Before(y, 12) : page.Width - 8;
        for (var i = 0; i < tabs.Count; i++)
        {
            var (from, n) = (i, tabs.Count);
            float Edge(float y, int k) => Left(y) + (Right(y) - Left(y) + TouchPage.Gap) * k / n;
            Button(TouchPage.Band(y => Edge(y, from), y => Edge(y, from + 1) - TouchPage.Gap, top, bottom), tabs[i].Word, tabs[i].Icon, i == chosen ? null : () => pick(from), i == chosen ? TouchLook.Lit : TouchLook.Cold, stacked: true);
        }
    }

    /// <summary>The foot of the right side: what takes a change back, then what keeps it, under the thumb. A null act: not now.</summary>
    /// <param name="wheel">A wheel or a drum stands at the right of them.</param>
    public void Ends(string? back, Action? undo, string main, Action? keep, string? icon = null, bool wheel = true, float? left = null)
    {
        var (top, bottom) = (page.Height - 48, page.Height - 6);
        float Left(float y) => (left ?? page.Card) + 8 + page.E(y);
        float Right(float y) => wheel ? page.Before(y, 14) : page.Width - 10;
        if (back is null) { One(Left, Right, main, keep, TouchLook.Lit); return; }
        float Middle(float y) => (Left(y) + Right(y)) / 2;
        One(Left, y => Middle(y) - 2, back, undo, TouchLook.Cold);
        One(y => Middle(y) + 2, Right, main, keep, TouchLook.Lit);

        void One(Func<float, float> from, Func<float, float> to, string word, Action? act, TouchLook look) =>
            Button(TouchPage.Band(from, to, top, bottom), word, look == TouchLook.Lit ? icon : null, act, act is null ? TouchLook.Off : look, 24, scale: 1.3333f);
    }

    // ── A question ─────────────────────────────────────────────────────────

    /// <summary>
    /// Asked over the page, which answers no more: the safe answer iced under the right thumb, the other one at its left.
    /// </summary>
    /// <param name="lines">What to know before answering; above 0 with a tick, below 0 with a cross.</param>
    public void Question(string title, IReadOnlyList<(string Text, int Mood)> lines, string safe, Action stay, string risk, Action go, string? icon = null, bool red = false)
    {
        Cover();
        Told(lines, Asked(title));
        Answers([new(risk, icon, red ? TouchLook.Red : TouchLook.Cold, go), new(safe, null, TouchLook.Lit, stay)]);
    }

    /// <summary>An answer to a question; <paramref name="Small"/>: a line under its word.</summary>
    internal sealed record Answer(string Word, string? Icon, TouchLook Look, Action Act, string Small = "");

    // How tall the answers are, and what is left free under them.
    private float AnswersTall => MathF.Min(92, MathF.Max(60, page.Height * 0.26f));
    public const float AnswersFoot = 18;

    /// <summary>A question's left edge at a height, on whatever page it stands over.</summary>
    public float Leans(float y, float k = 0) => page.Width - 589 + (page.Height - y) / 3 + k;

    /// <summary>How low what is told before the answers may go.</summary>
    public float ToldFoot => page.Height - AnswersFoot - AnswersTall - 12;

    /// <summary>The question's ground and its name. Returns where it ends.</summary>
    public float Asked(string title)
    {
        var (w, h) = (page.Width, page.Height);
        float X(float y, float k = 0) => Leans(y, k);
        DialPoint[] body = [new(X(-4), -4), new(w + 4, -4), new(w + 4, h + 4), new(X(h + 4), h + 4)];
        art.Plate([new(X(-4, -12), -4), new(X(-4), -4), new(X(h + 4), h + 4), new(X(h + 4, -12), h + 4)], DialPlate.Flat(T.Shade));
        art.Plate(body, new(PksmPaint.Mix(T.Page, T.Panel, 0.35f), PksmPaint.Mix(T.Page, T.Panel, 0.35f), T.Rim, 1.5f));
        var (word, size) = Sized(title, w - 16 - X(44, 24), 48);
        var y = 14 + size / 2 + 6;
        art.Text(word, X(y, 20), y, T.Rim, size, shade: T.Shade);
        return y + size / 2 + 12;
    }

    private float ToldTall(IReadOnlyList<(string Text, int Mood)> lines, float s) =>
        lines.Sum(l => Words(l.Text, page.Width - 60 - Leans(page.Height * 0.6f, 40), 4, s).Count * (s + 5) + (s > 12 ? 18 : 12) + 3);

    /// <summary>Whether all of it can be read there, nothing cut.</summary>
    public bool TellsAll(IReadOnlyList<(string Text, int Mood)> lines, float y) =>
        ToldTall(lines, 12) <= ToldFoot - y && lines.All(l => SaveDial.Wrap(l.Text, page.Width - 60 - Leans(page.Height * 0.6f, 40)).Count() <= 4);

    /// <summary>What to know before answering, from a height down.</summary>
    public void Told(IReadOnlyList<(string Text, int Mood)> lines, float y)
    {
        var w = page.Width;
        float X(float v, float k = 0) => Leans(v, k);
        var large = lines.Count > 0 && ToldTall(lines, 24) <= ToldFoot - y;
        var k = large ? 24f : 12f;
        foreach (var (text, mood) in lines)
        {
            var from = X(y, 40 + (mood != 0 ? 20 : -20));
            var rows = Words(text, w - 20 - X(y, mood != 0 ? 60 : 20), 4, k);
            var tall = rows.Count * (k + 5) + (large ? 18 : 12);
            var (top, m) = (y, y + tall / 2);
            art.Plate([new(X(top, 2), top), new(w + 2, top), new(w + 2, top + tall), new(X(top + tall, 2), top + tall)], DialPlate.Flat(T.Dark));
            if (mood != 0) SaveDial.Icon(art, mood > 0 ? "art_legal" : "art_illegal", X(m, 32), m, mood > 0 ? new SKColor(86, 206, 126) : new SKColor(250, 124, 112), large ? 2 : 1);
            var line = m - (rows.Count - 1) * (k + 5) / 2;
            // Several lines stand under each other, not along the slant.
            var at = X(line, mood != 0 ? 58 : 20);
            foreach (var row in rows)
            {
                art.Text(row, at, line, T.Rim, k, shade: T.Shade);
                line += k + 5;
            }
            y += tall + 3;
        }
    }

    /// <summary>The answers along the foot, the one the thumb lies on last.</summary>
    public void Answers(IReadOnlyList<Answer> answers)
    {
        var w = page.Width;
        var (t0, t1) = (page.Height - AnswersFoot - AnswersTall, page.Height - AnswersFoot);
        // Two share it with a little more for the last one.
        float Share(int i) => i == 0 ? 0 : i == answers.Count ? 1 : answers.Count == 2 ? 0.45f : (float)i / answers.Count;
        float At(int i, float y) => Leans(y) + (w - 5 - Leans(y)) * Share(i);
        for (var i = 0; i < answers.Count; i++)
        {
            float Left(float y) => i == 0 ? Leans(y, 26) : At(i, y) + 3;
            float Right(float y) => i == answers.Count - 1 ? w - 6 : At(i + 1, y) - 3;
            var x = answers[i];
            Button([new(Left(t0), t0, 2), new(Right(t0), t0, 2), new(Right(t1), t1, 2), new(Left(t1), t1, 2)], x.Word, x.Icon, x.Act, x.Look, 24, scale: 1.6667f, small: x.Small);
        }
    }
}

/// <summary>
/// A number written by its digits: for the long ones, and for whoever touches a value to write it. The first digit
/// replaces what was there; the arrow takes one back.
/// </summary>
internal sealed class TouchDigits
{
    private string _text = "0";
    private long _most = 999;
    private bool _fresh = true;

    public long Value => long.Parse(_text, CultureInfo.InvariantCulture);
    public string Text => _text;

    /// <summary>Changed by a touch.</summary>
    public Action<long>? Changed { get; set; }

    public void Start(long value, long most) => (_text, _most, _fresh) = (value.ToString(CultureInfo.InvariantCulture), most, true);

    private void Put(string text)
    {
        _fresh = false;
        _text = text.TrimStart('0') is { Length: > 0 } digits ? digits : "0";
        if (Value > _most) _text = _most.ToString(CultureInfo.InvariantCulture);
        Changed?.Invoke(Value);
    }

    /// <param name="left">The pad's edges at a height; its keys are never less than a finger tall.</param>
    public void Paint(TouchArt a, Func<float, float> left, Func<float, float> right, float top, float bottom)
    {
        const float gap = TouchPage.Gap;
        var tall = (bottom - top - gap * 3) / 4;
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 3; column++)
            {
                var (y, from) = (top + row * (tall + gap), column);
                float Edge(float v, int k) => left(v) + (right(v) - left(v) + gap) * k / 3;
                var shape = TouchPage.Band(v => Edge(v, from), v => Edge(v, from + 1) - gap, y, y + tall);
                if (row < 3 || column == 1)
                {
                    var digit = row < 3 ? (row * 3 + column + 1).ToString(CultureInfo.InvariantCulture) : "0";
                    a.Button(shape, digit, null, () => Put(_fresh ? digit : _text + digit), size: 24);
                }
                else if (column == 0) a.Button(shape, "Most", null, () => Put(_most.ToString(CultureInfo.InvariantCulture)));
                else
                {
                    a.Button(shape, "", null, () => Put(_text[..^1]));
                    var (l, r) = TouchArt.Across(shape, y + tall / 2);
                    TouchArt.Arrow(a.A, (l + r) / 2 - 10, y + tall / 2, 20, DialTone.Current.ColdInk);
                }
            }
    }
}
