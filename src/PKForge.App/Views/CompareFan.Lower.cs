using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The fan on the lower screen, all touch: everybody's values at once, the best one first.
internal sealed partial class CompareFan
{
    private const float LowTop = 32;
    // The seven columns: each one stands under its name.
    private static readonly float[] Columns = [120, 158.5f, 197, 235.5f, 274, 312.5f, 360];
    private static readonly float[] Edges = [100.5f, 139, 177.5f, 216, 254.5f, 293, 332, 387];

    /// <summary>A touch down here never answers what is asked above: it only sends the question away.</summary>
    private Action Low(Action act) => () => { if (_asking is not null) CloseAsk(); else act(); };

    protected override void PaintLower(ChipArt a) =>
        Keep(a, "low", (_page, _chosen, Row, string.Join(',', _order), string.Join(',', _kept.Order()), _model), Everybody);

    private void Everybody(ChipArt a)
    {
        var w = a.Page.Width;
        Heads(a, w);
        a.Banner(_model[_page].Title, -9, 3, LowTop, DialPlate.Cold, 24, room: 70);
        var tall = 324 + a.Page.Spare;
        // The wheel of this screen: its middle is far to the left, each row is one of its slices.
        var wheel = new DialWheel(-326, 38 + tall / 2);
        const float rim = 420;
        var half = MathF.Asin(tall / 2 / rim) * 180 / MathF.PI;
        var step = (2 * half - 1) / Count;
        // The words of all stand in the same columns, in larger letters where the rows are tall and everything fits.
        var words = _page == ComparePage.Moves ? _model.Mons.SelectMany(m => m.AllMoves).All(m => ChipArt.Measure(m.Name, 16) < 116) : !OnNumbers && Shared(16, out _);
        var letters = Count <= 4 && words ? 16 : 12;
        float[] columns = [];
        if (!OnNumbers && _page != ComparePage.Moves) Shared(letters, out columns);
        for (var pass = 0; pass < 2; pass++)
            for (var place = 0; place < Count; place++)
            {
                var mon = _order[place];
                if (mon == _chosen != (pass == 1)) continue;
                var from = -half + 0.5f + step * place + 0.16f;
                Line(a, wheel, rim, mon, from, from + step - 0.32f, w, columns, letters);
            }
    }

