using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>Where the pad cursor stands on the Bank's page.</summary>
internal enum BankZone { Box, Sections, Tools }

/// <summary>One box as a tooth over the open one: how full it is, and its wallpaper's colour.</summary>
internal readonly record struct ChipBox(int Count, SKColor Tone, bool Dim = false);

/// <summary>A tool under the box: its picture (or the key that is it, "key:Y") and its name.</summary>
internal sealed record ChipLeg(string Art, string Text);

/// <summary>A search in the title's place: what was typed, and how many answer.</summary>
internal sealed record ChipQuery(string Text, int Found);

/// <summary>What is in hand, and both boxes as they will be once it is put down.</summary>
internal sealed record ChipMove(int From, string FromTitle, int FromCount, int To, string ToTitle, int ToCount);

/// <summary>Everything the page shows.</summary>
internal sealed record BankScene
{
    public required int Box { get; init; }
    public required string Title { get; init; }
    public required string Under { get; init; }
    public bool Locked { get; init; }
    public required IReadOnlyList<ChipBox> Boxes { get; init; }
    public required SlotSummary?[] Slots { get; init; }
    public required int Cursor { get; init; }
    public BankZone Zone { get; init; }
    public int ZoneAt { get; init; }
    public required IReadOnlyList<int> Marked { get; init; }
    /// <summary>The selection mode is open: whoever is not marked steps back.</summary>
    public bool Selecting { get; init; }
    public required IReadOnlyList<SlotSummary> Hand { get; init; }
    public required IReadOnlyList<int> Landing { get; init; }
    /// <summary>Who makes room for the hand: they go where it came from.</summary>
    public IReadOnlyList<SlotSummary> Trades { get; init; } = [];
    public string TradeName { get; init; } = "";
    /// <summary>The slot of this box each one goes to, or -1 when it leaves for another.</summary>
    public IReadOnlyList<int> TradesTo { get; init; } = [];
    public required IReadOnlyList<int> Lifted { get; init; }
    public ChipMove? Move { get; init; }
    public required int Total { get; init; }
    public required int Items { get; init; }
    public BankMonCard.Shown? Shown { get; init; }
    public string? Empty { get; init; }
    public int Tab { get; init; }
    public BankMonCard.Picker? Picker { get; init; }
    public bool HasCry { get; init; }
    public ChipMenu? Menu { get; init; }
    /// <summary>The tool whose menu is open, or -1.</summary>
    public int Tool { get; init; } = -1;
    public required IReadOnlyList<(string Key, string Text)> Keys { get; init; }
    public string? Left { get; init; }
    /// <summary>The page's own tools; the Bank's when null.</summary>
    public IReadOnlyList<ChipLeg>? Legs { get; init; }
    public ChipQuery? Query { get; init; }
    /// <summary>The group its neighbours are taken from, and where this box is in it.</summary>
    public string? Scope { get; init; }
    /// <summary>Who makes room, named, on the page for two thumbs.</summary>
    public IReadOnlyList<BankTrade> Trading { get; init; } = [];
}

/// <summary>A box beside the open one, as it comes in under the finger.</summary>
internal sealed record ChipBeside(int Box, IReadOnlyList<SlotSummary?> Slots, IReadOnlyList<int> Marked, IReadOnlyList<int> Lifted);

/// <summary>How far the open box has slid, in screen pixels, along its foot or along its leaning side; and
/// those that follow it in, the nearest first (a second one after two quick swipes).</summary>
internal readonly record struct ChipSlide(float By, bool Upright, IReadOnlyList<ChipBeside> Beside);

/// <summary>
/// The Bank as one storage component. Its leaning box carries a tooth for every box on its top
/// edge, a pin for every row on its right and its tools as legs; the cursor's row lights its pin,
/// whose edge runs into the Pokémon's file. The Pokémon stands before beams of its types' colours.
/// </summary>
internal sealed partial class BankChip(ISpriteService sprites, Action redraw)
{
    public static readonly ChipLeg[] Tools = [new("storage", "Boxes"), new("search", "Search"), new("import", "Import"), new("export", "Export")];
    public static readonly string[] Sections = ["Pokémon", "Items", "Living dex"];
    public const int TilesPerPage = 5;

    private readonly ChipLayer _base = new(), _stage = new(), _file = new();
    private readonly ChipLayer _rings = new();
    private volatile bool _arrived;
    // A picture was still on its way as the layer was painted: only that layer paints again when one comes.
    private bool _missing, _stageWaits, _fileWaits;
    private ChipPage? _page;

    /// <summary>What the finger presses now, while lifting there would do something; null for nothing.</summary>
    public Func<SKPoint?>? Pressed { get; init; }

    /// <summary>A picture arrived: the layers that lacked one paint again.</summary>
    private void Redraw() { _arrived = true; redraw(); }

    /// <summary>Paints a layer; true when it lacks a picture.</summary>
    private bool Waits(Action paint)
    {
        _missing = false;
        paint();
        return _missing;
    }

    public ChipPage? Page => _page;

    /// <summary>The box's cells for the transfer portal, in screen pixels.</summary>
    public PortalGrid? Portal(int cursor)
    {
        if (_page is not { } page) return null;
        var u = page.Unit;
        SKPoint At(int slot)
        {
            var cell = page.Cell(slot);
            return new((cell.X + 20 - 80f / 3) * u, (cell.Y + 39 - 40 + page.Spare) * u);
        }
        return new PortalGrid(new SKRect(page.L(ChipPage.Bottom) * u, (ChipPage.Top + page.Spare) * u, page.R(ChipPage.Top) * u, (ChipPage.Bottom + page.Spare) * u), 4f / 3 * u, At);
    }

    /// <summary>What is under a tap, the box's own cells aside.</summary>
    public ChipHit? HitAt(SKPoint device)
    {
        if (_page is not { } page) return null;
        var at = page.ToArt(device);
        foreach (var layer in (ChipLayer[])[_file, _stage, _base])
            foreach (var slack in (ReadOnlySpan<float>)[0, 4])
                for (var i = layer.Hits.Count - 1; i >= 0; i--)
                    if (layer.Hits[i].Contains(at.X, at.Y, slack)) return layer.Hits[i];
        return null;
    }

    /// <summary>Whether a point is on the box, its edges included.</summary>
    public bool OnBox(SKPoint device)
    {
        if (_page is not { } page) return false;
        var at = page.ToArt(device);
        return at.Y >= ChipPage.Top - Rim && at.Y < ChipPage.Bottom + Rim && at.X >= page.L(at.Y) - Rim && at.X < page.R(at.Y) + Rim;
    }

    /// <summary>Whether a point is on the Pokémon's file or its tabs.</summary>
    public bool OnFile(SKPoint device)
    {
        if (_page is not { } page) return false;
        var at = page.ToArt(device);
        return at.Y >= FileTop - 20 && at.Y < FileBottom && at.X >= page.File(at.Y);
    }

    /// <summary>How far a box slides until the next one stands in its place, in screen pixels.</summary>
    public float Span(bool upright = false) =>
        MathF.Round((upright ? ChipPage.Bottom - ChipPage.Top + 1 : ChipPage.BoxWidth + 1) * (_page?.Unit ?? 3));

    /// <param name="beat">The cursor's breath, in steps of about a tenth of a second.</param>
    /// <param name="cry">Seconds since the cry began, or null at rest.</param>
    public void Paint(SKCanvas c, SKImageInfo info, BankScene scene, int beat, float? cry, ChipSlide? slide = null)
    {
        var page = _page = new ChipPage(info);
        if (_arrived)
        {
            _arrived = false;
            if (_stageWaits) _stage.Drop();
            if (_fileWaits) _file.Drop();
            foreach (var box in _slid) if (box.Waits) box.Layer.Drop();
        }
        Ground(c, info, page, scene);

        var left = (int)MathF.Floor((page.Window(226) - 2) * page.Unit);
        var stage = new SKRectI(left, 0, info.Width, (int)MathF.Ceiling((228 + page.Spare) * page.Unit));
        if (cry is null)
            _stage.Draw(c, info, page, stage, (scene.Shown?.Entry.Id, scene.Shown?.Entry.Info, scene.Shown?.Summary?.IsEgg, StageLook(scene), scene.HasCry), a => _stageWaits = Waits(() => Stage(a, scene, null)));
        else
        {
            c.Save();
            c.ClipRect(stage);
            page.Enter(c);
            var live = new ChipArt(c, page);
            Stage(live, scene, cry);
            c.Restore();
        }

        left = (int)MathF.Floor((page.File(334) - 6) * page.Unit);
        var file = new SKRectI(left, 0, info.Width, (int)MathF.Ceiling((332 + page.Spare) * page.Unit));
        _file.Draw(c, info, page, file, (scene.Shown?.Entry, scene.Shown?.Summary, scene.Shown?.Dex.Lines, scene.Empty, scene.Tab, PickerKey(scene.Picker), scene.Menu, scene.Menu?.Version, scene.Move is null ? "" : scene.Move + string.Join(',', scene.Hand.Select(h => h.Species)) + '>' + string.Join(',', scene.Trades.Select(h => (h.Look, h.IsEgg))) + scene.TradeName),
            a => _fileWaits = Waits(() => File(a, scene)));

        if (slide is { } by) Slide(c, info, page, scene, by);
        var whole = c.TotalMatrix;
        c.Save();
        page.Enter(c);
        var art = new ChipArt(c, page);
        Live(c, info, page, art, scene, beat, whole, slide is not null);
        if (Pressed?.Invoke() is { } pressed) Press(art, pressed);
        c.Restore();
    }

