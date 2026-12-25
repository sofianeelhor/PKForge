using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The belt between the two Pokémon: a slice for each value, with one half for each of them.</summary>
internal sealed partial class ComparePoster
{
    /// <summary>One Pokémon's half of a slice.</summary>
    /// <param name="More">What follows under it (a move's power).</param>
    /// <param name="Ink">The colour it carries (a move's type).</param>
    /// <param name="Nature">1 for the stat its nature raises, -1 for the one it lowers.</param>
    private readonly record struct Side(string Value, string? More = null, SKColor? Ink = null, int Nature = 0);

    /// <summary>One slice of the belt.</summary>
    /// <param name="Shift">How far the line leaves its middle, of 30: over 0 toward the lower one, so the upper one is ahead.</param>
    /// <param name="Line">False where nothing can be said: a value one of them doesn't have.</param>
    private sealed record Slice(string Label, Side Upper, Side Lower, float Shift = 0, bool Same = false, bool Line = true, SKColor? Ink = null, float Weight = 1);

    /// <summary>One page of the belt; <c>Words</c>: its slices are as wide as what they say.</summary>
    /// <param name="Said">What the key bar tells there instead of the chosen one's name.</param>
    private sealed record Sheet(ComparePage Page, string Tab, IReadOnlyList<Slice> Slices, bool Words = false, string? Said = null);

