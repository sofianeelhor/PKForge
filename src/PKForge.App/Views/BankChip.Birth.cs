using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A creation in the Bank.</summary>
internal sealed class BankBirth(Birth it, BankScene here)
{
    public Birth It => it;
    /// <summary>The page before it, the cursor on the space it will take.</summary>
    public BankScene Here => here;
    /// <summary>The page once it is there, with the cursor on it.</summary>
    public BankScene? There { get; set; }
    /// <summary>Paints what it leaves from; asked again when that has changed.</summary>
    public required Func<SKImageInfo, BirthStart?> From { get; init; }
    public BirthStart? Start { get; set; }
    /// <summary>The same once it was refused, with why: what comes back.</summary>
    public BirthStart? Back { get; set; }

    /// <summary>What lies over the page at a moment.</summary>
    public BirthStart? Over(SKImageInfo info, float tick)
    {
        Start ??= From(info);
        return It.Refused is not null && tick >= 18 ? Back ??= From(info) : Start;
    }

    /// <summary>Waits until what it leaves from is painted: a refusal is written on it.</summary>
    public async Task LeftAsync()
    {
        for (var i = 0; i < 60 && Start is null; i++) await Task.Delay(33);
    }
}

/// <summary>
/// A Pokémon's creation where it will stay: the window its file opens with becomes the lab, the file
/// writes itself as each thing is decided, then its types' colours come back behind it and it drops
/// into the box.
/// </summary>
internal sealed partial class BankChip
{
    private sealed class BirthLayers
    {
        public readonly ChipLayer Lab = new();
        public ChipLayer Was = new(), Now = new();
        public int Known = -1;
        public float Since;

        public void Free()
        {
            Lab.Free();
            Was.Free();
            Now.Free();
        }
    }

    private static readonly int[] Drops = [0, 3, 6, 8, 6, 3, 0, 0, 3, 4, 3, 0];
    private BirthLayers? _birth;

    /// <summary>Lets the creation's pictures go.</summary>
    public void EndBirth()
    {
        foreach (var layer in (ChipLayer[])[_base, _stage, _file, _rings]) layer.Free();
        _birth?.Free();
        _birth = null;
        _birthBoard?.Free();
        FreeTouch();
    }

    /// <summary>How large a Pokémon's body stands here, in screen pixels to one of its light's.</summary>
    internal static float BirthStep(ChipPage page, BirthBody body) => Step(body.Drawn, page) * body.Grain;

