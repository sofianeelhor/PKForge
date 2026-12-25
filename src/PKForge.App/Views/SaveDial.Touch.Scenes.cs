using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// The page's two scenes, a trip to another game and a creation, on the page made for touch: the same moments
// as SaveDial.Trip and SaveDial.Birth, on its box, its card and its wheels. A touch anywhere skips them.
internal sealed partial class SaveDial
{
    private TouchBoard? _stage;
    private readonly TouchWheel _stageTeam = new("stage-team", false), _stageActs = new("stage-acts", true);

    private void EndStage()
    {
        if (_stage is null) return;
        _stage.Free();
        _stage = null;
        FreeTouch();
    }

    /// <summary>The parts of the page around a scene, which nothing touches while it plays.</summary>
    private void Sides(TouchArt a, SaveScene team, string holds, bool skips)
    {
        _stageTeam.Paint(a, TouchTeam(a.P, team, -1, static _ => { }), holds);
        a.Hub(0, static _ => { });
        _stageActs.Paint(a, skips ? [new("Skip", null, static () => { })] : [], "skip");
    }

    private static SKPoint Seat(TouchPage p, int place) => p.At(false, p.Radius - 36, (place - 2.5f) * p.Step);

    // ── A trip ─────────────────────────────────────────────────────────────

