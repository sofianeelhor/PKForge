using PKForge.App.Theme;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// A Pokémon's creation on the page for two thumbs: the ground of its file is the lab, its file writes itself under
// it as each thing is decided, its types' colours come back behind it, and it drops into the box.
internal sealed partial class BankChip
{
    private TouchBoard? _birthBoard;

    private void TouchBirth(SKCanvas c, SKImageInfo info, BankBirth s, float seconds)
    {
        var it = s.It;
        var tick = it.Tick = seconds * BirthTimeline.PerSecond;
        var m = it.Time.At(tick);
        var over = s.Over(info, tick);
        var there = s.There;
        var landed = tick >= it.Time.Land && there is not null;
        var scene = there is null ? s.Here : landed && tick >= it.Time.Home ? there : Lacking(there);
        var night = SkiaSharp.Views.Maui.Extensions.ToSKColor(UiTokens.Scrim);
        var board = _birthBoard ??= new(null, static () => { });
        TouchArrived(board);
        board.Paint(c, info, a => With(a, () =>
        {
            var l = LeanOf(a.P);
            var (cx, feet) = StandOf(l);
            var upper = l.Filed(0, l.Width, -4, l.Split, 0);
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
                    a.A.Rect(0, 0, l.Width + 1, l.Height + 1, night);
                }
                Whole(still.Page);
                return;
            }
            Page();

            // ── What it came from, leaving over the page ──
            if (m.Page < 1 && over is { } start)
            {
                if (start.Slides)
                {
                    a.A.Rect(0, 0, l.Width + 1, l.Height + 1, night.WithAlpha((byte)(night.Alpha * (1 - m.Page))));
                    Whole(start.Page, (l.Width + 20) * m.Page * l.P.Unit);
                }
                else
                {
                    var edge = l.Width + 130 - (l.Width + 260) * m.Page;
                    float E(float y) => edge - y * l.Slope;
                    a.A.Canvas.Save();
                    using (var side = DialArt.Path(TouchPage.Band(static _ => -500, E, -10, l.Height + 10, 0))) a.A.Canvas.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
                    Whole(start.Page);
                    a.A.Canvas.Restore();
                    a.A.Plate(TouchPage.Band(E, y => E(y) + 1.2f, -10, l.Height + 10, 0), DialPlate.Flat(BirthArt.Edge));
                }
            }
            // The one who leaves the window stays in sight over it.
            if (tick < 16 && !it.Time.IsRefused) Newborn();

            void Page()
            {
                a.Ground();
                var box = new ChipBeside(scene.Box, scene.Slots, [], []);
                TouchBox(a, info, l, box, 0, null, 0, null);
                if (landed && there!.Slots.ElementAtOrDefault(there.Cursor) is not null)
                {
                    // It drops into its slot, and hops once.
                    var since = tick - it.Time.Land;
                    var fall = 1 - Math.Clamp(since / 5, 0, 1);
                    a.A.Canvas.Save();
                    a.A.Canvas.Translate(0, tick >= it.Time.Home ? 0 : -20 * fall * fall - Drops[Math.Clamp((int)since - 5, 0, Drops.Length - 1)] * 2 / 3f);
                    One(a.A, l, new ChipBeside(there.Box, there.Slots, [], []), there.Cursor, true);
                    a.A.Canvas.Restore();
                }
                TouchHeader(a, l, scene, false, false, false, null, 0, static _ => { }, static () => { });
                TouchHalls(a, l, 0, scene.Total, scene.Items, static _ => { });
                TouchTools(a, l, [new("Boxes", "boxes", null), new("Search", "art_search", null), new("Import", "px_import", null), new("Export", "art_export", null)]);
                Lab();
                Told();
                a.Back(static () => { });
                TouchColumn(a, l, [new("", null, null), new("", null, null), new("", null, null), new("", null, null), new("", null, null), it.Time.Waiting ? new("", null, null) : new("Skip", "px_next", static () => { })]);
            }

            // ── The ground it stands on ──
            void Lab()
            {
                Grounds(a.A, l, l.Split);
                var room = new SKRect(l.E(l.Split) - 2, 0, l.Width + 1, l.Split);
                a.A.Canvas.Save();
                using (var sight = DialArt.Path(upper)) a.A.Canvas.ClipPath(sight, SKClipOperation.Intersect, !PixelArt.On);
                if (m.Ground < 1)
                {
                    a.Layer("lab", it.Body ?? (object)0, b => BirthArt.Lab(b.A, room, it.Body, cx, feet), room);
                    BirthArt.Scan(a.A, room, tick);
                    if (m.Going > 0) a.A.Rect(room.Left, room.Top, room.Right, room.Bottom, BirthArt.Toned(new(8, 30, 72)).WithAlpha((byte)(204 * Math.Min(1, m.Going * 1.3f))));
                    Named();
                    if (tick >= 16 || it.Time.IsRefused) Newborn();
                    if (tick < it.Time.Wall) BirthArt.Tell(a.A, it, m, tick, y => l.E(y) + 16, 16, l.Width - l.E(16) - 100);
                }
                if (m.Ground > 0 && there?.Shown is { } shown)
                {
                    // Its types' colours again, from the far edge, then as loud as its cry.
                    var from = l.Width + 130 + (l.E(0) - l.Width - 134) * m.Ground;
                    a.A.Canvas.Save();
                    if (m.Ground < 1)
                    {
                        using var side = DialArt.Path(TouchPage.Band(y => from - y * l.Slope, _ => l.Width + 600, -10, l.Height + 10, 0));
                        a.A.Canvas.ClipPath(side, SKClipOperation.Intersect, !PixelArt.On);
                    }
                    Crown(a, l, there, shown, null, new Roar((tick - it.Time.Wall - 5) / BirthTimeline.PerSecond), new());
                    a.A.Canvas.Restore();
                }
                a.A.Canvas.Restore();
                a.A.Plate(l.Filed(-4, 0, -4, l.Height + 4, 0), DialPlate.Flat(D.Light ? D.Edge : new SKColor(150, 178, 222)));
            }

            void Named()
            {
                var (ny, ly) = (l.Split - 50, l.Split - 22);
                var room = cx - 34 - l.E(ny) - 14;
                var name = it.Made?.DisplayName ?? it.Name;
                var size = ChipArt.Measure(name, 24) <= room ? 24 : 12;
                a.A.Text(ChipArt.Fit(name, room, size), l.E(ny) + 14, ny + (size > 12 ? 0 : 8), D.Rim, size, shade: D.Shade);
                if (it.Knows(BirthChoice.Level, tick)) a.A.Text($"Lv. {it.Shown.Level}", l.E(ly) + 14, ly, D.Rim, 24, shade: D.Shade);
            }

            // ── Its file, as far as it is decided ──
            void Told()
            {
                Tabs(a, l, 0, static _ => { });
                static float Written(float since) => since < 0 ? 0 : 1 - MathF.Pow(1 - Math.Min(1, (since + 1) / 5), 3);
                var full = Written(tick - it.Time.Full);
                Facts(a.A, l, it.Shown, there?.Shown is { } of ? BankMonCard.GameOf(of.Entry.Info) : "", there?.Shown?.Dex ?? ([], ""), name => name switch
                {
                    "Nature" => Written(it.Since(BirthChoice.Nature, tick)),
                    "Ability" => Written(it.Since(BirthChoice.Ability, tick)),
                    "Holds" => Written(it.Since(BirthChoice.Item, tick, BirthChoice.Ability)),
                    "Ball" => Written(it.Since(BirthChoice.Ball, tick)),
                    _ => there is null ? 0 : full,
                });
            }

            void Newborn()
            {
                if (it.Body is not { } mine || m.Going >= 1 || m.Ground >= 1) return;
                var big = StepOf(l, mine.Drawn, mine.Art.Width > 180 || mine.Art.Height > 180) * mine.Grain;
                var (x, foot, step) = (cx, feet - m.Up, big);
                var (real, shown) = (m.Real, 1f);
                if (tick < 16)
                {
                    // Out of the window, turning to light on its way.
                    if (s.Start?.Mon is { } was)
                    {
                        var k = was.Step * mine.Grain;
                        (x, foot, step) = (was.X + (cx - was.X) * m.Travel, was.Foot + (feet - was.Foot) * m.Travel, k + (big - k) * m.Travel);
                        if (m.Decided == 0) real = 1 - m.Light;
                    }
                    else shown = 1 - MathF.Pow(1 - Math.Clamp((tick - 9) / 7, 0, 1), 3);
                }
                if (shown > 0) mine.Draw(a.A, x, foot, step, real, tick, m.Going, shown);
            }
        }));
    }
}