    /// <summary>The place under the finger, lit until it lifts.</summary>
    private void Press(ChipArt a, SKPoint device)
    {
        var lit = a.T.OnLight.WithAlpha(64);
        if (HitAt(device) is { } hit) a.Slab(hit.Left, hit.Right, hit.Top, hit.Bottom, lit);
        else if (a.Page.SlotAt(a.Page.ToArt(device)) is >= 0 and var slot)
        {
            var cell = a.Page.Cell(slot);
            a.Slab(cell.X + 7, cell.X + 47, cell.Y - 1, cell.Y + 41, lit);
        }
    }

    // ── The box as it slides ───────────────────────────────────────────────

    /// <summary>A box kept as a picture while it slides.</summary>
    private sealed class SlidBox
    {
        public readonly ChipLayer Layer = new();
        public object? Key;
        public bool Waits;
    }

    private readonly List<SlidBox> _slid = [];

    /// <summary>The page goes: its pictures too.</summary>
    internal void Free()
    {
        EndBirth();
        foreach (var box in _slid) box.Layer.Free();
        _slid.Clear();
    }

    /// <summary>The open box and the one beside it, moved along together within the box's edges.</summary>
    private void Slide(SKCanvas c, SKImageInfo info, ChipPage page, BankScene s, ChipSlide slide)
    {
        c.Save();
        c.Save();
        // From the page's units to its pixels, wherever the page begins on the canvas.
        c.ResetMatrix();
        page.Enter(c);
        var toScreen = c.TotalMatrix;
        c.Restore();
        using (var inside = new SKPath())
        {
            // Under the title's foot, down to the box's last row.
            const float top = ChipPage.Top + 1, foot = ChipPage.Bottom + 1;
            if (PixelArt.On)
                for (var y = top; y < foot; y++)
                {
                    var x = ChipArt.Round(page.L(y));
                    inside.AddRect(new SKRect(x, y, x + ChipPage.BoxWidth + 1, y + 1));
                }
            else inside.AddPoly([new(page.L(top), top), new(page.R(top) + 1, top), new(page.R(foot) + 1, foot), new(page.L(foot), foot)]);
            inside.Transform(toScreen);
            c.ClipPath(inside, SKClipOperation.Intersect, !PixelArt.On);
        }
        c.Clear(ChipTone.Current.Panel);
        var area = new SKRectI((int)MathF.Floor((page.L(ChipPage.Bottom) - 2) * page.Unit), (int)MathF.Floor((ChipPage.Top + page.Spare) * page.Unit),
            (int)MathF.Ceiling((page.R(ChipPage.Top) + 3) * page.Unit), (int)MathF.Ceiling((ChipPage.Bottom + 2 + page.Spare) * page.Unit));
        var by = MathF.Round(slide.By);
        One(new ChipBeside(s.Box, s.Slots, s.Hand.Count > 0 ? [] : s.Marked, s.Lifted), by);
        for (var i = 0; i < slide.Beside.Count; i++)
            One(slide.Beside[i], by - MathF.Sign(by) * (i + 1) * Span(slide.Upright));
        c.Restore();

        void One(ChipBeside box, float at)
        {
            var wall = BankBoxArt.Art(box.Box, Redraw);
            var tone = BankBoxArt.Tone(box.Box);
            var key = (box.Box, wall?.Art, tone, BoxBackground.Style, s.Selecting, string.Join(',', box.Marked), string.Join(',', box.Lifted),
                string.Join(';', box.Slots.Select(m => m is null ? "" : $"{m.Look.CacheKey} {m.IsEgg} {m.HasItem}")));
            if (_slid.Find(x => Equals(x.Key, key)) is not { } kept)
            {
                // The one longest unused goes: three are enough to go either way.
                if (_slid.Count < 3) kept = new SlidBox();
                else { kept = _slid[0]; _slid.RemoveAt(0); }
                kept.Key = key;
            }
            else _slid.Remove(kept);
            _slid.Add(kept);
            c.Save();
            // Along the box's lean when it goes up or down.
            if (slide.Upright) c.Translate(MathF.Round(-at / 3), at);
            else c.Translate(at, 0);
            kept.Layer.Draw(c, info, page, area, key, a => kept.Waits = Waits(() =>
            {
                Wallpaper(a, wall, tone, page.L, ChipPage.BoxWidth, ChipPage.Top, ChipPage.Bottom);
                if (box.Marked.Count > 0) Rings(a, box.Marked);
                Crew(a, box.Slots, box.Lifted, s.Selecting ? box.Marked : null, -1);
            }));
            c.Restore();
        }
    }

    /// <summary>The page, the box and its legs, the keys.</summary>
    private void Ground(SKCanvas c, SKImageInfo info, ChipPage page, BankScene scene)
    {
        var full = new SKRectI(0, 0, info.Width, info.Height);
        var wall = BankBoxArt.Art(scene.Box, Redraw);
        var tone = BankBoxArt.Tone(scene.Box);
        var (battery, low) = BatteryNow();
        _base.Draw(c, info, page, full, (scene.Box, scene.Title, scene.Under, scene.Locked, scene.Boxes, wall?.Art, tone, BoxBackground.Style,
            (scene.Total, scene.Items, scene.Tool, scene.Zone, scene.ZoneAt), (string.Join('|', scene.Keys.Select(k => k.Key + k.Text)), scene.Left, battery, low, scene.Move?.From, scene.Query, scene.Legs)),
            a => Base(a, scene, wall, tone, battery, low));
    }

    private static object? PickerKey(BankMonCard.Picker? p) =>
        p is null ? null : (p.Cursor, p.Shiny, p.Female, p.HasFemale, p.Focused, p.Games.Count, (p.InUse?.Key, p.InUseShiny, p.InUseFemale));

    private static object? StageLook(BankScene scene)
    {
        if (scene.Shown is not { } shown) return null;
        var (game, look) = BankMonCard.Wears(shown, shown.Summary?.Look ?? shown.Entry.Info.Look, scene.Tab == BankMonCard.SpritesTab ? scene.Picker : null);
        return (game?.Key, look, BankSpriteChoices.Of(shown.Entry.Id));
    }

    private static long _batteryAt = -60000;
    private static (double Level, bool Low) _battery = (1, false);

    internal static (double Level, bool Low) BatteryNow()
    {
        if (Environment.TickCount64 - _batteryAt > 60000)
        {
            var (level, charging) = BatteryGauge.Read();
            _battery = (Math.Round(level, 2), level <= 0.15 && !charging);
            _batteryAt = Environment.TickCount64;
        }
        return _battery;
    }

    // ── What rarely changes: the page, the box, its teeth and legs ─────────

    private const float Rim = 4;

    private void Base(ChipArt a, BankScene s, (SKBitmap Art, SKColor Average)? wall, SKColor tone, double battery, bool low)
    {
        var (page, t) = (a.Page, a.T);
        a.Ground();
        Legs(a, s.Legs ?? Tools, s.Tool, s.Zone == BankZone.Tools ? s.ZoneAt : -1);
        const float top = ChipPage.Top, bottom = ChipPage.Bottom;
        SKPoint At(float x, float y) => new(x, y);
        // The shadow on the page, then the body.
        SKPoint[] body = [At(page.L(top) - Rim, top - Rim), At(page.R(top) + Rim, top - Rim), At(page.R(bottom) + Rim, bottom + Rim), At(page.L(bottom) - Rim, bottom + Rim)];
        a.Poly(PksmPaint.Mix(t.Page, t.Light ? t.Mid : t.Panel, 0.75f), [.. body.Select(p => At(p.X + 3, p.Y + 3))]);
        var title = Teeth(a, s);
        for (var r = 0; r < 5; r++)
        {
            // A pin per row.
            var y = top + 1 + 42 * r + 13;
            float E(float yy) => page.R(yy) + Rim;
            a.Poly(t.Mid, At(E(y) - 2, y), At(E(y) + 7, y), At(E(y + 23) + 7, y + 23), At(E(y + 26) + 4, y + 26), At(E(y + 26) - 2, y + 26));
            a.Poly(t.Lit, At(E(y) - 2, y), At(E(y) + 7, y), At(E(y + 1) + 7, y + 1), At(E(y + 1) - 2, y + 1));
            a.Poly(t.Plate, At(E(y + 21) - 2, y + 21), At(E(y + 21) + 7, y + 21), At(E(y + 23) + 7, y + 23), At(E(y + 26) + 4, y + 26), At(E(y + 26) - 2, y + 26));
        }
        a.Poly(t.Out, body);
        a.Poly(t.Lit, At(page.L(top) - Rim, top - Rim), At(page.R(top) + Rim, top - Rim), At(page.R(top) + Rim - 1, top - Rim + 1),
            At(page.L(top) - Rim + 1, top - Rim + 1), At(page.L(bottom) - Rim + 1, bottom + Rim), At(page.L(bottom) - Rim, bottom + Rim));
        Wallpaper(a, wall, tone, page.L, ChipPage.BoxWidth, top, bottom);
        TitlePlate(a, s, title);
        a.Key("L", page.L(top) + 18, top - 13);
        a.Key("R", page.R(top) + 2, top - 13);
        a.Hits.Add(new ChipHit("key:L", 0, page.L(top - 24), page.L(top - 24) + 28, top - 24, top - 2));
        a.Hits.Add(new ChipHit("key:R", 0, page.R(top - 24) - 14, page.R(top - 24) + 14, top - 24, top - 2));
        SectionTabs(a, 0, s.Total, s.Items);
        a.Legend(s.Keys, s.Left, battery, low);
    }

