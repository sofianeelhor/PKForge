using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

internal enum DexState { Missing, Seen, Owned }

/// <summary>One place of the grid.</summary>
internal readonly record struct DexCell(SpriteLook Look, DexState State, bool Star = false);

/// <summary>A tab over the grid: a region, or a way to lay boxes out.</summary>
internal sealed record DexTab(string Short, string Name, string Word, float Filled, bool Done);

/// <summary>A row under the Pokémon: what it is, where, and that place's picture.</summary>
internal sealed record DexHome(string Label, string? Place, SKBitmap? Game = null, string Icon = "box", string Without = "Missing");

/// <summary>A game that caught it (lit), or only saw it (pale), or neither.</summary>
internal sealed record DexStamp(string Game, SKBitmap? Icon, DexState State, string Art = "game");

/// <summary>A choice of the list that grows out of a leg.</summary>
internal sealed record DexChoice(string Id, string Label, string? Value);

internal sealed record DexGame(string Name, SKBitmap? Icon, int Ways, bool Own);
internal sealed record DexWay(string Title, string Under, string Kind, bool Star);

/// <summary>"How to get", over the grid: the games at the left, what the chosen one offers beside it.</summary>
internal sealed record DexHunt(IReadOnlyList<DexGame> Games, int Game, IReadOnlyList<DexWay> Ways, int Way, bool AtWays, string? Empty);

/// <summary>Everything the Pokédex page shows.</summary>
internal sealed record DexPageScene
{
    /// <summary>What stands at a place of the grid; null where nothing does.</summary>
    public required Func<int, DexCell?> At { get; init; }
    /// <summary>The first and last places in use, and the first row on screen.</summary>
    public int First { get; init; }
    public int Last { get; init; }
    public int Row { get; init; }
    public int Cursor { get; init; }
    public int Columns { get; init; } = 10;
    public int Rows { get; init; } = 7;
    /// <summary>A place is a number: its tens at the row's head, its units over its column.</summary>
    public bool Numbered { get; init; } = true;
    public Func<int, string>? RowHead { get; init; }
    /// <summary>While something is looked for, what is found: lit, the rest in the dark.</summary>
    public Func<int, bool>? Found { get; init; }
    public required IReadOnlyList<DexTab> Tabs { get; init; }
    public int Tab { get; init; }
    public required IReadOnlyList<ChipLeg> Legs { get; init; }
    public int Leg { get; init; } = -1;
    public required IReadOnlyList<(string Key, string Text)> Keys { get; init; }
    public string? Left { get; init; }
    /// <summary>Steps on every change of the grid's content, the cursor's moves aside.</summary>
    public int Version { get; init; }

    public int Number { get; init; }
    public string Name { get; init; } = "";
    public string Under { get; init; } = "";
    public IReadOnlyList<int> Types { get; init; } = [];
    /// <summary>The Pokémon standing at the right: one, or the usual one and the shiny one.</summary>
    public IReadOnlyList<(SpriteLook Look, bool Have)> Mons { get; init; } = [];
    public IReadOnlyList<DexHome> Homes { get; init; } = [];
    public string? StampHead { get; init; }
    public IReadOnlyList<DexStamp> Stamps { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string? Empty { get; init; }

    public IReadOnlyList<DexChoice>? Choices { get; init; }
    public int Choice { get; init; }
    public DexHunt? Hunt { get; init; }
    public string Title { get; init; } = "Living dex";
    /// <summary>The Bank's halls at the left edge; null away from the Bank.</summary>
    public (int Pokemon, int Items)? Halls { get; init; }
}

/// <summary>
/// The Pokédex pages. A number is an address: the row says its tens, the column its units, both
/// lit where the cursor is. The narrow map beside the grid is all of it at once, and its scroll
/// bar. What is missing is a hole in both.
/// </summary>
internal sealed class DexChip(ISpriteService sprites, Action redraw)
{
    private const float GridTop = 68, GridBottom = 278, Wide = 300, Map = 21, PanelTop = 216, PanelBottom = 331;

