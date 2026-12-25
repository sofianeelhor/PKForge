using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The moves it can learn as it evolves. The wheel has come closer: the four moves it knows are its
/// slices, going without is the one in the middle, and the new move waits in the window.
/// </summary>
internal sealed partial class EvolutionWheel
{
    private static readonly DialWheel Near = new(-150, 166);
    private const float NearRim = 430, NearSlice = 9.5f, NearOut = 15, NearEdge = NearRim + 9, NearRows = NearRim + 24;
    private const int Without = 2;

    private EvolutionLesson? _lesson;
    // The place under the cursor: moves 1 and 2, going without, moves 3 and 4.
    private int _place = Without;
    // The way is shown again: the wheel goes back to its place.
    private bool _back;
    // The moves it knew when the wheel came closer.
    private IReadOnlyList<EvolutionKnownMove?> _four = [];

    private static int SlotAt(int place) => place > Without ? place - 1 : place;

    private void Teach()
    {
        _lesson = new EvolutionLesson(Chosen);
        (_four, _back) = ([.. _lesson.Slots], false);
        Skip("open");
        Skip("turn");
        First();
        Play("near", NearTime);
        Redraw();
    }

    /// <summary>The cursor's first place: the free one, else the one that changes nothing.</summary>
    private void First() => _place = _lesson is { Full: false } lesson && Enumerable.Range(0, 4).FirstOrDefault(lesson.CanLearn, -1) is >= 0 and var free ? free < 2 ? free : free + 1 : Without;

    private bool CanStand(int place) => place == Without || _lesson!.CanLearn(SlotAt(place));

    private EvolutionKnownMove? Under => _place == Without ? null : _lesson!.Slots[SlotAt(_place)];

    private IReadOnlyList<(string Key, string Text)> LessonKeys =>
        [("A", _place == Without ? _lesson!.Full ? "Keep all four" : "Go without it" : Under is { } known ? $"Forget {known.Name}" : $"Learn {_lesson!.Asked!.Name}"), ("B", "Back")];

    private string LessonTold(EvolutionMoveOffer offer) =>
        _place == Without ? $"It goes without {offer.Name}" : Under is null ? $"{offer.Name} takes the free place" : $"{offer.Name} takes its place";

    private void PressLesson(PadButton button)
    {
        switch (button)
        {
            case PadButton.A: Settle(); break;
            case PadButton.B: Undo(); break;
            case PadButton.Up or PadButton.L or PadButton.Left: Move(-1); break;
            case PadButton.Down or PadButton.R or PadButton.Right: Move(1); break;
        }
    }

    private void Move(int by)
    {
        for (var place = _place + by; place is >= 0 and < 5; place += by)
            if (CanStand(place)) { Stand(place); return; }
    }

    private void Stand(int place)
    {
        if (place == _place) return;
        _place = place;
        Redraw();
    }

    private void Settle()
    {
        if (_lesson is not { Asked: not null } lesson) return;
        if (_place == Without) lesson.Keep(); else lesson.Learn(SlotAt(_place));
        if (lesson.Asked is null) { Answer(lesson.Choices); return; }
        First();
        Redraw();
    }

    /// <summary>Back to the move before, its answer undone; from the first one, back to the ways.</summary>
    private void Undo()
    {
        if (_lesson!.Back()) First();
        else
        {
            (_lesson, _back) = (null, true);
            Play("near", NearTime);
        }
        Redraw();
    }

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintLesson(ChipArt a)
    {
        if (Playing("near")) { PaintNearing(a, _back ? 0.78f * (1 - At("near")) : At("near")); return; }
        if (_lesson is not { Asked: { } offer } lesson) return;
        var key = (lesson.Choices.Count, offer.Move, _place, Given(lesson));
        Keep(a, "asked", key, art =>
        {
            PaintPane(art, Chosen, Near, NearEdge);
            PaintOffer(art, offer, lesson.Next);
        }, NearRight(a));
        PaintAfter(a, _ways[_cursor], 0);
        Keep(a, "places", key, art =>
        {
            PaintCompared(art, offer);
            PaintPlaces(art, lesson);
        });
        for (var i = 0; i < 5; i++)
        {
            var place = i;
            var angle = (i - Without) * NearSlice;
            if (CanStand(i)) Tap(Near.Slice(60, NearRim + (i == _place ? NearOut : 0), angle - NearSlice / 2, angle + NearSlice / 2, 0), () => { if (place == _place) Settle(); else Stand(place); });
        }
    }