    /// <summary>A box's wallpaper leaning inside its edges, in its own colours or the player's box style.</summary>
    internal static void Wallpaper(ChipArt a, (SKBitmap Art, SKColor Average)? wall, SKColor tone, Func<float, float> left, float width, float top, float bottom, float slope = 1f / 3)
    {
        var height = bottom - top;
        var u = a.Page.Unit;
        // The picture upright first (whole pixels), then each of its rows set along the lean.
        var (w, h) = ((int)MathF.Ceiling((width + 2) * u), (int)MathF.Ceiling((height + 1) * u));
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        if (surface is null) return;
        var well = new SKRect(0, 0, w, h);
        if (wall is { } art) StoragePaint.Wallpaper(surface.Canvas, well, SpriteImages.Of(art.Art), art.Average, BoxBackground.Style, u, rounded: false);
        else surface.Canvas.Clear(StoragePaint.BoxTint(tone));
        using var image = surface.Snapshot();
        var c = a.Canvas;
        if (PixelArt.On)
        {
            for (var y = top; y <= bottom; y++)
            {
                var x = ChipArt.Round(left(y));
                var from = SKRect.Create(0, (y - top) * u, (width + 1) * u, u);
                c.DrawImage(image, from, SKRect.Create(x, y, width + 1, 1), ChipArt.Nearest, null);
            }
            return;
        }
        c.Save();
        using (var edge = new SKPath())
        {
            edge.MoveTo(left(top), top);
            edge.LineTo(left(top) + width + 1, top);
            edge.LineTo(left(bottom) + width + 1, bottom + 1);
            edge.LineTo(left(bottom), bottom + 1);
            edge.Close();
            c.ClipPath(edge, SKClipOperation.Intersect, true);
        }
        c.Translate(left(top), top);
        c.Skew(-slope, 0);
        c.DrawImage(image, SKRect.Create(0, 0, w / u, h / u), ChipArt.Soft);
        c.Restore();
    }

    /// <summary>Every box as a tooth, as tall as it is full; the open one's place is its title. Returns where the title stands.</summary>
    private static (float Left, float Right) Teeth(ChipArt a, BankScene s)
    {
        var page = a.Page;
        var (n, here) = (s.Boxes.Count, s.Box);
        var number = ChipArt.Measure($"{here + 1:00}", 24);
        var wide = s.Query is { } query ? Math.Clamp(28 + ChipArt.Measure(query.Text) + 20, 104, 148)
            : Math.Clamp(11 + number + 6 + MathF.Max(ChipArt.Measure(s.Title) + (s.Locked ? 18 : 0), ChipArt.Measure(s.Under)) + 16, 104, 148);
        var room = ChipPage.BoxWidth - 24 - 14 - wide;
        var pitch = n > 1 ? Math.Clamp(MathF.Floor(room / (n - 1)), 3, 4) : 4;
        // More boxes than fit: the ones around the open one.
        var fit = Math.Max(1, (int)(room / pitch));
        var first = Math.Clamp(here - fit / 2, 0, Math.Max(0, n - 1 - fit));
        var last = Math.Min(n - 1, first + fit);
        var x = page.L(ChipPage.Top) + 24;
        const float foot = ChipPage.Top - Rim;
        var title = (x, x + wide);
        for (var i = first; i <= last; i++)
        {
            if (i == here) { title = (x, x + wide); x += wide + 1; continue; }
            var origin = s.Move?.From == i;
            var box = s.Boxes[i];
            var head = foot - 5 - ChipArt.Round(13f * box.Count / IBankService.SlotsPerBox) - (origin ? 4 : 0);
            float Lean(float y) => (ChipPage.Top - y) / 3;
            a.Poly(origin ? a.T.On : box is { Count: > 0, Dim: false } ? box.Tone : PksmPaint.Mix(a.T.Page, a.T.Mid, 0.9f),
                new(x + Lean(head), head), new(x + 1 + Lean(head), head), new(x + 1 + Lean(foot), foot), new(x + Lean(foot), foot));
            a.Hits.Add(new ChipHit("tooth", i, x + Lean(foot - 20), x + pitch + Lean(foot - 20), foot - 20, foot));
            x += pitch;
        }
        return title;
    }

    private static void TitlePlate(ChipArt a, BankScene s, (float Left, float Right) at)
    {
        var t = a.T;
        const float y1 = ChipPage.Top, foot = y1 - Rim, y0 = foot - 29;
        var (x0, x1) = at;
        float Lean(float y) => (foot - y) / 3;
        a.Poly(t.Out, new(x0 + Lean(y0) - 1, y0), new(x1 + Lean(y0) - 6, y0), new(x1 + Lean(y0 + 6), y0 + 6), new(x1, foot), new(x1 + 6, y1), new(x0 - 6, y1), new(x0, foot));
        if (t.Light) a.Poly(t.Panel, new(x0 + Lean(y0) + 1, y0 + 1), new(x1 + Lean(y0) - 7, y0 + 1), new(x1 + Lean(y0 + 7) - 1, y0 + 7), new(x1 - 1, foot), new(x0 + 2, foot));
        a.Poly(t.Light ? t.Lit : t.Ink, new(x0 + Lean(y0) - 1, y0), new(x1 + Lean(y0) - 6, y0), new(x1 + Lean(y0) - 6, y0 + 1), new(x0 + Lean(y0), y0 + 1), new(x0 + 1, foot), new(x0, foot));
        a.Hits.Add(new ChipHit("title", 0, x0 + Lean(y0), x1 + Lean(y0), y0, y1));
        if (s.Query is { } query)
        {
            a.Icon("search", x0 + 12, y0 + 7, t.Ink);
            a.Text(ChipArt.Fit(query.Text, x1 - x0 - 38), x0 + 33, y0 + 10, query.Text == "Search" ? t.Soft : t.Ink);
            a.Text($"{query.Found} found", x0 + 30, y0 + 23, t.Soft);
            return;
        }
        var number = $"{s.Box + 1:00}";
        a.Text(number, x0 + 11, y0 + 16, size: 24);
        var x = x0 + 11 + ChipArt.Measure(number, 24) + 6;
        a.Text(ChipArt.Fit(s.Title, x1 - x - (s.Locked ? 18 : 2)), x, y0 + 10);
        a.Text(ChipArt.Fit(s.Under, x1 - x), x - 3, y0 + 23, t.Soft);
        if (s.Locked) a.Icon("padlock", x1 - 13, y0 + 3, t.Soft);
    }

    internal static void Legs(ChipArt a, IReadOnlyList<ChipLeg> legs, int on = -1, int cursor = -1, bool off = false)
    {
        var (page, t) = (a.Page, a.T);
        const float y0 = ChipPage.Bottom + Rim, y1 = 326;
        var next = page.L(y0) + 1;
        for (var i = 0; i < legs.Count; i++)
        {
            var x = next;
            var w = MathF.Max(59, ChipArt.Round(ChipArt.Measure(legs[i].Text)) + 16);
            next += w + 5;
            float K(float y) => (y0 - y) / 3;
            var lit = i == on && !off;
            a.Poly(t.Out, new(x - 1, y0), new(x + w + 2, y0), new(x + w + 2 + K(y1 - 6), y1 - 6), new(x + w - 5 + K(y1 + 1), y1 + 2), new(x - 1 + K(y1 + 1), y1 + 2));
            a.Poly(lit ? t.On : t.Plate, new(x, y0), new(x + w, y0), new(x + w + K(y1 - 7), y1 - 7), new(x + w - 7 + K(y1), y1), new(x + K(y1), y1));
            a.Poly(lit ? t.OnDark : PksmPaint.Mix(t.Plate, t.Light ? t.Mid : t.Panel, 0.5f), new(x + K(y1 - 4), y1 - 4), new(x + w - 3 + K(y1 - 4), y1 - 4), new(x + w - 7 + K(y1), y1), new(x + K(y1), y1));
            a.Poly(lit ? t.OnLight : t.Mid, new(x + w - 1, y0), new(x + w + 1, y0), new(x + w + 1 + K(y1 - 7), y1 - 7), new(x + w - 1 + K(y1 - 7), y1 - 7));
            var key = legs[i].Art.StartsWith("key:", StringComparison.Ordinal);
            if (key) a.Key(legs[i].Art[4..], x + w / 2 - 3, y0 + 13, off ? t.Mid : lit ? t.OnInk : t.Keys);
            else a.Icon(legs[i].Art, x + w / 2 - 11, y0 + 5, off ? t.Mid : lit ? t.OnInk : t.Soft);
            a.Text(legs[i].Text, x + w / 2 - 7, y0 + 29, off ? t.Mid : lit ? t.OnInk : t.Ink, align: SKTextAlign.Center);
            a.Hits.Add(new ChipHit(key ? legs[i].Art : "tool", i, x, x + w, y0, y1));
            if (i == cursor) a.Corners(x + (y0 - (y0 + y1) / 2) / 3 - 2, x + w + 2 + (y0 - (y0 + y1) / 2) / 3, y0 + 2, y1 + 1);
        }
    }

