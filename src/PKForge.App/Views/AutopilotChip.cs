using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>A place the living dex could live in: what it holds, what it would gain, and who would come.</summary>
internal sealed record AutoPlace(string Name, string Sub, SKBitmap? Art, bool Bank)
{
    /// <summary>Entries before and after, of how many; null until it has been worked out.</summary>
    public (int Before, int After, int Target)? Dex { get; init; }
    public IReadOnlyList<SpriteLook> Crew { get; init; } = [];
    /// <summary>Why it takes no part; null when it does.</summary>
    public string? Out { get; init; }
}

/// <summary>One of what moves (or stays, or is still to catch), or a game left out.</summary>
internal readonly record struct AutoCell(SpriteLook? Look, SKBitmap? Game, bool Lack, bool Flag);

/// <summary>A word and its value, as a plate that opens or changes something.</summary>
internal sealed record AutoPlate(string Label, string Value, bool Lit = false);

internal enum AutoEnd { None, Running, Done, Nothing }

/// <summary>Everything the Autopilot shows.</summary>
internal sealed record AutoScene
{
    /// <summary>The open leaf, 0 to 2; -1 when all three explain themselves.</summary>
    public int Step { get; init; }
    public required IReadOnlyList<string> Heads { get; init; }
    public string HeadWord { get; init; } = "";
    public required IReadOnlyList<(string Key, string Text)> Keys { get; init; }
    public string? Left { get; init; }

    // Where
    public IReadOnlyList<AutoPlace> Places { get; init; } = [];
    public int Place { get; init; }
    /// <summary>The first row on screen, and how much of it a finger has pushed off.</summary>
    public float First { get; init; }
    public AutoPlace? Chosen { get; init; }
    public int Moving { get; init; }
    public IReadOnlyList<(string Label, string Value)> Facts { get; init; } = [];

    // What
    public int Count { get; init; }
    public Func<int, AutoCell>? At { get; init; }
    /// <summary>The cell, plate or option under the cursor; the others are -1.</summary>
    public int Cell { get; init; } = -1;
    public int Plate { get; init; } = -1;
    public int Option { get; init; } = -1;
    public string Empty { get; init; } = "";
    public (string Name, string Where, string Note, bool Warn) Info { get; init; } = ("", "", "", false);
    public IReadOnlyList<AutoPlate> Plates { get; init; } = [];
    public IReadOnlyList<AutoPlate> Options { get; init; } = [];

    // Go
    public AutoEnd End { get; init; }
    public IReadOnlyList<SpriteLook> Crew { get; init; } = [];
    public SKBitmap? Hero { get; init; }
    public (string Head, string Number, string Under) From { get; init; } = ("", "", "");
    public (string Head, string Number, string Under) Into { get; init; } = ("", "", "");
    public string Line { get; init; } = "";
    /// <summary>How far the writing is, 0 to 1.</summary>
    public float Done { get; init; }
    public IReadOnlyList<(string Text, bool Warn)> Notes { get; init; } = [];

    /// <summary>The first visit's tour: which stop, its sentence, and how far along.</summary>
    public (int Stop, string Text, string Count, bool Last)? Tour { get; init; }
}

/// <summary>
/// The Autopilot as one picture in three leaves: where, what, go. The step in hand is the open
/// one; a closed leaf keeps its answer in sight, and a tap on it goes back there.
/// </summary>
internal sealed class AutopilotChip(ISpriteService sprites, Action redraw)
{
    private const float Top = 52, Foot = 331, Head = 24;
    /// <summary>The list's rows on screen: the one under the cursor is the tall one.</summary>
    public const int PlacesShown = 6;
    public const int CellRows = 3;
    private const float RowHeight = 30, TallRow = 78, Side = 40;

    private readonly ChipLayer _page = new();
    private volatile bool _arrived;
    private ChipPage? _at;
    private ChipHit? _gain, _grid, _list, _skip;

    public void Redraw() { _arrived = true; redraw(); }

    /// <summary>How many Pokémon stand side by side on the open leaf.</summary>
    public int Columns { get; private set; } = 7;
    private float _wide = 43;

    /// <summary>Screen pixels a finger moves for one row of the open list.</summary>
    public float Pitch(int step) => (step == 0 ? RowHeight : Side) * (_at?.Unit ?? 1);

    /// <summary>How much of the tall row, in rows, is off the top of the list that starts at <paramref name="first"/>.</summary>
    public static float TallPushed(float first, int place) => Math.Clamp(first - place - 1, 0, (TallRow - RowHeight) / RowHeight);

    /// <summary>A finger here moves the open list.</summary>
    public bool OnList(SKPoint device) => On(_list, device);

    /// <summary>The words "Skip the tour".</summary>
    public bool OnSkip(SKPoint device) => On(_skip, device);

    private bool On(ChipHit? part, SKPoint device) => part is { } p && _at is { } page && page.ToArt(device) is var at && p.Contains(at.X, at.Y, 4);

    public ChipHit? HitAt(SKPoint device)
    {
        if (_at is not { } page) return null;
        var at = page.ToArt(device);
        foreach (var slack in (ReadOnlySpan<float>)[0, 4])
            for (var i = _page.Hits.Count - 1; i >= 0; i--)
                if (_page.Hits[i].Contains(at.X, at.Y, slack)) return _page.Hits[i];
        return null;
    }

