using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// What the fan asks: what to do with the chosen one, and, when some are kept, with the others. The
// wheel goes down, those it is about have the stage, and the choices stand on its curve.
internal sealed partial class CompareFan
{
    /// <param name="Done">It is about the others, those kept have the stage.</param>
    /// <param name="Stays">Which of the others can't be released, and why.</param>
    private sealed record Asking(bool Done, IReadOnlyList<CompareAction> Rows, int Row, string Stays = "");

    private Asking? _asking;
    // The last one, while it goes away.
    private Asking? _asked;

    /// <summary>How far the stage has come, 0 to 1.</summary>
    private float Stage() => _asked is null ? 0 : _asking is not null ? DialShapes.Settle(At("ask")) : 1 - DialShapes.Settle(At("ask"));

    private List<CompareAction> Actions()
    {
        List<CompareAction> rows = [.. _table.ActionsFor(_chosen)];
        if (Count < CompareTray.Most) rows.Add(new(CompareWish.Another, "Another one", "px_range", "Up to six"));
        return rows;
    }

    private void AskActions()
    {
        if (Actions() is { Count: > 0 } rows) Raise(new(false, rows, 0));
    }

    /// <summary>The others are marked for the page's own menu, or released at once; nothing is chosen for the player.</summary>
    private void AskDone()
    {
        if (_kept.Count == 0) return;
        var others = Enumerable.Range(0, Count).Where(i => !_kept.Contains(i)).ToList();
        if (others.Count == 0) { Tell("Nothing to release."); return; }
        var rows = new List<CompareAction>();
        if (others.Exists(i => _table.Elsewhere(i) is null)) rows.Add(new(CompareWish.MarkOthers, "Mark the others", "px_selectall", "To move or send them"));
        var plan = _table.PlanOthers(_kept);
        var stays = CompareOthers.Stays(plan, i => MonComparison.NameOf(_model.Mons[i]));
        if (plan.Going > 0)
        {
            var names = string.Join(", ", others.Except(plan.Staying.Select(s => s.Index)).Select(i => MonComparison.NameOf(_model.Mons[i])));
            rows.Add(new(CompareWish.ReleaseOthers, "Release the others", "art_release", ChipArt.Measure(names) < 130 ? names : $"{plan.Going} Pokémon"));
        }
        if (rows.Count == 0) { Tell(stays + "."); return; }
        Raise(new(true, rows, 0, stays));
    }

    private void Raise(Asking asking)
    {
        _asked = _asking = asking;
        MenuSounds.Play(MenuSound.Open);
        Play("ask", 0.36f);
        Redraw();
    }

    private void CloseAsk()
    {
        if (_asking is null) return;
        _asking = null;
        MenuSounds.Closed(this);
        Play("ask", 0.3f);
        Redraw();
    }

    private void PressAsk(PadButton button)
    {
        if (_asking is not { } asking) return;
        switch (button)
        {
            case PadButton.A: Do(asking.Row); break;
            // Its own key closes it too.
            case PadButton.B:
            case PadButton.X when !asking.Done:
            case PadButton.Start when asking.Done: CloseAsk(); break;
            case PadButton.Up: Point(asking.Row - 1); break;
            case PadButton.Down: Point(asking.Row + 1); break;
        }
    }

    private void Point(int row)
    {
        if (_asking is not { } asking) return;
        _asked = _asking = asking with { Row = (row + asking.Rows.Count) % asking.Rows.Count };
        Redraw();
    }

    private void Do(int row)
    {
        if (_asking is not { } asking) return;
        if (_table.DoHere(_chosen, asking.Rows[row].Wish) is not { } said)
        {
            Leave(new(asking.Rows[row].Wish, _chosen, _page, [.. _kept.Order()]));
            return;
        }
        // Done without leaving: the row says what it would do next.
        Tell(said);
        _asked = _asking = asking with { Rows = Actions(), Row = row };
        Redraw();
    }

    // ── The stage ──────────────────────────────────────────────────────────