    private readonly ChipLayer _base = new(), _side = new();
    private volatile bool _arrived;
    // Its Pokémon was still on its way as the side was painted: only then does an arrival paint it again.
    private bool _sideWaits;
    private ChipPage? _page;
    private List<ChipHit> _hits = [];

    /// <summary>A picture arrived.</summary>
    public void Redraw() { _sideWaits = true; Arrived(); }

    private void Arrived() { _arrived = true; redraw(); }

    /// <summary>The grid's parts, by the page's lean: row heads, first column, map, and the window's edge.</summary>
    private float Heads(float y) => _page!.L(y) + 14;
    private float Cells(float y) => Heads(y) + 22;
    private float MapAt(float y) => Cells(y) + Wide + 8;
    private float Edge(float y) => MapAt(y) + Map + 9;
    private float Panel(float y) => Edge(y) - 5;

    public float RowPitch(int rows) => (GridBottom - GridTop) / rows * (_page?.Unit ?? 1);

    public ChipHit? HitAt(SKPoint device)
    {
        if (_page is not { } page) return null;
        var at = page.ToArt(device);
        foreach (var hits in (IReadOnlyList<ChipHit>[])[_hits, _side.Hits, _base.Hits])
            foreach (var slack in (ReadOnlySpan<float>)[0, 4])
                for (var i = hits.Count - 1; i >= 0; i--)
                    if (hits[i].Contains(at.X, at.Y, slack)) return hits[i];
        return null;
    }

    /// <summary>Where on the map a point is, 0 at its top and 1 at its foot; null beside it.</summary>
    public float? OnMap(SKPoint device, bool held)
    {
        if (_page is not { } page) return null;
        var at = page.ToArt(device);
        if (!held && (at.Y < GridTop - 4 || at.Y > GridBottom + 4 || at.X < MapAt(at.Y) - 6 || at.X > MapAt(at.Y) + Map + 6)) return null;
        return Math.Clamp((at.Y - GridTop) / (GridBottom - GridTop), 0, 1);
    }

    public void Paint(SKCanvas c, SKImageInfo info, DexPageScene s, float? cry)
    {
        var page = _page = new ChipPage(info);
        if (_arrived)
        {
            _arrived = false;
            if (_sideWaits) _side.Drop();
        }
        var (battery, low) = BankChip.BatteryNow();
        var whole = new SKRectI(0, 0, info.Width, info.Height);
        _base.Draw(c, info, page, whole, (string.Join('|', s.Tabs), s.Tab, (string.Join('|', s.Legs), s.Leg, s.Hunt is null), string.Join('|', s.Keys), s.Left, (s.Halls, s.Title), battery, low), a =>
        {
            a.Ground();
            Tabs(a, s);
            if (s.Hunt is null) BankChip.Legs(a, s.Legs, s.Leg);
            if (s.Halls is { } halls) BankChip.SectionTabs(a, 2, halls.Pokemon, halls.Items);
            else
            {
                var words = s.Title.Split(' ', 2);
                for (var i = 0; i < words.Length; i++) a.Text(words[i], 12, 26 + i * 23, size: 24);
            }
            a.Legend(s.Keys, s.Left, battery, low);
        });
        var roar = new Roar(cry);
        _side.Draw(c, info, page, whole, ((s.Number, s.Name, s.Under), string.Join('|', s.Mons), string.Join('|', s.Homes), (s.StampHead, string.Join('|', s.Stamps)),
            (string.Join('|', s.Notes), s.Empty), (roar.Quiet, roar.Frame)), a =>
        {
            _sideWaits = false;
            Stage(a, s, roar);
            Below(a, s);
        });
        c.Save();
        page.Enter(c);
        var art = new ChipArt(c, page);
        if (s.Hunt is { } hunt) Hunt(art, hunt);
        else
        {
            Grid(art, s);
            if (s.Choices is { } choices) Choices(art, s, choices);
        }
        _hits = art.Hits;
        c.Restore();
    }

    /// <summary>A run between two leaning edges, both rows included.</summary>
    private static void Run(ChipArt a, Func<float, float> from, float x0, float x1, float y0, float y1, SKColor color) =>
        a.Poly(color, new(from(y0) + x0, y0), new(from(y0) + x1, y0), new(from(y1) + x1, y1), new(from(y1) + x0, y1));

