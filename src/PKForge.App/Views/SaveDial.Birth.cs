using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the page was showing when a creation began: it leaves the way it came.</summary>
/// <param name="Page">The window, as large as the page; or only its panel when it <paramref name="Slides"/>.</param>
/// <param name="Mon">Where the Pokémon stood in it: its middle, its feet and its step.</param>
internal sealed record BirthStart(SKImage Page, (float X, float Foot, float Step)? Mon, bool Slides);

/// <summary>A creation on a save's page.</summary>
internal sealed class SaveBirth(Birth it, SaveScene here)
{
    public Birth It => it;
    /// <summary>The page before it.</summary>
    public SaveScene Here => here;
    /// <summary>The page once it is there, with the cursor on it.</summary>
    public SaveScene? There { get; set; }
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
/// A Pokémon's creation, on the page itself. The box becomes the lab, the wheel turns to what is to
/// be decided, the file writes itself line by line, and the Pokémon turns from light to itself from
/// the feet up, one step at each thing decided. Then its box is back, and it goes to its slot.
/// </summary>
internal sealed partial class SaveDial
{
    private sealed class BirthLayers : IDisposable
    {
        public readonly ChipLayer Ground = new(), Bare = new(), Stood = new(), Lab = new(), Box = new(), Blank = new(), Sheet = new(), Head = new(), Front = new(), Places = new(), Hero = new();

        public void Dispose()
        {
            foreach (var layer in (ChipLayer[])[Ground, Bare, Stood, Lab, Box, Blank, Sheet, Head, Front, Places, Hero]) layer.Free();
        }
    }

    private BirthLayers? _birth;

    /// <summary>Lets the creation's pictures go.</summary>
    public void EndBirth()
    {
        _birth?.Dispose();
        _birth = null;
        EndStage();
    }

    private static readonly SKColor DarkLab = new(8, 30, 72);
    private static SKColor Dimmed => SkiaSharp.Views.Maui.Extensions.ToSKColor(UiTokens.Scrim);

