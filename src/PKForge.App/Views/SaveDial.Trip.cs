using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A game a trip passes: its name, its icon, its box's wallpaper, the year it came out.</summary>
/// <param name="Short">Its name where there is little room.</param>
internal sealed record TripStop(string Name, string Short, int? Year, SKImage? Icon, DialWall? Wall);

/// <summary>A sprite and the part of it that is drawn.</summary>
internal sealed record TripArt(SKImage Image, SKRectI Drawn);

/// <summary>One of the Pokémon on a trip.</summary>
/// <param name="From">Its slot in the box on show, or -1; <paramref name="FromTeam"/> its place in the party, or -1.</param>
/// <param name="To">Its slot in the box the trip ends at, or -1 when it went on to another.</param>
/// <param name="Art">It as each game on the way drew it; null where none did.</param>
internal sealed record TripMember(SlotSummary Before, SlotSummary After, int From, int FromTeam, int To, IReadOnlyList<TripArt?> Art);

/// <summary>A trip from one game to another, all of it known before it plays.</summary>
/// <param name="Here">The player's page once the Pokémon has left (or stays, for a copy).</param>
/// <param name="Leaving">Their box without the travellers drawn large: those beyond them fade out with it.</param>
/// <param name="There">The other game's page once everyone has landed.</param>
/// <param name="Who">Who travels, as the page says it.</param>
/// <param name="Changes">What the other game changed in them.</param>
internal sealed record TripScene(
    IReadOnlyList<TripStop> Stops, IReadOnlyList<TripMember> Members, int Count, bool Copy, SaveScene Here, SaveScene Leaving, SaveScene There,
    MonSummary? Shown, string Who, string Game, IReadOnlyList<(string Label, string Value)> Changes)
{
    public TripTimeline Time { get; } = new(Stops.Count - 1, Members.Count);

    public string Subject => !Copy ? Who : Count == 1 ? $"A copy of {Who}" : $"Copies of {Who}";
    public string OnItsWay => Count == 1 ? $"is on its way to {Game}." : $"are on their way to {Game}.";
    public string Arrived => Count == 1 ? $"is in {Game} now." : $"are in {Game} now.";

    /// <summary>Where each of several stands: from the group's middle, its feet's height, how far back.</summary>
    public IReadOnlyList<(float X, float Feet, int Depth)> Group => _group ??= Stand();
    private (float X, float Feet, int Depth)[]? _group;

    // Three in front, the others behind them, each row as wide as its Pokémon and no wider than the box.
    private (float X, float Feet, int Depth)[] Stand()
    {
        const float room = 258;
        var places = new (float X, float Feet, int Depth)[6];
        foreach (var (row, feet, depth) in new[] { (new[] { 1, 0, 2 }, 270f, 3), (new[] { 3, 5, 4 }, 190f, 0) })
        {
            var here = row.Where(i => i < Members.Count).ToArray();
            if (here.Length == 0) continue;
            float Wide(int i) => Enumerable.Range(0, Stops.Count).Max(stop => Members[i].Art[stop] is { } art ? art.Drawn.Width * BigStep(stop) / 3 : 50);
            var wide = here.Select(Wide).ToArray();
            var across = MathF.Min(room, wide.Sum() + 10 * (here.Length - 1));
            var (first, last) = (-across / 2 + wide[0] / 2, across / 2 - wide[^1] / 2);
            // Between the two at the ends, the middle one shares what is left of each side.
            for (var n = 0; n < here.Length; n++)
            {
                var x = here.Length == 1 ? 0 : n == 0 ? first : n == here.Length - 1 ? last : (first + wide[0] / 2 + last - wide[^1] / 2) / 2;
                places[here[n]] = (x, feet, depth + (n == 1 ? 2 : n / 2));
            }
        }
        return places;
    }

    /// <summary>Screen pixels (at 1080p) to one pixel of a game's drawings: whole, and the same for all who travel together.</summary>
    public float StepAt(int stop, float tallest, int most)
    {
        float high = 0, wide = 0;
        foreach (var member in Members)
            if (member.Art[stop] is { } art) (high, wide) = (MathF.Max(high, art.Drawn.Height), MathF.Max(wide, art.Drawn.Width));
        if (high == 0) return 1;
        var step = MathF.Min(tallest / high, tallest * 1.9f / wide);
        return step >= 1 ? Math.Clamp(MathF.Round(step), 1, most) : step;
    }

    /// <summary>The same for every game, so their drawings compare: as large as the narrowest frame lets them all be.</summary>
    public float FrameStep(float wide, float tall)
    {
        var step = 8f;
        foreach (var member in Members)
            foreach (var art in member.Art)
                if (art is not null) step = MathF.Min(step, MathF.Min(wide / art.Drawn.Width, tall / art.Drawn.Height));
        return step >= 1 ? MathF.Floor(step) : step;
    }

    public float BigStep(int stop) => Members.Count == 1 ? StepAt(stop, 405, 7) : StepAt(stop, 300, 4);
}