    private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

    // ── The tabs ───────────────────────────────────────────────────────────

    private void Tabs(ChipArt a, DexPageScene s)
    {
        var (page, t) = (a.Page, a.T);
        const float foot = 50;
        static float K(float y) => (foot - y) / 3;
        var few = s.Tabs.Count < 5;
        var x = 138 + page.L(ChipPage.Bottom) - 26;
        // The chosen tab takes the width its words need from the others.
        var need = few ? 0 : ChipArt.Measure(s.Tabs[s.Tab].Name) + ChipArt.Measure(s.Tabs[s.Tab].Word) + 36;
        var each = few ? 74f : Math.Clamp(MathF.Floor((311 - need) / (s.Tabs.Count - 1)), 18, 23);
        var wide = few ? 0 : 311 - each * (s.Tabs.Count - 1);
        a.Key("L", x - 12, 38);
        a.Hits.Add(new ChipHit("key:L", 0, x - 20, x - 1, 24, 52));
        for (var i = 0; i < s.Tabs.Count; i++)
        {
            var tab = s.Tabs[i];
            var on = i == s.Tab;
            var w = s.Tabs.Count == 1 ? 311 : few ? each + (on ? 60 : 0) : on ? wide : each;
            var top = on ? 20f : 26;
            void Part(float x0, float x1, float y0, float y1, SKColor color) =>
                a.Poly(color, new(x0 + K(y0), y0), new(x1 + K(y0), y0), new(x1 + K(y1), y1), new(x0 + K(y1), y1));
            Part(x, x + w - 3, top, foot, on ? t.On : t.Plate);
            Part(x, x + w - 3, top, top + 1, on ? t.OnLight : t.Mid);
            if (on)
            {
                Part(x, x + w - 3, foot - 4, foot, t.OnDark);
                var room = w - 26 - ChipArt.Measure(tab.Word);
                a.Text(ChipArt.Fit(tab.Name, room), x + 10 + K(34), 34, t.OnInk);
                a.Text(tab.Word, x + w - 10 + K(34), 34, t.OnInk, align: SKTextAlign.Right);
            }
            else
            {
                Part(x, x + w - 3, foot - 4, foot, t.Panel);
                if (tab.Filled > 0) Part(x, x + MathF.Max(1, ChipArt.Round((w - 3) * tab.Filled)), foot - 4, foot, t.Lit);
                a.Text(few ? tab.Name : tab.Short, x + w / 2 - 1 + K(37), 37, tab.Done ? t.Ink : t.Soft, align: SKTextAlign.Center);
                if (tab.Done) BankChip.Star(a, x + w - 9 + K(27), 22);
            }
            a.Hits.Add(new ChipHit("tab", i, x + K(top), x + w + K(top), top, foot + 2));
            x += w;
        }
        a.Key("R", x + 12, 38);
        a.Hits.Add(new ChipHit("key:R", 0, x + 1, x + 24, 24, 52));
    }

    // ── The grid ───────────────────────────────────────────────────────────

    private static SKPaint Shape(SKColor color, float strength = 1) =>
        new() { ColorFilter = SKColorFilter.CreateBlendMode(color.WithAlpha((byte)(255 * strength)), strength < 1 ? SKBlendMode.SrcATop : SKBlendMode.SrcIn) };