    // The four places as one value: the pictures are kept until one of them changes.
    private static string Given(EvolutionLesson lesson) => string.Join(',', lesson.Slots.Select(move => move?.Fact.Id ?? 0));

    private static SKRect NearRight(ChipArt a) => new(Near.X + NearRim - 16, -a.Page.Spare, a.Page.Width + 1, WindowFoot + 3);

    /// <summary>
    /// The wheel on its way closer: the Pokémon leaves with it by the left, its rim and its slices go
    /// from the ways' to the moves', and the numbers of the one make room for those of the other.
    /// </summary>
    /// <param name="q">0 at the ways, 1 at the moves.</param>
    private void PaintNearing(ChipArt a, float q)
    {
        var (way, t) = (_ways[_cursor], DialTone.Current);
        var p = DialShapes.Ease((q - 0.08f) / 0.7f);
        var wheel = new DialWheel(DialShapes.Between(Hub.X, Near.X, p), Hub.Y);
        var (rim, slice) = (DialShapes.Between(Rim, NearRim, p), DialShapes.Between(SliceAngle, NearSlice, p));
        PaintPane(a, way.Best, wheel, rim + DialShapes.Between(WindowEdge - Rim, NearEdge - NearRim, p));
        Fading(1 - q / 0.3f, ink => Keep(a, "way", _cursor, art => PaintWords(art, way), Right(a), ink));
        PaintAfter(a, way, 0);
        a.Canvas.Save();
        a.Canvas.Translate(MathF.Round(DialShapes.Ease(q / 0.5f) * (a.Page.Width - 200)), 0);
        if (q < 0.5f) PaintStats(a, way.Best, 1);
        a.Canvas.Restore();

        var inner = DialShapes.Between(Deep, 60, p);
        for (var i = -Places / 2; i < (Places + 1) / 2; i++)
        {
            if (i == 0) continue;
            var beside = Beside(i);
            var from = beside is null ? t.PlaceTop : beside.CanGo ? InkOf(beside.Types) : t.Dark;
            var to = Math.Abs(i) is 1 or 2 && _four[i < 0 ? i + 2 : i + 1] is { } known ? TypeInk(known.Fact.Type) : t.Panel;
            a.Plate(wheel.Slice(inner, rim, i * slice - slice / 2 + 0.3f, i * slice + slice / 2 - 0.3f, 3.5f), Tinted(Mix(from, to, p), DialShapes.Between(0.22f, 0.42f, p), DialShapes.Between(0.5f, 0.68f, p), 0.2f));
        }
        a.Canvas.Save();
        a.Canvas.Translate(MathF.Round(wheel.X - Hub.X), 0);
        if (wheel.X > -Deep)
        {
            PaintHub(a);
            for (var i = -Places / 2; i < (Places + 1) / 2 && q < 0.3f; i++)
                if (i != 0 && Beside(i) is { } small) PaintSmall(a, small, i * slice, q < 0.12f ? 3 : q < 0.22f ? 2 : 1);
            PaintMe(a);
        }
        a.Canvas.Restore();
        var half = DialShapes.Between(Half, NearSlice / 2, p);
        if (p <= 0) PaintTaken(a, way.Best, 0, 1);
        else a.Plate(wheel.Slice(DialShapes.Between(MathF.Min(Deep, 88), 60, p), rim + DialShapes.Between(Out - Rim, NearOut, p), -half, half, 5), DialPlate.Gloss, shadow: true);

        if (_lesson is not { Asked: { } offer } lesson) return;
        Fading((q - 0.72f) / 0.28f, ink =>
        {
            Keep(a, "move", offer.Move, art => PaintOffer(art, offer, lesson.Next), NearRight(a), ink);
            Keep(a, "places", (lesson.Choices.Count, offer.Move, _place, Given(lesson)), art =>
            {
                PaintCompared(art, offer);
                PaintPlaces(art, lesson);
            }, null, ink);
        });
    }

    /// <summary>The way so many places from the chosen one; null for an empty place.</summary>
    private EvolutionOption? Beside(int places)
    {
        var at = (_cursor + places + Places) % Places;
        return at < _ways.Count ? _ways[at].Best : null;
    }