    /// <summary>The Bank's three halls down the left edge.</summary>
    internal static void SectionTabs(ChipArt a, int here, int pokemon, int items)
    {
        var (page, t) = (a.Page, a.T);
        a.Text("Bank", 12, 26, size: 24);
        for (var i = 0; i < Sections.Length; i++)
        {
            var y = 62f + i * 24;
            var on = i == here;
            var right = page.L(y) - 8 - (on ? 0 : 5);
            a.Poly(on ? t.On : t.Plate, new(0, y), new(right, y), new(right - 7, y + 21), new(0, y + 21));
            a.Poly(on ? t.OnDark : PksmPaint.Mix(t.Plate, t.Light ? t.Mid : t.Panel, 0.5f), new(0, y + 17), new(right - 5.7f, y + 17), new(right - 7, y + 21), new(0, y + 21));
            a.Rect(0, y, right, y + 1, on ? t.OnLight : t.Lit);
            a.Text(Sections[i], 6, y + 10, on ? t.OnInk : t.Ink);
            var count = i switch { 0 => pokemon, 1 => items, _ => -1 };
            if (count >= 0) a.Text(count.ToString(System.Globalization.CultureInfo.InvariantCulture), 6 + ChipArt.Measure(Sections[i]) + 4, y + 10, on ? t.OnInk : t.Soft);
            a.Hits.Add(new ChipHit("section", i, 0, right, y, y + 22));
        }
    }

    // ── What moves: the Pokémon of the box, the cursor, what is in hand ─────

    private static readonly int[] Breath = [0, 0, 1, 2, 2, 2, 1, 0];
    private static readonly int[] Hop = [0, 3, 4, 3, 0, 0, 0, 0];

    private void Live(SKCanvas c, SKImageInfo info, ChipPage page, ChipArt a, BankScene s, int beat, SKMatrix whole, bool sliding = false)
    {
        var t = a.T;
        var inBox = s.Zone == BankZone.Box;
        Link(a, s.Cursor / 6);
        // While the box slides its marks go with it; where the hand would land stays put.
        var ring = s.Hand.Count > 0 ? s.Landing : sliding ? [] : s.Marked;
        if (ring.Count > 0)
        {
            c.Save();
            c.SetMatrix(whole);
            var area = new SKRectI((int)(page.L(ChipPage.Bottom) * page.Unit) - 40, (int)((ChipPage.Top - 6 + page.Spare) * page.Unit),
                (int)(page.R(ChipPage.Top) * page.Unit) + 40, (int)((ChipPage.Bottom + 6 + page.Spare) * page.Unit));
            _rings.Draw(c, info, page, area, string.Join(',', ring), r => Rings(r, ring));
            c.Restore();
        }
        var alone = inBox && s.Hand.Count == 0;
        if (!sliding) Crew(a, s.Slots, s.Lifted, s.Selecting ? s.Marked : null, alone ? s.Cursor : -1);
        if (inBox)
        {
            var cell = page.Cell(s.Cursor);
            var g = Breath[beat & 7] - (ring.Contains(s.Cursor) ? 7 : 0);
            a.Corners(cell.X - 2 - g, cell.X + 41 + g, cell.Y - 3 - g, cell.Y + 43 + g);
            if (alone && !sliding && s.Slots[s.Cursor] is { } under) Mon(a, under, cell, Hop[beat & 7]);
        }
        else if (s.Zone == BankZone.Sections)
        {
            var y = 62f + s.ZoneAt * 24;
            a.Corners(3, page.L(y) - 14 - (s.ZoneAt == 0 ? 0 : 5), y - 2, y + 22, 7);
        }
        if (!sliding && s.TradesTo.Any(to => to >= 0))
        {
            // Whoever makes room, faint, where the hand left a place for it.
            using var faint = new SKPaint { Color = SKColors.White.WithAlpha(120) };
            c.SaveLayer(Room(page), faint);
            for (var j = 0; j < s.Trades.Count; j++)
                if (s.TradesTo[j] >= 0) Mon(a, s.Trades[j], page.Cell(s.TradesTo[j]), 0);
            c.Restore();
        }
        for (var j = 0; j < s.Hand.Count && j < s.Landing.Count; j++)
        {
            // Each one hangs over the place it will take.
            var lift = 14 + 1.5f * MathF.Sin((beat + j * 1.3f) * MathF.PI / 4);
            Mon(a, s.Hand[j], page.Cell(s.Landing[j]), ChipArt.Round(lift));
        }
        // No room for the whole hand here: it waits over the cursor, fanned out.
        if (s.Landing.Count == 0)
            for (var j = Math.Min(3, s.Hand.Count) - 1; j >= 0; j--)
            {
                var cell = page.Cell(s.Cursor);
                Mon(a, s.Hand[j], new(cell.X + (j - (Math.Min(3, s.Hand.Count) - 1) / 2f) * 14, cell.Y), 14);
            }
    }

    /// <summary>The box and what stands out of it: all a fade over its Pokémon needs, not the whole screen.</summary>
    private static SKRect Room(ChipPage page) => new(page.L(ChipPage.Bottom) - 12, ChipPage.Top - 16, page.R(ChipPage.Top) + 12, ChipPage.Bottom + 8);