    private void Grid(ChipArt a, DexPageScene s)
    {
        var t = a.T;
        var (rows, columns) = (s.Rows, s.Columns);
        var (tall, w) = ((GridBottom - GridTop) / rows, Wide / columns);
        var (cr, cc) = (s.Cursor / columns - s.Row, s.Cursor % columns);
        var dim = PksmPaint.Mix(t.Light ? t.Page : t.Panel, t.Plate, 0.75f);
        var near = PksmPaint.Mix(t.Plate, t.Mid, 0.35f);
        var edge = t.Light ? t.Mid : t.Out;
        var heads = s.RowHead is not null || s.Numbered;
        Run(a, Heads, -3, 22 + Wide + 8 + Map + 4, GridTop - (s.Numbered ? 14 : 4), GridBottom + 4, edge);
        for (var r = 0; r < rows; r++)
        {
            var (y0, y1) = (GridTop + r * tall, GridTop + (r + 1) * tall - 1.01f);
            var on = r == cr;
            if (heads)
            {
                Run(a, Heads, 0, 19, y0, y1, on ? t.On : t.Plate);
                Run(a, Heads, 0, 19, y0, y0, on ? t.OnLight : t.Lit);
                var mid = y0 + tall / 2;
                var word = s.RowHead?.Invoke(s.Row + r) ?? (s.Row + r).ToString("00", CultureInfo.InvariantCulture);
                a.Text(word, Heads(mid) + 10, mid, on ? t.OnInk : t.Soft, align: SKTextAlign.Center);
            }
            Run(a, Cells, 0, Wide - 1, y0, y1, on ? near : dim);
        }
        for (var c = 0; c < columns; c++)
        {
            var on = c == cc;
            if (s.Numbered)
            {
                Run(a, Cells, c * w, (c + 1) * w - 2, GridTop - 13, GridTop - 2, on ? t.On : t.Plate);
                a.Text(Text(c), Cells(GridTop - 8) + c * w + w / 2, GridTop - 7, on ? t.OnInk : t.Soft, align: SKTextAlign.Center);
            }
            if (on) Run(a, Cells, c * w, (c + 1) * w - 2, GridTop, GridBottom - 1, near);
            // The columns' own edges, as fine as the rows'.
            if (c > 0) Run(a, Cells, c * w - 1, c * w - 1, GridTop, GridBottom - 1, edge);
        }
        for (var r = 1; r < rows; r++) Run(a, Cells, 0, Wide - 1, GridTop + r * tall - 1, GridTop + r * tall - 1, edge);

        using var hole = Shape(t.Light ? t.Mid : PksmPaint.Mix(t.Panel, SKColors.Black, 0.3f));
        using var held = Shape(t.Light ? t.Soft : t.OnDark);
        using var seen = Shape(t.Light ? t.Mid : t.Lit, 0.82f);
        using var dark = Shape(t.Light ? t.Mid : PksmPaint.Mix(t.Plate, t.Mid, 0.4f));
        var step = columns < 10 ? 4 : 3;
        for (var i = s.Row * columns; i < (s.Row + rows) * columns; i++)
        {
            if (i < s.First || i > s.Last || s.At(i) is not { } cell) continue;
            var (r, c) = (i / columns - s.Row, i % columns);
            var y0 = GridTop + r * tall;
            var here = i == s.Cursor;
            var lit = s.Found?.Invoke(i);
            if (lit == true)
            {
                Run(a, Cells, c * w, (c + 1) * w - 2, y0, y0 + tall - 2, t.Mid);
                Run(a, Cells, c * w, (c + 1) * w - 2, y0, y0, t.Lit);
            }
            var shade = lit == true ? null : lit == false ? dark : cell.State switch { DexState.Owned => null, DexState.Seen => seen, _ => here ? held : hole };
            var mid = y0 + tall / 2;
            var cx = Cells(mid) + c * w + w / 2 - 0.5f;
            BankChip.Icon(a, cell.Look, null, false, cx, y0 + (columns < 10 ? 41 : 28) - (here ? 3 : 0), step, sprites, Arrived, shade);
            if (cell.Star && s.Found is null) BankChip.Star(a, cx + w / 2 - 6, y0 + 3);
            a.Hits.Add(new ChipHit("cell", i, Cells(y0) + c * w, Cells(y0) + (c + 1) * w, y0, y0 + tall));
        }
        if (cr >= 0 && cr < rows)
        {
            var y0 = GridTop + cr * tall;
            var mid = y0 + tall / 2;
            a.Corners(Cells(mid) + cc * w - 1, Cells(mid) + (cc + 1) * w - 1, y0 - 1, y0 + tall - 1, 8);
        }
        MapOf(a, s);
    }