    /// <summary>An edge's place at a height, from where it meets the foot of the leaves.</summary>
    private static float Lean(float x, float y) => x + (Foot - y) / 3;

    /// <summary>A leaning part, its last row not included.</summary>
    private static void Part(ChipArt a, float x0, float x1, float y0, float y1, SKColor color)
    {
        if (x1 - x0 < 1 || y1 <= y0) return;
        a.Poly(color, new(Lean(x0, y0), y0), new(Lean(x1, y0) - 1, y0), new(Lean(x1, y1 - 1) - 1, y1 - 1), new(Lean(x0, y1 - 1), y1 - 1));
    }

    private static void Hit(ChipArt a, string kind, int index, float x0, float x1, float y0, float y1) =>
        a.Hits.Add(new ChipHit(kind, index, Lean(x0, y0), Lean(x1, y0), y0, y1));

    /// <summary>A list between two rows: it is drawn on whole rows, then slid along the leaf's lean by whole screen pixels.</summary>
    private static float Slide(ChipArt a, float pushed, float y0, float y1, bool cut)
    {
        var u = a.Page.Unit;
        var up = MathF.Round((pushed - MathF.Floor(pushed)) * u) / u;
        if (cut) a.Canvas.ClipRect(new SKRect(0, y0, a.Page.Width + 1, y1));
        if (up > 0) a.Canvas.Translate(MathF.Round(up / 3 * u) / u, -up);
        return up;
    }

    internal static SKColor Warning(ChipTone t) => t.Light ? new(196, 40, 40) : new(240, 130, 120);

    /// <param name="version">Steps with everything the scene says; the crew's own steps aside.</param>
    /// <param name="over">How far each of the crew is on its way over, 0 to 1.</param>
    /// <param name="beat">Which foot the crew stands on.</param>
    public void Paint(SKCanvas c, SKImageInfo info, AutoScene s, int version, Func<int, float> over, int beat)
    {
        var page = _at = new ChipPage(info);
        Columns = 7 + (int)(page.Extra / Side);
        _wide = MathF.Floor((301 + page.Extra) / Columns);
        if (_arrived) { _arrived = false; _page.Drop(); }
        _skip = null;
        var (battery, low) = BankChip.BatteryNow();
        _page.Draw(c, info, page, new SKRectI(0, 0, info.Width, info.Height), (version, battery, low), a =>
        {
            a.Ground();
            a.Text("Autopilot", 12, 26, size: 24);
            a.Legend(s.Keys, s.Left, battery, low);
            var e = page.Extra;
            float[] x = s.Step switch
            {
                0 => [18, 358 + e, 450 + e, 650 + e],
                1 => [18, 110, 434 + e, 650 + e],
                2 => [18, 110, 202, 650 + e],
                _ => [18, 226 + e / 3, 434 + e * 2 / 3, 650 + e],
            };
            for (var i = 0; i < 3; i++) Leaf(a, s, i, ChipArt.Round(x[i]), ChipArt.Round(x[i + 1]) - 4);
            switch (s.Step)
            {
                case 0:
                    Where(a, s, x[0], x[1] - 4);
                    if (s.Places.Count > 0 && s.Places[s.Place].Out is null) Ahead(a, s, x[1], x[2]);
                    break;
                case 1:
                    Closed(a, s, x[0]);
                    What(a, s, x[1], x[2] - 4);
                    if (s.Chosen is { } place)
                    {
                        Game(a, place, Lean(x[2], 150) + 52, 150, 32);
                        if (place.Dex is var (before, after, target)) { a.Text(before == after ? $"{before}" : $"{before} to {after}", Lean(x[2], 190) + 54, 190, align: SKTextAlign.Center); a.Text($"of {target}", Lean(x[2], 206) + 54, 206, a.T.Soft, align: SKTextAlign.Center); }
                    }
                    break;
                case 2:
                    Closed(a, s, x[0]);
                    Few(a, s, x[1]);
                    Go(a, s, x[2]);
                    break;
                default: Explain(a, x); break;
            }
        });
        c.Save();
        page.Enter(c);
        var art = new ChipArt(c, page);
        if (s.Step == 2) Crew(art, s, over, beat);
        if (s.Tour is { } tour) Tour(art, tour);
        c.Restore();
    }

    private static void Leaf(ChipArt a, AutoScene s, int i, float x0, float x1)
    {
        var t = a.T;
        var on = s.Step < 0 || i == s.Step;
        Part(a, x0 - 2, x1 + 2, Top - 2, Foot, t.Out);
        Part(a, x0, x1, Top, Foot, on ? PksmPaint.Mix(t.Panel, t.Plate, 0.45f) : t.Plate);
        var lit = i == s.Step;
        Part(a, x0, x1, Top, Top + Head, lit ? t.On : t.Mid);
        Part(a, x0, x1, Top, Top + 1, lit ? t.OnLight : t.Lit);
        if (lit) Part(a, x0, x1, Top + Head - 4, Top + Head, t.OnDark);
        const float y = Top + 11;
        a.Text(s.Heads[i], Lean(x0, y) + 10, y, lit ? t.OnInk : t.Ink);
        if (lit && s.HeadWord.Length > 0) a.Text(s.HeadWord, MathF.Min(Lean(x1, y) - 10, a.Page.Width - 14), y, t.OnInk, align: SKTextAlign.Right);
        Hit(a, "leaf", i, x0, x1, Top, Foot);
    }