    private void Ask(ChipArt a, float stage)
    {
        if (_asked is not { } asked) return;
        var (w, foot) = (a.Page.Width, 331 + a.Page.Spare);
        var rim = new Dial(a.Page).PanelX + 4;
        int[] stars = asked.Done ? [.. _order.Where(_kept.Contains)] : [_chosen];
        var slide = -(1 - stage) * (rim + 12);
        if (stage >= 1) Keep(a, "stage", (string.Join(',', stars), rim, _model), art => Window(art, stars, rim, foot));
        else
        {
            a.Canvas.Save();
            a.Canvas.Translate(ChipArt.Round(slide), 0);
            Window(a, stars, rim, foot);
            a.Canvas.Restore();
        }
        if (_asking is not null) Tap(new SKRect(0, -a.Page.Spare, w + 1, foot), CloseAsk);
        Choices(a, asked, rim, w, foot, (1 - stage) * (w - rim + 60));
    }

    private static float Curve(float x, float y) => x + Dial.E(y);

    /// <summary>What is left of a curve, between two of them.</summary>
    private static SKPath Between(float left, float right, float top, float bottom)
    {
        var path = new SKPath();
        const int n = 40;
        for (var i = 0; i <= n; i++)
        {
            var y = top + (bottom - top) * i / n;
            if (i == 0) path.MoveTo(Curve(right, y), y); else path.LineTo(Curve(right, y), y);
        }
        for (var i = n; i >= 0; i--)
        {
            var y = top + (bottom - top) * i / n;
            path.LineTo(left < 0 ? left : Curve(left, y), y);
        }
        path.Close();
        return path;
    }

    private static readonly (float X, float Width, float Height, int Type)[] StageBeams = [(0, 60, 1.2f, 1), (72, 11, .9f, 1), (98, 46, 1.1f, 2), (158, 9, .8f, 2), (190, 60, 1, 1)];

    /// <summary>Those it is about, next to each other, each in its own colours.</summary>
    private void Window(ChipArt a, int[] stars, float rim, float foot)
    {
        var t = DialTone.Current;
        var top = -a.Page.Spare;
        var wide = (rim - 30) / stars.Length;
        for (var i = 0; i < stars.Length; i++)
        {
            var mon = _model.Mons[stars[i]];
            var (left, right) = (i == 0 ? -10 : 30 + wide * i, 30 + wide * (i + 1));
            using var shape = Between(left, right, top - 2, foot + 2);
            a.Plate(shape, DialPlate.Flat(t.Panel));
            var first = MathF.Max(0, 30 + wide * i);
            a.Inside(shape, () =>
            {
                a.Beams(y => (stars.Length == 1 ? 110 : first + 4) + Dial.E(y), top, foot + 2, StageBeams, TypesOf(mon), 0.6f, 0, stars.Length == 1 ? 1 : wide / 250);
                if (BodyOf(stars[i]) is not { } body) return;
                var face = FaceOf(stars[i], body);
                var middle = first + wide / 2 - 4;
                if (stars.Length == 1)
                {
                    var step = body.Step(rim - 20, foot - top - 8, mon.IsEgg ? 48 : 12);
                    if (!body.Large) step = Whole(a, step);
                    a.Body(body, new(ChipArt.Round(rim / 2), foot), step);
                    return;
                }
                // Several share the stage: each one's face in the middle of its part.
                var k = body.Large ? 960f / Math.Max(body.Drawn.Width, body.Drawn.Height) * (stars.Length > 3 ? 0.7f : 1) : Whole(a, mon.IsEgg ? 15 : stars.Length switch { 2 => 10, 3 => 9, 4 => 7, _ => 6 });
                var (bw, bh) = (body.Drawn.Width * k / 3, body.Drawn.Height * k / 3);
                var y = MathF.Min(MathF.Max(foot, 120 + bh * (1 - face.Y)), 140 + bh * (1 - face.Y));
                a.Body(body, new(middle + Dial.E(y - bh * (1 - face.Y)) + bw * (0.5f - face.X), y), k);
            });
        }
        for (var i = 1; i <= stars.Length; i++)
        {
            using var cut = new SKPath();
            for (var y = top - 4; y <= foot + 4; y += 6) { var x = Curve(30 + wide * i, y); if (y == top - 4) cut.MoveTo(x, y); else cut.LineTo(x, y); }
            if (i < stars.Length) a.Outline(cut, t.Shade, 4.4f);
            a.Outline(cut, i < stars.Length ? t.Rim : t.Edge, i < stars.Length ? 2 : 1.2f);
        }
        if (stars.Length == 1) return;
        for (var i = 0; i < stars.Length; i++)
        {
            var mon = _model.Mons[stars[i]];
            var name = ChipArt.Fit(MonComparison.NameOf(mon), wide - 20 - (mon.IsShiny ? 12 : 0));
            var width = ChipArt.Round(ChipArt.Measure(name)) + 14 + (mon.IsShiny ? 12 : 0);
            var y = foot - 22;
            var x = ChipArt.Round(Curve(30 + wide * i + wide / 2, y) - width / 2 - 6);
            a.Plate(DialArt.Lean(MathF.Max(3, x), MathF.Max(3, x) + width, y - 8, y + 8, 16 * DialShapes.BannerLean, 2.5f), DialShapes.Good);
            a.Say(name, MathF.Max(3, x) + 8, y, t.Rim);
            if (mon.IsShiny) a.Glyph(DialArt.Star, MathF.Max(3, x) + width - 11, y - 5, Pksm.ShinyGold);
        }
    }