    /// <summary>All of it, one mark each: a gap is one missing. The bracket is what the grid shows.</summary>
    private void MapOf(ChipArt a, DexPageScene s)
    {
        var t = a.T;
        var (row0, row1) = (s.First / s.Columns, s.Last / s.Columns);
        var rows = Math.Max(row1 - row0 + 1, 1);
        // A short list keeps marks of a sensible height rather than filling the map with three blocks.
        var tall = MathF.Min((GridBottom - GridTop) / rows, 14);
        Run(a, MapAt, 0, Map, GridTop, GridBottom - 1, t.Light ? t.Page : t.Panel);
        var have = t.Light ? t.Soft : t.Mid;
        var each = (Map - 1f) / s.Columns;
        for (var i = s.First; i <= s.Last; i++)
        {
            if (s.At(i) is not { } cell) continue;
            var lit = s.Found?.Invoke(i);
            if (lit is null ? cell.State == DexState.Missing : lit == false) continue;
            var y0 = GridTop + (i / s.Columns - row0) * tall;
            var y1 = y0 + (tall > 4 ? tall - 1 : tall);
            var x = 0.5f + i % s.Columns * each;
            if (y1 - y0 >= 1.5f) Run(a, MapAt, x, x + each - 0.6f, y0, y1 - 1, lit == true ? t.On : cell.State == DexState.Seen ? PksmPaint.Mix(have, t.Panel, 0.5f) : have);
            else a.Rect(MapAt(y0) + x, y0, MapAt(y0) + x + each, y0 + MathF.Max(1, y1 - y0), lit == true ? t.On : have);
        }
        var top = GridTop + (s.Row - row0) * tall - 1;
        var foot = MathF.Min(GridTop + (s.Row - row0 + s.Rows) * tall, GridBottom);
        foreach (var (x0, x1) in ((float, float)[])[(-4, -3), (Map + 1, Map + 2)]) Run(a, MapAt, x0, x1, top, foot, t.On);
        foreach (var y in (float[])[top, foot - 1]) Run(a, MapAt, -4, Map + 2, y, y + 1, t.On);
    }

    // ── The Pokémon ────────────────────────────────────────────────────────

    private void Stage(ChipArt a, DexPageScene s, Roar roar)
    {
        var (page, t) = (a.Page, a.T);
        var any = s.Mons.Any(m => m.Have);
        var top = -page.Spare;
        ChipBeams.Paint(a, Edge, 226, any ? [.. s.Types.Select(x => InfoKit.TypeColor(x).ToSKColor())] : [], roar);
        var pair = s.Mons.Count > 1;
        float Cut(float y) => 522 + page.Extra * 0.7f + (226 - y) / 3;
        if (pair)
            a.Poly(PksmPaint.Mix(t.WindowHigh, t.Mid, t.Light ? 0.2f : 0.9f).WithAlpha(90), new(Cut(top), top), new(page.Width + 120, top), new(page.Width + 120, 226), new(Cut(226), 226));
        Run(a, Edge, 0, 2, top, 226, t.Soft);
        for (var i = 0; i < s.Mons.Count; i++)
        {
            var (look, have) = s.Mons[i];
            var cx = pair ? (i == 0 ? 480 + page.Extra * 0.55f : 590 + page.Extra * 0.85f) : 540 + page.Extra * 0.7f;
            Mon(a, look, have, cx, pair ? 205 : 212, pair ? 100 : 186, pair ? 4 : 6, i == 0 ? roar : default, t);
        }
        if (s.Number > 0) a.Text($"No. {s.Number:000}", Edge(18) + 12, 18);
        a.Text(ChipArt.Fit(s.Name, page.Width - Edge(38) - 18, 24), Edge(38) + 12, 38, size: 24);
        if (s.Under.Length > 0) a.Text(ChipArt.Fit(s.Under, page.Width - Edge(56) - 18), Edge(56) + 12, 56, t.Soft);
        var y = s.Under.Length > 0 ? 66f : 51;
        for (var i = 0; i < s.Types.Count; i++) a.TypePlate(s.Types[i], Edge(y) + 11 + i * 56, y, 53);
        if (s.Mons.Count > 0) a.Hits.Add(new ChipHit("cry", 0, Edge(0), page.Width + 80, 0, PanelTop));
    }

