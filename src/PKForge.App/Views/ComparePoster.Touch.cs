using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The poster for two thumbs: half of each Pokémon on either side of the line, which steps toward the weaker one
/// at every value. The left thumb turns the pages, a finger chooses a half, and the right thumb acts on the one
/// at the head of its wheel.
/// </summary>
internal sealed partial class ComparePoster
{
    private const float RowsTop = 61;

    private readonly TouchWheel _where = new("where", false);
    private DeedWheel? _wheel;
    private DeedWheel Wheel => _wheel ??= new(Redraw);

    private static string IconOf(ComparePage page) => page switch
    {
        ComparePage.Profile => "art_info", ComparePage.IVs => "ivs", ComparePage.EVs => "px_train", ComparePage.Stats => "art_stats",
        ComparePage.Base => "px_level", ComparePage.Moves => "art_moves", _ => "art_origin",
    };

    private IReadOnlyList<Deed> Deeds()
    {
        var can = _table.ActionsFor(_focus);
        Deed Of(CompareWish wish, string name, string icon) => can.FirstOrDefault(c => c.Wish == wish) is { } row
            ? new(row.Name, row.Icon, () => Grant(wish), wish == CompareWish.Release) : new(name, icon, null);
        if (Wheel.More) return [Of(CompareWish.Release, "Release", "art_release"), Of(CompareWish.Lock, "Lock", "art_lock"), Wheel.Rest(true)];
        var rest = can.Any(c => c.Wish is CompareWish.Lock or CompareWish.Release);
        return [Of(CompareWish.Edit, "Edit", "art_edit"), new("Summary", "art_info", () => Run(SummaryAsync)), Of(CompareWish.Move, "Move", "px_move"),
            Of(CompareWish.Send, "Send", "px_send"), new("Another", "px_reverse", _table.TakesMore ? () => End(CompareWish.Another) : null),
            Wheel.Rest(rest || !_model.Copies)];
    }

    private void Grant(CompareWish wish)
    {
        // Its list is read again: what could be done may have changed since it was painted.
        if (_table.ActionsFor(_focus).All(c => c.Wish != wish)) return;
        if (_table.DoHere(_focus, wish) is not { } said) { End(wish); return; }
        Tell(said);
        Redraw();
    }

    private void PressTouch(PadButton button)
    {
        _acts = null;
        if (!Wheel.Press(button, Deeds())) PressPoster(button);
    }

    protected override void Swiped(int way)
    {
        if (!Wheel.More) Turn((_tab + way + _sheets.Length) % _sheets.Length);
    }

    // ── The page ───────────────────────────────────────────────────────────

    /// <summary>What stands on both sides: the open page, or what each does better while the rest is open.</summary>
    private Sheet Shown()
    {
        if (!Wheel.More || _model.Copies) return _sheets[_tab];
        static Side At(IReadOnlyList<string> said, int i) => new(i < said.Count ? said[i] : i == 0 ? "Nothing better" : "");
        return new(ComparePage.Profile, "", [.. Enumerable.Range(0, Math.Max(1, _better.Max(b => b.Count))).Select(i =>
            new Slice("", At(_better[0], i), At(_better[1], i), Line: false))], Words: true);
    }

    /// <summary>Where the page's rows are, and its two sides: the panel between them gives some of its width to a page of words.</summary>
    private readonly record struct Sides(TouchPage P, int Count, float Side)
    {
        public float Pitch => MathF.Min(72, (P.Height - RowsTop - 3) / Math.Max(1, Count));
        public float First => RowsTop + (P.Height - RowsTop - 3 - Pitch * Count) / 2;
        public (float Top, float Bottom) this[int i] => (MathF.Round(First + i * Pitch), MathF.Round(First + (i + 1) * Pitch) - 3);
        public float Left(float y) => Side + P.E(y);
        public float Right(float y) => P.Width - Side - P.E(y);
        public float Cut(float y) => P.Width / 2 + 12 + P.E(y);
    }