    private void Choices(ChipArt a, Asking asked, float rim, float w, float foot, float slide)
    {
        var t = DialTone.Current;
        var mon = Mon;
        if (asked.Done) a.Banner($"{_kept.Count} to keep", w + 11 + slide, 8, 44, DialPlate.Gloss, 36, SKTextAlign.Right, 176);
        else
        {
            var level = mon.IsEgg ? "" : $"Lv. {mon.Level}";
            var place = ChipArt.Fit(_table.Entries[_chosen].Where, 160);
            var lv = level.Length > 0 ? ChipArt.Measure(level) + 8 : 0;
            a.Plate(DialArt.Lean(w - 16 - ChipArt.Measure(place) - lv - 8 + slide, w + 14 + slide, 48, 64, 16 * DialShapes.BannerLean, 2.5f), DialShapes.Dark);
            a.Banner(MonComparison.NameOf(mon), w + 11 + slide, 8, 44, DialPlate.Gloss, 36, SKTextAlign.Right, 176, mon.IsShiny);
            a.Say(level, w - 8 + slide, 56, t.Best, SKTextAlign.Right);
            a.Say(place, w - 8 - lv + slide, 56, t.ColdInk, SKTextAlign.Right);
        }
        var pitch = MathF.Min(50.5f, (foot - 77) / asked.Rows.Count);
        // Six rows are low ones: the two lines close up, so the second stays off the plate's edge.
        var (up, down) = pitch < 46 ? (9.5f, 9.5f) : (7f, 13f);
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < asked.Rows.Count; i++)
            {
                var on = i == asked.Row;
                if (on != (pass == 1)) continue;
                var row = asked.Rows[i];
                var (y0, y1) = (74 + i * pitch, 74 + i * pitch + pitch - 4.5f);
                var (y, late) = ((y0 + y1) / 2, slide * (1 + i * 0.12f));
                var edge = rim + (on ? -2 : 10) + late;
                DialPoint[] shape = [new(w + 14 + slide, y1), new(Curve(edge, y1), y1, 4), new(Curve(edge, y), y), new(Curve(edge, y0), y0, 4), new(w + 14 + slide, y0)];
                a.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                var x = Curve(edge, y);
                SaveDial.Icon(a, row.Icon, x + 24, y, on ? t.Ink : t.ColdInk, 2);
                var room = w - x + late - 54;
                var size = DialShapes.SizeFor(row.Name, room, 24);
                a.Say(row.Name, x + 46, y - (row.Why.Length > 0 ? up : 0), t.Rim, size: size);
                if (row.Why.Length > 0) a.Say(ChipArt.Fit(row.Why, room), x + 47, y + down, on ? t.Ink : t.ColdInk);
                var which = i;
                if (_asking is not null) Tap(shape, () => Do(which));
            }
    }
}