    /// <summary>One Pokémon on its feet; one you lack is its shape.</summary>
    private void Mon(ChipArt a, SpriteLook look, bool have, float cx, float feet, float most, int largest, Roar roar, ChipTone t)
    {
        if (!sprites.TryGetShowdownFront(look, Arrived, out var sprite)) { _sideWaits = true; return; }
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) { _sideWaits = true; sprites.Warm(look, Arrived); return; }
        var from = ChipArt.Bounds(sprite);
        var step = (float)largest;
        while (step > 1 && (from.Width * step / 3 > most || from.Height * step / 3 > 156)) step--;
        using var shape = have ? null : Shape(t.Light ? PksmPaint.Mix(t.Soft, t.Mid, 0.6f) : PksmPaint.Mix(t.Panel, t.Plate, 0.3f));
        var near = have ? step * (1 + 0.16f * roar.Near) : step;
        a.Picture(SpriteImages.Of(sprite), from, cx + (have ? roar.Shake * 1.5f : 0), feet, near, standing: true, shape);
    }

    // ── Under it ───────────────────────────────────────────────────────────

    private void Below(ChipArt a, DexPageScene s)
    {
        var (page, t) = (a.Page, a.T);
        var right = page.Width + 1;
        a.Poly(t.Panel, new(Panel(PanelTop), PanelTop), new(right, PanelTop), new(right, PanelBottom), new(Panel(PanelBottom) + 8, PanelBottom), new(Panel(PanelBottom - 8), PanelBottom - 8));
        var shade = PksmPaint.Mix(t.Panel, t.Plate, 0.55f);
        foreach (var (x, w) in ((float, float)[])[(60, 60), (160, 30)]) Run(a, Panel, x, x + w, PanelTop, PanelBottom, shade);
        a.Rect(Panel(PanelTop), PanelTop, right, PanelTop + 2, t.On);
        var y = PanelTop + 12;
        if (s.Empty is { } empty) a.Text(empty, Panel(y + 4) + 16, y + 4, t.Soft);
        foreach (var home in s.Homes)
        {
            var x = Panel(y) + 14;
            var tx = BankChip.Rail(a, x, y, page.Width - x + 10);
            var known = home.Place is not null;
            if (home.Label.Length > 0) a.Text(home.Label, tx + 4, y + 13, t.Soft);
            var at = home.Label.Length > 0 ? tx + 52 : tx + 4;
            a.Text(ChipArt.Fit(home.Place ?? home.Without, page.Width - at - 6), at, y + 13, known ? t.Ink : t.Soft);
            if (home.Game is { } icon) a.Canvas.DrawImage(SpriteImages.Of(icon), SKRect.Create(ChipArt.Round(x - 1), y + 1, 22, 22), ChipArt.Soft);
            else a.Icon(known ? home.Icon : "close", x + 2, y + 4, known ? t.Ink : t.Soft);
            y += 29;
        }
        if (s.StampHead is { } head)
        {
            a.Text(ChipArt.Fit(head, page.Width - Panel(PanelTop + 14) - 24), Panel(PanelTop + 14) + 16, PanelTop + 14);
            y = Stamps(a, s, PanelTop + 26);
        }
        y = MathF.Max(y + (s.Homes.Count > 0 ? 7 : 9), PanelBottom - 11 - 14 * (s.Notes.Count - 1) - (s.Homes.Count > 0 ? 4 : 2));
        foreach (var note in s.Notes)
        {
            a.Text(ChipArt.Fit(note, page.Width - Panel(y) - 24), Panel(y) + 16, y, t.Soft);
            y += 14;
        }
    }

