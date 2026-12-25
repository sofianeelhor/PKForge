using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>For two thumbs: a line for each Pokémon that stands here twice, with a plate for each of its copies; and the ranks in lines a finger can take.</summary>
internal sealed partial class CheckWindow
{
    private const int Copies = 3;
    private const float ClonePitch = 62;

    private TouchList? _cloneList;
    private object? _clonesOf;
    private string _cloneSeen = "";

    private TouchList? _rankList;
    private object? _ranksOf;
    private string _rankSeen = "";

    protected override void Closing()
    {
        _cloneList?.Free();
        _rankList?.Free();
    }

    protected override TouchPlan PlanTouch(TouchPage p) => Sided(base.PlanTouch(p));

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        if (Tool == CheckTool.Ivs && _ranks is { Count: > 0 } ranks) { PaintRanks(a, ranks); return; }
        if (Tool != CheckTool.Audit || _auditTab != 0 || _clones is not { Count: > 0 } clones) { base.TouchMiddle(a, s); return; }
        // Each line: from which copy, and whether it is the first of its Pokémon.
        var lines = new List<int>();
        for (var i = 0; i < clones.Count; i += clones[i].All.Count)
            for (var j = 0; j < clones[i].All.Count; j += Copies) lines.Add(i + j);
        var on = At("c") ?? -1;
        var rows = new TouchRows(Parts.Left, Parts.Right, Parts.Top, a.P.Height, lines.Count, ClonePitch, i => (clones, i, on >= lines[i] && on < lines[i] + Copies ? on : -1),
            (b, i, y) => PaintCopies(b, clones, lines[i], y, on, lines.Count * ClonePitch > a.P.Height - Parts.Top));
        _cloneList ??= new(_host.Dispatcher);
        if (!ReferenceEquals(_clonesOf, clones)) _cloneList.Set(0);
        if (_cloneSeen != _cursor && on >= 0) _cloneList.Reveal(rows, lines.FindLastIndex(l => l <= on));
        (_clonesOf, _cloneSeen) = (clones, _cursor);
        _cloneList.Paint(a, rows);
    }

    internal static readonly string[] StatWords = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];

    // Where the six numbers stand under a name, from the line's left side.
    private const float StatFrom = 62, StatStep = 34;

    private void PaintRanks(TouchArt a, List<Ranked> ranks)
    {
        var (p, t) = (a.P, DialTone.Current);
        var on = At("r") ?? -1;
        var head = Parts.Top + 5;
        a.Layer("stat-names", (Parts, p.Height), b =>
        {
            for (var i = 0; i < 6; i++) b.A.Text(StatWords[i], Parts.Left + p.E(Parts.Top + 45) + StatFrom + i * StatStep, head, t.Label, align: SKTextAlign.Center);
        });
        var rows = new TouchRows(Parts.Left, Parts.Right, Parts.Top + 14, p.Height, ranks.Count, 45, i => (ranks, i == on), (b, i, y) =>
        {
            var (r, m, lit) = (ranks[i], y + 21, i == on);
            var shape = b.P.Bent(Parts.Left, Parts.Right - TouchList.ThumbRoom, y, y + 42);
            b.A.Plate(shape, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
            var (x0, x1) = TouchArt.Across(shape, m);
            var shade = lit ? SaveDial.Under : t.Shade;
            _dial.Small(b, r.On.Slot.Look, x0 + 24, m);
            b.A.Text(ChipArt.Fit(r.On.Name, x1 - x0 - 96), TouchArt.Across(shape, m - 9).Left + 52, m - 9, lit ? t.Ink : t.Rim, shade: shade);
            for (var k = 0; k < r.Ivs.Count && k < 6; k++)
                b.A.Text($"{r.Ivs[k]}", TouchArt.Across(shape, m + 10).Left + StatFrom + k * StatStep, m + 10, r.Ivs[k] >= _ivMax ? lit ? t.Ink : t.Best : lit ? t.Ink : t.Value, align: SKTextAlign.Center);
            b.A.Text($"{r.Total}", TouchArt.Across(shape, m - 9).Right - 10, m - 9, lit ? t.Ink : t.Rim, align: SKTextAlign.Right, shade: shade);
            b.Hit(shape, () => Safely(() => Pick($"r{i}", _ranks is { } now && i < now.Count && ReferenceEquals(now[i], r))));
        });
        _rankList ??= new(_host.Dispatcher);
        if (!ReferenceEquals(_ranksOf, ranks)) _rankList.Set(0);
        if (_rankSeen != _cursor && on >= 0) _rankList.Reveal(rows, on);
        (_ranksOf, _rankSeen) = (ranks, _cursor);
        _rankList.Paint(a, rows);
    }

    /// <summary>One of a list is chosen, if it is still the one that was seen there.</summary>
    private void Pick(string key, bool same)
    {
        if (!same) return;
        (_cursor, _spot) = (key, key);
        Aimed();
        Show();
    }

    private void PaintCopies(TouchArt a, List<Copy> clones, int from, float y, int on, bool scrolls)
    {
        var (p, t) = (a.P, DialTone.Current);
        var first = clones[from];
        var bottom = y + ClonePitch - TouchPage.Gap;
        const float name = 108;
        var right = Parts.Right - (scrolls ? TouchList.ThumbRoom : 0);
        if (first.Number == 1)
        {
            var shape = p.Bent(Parts.Left, Parts.Left + name - TouchPage.Gap, y, bottom);
            a.A.Plate(shape, DialPlate.Flat(t.Dark));
            var (x0, x1) = TouchArt.Across(shape, y + 23);
            var (word, size) = TouchArt.Sized(first.On.Name, x1 - x0 - 16);
            a.A.Text(word, x0 + 11, y + 23, t.Rim, size, shade: t.Shade);
            a.A.Text($"{first.All.Count} times", TouchArt.Across(shape, y + 44).Left + 11, y + 44, TouchArt.Soft);
        }
        var here = Math.Min(Copies, first.All.Count - first.Number + 1);
        // Two copies share the line; past three, every line has three places.
        var across = Math.Min(Copies, first.All.Count);
        for (var j = 0; j < here; j++)
        {
            var i = from + j;
            var copy = clones[i];
            var shape = ToolPieces.Column(v => Parts.Left + name + p.E(v), v => right + p.E(v), j, across, y, bottom);
            a.A.Plate(shape, i == on ? DialPlate.Gloss : DialPlate.Cold, shadow: i == on);
            _dial.Small(a, copy.On.Slot.Look, ToolPieces.MiddleAt(shape, y + 22), y + 22);
            var place = copy.On.Slot.Box < 0 ? $"Party {copy.On.Slot.Slot + 1}" : $"B{copy.On.Slot.Box + 1}-{copy.On.Slot.Slot + 1}";
            a.A.Text(place, ToolPieces.MiddleAt(shape, y + 48), y + 48, i == on ? t.Ink : t.ColdInk, align: SKTextAlign.Center, shade: i == on ? SaveDial.Under : null);
            a.Hit(shape, () => Safely(() => Pick($"c{i}", i < _clones!.Count && ReferenceEquals(_clones[i], copy))));
        }
    }
}
