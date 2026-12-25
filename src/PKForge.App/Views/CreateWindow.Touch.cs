using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// For the fingers: a touch on a row changes it at once, "Make it" is the plate at the foot.
internal sealed partial class CreateWindow
{
    private readonly TouchWheel _acts = new("right", true);

    protected override bool TouchTakes => ByTouch;

    protected override TouchPlan PlanTouch(TouchPage p) => base.PlanTouch(p) with { Card = p.Card + 12, RightWheel = true };

    protected override void TouchTop(TouchArt a, EditScene s) => a.NamePlate(s.Title ?? "", Parts.Left, Parts.Card - Parts.Left - 40);

    protected override void TouchRight(TouchArt a, EditScene s) => _acts.Paint(a, [new("Species", "art_dex", DeedNamed("Another species"))], "acts", a.P.Step * 24 / 11, a.P.Step * -36 / 11);

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        if (_page != 0) { Moves(a, s); return; }
        var (p, t, rows) = (a.P, DialTone.Current, Features());
        var pitch = MathF.Min(84, (p.Height - 7 - 46 + TouchPage.Gap) / rows.Count);
        var held = At("f") is { } h && Padded($"f{h}") ? h : -1;
        a.Layer("rows", (s, held), b =>
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var (cell, stop) = rows[i];
                var (y0, y1) = (46 + i * pitch, 46 + (i + 1) * pitch - TouchPage.Gap);
                var (m, on) = ((y0 + y1) / 2, i == held);
                var shape = p.Bent(p.Left, p.Right + 6, y0, y1);
                b.A.Plate(shape, on ? DialPlate.Gloss : cell.Mood < 0 ? TouchArt.Danger : DialPlate.Cold, shadow: on);
                float X(float k) => p.Left + p.E(m) + k;
                var ink = on ? t.Ink : t.ColdInk;
                if (cell.Item is { } ball) _dial.Thing(b, ball, X(21), m, 24);
                else SaveDial.Icon(b.A, cell.Icon!, X(21), m, ink, 1);
                b.A.Text(cell.Value, X(38), m, on ? t.Ink : t.Rim, 24, shade: on ? SaveDial.Under : t.Shade);
                var end = p.Right + p.E(m) - 8;
                if (cell.Key == "Shiny") b.Chip(end, m, _shiny);
                else
                {
                    var (word, size) = TouchArt.Sized(cell.End, end - X(50) - ChipArt.Measure(cell.Value, 24), cell.End == "Auto" ? 12 : 24);
                    b.A.Text(word, end, m, on ? t.Ink : cell.End == "Auto" ? t.Best : t.Rim, size, SKTextAlign.Right, on ? SaveDial.Under : t.Shade);
                }
                if (stop?.Activate is { } act) b.Hit(shape, Doing(act));
            }
        });
    }

    private void Moves(TouchArt a, EditScene s)
    {
        var (p, t) = (a.P, DialTone.Current);
        var pitch = (p.Height - 7 - 46 + TouchPage.Gap) / 4;
        var held = At("m") is { } h && Padded($"m{h}") ? h : -1;
        a.Layer("rows", (s, held, _learn is null), b =>
        {
            for (var i = 0; i < 4; i++)
            {
                var (at, on) = (i, i == held);
                var (y0, y1) = (46 + i * pitch, 46 + (i + 1) * pitch - TouchPage.Gap);
                var m = (y0 + y1) / 2;
                var shape = p.Bent(p.Left, p.Right + 6, y0, y1);
                var facts = _moves[i] is { } id ? FactsOf(id) : null;
                var tint = facts is { } f && TypeFacts.IsValid(f.Type) ? InfoKit.TypeColor(f.Type).ToSKColor() : (SKColor?)null;
                b.A.Plate(shape, on ? DialPlate.Gloss : Refused?.Choice == BirthChoice.Moves && _moves[i] is not null ? TouchArt.Danger
                    : tint is { } c ? new(PksmPaint.Mix(c, t.Dark, 0.42f), PksmPaint.Mix(c, t.Dark, 0.72f), c, 1) : DialPlate.Cold, shadow: on);
                float X(float k, float y) => p.Left + p.E(y) + k;
                var end = p.Right + p.E(m) - 8;
                if (_moves[i] is not { } move)
                {
                    b.A.Text($"Move {i + 1}", X(16, m), m, on ? t.Ink : t.Rim, 24, shade: on ? SaveDial.Under : t.Shade);
                    b.A.Text("Auto", end, m, on ? t.Ink : t.Best, align: SKTextAlign.Right, shade: t.Shade);
                }
                else
                {
                    var (name, size) = TouchArt.Sized(Named(_data.MoveNames, move), end - X(16, m));
                    b.A.Text(name, X(16, m - 12), m - 12, on ? t.Ink : t.Rim, size, shade: on ? SaveDial.Under : t.Shade);
                    if (facts is { } known)
                    {
                        var y = m + 14;
                        b.A.TypeTag(known.Type, X(16, y), y - 7);
                        var x = X(26, y) + ChipArt.Measure(ChipArt.TypeName(known.Type)) + 12;
                        b.A.Text(string.Join("   ", new[] { known.Power > 0 ? $"Power {known.Power}" : "", known.Accuracy > 0 ? $"Accuracy {known.Accuracy}" : "", $"PP {known.PP}" }.Where(w => w.Length > 0)), x, y, on ? t.Ink : t.Rim, shade: t.Shade);
                    }
                }
                b.Hit(shape, Doing(() => MoveAsync(at)));
            }
        });
    }

    protected override void TouchCard(TouchArt a, EditScene s)
    {
        var (p, left) = (a.P, Parts.Card);
        a.Layer("card", (s, "new"), b =>
        {
            var t = DialTone.Current;
            var k = (p.Height - 54) / 306;
            var top = 146 * k;
            StoodAt(MonCard.Stands(b, _dial, s.Look, s.Types, left, top, draw: !Bare));
            var y = top + 22;
            var (name, size) = TouchArt.Sized(s.Name, p.Before(y, 14) - left - p.E(y) - 14);
            b.A.Text(name, left + p.E(y) + 14, y, t.Rim, size, shade: t.Shade);
            if (Refused is { } no)
            {
                // Why it could not be made stands where its stats were.
                var (who, told, _) = no.Said(_name);
                y += 28;
                foreach (var line in TouchArt.Words($"{who} {told}", p.Before(y, 18) - left - p.E(y) - 14, 7)) { b.A.Text(line, left + p.E(y) + 14, y, TouchArt.DangerInk); y += 16; }
                return;
            }
            if (_shown is not { } card) return;
            var stats = card.BaseStats;
            MonCard.Bars(b, [stats.Hp, stats.Atk, stats.Def, stats.SpA, stats.SpD, stats.Spe], left, 185 * k, 281 * k, 160);
            if (s.Facts.FirstOrDefault(f => f.Name == "Gender") is { Name: not null } gender) MonCard.Line(b, "Gender", gender.Value, left, 292 * k);
        }, new(left - 70, 0, p.Width + 1, p.Height + 1));
        a.Ends(null, null, "Make it", DeedNamed("Make it"), left: left);
    }
}