    /// <summary>Every game you have: lit where it was caught, pale where it was only seen.</summary>
    private float Stamps(ChipArt a, DexPageScene s, float top)
    {
        var (page, t) = (a.Page, a.T);
        var columns = Math.Max(1, (int)((page.Width - Panel(top) - 22) / 21));
        var most = columns * 2;
        for (var i = 0; i < Math.Min(s.Stamps.Count, most); i++)
        {
            var y = top + i / columns * 27;
            var c = i % columns;
            float X(float at) => Panel(at) + 14 + c * 21;
            var stamp = s.Stamps[i];
            var on = stamp.State == DexState.Owned;
            var rest = i == most - 1 && s.Stamps.Count > most;
            Run(a, X, 0, 18, y, y + 23, on && !rest ? t.Mid : t.Plate);
            Run(a, X, 0, 18, y, y, on && !rest ? t.OnLight : t.Mid);
            if (rest) { a.Text($"+{s.Stamps.Count - most + 1}", X(y + 12) + 10, y + 12, t.Soft, align: SKTextAlign.Center); continue; }
            var box = SKRect.Create(ChipArt.Round(X(y + 12) + 10 - 7.5f), y + 5, 15, 15);
            if (stamp.Icon is not { } icon) { a.Icon(stamp.Art, box.Left, box.Top, on ? t.Ink : t.Mid, 15); continue; }
            a.Canvas.DrawImage(SpriteImages.Of(icon), box, ChipArt.Soft);
            if (on) continue;
            using var veil = new SKPaint { Color = t.Plate.WithAlpha((byte)(stamp.State == DexState.Seen ? 140 : 219)) };
            a.Canvas.DrawRect(box, veil);
        }
        return top + (Math.Min(s.Stamps.Count, most) + columns - 1) / columns * 27;
    }

    // ── The list a leg grows into ──────────────────────────────────────────

    private void Choices(ChipArt a, DexPageScene s, IReadOnlyList<DexChoice> choices)
    {
        var (page, t) = (a.Page, a.T);
        const float foot = ChipPage.Bottom + 5, tall = 23;
        // Over the leg it belongs to.
        var x = page.L(foot);
        for (var i = 0; i < Math.Max(0, s.Leg); i++) x += MathF.Max(59, ChipArt.Round(ChipArt.Measure(s.Legs[i].Text)) + 16) + 5;
        var w = MathF.Max(144, choices.Max(c => ChipArt.Measure(c.Label) + ChipArt.Measure(c.Value ?? "")) + 40);
        var top = foot - tall * choices.Count;
        float From(float y) => x + (foot - y) / 3;
        Run(a, From, -3, w + 2, top - 3, foot, t.Light ? t.Mid : t.Out);
        for (var i = 0; i < choices.Count; i++)
        {
            var y = top + i * tall;
            var on = i == s.Choice;
            Run(a, From, 0, w - 1, y, y + tall - 2, on ? t.On : t.Plate);
            Run(a, From, 0, w - 1, y, y, on ? t.OnLight : t.Lit);
            var mid = y + 11;
            a.Text(choices[i].Label, From(mid) + 12, mid, on ? t.OnInk : t.Ink);
            if (choices[i].Value is { } value) a.Text(value, From(mid) + w - 10, mid, on ? t.OnInk : t.Soft, align: SKTextAlign.Right);
            a.Hits.Add(new ChipHit("choice", i, From(y), From(y) + w, y, y + tall));
        }
    }

    // ── How to get ─────────────────────────────────────────────────────────

    public const int WaysShown = 6;

