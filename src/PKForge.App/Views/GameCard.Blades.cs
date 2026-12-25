using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the sides made of spread blades are drawn with: closed ones, the open one, and what the ring at the top says of them.</summary>
internal sealed partial class GameCard
{
    /// <summary>The line that parts two pictures.</summary>
    private static SKColor Cut => Classic ? new(6, 20, 50) : T.Dark;

    /// <summary>A closed blade: a shade over the picture, and its edge.</summary>
    private static void Shut(ChipArt a, float from, float to, float shade)
    {
        using (var path = DialArt.Path(Dial.Arc(from, to, Roof(a), Foot(a) + 1)))
        using (var ink = new SKPaint { Color = Dim.WithAlpha((byte)(255 * shade)), IsAntialias = !PixelArt.On })
            a.Canvas.DrawPathPx(path, ink);
        RimLine(a, from, Cut, 1);
        RimLine(a, from + 1, Edge, 1);
    }

    /// <summary>The two edges of the open blade.</summary>
    private static void Rims(ChipArt a, float from, float to)
    {
        foreach (var (ink, width) in new[] { (Cut, 5f), (T.Rim, 2f) })
        {
            RimLine(a, from, ink, width);
            RimLine(a, to, ink, width);
        }
    }

    /// <summary>Words along a blade, each letter turned with it.</summary>
    private static void Spine(ChipArt a, float from, float to, float y, string text, SKColor ink)
    {
        var k = (from + to) / 2 + .5f;
        float Wide(char c) => c == ' ' ? 4 : ChipArt.Measure(c.ToString()) + 1.6f;
        while (text.Length > 1 && text.Sum(Wide) > 230) text = text[..^1].TrimEnd();
        var at = y - text.Sum(Wide) / 2;
        foreach (var c in text)
        {
            var w = Wide(c);
            var q = at + w / 2;
            if (c != ' ') a.SayAt(c.ToString(), new SKPoint(k + Dial.E(q), q), MathF.Atan2(8, Dial.E(q + 4) - Dial.E(q - 4)) * 180 / MathF.PI, ink, SKTextAlign.Center);
            at += w;
        }
    }

    /// <summary>One word of the ring, over the blades it speaks of.</summary>
    /// <param name="Shorter">What is said when the word has no room, the longest first.</param>
    private sealed record Hoop(float From, float To, string Word, bool On = false, string[]? Shorter = null, Action? Act = null);

    /// <summary>Where a blade that ends past the screen ends: a taller page shows more of its bend.</summary>
    private static float Beyond(ChipArt a) => a.Page.Width + 60 + a.Page.Spare;

    /// <summary>What the blades below have in common, along the top of the screen.</summary>
    private void Ring(ChipArt a, IEnumerable<Hoop> hoops, float up = 0)
    {
        var top = -a.Page.Spare + up;
        foreach (var hoop in hoops.OrderBy(hoop => hoop.On))
        {
            var foot = top + (hoop.On ? 17 : 15);
            a.Plate(Dial.Arc(hoop.From + 1.5f, hoop.To - .5f, top - 4, foot), hoop.On ? DialPlate.Gloss : DialPlate.Cold, shadow: hoop.On);
            var (left, right) = (MathF.Max(0, hoop.From + Dial.E(top + 7)), MathF.Min(a.Page.Width, hoop.To + Dial.E(top + 7)));
            var word = new[] { hoop.Word }.Concat(hoop.Shorter ?? []).FirstOrDefault(word => ChipArt.Measure(word) + 5 <= right - left, "");
            if (word.Length > 0) a.Say(word, (left + right) / 2, top + 7.5f, hoop.On ? T.Ink : T.ColdInk, SKTextAlign.Center, shade: hoop.On ? Under : null);
            if (hoop.Act is { } act) Tap(new SKRect(left, top - 4, right, foot + 4), act);
        }
    }

    /// <summary>The name of the open blade: iced, wider than the blade by a finger.</summary>
    /// <param name="full">How wide the blade will be, while it opens: its words keep the size they'll have.</param>
    private static void NamePlate(ChipArt a, float from, float to, string word, string? small, float top, float bottom, float size = 24, float full = 0)
    {
        float L(float y) => from + Dial.E(y);
        float R(float y) => to + Dial.E(y);
        DialPoint[] plate = [new(L(top) - 9, top, 4), new(R(top) + 7, top, 4), new(R(bottom) + 9, bottom, 4), new(L(bottom) - 7, bottom, 4)];
        a.Plate(plate, DialPlate.Gloss, shadow: true);
        var y = (top + bottom) / 2;
        // A blade at the side goes on past the screen: its words stay on it.
        var (start, end) = (MathF.Max(L(y), 4), MathF.Min(R(y), a.Page.Width - 6));
        var opening = full > end - start + 24;
        var room = MathF.Max(end - start, full) - 16 - (small is { Length: > 0 } ? ChipArt.Measure(small, 16) + 14 : 0);
        var left = small is { Length: > 0 } ? start + 8 : (start + end) / 2;
        var align = small is { Length: > 0 } ? SKTextAlign.Left : SKTextAlign.Center;
        if (opening) a.Inside(plate, () => Named(a, word, left, y, room, size, align));
        else Named(a, word, left, y, room, size, align);
        if (small is { Length: > 0 } && !opening) a.Say(small, end - 6, y, Mix(T.Ink, T.GlossTop, .1f), SKTextAlign.Right, 16, Under);
    }