    private static void Fading(float shown, Action<SKPaint> paint)
    {
        if (shown <= 0) return;
        using var ink = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(shown, 0, 1))) };
        paint(ink);
    }

    /// <param name="last">How many slices down the wheel goes: past the fourth move they are empty.</param>
    private void PaintPlaces(ChipArt a, EvolutionLesson lesson, int last = 6)
    {
        var t = DialTone.Current;
        for (var pass = 0; pass < 2; pass++)
            for (var i = -1; i < last; i++)
            {
                var on = i == _place;
                if (on != (pass == 1)) continue;
                var angle = (i - Without) * NearSlice;
                var known = i is >= 0 and < 5 and not Without ? lesson.Slots[SlotAt(i)] : null;
                var c = known is null ? t.Panel : TypeInk(known.Fact.Type);
                var stays = known is not null && !lesson.CanLearn(SlotAt(i));
                var look = on ? DialPlate.Gloss : i == Without ? DialPlate.Cold : known is null ? DialPlate.Rest : stays ? Tinted(c, 0.66f, 0.8f, 0) : Tinted(c, 0.42f, 0.68f, 0.2f);
                var gap = on ? -0.15f : 0.2f;
                a.Plate(Near.Slice(60, NearRim + (on ? NearOut : 0), angle - NearSlice / 2 + gap, angle + NearSlice / 2 - gap, 4), look, shadow: on);
                if (i is < 0 or > 4) continue;
                var ground = look.Top!.Value;
                var (ink, shade) = on || i == Without ? (t.Ink, t.Shade) : (On(ground), ShadeOn(ground));
                var end = NearRim - 14 + (on ? 6 : 0);
                void Line(string text, float above, float size, SKColor color)
                {
                    var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180);
                    var at = new SKPoint(Near.X + end * cos + above * sin, Near.Y + end * sin - above * cos);
                    a.SayAt(ChipArt.Fit(text, 258, size), at, angle, color, SKTextAlign.Right, size, shade);
                }
                if (i == Without) Line(lesson.Full ? "Keep all four" : "Go without it", 0, 28, ink);
                else if (known is null) Line("Free place", 0, 24, on ? ink : lesson.CanLearn(SlotAt(i)) ? t.Rim : t.Faint);
                else
                {
                    Line(known.Name, 9.5f, 24, stays ? Mix(ink, ground, 0.25f) : ink);
                    Line(known.JustTaught ? "It needs this one to evolve" : Said(known), -12, 12, on ? ink : Mix(ink, ground, 0.24f));
                }
            }
    }

    private static string Said(EvolutionKnownMove move) =>
        $"{TypeFacts.Name(move.Fact.Type)}   {(move.Fact.Category == MoveCategory.Status ? "No damage" : move.Fact.Power > 1 ? $"Power {move.Fact.Power}" : "Power varies")}   {move.MaxPP} PP";

    /// <summary>The new move in the window: what it is, what it does, and which ones come after it.</summary>
    private void PaintOffer(ChipArt a, EvolutionMoveOffer offer, IReadOnlyList<EvolutionMoveOffer> next)
    {
        var t = DialTone.Current;
        var end = LineEnd(a);
        a.Banner(offer.Name, Edge(Near, NearRows, 26) - 14, 7, 41, DialPlate.Gloss, 28, room: 150);
        var y = 69f;
        if (offer.Fact is { } fact)
        {
            var x = a.TypeTag(fact.Type, Edge(Near, NearRows, 56) + 5, 48);
            a.Say(TypeFacts.CategoryName(fact.Category), x + 7, 56, Soft);
            if (fact.Effect.Length > 0)
            {
                var lines = Wrapped(fact.Effect, end - Edge(Near, NearRows, WindowFoot) - 12, next.Count > 0 ? 6 : 8);
                var foot = y + 6 + lines.Count * 13;
                x = Row(a, Near, NearRows, y, foot, end, DialShapes.Dark);
                for (var i = 0; i < lines.Count; i++) a.Say(lines[i], Edge(Near, NearRows, y + 9 + i * 13) + 9, y + 9 + i * 13, t.Rim);
                y = foot + 3;
            }
        }
        if (next.Count == 0) return;
        var left = Row(a, Near, NearRows, y, y + 18, end, DialPlate.Cold);
        a.Say("Then", left + 9, y + 9, t.Best);
        var more = next.Count > 1 ? $" and {next.Count - 1} more" : "";
        var from = left + 16 + ChipArt.Measure("Then");
        a.Say(ChipArt.Fit(next[0].Name, end - from - ChipArt.Measure(more)) + more, from, y + 9, t.Ink);
    }

    /// <summary>A text on the lines there are: the sentences that don't fit are left out, and only a first one too long is cut.</summary>
    private static List<string> Wrapped(string text, float room, int most)
    {
        while (SaveDial.Wrap(text, room).ToList() is { Count: > 0 } lines)
        {
            if (lines.Count <= most) return lines;
            var last = text.LastIndexOf(". ", text.Length - 2, StringComparison.Ordinal);
            if (last < 0) return [.. lines.Take(most - 1), ChipArt.Fit(string.Join(' ', lines.Skip(most - 1)), room)];
            text = text[..(last + 1)];
        }
        return [];
    }

    /// <summary>The new move's numbers, against those of the move under the cursor.</summary>
    private void PaintCompared(ChipArt a, EvolutionMoveOffer offer, float foot = 331)
    {
        if (offer.Fact is not { } fact) return;
        var old = Under;
        var pitch = MathF.Min(46, (foot + a.Page.Spare - StatsTop) / 3);
        var harmless = fact.Category == MoveCategory.Status;
        var given = old is { } known && known.Fact.Category == MoveCategory.Status;
        Compared(0, "Power", new(120, 226, 250), harmless ? 0 : fact.Power, old is null ? null : given ? 0 : old.Fact.Power, 120, harmless ? "None" : fact.Power > 1 ? $"{fact.Power}" : "Varies", given ? "None" : old?.Fact.Power is 0 or 1 ? "Varies" : null);
        Compared(1, "Accuracy", new(120, 170, 250), fact.Accuracy, old?.Fact.Accuracy, 120, fact.Accuracy == 0 ? "Sure" : $"{fact.Accuracy}%", old?.Fact.Accuracy == 0 ? "Sure" : null);
        Compared(2, "PP", new(150, 200, 255), fact.PP, old?.MaxPP, 64, $"{fact.PP}", null);

        void Compared(int row, string label, SKColor ink, int value, int? before, float top, string said, string? was)
        {
            var t = DialTone.Current;
            var (y0, y1) = (StatsTop + row * pitch, StatsTop + row * pitch + pitch - 3);
            var middle = (y0 + y1) / 2;
            a.Plate([new(Edge(Near, NearRows, y1), y1, 3), new(Edge(Near, NearRows, middle), middle), new(Edge(Near, NearRows, y0), y0, 3), new(a.Page.Width + 12, y0), new(a.Page.Width + 12, y1)], DialPlate.Rest);
            var left = Edge(Near, NearRows, middle);
            Chip(a, left + 9, middle, pitch - 8, ink);
            a.Say(label, left + 16, middle, before is null || before != value ? t.Rim : Soft, size: 16);
            var (bar, unit) = (left + 94, (176 + a.Page.Extra * 0.4f) / top);
            // A move that never misses fills its bar; one without a number has none.
            var (now, then) = (said == "Sure" ? 100 : value, was == "Sure" ? 100 : before ?? 0);
            Bar(a, bar, middle, 8, unit, before is null ? 0 : MathF.Min(then, top), MathF.Min(now, top), ink, false);
            if (before is not null)
            {
                var word = was ?? $"{before}";
                // On the bright gain, past the end of what it had, the word is dark.
                var bright = 9 + ChipArt.Measure(word, 16) / 2 > MathF.Min(then, top) * unit && now > then;
                a.Say(word, bar + 9, middle, bright ? new SKColor(8, 24, 60) : t.Light ? t.Ink : SKColors.White, size: 16, shade: bright ? SKColors.Transparent : null);
            }
            var right = a.Page.Width - 7;
            if (before is { } known && was is null && value > 0 && value != known)
                a.Say($"{value - known:+0;-0}", right - ChipArt.Measure("95%", 24) - 12, middle, value > known ? t.Best : DialShapes.BadInk, SKTextAlign.Right, 16);
            a.Say(said, right, middle, said is "None" or "Varies" or "Sure" ? Soft : t.Rim, SKTextAlign.Right, said.Length > 4 ? 16 : 24);
        }
    }
}