    /// <param name="seconds">Since the scene began; 0 also paints what it will need.</param>
    public void PaintBirth(SKCanvas c, SKImageInfo info, BankBirth s, float seconds)
    {
        if (TouchMode.On) { TouchBirth(c, info, s, seconds); return; }
        var page = _page = new ChipPage(info);
        var first = _birth is null;
        var layers = _birth ??= new BirthLayers();
        if (_arrived)
        {
            _arrived = false;
            _base.Drop(); layers.Was.Drop(); layers.Now.Drop();
        }
        var it = s.It;
        var tick = it.Tick = seconds * BirthTimeline.PerSecond;
        var m = it.Time.At(tick);
        var u = page.Unit;
        var top = -page.Spare;
        var foot = 332 + page.Spare;
        var full = new SKRect(0, 0, info.Width, info.Height);
        var sheet = s.Over(info, tick);
        var night = SkiaSharp.Views.Maui.Extensions.ToSKColor(UiTokens.Scrim);
        var beat = (int)(seconds * 1000 / 110);

        var landed = tick >= it.Time.Land && s.There is not null;
        var settled = tick >= it.Time.Home;
        var there = s.There;
        var own = there?.Shown is { Summary.IsEgg: false } mine0 ? HeroArt(mine0, there, out _) : null;
        var scene = (landed ? settled ? there! : Lacking(there!) : s.Here) with { Keys = it.Time.Waiting ? [] : [("A", "Skip")], Left = null };

        // A shape of the page, in the screen's own pixels.
        void Within(params ReadOnlySpan<SKPoint> points)
        {
            using var shape = new SKPath();
            shape.MoveTo(points[0].X * u, (points[0].Y + page.Spare) * u);
            for (var i = 1; i < points.Length; i++) shape.LineTo(points[i].X * u, (points[i].Y + page.Spare) * u);
            shape.Close();
            c.ClipPath(shape, SKClipOperation.Intersect, !PixelArt.On);
        }
        void Window() => Within(new(page.Window(top) + 1, top), new(page.Width + 1, top), new(page.Width + 1, 226), new(page.Window(226) + 1, 226));

        if (m.Page <= 0 && m.Light <= 0 && sheet is { Mon: null } still && !first)
        {
            // Not begun yet, or over: what it leaves from, as it is.
            if (still.Slides)
            {
                Page();
                using var dark = new SKPaint { Color = night };
                c.DrawRect(full, dark);
            }
            c.DrawImage(still.Page, 0, 0);
            return;
        }
        Page();

        void Page()
        {
            Ground(c, info, page, scene);
            Lab();
            File();
            var whole = c.TotalMatrix;
            c.Save();
            page.Enter(c);
            var art = new ChipArt(c, page);
            Live(c, info, page, art, scene, beat, whole);
            if (landed && !settled && there!.Slots.ElementAtOrDefault(there.Cursor) is { } born)
            {
                // It drops into its slot, and hops once.
                var since = tick - it.Time.Land;
                var fall = 1 - Math.Clamp(since / 5, 0, 1);
                Mon(art, born, page.Cell(there.Cursor), 20 * fall * fall + Drops[Math.Clamp((int)since - 5, 0, Drops.Length - 1)] * 2 / 3f);
            }
            c.Restore();
        }

        // ── The window it stands in ──
        void Lab()
        {
            var left = (int)MathF.Floor((page.Window(226) - 2) * u);
            var area = new SKRectI(left, 0, info.Width, (int)MathF.Ceiling((228 + page.Spare) * u));
            var room = new SKRect(page.Window(226), top, page.Width + 1, 226);
            if (m.Ground < 1)
            {
                c.Save();
                Window();
                layers.Lab.Draw(c, info, page, area, it.Body ?? (object)0, a => BirthArt.Lab(a, room, it.Body, HeroX(page), Feet));
                page.Enter(c);
                BirthArt.Scan(new ChipArt(c, page), room, tick);
                if (m.Going > 0)
                {
                    using var dark = new SKPaint { Color = BirthArt.Toned(new(8, 30, 72)).WithAlpha((byte)(204 * Math.Min(1, m.Going * 1.3f))) };
                    c.DrawRect(room, dark);
                }
                c.Restore();
            }
            if (own is not null) Mine();
            if (m.Ground > 0 && there is not null)
            {
                // Its types' colours again, from the far edge, then as loud as its cry.
                var from = page.Width + 95 + (page.Window(0) - 4 - page.Width - 95) * m.Ground;
                c.Save();
                Window();
                Within(new(from - top / 3, top), new(page.Width + 600, top), new(page.Width + 600, 227), new(from - 227 / 3f, 227));
                page.Enter(c);
                var a = new ChipArt(c, page);
                var roar = new Roar((tick - it.Time.Wall - 5) / BirthTimeline.PerSecond);
                ChipBeams.Paint(a, page.Window, 226, [.. it.Types.Where(TypeFacts.IsValid).Select(x => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(x)))], roar);
                // As this page shows it from now on: a recent game's is its model.
                if (own is not null) Hero(a, there.Shown!, there, roar);
                if (there.HasCry) Bubble(a, roar);
                c.Restore();
            }
            c.Save();
            page.Enter(c);
            var on = new ChipArt(c, page);
            on.Poly(on.T.Soft, new(page.Window(top), top), new(page.Window(top) + 3, top), new(page.Window(226) + 3, 226), new(page.Window(226), 226));
            c.Restore();

            if (own is null) Mine();

            void Mine()
            {
                if (it.Body is { } body && m.Going < 1 && (m.Ground < 1 || own is null)) Stand(body);
            }
        }

        void Stand(BirthBody body)
        {
            var step = BirthStep(page, body);
            var (x, ground, size) = (HeroX(page), Feet - m.Up, step);
            var (real, shown) = (m.Real, 1f);
            if (tick < 16)
            {
                if (s.Start?.Mon is { } was)
                {
                    var k = was.Step * body.Grain;
                    (x, ground, size) = (was.X + (x - was.X) * m.Travel, was.Foot + (Feet - was.Foot) * m.Travel, k + (step - k) * m.Travel);
                    if (m.Decided == 0) real = 1 - m.Light;
                }
                else shown = 1 - MathF.Pow(1 - Math.Clamp((tick - 9) / 7, 0, 1), 3);
            }
            if (shown <= 0) return;
            c.Save();
            page.Enter(c);
            body.Draw(new ChipArt(c, page), x, ground, size, real, tick, m.Going, shown);
            c.Restore();
        }

