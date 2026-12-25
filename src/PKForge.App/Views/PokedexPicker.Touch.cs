using System.Globalization;
using PKForge.Domain;

namespace PKForge.App.Views;

// For the fingers: the regions under the left thumb, six species across, the one touched at the right with what it is worth.
internal sealed partial class PokedexPicker
{
    private readonly TouchWheel _acts = new("right", true) { Plain = true };

    protected override TouchPlan PlanTouch(TouchPage p) => base.PlanTouch(p) with { Card = _filtering ? p.Card : p.Card + 12 };

    protected override void TouchTop(TouchArt a, EditScene s)
    {
        if (_filtering) base.TouchTop(a, s);
        else a.NamePlate(s.Title ?? "", Parts.Left, Parts.Card - Parts.Left - 40, s.Aside);
    }

    protected override IReadOnlyList<TouchSlice> Slices()
    {
        if (_filtering) return base.Slices();
        var on = Chosen;
        var all = Filters > 0 || _query.Length > 0;
        List<TouchSlice> slices = [new(_query.Length > 0 ? $"\"{_query}\"" : "Search", "art_search", Doing(SearchAsync))];
        if (all) slices.Add(new("Show all", "px_clear", DeedNamed("Show them all")));
        slices.Add(new("Choose", "art_legal", on is null ? null : () => Safely(() => { if (Chosen == on) { _picked = on; Close(true); } }), on is null ? TouchLook.Off : TouchLook.Lit));
        slices.Add(new(Filters == 0 ? "Filters" : $"Filters, {Filters} on", "px_filter", DeedNamed(Filters == 0 ? "Filters" : $"Filters, {Filters} on")));
        return slices;
    }

    protected override void TouchRight(TouchArt a, EditScene s)
    {
        if (_filtering) { base.TouchRight(a, s); return; }
        var slices = Slices();
        _acts.Paint(a, slices, "acts", a.P.Step * (slices.Count > 3 ? 14f : 16) / 11);
    }

    /// <summary>The first of those the filters let through, as many as there is room for.</summary>
    private void Some(TouchArt a)
    {
        var (p, left) = (a.P, Parts.Card);
        a.Layer("some", (_scene, left), b =>
        {
            const float tall = 46;
            const int across = 4;
            var found = _all.Where(Passes).Take((int)((p.Height - 62) / tall) * across).ToList();
            for (var i = 0; i < found.Count; i++)
            {
                var y = 56 + (i / across + 0.5f) * tall;
                var from = left + p.E(y) + 8;
                var wide = (p.Before(y, 10) - from) / across;
                _dial.Small(b, new SpriteLook(found[i].Id, 0, false), from + (i % across + 0.5f) * wide, y);
            }
        }, new(left - 70, 44, p.Width + 1, p.Height + 1));
    }

    protected override void TouchCard(TouchArt a, EditScene s)
    {
        if (_filtering) { base.TouchCard(a, s); Some(a); return; }
        var (p, left) = (a.P, Parts.Card);
        a.Layer("card", (s, "species"), b =>
        {
            var k = p.Height / TouchPage.Tall;
            var top = 146 * k;
            MonCard.Stands(b, _dial, s.Look, s.Types, left, top);
            if (Chosen is not { } on) return;
            var y = top + 22;
            var (name, size) = TouchArt.Sized(on.Name, p.Before(y, 14) - left - p.E(y) - 14);
            b.A.Text(name, left + p.E(y) + 14, y, DialTone.Current.Rim, size, shade: DialTone.Current.Shade);
            var stats = on.Stats;
            MonCard.Bars(b, [stats.Hp, stats.Atk, stats.Def, stats.SpA, stats.SpD, stats.Spe], left, 188 * k, 300 * k, 160);
            MonCard.Line(b, "Base stats", $"{on.Total}", left, 315 * k);
            MonCard.Line(b, "Number", on.Id.ToString("000", CultureInfo.InvariantCulture), left, 336 * k);
        }, new(left - 70, 0, p.Width + 1, p.Height + 1));
    }
}
