using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>One line of the Items page: what each side has of it (nothing at 0), and why it stays where it is.</summary>
internal sealed record ItemView(string Name, string Art, int Left, int Right, string? Note, bool Dim);

/// <summary>Units on their way across: how many stay, how many cross, how many were there.</summary>
internal readonly record struct ItemTicks(int Stay, int Go, int There);

internal sealed record ItemPouch(string Icon, string Title, int Count);

/// <summary>Everything the Items page shows.</summary>
internal sealed record ItemScene
{
    /// <summary>The lines around the cursor's, which is the fourth.</summary>
    public required IReadOnlyList<ItemView?> Lines { get; init; }
    /// <summary>How far the list is from its place, in screen pixels: above 0 it has gone up. The ones just out of sight come in.</summary>
    public float Slide { get; init; }
    public ItemView? Before { get; init; }
    public ItemView? After { get; init; }
    public required IReadOnlyList<ItemPouch> Pouches { get; init; }
    public int Pouch { get; init; }
    /// <summary>The list is what can be made: a + at the left end, the Bank's count at the right one.</summary>
    public bool Making { get; init; }
    public required string Game { get; init; }
    public required string Under { get; init; }
    public required string Change { get; init; }
    public SKBitmap? GameIcon { get; init; }
    public SKBitmap? Hero { get; init; }
    public required string LeftLabel { get; init; }
    /// <summary>Empty while there is no other side.</summary>
    public required string RightLabel { get; init; }
    public int LeftCount { get; init; }
    public int RightCount { get; init; }
    public ItemTicks? Ticks { get; init; }
    /// <summary>Under the item's name: what it does, or what is about to happen.</summary>
    public required IReadOnlyList<string> Say { get; init; }
    public string? Empty { get; init; }
    public required IReadOnlyList<ChipLeg> Legs { get; init; }
    public int Leg { get; init; } = -1;
    public required IReadOnlyList<(string Key, string Text)> Keys { get; init; }
    public string? Left { get; init; }
    public int Pokemon { get; init; }
    public int Items { get; init; }
}

/// <summary>
/// The Bank's Items page. One line per item, the Bank at its left end and the game at its right
/// one, so left and right push it across; the line under the cursor stands open over the others,
/// each unit a tick that can be seen crossing. The game's own picture is the ground its side
/// stands on.
/// </summary>
internal sealed class ItemChip(Action redraw)
{
    public const int Above = 3, Shown = 8;
    private const float RowsTop = 64, RowPitch = 21, BeamTop = 127, BeamHeight = 70;
    private const float Under = BeamTop + BeamHeight + 3, RowsFoot = Under + RowPitch * (Shown - Above - 1);
    // The columns, as their x at the page's middle height.
    private const float Bank = 82, Name = 138;
    private float Edge => 410 + _page!.Extra * 0.65f;
    private float Ends => 466 + _page!.Extra * 0.65f;
    private float First => _page!.Extra * 0.35f;

    private readonly ChipLayer _base = new();
    private ChipPage? _page;
    private List<ChipHit> _hits = [];
    private (SKBitmap Of, int Theme, int Width, float Unit, SKImage Image)? _ground;

    /// <summary>What the finger presses now, while lifting there would do something; null for nothing.</summary>
    public Func<SKPoint?>? Pressed { get; init; }

    public ChipHit? HitAt(SKPoint device)
    {
        if (_page is not { } page) return null;
        var at = page.ToArt(device);
        foreach (var hits in (IReadOnlyList<ChipHit>[])[_hits, _base.Hits])
            foreach (var slack in (ReadOnlySpan<float>)[0, 4])
                for (var i = hits.Count - 1; i >= 0; i--)
                    if (hits[i].Contains(at.X, at.Y, slack)) return hits[i];
        return null;
    }

    /// <summary>A line's height in screen pixels, for a drag.</summary>
    public float LinePitch => RowPitch * (_page?.Unit ?? 1);