        // ── Its file, as far as it is decided ──
        void File()
        {
            var left = (int)MathF.Floor((page.File(334) - 6) * u);
            var area = new SKRectI(left, 0, info.Width, (int)MathF.Ceiling((332 + page.Spare) * u));
            var wall = tick >= it.Time.Wall && there is not null;
            var known = m.Decided + (tick >= it.Time.Full ? 1 : 0) + (wall ? 1 : 0);
            if (known != layers.Known)
            {
                (layers.Was, layers.Now) = (layers.Now, layers.Was);
                (layers.Known, layers.Since) = (known, tick);
            }
            void Lay(ChipLayer layer, int count) => layer.Draw(c, info, page, area, (count, there?.Shown?.Summary, it.Made?.Level ?? it.Draft.Level), a =>
            {
                var locks = it.Time.Locks;
                bool Knows(BirthChoice? choice)
                {
                    if (choice is not { } one) return count > locks.Count + 1;
                    var at = it.Values.ToList().FindIndex(v => v.Step.Choice == one);
                    return at < 0 ? count > locks.Count : at < count;
                }
                if (there?.Shown is { } shown) Names(a, shown, Knows);
                else
                {
                    a.Text(ChipArt.Fit(it.Name, page.Width - page.R(170) - 44, 24), page.R(170) + 33, 170, size: 24);
                    if (it.Draft.Level > 0 && Knows(BirthChoice.Level))
                    {
                        a.Text("Lv.", page.R(199) + 34, 202);
                        a.Text(it.Draft.Level.ToString(System.Globalization.CultureInfo.InvariantCulture), page.R(199) + 54, 199, size: 24);
                    }
                }
                Slab(a, FileTop, FileBottom);
                Tabs(a, 0);
                if (there?.Shown is { Summary: { } summary } of) Info(a, of, summary, Knows);
            });
            var since = tick - layers.Since;
            if (since >= 5 || known == 0) { Lay(layers.Now, known); return; }
            // What was just decided is written from the left.
            Lay(layers.Was, known - 1);
            c.Save();
            c.ClipRect(new SKRect(area.Left, 0, area.Left + area.Width * (1 - MathF.Pow(1 - (since + 1) / 6, 3)), info.Height));
            Lay(layers.Now, known);
            c.Restore();
        }

        c.Save();
        page.Enter(c);
        var over = new ChipArt(c, page);
        BirthArt.Tell(over, it, m, tick, y => page.Window(y) + 14, 30, page.Width - page.Window(30) - 44);
        if (it.Look.Shiny && m.Ground >= 1 && own is null && it.Body is { } gold)
            Star(over, HeroX(page) + gold.Columns * BirthStep(page, gold) / 6 + 4, MathF.Max(48, Feet - gold.Rows * BirthStep(page, gold) / 3 + 4));
        c.Restore();

        // ── What it came from, leaving over the page ──
        if (m.Page < 1 && sheet is { } start)
        {
            c.Save();
            if (start.Slides)
            {
                using var dim = new SKPaint { Color = night.WithAlpha((byte)(night.Alpha * (1 - m.Page))) };
                c.ClipRect(new SKRect(0, 0, info.Width, (foot - 0) * u + page.Spare * u));
                c.DrawRect(full, dim);
                c.DrawImage(start.Page, MathF.Round((page.Width + 20) * m.Page * u), 0);
                c.Restore();
            }
            else
            {
                var edge = page.Width + 95 - (page.Width + 230) * m.Page;
                float E(float y) => edge - y / 3;
                Within(new(-1, top), new(E(top), top), new(E(foot), foot), new(-1, foot));
                c.DrawImage(start.Page, 0, 0);
                c.Restore();
                c.Save();
                page.Enter(c);
                var line = new ChipArt(c, page);
                line.Poly(BirthArt.Edge, new(E(top), top), new(E(top) + 1, top), new(E(foot) + 1, foot), new(E(foot), foot));
                c.Restore();
            }
            // The one who leaves the window stays in sight over it.
            if (!start.Slides && tick < 16 && it.Body is { } mine && start.Mon is { } stood && !it.Time.IsRefused)
            {
                var k = stood.Step * mine.Grain;
                var step = BirthStep(page, mine);
                c.Save();
                page.Enter(c);
                mine.Draw(new ChipArt(c, page), stood.X + (HeroX(page) - stood.X) * m.Travel, stood.Foot + (Feet - stood.Foot) * m.Travel, k + (step - k) * m.Travel, m.Decided == 0 ? 1 - m.Light : m.Real, tick);
                c.Restore();
            }
        }

        // ── What is told ──
        c.Save();
        page.Enter(c);
        var says = new ChipArt(c, page);
        var (who, told, bad) = it.Says(tick);
        says.Text(who, 40, foot + 15);
        says.Text(told, who.Length > 0 ? 48 + ChipArt.Measure(who) : 40, foot + 15, bad ? new SKColor(0xFF, 0x78, 0x78) : says.T.Soft);
        c.Restore();
    }

    private static BankScene Lacking(BankScene s) => s with { Slots = [.. s.Slots.Select((mon, i) => i == s.Cursor ? null : mon)] };
}