    protected override bool PaintTouch(TouchArt a)
    {
        a.Ground();
        var p = a.P;
        var sheet = Shown();
        var rows = new Sides(p, sheet.Slices.Count, sheet.Words ? 304 : sheet.Page == ComparePage.Moves ? 288 : 256);
        // How far each row is weighed: 0 before the line steps there, 1 once it has.
        var line = At("line") * (sheet.Slices.Count * 0.55f + 0.6f);
        float Weighed(int i) => DialShapes.Spring(Math.Clamp((line - i * 0.55f) / 0.6f, 0, 1));
        var shifts = sheet.Slices.Select((s, i) => s.Shift == 0 ? 0 : MathF.Sign(s.Shift) * Math.Clamp(MathF.Abs(s.Shift) / 30 * 28, 9, 26) * Weighed(i)).ToArray();
        var middle = new SKRect(70, 0, p.Width - 70, p.Height + 1);

        a.Layer("poster", rows, b => Poster(b, rows), middle);
        if (Playing("line") || Playing("in")) Stage(a, rows, shifts);
        else a.Layer("stage", (rows, _tab, Wheel.More, _focus), b => Stage(b, rows, shifts), middle);

        // A finger on a half chooses it; its words stand on it too.
        for (var side = 0; side < 2; side++)
        {
            var which = side;
            a.Hit(side == 0 ? TouchPage.Band(y => 143 + p.E(y), rows.Cut, 0, p.Height, 0) : TouchPage.Band(y => rows.Cut(y) + 1, y => p.Width - 143 - p.E(y), 0, p.Height, 0), () => Choose(which));
        }

        var lit = sheet.Slices.Select((_, i) => Weighed(i) > 0.4f).ToArray();
        a.Layer("rows", (rows, _tab, Wheel.More, string.Concat(lit.Select(l => l ? '1' : '0'))), b =>
        {
            for (var i = 0; i < sheet.Slices.Count; i++)
                for (var side = 0; side < 2; side++) Row(b, rows, sheet, i, side, lit[i]);
        }, middle);

        _where.Paint(a, [.. _sheets.Select((s, i) => new TouchSlice(s.Tab, IconOf(s.Page), () => { Wheel.Reset(); Turn(i); Redraw(); }, i == _tab && !Wheel.More ? TouchLook.Lit : TouchLook.Cold))], "pages");
        Wheel.Paint(a, Deeds());
        var one = Head(_focus);
        Trips.Crown(a, one.Name, (one.Look, one.IsEgg), () => one.IsEgg ? Body(_focus) : Small(one.Look), () => Focus(1 - _focus));
        for (var side = 0; side < 2; side++)
        {
            var (which, mon, shown) = (side, Head(side), _table.Entries[side].Summary);
            Trips.Named(a, side == 0, side == _focus, new(mon.Name, mon.Gender, mon.Shiny, mon.Level, mon.Where, mon.Legal == false), () => Choose(which),
                CryButton.Shows(shown.Species, shown.Form, shown.Generation, shown.Traits.Gigantamax, shown.IsEgg) ? () => Run(() => CryAsync(which)) : null);
        }
        var said = _model.Copies ? "Exact copies" : Wheel.More ? "What each does better" : sheet.Said;
        if (said is not null) Trips.Said(a, said, p.Width / 2, 13);
        a.Back(() => { if (Wheel.More) Wheel.Show(false); else Leave(); });
        return true;
    }

    // ── The two halves ─────────────────────────────────────────────────────

    private static readonly (float, float, float, int)[] HalfBands = [(0, 40, 1.2f, 1), (50, 9, 0.9f, 1), (68, 34, 1.05f, 2), (112, 8, 0.8f, 2)];