    /// <summary>A name on an iced plate: smaller when it is long, then on two lines.</summary>
    private static void Named(ChipArt a, string name, float x, float y, float room, float size, SKTextAlign align)
    {
        size = DialShapes.SizeFor(name, room, size);
        if (ChipArt.Measure(name, size) <= room) { a.Say(name, x, y, T.Ink, align, size, Under); return; }
        var at = y - 7;
        foreach (var line in Broken(name, room)) { a.Say(line, x, at, T.Ink, align, shade: Under); at += 14; }
    }

    /// <summary>The dark foot of a blade, where its numbers are.</summary>
    private static void Panel(ChipArt a, float from, float to, float top, bool on) =>
        a.Plate(Dial.Arc(from, to, top, Foot(a) + 1), new DialPlate(T.Panel, T.Panel, on ? T.Best : T.Line, on ? 1.2f : 1));

    /// <summary>What A does with the open blade, at its foot.</summary>
    private void Button(ChipArt a, float from, float to, string word, string icon, float top, Action act, float height = 23)
    {
        var shape = Dial.Arc(from + 7, to - 7, top, top + height);
        var y = top + height / 2;
        a.Plate(shape, DialPlate.Cold);
        Icon(a, icon, from + 26 + Dial.E(y), y, T.ColdInk);
        a.Say(ChipArt.Fit(word, to - from - 78, 16), from + 44 + Dial.E(y), y, T.ColdInk, size: 16);
        a.Key("A", to - 22 + Dial.E(y), y, T.Key);
        Tap(Dial.Arc(from, to, top - 6, Foot(a) + 1), act);
    }

    /// <summary>The numbers of the open blade, from one of its edges to the other.</summary>
    private static void Numbers(ChipArt a, float from, float to, IReadOnlyList<(string, string)> facts, float y)
    {
        if (facts.Count == 1) Spaced(a, facts, from + Dial.E(y + 8), to + Dial.E(y + 8), y);
        else if (facts.Count > 0) Spaced(a, facts, from + Dial.E(y + 8) + 12, to + Dial.E(y + 8) - 12, y, ends: true);
    }

    /// <summary>A team in a row, its feet on a line.</summary>
    private void Lineup(ChipArt a, float from, float to, IReadOnlyList<Domain.RestoreMember> team, float feet)
    {
        if (team.Count == 0) return;
        var (left, right) = (from + Dial.E(feet - 8) + 12, to + Dial.E(feet - 8) - 12);
        var step = MathF.Min(44, (right - left) / team.Count);
        var x = (left + right) / 2 - step * (team.Count - 1) / 2;
        foreach (var mon in team)
        {
            Member(a, mon.Look, mon.IsEgg, x, feet, 3);
            x += step;
        }
    }

    private void Member(ChipArt a, Domain.SpriteLook look, bool egg, float x, float feet, int step)
    {
        if (egg) { BankChip.Icon(a, look, null, true, x, feet - 2, step, Sprites, Arrived); return; }
        if (Small(look) is { } body) a.Body(body, new SKPoint(x, feet), step);
    }

    // How many blades the finger has turned, for each blade's width one, and how far it went for nothing past an end.
    private int _dragged;
    private float _past;
    // The same finger further on: would it turn one more?
    private Func<SKPoint, bool>? _further;

    private bool DragBlades(SKPoint from, SKPoint to, float pace, Action<int> by, Func<int>? place = null) => Follows(at => from.X - at.X, to, pace, by, place);

    private bool Follows(Func<SKPoint, float> slid, SKPoint to, float pace, Action<int> by, Func<int>? place)
    {
        int Steps(SKPoint at) => (int)MathF.Round((slid(at) - _past) / pace) - _dragged;
        var ended = false;
        if (Steps(to) is not 0 and var steps)
        {
            var was = place?.Invoke() ?? 0;
            by(steps);
            var turned = place is null ? steps : place() - was;
            _dragged += turned;
            // On its way back from an end the blades follow at once.
            _past += (steps - turned) * pace;
            ended = turned != steps;
        }
        _further = ended ? null : at => Steps(at) != 0;
        return true;
    }

    protected override void DragOver() => (_dragged, _past, _further) = (0, 0, null);

    protected override bool GoesOn(SKPoint from, SKPoint rest, bool low) => _further?.Invoke(rest) == true;

    protected override bool Drag(SKPoint from, SKPoint to, bool ended)
    {
        if (Playing("spread") || Playing("gather")) return true;
        switch (Face)
        {
            case GameCardFace.Points: return DragBlades(from, to, 24, MovePoint, PointPlace);
            case GameCardFace.Saves: return DragBlades(from, to, 110, MoveBlade, () => _blade);
            case GameCardFace.WhichGame: return DragBlades(from, to, 110, MoveChoice, () => _choice);
            case GameCardFace.Look when from.X < 300: return DragBlades(from, to, 24, MoveColor);
            // Down the list as the finger goes up.
            case GameCardFace.Changed: return Follows(at => from.Y - at.Y, to, 34, Scroll, () => _fact);
            default: return false;
        }
    }

    /// <summary>Blades side by side with one open: where each begins, while another one opens.</summary>
    private static float[] Edges(int count, int open, int from, float turned, float width, float wide)
    {
        var shut = count > 1 ? (width - wide) / (count - 1) : width;
        var edges = new float[count + 1];
        for (var i = 0; i < count; i++)
        {
            var opened = i == open ? turned : i == from ? 1 - turned : 0;
            edges[i + 1] = edges[i] + DialShapes.Between(shut, count > 1 ? wide : width, opened);
        }
        return edges;
    }
}