    /// <summary>The Pokémon of a box, but the ones in hand and the one at <paramref name="but"/>;
    /// with <paramref name="lit"/> set (selecting), whoever is not in it steps back.</summary>
    private void Crew(ChipArt a, IReadOnlyList<SlotSummary?> slots, IReadOnlyList<int> lifted, IReadOnlyList<int>? lit, int but)
    {
        void Some(bool marked)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i] is not { } mon || i == but || lifted.Contains(i) || lit is not null && lit.Contains(i) != marked) continue;
                Mon(a, mon, a.Page.Cell(i), 0);
            }
        }
        if (lit is not null)
        {
            using var back = new SKPaint { Color = SKColors.White.WithAlpha(120) };
            a.Canvas.SaveLayer(Room(a.Page), back);
            Some(false);
            a.Canvas.Restore();
        }
        Some(true);
    }

    /// <summary>The cursor's row, lit: its pin reaches out of the box and its edge runs into the Pokémon's file.</summary>
    private static void Link(ChipArt a, int row)
    {
        var (page, t) = (a.Page, a.T);
        var y = ChipPage.Top + 1 + 42 * row + 13;
        float L(float yy) => page.R(yy) + 2;
        float R(float yy) => page.R(yy) + 16;
        var (top, end) = (MathF.Min(y, 220), MathF.Max(y + 26, 222));
        a.Poly(t.On, new(L(y), y), new(R(y), y), new(R(y + 26), y + 26), new(L(y + 26), y + 26));
        a.Poly(t.On, new(R(top) - 3, top), new(R(top), top), new(R(end), end), new(R(end) - 3, end));
        a.Poly(t.OnLight, new(L(y), y), new(R(y), y), new(R(y + 1), y + 1), new(L(y + 1), y + 1));
        a.Poly(t.OnDark, new(L(y + 23), y + 23), new(R(y + 23) - 4, y + 23), new(R(y + 26) - 4, y + 26), new(L(y + 26), y + 26));
    }

    /// <summary>The marked cells (or the ones the hand will take) as one shape: neighbours join, a white line between two dark ones.</summary>
    private static void Rings(ChipArt a, IReadOnlyList<int> slots)
    {
        var page = a.Page;
        if (!PixelArt.On)
        {
            using var shape = new SKPath();
            foreach (var slot in slots)
            {
                var at = page.Cell(slot);
                using var one = new SKPath();
                float K(float y) => (at.Y + 20 - y) / 3;
                one.MoveTo(at.X + K(at.Y - 1), at.Y - 1);
                one.LineTo(at.X + 41.2f + K(at.Y - 1), at.Y - 1);
                one.LineTo(at.X + 41.2f + K(at.Y + 41.2f), at.Y + 41.2f);
                one.LineTo(at.X + K(at.Y + 41.2f), at.Y + 41.2f);
                one.Close();
                shape.AddPath(one);
            }
            using var joined = new SKPath();
            if (!shape.Simplify(joined)) joined.AddPath(shape);
            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(70) };
            a.Canvas.DrawPath(joined, paint);
            paint.Style = SKPaintStyle.Stroke;
            (paint.Color, paint.StrokeWidth) = (ChipArt.Edge, 3);
            a.Canvas.DrawPath(joined, paint);
            (paint.Color, paint.StrokeWidth) = (SKColors.White, 1);
            a.Canvas.DrawPath(joined, paint);
            return;
        }
        var x0 = (int)page.L(ChipPage.Bottom) - 4;
        var (w, h) = ((int)(ChipPage.BoxWidth + 80 + 16), (int)(ChipPage.Bottom - ChipPage.Top) + 8);
        const int y0 = (int)ChipPage.Top - 4;
        var mask = new byte[w * h];
        foreach (var slot in slots)
        {
            var at = page.Cell(slot);
            for (var y = (int)at.Y - 1; y <= (int)at.Y + 41; y++)
            {
                var left = (int)ChipArt.Round(at.X + (at.Y + 20 - y) / 3) - x0;
                for (var x = left; x <= left + 40; x++)
                    if (x >= 0 && x < w && y >= y0 && y - y0 < h) mask[(y - y0) * w + x] = 1;
            }
        }
        // How deep each point lies, up to four.
        for (var pass = (byte)1; pass < 4; pass++)
        {
            var next = (byte[])mask.Clone();
            for (var y = 1; y < h - 1; y++)
                for (var x = 1; x < w - 1; x++)
                {
                    if (mask[y * w + x] != pass) continue;
                    var inside = true;
                    for (var dy = -1; dy <= 1 && inside; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                            if (mask[(y + dy) * w + x + dx] < pass) { inside = false; break; }
                    if (inside) next[y * w + x] = (byte)(pass + 1);
                }
            mask = next;
        }
        using var bitmap = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var pixels = new SKColor[w * h];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = mask[i] switch { 0 => SKColors.Transparent, 2 => SKColors.White, 4 => SKColors.White.WithAlpha(70), _ => ChipArt.Edge };
        bitmap.Pixels = pixels;
        using var image = SKImage.FromBitmap(bitmap);
        a.Canvas.DrawImage(image, SKRect.Create(x0, y0, w, h), ChipArt.Nearest);
    }

    /// <summary>A Pokémon of the box in its cell, <paramref name="lift"/> art pixels up.</summary>
    private void Mon(ChipArt a, SlotSummary mon, SKPoint cell, float lift)
    {
        _missing |= !Icon(a, mon.Look, mon.Nickname, mon.IsEgg, cell.X + 20, cell.Y + 39 - lift, 4, sprites, Redraw);
        if (mon.IsShiny) Star(a, cell.X + 30, cell.Y + 3 - lift);
        if (mon.HasItem)
        {
            var side = 10f;
            BoxGridRenderer.DrawHeldItemBadge(a.Canvas, SKRect.Create(cell.X + 26 - side, cell.Y + 40 - lift - side, side * 2, side));
        }
    }

    /// <summary>The small gold star of a shiny.</summary>
    internal static void Star(ChipArt a, float x, float y)
    {
        var gold = new SKColor(255, 208, 74);
        var edge = new SKColor(10, 14, 30);
        foreach (var (dx, dy) in ((int, int)[])[(2, -1), (-1, 2), (5, 2), (0, 5), (4, 5)]) a.Rect(ChipArt.Round(x) + dx, ChipArt.Round(y) + dy, ChipArt.Round(x) + dx + 1, ChipArt.Round(y) + dy + 1, edge);
        string[] rows = ["..#..", "..#..", "#####", ".###.", ".#.#."];
        for (var dy = 0; dy < 5; dy++)
            for (var dx = 0; dx < 5; dx++)
                if (rows[dy][dx] == '#') a.Rect(ChipArt.Round(x) + dx, ChipArt.Round(y) + dy, ChipArt.Round(x) + dx + 1, ChipArt.Round(y) + dy + 1, gold);
    }

    /// <summary>
    /// A Pokémon's box icon, <paramref name="step"/> screen pixels to one of its own, its cell's foot
    /// at (cx, bottom): the Showdown icon, a shiny in PKHeX's shiny art at the same size, PKHeX's
    /// art for eggs and forms without an icon. <paramref name="shade"/> turns it to a shape.
    /// False while its picture is on its way.
    /// </summary>
    internal static bool Icon(ChipArt a, SpriteLook look, string? name, bool egg, float cx, float bottom, float step, ISpriteService sprites, Action redraw, SKPaint? shade = null)
    {
        var k = step / 3f;
        if (!egg)
        {
            if (!sprites.TryGetShowdownIcon(look, redraw, out var sheet, out var cell)) return false;
            if (sheet is not null)
            {
                if (look.Shiny)
                {
                    if (!sprites.TryGetShinySprite(look, redraw, out var shiny)) return false;
                    if (shiny is not null)
                    {
                        var drawn = BoxGridRenderer.FootprintOf(sheet, cell);
                        var from = ChipArt.Bounds(shiny);
                        var fit = MathF.Min(drawn.Width / (float)from.Width, drawn.Height / (float)from.Height) * k;
                        var mid = cx + (drawn.MidX - cell.MidX) * k;
                        var foot = bottom - (cell.Bottom - drawn.Bottom) * k;
                        a.Canvas.DrawImage(SpriteImages.Of(shiny), SKRect.Create(from.Left, from.Top, from.Width, from.Height),
                            SKRect.Create(mid - from.Width * fit / 2, foot - from.Height * fit, from.Width * fit, from.Height * fit), ChipArt.Nearest, shade);
                        return true;
                    }
                }
                a.Picture(SpriteImages.Of(sheet), cell, cx, bottom, step, standing: true, shade);
                return true;
            }
        }
        else if (EggSprite.Get() is { } shell)
        {
            // What is inside stays unseen, as in the games' boxes.
            a.Picture(shell, new SKRectI(0, 0, shell.Width, shell.Height), cx, bottom, step, standing: true, shade);
            return true;
        }
        if (sprites.GetSprite(look) is not { } plain)
        {
            sprites.Warm(look, redraw);
            return false;
        }
        var bounds = ChipArt.Bounds(plain);
        var room = 28 * k;
        var size = MathF.Min(room / bounds.Width, room / bounds.Height);
        a.Canvas.DrawImage(SpriteImages.Of(plain), SKRect.Create(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
            SKRect.Create(cx - bounds.Width * size / 2, bottom - 2 * k - bounds.Height * size, bounds.Width * size, bounds.Height * size), ChipArt.Nearest, shade);
        return true;
    }

    // ── The Pokémon, before its types' colours ─────────────────────────────

    private const int Feet = 206;

    private void Stage(ChipArt a, BankScene s, float? cry)
    {
        var (page, t) = (a.Page, a.T);
        var roar = new Roar(cry);
        var egg = s.Shown?.Summary?.IsEgg == true;
        IReadOnlyList<int> types = s.Shown?.Summary is { IsEgg: false } summary ? summary.Types : [];
        ChipBeams.Paint(a, page.Window, 226, [.. types.Select(x => InfoKit.TypeColor(x).ToSKColor())], roar);
        // The window's edge, soft.
        var top = -page.Spare;
        a.Poly(t.Soft, new(page.Window(top), top), new(page.Window(top) + 3, top), new(page.Window(226) + 3, 226), new(page.Window(226), 226));
        if (s.Shown is { } shown)
        {
            if (egg) EggSprite.Draw(a.Canvas, SKRect.Create(HeroX(page) - 48, Feet - 4 - 112, 96, 112));
            else Hero(a, shown, s, roar);
        }
        if (s.HasCry) Bubble(a, roar);
    }

    private static float HeroX(ChipPage page) => 535 + page.Extra * 0.675f;

    /// <summary>Its picture here, or null while it is on its way.</summary>
    private SKBitmap? HeroArt(BankMonCard.Shown shown, BankScene s, out SpriteLook wears)
    {
        var look = shown.Summary?.Look ?? shown.Entry.Info.Look;
        (var game, wears) = BankMonCard.Wears(shown, look, s.Tab == BankMonCard.SpritesTab ? s.Picker : null);
        SKBitmap? sprite = null;
        if (game is not null && !sprites.TryGetVersionSprite(game, wears, Redraw, out sprite)) return null;
        if (sprite is not null) return sprite;
        if (!sprites.TryGetShowdownFront(look, Redraw, out sprite)) return null;
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) sprites.Warm(look, Redraw);
        return sprite;
    }

    private void Hero(ChipArt a, BankMonCard.Shown shown, BankScene s, Roar roar)
    {
        if (HeroArt(shown, s, out var wears) is not { } sprite) { _missing = true; return; }
        var from = ChipArt.Bounds(sprite);
        var step = Step(from, a.Page);
        var near = Math.Clamp(760f / from.Width, step * 7.4f / 6, step * 1.5f);
        var z = roar.Near;
        var size = step + (near - step) * z;
        var dy = 26 * z * (size - step) / 3 * 0.5f;
        var dx = (near > 8.5f ? -12 : 6) * z + roar.Shake * 1.5f;
        a.Picture(SpriteImages.Of(sprite), from, HeroX(a.Page) + dx, Feet + dy, size, standing: true);
        if (wears.Shiny && roar.Quiet) Star(a, HeroX(a.Page) + from.Width * step / 6 + 4, MathF.Max(48, Feet - from.Height * step / 3 + 4));
    }

    /// <summary>Six screen pixels to one of a sprite's own, less for a large one; a modern game's model is fitted.</summary>
    internal static float Step(SKRectI sprite, ChipPage page)
    {
        var fit = MathF.Min((page.Width - page.Window(170) - 6) * 3 / sprite.Width, 186 * 3f / sprite.Height);
        return sprite.Width > 180 || sprite.Height > 180 ? MathF.Min(fit, 6) * 0.92f : Math.Clamp(MathF.Floor(fit), 2, 6);
    }

    /// <summary>
    /// The cry's button: a speech balloon off the Pokémon, the stick's key in it and the artist's
    /// sound mark, which comes out stroke by stroke while it cries.
    /// </summary>
    private static void Bubble(ChipArt a, Roar roar)
    {
        var t = a.T;
        var v = roar.Volume;
        var jolt = roar.Shake == 0 ? 0 : MathF.Sign(roar.Shake) * ChipArt.Round(v * 2);
        var right = a.Page.Extra;
        var (y0, y1) = (9 - ChipArt.Round(v * 2), 37 + jolt);
        var x0 = 566 + right - ChipArt.Round(v * 4);
        var paper = t.Light ? t.On : t.Ink;
        var ink = t.Light ? t.OnInk : PksmPaint.Mix(t.Out, t.Plate, 0.4f);
        foreach (var (g, color) in ((float, SKColor)[])[(2, t.Out), (0, paper)])
            a.Poly(color, new(x0 + 9 - g, y0 - g), new(636 + right + g, y0 - g), new(627 + right + g, y1 + g), new(596 + right + g * 1.6f, y1 + g),
                new(583 + right - g * 0.4f, y1 + 13 + g * 1.8f), new(584 + right - g, y1 + g), new(x0 - g, y1 + g));
        a.Poly(PksmPaint.Mix(paper, t.Keys, 0.45f), new(x0 + 1, y1 - 4), new(628.3f + right, y1 - 4), new(627 + right, y1), new(x0, y1));
        a.StickKey(x0 + 22, 22, t.Light ? t.OnInk : t.Keys, t.Light ? t.On : t.Out);
        a.Hits.Add(new ChipHit("cry", 0, x0 + 9, 636 + right, y0, y1 + 8));
        if (ChipArt.IconImage("cry") is not { } mark) return;
        var strokes = roar.Quiet ? 3 : 1 + roar.Frame % 3;
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink, SKBlendMode.SrcIn) };
        // The mark's own pixels are six of its file's; four screen pixels each here.
        var part = SKRect.Create(CryMark.Left, CryMark.Top, CryMark.Width * strokes / 3f, CryMark.Height);
        const float k = 4f / 3f / 6f;
        a.Canvas.DrawImage(mark, part, SKRect.Create(603 + right, 22 - MathF.Round(CryMark.Height * k / 2), part.Width * k, part.Height * k), ChipArt.Nearest, tint);
    }

    private static SKRectI _cryMark;
    private static SKRectI CryMark
    {
        get
        {
            if (!_cryMark.IsEmpty) return _cryMark;
            using var bitmap = ChipArt.IconImage("cry") is { } image ? SKBitmap.FromImage(image) : null;
            return _cryMark = bitmap is null ? new SKRectI(0, 0, 96, 96) : StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height), 100);
        }
    }

    // ── The file ───────────────────────────────────────────────────────────

    private const float FileTop = 220, FileBottom = 330;

    private void File(ChipArt a, BankScene s)
    {
        if (s.Shown is { } shown) Names(a, shown);
        else if (s.Empty is { } empty) a.Text(empty, a.Page.Window(26) + 14, 26, a.T.Soft);
        if (s.Menu is { } menu) { menu.Paint(a); return; }
        Slab(a, FileTop, FileBottom);
        if (s.Move is { } move) { Moving(a, s, move); return; }
        Tabs(a, s.Tab);
        if (s.Shown is not { Summary: { } summary }) return;
        switch (s.Tab)
        {
            case 0: Info(a, s.Shown, summary); break;
            case 1: Stats(a, summary); break;
            case 2: Moves(a, summary); break;
            default: if (s.Picker is { } picker) Sprites(a, s.Shown, picker); break;
        }
    }

    /// <summary>The file's ground: dark, crossed by faint leaning shades, bright along its top.</summary>
    internal static void Slab(ChipArt a, float y0, float y1, bool cut = true)
    {
        var (page, t) = (a.Page, a.T);
        var right = page.Width + 1;
        if (cut) a.Poly(t.Panel, new(page.File(y0), y0), new(right, y0), new(right, y1), new(page.File(y1) + 8, y1), new(page.File(y1 - 8), y1 - 8));
        else a.Poly(t.Panel, new(page.File(y0), y0), new(right, y0), new(right, y1), new(page.File(y1), y1));
        var shade = PksmPaint.Mix(t.Panel, t.Plate, 0.55f);
        var shift = page.Extra * 0.35f;
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(0, y0, right, y1));
        foreach (var (x, w) in ((float, float)[])[(330, 90), (438, 14), (560, 60)])
            a.Slab(x + shift + (y1 - y0) / 3, x + shift + w + (y1 - y0) / 3, y0, y1, shade);
        a.Canvas.Restore();
        // The shades run past the cut corner: the page shows there again.
        a.Rect(page.File(y0), y0, right, y0 + 2, t.On);
    }

    private static void Tabs(ChipArt a, int on)
    {
        var (page, t) = (a.Page, a.T);
        const float y0 = FileTop;
        var x = 428 + page.Extra * 0.35f;
        // The right stick leafs through them.
        a.StickKey(x - 8, y0 - 11, t.Keys, t.Page, "RS");
        a.Hits.Add(new ChipHit("tabs", 0, x - 18, x, y0 - 20, y0));
        a.Poly(t.Panel, new(x, y0), new(x + 5, y0 - 15), new(page.Width + 1, y0 - 15), new(page.Width + 1, y0));
        for (var i = 0; i < BankMonCard.TabNames.Length; i++)
        {
            var lit = i == on;
            var h = lit ? 20f : 15f;
            var top = y0 - h;
            var k = h / 3;
            a.Poly(lit ? t.On : t.Plate, new(x, y0), new(x + k, top), new(x + 50 + k, top), new(x + 50, y0));
            a.Poly(lit ? t.OnLight : t.Lit, new(x + k, top), new(x + 50 + k, top), new(x + 50 + k, top + 1), new(x + k, top + 1));
            a.Text(BankMonCard.TabNames[i], x + 28, y0 - h / 2 - 0.6f, lit ? t.OnInk : t.Soft, align: SKTextAlign.Center);
            a.Hits.Add(new ChipHit("tab", i, x + k, x + 50 + k, top, y0));
            x += 52;
        }
        a.Rect(page.File(y0), y0, page.Width + 1, y0 + 2, t.On);
    }

    /// <param name="knows">While it is being created: which of its choices are told by now (null asks whether it is all done).</param>
    private void Names(ChipArt a, BankMonCard.Shown shown, Func<BirthChoice?, bool>? knows = null)
    {
        var (page, t) = (a.Page, a.T);
        var info = shown.Entry.Info;
        var s = shown.Summary;
        var egg = s?.IsEgg == true;
        var name = egg ? "Egg" : info.Nickname;
        a.Text(ChipArt.Fit(name, page.Width - page.R(170) - 44, 24), page.R(170) + 33, 170, size: 24);
        var level = (s?.Level ?? info.Level).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (knows?.Invoke(BirthChoice.Level) == false) return;
        a.Text("Lv.", page.R(199) + 34, 202);
        a.Text(level, page.R(199) + 54, 199, size: 24);
        if (s is not null && MonSummaryView.GenderSign(s) is { Sign: { } sign } gender)
            SymbolArt.Draw(a.Canvas, sign[0], ChipArt.Round(page.R(199) + 54 + ChipArt.Measure(level, 24)) + 10, level.Length > 2 ? 191 : 200, 16, gender.Ink);
        if (knows?.Invoke(null) == false) return;
        if (!egg && info.Species > 0)
        {
            var form = s?.FormName ?? "";
            var own = BankFilter.IsDefaultNamed(info.Nickname, shown.SpeciesName);
            var species = own ? form.Length > 0 ? $" {form}" : "" : form.Length > 0 ? $" {shown.SpeciesName} ({form})" : $" {shown.SpeciesName}";
            a.Text(ChipArt.Fit($"No. {info.Species:000}{species}", page.Width - page.R(20) - 44), page.R(20) + 34, 20);
            if (DexFacts.Default.Genus(info.Species) is { } genus) a.Text(genus, page.R(34) + 34, 34);
        }
        if (!egg && s is not null)
            for (var i = 0; i < s.Types.Count; i++) a.TypePlate(s.Types[i], page.R(46 + i * 18) + 32, 46 + i * 18);
        if (s?.Legal == false) a.Text("Illegal", page.R(92) + 32, 92, new SKColor(0xFF, 0x78, 0x78), shade: t.Out);
    }

    /// <summary>A slot of the file: a leaning socket for a picture, then its bar.</summary>
    internal static float Rail(ChipArt a, float x, float y, float w, float h = 24)
    {
        var t = a.T;
        a.Cut(x, x + w, y, y + h, 6, t.Plate);
        a.Slab(x, x + h + 4, y, y + h, t.Mid);
        a.Slab(x, x + w, y, y + 1, t.Lit);
        return x + h + 4;
    }

    private void Info(ChipArt a, BankMonCard.Shown shown, MonSummary s, Func<BirthChoice?, bool>? knows = null)
    {
        var (page, t) = (a.Page, a.T);
        bool Known(BirthChoice? choice) => knows?.Invoke(choice) != false;
        var y = FileTop + 9;
        var x = page.File(y) + 12;
        var game = BankMonCard.GameOf(shown.Entry.Info);
        var rails = new List<(string Text, Action<float, float> Picture, bool Told)>();
        if (s.HeldItem > 0 && s.HeldItemName is { } item)
            rails.Add((item, (cx, cy) => { if (ChipItems.Of(item, Redraw) is not { } art) _missing = true; else a.Picture(art.Image, art.Drawn, cx, cy, MathF.Min(3, 66f / MathF.Max(art.Drawn.Width, art.Drawn.Height)), false); }, Known(BirthChoice.Item)));
        rails.Add((s.BallName.Length > 0 ? s.BallName : "—", (cx, cy) =>
        {
            if (sprites.GetBall(s.Ball) is { } ball) a.Picture(SpriteImages.Of(ball), ChipArt.Bounds(ball), cx, cy, 3, false);
            else { _missing = true; sprites.WarmBall(s.Ball, Redraw); }
        }, Known(BirthChoice.Ball)));
        rails.Add((game, (cx, cy) =>
        {
            if (AutopilotArt.Game(shown.Entry.Info.SourceName, Redraw) is not { } art) { _missing = true; a.Icon("game", cx - 8, cy - 8, t.Soft); return; }
            a.Canvas.DrawImage(SpriteImages.Of(art), SKRect.Create(ChipArt.Round(cx - 11), ChipArt.Round(cy - 11), 22, 22), ChipArt.Soft);
        }, Known(BirthChoice.Ivs)));
        // As wide as their words ask, within the file.
        var room = page.Width - x - 8 - 4 * (rails.Count - 1);
        var asks = rails.Select(r => 28 + 3 + ChipArt.Measure(r.Text) + 14).ToArray();
        var over = MathF.Min(1, room / asks.Sum());
        for (var i = 0; i < rails.Count; i++)
        {
            var w = MathF.Floor(asks[i] * over);
            if (!rails[i].Told) { x += w + 4; continue; }
            var tx = Rail(a, x, y, w);
            rails[i].Picture(x + 10, y + 12);
            a.Text(ChipArt.Fit(rails[i].Text, w - 28 - 9), tx + 3, y + 13);
            x += w + 4;
        }
        y += 36;
        void Pair(string k1, string v1, string? k2, string? v2, BirthChoice first, BirthChoice second)
        {
            var left = page.File(y) + 14;
            if (Known(first))
            {
                a.Text(k1, left, y, t.Soft);
                a.Text(ChipArt.Fit(v1, 72), left + 44, y);
            }
            if (k2 is null || !Known(second)) return;
            a.Text(k2, left + 120, y, t.Soft);
            a.Text(ChipArt.Fit(v2 ?? "—", page.Width - left - 172), left + 164, y);
        }
        Pair("OT", s.OriginalTrainer, "ID No.", s.Met?.Ids.TidText ?? (s.TrainerId is { } id ? $"{id:00000}" : "—"), BirthChoice.Ivs, BirthChoice.Ivs);
        y += 14;
        if (s.NatureName is { } nature) Pair("Nature", nature, s.AbilityName is null ? null : "Ability", s.AbilityName, BirthChoice.Nature, BirthChoice.Ability);
        else if (s.AbilityName is { } ability) Pair("Ability", ability, null, null, BirthChoice.Ability, BirthChoice.Ability);
        else y -= 14;
        y += 16;
        if (!Known(null)) return;
        var (lines, version) = shown.Dex;
        for (var i = 0; i < lines.Count && y < FileBottom - 4; i++, y += 14)
        {
            a.Text(lines[i], page.File(y) + 14, y, t.Soft);
            if (i == lines.Count - 1) a.Text(version, page.Width - 10, y, PksmPaint.Mix(t.Mid, t.Lit, 0.6f), align: SKTextAlign.Right);
        }
    }

    private const int DexMaxLines = 3;

    /// <summary>
    /// One of a species' Pokédex entries, wrapped, and its game. Only entries that fit whole in
    /// three lines (the game's name included) are picked; a species whose entries are all longer
    /// shows its shortest, cut at the last line.
    /// </summary>
    public static (List<string> Lines, string Version) DexLines(int species, int pick, float width)
    {
        const float size = 12;
        var entries = DexFacts.Default.Entries(species);
        if (entries.Count == 0) return ([], "");
        var wrapped = entries.Select(fact =>
        {
            var lines = SummaryInk.Wrap(fact.Text, size, width);
            // The game's name rides the last line when there is room, else it takes its own.
            if (lines.Count == 0 || SummaryInk.Width(lines[^1], size) + SummaryInk.Width(fact.Version, size) + 12 > width) lines.Add("");
            return lines;
        }).ToList();
        var fitting = Enumerable.Range(0, entries.Count).Where(i => wrapped[i].Count <= DexMaxLines).ToList();
        if (fitting.Count > 0)
        {
            var chosen = fitting[pick % fitting.Count];
            return (wrapped[chosen], entries[chosen].Version);
        }
        var shortest = Enumerable.Range(0, entries.Count).MinBy(i => wrapped[i].Count);
        var cut = wrapped[shortest].Take(DexMaxLines).ToList();
        cut[^1] = SummaryInk.Fit(cut[^1] + " …", size, width - SummaryInk.Width(entries[shortest].Version, size) - 12);
        return (cut, entries[shortest].Version);
    }

    /// <summary>The width the Pokédex entry wraps to: the file's narrowest line.</summary>
    public static float DexWidth(ChipPage page) => page.Width - page.File(294) - 24;

    private static readonly string[] StatNames = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];

    private static void Stats(ChipArt a, MonSummary s)
    {
        if (s.Stats.Count < 6) return;
        var (page, t) = (a.Page, a.T);
        var y = FileTop + 13;
        a.Text($"Total {s.Stats.Take(6).Sum()}", page.File(y) + 16, y);
        var known = s.EVs.Count >= 6 && s.IVs.Count >= 6;
        var told = page.File(y) + 16 + ChipArt.Measure($"Total {s.Stats.Take(6).Sum()}") + 10;
        if (known && !s.ClassicTraining)
        {
            a.Stars(told, y - 5, IvRank.Stars(s.IVs));
            told += 54;
        }
        if (s.HiddenPowerType is { } hidden)
        {
            a.Text("Hidden", told, y, t.Soft);
            told = a.TypeTag(hidden, told + ChipArt.Measure("Hidden") + 5, y - 8) + 10;
        }
        var sums = $"EV {s.EVs.Take(6).Sum()} / 510";
        if (known && told + ChipArt.Measure($"IV {s.IvTotal}   {sums}") <= page.Width - 10) sums = $"IV {s.IvTotal}   {sums}";
        if (known) a.Text(s.ClassicTraining ? "DV / Exp" : sums, page.Width - 10, y, t.Soft, align: SKTextAlign.Right);
        const float foot = FileTop + 76, most = 36;
        var x = page.File(foot) + 20;
        var best = MathF.Max(1, s.Stats.Take(6).Max());
        var pitch = (page.Width - x - 4) / 6;
        for (var i = 0; i < 6; i++, x += pitch)
        {
            var h = MathF.Max(2, ChipArt.Round(most * s.Stats[i] / best));
            var top = foot - h;
            var (up, down) = (s.NatureUp == i && s.NatureUp != s.NatureDown, s.NatureDown == i && s.NatureUp != s.NatureDown);
            var (face, light, side) = up ? (t.On, t.OnLight, t.OnDark) : (t.Mid, t.Lit, t.Plate);
            void Bar(float x0, float x1, float ya, float yb, SKColor color) => a.Slab(x0 + (foot - ya) / 3, x1 + (foot - ya) / 3, ya, yb, color);
            Bar(x, x + 27, foot - most, foot, PksmPaint.Mix(t.Panel, t.Plate, 0.9f));
            Bar(x, x + 27, top, foot, face);
            Bar(x + 21, x + 27, top, foot, side);
            Bar(x, x + 27, top, top + 2, light);
            a.Text($"{s.Stats[i]}", x + 14 + h / 3, top - 8, align: SKTextAlign.Center);
            a.Text(StatNames[i], x + 12, foot + 9, up ? t.Ink : t.Soft, align: SKTextAlign.Center);
            if (known) a.Text($"{s.IVs[i]} / {s.EVs[i]}", x + 8, foot + 24, t.Soft, align: SKTextAlign.Center);
            if (!up && !down) continue;
            // The nature's arrow beside the foot of the beam.
            var (ax, ay) = (x + 36, foot - 8);
            for (var j = 0; j < 4; j++)
            {
                var row = ay + (up ? j : 3 - j);
                a.Rect(ax - j, row, ax + j + 1, row + 1, up ? t.Ink : t.Soft);
            }
        }
    }

    private static void Moves(ChipArt a, MonSummary s)
    {
        var (page, t) = (a.Page, a.T);
        for (var i = 0; i < 4; i++)
        {
            var y = FileTop + 11 + i / 2 * 48;
            var x = page.File(y) + 12;
            var pitch = (page.Width - page.File(FileTop + 11) - 10) / 2;
            x += i % 2 * pitch;
            var w = pitch - 6;
            a.Cut(x, x + w, y, y + 42, 8, t.Plate);
            if (i >= s.Moves.Count || s.Moves[i] is not { Id: > 0 } move) { a.Slab(x, x + w, y, y + 1, t.Mid); continue; }
            MoveHead(a, x, w, y, move.Type, null, $"PP {move.PP}/{move.MaxPP}");
            a.Text(ChipArt.Fit(move.Name, w - 14), x - 2, y + 31);
        }
    }

    /// <summary>A move's type band: its type's colour and name, power and PP on it.</summary>
    internal static void MoveHead(ChipArt a, float x, float w, float y, int type, string? middle, string right)
    {
        var color = InfoKit.TypeColor(type).ToSKColor();
        var shade = PksmPaint.Mix(color, SKColors.Black, 0.5f);
        a.Slab(x, x + w, y, y + 19, color);
        a.Slab(x, x + w, y, y + 1, PksmPaint.Mix(color, SKColors.White, 0.5f));
        a.Slab(x - 16f / 3, x + w - 16f / 3, y + 16, y + 19, PksmPaint.Mix(color, SKColors.Black, 0.35f));
        a.Text(ChipArt.TypeName(type), x + 5, y + 9, SKColors.White, shade: shade);
        // Halfway between the type's name and the PP, whatever their lengths.
        if (middle is not null) a.Text(middle, x + (w - 4 + ChipArt.Measure(ChipArt.TypeName(type)) - ChipArt.Measure(right)) / 2, y + 9, SKColors.White, align: SKTextAlign.Center, shade: shade);
        a.Text(right, x + w - 9, y + 9, SKColors.White, align: SKTextAlign.Right, shade: shade);
    }

    private void Sprites(ChipArt a, BankMonCard.Shown shown, BankMonCard.Picker p)
    {
        var (page, t) = (a.Page, a.T);
        var look = shown.Summary?.Look ?? shown.Entry.Info.Look;
        var y = FileTop + 9;
        var x = page.File(y) + 12;
        if (p.Games.Count == 0) a.Text(look.Traits.Own is null ? "No game drew this one yet." : "Only its ROM hack drew this one.", x + 4, y + 30, t.Soft);
        var pitch = MathF.Floor((page.Width - x - 2) / TilesPerPage);
        const float h = 62;
        var w = pitch - 4;
        var first = p.Games.Count == 0 ? 0 : Math.Clamp(p.Cursor, 0, p.Games.Count - 1) / TilesPerPage * TilesPerPage;
        var variant = look with { Shiny = p.Shiny, Traits = look.Traits with { Female = p.Female } };
        for (var i = 0; i < TilesPerPage && first + i < p.Games.Count; i++, x += pitch)
        {
            var game = p.Games[first + i];
            var on = p.Focused && first + i == p.Cursor;
            a.Slab(x, x + w, y, y + h, on ? t.On : t.Plate);
            a.Slab(x, x + w, y, y + 1, on ? t.OnLight : t.Lit);
            a.Hits.Add(new ChipHit("tile", first + i, x, x + w, y, y + h + 14));
            if (!sprites.TryGetVersionSprite(game, variant, Redraw, out var art)) _missing = true;
            else
            {
                if (art is null) a.Text("—", x + w / 2 - 10, y + h / 2, on ? t.OnInk : t.Soft, align: SKTextAlign.Center);
                else
                {
                    var drawn = ChipArt.Bounds(art);
                    var fit = MathF.Min((w - 6) * 3 / drawn.Width, 57 * 3f / drawn.Height);
                    a.Picture(SpriteImages.Of(art), drawn, x + w / 2 - 10, y + h - 3, fit < 1 ? fit : Math.Clamp(MathF.Floor(fit), 1, 3), standing: true);
                }
            }
            var label = ChipArt.Measure(game.Name) <= w - 2 ? game.Name : ChipArt.Measure(game.Name.Replace(" / ", "/")) <= w - 2 ? game.Name.Replace(" / ", "/") : game.Short;
            a.Text(ChipArt.Fit(label, w), x + w / 2 - 22, y + h + 10, on ? t.Ink : t.Soft, align: SKTextAlign.Center);
            if (p.InUse?.Key != game.Key || p.InUseShiny != p.Shiny || p.InUseFemale != p.Female) continue;
            var tag = x + w - 40;
            a.Slab(tag, tag + 43, y - 3, y + 11, t.Ink);
            a.Text("In use", tag + 19, y + 4, t.Panel, align: SKTextAlign.Center);
        }
        y += h + 27;
        x = page.File(y) + 42;
        a.Key("Y", x - 13, y - 1);
        a.Text(p.Shiny ? "Normal" : "Shiny", x, y);
        a.Hits.Add(new ChipHit("shiny", 0, x - 24, x + 40, y - 10, y + 10));
        if (p.HasFemale)
        {
            a.Key("X", x + 58, y - 1);
            a.Text(p.Female ? "Male" : "Female", x + 71, y);
            a.Hits.Add(new ChipHit("female", 0, x + 46, x + 110, y - 10, y + 10));
        }
        var pages = (p.Games.Count + TilesPerPage - 1) / TilesPerPage;
        if (pages > 1) a.Text($"{first / TilesPerPage + 1} / {pages}", page.Width - 10, y, t.Soft, align: SKTextAlign.Right);
    }

    /// <summary>What is in hand, then the box it leaves and the box it goes to, counted as they will be.</summary>
    private void Moving(ChipArt a, BankScene s, ChipMove move)
    {
        var (page, t) = (a.Page, a.T);
        var y = FileTop + 10;
        var x = page.File(y) + 12;
        var right = MathF.Min(page.Width - 8, x + 304);
        a.Slab(x, right, y, y + 33, t.Plate);
        a.Slab(x, right, y, y + 1, t.Lit);
        var fits = Math.Max(1, (int)((right - x - 40) / 44));
        for (var j = 0; j < Math.Min(fits, s.Hand.Count); j++)
            _missing |= !Icon(a, s.Hand[j].Look, s.Hand[j].Nickname, s.Hand[j].IsEgg, x + 28 + j * 44, y + 33, 4, sprites, Redraw);
        if (s.Hand.Count > fits) a.Text($"+{s.Hand.Count - fits}", right - 12, y + 17, align: SKTextAlign.Right);
        y += 45;
        if (s.Trades.Count > 0)
        {
            // Who makes room, on the lit plate: they leave for the place the hand came from.
            x = page.File(y) + 12;
            right = MathF.Min(page.Width - 8, x + 304);
            var alone = s.Trades.Count == 1;
            var tall = alone ? 47 : 54;
            a.Slab(x, right, y, y + tall, t.On);
            a.Slab(x, right, y, y + 1, t.OnLight);
            if (alone) a.Text(ChipArt.Fit($"Swaps with {s.TradeName}", right - x - 72), x + 52, y + 24, t.OnInk);
            else a.Text($"Swaps with these {s.Trades.Count}", x + 8, y + 10, t.OnInk);
            for (var j = 0; j < Math.Min(fits, s.Trades.Count); j++)
                _missing |= !Icon(a, s.Trades[j].Look, s.Trades[j].Nickname, s.Trades[j].IsEgg, x + 28 + j * 44, y + (alone ? 40 : 52), 4, sprites, Redraw);
            if (s.Trades.Count > fits) a.Text($"+{s.Trades.Count - fits}", right - 14, y + 36, t.OnInk, align: SKTextAlign.Right);
            y += tall + 12;
        }
        x = page.File(y) + 14;
        void Box(int box, string title, int count, bool on)
        {
            const float w = 128;
            a.Cut(x, x + w + 1, y, y + 37, 6, on ? t.On : t.Plate);
            a.Slab(x, x + w + 1, y, y + 1, on ? t.OnLight : t.Lit);
            var ink = on ? t.OnInk : t.Ink;
            var number = $"{box + 1:00}";
            a.Text(number, x + 3, y + 18, ink, 24);
            var tx = x + 3 + ChipArt.Measure(number, 24) + 6;
            a.Text(ChipArt.Fit(title, x + w - tx - 6), tx, y + 11, ink);
            a.Text($"{count} / {IBankService.SlotsPerBox}", tx - 3, y + 25, on ? ink : t.Soft);
        }
        Box(move.From, move.FromTitle, move.FromCount, on: false);
        if (move.To == move.From) return;
        var ax = page.File(y + 18) + 14 + 122;
        a.Rect(ax + 2, y + 17, ax + 26, y + 20, t.On);
        for (var j = 0; j < 6; j++) a.Rect(ax + 20 + j, y + 13 + j, ax + 23 + j, y + 24 - j, t.On);
        x += 128 + 34;
        Box(move.To, move.ToTitle, move.ToCount, on: true);
    }
}