    /// <summary>What the rows are about, one joined strip: a tap ranks everybody on it.</summary>
    private void Heads(ChipArt a, float w)
    {
        var t = DialTone.Current;
        var names = OnNumbers ? [.. _model[_page].Numbers.Select(n => n.Label)]
            : _page == ComparePage.Moves ? [.. Enumerable.Range(0, 4).Select(i => MoveAt(i)?.Name ?? MonComparison.Missing)] : _model[_page].Words.Select(r => r.Label).ToArray();
        float[] edges = OnNumbers ? Edges : Shares(names, 100, w - 26);
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < names.Length; i++)
            {
                var on = i == Row;
                if (on != (pass == 1)) continue;
                var (y0, y1) = on ? (3f, LowTop) : (6f, LowTop - 2);
                var shape = DialArt.Lean(edges[i] - 3, edges[i + 1] - 3, y0, y1, (y1 - y0) * 0.24f, 3);
                a.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                var middle = OnNumbers ? Columns[i] : (edges[i] + edges[i + 1]) / 2 + 0.5f;
                var ink = OnNumbers ? _model[_page].Numbers[i].IsTotal ? t.Best : DialShapes.StatInks[i]
                    : _page == ComparePage.Moves && MoveAt(i) is { } move && TypeFacts.IsValid(move.Type) ? InfoKit.TypeColor(move.Type).ToSKColor() : (SKColor?)null;
                a.Say(ChipArt.Fit(names[i], edges[i + 1] - edges[i] - 9), middle, ink is null ? 18 : 16, on ? t.Ink : t.ColdInk, SKTextAlign.Center);
                if (ink is { } color) a.Rect(middle - 8, 24, middle + 8, 27, color);
                var row = i;
                Tap(shape, Low(() => Rank(row)));
            }
    }

    /// <summary>The edges of plates that share a width by what is written on them.</summary>
    private static float[] Shares(IReadOnlyList<string> names, float left, float right)
    {
        float[] needs = [.. names.Select(n => ChipArt.Measure(n) + 12)];
        var spare = (right - left - needs.Sum()) / needs.Length;
        var scale = spare < 0 ? (right - left) / needs.Sum() : 1;
        var edges = new float[names.Count + 1];
        edges[0] = left;
        for (var i = 0; i < names.Count; i++) edges[i + 1] = edges[i] + needs[i] * scale + MathF.Max(0, spare);
        return edges;
    }

    private void Line(ChipArt a, DialWheel wheel, float rim, int mon, float from, float to, float w, float[] columns, int small)
    {
        var t = DialTone.Current;
        var who = _model.Mons[mon];
        var on = mon == _chosen;
        var outward = on ? 7 : 0;
        float Edge(float y) => wheel.X + MathF.Sqrt(rim * rim - (y - wheel.Y) * (y - wheel.Y));
        var (y0, y1) = (wheel.At(rim, from).Y + 0.5f, wheel.At(rim, to).Y - 0.5f);
        var middle = (y0 + y1) / 2;
        float End(float y) => Edge(y) + w - 105;

        var plate = new DialPoint[18];
        for (var i = 0; i <= 8; i++)
        {
            var round = i is 0 or 8 ? 4 : 0;
            var y = y0 + (y1 - y0) * i / 8;
            plate[i] = new(End(y), y, round);
            y = y1 + (y0 - y1) * i / 8;
            plate[9 + i] = new(Edge(y) + 3 + outward, y, round);
        }
        a.Plate(plate, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        Tap(plate, Low(() => { if (mon == _chosen) Summary(); else Choose(mon); }));

        using var window = DialArt.Path(wheel.Slice(300, rim - 2 + outward, from, to, 4));
        a.Plate(window, DialPlate.Flat(t.Panel), shadow: on);
        a.Inside(window, () =>
        {
            Beams(a, wheel, TypesOf(who), from, to, 318, rim + outward, on ? 0.82f : 0.66f, 4.2f, 361 + a.Page.Spare);
            if (BodyOf(mon) is not { } body) return;
            var face = FaceOf(mon, body);
            var most = Math.Max(body.Drawn.Width, body.Drawn.Height);
            // Fewer rows are taller ones.
            var more = Count == 3 ? 2 : Count == 4 ? 1 : 0;
            var step = body.Large ? (360f + 60 * more) / most : Whole(a, (most > 60 ? 4 : most > 30 ? 5 : 9) + more);
            var at = wheel.At(rim - 44 + outward, (from + to) / 2);
            var (bw, bh) = (body.Drawn.Width * step / 3, body.Drawn.Height * step / 3);
            a.Picture(body.Image, body.Drawn, at.X + bw * (0.5f - face.X), at.Y - 2 + bh * (1 - face.Y), step, standing: true);
        });
        a.Outline(window, on ? t.Rim : t.Edge, on ? 1.8f : 1);
        Tap(wheel.Slice(300, rim - 2 + outward, from, to, 0), Low(() => { if (mon == _chosen) Summary(); else Choose(mon); }));

        // Six rows leave room for a name and one line of numbers, or two of words; fewer take larger letters.
        var roomy = Count <= 4;
        var letters = roomy ? 20 : 16;
        var apart = MathF.Min(small + 6, (y1 - y0 - 21) / 2);
        var yn = ChipArt.Round(OnNumbers ? middle - (roomy ? 16 : 13) : middle - apart - 1);
        var kept = _kept.Contains(mon);
        var tag = End(yn) - 51;
        var x = Edge(yn) + 13 + outward;
        var level = who.IsEgg ? "" : $"Lv. {who.Level}";
        var place = ChipArt.Fit(Where(mon), 92);
        var need = ChipArt.Measure(level) + ChipArt.Measure(place) + 24 + (who.IsShiny ? 13 : 0);
        var name = ChipArt.Fit(MonComparison.NameOf(who), MathF.Max(60, tag - x - need), letters);
        a.Say(name, x, yn, t.Rim, size: letters);
        x += ChipArt.Round(ChipArt.Measure(name, letters));
        if (who.IsShiny) { a.Glyph(DialArt.Star, x + 4, yn - 5, Pksm.ShinyGold); x += 13; }
        a.Say(level, x + 9, yn, on ? t.Ink : t.Best);
        x += 9 + (level.Length > 0 ? ChipArt.Round(ChipArt.Measure(level)) + 8 : 0);
        a.Say(ChipArt.Fit(place, MathF.Max(0, tag - x - 6)), x, yn, on ? t.Ink : t.ColdInk);
        if (on || kept)
        {
            var shape = DialArt.Lean(tag, tag + 42, yn - 7.5f, yn + 7.5f, 15 * DialShapes.BannerLean, 2.5f);
            a.Plate(shape, kept ? DialShapes.Good : DialShapes.Dark with { Line = t.Rim });
            a.Say("Keep", tag + 8, yn, t.Rim);
            Tap(DialArt.Lean(tag - 6, tag + 48, yn - 12, yn + 12, 0, 0), Low(() => Keep(mon)));
        }
        if (OnNumbers) NumbersOf(a, mon, ChipArt.Round(middle + (roomy ? 11 : 8)), letters, End, on);
        else
            for (var line = 0; line < 2; line++)
            {
                var y = ChipArt.Round(yn + 2 + apart * (line + 1));
                var left = ChipArt.Round(Edge(y) + 13 + outward);
                if (_page == ComparePage.Moves) MovesOf(a, who, line, left, End(y) - 8, y, small, on);
                else WordsOf(a, mon, line, left, columns, y, small, on);
            }
    }

    private void NumbersOf(ChipArt a, int mon, float y, int letters, Func<float, float> end, bool on)
    {
        var t = DialTone.Current;
        for (var i = 0; i < 7; i++)
        {
            var row = _model[_page].Numbers[i];
            var best = row.Places[mon] == 1;
            var text = MonComparison.Said(row.Values[mon]);
            var size = DialShapes.SizeFor(text, i == 6 ? 48 : 36, i == _stat ? letters + 4 : letters);
            // The last column stays inside the slanted end.
            var x = i < 6 ? Columns[i] : MathF.Min(Columns[i], ChipArt.Round(end(y + size / 2) - 7 - ChipArt.Measure(text, size) / 2));
            // Larger ones stand on the same line as the rest.
            a.Say(text, x, y - MathF.Max(0, size - letters) / 2, best || on ? t.Rim : Quiet, SKTextAlign.Center, size);
            if (best) a.Rect(x - 11, y + letters / 2 + 2, x + 11, y + letters / 2 + 5, row.IsTotal ? t.Best : DialShapes.StatInks[i]);
        }
    }

    /// <summary>Which column a row stands in, on the first line or the second. Two on a line: the first one takes the room of two.</summary>
    private static int ColumnOf(int row, int rows) => row == 4 && rows == 5 ? 2 : row % 3;

    /// <summary>Where each column of words starts and how wide it is: as wide as its longest word, in the room of a row. True when all fits.</summary>
    private bool Shared(int letters, out float[] columns)
    {
        var words = _model[_page].Words;
        var widest = new float[3];
        for (var row = 0; row < words.Count; row++)
        {
            // What takes the room of two doesn't widen the first one.
            if (row == 3 && words.Count == 5) continue;
            var column = ColumnOf(row, words.Count);
            for (var mon = 0; mon < Count; mon++) widest[column] = MathF.Max(widest[column], ChipArt.Measure(Worded(words[row], mon), letters));
        }
        const float all = 264, gap = 10;
        var free = all - 2 * gap;
        // The narrow ones get what they need, the others share the rest.
        var left = 3;
        var fits = widest.Sum() <= free;
        foreach (var column in Enumerable.Range(0, 3).OrderBy(c => widest[c]))
        {
            widest[column] = MathF.Min(widest[column], free / left--);
            free -= widest[column];
        }
        var spare = free / 2;
        columns = [0, widest[0], widest[0] + gap + spare, widest[1], widest[0] + widest[1] + 2 * (gap + spare), widest[2]];
        return fits;
    }

    /// <summary>A number says what it counts.</summary>
    private static string Worded(LineupWords row, int mon) => row.Label == "Ribbons" && int.TryParse(row.Values[mon], out var ribbons) ? ribbons == 1 ? "1 ribbon" : $"{ribbons} ribbons" : row.Values[mon];

    /// <summary>All that is said of one, three to a line; what it has on the lit row is underlined when the chosen one has it too.</summary>
    private void WordsOf(ChipArt a, int mon, int line, float left, float[] columns, float y, int letters, bool on)
    {
        var words = _model[_page].Words;
        for (var i = line * 3; i < Math.Min(line * 3 + 3, words.Count); i++)
        {
            var column = ColumnOf(i, words.Count);
            var wide = i == 3 && words.Count == 5 ? columns[4] - 10 : columns[column * 2 + 1];
            Line(a, ChipArt.Fit(Worded(words[i], mon), wide, letters), left + ChipArt.Round(columns[column * 2]), y, letters, on, i == Row && words[i].Same(mon, _chosen));
        }
    }

    /// <summary>Two of its moves, each with its type's colour; the lit one is underlined.</summary>
    private void MovesOf(ChipArt a, MonSummary who, int line, float left, float right, float y, int letters, bool on)
    {
        var half = (right - left) / 2;
        for (var i = line * 2; i < Math.Min(line * 2 + 2, who.AllMoves.Count); i++)
        {
            var move = who.AllMoves[i];
            var x = left + ChipArt.Round(half * (i % 2));
            if (TypeFacts.IsValid(move.Type)) Chip(a, x + 2, y, InfoKit.TypeColor(move.Type).ToSKColor(), 10);
            Line(a, ChipArt.Fit(move.Name, half - 14, letters), x + 8, y, letters, on, MoveAt(Row) is { } asked && move.Is(asked));
        }
    }

    private static void Line(ChipArt a, string text, float x, float y, int letters, bool on, bool lit)
    {
        var t = DialTone.Current;
        a.Say(text, x, y, on || lit ? t.Rim : Quiet, size: letters);
        if (lit) a.Rect(x, y + letters / 2 + 1, x + ChipArt.Round(ChipArt.Measure(text, letters)), y + letters / 2 + 2, on ? t.Rim : t.Best);
    }
}