    /// <summary>Whether a point is on the lines, the open one included.</summary>
    public bool OnLines(SKPoint device)
    {
        if (_page is not { } page) return false;
        var at = page.ToArt(device);
        return at.Y >= RowsTop - 2 && at.Y < RowsFoot && at.X >= At(Bank + First - 22, at.Y) && at.X < At(Ends + 14, at.Y);
    }

    public void Paint(SKCanvas c, SKImageInfo info, ItemScene s)
    {
        var page = _page = new ChipPage(info);
        var (battery, low) = BankChip.BatteryNow();
        _base.Draw(c, info, page, new SKRectI(0, 0, info.Width, info.Height),
            (string.Join('|', s.Pouches), s.Pouch, s.Making, (s.Game, s.Under, s.Change, s.GameIcon, s.Hero), (string.Join('|', s.Legs), s.Leg, s.Ticks is null),
                string.Join('|', s.Keys), (s.Left, s.Pokemon, s.Items, battery, low)), a => Base(a, s, battery, low));
        c.Save();
        page.Enter(c);
        var art = new ChipArt(c, page);
        Rows(art, s);
        Beam(art, s);
        _hits = art.Hits;
        if (Pressed?.Invoke() is { } pressed && HitAt(pressed) is { } hit)
        {
            var light = art.T.OnLight.WithAlpha(64);
            // A line only as far as it is drawn.
            if (hit.Kind == "line" && s.Lines[hit.Index + Above] is { } line) Run(art, LineFrom(s, line), LineTo(line), hit.Top, hit.Bottom - 2, light);
            else art.Slab(hit.Left, hit.Right, hit.Top, hit.Bottom, light);
        }
        c.Restore();
    }

    /// <summary>A column's edge: its x at the page's middle, leaning like the rest.</summary>
    private static float At(float x, float y) => x + (180 - y) / 3;

    /// <summary>A leaning run between two columns, both rows included.</summary>
    private static void Run(ChipArt a, float x0, float x1, float y0, float y1, SKColor color) =>
        a.Poly(color, new(At(x0, y0), y0), new(At(x1, y0), y0), new(At(x1, y1), y1), new(At(x0, y1), y1));

    // ── What rarely changes ────────────────────────────────────────────────

    private void Base(ChipArt a, ItemScene s, double battery, bool low)
    {
        a.Ground();
        Side(a, s);
        Heading(a, s);
        Pouches(a, s);
        BankChip.Legs(a, s.Legs, s.Leg, off: s.Ticks is not null);
        BankChip.SectionTabs(a, 1, s.Pokemon, s.Items);
        a.Legend(s.Keys, s.Left, battery, low);
    }

    /// <summary>The game's side: its own picture in the theme's two blues, under the lines' right ends.</summary>
    private void Side(ChipArt a, ItemScene s)
    {
        var (page, t) = (a.Page, a.T);
        float top = -MathF.Ceiling(page.Spare), bottom = 332 + page.Spare;
        a.Poly(t.Window, new(At(Edge, top), top), new(page.Width + 1, top), new(page.Width + 1, bottom), new(At(Edge, bottom), bottom));
        if (s.Hero is { } hero && !s.Making && Ground(hero, t) is { } image)
        {
            var c = a.Canvas;
            var left = MathF.Floor(At(Edge, bottom));
            using var clip = new SKPath();
            clip.MoveTo(At(Edge, top) + 1, top);
            clip.LineTo(page.Width + 1, top);
            clip.LineTo(page.Width + 1, bottom);
            clip.LineTo(At(Edge, bottom) + 1, bottom);
            clip.Close();
            c.Save();
            c.ClipPath(clip);
            c.DrawImage(image, SKRect.Create(left, bottom - GroundHeight, page.Width + 1 - left, GroundHeight), PixelArt.On ? ChipArt.Nearest : ChipArt.Soft);
            c.Restore();
        }
        Run(a, Edge, Edge + 3, top, bottom, t.Soft);
    }