    /// <param name="seconds">Since the scene began; 0 also paints what it will need.</param>
    public void PaintBirth(SKCanvas c, SKImageInfo info, SaveBirth s, float seconds)
    {
        if (TouchMode.On) { TouchBirth(c, info, s, seconds); return; }
        var page = new ChipPage(info);
        var at = _at = new Dial(page);
        var first = _birth is null;
        var layers = _birth ??= new BirthLayers();
        if (_arrived)
        {
            _arrived = false;
            foreach (var layer in new[] { layers.Box, layers.Front, layers.Head }) layer.Drop();
        }
        var it = s.It;
        var tick = it.Tick = seconds * BirthTimeline.PerSecond;
        var m = it.Time.At(tick);
        var u = page.Unit;
        var t = DialTone.Current;
        int Px(float art) => (int)MathF.Floor(MathF.Floor(art) * u);
        int Py(float art) => (int)MathF.Ceiling((MathF.Ceiling(art) + page.Spare) * u);
        var full = new SKRectI(0, 0, info.Width, info.Height);
        var box = new SKRectI(Px(at.BoxLeft - 62), 0, Px(at.BoxRight + 12), Py(at.Foot));
        var over = s.Over(info, tick);
        // Where it stands, large: the middle of the box at the height of its own.
        var (middle, feet) = ((at.BoxLeft + at.BoxRight) / 2 + Dial.E(190) + 10, 312f);

        void Lay(ChipLayer layer, SKRectI area, object key, Action<ChipArt> paint, float alpha = 1)
        {
            if (alpha <= 0) return;
            using var ink = alpha < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) } : null;
            layer.Draw(c, info, page, area, key, paint, ink);
        }
        var there = s.There;
        var slot = there?.Cursor ?? -1;
        var landed = m.Landing >= 1;
        void Box() => Lay(layers.Box, box, (landed, there), a =>
        {
            PaintBox(a, at, there!, Filled(there!) - (landed || there!.OnTeam ? 0 : 1));
            Standing(a.Canvas, a, at, landed ? there! : Lacking(there!), 0);
        });
        // The box's sides bend: its corners reach further left than its middle.
        var lab = new SKRect(MathF.Floor(at.BoxLeft) - 60, Dial.BoxTop, MathF.Ceiling(at.BoxRight) + 10, Dial.BoxBottom);
        void Bare()
        {
            Lay(layers.Bare, box, 0, a => PaintBox(a, at, s.Here, Filled(s.Here)));
            // The box as it was shows until the light is all there, and again as the light leaves.
            var lit = it.Refused is not null && tick >= it.Time.Back ? m.Page : m.Light;
            if (lit < 1) Lay(layers.Stood, box, 0, a => Standing(a.Canvas, a, at, s.Here, 0));
            var inside = c.Save();
            using (var body = Across(page, at, Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BoxTop, Dial.BoxBottom, 6, 6, 6, 6))) c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
            if (lit < 1)
            {
                using var part = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * lit)) };
                c.SaveLayer(part);
            }
            Lay(layers.Lab, box, it.Body ?? (object)0, a => BirthArt.Lab(a, lab, it.Body, middle, feet));
            page.Enter(c);
            BirthArt.Scan(new ChipArt(c, page), lab, tick);
            if (m.Going > 0)
            {
                using var dark = new SKPaint { Color = BirthArt.Toned(DarkLab).WithAlpha((byte)(204 * Math.Min(1, m.Going * 1.3f))) };
                c.DrawRect(lab, dark);
            }
            c.RestoreToCount(inside);
            c.Save();
            page.Enter(c);
            using (var edge = DialArt.Path(Dial.Arc(at.BoxLeft + 4, at.BoxRight - 1, Dial.BoxTop + 1, Dial.BoxBottom - 1, 5, 5, 5, 5))) new ChipArt(c, page).Outline(edge, BirthArt.Edge, 0.7f);
            c.Restore();
        }

        if (first)
        {
            c.Save();
            c.ClipRect(SKRect.Empty);
            Bare();
            c.Restore();
        }
        if (m.Page <= 0 && m.Light <= 0 && over is { Mon: null } still)
        {
            // Not begun yet, or over: what it leaves from, as it is.
            if (still.Slides) Waiting();
            c.DrawImage(still.Page, 0, 0);
            if (!first) return;
        }

        void Waiting()
        {
            // Behind a page of text the save's own page waits in the dark.
            c.Clear(t.Page);
            Lay(layers.Ground, full, 0, a => Ground(a, page));
            Bare();
            Panel();
            Wheel();
            using var night = new SKPaint { Color = Dimmed };
            c.DrawRect(full, night);
        }

        // ── The panel: its file, as far as it is decided ──
        void Panel()
        {
            var left = Px(at.X(at.Foot) - 4);
            var sheet = new SKRectI(left, Py(88), info.Width, Py(at.Foot));
            var mon = it.Shown;
            var level = it.Knows(BirthChoice.Level, tick);
            var roar = new Roar(m.Voice);
            var rise = MathF.Round(m.Rise * 60) / 60;
            Lay(layers.Head, new SKRectI(left, 0, info.Width, Py(112)), (rise, roar.Quiet ? -1 : roar.Frame, level, mon, there?.Exp), a =>
            {
                SKColor[] types = [.. it.Types.Where(TypeFacts.IsValid).Select(x => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(x)))];
                a.HeadBeamsOf(y => at.X(y), at.Top - 14, 112, types, MathF.Max(DialArt.AtRest, roar.Volume), rise);
                NamePlate(a, at, it.Made?.DisplayName ?? it.Name, Front(a, at, mon.Look, false, default, draw: false));
                if (level)
                {
                    LevelPlate(a, at, mon.Level, it.Made?.Gender ?? -1);
                    if (mon.IsShiny) a.Glyph(DialArt.Star, at.X(37, 6) + 96, 44, Pksm.ShinyGold);
                    if (there?.Exp is { } exp) a.Say(exp, at.X(88, 8), 87, PksmPaint.Mix(t.Value, t.Page, 0.15f));
                }
                var tx = at.X(70, 8);
                foreach (var type in it.Types.Where(TypeFacts.IsValid).Take(2)) tx = a.TypeTag(type, tx, 63) + 4;
            });
            // It is there in the file too once it has left the box's middle.
            if (it.Made is { } made && m.Landing > 0.6f)
                Lay(layers.Front, new SKRectI(left, 0, info.Width, Py(112)), made, a => Front(a, at, made, default), Math.Clamp((m.Landing - 0.6f) / 0.4f, 0, 1));

            Lay(layers.Blank, sheet, 0, a =>
            {
                using var panel = Sheet(at);
                a.Plate(panel, DialPlate.Flat(t.Panel));
                a.Outline(panel, t.Edge, 1.2f);
            });
            var file = (there ?? s.Here) with
            {
                Shown = mon, Pending = there?.Pending ?? true, Tab = 0, Menu = null, Trades = [], CanLegalize = there?.CanLegalize ?? false, CanEdit = there?.CanEdit ?? false,
            };
            void Show(float top, float bottom, float share, float? until = null)
            {
                if (share <= 0) return;
                c.Save();
                c.ClipRect(new SKRect(0, Py(top), until is { } stop ? Px(stop) : MathF.Round((at.PanelX - 35 + (at.Width - at.PanelX + 36) * share) * u), Py(bottom)));
                layers.Sheet.Draw(c, info, page, sheet, (mon, file.Pending, file.CanEdit), a => PaintSheet(a, at, file, null, null));
                c.Restore();
            }
            static float Written(float since) => since < 0 ? 0 : 1 - MathF.Pow(1 - Math.Min(1, (since + 1) / 5), 3);
            Show(88, 121.5f, 1, at.R(581));
            foreach (var (top, bottom, choice, instead) in Lines(mon)) Show(top, bottom, Written(it.Since(choice, tick, instead)));
            Show(176, 234, Written(it.Since(BirthChoice.Moves, tick, BirthChoice.Ball)));
            Show(234, 301, Written(it.Since(BirthChoice.Ivs, tick)));
            if (tick >= it.Time.Full)
            {
                Show(88, 121.5f, 1);
                Show(301, 332, 1);
            }
        }

        // ── The wheel: the party, what is to be decided, the party ──
        void Wheel()
        {
            var count = it.Values.Count;
            const float half = 7 * Dial.Step;
            var turn = half * (m.In + m.Out) + Dial.Step * m.Wheel;
            c.Save();
            c.ClipRect(new SKRect(0, 0, 150 * u, (at.Foot + page.Spare) * u));
            c.Save();
            c.RotateDegrees(-(turn % Dial.Step), (Dial.Rim - Dial.Radius) * u, (Dial.CY + page.Spare) * u);
            layers.Places.Draw(c, info, page, new SKRectI(Px(-70), Px(-150), Px(150), Px(510 + page.Spare * 2)), 0, a =>
            {
                Ring(a);
                for (var i = -7; i < 14; i++) Place(a, Dial.Wedge(i), new(t.PlaceTop, t.Panel, t.Line, 1), null);
            });
            c.Restore();
            if (DialPictures.Hero(s.Here.Game, Redraw) is { } hero)
                Lay(layers.Hero, new SKRectI(0, 0, Px(130), Py(at.Foot)), hero, a => { using var ring = RingRoom(); Hero(a, ring, hero); });
            page.Enter(c);
            var art = new ChipArt(c, page);
            void Party(SaveScene scene, float turned)
            {
                for (var i = 0; i < 6; i++)
                    if (MathF.Abs(Dial.First + Dial.Step * (i + 0.5f) + turned) < 42) Member(art, scene, i, 0, turned);
            }
            Party(s.Here, -turn);
            if (there is not null) Party(there.OnTeam && !landed ? Lacking(there) : there, half * 2 + Dial.Step * (count - 1) - turn);
            if (m.Lit > 0) art.Plate(Dial.Wedge(2, 9 * m.Lit, 3), DialPlate.Gloss, shadow: true);
            for (var i = 0; i < count; i++)
            {
                var degrees = Dial.First + Dial.Step * (9.5f + i) - turn;
                if (MathF.Abs(degrees) > 42) continue;
                var on = MathF.Abs(degrees + 5.5f) < 5;
                var spot = Dial.At(262 + (on ? 5 * m.Lit : 0), degrees);
                Icon(art, it.Values[i].Icon, spot.X, spot.Y, on || i < m.Decided ? on && m.Lit > 0.5f ? t.Rim : t.Value : PksmPaint.Mix(t.Label, t.Panel, 0.4f), 1);
            }
            c.Restore();
            HubOver(c, info, page, 0);
        }

        c.Clear(t.Page);
        Lay(layers.Ground, full, 0, a => Ground(a, page));
        if (m.Ground < 1) Bare();
        if (m.Ground > 0 && there is not null)
        {
            // Its own ground again, from the far edge.
            c.Save();
            if (m.Ground < 1)
            {
                using var side = Across(page, at, Dial.Arc(at.BoxRight + 8 - (at.BoxRight - at.BoxLeft + 16) * m.Ground, at.Width + 400, at.Top - 10, at.Foot));
                c.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
            }
            Box();
            c.Restore();
        }
        Panel();
        Wheel();

        c.Save();
        page.Enter(c);
        var on = new ChipArt(c, page);
        BirthArt.Tell(on, it, m, tick, y => at.BoxLeft + 20 + Dial.E(y), 60, at.BoxRight - at.BoxLeft - 40);
        if (landed && there is not null) Cursor(on, at, there);
        c.Restore();

        // ── What it came from, leaving over the page ──
        if (m.Page < 1 && over is { } start)
        {
            if (start.Slides)
            {
                using var dim = new SKPaint { Color = Dimmed.WithAlpha((byte)(Dimmed.Alpha * (1 - m.Page))) };
                c.DrawRect(full, dim);
                c.DrawImage(start.Page, MathF.Round(520 * m.Page * u), 0);
            }
            else
            {
                var edge = at.Width + 50 - (at.Width + 120) * m.Page;
                c.Save();
                using (var side = Across(page, at, Dial.Arc(-500, edge, at.Top - 10, at.Foot))) c.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
                c.DrawImage(start.Page, 0, 0);
                c.Restore();
                c.Save();
                page.Enter(c);
                on.Plate(Dial.Arc(edge, edge + 1.2f, at.Top - 10, at.Foot), DialPlate.Flat(BirthArt.Edge));
                c.Restore();
            }
        }

        // ── The Pokémon ──
        c.Save();
        page.Enter(c);
        if (it.Body is { } mine && m.Going < 1 && !landed)
        {
            var big = mine.Step;
            var (x, foot, step) = (middle, feet - m.Up, big);
            var real = m.Real;
            var shown = 1f;
            if (tick < 16)
            {
                // Out of the window, turning to light on its way.
                if (s.Start?.Mon is { } from)
                {
                    var k = from.Step * from.Rows(mine);
                    (x, foot, step) = (from.X + (middle - from.X) * m.Travel, from.Foot + (feet - from.Foot) * m.Travel, k + (big - k) * m.Travel);
                    if (m.Decided == 0) real = 1 - m.Light;
                }
                else shown = 1 - MathF.Pow(1 - Math.Clamp((tick - 9) / 7, 0, 1), 3);
            }
            if (m.Landing > 0 && there is not null && (there.OnTeam ? there.Team.ElementAtOrDefault(slot)?.Slot : there.Slots.ElementAtOrDefault(slot)) is { } born)
            {
                var small = Tall(born, there.Bdsp);
                var goal = there.OnTeam ? Dial.At(262, Dial.First + Dial.Step * (slot + 0.5f)) : at.Slot(slot, there.Slots.Count);
                var tall = mine.Rows * big / 3;
                var high = tall + (small - tall) * m.Landing;
                (x, foot) = (middle + (goal.X - middle) * m.Landing, feet + (goal.Y + small / 2 - feet) * m.Landing);
                if (m.Landing < 0.62f) mine.Draw(on, x, foot, high * 3 / mine.Rows, 1, tick);
                else Mon(on, born, x, foot - high / 2, Step * high / small, there.Bdsp);
            }
            else if (shown > 0) mine.Draw(on, x, foot, step, real, tick, m.Going, shown);
        }
        c.Restore();

        var (battery, low) = BankChip.BatteryNow();
        var (who, told, bad) = it.Says(tick);
        (string, string)[] keys = it.Time.Waiting ? [] : [("A", "Skip")];
        _keys.Draw(c, info, page, new SKRectI(0, Py(at.Foot), info.Width, info.Height), (who, told, keys.Length, battery, low),
            a => PaintKeys(a, at, keys, who, told, true, battery, low, bad));
    }

    /// <summary>The file's first lines, and what decides each.</summary>
    private static IEnumerable<(float Top, float Bottom, BirthChoice Choice, BirthChoice? Instead)> Lines(MonSummary mon)
    {
        var lines = new List<(BirthChoice, BirthChoice?)>();
        if (mon.NatureName is not null) lines.Add((BirthChoice.Nature, null));
        if (mon.AbilityName is not null) lines.Add((BirthChoice.Ability, null));
        while (lines.Count < 3) lines.Add((BirthChoice.Item, lines.Count > 0 ? BirthChoice.Ability : BirthChoice.Level));
        for (var i = 0; i < 3; i++) yield return (121.5f + (i == 0 ? 0 : 18.5f + 18 * (i - 1)), 140 + 18 * i, lines[i].Item1, lines[i].Item2);
    }

    private static SKPath Sheet(Dial at)
    {
        const float top = 112;
        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > top; y -= 8) edge.Add(new(at.X(y), y));
        edge.Add(new(at.X(top), top));
        edge.Add(new(at.Width + 20, top));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        return DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
    }

    /// <summary>A shape of the page, in the screen's own pixels.</summary>
    private static SKPath Across(ChipPage page, Dial at, DialPoint[] shape)
    {
        var path = DialArt.Path(shape);
        path.Transform(SKMatrix.CreateScaleTranslation(page.Unit, page.Unit, 0, page.Spare * page.Unit));
        return path;
    }

    /// <summary>The page with the new Pokémon's place still empty.</summary>
    private static SaveScene Lacking(SaveScene s) => s.OnTeam
        ? s with { Team = [.. s.Team.Select((mon, i) => i == s.Cursor ? null : mon)] }
        : s with { Slots = [.. s.Slots.Select((slot, i) => i == s.Cursor ? slot with { Species = null } : slot)] };
}

file static class BirthStarts
{
    /// <summary>The window drew it from its own pixels: how many of them make one of the light's.</summary>
    public static float Rows(this (float X, float Foot, float Step) _, BirthBody body) => body.Grain;
}