    /// <summary>A game's picture, or the Bank's own sign.</summary>
    internal static void Game(ChipArt a, AutoPlace place, float cx, float cy, float side) => Game(a, place.Art, place.Bank ? "bank" : "game", cx, cy, side, place.Out is not null);

    internal static void Game(ChipArt a, SKBitmap? art, string sign, float cx, float cy, float side, bool dim = false)
    {
        if (art is null)
        {
            // The signs are 16 art pixels: twice that at most here, never a size between.
            var whole = side >= 30 ? 32 : 16;
            a.Icon(sign, cx - whole / 2f, cy - whole / 2f, dim ? a.T.Soft : a.T.Ink, whole);
            return;
        }
        using var pale = dim ? new SKPaint { Color = SKColors.White.WithAlpha(0x66) } : null;
        a.Canvas.DrawImage(SpriteImages.Of(art), SKRect.Create(ChipArt.Round(cx - side / 2), ChipArt.Round(cy - side / 2), side, side), ChipArt.Soft, pale);
    }

    internal static string Gain((int Before, int After, int Target)? dex) => dex switch
    {
        null => "...",
        var (before, _, target) when before >= target => "Full",
        var (before, after, _) => after > before ? $"+{after - before}" : "0",
    };

    /// <summary>The dex as a line: what is there, then what would come.</summary>
    private static void Line(ChipArt a, (int Before, int After, int Target)? dex, float x, float width, float y0, float y1)
    {
        var t = a.T;
        Part(a, x, x + width, y0, y1, t.Light ? PksmPaint.Mix(t.Plate, t.Soft, 0.3f) : PksmPaint.Mix(t.Panel, SKColors.Black, 0.3f));
        if (dex is not var (before, after, target) || target == 0) return;
        float At(int n) => n == 0 ? 0 : MathF.Max(1, ChipArt.Round(width * n / target));
        Part(a, x, x + At(before), y0, y1, t.Lit);
        if (after > before) Part(a, x + At(before), x + MathF.Max(At(after), At(before) + 2), y0, y1, t.On);
    }

    // ── 1 Where ────────────────────────────────────────────────────────────

    private void Where(ChipArt a, AutoScene s, float x0, float x1)
    {
        var t = a.T;
        _gain = null;
        var (l, r) = (x0 + 8, x1 - 10);
        const float y0 = Top + Head + 8, y1 = y0 + (PlacesShown - 1) * RowHeight + TallRow;
        _list = new ChipHit("", 0, Lean(x0, y0), Lean(x1, y0), y0, y1);
        var pushed = s.First * RowHeight;
        a.Canvas.Save();
        var up = Slide(a, pushed, y0, y1, s.First != MathF.Floor(s.First) || s.Place < s.First || s.Place > s.First + PlacesShown - 1);
        for (var i = 0; i < s.Places.Count; i++)
        {
            var p = s.Places[i];
            var on = i == s.Place;
            var h = on ? TallRow : RowHeight;
            var y = y0 + i * RowHeight + (i > s.Place ? TallRow - RowHeight : 0) - MathF.Floor(pushed);
            if (y + h - up <= y0 || y - up >= y1) continue;
            Hit(a, "place", i, l, r, MathF.Max(y0, y - up), MathF.Min(y1, y + h - 2 - up));
            Part(a, l, r, y, y + h - 2, on ? t.Panel : t.Plate);
            if (on) Chosen(a, p, l, r, y);
            else
            {
                Part(a, l, r, y, y + 1, p.Out is null ? t.Lit : t.Mid);
                var m = y + 14;
                var ink = p.Out is null ? t.Ink : t.Soft;
                Game(a, p, Lean(l, m) + 20, m, 20);
                if (p.Out is not null)
                {
                    a.Text(ChipArt.Fit(p.Name, r - l - 130), Lean(l, m) + 40, m, ink);
                    a.Text("Left out", Lean(r, m) - 10, m, t.Soft, align: SKTextAlign.Right);
                }
                else
                {
                    var bar = r - l - 144;
                    a.Text(ChipArt.Fit(p.Name, bar - 76), Lean(l, m) + 40, m, ink);
                    a.Text(ChipArt.Fit(p.Sub, 60), Lean(l, m) + bar - 6, m, t.Soft, align: SKTextAlign.Right);
                    Line(a, p.Dex, l + bar, 98, y + 11, y + 17);
                    a.Text(Gain(p.Dex), Lean(r, m) - 8, m, p.Dex is var (b, c, _) && c > b ? t.Ink : t.Soft, align: SKTextAlign.Right);
                }
            }
        }
        a.Canvas.Restore();
        Rail(a, x1 - 7, Top + Head + 8, Foot - 12, s.Places.Count, PlacesShown, s.First);
    }