    private const int GroundHeight = 144;

    /// <summary>
    /// The picture between two of the theme's blues, its first rows risen in steps from the plain
    /// ground above it.
    /// </summary>
    private SKImage? Ground(SKBitmap hero, ChipTone t)
    {
        var scale = PixelArt.On ? 1 : 3;
        var width = (int)MathF.Ceiling(_page!.Width + 1 - MathF.Floor(At(Edge, 332 + _page.Spare)));
        if (_ground is { } made && ReferenceEquals(made.Of, hero) && made.Theme == ColorTheme.Version && made.Width == width && made.Unit == scale) return made.Image;
        var (w, h) = (width * scale, GroundHeight * scale);
        // Cover the ground without squeezing: hero art is about three to one.
        var k = MathF.Max((float)w / hero.Width, (float)h / hero.Height);
        using var small = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(small))
            canvas.DrawImage(SpriteImages.Of(hero), SKRect.Create((w - hero.Width * k) / 2, (h - hero.Height * k) / 2, hero.Width * k, hero.Height * k), ChipArt.Soft);
        var pixels = small.Pixels;
        var grey = new byte[pixels.Length];
        var (dark, bright) = (255, 0);
        for (var i = 0; i < pixels.Length; i++)
        {
            var g = (pixels[i].Red * 299 + pixels[i].Green * 587 + pixels[i].Blue * 114) / 1000;
            grey[i] = (byte)g;
            (dark, bright) = (Math.Min(dark, g), Math.Max(bright, g));
        }
        var (lo, hi) = (t.WindowLow, PksmPaint.Mix(t.WindowHigh, t.Mid, 0.9f));
        var ramp = new SKColor[256];
        for (var g = 0; g < 256; g++) ramp[g] = PksmPaint.Mix(lo, hi, Math.Clamp((g - dark) / (float)Math.Max(1, bright - dark), 0, 1));
        for (var y = 0; y < h; y++)
        {
            var rise = Math.Min(1f, (y / scale / 5 + 1) / 7f);
            for (var x = 0; x < w; x++)
            {
                var color = ramp[grey[y * w + x]];
                pixels[y * w + x] = rise >= 1 ? color : PksmPaint.Mix(t.Window, color, rise);
            }
        }
        small.Pixels = pixels;
        var image = SKImage.FromBitmap(small);
        _ground?.Image.Dispose();
        _ground = (hero, ColorTheme.Version, width, scale, image);
        return image;
    }

    private void Heading(ChipArt a, ItemScene s)
    {
        var (page, t) = (a.Page, a.T);
        var x = ChipArt.Round(At(Edge, 14)) + 16;
        var room = page.Width - x - 38 - 6;
        var large = ChipArt.Measure(s.Game, 24) <= room;
        if (s.GameIcon is { } icon) a.Canvas.DrawImage(SpriteImages.Of(icon), SKRect.Create(x, 12, 32, 32), ChipArt.Soft);
        else a.Icon("game", x, 12, t.Soft, 32);
        if (s.Under.Length > 0) a.Text(ChipArt.Fit(s.Under, room), x + 40, large ? 15 : 34, t.Soft);
        a.Text(large ? s.Game : ChipArt.Fit(s.Game, room), x + 38, large ? 34 : 20, size: large ? 24 : 12);
        var off = s.Ticks is not null;
        a.Key("X", x + 30, 60, off ? t.Mid : t.Keys);
        a.Text(s.Change, x + 44, 61, off ? t.Mid : t.Ink);
        a.Hits.Add(new ChipHit("game", 0, At(Edge, 0) + 8, page.Width + 20, 0, 74));
    }

    private void Pouches(ChipArt a, ItemScene s)
    {
        var t = a.T;
        const float bottom = 60, idle = 34, lit = 30;
        static float K(float y) => (bottom - y) / 3;
        var x = 176 + First;
        var chosen = s.Pouches[Math.Clamp(s.Pouch, 0, s.Pouches.Count - 1)];
        var count = chosen.Count.ToString(CultureInfo.CurrentCulture);
        var wide = ChipArt.Round(ChipArt.Measure(chosen.Title) + ChipArt.Measure(count)) + 38;
        // Every pouch keeps its place between the L and the R, closer together in a game with many.
        var room = At(Edge, bottom) - 24 - x - wide;
        var each = s.Pouches.Count > 1 ? Math.Clamp(MathF.Floor(room / (s.Pouches.Count - 1)), 13, 21) : 21;
        if (s.Pouches.Count > 1) a.Key("L", x - 12, 48);
        a.Hits.Add(new ChipHit("key:L", 0, x - 26, x - 2, 34, 62));
        for (var i = 0; i < s.Pouches.Count; i++)
        {
            var on = i == s.Pouch;
            var w = on ? wide : each;
            var top = on ? lit : idle;
            void Part(float x0, float x1, float y0, float y1, SKColor color) =>
                a.Poly(color, new(x0 + K(y0), y0), new(x1 + K(y0), y0), new(x1 + K(y1), y1), new(x0 + K(y1), y1));
            Part(x, x + w - 2, top, bottom, on ? t.On : t.Plate);
            Part(x, x + w - 2, top, top + 1, on ? t.OnLight : t.Lit);
            var y = top + (on ? 7 : 5);
            a.Icon(s.Pouches[i].Icon, x + (on ? 5 : (each - 17) / 2) + K(top + 14), y, on ? t.OnInk : s.Pouches[i].Count > 0 ? t.Soft : t.Mid);
            if (on)
            {
                a.Text(chosen.Title, x + 25 + K(45), 46, t.OnInk);
                a.Text(count, x + w - 5 + K(45), 46, t.OnInk, align: SKTextAlign.Right);
            }
            a.Hits.Add(new ChipHit("pouch", i, x + K(top), x + w + K(top), top, bottom + 1));
            x += w;
        }
        if (s.Pouches.Count > 1) a.Key("R", x + 14, 48);
        a.Hits.Add(new ChipHit("key:R", 0, x + 2, x + 28, 34, 62));
    }

    // ── The lines ──────────────────────────────────────────────────────────

    private float LineFrom(ItemScene s, ItemView line) => (line.Left > 0 || s.Making ? Bank : Name) + First;

    private float LineTo(ItemView line) => line.Right > 0 ? Ends : Edge;

    private void Rows(ChipArt a, ItemScene s)
    {
        if (s.Slide == 0)
        {
            for (var i = 0; i < s.Lines.Count; i++)
                if (i != Above) Row(i, s.Lines[i], i < Above ? RowsTop + RowPitch * i : Under + RowPitch * (i - Above - 1));
            return;
        }
        // Between two places: the lines go under the open one, which stays where it is, and the line it
        // is about comes out from under it on the other side.
        void Part(float top, float foot, int from, float y)
        {
            var c = a.Canvas;
            c.Save();
            c.ClipRect(new SKRect(0, top, a.Page.Width + 1, foot));
            // On whole screen pixels, along the lean.
            var u = a.Page.Unit;
            c.Translate(MathF.Round(s.Slide / 3) / u, -MathF.Round(s.Slide) / u);
            var to = from < 0 ? Above : s.Lines.Count;
            for (var i = from; i <= to; i++) Row(i, i < 0 ? s.Before : i < s.Lines.Count ? s.Lines[i] : s.After, y + RowPitch * (i - from));
            c.Restore();
        }
        Part(RowsTop - 2, BeamTop - 3, -1, RowsTop - RowPitch);
        Part(Under - 2, RowsFoot, Above, Under - RowPitch);

        void Row(int i, ItemView? shown, float y)
        {
            if (shown is not { } line) return;
            var t = a.T;
            var (bank, name) = (Bank + First, Name + First);
            var y1 = y + RowPitch - 2;
            var mid = y + 10;
            var (from, to) = (LineFrom(s, line), LineTo(line));
            Run(a, from, to, y, y1, t.Plate);
            Run(a, from, to, y1 - 3, y1, PksmPaint.Mix(t.Plate, t.Light ? t.Mid : t.Panel, 0.5f));
            if (line.Left > 0)
            {
                Run(a, bank, name - 5, y, y1, t.Mid);
                a.Text(Number(line.Left), At(name - 13, mid), mid, align: SKTextAlign.Right);
            }
            if (s.Making) a.Text("+", At(name - 20, mid), mid, t.Soft, 24, SKTextAlign.Center);
            if (line.Right > 0)
            {
                Run(a, Edge + 5, Ends, y, y1, t.Mid);
                a.Text(Number(line.Right), At(Edge + 16, mid), mid);
            }
            Run(a, from, to, y, y + 1, t.Lit);
            var note = line.Note is { } n ? ChipArt.Fit(n, 130) : null;
            var end = At(Edge - 14, mid) - (note is null ? 0 : ChipArt.Measure(note) + 10);
            var x = At(name + 38, mid);
            a.Text(ChipArt.Fit(line.Name, end - x), x, mid, line.Dim ? t.Soft : t.Ink);
            if (note is not null) a.Text(note, At(Edge - 14, mid), mid, t.Soft, align: SKTextAlign.Right);
            Item(a, line.Art, At(name + 16, mid), mid - 1, 3, 24);
            if (s.Slide == 0) a.Hits.Add(new ChipHit("line", i - Above, At(bank, y), At(Ends, y), y, y + RowPitch));
        }
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>An item at whole pixels, never larger than <paramref name="most"/> art units.</summary>
    internal static void Item(ChipArt a, string art, float cx, float cy, int step, float most, Action? ready)
    {
        if (ChipItems.Of(art, ready ?? (() => { }), placeholder: true) is not { } item) return;
        float size = Math.Max(item.Drawn.Width, item.Drawn.Height), k = step;
        while (k > 1 && size * k / 3 > most) k--;
        if (size * k / 3 > most) k = most * 3 / size;
        a.Picture(item.Image, item.Drawn, cx, cy, k, standing: false);
    }

    private void Item(ChipArt a, string art, float cx, float cy, int step, float most) => Item(a, art, cx, cy, step, most, redraw);

    /// <summary>The line under the cursor, open: the item in the middle, what each side has at the ends.</summary>
    private void Beam(ChipArt a, ItemScene s)
    {
        var t = a.T;
        const float y0 = BeamTop, y1 = BeamTop + BeamHeight - 2, mid = (y0 + y1) / 2;
        var (bank, name) = (Bank + First, Name + First);
        var (from, to) = (bank - 22, Ends + 14);
        var bar = t.Light ? t.Ink : t.On;
        Run(a, from - 3, to + 3, y0 - 3, y1 + 3, t.Light ? t.Mid : t.Out);
        Run(a, from, to, y0, y1, t.Panel);
        Run(a, from, to, y0, y0 + 1, bar);
        Run(a, from, to, y1 - 1, y1, bar);
        if (s.Lines[Above] is not { } line)
        {
            a.Text(s.Empty ?? "", At(name + 4, mid - 8), mid - 8, size: ChipArt.Measure(s.Empty ?? "", 24) < Edge - name ? 24 : 12);
            for (var i = 0; i < s.Say.Count; i++) a.Text(s.Say[i], At(name + 4, mid + 14 + 14 * i), mid + 14 + 14 * i, t.Soft);
            return;
        }
        void End(float x, string label, int count, bool changed)
        {
            var number = Number(count);
            a.Text(label, At(x, mid - 14), mid - 20, t.Soft, align: SKTextAlign.Center);
            a.Text(number, At(x, mid + 6), mid + 6, changed && !t.Light ? t.OnLight : t.Ink, number.Length < 3 ? 36 : 24, SKTextAlign.Center);
        }
        End(bank + 16, s.LeftLabel, s.LeftCount, s.Ticks is not null);
        if (s.RightLabel.Length > 0) End(Edge + 32, s.RightLabel, s.RightCount, s.Ticks is not null);

        // The item on its lit cell.
        Run(a, name - 6, name + 52, y0 + 4, y1 - 4, t.Out);
        Run(a, name - 4, name + 50, y0 + 5, y1 - 5, t.On);
        Run(a, name - 4, name + 50, y0 + 5, y0 + 6, t.OnLight);
        Run(a, name - 4, name + 50, y1 - 14, y1 - 5, t.OnDark);
        Item(a, line.Art, At(name + 23, mid - 4), mid - 4, 6, 50);

        var x = At(name + 62, y0 + 17);
        var room = At(Edge + 6, y0 + 17) - x;
        var large = ChipArt.Measure(line.Name, 24) <= room;
        a.Text(large ? line.Name : ChipArt.Fit(line.Name, room), x, y0 + 18, size: large ? 24 : 12);
        if (s.Ticks is { } ticks)
        {
            Crossing(a, ticks, At(name + 60, y0 + 34), y0 + 34, At(Edge + 4, y0 + 34) - At(name + 60, y0 + 34));
            if (s.Say.Count > 0) a.Text(ChipArt.Fit(s.Say[0], Edge - name - 60), At(name + 60, y0 + 58), y0 + 58);
        }
        else
            for (var i = 0; i < Math.Min(2, s.Say.Count); i++)
                a.Text(s.Say[i], At(name + 60, y0 + 37 + 14 * i), y0 + 38 + 14 * i, t.Soft);

        a.Hits.Add(new ChipHit("beam", 0, At(name - 6, y0), At(Edge, y0), y0, y1));
        a.Hits.Add(new ChipHit("left", 0, At(from, y0), At(name - 6, y0), y0, y1));
        a.Hits.Add(new ChipHit("right", 0, At(Edge, y0), At(to, y0), y0, y1));
    }

    /// <summary>Every unit is a tick: what stays, what crosses (lit and lifted), what was there.</summary>
    private static void Crossing(ChipArt a, ItemTicks ticks, float x, float y, float width)
    {
        var t = a.T;
        const float h = 15;
        ReadOnlySpan<int> counts = [ticks.Stay, ticks.Go, ticks.There];
        var total = counts[0] + counts[1] + counts[2];
        if (total == 0) return;
        width -= 12; // the gaps around what crosses
        var most = (int)(width / 3);
        Span<int> shown = [counts[0], counts[1], counts[2]];
        // More than there is room for: each part keeps its share, and never vanishes.
        if (total > most)
            for (var i = 0; i < 3; i++) shown[i] = counts[i] == 0 ? 0 : Math.Max(1, (int)((long)counts[i] * (most - 2) / total));
        var pitch = Math.Clamp(MathF.Floor(width / Math.Max(1, shown[0] + shown[1] + shown[2])), 3, 8);
        static float K(float dy) => -dy / 3;
        for (var part = 0; part < 3; part++)
        {
            var up = part == 1 ? 3 : 0;
            for (var i = 0; i < shown[part]; i++, x += pitch)
            {
                a.Poly(part == 1 ? t.On : t.Mid, new(x + K(-up), y - up), new(x + pitch - 2 + K(-up), y - up), new(x + pitch - 2 + K(h), y + h), new(x + K(h), y + h));
                a.Poly(part == 1 ? t.OnLight : t.Lit, new(x + K(-up), y - up), new(x + pitch - 2 + K(-up), y - up), new(x + pitch - 2 + K(1 - up), y + 1 - up), new(x + K(1 - up), y + 1 - up));
            }
            if (shown[part] > 0) x += 5;
        }
    }
}