/// <summary>A held item's picture, loaded once.</summary>
internal static class ChipItems
{
    private static readonly Dictionary<string, (SKImage Image, SKRectI Drawn)?> Made = new(StringComparer.OrdinalIgnoreCase);
    // A page and a window over it may wait for the same item: each is told.
    private static readonly Dictionary<string, List<Action>> Loading = new(StringComparer.OrdinalIgnoreCase);

    public static (SKImage Image, SKRectI Drawn)? Of(string item, Action ready, bool placeholder = false)
    {
        lock (Loading)
        {
            if (Made.TryGetValue(item, out var known)) return known;
            if (Loading.TryGetValue(item, out var waiting))
            {
                if (!waiting.Contains(ready)) waiting.Add(ready);
                return null;
            }
            Loading[item] = [ready];
        }
        _ = Task.Run(async () =>
        {
            (SKImage, SKRectI)? made = null;
            try
            {
                if ((await ItemArt.GetAsync(item).ConfigureAwait(false) ?? (placeholder ? ItemArt.PlaceholderPath() : null)) is { } path && SKBitmap.Decode(path) is { } read)
                {
                    var bitmap = GiftArt.Small(read);
                    made = (SKImage.FromBitmap(bitmap), ChipArt.Bounds(bitmap));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException) { }
            List<Action>? told;
            lock (Loading) { Made[item] = made; Loading.Remove(item, out told); }
            if (made is not null && told is not null) MainThread.BeginInvokeOnMainThread(() => { foreach (var each in told) each(); });
        });
        return null;
    }
}