    private void Chosen(ChipArt a, AutoPlace p, float l, float r, float y)
    {
        var t = a.T;
        Part(a, l, r, y, y + 2, t.On);
        Part(a, l, r, y + TallRow - 4, y + TallRow - 2, t.On);
        Part(a, l + 4, l + 50, y + 5, y + TallRow - 7, t.On);
        Part(a, l + 4, l + 50, y + TallRow - 14, y + TallRow - 7, t.OnDark);
        if (p.Art is null) a.Icon(p.Bank ? "bank" : "game", Lean(l, y + 34) + 11, y + 18, t.OnInk, 32);
        else Game(a, p, Lean(l, y + 34) + 27, y + 34, 32);
        var words = Lean(l, y + 18) + 60;
        if (p.Out is { } why)
        {
            var free = r - l - 74 - ChipArt.Measure("Left out");
            var large = ChipArt.Measure(p.Name, 24) <= free ? 24 : 12;
            a.Text(ChipArt.Fit(p.Name, free, large), words, y + 18, size: large);
            a.Text("Left out", Lean(r, y + 18) - 10, y + 18, t.Soft, align: SKTextAlign.Right);
            var lines = SummaryInk.Wrap(why, 12, r - l - 74);
            for (var i = 0; i < Math.Min(2, lines.Count); i++) a.Text(i == 1 && lines.Count > 2 ? lines[1] + "..." : lines[i], Lean(l, y + 42 + i * 16) + 62, y + 42 + i * 16, t.Soft);
            return;
        }
        var gain = Gain(p.Dex);
        var size = gain is "Full" or "..." ? 24 : 36;
        var wide = ChipArt.Measure(gain, size);
        a.Text(gain, Lean(r, y + 20) - 10, y + 20, size: size, align: SKTextAlign.Right);
        _gain = new ChipHit("", 0, Lean(r, y + 3) - wide - 22, Lean(r, y + 3) - 2, y + 3, y + 40);
        var room = r - l - 60 - wide - 24;
        var tall = ChipArt.Measure(p.Name, 24) <= room ? 24 : 12;
        var name = ChipArt.Fit(p.Name, room, tall);
        a.Text(name, words, y + 18, size: tall);
        var left = room - ChipArt.Measure(name, tall) - 8;
        if (left > 24) a.Text(ChipArt.Fit(p.Sub, left), words + ChipArt.Measure(name, tall) + 8, y + (tall == 24 ? 21 : 18), t.Soft);
        if (p.Dex is not var (before, after, target))
        {
            a.Text("Working it out...", Lean(l, y + 47) + 62, y + 47, t.Soft);
            return;
        }
        var count = after > before ? $"{before} to {after} of {target}" : $"{before} of {target}";
        var says = ChipArt.Measure(count);
        a.Text(count, Lean(r, y + 47) - 12, y + 47, t.Soft, align: SKTextAlign.Right);
        Line(a, p.Dex, l + 62, r - l - 62 - says - 26, y + 43, y + 51);
        if (p.Crew.Count == 0)
        {
            if (before < target) a.Text("Nothing you own can fill it further.", Lean(l, y + 63) + 62, y + 63, t.Soft);
            return;
        }
        var fits = Math.Min(p.Crew.Count, (int)((r - l - 62 - 40) / 26));
        for (var i = 0; i < fits; i++)
            BankChip.Icon(a, p.Crew[i], null, false, Lean(l, y + 62) + 74 + i * 26, y + 74, 2, sprites, Redraw);
        if (after - before > fits) a.Text($"+{after - before - fits}", Lean(l, y + 64) + 66 + fits * 26, y + 64, t.Soft);
    }

    /// <summary>Beside the list, on the leaves still closed: how many would move, and from where to where.</summary>
    private static void Ahead(ChipArt a, AutoScene s, float what, float go)
    {
        var t = a.T;
        if (s.Places[s.Place].Dex is null) return;
        a.Text($"{s.Moving}", Lean(what, 150) + 48, 150, size: 36, align: SKTextAlign.Center);
        a.Text("Pokémon", Lean(what, 176) + 48, 176, t.Soft, align: SKTextAlign.Center);
        for (var i = 0; i < s.Facts.Count; i++)
        {
            var y = 106 + i * 46;
            a.Text(s.Facts[i].Label, Lean(go, y) + 14, y, t.Soft);
            a.Text(ChipArt.Fit(s.Facts[i].Value, a.Page.Width - 10 - Lean(go, y + 16) - 14), Lean(go, y + 16) + 14, y + 16);
        }
    }

    private static void Rail(ChipArt a, float x, float y0, float y1, int count, int shown, float first)
    {
        if (count <= shown) return;
        Part(a, x, x + 3, y0, y1, a.T.Plate);
        var h = MathF.Max(12, ChipArt.Round((y1 - y0) * shown / count));
        var y = y0 + ChipArt.Round((y1 - y0 - h) * first / (count - shown));
        Part(a, x, x + 3, y, y + h, a.T.Soft);
    }

    // ── 2 What ─────────────────────────────────────────────────────────────

    /// <summary>The first leaf once answered: the place, and what it gains.</summary>
    private static void Closed(ChipArt a, AutoScene s, float x)
    {
        if (s.Chosen is not { } p) return;
        Game(a, p, Lean(x, 120) + 42, 120, 40);
        a.Text(ChipArt.Fit(p.Name, 80), Lean(x, 156) + 42, 156, align: SKTextAlign.Center);
        a.Text(Gain(p.Dex), Lean(x, 200) + 42, 200, size: 24, align: SKTextAlign.Center);
    }