    private void TouchTrip(SKCanvas c, SKImageInfo info, TripScene s, float seconds)
    {
        var tick = MathF.Min(seconds * TripTimeline.PerSecond, s.Time.Length);
        var m = s.Time.At(tick);
        var last = s.Stops.Count - 1;
        (_stage ??= new(null, static () => { })).Paint(c, info, a => On(a, () =>
        {
            var p = a.P;
            var run = p.Right - p.Left + 6;
            var returning = m.Back > 0;
            var arrived = m.Place > last - 0.5f;
            var landed = m.Landed >= s.Members.Count;
            a.Ground();
            Framed(a, () =>
            {
                if (returning)
                {
                    LayBox(a, info, _touchBox, s.Here, -run * (1 - m.Back));
                    LayBox(a, info, _touchNext, s.There, run * m.Back);
                    return;
                }
                for (var i = 0; i <= last; i++)
                    if (MathF.Abs(i - m.Place) * run < run + 5)
                        LayBox(a, info, i % 2 == 0 ? _touchBox : _touchNext, (i == last ? s.There : s.Here) with { Box = i, Slots = [], Wall = s.Stops[i].Wall }, (i - m.Place) * run);
                if (m.Grown < 1) Standing(m.Place > 0 ? "crowd-there" : "crowd-here", m.Place > 0 ? Without(s) : s.Leaving, 1 - m.Grown);
                if (m.Landed > 0) for (var i = 0; i < s.There.Slots.Count; i++) if (s.Members.Take(m.Landed).Any(x => x.To == i)) TouchOne(a.A, p, s.There, i, landed && i == s.There.Cursor);
            });
            var stop = returning ? 0 : (int)MathF.Round(m.Place);
            TouchBar(a, stop == 0 ? s.Here : stop == last ? s.There : s.Here with { Box = -stop - 1, Title = s.Stops[stop].Name, Slots = [] }, false, null, 0, static _ => { }, null);

            if (s.Count == 1 && s.Shown is { } mon) TouchHead(a, s.Here with { Shown = mon, HasCry = false, Pending = false }, null, null, new(), picture: false);
            else a.NamePlate(s.Who, p.Card + 14, p.Before(20, 20) - p.Card);
            Journey(a, s, !returning && m.Place < 0.5f, arrived);
            Sides(a, returning || !arrived ? s.Here : s.There, returning || !arrived ? "here" : "there", true);

            if (landed) Together(a.A, s, last, p.Before(70, 4), HeadFoot - 2);
            foreach (var i in Enumerable.Range(0, s.Members.Count).OrderBy(i => s.Group[i].Depth))
                if (i >= m.Landed) Fly(a, s, i, m, tick, run);

            void Standing(string name, SaveScene scene, float alpha)
            {
                using var ink = alpha < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) } : null;
                a.Layer(name, 0, b => On(b, () => { for (var i = 0; i < scene.Slots.Count; i++) TouchOne(b.A, p, scene, i, false); }), new(p.Left + MathF.Min(p.E(p.Top), p.E(p.Foot)) - 3, p.Top - 3, p.Right + 4, p.Foot + 3), ink);
            }
        }));
    }

    private void Fly(TouchArt a, TripScene s, int index, TripMoment m, float tick, float run)
    {
        var p = a.P;
        var member = s.Members[index];
        var last = s.Stops.Count - 1;
        var (grown, up) = s.Time.Of(index, tick);
        var ending = tick >= s.Time.Landing;
        var (slot, scene) = ending ? (member.After, s.There) : (member.Before, s.Here);
        var small = Tall(slot, scene.Bdsp);
        // From its slot, its place in the party, or the box's name when it stands in another box.
        var bar = new SKPoint(p.Right - 80 + p.E(22), 22);
        var start = ending ? member.To >= 0 ? TouchSlot(p, member.To, scene.Slots.Count) : bar
            : member.From >= 0 ? TouchSlot(p, member.From, scene.Slots.Count)
            : member.FromTeam >= 0 ? Seat(p, member.FromTeam) : bar;
        var (dx, feet, _) = s.Members.Count == 1 ? (0, 258, 0) : s.Group[index];
        feet = p.Top + (feet - Dial.BoxTop) * (p.Foot - p.Top) / (Dial.BoxBottom - Dial.BoxTop);
        var middle = (p.Left + p.Right) / 2 + p.E(s.Members.Count == 1 ? p.Cy : feet) + dx;
        var x = start.X + (middle - start.X) * grown;
        var foot = start.Y + small / 2 + (feet - start.Y - small / 2) * grown - up;
        for (var i = (int)m.Place; i <= Math.Min(last, (int)MathF.Ceiling(m.Place)); i++)
        {
            a.A.Canvas.Save();
            if (m.Place > (int)m.Place)
            {
                // The edge between two boxes is where one drawing ends and the next begins.
                var edge = p.Left + (i == (int)m.Place ? i + 1 - m.Place : i - m.Place) * run;
                using var side = DialArt.Path(i == (int)m.Place ? TouchPage.Band(static _ => -400, y => edge + p.E(y), -10, p.Height, 0) : TouchPage.Band(y => edge + p.E(y), y => p.Width + 400, -10, p.Height, 0));
                a.A.Canvas.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
            }
            Drawn(a.A, member, slot, i, x, foot, small, grown, s.BigStep(i), scene.Bdsp);
            a.A.Canvas.Restore();
        }
    }

    /// <summary>From which box to which, and what the other game changed; the bright one is where it is.</summary>
    private static void Journey(TouchArt a, TripScene s, bool here, bool arrived)
    {
        var p = a.P;
        a.Layer("journey", (here, arrived), b =>
        {
            var (t, d) = (DialTone.Current, b.A);
            b.Panel(HeadFoot);
            foreach (var (y, stop, title, word, lit) in new[] { (HeadFoot + 10, s.Stops[0], s.Members.All(m => m.FromTeam >= 0) ? "Party" : s.Here.Title, "From", here), (HeadFoot + 60, s.Stops[^1], s.There.Title, "To", arrived) })
            {
                d.Plate(TouchPage.Band(v => p.Card + 12 + p.E(v), v => p.Before(v, 14), y, y + 45), lit ? DialPlate.Gloss : DialPlate.Flat(t.Dark), shadow: lit);
                var (from, to) = (p.Card + 60 + p.E(y + 22), p.Before(y + 22, 22));
                if (stop.Icon is { } icon) GameIcon(d, icon, from - 23, y + 22, 32, lit ? 1 : 0.6f);
                var name = lit ? t.Ink : t.Value;
                var (text, size) = TouchArt.Sized(stop.Name, to - from, 20);
                d.Text(text, from, y + 15, name, size, shade: lit ? Under : t.Shade);
                var quiet = lit ? t.Ink : t.Label;
                d.Text(ChipArt.Fit(title, to - from - ChipArt.Measure(word) - 8), from, y + 34, quiet);
                d.Text(word, to, y + 34, quiet, align: SKTextAlign.Right);
            }
            var lines = new CardLines(b, HeadFoot + 118, 0);
            lines.Band("Changes");
            foreach (var (label, value) in s.Changes.Count == 0 ? [("Nothing", "")] : s.Changes)
                if (lines.Y < p.Height - 16) lines.Fact(label, value);
        }, new(p.Card - 90, HeadFoot - 2, p.Width - 60, p.Height + 1));
    }

    // ── A creation ─────────────────────────────────────────────────────────

    private void TouchBirth(SKCanvas c, SKImageInfo info, SaveBirth s, float seconds)
    {
        var it = s.It;
        var tick = it.Tick = seconds * BirthTimeline.PerSecond;
        var m = it.Time.At(tick);
        var over = s.Over(info, tick);
        var there = s.There;
        var slot = there?.Cursor ?? -1;
        var landed = m.Landing >= 1;
        (_stage ??= new(null, static () => { })).Paint(c, info, a => On(a, () =>
        {
            var p = a.P;
            var feet = p.Top + (p.Foot - p.Top) * 0.92f;
            var middle = (p.Left + p.Right) / 2 + p.E((p.Cy + feet) / 2);
            void Whole(SKImage picture, float shift = 0)
            {
                a.A.Canvas.Save();
                a.A.Canvas.SetMatrix(a.Board.Base);
                a.A.Canvas.DrawImage(picture, MathF.Round(shift), 0);
                a.A.Canvas.Restore();
            }
            if (m.Page <= 0 && m.Light <= 0 && over is { Mon: null } still)
            {
                // Not begun yet, or over: what it leaves from, as it is.
                if (still.Slides)
                {
                    Page();
                    a.A.Rect(0, 0, p.Width + 1, p.Height + 1, Dimmed);
                }
                Whole(still.Page);
                return;
            }
            Page();
            BirthArt.Tell(a.A, it, m, tick, y => p.Left + 18 + p.E(y), p.Top + 18, p.Right - p.Left - 36);

            // ── What it came from, leaving over the page ──
            if (m.Page < 1 && over is { } start)
            {
                if (start.Slides)
                {
                    a.A.Rect(0, 0, p.Width + 1, p.Height + 1, Dimmed.WithAlpha((byte)(Dimmed.Alpha * (1 - m.Page))));
                    Whole(start.Page, 520 * m.Page * p.Unit);
                }
                else
                {
                    var edge = p.Width + 60 - (p.Width + 160) * m.Page;
                    a.A.Canvas.Save();
                    using (var side = DialArt.Path(TouchPage.Band(static _ => -500, y => edge + p.E(y), -10, p.Height + 10, 0))) a.A.Canvas.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
                    Whole(start.Page);
                    a.A.Canvas.Restore();
                    a.A.Plate(TouchPage.Band(y => edge + p.E(y), y => edge + 1.2f + p.E(y), -10, p.Height + 10, 0), DialPlate.Flat(BirthArt.Edge));
                }
            }
            Newborn();

            void Page()
            {
                a.Ground();
                Framed(a, () =>
                {
                    if (m.Ground < 1) Bare();
                    if (m.Ground <= 0 || there is null) return;
                    // Its own ground again, from the far edge.
                    a.A.Canvas.Save();
                    if (m.Ground < 1)
                    {
                        using var side = DialArt.Path(TouchPage.Band(y => p.Right + 8 - (p.Right - p.Left + 16) * m.Ground + p.E(y), y => p.Width + 400, -10, p.Height + 10, 0));
                        a.A.Canvas.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
                    }
                    LayBox(a, info, _touchNext, landed ? there : Lacking(there), 0);
                    if (landed && !there.OnTeam && slot < there.Slots.Count) TouchOne(a.A, p, there, slot, true);
                    a.A.Canvas.Restore();
                });
                TouchBar(a, there ?? s.Here, false, null, 0, static _ => { }, null);
                Told();
                Wheels();
            }

            void Bare()
            {
                LayBox(a, info, _touchBox, s.Here, 0);
                // The box as it was shows until the light is all there, and again as the light leaves.
                var lit = it.Refused is not null && tick >= it.Time.Back ? m.Page : m.Light;
                if (lit <= 0) return;
                var lab = new SKRect(p.Left + MathF.Min(p.E(p.Top), p.E(p.Foot)) - 4, p.Top, p.Right + 4, p.Foot);
                using var part = lit < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * lit)) } : null;
                a.Layer("lab", it.Body ?? (object)0, b => BirthArt.Lab(b.A, lab, it.Body, middle, feet), lab, part);
                if (lit < 1) return;
                BirthArt.Scan(a.A, lab, tick);
                if (m.Going > 0) a.A.Rect(lab.Left, lab.Top, lab.Right, lab.Bottom, BirthArt.Toned(DarkLab).WithAlpha((byte)(204 * Math.Min(1, m.Going * 1.3f))));
            }

            // ── Its file, as far as it is decided ──
            void Told()
            {
                var mon = it.Shown;
                var file = (there ?? s.Here) with { Shown = mon, Pending = false, HasCry = false, Tab = 0 };
                if (it.Knows(BirthChoice.Level, tick))
                    TouchHead(a, file with { Pending = there?.Pending ?? false }, it.Made?.DisplayName ?? it.Name, m.Voice, new(), picture: it.Made is not null && m.Landing > 0.6f);
                else
                {
                    a.NamePlate(it.Name, p.Card + 14, p.Before(20, 44) - p.Card - p.E(20) - 14);
                    var tx = p.Card + 22 + p.E(50);
                    foreach (var type in it.Types.Where(TypeFacts.IsValid).Take(2)) tx = a.A.TypeTag(type, tx, 42) + 4;
                }
                a.Layer("blank", 0, b => b.Panel(HeadFoot), new(p.Card - 90, HeadFoot - 2, p.Width - 60, p.Height + 1));
                var foot = p.Height - 50;
                var k = InfoGrain(foot);
                void Show(float top, float bottom, float share)
                {
                    if (share <= 0) return;
                    a.A.Canvas.Save();
                    a.A.Canvas.ClipRect(new SKRect(0, HeadFoot + 4 + top * k, p.Card - 60 + (p.Width - p.Card + 60) * share, bottom >= 200 ? foot : HeadFoot + 4 + bottom * k));
                    a.Layer("told", mon, b => On(b, () => Info(b, mon, foot)), new(p.Card - 90, HeadFoot, p.Width - 60, foot));
                    a.A.Canvas.Restore();
                }
                static float Written(float since) => since < 0 ? 0 : 1 - MathF.Pow(1 - Math.Min(1, (since + 1) / 5), 3);
                var row = 0;
                foreach (var (_, _, choice, instead) in Lines(mon)) { Show(1 + 18 * row, 19 + 18 * row, Written(it.Since(choice, tick, instead))); row++; }
                Show(55, InfoStats, Written(it.Since(BirthChoice.Moves, tick, BirthChoice.Ball)));
                Show(InfoStats, 200, Written(it.Since(BirthChoice.Ivs, tick)));
                if (tick >= it.Time.Full) a.FootTabs(CardTabs, 0, static _ => { });
            }

            // ── The wheels: the party, and what is to be decided ──
            void Wheels()
            {
                var deciding = m.In > 0 && m.Out <= 0.5f;
                if (deciding && it.Values.Count > 0)
                {
                    var on = Math.Clamp((int)MathF.Round(m.Wheel), 0, it.Values.Count - 1);
                    _stageTeam.Paint(a, [.. it.Values.Select((v, i) => new TouchSlice(v.Name, v.Icon, static () => { }, i == on ? TouchLook.Lit : TouchLook.Cold))], "birth", MathF.Min(p.Step, p.Step * 6 / it.Values.Count));
                    a.Hub(0, static _ => { });
                    _stageActs.Paint(a, it.Time.Waiting ? [] : [new("Skip", null, static () => { })], "skip");
                }
                else Sides(a, there is null ? s.Here : there.OnTeam && !landed ? Lacking(there) : there, there is null ? "before" : "after", !it.Time.Waiting);
            }

            void Newborn()
            {
                if (it.Body is not { } mine || m.Going >= 1 || landed) return;
                var big = mine.Step;
                var (x, foot, step) = (middle, feet - m.Up, big);
                var (real, shown) = (m.Real, 1f);
                if (tick < 16)
                {
                    // Out of the window, turning to light on its way.
                    if (s.Start?.Mon is { } from)
                    {
                        var k = from.Step * mine.Grain;
                        (x, foot, step) = (from.X + (middle - from.X) * m.Travel, from.Foot + (feet - from.Foot) * m.Travel, k + (big - k) * m.Travel);
                        if (m.Decided == 0) real = 1 - m.Light;
                    }
                    else shown = 1 - MathF.Pow(1 - Math.Clamp((tick - 9) / 7, 0, 1), 3);
                }
                if (m.Landing > 0 && there is not null && (there.OnTeam ? there.Team.ElementAtOrDefault(slot)?.Slot : there.Slots.ElementAtOrDefault(slot)) is { } born)
                {
                    var small = Tall(born, there.Bdsp);
                    var goal = there.OnTeam ? Seat(p, slot) : TouchSlot(p, slot, there.Slots.Count);
                    var tall = mine.Rows * big / 3;
                    var high = tall + (small - tall) * m.Landing;
                    (x, foot) = (middle + (goal.X - middle) * m.Landing, feet + (goal.Y + small / 2 - feet) * m.Landing);
                    if (m.Landing < 0.62f) mine.Draw(a.A, x, foot, high * 3 / mine.Rows, 1, tick);
                    else Mon(a.A, born, x, foot - high / 2, Step * high / small, there.Bdsp);
                }
                else if (shown > 0) mine.Draw(a.A, x, foot, step, real, tick, m.Going, shown);
            }
        }));
    }
}