/// <summary>
/// A Pokémon's trip to another game, on the page itself. It stands large over its box, the disc
/// turns to the games, and each game's box slides under it: at the edge between two of them it is
/// redrawn, line by line, as the next game drew it.
/// </summary>
internal sealed partial class SaveDial
{
    /// <summary>The pictures a trip lays down, each painted once.</summary>
    private sealed class TripLayers(int stops) : IDisposable
    {
        public readonly ChipLayer[] Boxes = [.. Enumerable.Range(0, stops).Select(_ => new ChipLayer())];
        public readonly ChipLayer Ground = new(), Places = new(), HeroHere = new(), HeroThere = new(), Head = new(), Sheet = new(),
            CrowdHere = new(), CrowdThere = new(), RestHere = new(), RestThere = new();

        public void Dispose()
        {
            foreach (var layer in (ChipLayer[])[.. Boxes, Ground, Places, HeroHere, HeroThere, Head, Sheet, CrowdHere, CrowdThere, RestHere, RestThere]) layer.Free();
        }
    }

    private TripLayers? _trip;

    /// <summary>Lets the trip's pictures go.</summary>
    public void EndTrip()
    {
        _trip?.Dispose();
        _trip = null;
        EndStage();
    }

    /// <param name="seconds">Since the trip began; 0 also paints everything it will need.</param>
    public void PaintTrip(SKCanvas c, SKImageInfo info, TripScene s, float seconds)
    {
        if (TouchMode.On) { TouchTrip(c, info, s, seconds); return; }
        var page = new ChipPage(info);
        var at = _at = new Dial(page);
        var first = _trip is null;
        var layers = _trip ??= new TripLayers(s.Stops.Count);
        if (_arrived)
        {
            _arrived = false;
            foreach (var layer in new[] { layers.CrowdHere, layers.CrowdThere, layers.RestHere, layers.RestThere }) layer.Drop();
        }
        var u = page.Unit;
        var t = DialTone.Current;
        var tick = MathF.Min(seconds * TripTimeline.PerSecond, s.Time.Length);
        var m = s.Time.At(tick);
        var last = s.Stops.Count - 1;
        var run = at.BoxRight - at.BoxLeft + 6;
        int Px(float art) => (int)MathF.Floor(MathF.Floor(art) * u);
        int Py(float art) => (int)MathF.Ceiling((MathF.Ceiling(art) + page.Spare) * u);
        var full = new SKRectI(0, 0, info.Width, info.Height);
        var box = new SKRectI(Px(at.BoxLeft - 62), 0, Px(at.BoxRight + 12), Py(at.Foot));

        // ── Its pictures ──
        void Lay(ChipLayer layer, SKRectI area, object key, Action<ChipArt> paint, float shift = 0, float alpha = 1)
        {
            if (alpha <= 0) return;
            using var ink = alpha < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) } : null;
            c.Save();
            c.Translate(MathF.Round(shift * u), 0);
            layer.Draw(c, info, page, area, key, paint, ink);
            c.Restore();
        }
        void Box(int stop, float shift)
        {
            var (scene, count) = stop == 0 ? (s.Here, Filled(s.Here)) : stop == last ? (s.There, Filled(s.There) - s.Members.Count(x => x.To >= 0) + LandedHere(s, m.Landed))
                : (s.Here with { Title = s.Stops[stop].Name, Slots = [], Wall = s.Stops[stop].Wall, Before = null, After = null }, 0);
            Lay(layers.Boxes[stop], box, count, a => PaintBox(a, at, stop is 0 || stop == last ? scene with { Before = null } : scene, count, s.Stops[stop].Icon ?? NoPicture), shift);
        }
        void Rest(bool there, float shift) =>
            Lay(there ? layers.RestThere : layers.RestHere, box, 0, a =>
            {
                var scene = there ? s.There : s.Here;
                PaintBox(a, at, scene, Filled(scene));
                Standing(a.Canvas, a, at, scene, 0);
            }, shift);
        void Crowd(bool there, float alpha, float shift = 0) =>
            Lay(there ? layers.CrowdThere : layers.CrowdHere, box, 0, a => Standing(a.Canvas, a, at, there ? Without(s) : s.Leaving, 0), shift, alpha);

        if (first)
        {
            // What comes later is painted now, unseen: nothing stops on the way.
            c.Save();
            c.ClipRect(SKRect.Empty);
            for (var i = 0; i <= last; i++) Box(i, 0);
            Rest(false, 0);
            Rest(true, 0);
            Crowd(true, 1);
            c.Restore();
        }

        c.Clear(t.Page);
        Lay(layers.Ground, full, 0, a => Ground(a, page));
        var returning = m.Back > 0;
        if (returning)
        {
            Rest(false, -run * (1 - m.Back));
            Rest(true, run * m.Back);
        }
        else
        {
            for (var i = 0; i <= last; i++)
                if (MathF.Abs(i - m.Place) * run < run + 5) Box(i, (i - m.Place) * run);
            if (m.Grown < 1) Crowd(m.Place > 0, 1 - m.Grown);
        }

        // ── The panel ──
        var left = Px(at.X(at.Foot) - 4);
        Lay(layers.Head, new SKRectI(left, 0, info.Width, Py(112)), 0, a =>
        {
            a.Canvas.Save();
            using (var room = PanelRoom(at)) a.Canvas.ClipPath(room, SKClipOperation.Intersect, true);
            Ground(a, page);
            a.Canvas.Restore();
            if (s.Count == 1 && s.Shown is not null)
                PaintHead(a, at, s.Here with { Shown = s.Shown, Exp = null, HasCry = false, CanEdit = false }, default, picture: false);
            else TripTitle(a, at, s);
        });
        var here = !returning && m.Place < 0.5f && last > 0;
        var arrived = m.Place > last - 0.5f;
        Lay(layers.Sheet, new SKRectI(left, Py(88), info.Width, Py(at.Foot)), (here, arrived), a => TripSheet(a, at, s, here, arrived));

        // ── The disc: one party, the games, the other party ──
        var turn = returning ? TripTimeline.HalfTurn * (1 - m.Back) : m.Turn;
        var mix = returning ? 1 - m.Back : Math.Min(1, m.Place / last);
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
        var disc = new SKRectI(0, 0, Px(130), Py(at.Foot));
        void Picture(ChipLayer layer, string? game, float alpha)
        {
            if (DialPictures.Hero(game, Redraw) is { } hero) Lay(layer, disc, hero, a => { using var ring = RingRoom(); Hero(a, ring, hero); }, 0, alpha);
        }
        Picture(layers.HeroHere, s.Here.Game, 1 - mix);
        Picture(layers.HeroThere, s.There.Game, mix);

        page.Enter(c);
        var art = new ChipArt(c, page);
        void Party(SaveScene scene, float turned)
        {
            for (var i = 0; i < 6; i++)
                if (MathF.Abs(Dial.First + Dial.Step * (i + 0.5f) + turned) < 42) Member(art, scene, i, 0, turned);
        }
        Party(s.Here, -turn);
        if (returning) Party(s.There, TripTimeline.HalfTurn - turn);
        else
        {
            Party(s.There, (12 + last) * Dial.Step - turn);
            if (m.Lit > 0) art.Plate(Dial.Wedge(2, 9 * m.Lit, 3), DialPlate.Gloss, shadow: true);
            for (var i = 0; i <= last; i++)
            {
                var degrees = Dial.First + Dial.Step * (8.5f + i) - turn;
                if (MathF.Abs(degrees) > 42 || s.Stops[i].Icon is not { } icon) continue;
                var on = MathF.Abs(degrees + 5.5f) < 5;
                var spot = Dial.At(262 + (on ? 5 * m.Lit : 0), degrees);
                GameIcon(art, icon, spot.X, spot.Y, 28, on ? 1 : 0.55f);
            }
        }
        c.Restore();
        HubOver(c, info, page, 0);

        // ── The travellers, each in the drawing of the game it stands in ──
        c.Save();
        page.Enter(c);
        var landed = m.Landed >= s.Members.Count;
        if (landed) Together(art, s, last, at.Width - 7, 96);
        foreach (var i in Enumerable.Range(0, s.Members.Count).OrderBy(i => s.Group[i].Depth))
        {
            if (i >= m.Landed) Fly(art, at, s, i, m, tick, run);
        }
        if (m.Landed > 0 && !returning) Standing(c, art, at, OnlyLanded(s, m.Landed), 0);
        if (landed)
        {
            // Back to where it was on the player's page, as that page comes back.
            var (away, home) = (Spot(at, s.There, false, s.There.Cursor), Spot(at, s.Here, s.Here.OnTeam, s.Here.Cursor));
            if (returning) c.Translate(ChipArt.Round((away.X - home.X) * (1 - m.Back)), ChipArt.Round((away.Y - home.Y) * (1 - m.Back)));
            Cursor(art, at, returning ? s.Here : s.There);
        }
        c.Restore();

        var (battery, low) = BankChip.BatteryNow();
        _keys.Draw(c, info, page, new SKRectI(0, Py(at.Foot), info.Width, info.Height), (landed, battery, low),
            a => KeyBar(a, at, [("A", "Skip")], s.Subject, landed ? s.Arrived : s.OnItsWay, true, battery, low, _keyHits));
    }

    private static readonly Lazy<SKImage> NoIcon = new(() =>
    {
        using var clear = new SKBitmap(1, 1);
        clear.Erase(SKColors.Transparent);
        return SKImage.FromBitmap(clear);
    });
    private static SKImage NoPicture => NoIcon.Value;

    private static int Filled(SaveScene s) => s.Slots.Count(x => x.Species is not null);

    private static int LandedHere(TripScene s, int landed) => s.Members.Take(landed).Count(x => x.To >= 0);

    /// <summary>The other game's box before anyone lands in it.</summary>
    private static SaveScene Without(TripScene s)
    {
        var taken = s.Members.Select(x => x.To).ToHashSet();
        return s.There with { Slots = [.. s.There.Slots.Select((slot, i) => taken.Contains(i) ? slot with { Species = null } : slot)] };
    }

    /// <summary>Those of the other game's box who have just landed in it, and nobody else.</summary>
    private static SaveScene OnlyLanded(TripScene s, int landed)
    {
        var taken = s.Members.Take(landed).Select(x => x.To).ToHashSet();
        return s.There with { Slots = [.. s.There.Slots.Select((slot, i) => taken.Contains(i) ? slot : slot with { Species = null })], Locked = NoSlots };
    }

    private static readonly HashSet<int> NoSlots = [];

    private static SKPath PanelRoom(Dial at)
    {
        var path = new SKPath();
        path.MoveTo(at.X(120), 120);
        for (var y = 112f; y > at.Top - 8; y -= 8) path.LineTo(at.X(y), y);
        path.LineTo(at.Width + 20, at.Top - 8);
        path.LineTo(at.Width + 20, 120);
        path.Close();
        return path;
    }

    private static SKPath RingRoom()
    {
        var path = new SKPath();
        for (var d = -88; d <= 88; d += 4) { var p = Dial.At(Dial.Radius, d); if (d == -88) path.MoveTo(p); else path.LineTo(p); }
        for (var d = 88; d >= -88; d -= 4) path.LineTo(Dial.At(Dial.Hub + 2.5f, d));
        path.Close();
        return path;
    }

    /// <summary>A game's icon, its middle on a point.</summary>
    internal static void GameIcon(ChipArt a, SKImage icon, float x, float y, float side, float strength = 1)
    {
        var u = a.Page.Unit;
        using var ink = strength < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)) } : null;
        a.Canvas.DrawImage(icon, SKRect.Create(MathF.Round((x - side / 2) * u) / u, MathF.Round((y - side / 2) * u) / u, side, side), ChipArt.Soft, ink);
    }

    private void Fly(ChipArt a, Dial at, TripScene s, int index, TripMoment m, float tick, float run)
    {
        var member = s.Members[index];
        var last = s.Stops.Count - 1;
        var (grown, up) = s.Time.Of(index, tick);
        var ending = tick >= s.Time.Landing;
        var (slot, scene) = ending ? (member.After, s.There) : (member.Before, s.Here);
        var small = Tall(slot, scene.Bdsp);
        // From its slot, its place in the party, or the bar when it stands in another box.
        var bar = new SKPoint(at.BoxRight - 18 + Dial.E(23), 23);
        var start = ending ? member.To >= 0 ? at.Slot(member.To, scene.Slots.Count) : bar
            : member.From >= 0 ? at.Slot(member.From, scene.Slots.Count)
            : member.FromTeam >= 0 ? Dial.At(262, Dial.First + Dial.Step * (member.FromTeam + 0.5f)) : bar;
        var (dx, feet, _) = s.Members.Count == 1 ? (0, 258, 0) : s.Group[index];
        // The box leans in towards its foot: a group follows it, or its last one stands on the edge.
        var middle = (at.BoxLeft + at.BoxRight) / 2 + Dial.E(s.Members.Count == 1 ? 190 : feet) + 4 + dx;
        var x = start.X + (middle - start.X) * grown;
        var foot = start.Y + small / 2 + (feet - start.Y - small / 2) * grown - up;
        for (var i = (int)m.Place; i <= Math.Min(last, (int)MathF.Ceiling(m.Place)); i++)
        {
            a.Canvas.Save();
            if (m.Place > (int)m.Place)
            {
                // The edge between two boxes is where one drawing ends and the next begins.
                var edge = at.BoxLeft + (i == (int)m.Place ? i + 1 - m.Place : i - m.Place) * run;
                using var side = DialArt.Path(i == (int)m.Place ? Dial.Arc(-400, edge, at.Top - 10, at.Foot) : Dial.Arc(edge, at.Width + 400, at.Top - 10, at.Foot));
                a.Canvas.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
            }
            Drawn(a, member, slot, i, x, foot, small, grown, s.BigStep(i), scene.Bdsp);
            a.Canvas.Restore();
        }
    }

    /// <summary>One traveller between its box icon's height and its full one, its feet on a point.</summary>
    private void Drawn(ChipArt a, TripMember member, SlotSummary slot, int stop, float x, float foot, float small, float grown, float big, bool bdsp)
    {
        if (member.Art[stop] is not { } art)
        {
            var step = Step + (15 - Step) * grown;
            Mon(a, slot, x, foot - small * step / Step / 2, step, bdsp);
            return;
        }
        var u = a.Page.Unit;
        var full = art.Drawn.Height * big / 3;
        var h = small + (full - small) * grown;
        var w = art.Drawn.Width * h / art.Drawn.Height;
        a.Canvas.DrawImage(art.Image, SKRect.Create(art.Drawn.Left, art.Drawn.Top, art.Drawn.Width, art.Drawn.Height),
            SKRect.Create(MathF.Round((x - w / 2) * u) / u, MathF.Round((foot - h) * u) / u, w, h), h * u < art.Drawn.Height ? ChipArt.Soft : ChipArt.Nearest);
    }

    /// <summary>Those who arrived, in the panel's own picture place, as the other game draws them.</summary>
    private void Together(ChipArt a, TripScene s, int stop, float right, float foot)
    {
        if (s.Members.Count == 1)
        {
            var only = s.Members[0];
            if (only.Art[stop] is { } art)
            {
                var step = s.StepAt(stop, 272, 5);
                a.Picture(art.Image, art.Drawn, right - art.Drawn.Width * step / 6, foot, step, standing: true);
            }
            else Mon(a, only.After, right - 34, foot - 34, 9, s.There.Bdsp);
            return;
        }
        var k = MathF.Max(1, MathF.Round(s.BigStep(stop) * 0.5f));
        foreach (var i in Enumerable.Range(0, s.Members.Count).OrderBy(i => s.Group[i].Depth))
        {
            var (dx, feet, _) = s.Group[i];
            var (x, y) = (right - 62 + dx * 0.46f, foot - (268 - feet) * 0.46f);
            if (s.Members[i].Art[stop] is { } art) a.Picture(art.Image, art.Drawn, x, y, k, standing: true);
            else Mon(a, s.Members[i].After, x, y - 14, Step, s.There.Bdsp);
        }
    }

    private static void TripTitle(ChipArt a, Dial at, TripScene s)
    {
        var t = DialTone.Current;
        float X(float y, float more = 0) => at.X(y, more);
        SKColor[] types = s.Shown is { IsEgg: false } mon ? [.. mon.Types.Where(TypeFacts.IsValid).Select(x => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(x)))] : NoTypes;
        a.HeadBeamsOf(y => X(y), at.Top - 14, 112, types, 0);
        var text = ChipArt.Fit(s.Who, at.Width - X(34, 10) - 30, 24);
        var end = X(34, 10) + ChipArt.Measure(text, 24) + 6;
        a.Plate([new(X(6, 4), 8, 4), new(end, 8, 4), new(end + 9, 36, 4), new(X(36, 4), 36, 4)], DialPlate.Gloss, shadow: true);
        a.Text(text, X(34, 10), 22, t.Ink, 24, shade: Under);
    }

    /// <summary>From which box to which, and what the other game changed; the bright one is where it is.</summary>
    private static void TripSheet(ChipArt a, Dial at, TripScene s, bool here, bool arrived)
    {
        var t = DialTone.Current;
        const float top = 112;
        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > top; y -= 8) edge.Add(new(at.X(y), y));
        edge.Add(new(at.X(top), top));
        edge.Add(new(at.Width + 20, top));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        using var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
        a.Plate(panel, DialPlate.Flat(t.Panel));
        foreach (var (y, stop, title, word, lit) in new[] { (124f, s.Stops[0], s.Members.All(m => m.FromTeam >= 0) ? "Party" : s.Here.Title, "From", here), (174f, s.Stops[^1], s.There.Title, "To", arrived) })
        {
            a.Plate(DialArt.Bent(at, 8, at.Width - 6, y, y + 42, 4), lit ? DialPlate.Gloss : new(t.Dark, t.Dark, t.Line, 1), shadow: lit);
            if (stop.Icon is { } icon) GameIcon(a, icon, at.X(y + 20, 32), y + 21, 32, lit ? 1 : 0.6f);
            var x = at.X(y + 20, 56);
            var quiet = lit ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.12f) : t.Label;
            var name = lit ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f);
            var size = ChipArt.Measure(stop.Name, 20) <= at.Width - 14 - x ? 20 : 16;
            a.Text(ChipArt.Fit(stop.Name, at.Width - 14 - x, size), x, y + 14, name, size, shade: lit ? Under : t.Shade);
            a.Text(ChipArt.Fit(title, at.Width - 20 - ChipArt.Measure(word) - x), x, y + 32, quiet);
            a.Text(word, at.Width - 12, y + 32, quiet, align: SKTextAlign.Right);
        }
        a.Canvas.Save();
        a.Canvas.ClipPath(panel, SKClipOperation.Intersect, true);
        const float head = 238;
        a.Rect(at.X(head) - 10, head - 8, at.Width + 1, head + 8, t.Page);
        a.Say("-- Changes --", (at.X(head) + at.Width) / 2, head, t.Value, SKTextAlign.Center);
        var rows = Math.Max(1, (int)((at.Foot - 248) / 18));
        var changes = s.Changes.Count == 0 ? [("Nothing changes", "")] : s.Changes;
        for (var i = 0; i < Math.Min(rows, changes.Count); i++)
        {
            var y = 258 + i * 18;
            if (i % 2 == 0) a.Rect(at.X(y) - 10, y - 9, at.Width + 1, y + 9, t.Dark);
            var (label, value) = changes[i];
            a.Text(label, at.X(y, 10), y, t.Label);
            var from = MathF.Max(at.X(y, 10) + ChipArt.Measure(label) + 10, at.X(166, 72));
            a.Text(ChipArt.Fit(value, at.Width - 10 - from), from, y, t.Value);
        }
        a.Canvas.Restore();
        a.Outline(panel, t.Edge, 1.2f);
    }
}