    private void What(ChipArt a, AutoScene s, float x0, float x1)
    {
        var t = a.T;
        var l = x0 + 8;
        var y0 = Top + Head + 8;
        _grid = new ChipHit("", 0, Lean(l, y0), Lean(l + Columns * _wide, y0), y0, y0 + Side * CellRows);
        _list = new ChipHit("", 0, Lean(x0, y0), Lean(x1, y0), y0, y0 + Side * CellRows);
        var pushed = s.First * Side;
        a.Canvas.Save();
        var up = Slide(a, pushed, y0, y0 + Side * CellRows, s.First != MathF.Floor(s.First));
        for (var i = (int)s.First * Columns; s.At is not null && i < Math.Min(s.Count, (int)MathF.Ceiling(s.First + CellRows) * Columns); i++)
        {
            var column = i % Columns;
            var (x, y) = (l + column * _wide, y0 + i / Columns * Side - MathF.Floor(pushed));
            var on = i == s.Cell;
            Part(a, x, x + _wide - 1, y, y + 39, on ? t.On : t.Plate);
            Part(a, x, x + _wide - 1, y, y + 1, on ? t.OnLight : t.Mid);
            if (on) Part(a, x, x + _wide - 1, y + 33, y + 39, t.OnDark);
            if (y + Side - up > y0 && y - up < y0 + Side * CellRows) Hit(a, "cell", i, x, x + _wide, MathF.Max(y0, y - up), MathF.Min(y0 + Side * CellRows, y + Side - up));
            var cell = s.At(i);
            var cx = Lean(x, y + 19) + MathF.Floor(_wide / 2) - 1;
            if (cell.Look is { } look)
            {
                using var shape = cell.Lack && !on ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(t.Light ? PksmPaint.Mix(t.Soft, t.Mid, 0.5f) : PksmPaint.Mix(t.Panel, t.Out, 0.5f), SKBlendMode.SrcIn) } : null;
                BankChip.Icon(a, look, null, false, cx, y + (on ? 31 : 34), 3, sprites, Redraw, shape);
            }
            else Game(a, cell.Game, "game", cx, y + (on ? 17 : 20), 24);
            if (cell.Flag) a.Icon("warning", Lean(x, y + 7) + _wide - 17, y + 2, on ? new(196, 40, 40) : Warning(t), 12);
        }
        a.Canvas.Restore();
        if (s.Count == 0)
        {
            var lines = SummaryInk.Wrap(s.Empty, 12, Columns * _wide - 20);
            for (var i = 0; i < lines.Count; i++) a.Text(lines[i], Lean(l, y0 + 20 + i * 16) + 6, y0 + 20 + i * 16, t.Soft);
        }
        var rows = (s.Count + Columns - 1) / Columns;
        var r = x1 - 12;
        Rail(a, x1 - 7, y0, y0 + Side * CellRows - 1, rows, CellRows, s.First);

        // Who the cursor is on, and where it goes.
        var y1 = y0 + Side * CellRows + 3;
        Part(a, l, r, y1, y1 + 34, t.Panel);
        Part(a, l, r, y1, y1 + 1, t.Lit);
        var (name, where, note, warn) = s.Info;
        var goes = ChipArt.Fit(where, r - l - 90);
        a.Text(goes, Lean(r, y1 + 11) - 10, y1 + 11, t.Soft, align: SKTextAlign.Right);
        a.Text(ChipArt.Fit(name, r - l - 30 - ChipArt.Measure(goes)), Lean(l, y1 + 11) + 10, y1 + 11);
        a.Text(ChipArt.Fit(note, r - l - 22), Lean(l, y1 + 25) + 10, y1 + 25, warn ? Warning(t) : t.Soft);