    private static readonly string[] LongStats = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];

    private Sheet[] Sheets() => [.. _model.Pages.Select(page =>
    {
        var section = _model[page];
        return page switch
        {
            // The species is only worth a slice when it says something the names don't.
            ComparePage.Profile => new Sheet(page, section.Title, [.. section.Rows.Where(r => r.Label != "Species" || _model.ShowsSpecies).Select(Word)], Words: true),
            ComparePage.Origin => new Sheet(page, section.Title, [.. section.Rows.Select(Word)], Words: true),
            ComparePage.Moves => new Sheet(page, section.Title, [.. _model.MovePairs.Select(p => new Slice("", Move(p.Left), Move(p.Right),
                Same: p.Shared || p is { Left: null, Right: null }, Line: p is not { Left: null, Right: null }))]),
            _ => Numbers(section),
        };
    })];

    /// <summary>A row of words. The line goes on beside a value one of them doesn't have: here its middle only parts the two.</summary>
    private static Slice Word(CompareRow row) => new(row.Label, new(row.Left), new(row.Right),
        Shift: row.Edge switch { CompareEdge.Left => 20, CompareEdge.Right => -20, _ => 0 },
        Same: row.Edge == CompareEdge.Same || row is { Left: MonComparison.Missing, Right: MonComparison.Missing });

    private static Side Move(SummaryMove? move) => move is null ? new(MonComparison.Missing)
        : new(move.Name, move.Power > 0 ? $"Power {move.Power}, {move.MaxPP} PP" : $"{move.MaxPP} PP", TypeInk(move.Type));

    private Sheet Numbers(CompareSection section)
    {
        // Three figures leave no room for a stat's whole name; where there is, HP gives some of its own.
        var brief = section.Bars.Any(b => !b.IsTotal && Math.Max(b.Left ?? 0, b.Right ?? 0) > 99);
        return new(section.Page, section.Title, [.. section.Bars.Select((bar, i) => new Slice(bar.IsTotal || brief ? bar.Label : LongStats[i], new(Number(bar.Left), Nature: bar.LeftNature), new(Number(bar.Right), Nature: bar.RightNature),
            bar.Lead * 30, bar.Edge == CompareEdge.Same, bar.Edge != CompareEdge.None, bar.IsTotal ? null : DialShapes.StatInks[i],
            bar.IsTotal ? 1.22f : brief ? 1 : i == 0 ? 0.76f : 1.05f))], Said: Scale(section));
    }

    /// <summary>What must be said before two numbers are read against each other.</summary>
    private string? Scale(CompareSection section) => !section.OneScale ? "Not the same scale"
        : section.Page != ComparePage.Stats || Head(0).Level is not { } a || Head(1).Level is not { } b || a == b ? null
        : _model.StatsLevel is { } level ? $"Both at Lv. {level}" : "Each at its own level";

    private static string Number(int? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? MonComparison.Missing;

    // ── Painting ───────────────────────────────────────────────────────────

    private const float Pad = 17, Apart = 0.06f, Travel = 13 / 30f;

    private void PaintBelt(ChipArt a, Belt belt, Sheet sheet)
    {
        var t = DialTone.Current;
        var (wheel, radius, from, to) = belt;
        var come = DialShapes.Settle(At("belt"));
        using (var under = DialArt.Path(wheel.Slice(belt.Inner - 3, belt.Outer + 3, from - 3, to + 3, 0)))
            a.Plate(under, DialPlate.Flat(PksmPaint.Mix(t.Dark, t.Page, 0.35f)));

        var slices = sheet.Slices;
        var words = sheet.Words ? WordsOf(slices, MathF.PI / 180 * radius * (to - from)) : default;
        var weights = sheet.Words ? words.Widths : [.. slices.Select(s => s.Weight)];
        var step = (to - from) / weights.Sum();
        var line = At("line") * (slices.Count * 0.55f + 0.6f);
        var same = _model.Copies || slices.All(s => s.Same || !s.Line);
        var start = from - (1 - come) * (to - from) * 1.05f;
        List<List<SKPoint>> cuts = [[]];
        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            var (d0, d1) = (start + Apart, start + weights[i] * step - Apart);
            start += weights[i] * step;
            if (d1 < from - 4) continue;
            var weighed = Math.Clamp((line - i * 0.55f) / 0.6f, 0, 1);
            var middle = radius - slice.Shift * Travel * DialShapes.Spring(weighed);
            var part = new Part(wheel, belt.Inner, middle, belt.Outer, d0, d1, words.Size);
            if (_model.Copies) Whole(a, part, slice, sheet.Words);
            else Halves(a, part, slice, sheet.Words, DialShapes.Spring(weighed) > 0.4f);
            if (!slice.Line) { cuts.Add([]); continue; }
            for (var j = 0; j <= 6; j++) cuts[^1].Add(wheel.At(middle, d0 + (d1 - d0) * j / 6));
        }
        if (!same)
            foreach (var cut in cuts.Where(c => c.Count > 1))
            {
                using var path = new SKPath();
                path.AddPoly([.. cut], close: false);
                a.Outline(path, PksmPaint.Mix(t.Dark, t.Page, 0.35f), 5.4f);
                a.Outline(path, t.Rim, 2.8f);
            }
        foreach (var r in new[] { belt.Outer + 3, belt.Inner - 3 })
        {
            using var rim = wheel.Arc(r, from - 3, to + 3);
            a.Outline(rim, t.Edge, 1.2f);
        }
    }

    /// <summary>
    /// How wide the slices of a page of words are, and how large its words: every slice as wide as
    /// what it says, the room left shared out. A value too long goes on two lines, then is cut.
    /// </summary>
    private static (float[] Widths, float Size) WordsOf(IReadOnlyList<Slice> slices, float length)
    {
        foreach (var (size, lines) in new[] { (16f, 1), (12f, 1), (12f, 2) })
        {
            float[] widths = [.. slices.Select(s => MathF.Max(ChipArt.Measure(s.Label), new[] { s.Upper.Value, s.Lower.Value }
                .Max(v => s.Shift != 0 ? ChipArt.Measure(v, 20) : Lines(v, lines).Max(l => ChipArt.Measure(l, size)))) + Pad)];
            var left = length - widths.Sum();
            if (left < 0 && lines == 1) continue;
            return (left >= 0 ? [.. widths.Select(w => w + left / slices.Count)] : [.. widths.Select(w => w * length / widths.Sum())], size);
        }
        return ([.. slices.Select(_ => 1f)], 12);
    }

    /// <summary>A value on one line, or broken at the space nearest its middle.</summary>
    private static string[] Lines(string value, int most)
    {
        if (most < 2) return [value];
        var at = -1;
        for (var i = value.IndexOf(' '); i > 0; i = value.IndexOf(' ', i + 1))
            if (at < 0 || Math.Abs(i - value.Length / 2) < Math.Abs(at - value.Length / 2)) at = i;
        return at < 0 ? [value] : [value[..at], value[(at + 1)..]];
    }

    /// <summary>A slice's place: its edges, where the line cuts it, and its two ends.</summary>
    private readonly record struct Part(DialWheel Wheel, float Inner, float Middle, float Outer, float From, float To, float Size)
    {
        /// <summary>Paints in one of its halves, or across both, the origin in its middle and x along it; tells its half width and half height.</summary>
        public void Within(ChipArt a, float inner, float outer, Action<float, float> paint)
        {
            var r = (inner + outer) / 2;
            // What the screen's right edge takes from the last one isn't its to write on.
            var edge = (a.Page.Width - 3 - Wheel.X) / r;
            var to = edge is > -1 and < 1 ? Math.Clamp(-MathF.Acos(edge) * 180 / MathF.PI, To - (To - From) * 0.15f, To) : To;
            var (wide, high) = (MathF.PI / 180 * r * (to - From) / 2, (outer - inner) / 2);
            var tilt = (From + to) / 2 + 90;
            a.Around(Wheel.At(r, (From + to) / 2), MathF.Abs(tilt) < 0.05f ? 0 : tilt, () => paint(wide, high));
        }
    }

    /// <summary>One slice: the upper one's half and the lower one's, the winner's iced once it is weighed.</summary>
    private void Halves(ChipArt a, Part part, Slice slice, bool words, bool lit)
    {
        var t = DialTone.Current;
        for (var side = 0; side < 2; side++)
        {
            var upper = side == 0;
            var (r0, r1) = upper ? (part.Middle + 1.2f, part.Outer) : (part.Inner, part.Middle - 1.2f);
            var ranked = slice.Shift != 0 && lit;
            var ahead = ranked && slice.Shift > 0 == upper;
            // What they share stays dark where the page is made of words: what differs is what one looks for.
            var quiet = slice.Same && (words || slice.Label.Length == 0) || ranked && !ahead;
            a.Plate(part.Wheel.Slice(r0, r1, part.From, part.To), ahead ? DialPlate.Gloss : quiet ? DialPlate.Rest : DialPlate.Cold);
            var half = upper ? slice.Upper : slice.Lower;
            var ink = ahead ? t.Ink : ranked || half.Value == MonComparison.Missing ? t.Faint : quiet ? t.Value : t.Ink;
            var label = ahead ? t.Ink : quiet ? t.Label : t.ColdInk;
            part.Within(a, r0, r1, (wide, high) =>
            {
                if (slice.Label.Length == 0) MoveIn(a, half, wide, high, ink, label);
                else if (words) WordsIn(a, upper ? slice.Label : "", half.Value, wide, high, part.Size, ink, label, slice.Shift != 0);
                else NumberIn(a, upper ? slice.Label : "", half, wide, high, ahead ? 28 : ranked ? 20 : 24, ink, label, upper ? slice.Ink : null);
            });
        }
    }

    /// <summary>A slice of two exact copies: one plate, and each value once.</summary>
    private void Whole(ChipArt a, Part part, Slice slice, bool words)
    {
        var t = DialTone.Current;
        a.Plate(part.Wheel.Slice(part.Inner, part.Outer, part.From, part.To), DialPlate.Cold);
        part.Within(a, part.Inner, part.Outer, (wide, high) =>
        {
            if (slice.Label.Length == 0) MoveIn(a, slice.Upper, wide, high * 0.6f, t.Ink, t.ColdInk);
            else if (words) WordsIn(a, slice.Label, slice.Upper.Value, wide, 21, part.Size, t.Ink, t.ColdInk, false);
            else NumberIn(a, slice.Label, slice.Upper, wide, high, 28, t.Ink, t.ColdInk, slice.Ink);
        });
    }

    private static void NumberIn(ChipArt a, string label, Side side, float wide, float high, float size, SKColor ink, SKColor labelInk, SKColor? own)
    {
        var value = side.Value;
        var room = wide * 2 - 10 - (label.Length > 0 ? ChipArt.Measure(label) + (own is null ? 10 : 12) : 0);
        size = MathF.Min(size, value.Length > 2 ? size - 4 : size);
        size = DialShapes.SizeFor(value, room, size);
        a.Say(value, wide - 7, 1, ink, SKTextAlign.Right, size);
        if (side.Nature != 0) a.Glyph(side.Nature > 0 ? DialArt.Up : DialArt.Down, wide - 13, side.Nature > 0 ? -high + 3 : high - 6, side.Nature > 0 ? DialShapes.GoodInk : DialShapes.BadInk);
        if (own is { } color) a.Rect(-wide + 4, -high + 6, -wide + 8, high - 6, color);
        if (label.Length > 0) a.Say(label, -wide + (own is null ? 7 : 12), 1, labelInk);
    }

    private static void WordsIn(ChipArt a, string label, string value, float wide, float high, float size, SKColor ink, SKColor labelInk, bool number)
    {
        var x = -wide + 8;
        var room = wide * 2 - 12;
        if (number) size = high > 20 ? 20 : 16;
        var lines = ChipArt.Measure(value, size) <= room ? [value] : Lines(value, 2);
        var top = label.Length > 0 ? 6f : 0;
        if (label.Length > 0) a.Say(ChipArt.Fit(label, room), x, -high + 9, labelInk);
        for (var i = 0; i < lines.Length; i++)
            a.Say(ChipArt.Fit(lines[i], room, size), x, top + (i - (lines.Length - 1) / 2f) * (size + 1), ink, size: size);
    }

    private static void MoveIn(ChipArt a, Side move, float wide, float high, SKColor ink, SKColor soft)
    {
        if (move.Ink is { } color) a.Rect(-wide + 5, -high + 6, -wide + 9, high - 6, color);
        var room = wide * 2 - 22;
        if (move.More is null) { a.Say(move.Value, -wide + 15, 0, ink); return; }
        a.Say(ChipArt.Fit(move.Value, room), -wide + 15, -7, ink, size: DialShapes.SizeFor(move.Value, room, 16));
        a.Say(move.More, -wide + 15, 9, soft);
    }
}
