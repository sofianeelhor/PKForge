using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The ways for two thumbs: each place in large letters with the levels it has, and catching there at the foot of the card.</summary>
internal sealed partial class HowToGetWindow
{
    private TouchList? _places;
    private (object? Of, int Page, int At) _revealed;

    private void Select(int i) => Safely(() =>
    {
        if (i >= Shown.Count) return;
        (_cursor, _spot) = ($"w{i}", $"w{i}");
        Aimed();
        Build();
    });

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        var shown = Shown;
        // The games, and what to say when there is no way, are the page made by itself.
        if (_open is null || shown.Count == 0) { base.TouchMiddle(a, s); return; }
        var (p, on) = (a.P, At("w") ?? -1);
        var rows = new TouchRows(Parts.Left, Parts.Right, Parts.Top, p.Height, shown.Count, 45, i => (_ways, _page, i == on, i), (b, i, y) => Place(b, shown[i], i, y, i == on));
        _places ??= new(_host.Dispatcher);
        if ((_ways, _page) != (_revealed.Of, _revealed.Page)) _places.Set(0);
        if ((_ways, _page, on) != _revealed && on >= 0) _places.Reveal(rows, on);
        _revealed = (_ways, _page, on);
        _places.Paint(a, rows);
    }

    private void Place(TouchArt b, EncounterGallery.Way way, int index, float y, bool on)
    {
        var (p, t) = (b.P, DialTone.Current);
        var fits = Shown.Count * 45 <= p.Height - Parts.Top;
        var shape = p.Bent(Parts.Left, Parts.Right - (fits ? 0 : TouchList.ThumbRoom), y, y + 42);
        var m = y + 21;
        var (left, right) = TouchArt.Across(shape, m);
        b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        SaveDial.Icon(b.A, Kind(way.Card.Kind).Icon, left + 25, m, on ? t.Ink : t.ColdInk, 1.5f);
        var card = way.Card;
        var level = card.LevelMin == card.LevelMax ? $"{card.LevelMin}" : $"{card.LevelMin}-{card.LevelMax}";
        var shade = on ? SaveDial.Under : t.Shade;
        b.A.Text(level, right - 12, m - 1, on ? t.Ink : t.Rim, 24, SKTextAlign.Right, shade);
        var end = right - 12 - ChipArt.Measure(level, 24) - 6;
        b.A.Text("Lv.", end, m + 3, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Right);
        end -= ChipArt.Measure("Lv.") + 10;
        // The level has its place at the right: it isn't said again under the name.
        var small = string.Join(", ", way.Under.Split(" · ").Where(part => !part.StartsWith("Lv.", StringComparison.Ordinal)).Append(card.ShinyGuaranteed ? "Shiny" : "").Where(part => part.Length > 0));
        var x = left + 46;
        var (word, size) = TouchArt.Sized(way.Title, end - x);
        b.A.Text(word, x, small.Length > 0 ? m - 8 : m - 1, on ? t.Ink : t.ColdInk, size, shade: shade);
        if (small.Length > 0) b.A.Text(ChipArt.Fit(small, end - x), x + 1, m + 12, on ? t.Ink : TouchArt.Soft);
        b.Hit(shape, () => Select(index));
    }

    // Both things to do stand at the foot of the card: a wheel for two would take its room.
    private bool BothAtFoot => _open is not null && _another && Catches;

    protected override TouchPlan PlanTouch(TouchPage p) => _open is null ? Sided(base.PlanTouch(p)) : base.PlanTouch(p);

    protected override IReadOnlyList<TouchSlice> Slices() => BothAtFoot ? [] : base.Slices();

    protected override void TouchCard(TouchArt a, EditScene s)
    {
        base.TouchCard(a, s);
        if (BothAtFoot) a.Ends("Another Pokémon", DeedNamed("Another Pokémon"), "Catch it here", DeedNamed("Catch it here"), wheel: false, left: Parts.Card);
    }

    protected override void Closing()
    {
        _places?.Free();
        base.Closing();
    }
}