        // The other lists, then what the plan may do.
        var y2 = y1 + 38;
        var n = Math.Max(1, s.Plates.Count);
        var two = s.Plates.Any(p => ChipArt.Measure(p.Label) + ChipArt.Measure(p.Value) + 24 > (r - l) / n);
        for (var i = 0; i < s.Plates.Count; i++) Plate(a, "plate", i, s.Plates[i], i == s.Plate, l + (r - l) / n * i, l + (r - l) / n * (i + 1) - 2, y2, 28, two, t.Mid);
        var y3 = y2 + 33;
        for (var i = 0; i < s.Options.Count; i++)
        {
            var w = (r - l) / 3;
            Plate(a, "option", i, s.Options[i], i == s.Option, l + w * (i % 3), l + w * (i % 3 + 1) - 2, y3 + i / 3 * 24, 22, false, t.Plate);
        }
    }

    private static void Plate(ChipArt a, string kind, int index, AutoPlate p, bool on, float x0, float x1, float y, float h, bool two, SKColor ground)
    {
        var t = a.T;
        Part(a, x0, x1, y, y + h, on ? t.On : ground);
        Part(a, x0, x1, y, y + 1, on ? t.OnLight : t.Lit);
        if (on) Part(a, x0, x1, y + h - 4, y + h, t.OnDark);
        Hit(a, kind, index, x0, x1, y, y + h);
        var ink = on ? t.OnInk : t.Ink;
        var value = on ? t.OnInk : kind == "plate" || p.Lit ? t.Ink : t.Soft;
        var m = y + (two ? 8 : on ? h / 2 - 1 : h / 2);
        a.Text(ChipArt.Fit(p.Label, x1 - x0 - (two ? 12 : 15 + ChipArt.Measure(p.Value))), Lean(x0, m) + 7, m, ink);
        if (two) a.Text(p.Value, Lean(x0, y + 19) + 7, y + 19, value);
        else a.Text(p.Value, Lean(x1, m) - 6, m, value, align: SKTextAlign.Right);
    }

    // ── 3 Go ───────────────────────────────────────────────────────────────

    /// <summary>The second leaf once answered: how many, and the first of them.</summary>
    private void Few(ChipArt a, AutoScene s, float x)
    {
        a.Text($"{s.Moving}", Lean(x, 108) + 44, 108, size: 36, align: SKTextAlign.Center);
        a.Text("Pokémon", Lean(x, 134) + 44, 134, a.T.Soft, align: SKTextAlign.Center);
        for (var i = 0; i < Math.Min(12, s.Count) && s.At is not null; i++)
        {
            var y = 160 + i / 3 * 28;
            if (s.At(i).Look is { } look) BankChip.Icon(a, look, null, false, Lean(x, y) + 17 + i % 3 * 27, y + 10, 2, sprites, Redraw);
        }
    }

    /// <summary>A game's own picture in the page's two tones, inside a shape.</summary>
    internal static void Picture(ChipArt a, SKBitmap hero, SKPath path, SKRect room)
    {
        var t = a.T;
        var k = MathF.Max(room.Width / hero.Width, room.Height / hero.Height);
        var from = SKRect.Create((hero.Width - room.Width / k) / 2, (hero.Height - room.Height / k) / 2, room.Width / k, room.Height / k);
        var (lo, hi) = t.Light ? (PksmPaint.Mix(t.Mid, t.Soft, 0.3f), t.Panel) : (t.WindowLow, PksmPaint.Mix(t.WindowHigh, t.Mid, 0.9f));
        static float[] Row(byte a, byte b) => [0.299f * (b - a) / 255f, 0.587f * (b - a) / 255f, 0.114f * (b - a) / 255f, 0, a / 255f];
        using var tones = new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix([.. Row(lo.Red, hi.Red), .. Row(lo.Green, hi.Green), .. Row(lo.Blue, hi.Blue), 0, 0, 0, 1, 0]) };
        a.Canvas.Save();
        a.Canvas.ClipPath(path);
        a.Canvas.DrawImage(SpriteImages.Of(hero), from, room, ChipArt.Soft, tones);
        a.Canvas.Restore();
    }

    private static void Go(ChipArt a, AutoScene s, float x)
    {
        const float line = 246, y0 = Top + Head;
        var (t, end) = (a.T, a.Page.Width + 1);
        void Wide(float from, float to, SKColor color) => a.Poly(color, new(Lean(x, from), from), new(end, from), new(end, to - 1), new(Lean(x, to - 1), to - 1));
        Wide(y0, line, t.WindowLow);
        if (s.Hero is { } hero)
        {
            // The game's own picture, in the page's two tones.
            using var path = new SKPath();
            path.MoveTo(Lean(x, y0), y0);
            path.LineTo(end, y0);
            path.LineTo(end, line);
            path.LineTo(Lean(x, line), line);
            path.Close();
            var room = new SKRect(Lean(x, line), y0, end, line);
            Picture(a, hero, path, room);
        }
        Wide(line, line + 2, t.On);
        Wide(line + 2, Foot, t.Panel);
        var right = a.Page.Width - 14;
        a.Text(s.From.Head, Lean(x, 88) + 14, 88);
        a.Text(s.From.Number, Lean(x, 114) + 14, 114, size: 36);
        a.Text(ChipArt.Fit(s.From.Under, 190), Lean(x, 146) + 14, 146, t.Ink);
        a.Text(s.Into.Head, right, 88, align: SKTextAlign.Right);
        a.Text(s.Into.Number, right, 111, size: 24, align: SKTextAlign.Right);
        a.Text(s.Into.Under, right, 134, align: SKTextAlign.Right);

        var l = Lean(x, 262) + 14;
        if (s.End == AutoEnd.Running)
        {
            a.Text(ChipArt.Fit(s.Line, right - l), l, 262);
            const int ticks = 20;
            var pitch = MathF.Floor((right - l - 6) / ticks);
            var done = (int)ChipArt.Round(ticks * s.Done);
            for (var i = 0; i < ticks; i++) Part(a, x + 14 + i * pitch, x + 14 + i * pitch + pitch - 4, 276, 294, i < done ? t.On : t.Mid);
        }
        else if (s.Facts.Count <= 4)
            for (var i = 0; i < s.Facts.Count; i++)
            {
                var at = l + i * MathF.Min(122, MathF.Floor((right - l) / s.Facts.Count));
                a.Text(s.Facts[i].Label, at, 260, t.Soft);
                a.Text(s.Facts[i].Value, at - 6, 281, size: 24);
            }
        else
            for (var i = 0; i < Math.Min(6, s.Facts.Count); i++)
            {
                var (w, y) = (MathF.Floor((right - l) / 3), 262 + i / 3 * 18);
                var at = Lean(x, y) + 14 + i % 3 * w;
                a.Text(s.Facts[i].Label, at, y, t.Soft);
                a.Text(s.Facts[i].Value, at + ChipArt.Measure(s.Facts[i].Label) + 8, y);
            }
        for (var i = 0; i < Math.Min(2, s.Notes.Count); i++)
        {
            var y = 306 + i * 15;
            a.Text(ChipArt.Fit(s.Notes[i].Text, right - Lean(x, y) - 14), Lean(x, y) + 14, y, s.Notes[i].Warn ? Warning(t) : t.Soft);
        }
    }

    /// <summary>The Pokémon themselves: at the left before, at the right after, and in between while it is done.</summary>
    private void Crew(ChipArt a, AutoScene s, Func<int, float> over, int beat)
    {
        var n = s.Crew.Count;
        var from = Lean(202, 218) + 34;
        for (var i = 0; i < n; i++)
        {
            var p = Math.Clamp(over(i), 0, 1);
            // The one nearest the door goes first, and goes furthest in.
            var (x0, x1) = (from + (n - 1 - i) * 47, a.Page.Width - 44 - i * 38);
            var x = x0 + (x1 - x0) * p;
            var lift = p is > 0 and < 1 ? MathF.Abs(MathF.Sin(p * MathF.PI * MathF.Max(3, ChipArt.Round((x1 - x0) / 40)))) * 8 : (i + beat) % 2 * 3;
            // Box icons look to the left; they are on their way to the right.
            a.Canvas.Save();
            a.Canvas.Scale(-1, 1, ChipArt.Round(x), 0);
            BankChip.Icon(a, s.Crew[i], null, false, ChipArt.Round(x), 236 - ChipArt.Round(lift), 4, sprites, Redraw);
            a.Canvas.Restore();
        }
    }

    // ── How it works ───────────────────────────────────────────────────────

    internal static readonly (string Head, (string Icon, string Text)[] Lines)[] Says =
    [
        ("One of every Pokémon", [("pokedex", "That's a living dex: one of each, boxed in Pokédex order."), ("bank", "It can live in the Bank, or in one of your games.")]),
        ("From what you own", [("move", "It gathers one of each spare Pokémon."), ("evolve", "It evolves spares that need a trade, like Kadabra."), ("map", "It tells you what's left to catch, and where.")]),
        ("Never on its own", [("copy", "It never duplicates."), ("padlock", "Your party and a game's only one stay, unless you let it."), ("hardcore", "ROM hacks, Hardcore and read-only saves are left alone."), ("history", "Nothing is saved before you say so.")]),
    ];

    private static void Explain(ChipArt a, float[] x)
    {
        for (var i = 0; i < 3; i++)
        {
            var end = MathF.Min(x[i + 1] - 4, 10_000);
            var y = Top + Head + 20;
            a.Text(Says[i].Head, Lean(x[i], y) + 12, y);
            y += 28;
            foreach (var (icon, text) in Says[i].Lines)
            {
                a.Icon(icon, Lean(x[i], y) + 10, y - 8, a.T.Lit);
                // The last leaf runs off the screen: its lines stop before it.
                var room = MathF.Min(end - x[i], a.Page.Width - Lean(x[i], y)) - 46;
                foreach (var line in SummaryInk.Wrap(text, 12, room))
                {
                    a.Text(line, Lean(x[i], y) + 34, y);
                    y += 15;
                }
                y += 11;
            }
        }
    }

    // ── The tour ───────────────────────────────────────────────────────────

    /// <summary>Everything dims but what the sentence is about.</summary>
    private void Tour(ChipArt a, (int Stop, string Text, string Count, bool Last) tour)
    {
        var t = a.T;
        ChipHit? about = tour.Stop switch
        {
            0 => new ChipHit("", 0, Lean(18, Top), Lean(354 + a.Page.Extra, Top), Top, Top + Head),
            1 => _gain,
            2 => _grid,
            _ => _page.Hits.Cast<ChipHit?>().FirstOrDefault(hit => hit!.Value.Kind == "key:+"),
        };
        if (about is not { } at) return;
        var (y0, y1) = (at.Top - 3, at.Bottom + 3);
        float X(float edge, float y) => edge + (at.Top - y) / 3;
        using (var hole = new SKPath())
        {
            hole.MoveTo(X(at.Left - 4, y0), y0);
            hole.LineTo(X(at.Right + 4, y0), y0);
            hole.LineTo(X(at.Right + 4, y1), y1);
            hole.LineTo(X(at.Left - 4, y1), y1);
            hole.Close();
            using var dim = new SKPaint { Color = (t.Light ? t.Ink : t.Out).WithAlpha(0xB4) };
            a.Canvas.Save();
            a.Canvas.ClipPath(hole, SKClipOperation.Difference);
            a.Canvas.DrawRect(new SKRect(0, -a.Page.Spare, a.Page.Width + 1, 361 + a.Page.Spare), dim);
            a.Canvas.Restore();
        }
        const float wide = 270;
        var lines = SummaryInk.Wrap(tour.Text, 12, wide - 52);
        var h = 18 + lines.Count * 16 + 28;
        var below = y1 + 8 + h < Foot;
        var top = below ? y1 + 8 : y0 - 8 - h;
        var left = Math.Clamp((at.Left + at.Right) / 2 - wide / 2, h / 3 + 10, a.Page.Width - wide - 10);
        a.Slab(left - 2, left + wide + 2, top - 1, top + h + 1, t.Out);
        a.Slab(left, left + wide, top, top + h, t.Panel);
        a.Slab(left, left + wide, top, top + 2, t.On);
        float K(float y) => (top - y) / 3;
        for (var i = 0; i < lines.Count; i++)
        {
            var y = top + 18 + i * 16;
            a.Text(lines[i], left + 20 + K(y), y);
        }
        var foot = top + h - 16;
        var x = left + 28 + K(foot);
        a.Key("A", x, foot);
        a.Text(tour.Last ? "OK" : "Next", x + 14, foot);
        if (!tour.Last)
        {
            a.Key("B", x + 62, foot);
            a.Text("Skip the tour", x + 76, foot);
            _skip = new ChipHit("", 0, x + 50, x + 80 + ChipArt.Measure("Skip the tour"), foot - 14, foot + 14);
        }
        a.Text(tour.Count, left + wide - 14 + K(foot), foot, t.Soft, align: SKTextAlign.Right);
    }
}