    private void Poster(TouchArt a, Sides rows)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        d.Inside(TouchPage.Band(rows.Left, rows.Right, -4, p.Height + 4, 0), () =>
        {
            d.Rect(130, 0, p.Width - 130, p.Height + 1, t.Panel);
            var wide = (p.Width / 2 + 12 - 256) / 156;
            d.Beams(y => 274 + p.E(y), 0, p.Height, HalfBands, TypeInks(0), 0.6f, 0, wide);
            d.Beams(y => p.Width / 2 + 38 + p.E(y), 0, p.Height, HalfBands, TypeInks(1), 0.6f, 0, wide);
        });
        foreach (var edge in (Func<float, float>[])[rows.Left, rows.Right])
        {
            using var rim = Curve(-4, p.Height + 4, edge);
            d.Outline(rim, t.Edge, 1.2f);
        }
    }

    private void Stage(TouchArt a, Sides rows, float[] shifts)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        // The line, from the page's top to its foot: one clean step where a row begins.
        List<DialPoint> cut = [new(rows.Cut(-6), -6)];
        for (var i = 0; i < rows.Count; i++)
        {
            var (top, bottom) = (i == 0 && shifts[0] == 0 ? -6 : rows[i].Top - 1.5f, i == rows.Count - 1 ? p.Height + 6 : rows[i].Bottom + 1.5f);
            if (i == 0) for (var y = -6f; y < top; y += 6) cut.Add(new(rows.Cut(y), y));
            if (i == 0) cut.Add(new(rows.Cut(top), top));
            for (var y = top; y < bottom; y += 6) cut.Add(new(rows.Cut(y) + shifts[i], y));
            cut.Add(new(rows.Cut(bottom) + shifts[i], bottom));
        }
        var whole = _model.Copies;
        var come = DialShapes.Settle(At("in"));
        for (var side = 0; side < 2; side++)
        {
            if (whole && side != _focus) continue;
            DialPoint[] half = whole ? TouchPage.Band(rows.Left, rows.Right, -4, p.Height + 4, 0)
                : side == 0 ? [.. cut, .. Enumerable.Reverse(Down(-6, p.Height + 6, rows.Left))] : [.. cut, .. Enumerable.Reverse(Down(-6, p.Height + 6, rows.Right))];
            var which = side;
            d.Inside(half, () =>
            {
                if (Body(which) is { } body) Half(a, body, which, (1 - come) * (which == 0 ? -140 : 140) + Cry(which).Shake);
                // The one that isn't chosen steps back into the page.
                if (!whole && which != _focus) d.Rect(130, 0, p.Width - 130, p.Height + 1, t.Dark.WithAlpha(0x99));
            });
        }
        if (whole) return;
        using var line = new SKPath();
        line.AddPoly([.. cut.Select(c => new SKPoint(c.X, c.Y))], close: false);
        d.Outline(line, t.Shade, 5.4f);
        d.Outline(line, t.Rim, 2.8f);
    }

    /// <summary>
    /// A Pokémon behind its half of the window. Two of one kind make one Pokémon across the line; two others each
    /// show their face, looking at each other.
    /// </summary>
    private void Half(TouchArt a, DialBody body, int side, float slide)
    {
        var p = a.P;
        var step = Trips.Fit(a, body, 420, p.Height + 60, (Head(side).IsEgg ? 8 : 12) * MathF.Min(1.5f, p.Height / TouchPage.Tall));
        var (u, centre) = (step / 3, p.Width / 2 - 2);
        var face = Face(side, body);
        var turned = false;
        if (Head(0).Look with { Shiny = false } != Head(1).Look with { Shiny = false } && !_model.Copies)
        {
            var (width, spread) = (body.Drawn.Width, (p.Width / 2 + 12 - 256) / 2);
            turned = face.Turns && (side == 0) != face.LooksRight;
            var x = (turned ? width - face.X : face.X) * u;
            // Its face in the middle of its half, without leaving a hole at the line.
            var at = p.Width / 2 + p.E(face.Y * u + p.Height - 6 - body.Drawn.Height * u) + (side == 0 ? -spread * 0.72f : spread * 1.05f);
            centre = at - x + width * u / 2;
        }
        a.A.Body(body, new(centre + slide, p.Height - 6), step, turned);
    }

    // ── What is compared ───────────────────────────────────────────────────

    /// <summary>One value of one of them. The better one stands further out and brighter; what they share stays quiet.</summary>
    private void Row(TouchArt a, Sides rows, Sheet sheet, int i, int side, bool lit)
    {
        var slice = sheet.Slices[i];
        var half = side == 0 ? slice.Upper : slice.Lower;
        var (t, d, p, first) = (DialTone.Current, a.A, a.P, side == 0);
        var (y0, y1) = rows[i];
        var (mid, words) = ((y0 + y1) / 2, sheet.Words);
        var ranked = slice.Shift != 0 && lit;
        var ahead = ranked && slice.Shift > 0 == first;
        var quiet = ranked && !ahead || half.Value is MonComparison.Missing or "" || Wheel.More && _better[side].Count == 0 || slice.Same && (words || slice.Label.Length == 0) && !_model.Copies;
        var plain = !quiet && !ahead && !words && slice.Label.Length > 0;
        var o = ahead ? 9 : -3;
        // Nothing here is touched for itself, so nothing has a rim.
        var look = quiet ? DialPlate.Flat(t.Dark) : plain ? new DialPlate(PksmPaint.Mix(t.ColdTop, t.Dark, 0.45f), PksmPaint.Mix(t.ColdBottom, t.Dark, 0.45f), null, 0) : new DialPlate(t.ColdTop, t.ColdBottom, null, 0);
        float Out(float y) => first ? 143 + p.E(y) : p.Width - 143 - p.E(y);
        float In(float y) => first ? rows.Left(y) + o : rows.Right(y) - o;
        d.Plate(first ? TouchPage.Band(Out, In, y0, y1) : TouchPage.Band(In, Out, y0, y1), look, shadow: ahead);

        if (half.Value.Length == 0) return;
        var faded = ranked && !ahead || half.Value == MonComparison.Missing || Wheel.More && _better[side].Count == 0;
        var (ink, soft) = (faded ? t.Faint : quiet || plain ? t.Value : t.Ink, faded ? t.Faint : quiet || plain ? t.Label : t.ColdInk);
        var (way, outer) = (first ? 1 : -1, first ? SKTextAlign.Left : SKTextAlign.Right);
        var edge = Out(mid);
        if ((half.Ink ?? slice.Ink) is { } color)
        {
            var x = edge + way * 7;
            d.Rect(MathF.Min(x, x + way * 4), y0 + 8, MathF.Max(x, x + way * 4), y1 - 8, faded ? PksmPaint.Mix(color, t.Dark, 0.45f) : color);
        }
        var from = edge + way * (half.Ink is null && slice.Ink is null ? 9 : 17);
        var room = MathF.Abs(In(mid) - from) - 8;
        if (slice.Label.Length > 0 && !words)
        {
            d.Text(slice.Label, from, mid + 1, soft, align: outer, shade: t.Shade);
            var (value, size) = TouchArt.Sized(half.Value, room - ChipArt.Measure(slice.Label) - 4);
            var x = In(mid) - way * 10;
            d.Text(value, x, mid + 1, ink, size, first ? SKTextAlign.Right : SKTextAlign.Left, t.Shade);
            if (half.Nature != 0)
                d.Glyph(half.Nature > 0 ? DialArt.Up : DialArt.Down, x - way * (ChipArt.Measure(value, size) + 9) - 3, mid - 2, half.Nature > 0 ? DialShapes.GoodInk : DialShapes.BadInk);
            return;
        }
        // A name of one line is larger where it has the room.
        var name = words ? slice.Label : half.More ?? "";
        var lines = TouchArt.Words(half.Value, room, y1 - y0 > (name.Length > 0 ? 46 : 28) ? 2 : 1);
        var tall = lines.Count == 1 && ChipArt.Measure(half.Value, 16) <= room && y1 - y0 >= 36 ? 16 : 12;
        var pitch = tall + 2;
        var y = mid - (lines.Count * pitch + (name.Length > 0 ? 14 : 0)) / 2 + 1;
        if (words && name.Length > 0) { d.Text(ChipArt.Fit(name, room), from, y + 7, soft, align: outer, shade: t.Shade); y += 14; }
        foreach (var text in lines) { d.Text(text, from, y + pitch / 2f, ink, tall, outer, t.Shade); y += pitch; }
        if (!words && name.Length > 0) d.Text(ChipArt.Fit(name, room), from, y + 7, soft, align: outer, shade: t.Shade);
    }
}