    private void Hunt(ChipArt a, DexHunt h)
    {
        var t = a.T;
        const float top = 60, foot = 324, games = 124, tall = 26, way = 44;
        var back = PksmPaint.Mix(t.Light ? t.Page : t.Panel, t.Plate, 0.75f);
        Run(a, Heads, -3, 22 + Wide + 8 + Map + 4, top - 2, foot, t.Light ? t.Mid : t.Out);
        Run(a, Heads, 0, games, top, foot - 2, back);
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(0, top - 2, a.Page.Width, foot));
        // The games, yours first; two words head them.
        var lines = new List<(int Game, string? Head)>();
        for (var i = 0; i < h.Games.Count; i++)
        {
            if (i == 0 || h.Games[i].Own != h.Games[i - 1].Own) lines.Add((-1, h.Games[i].Own ? "Your games" : "Other games"));
            lines.Add((i, null));
        }
        var heights = lines.Select(l => l.Head is null ? tall : 18).ToList();
        var at = lines.FindIndex(l => l.Game == h.Game);
        var before = heights.Take(Math.Max(0, at)).Sum();
        var all = heights.Sum();
        var scroll = Math.Clamp(before - (foot - top) / 2 + tall, 0, MathF.Max(0, all - (foot - top - 2)));
        var y = top - MathF.Round(scroll);
        for (var i = 0; i < lines.Count; y += heights[i], i++)
        {
            if (y > foot || y + heights[i] < top) continue;
            if (lines[i].Head is { } head) { a.Text(head, Heads(y + 9) + 8, y + 10, t.Soft); continue; }
            var game = h.Games[lines[i].Game];
            var on = lines[i].Game == h.Game;
            var lit = on && !h.AtWays;
            var w = on ? 131 : 121;
            Run(a, Heads, 0, w, y, y + tall - 3, lit ? t.On : on ? t.Mid : t.Plate);
            Run(a, Heads, 0, w, y, y, lit ? t.OnLight : t.Lit);
            if (lit) Run(a, Heads, 0, w, y + tall - 6, y + tall - 3, t.OnDark);
            var mid = y + 12;
            var ink = lit ? t.OnInk : game.Ways > 0 ? t.Ink : t.Soft;
            a.Text(game.Ways > 0 ? Text(game.Ways) : "-", Heads(mid) + 114, mid, ink, align: SKTextAlign.Right);
            a.Text(ChipArt.Fit(game.Name, 62), Heads(mid) + 34, mid, ink);
            var box = SKRect.Create(ChipArt.Round(Heads(mid) + 8), y + 2, 20, 20);
            if (game.Icon is { } icon) a.Canvas.DrawImage(SpriteImages.Of(icon), box, ChipArt.Soft);
            else a.Icon("game", box.Left + 2, box.Top + 2, ink);
            a.Hits.Add(new ChipHit("hunt", lines[i].Game, Heads(y), Heads(y) + w, MathF.Max(y, top), y + tall));
        }
        // The chosen game's ways.
        const float from = 140;
        var to = 22 + Wide + 8 + Map;
        if (h.Ways.Count == 0) a.Text(h.Empty ?? "", Heads(top + 20) + from + 8, top + 20, t.Soft);
        var first = Math.Clamp(h.Way - WaysShown / 2, 0, Math.Max(0, h.Ways.Count - WaysShown));
        for (var i = first; i < Math.Min(h.Ways.Count, first + WaysShown); i++)
        {
            var w = h.Ways[i];
            y = top + 1 + (i - first) * way;
            var on = h.AtWays && i == h.Way;
            Run(a, Heads, from, to, y, y + way - 4, on ? t.On : t.Plate);
            Run(a, Heads, from, from + 34, y, y + way - 4, on ? t.OnDark : t.Mid);
            Run(a, Heads, from, to, y, y, on ? t.OnLight : t.Lit);
            var room = to - from - 56;
            a.Text(ChipArt.Fit(w.Title, room), Heads(y + 14) + from + 44, y + 14, on ? t.OnInk : t.Ink);
            a.Text(ChipArt.Fit(w.Under, room), Heads(y + 29) + from + 44, y + 29, on ? t.OnInk : t.Soft);
            if (HowToGetPaint.KindIcon(w.Kind) is { } kind)
                a.Canvas.DrawImage(kind, SKRect.Create(ChipArt.Round(Heads(y + 20) + from + 1), y + 4, 32, 32), ChipArt.Nearest);
            if (w.Star) BankChip.Star(a, Heads(y + 8) + to - 14, y + 6);
            a.Hits.Add(new ChipHit("way", i, Heads(y) + from, Heads(y) + to, y, y + way));
        }
        a.Canvas.Restore();
        if (h.Ways.Count > WaysShown)
        {
            // How far down its ways are.
            const float y0 = top + 1, room = foot - top - 3;
            var size = room * WaysShown / h.Ways.Count;
            var y1 = y0 + (room - size) * first / (h.Ways.Count - WaysShown);
            Run(a, Heads, to + 3, to + 4, ChipArt.Round(y1), ChipArt.Round(y1 + size), t.On);
        }
    }
}