/// <summary>
/// The Autopilot's lower screen: the whole dex of the place that receives, one mark an entry. A
/// finger on a mark reads its name.
/// </summary>
internal sealed class AutopilotLower : ILowerPage
{
    internal enum Mark : byte { Lacking, There, Coming }

    private readonly ChipLayer _layer = new();
    private ChipPage? _page;
    private AutoPlace? _place;
    private IReadOnlyList<Mark> _marks = [];
    private Func<int, string> _name = _ => "";
    private bool _done;
    private int _held = -1, _version;
    private readonly FingerTracker _finger = new();
    private (int Columns, float Pitch) _grid = (1, 14);

    private const float First = 66, Last = 318;

    public event Action? Changed;

    public void Show(AutoPlace? place, IReadOnlyList<Mark> marks, Func<int, string> name, bool done)
    {
        (_place, _marks, _name, _done, _held) = (place, marks, name, done, -1);
        Refresh();
    }

    private void Refresh() { _version++; Changed?.Invoke(); }

    public void Touch(SKTouchEventArgs args)
    {
        _finger.Handle(args, FingerTracker.Slop());
        if (_page is not { } page) return;
        var at = page.ToArt(_finger.At);
        var (columns, pitch) = _grid;
        var row = (int)MathF.Floor((at.Y - First) / pitch);
        var column = (int)MathF.Floor((at.X - 13 - (Last - at.Y) / 40) / (pitch - 1));
        var held = (_finger.Pressed is null && !_finger.Moving) || row < 0 || column < 0 || column >= columns || row * columns + column >= _marks.Count
            ? -1 : row * columns + column;
        if (held == _held) return;
        _held = held;
        Refresh();
    }

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var page = _page = ChipPage.Lower(info);
        _layer.Draw(canvas, info, page, new SKRectI(0, 0, info.Width, info.Height), _version, Whole);
    }

    private void Whole(ChipArt a)
    {
        a.Ground();
        if (_place is not { } place) return;
        var (page, t) = (a.Page, a.T);
        a.Rect(0, 56, page.Width + 1, 361 + page.Spare, t.Panel);
        a.Rect(0, 56, page.Width + 1, 58, t.On);
        if (place.Art is { } art) a.Canvas.DrawImage(SpriteImages.Of(art), SKRect.Create(17, 7, 38, 38), ChipArt.Soft);
        else a.Icon(place.Bank ? "bank" : "game", 20, 10, t.Ink, 32);
        a.Text(ChipArt.Fit(place.Name, page.Width - 160, 24), 64, 20, size: 24);
        if (place.Out is { } why)
        {
            a.Text("Left out", 64, 42, t.Soft);
            var said = SummaryInk.Wrap(why, 12, page.Width - 40);
            for (var i = 0; i < Math.Min(14, said.Count); i++) a.Text(said[i], 20, 80 + i * 18);
            return;
        }
        if (place.Dex is not var (before, after, target)) return;
        var gain = after - before;
        a.Text(_held >= 0 ? _name(_held) : _done ? $"{after} of {target}" : gain > 0 ? $"{before} to {after} of {target}" : $"{before} of {target}", 64, 42, _held >= 0 ? t.Ink : t.Soft);
        if (gain > 0) a.Text($"+{gain}", page.Width - 12, 28, size: 36, align: SKTextAlign.Right);

        // The largest marks that let the whole dex in at once.
        var pitch = 21f;
        int columns;
        do columns = (int)((page.Width - 26) / (--pitch - 1));
        while (pitch > 6 && MathF.Ceiling(_marks.Count / (float)columns) * pitch > Last - First);
        _grid = (columns, pitch);
        for (var i = 0; i < _marks.Count; i++)
        {
            var (x, y) = (13 + i % columns * (pitch - 1), First + i / columns * pitch);
            float K(float at) => (Last - at) / 40;
            var (w, h) = (pitch - 3, pitch - 2);
            var mark = _marks[i];
            void Bit(float y0, float y1, SKColor color) => a.Poly(color, new(x + K(y0), y0), new(x + w - 1 + K(y0), y0), new(x + w - 1 + K(y1), y1), new(x + K(y1), y1));
            Bit(y, y + h - 1, i == _held ? t.Ink : mark switch { Mark.Coming => _done ? t.Lit : t.On, Mark.There => t.Lit, _ => t.Plate });
            if (mark == Mark.Coming && !_done && i != _held && h > 6) Bit(y + h - 3, y + h - 1, t.OnDark);
        }
        var there = _marks.Count(m => m == Mark.There) + (_done ? gain : 0);
        List<(SKColor Color, string Text)> words = [(t.Lit, $"{there} there"), (t.Plate, $"{target - (_done ? after : before) - (_done ? 0 : gain)} still to come")];
        if (gain > 0 && !_done) words.Insert(0, (t.On, $"{gain} arriving"));
        for (var i = 0; i < words.Count; i++)
        {
            var x = 14 + i * 124;
            a.Rect(x - 1, 328, x + 13, 342, t.Lit);
            a.Rect(x, 329, x + 12, 341, words[i].Color);
            a.Text(words[i].Text, x + 20, 335);
        }
    }
}
