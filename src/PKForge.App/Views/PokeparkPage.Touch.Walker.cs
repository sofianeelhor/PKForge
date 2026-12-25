using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The Pokéwalker under the fingers: its pages down the left, the device in the right hand, and one plate that does what the page is for.</summary>
public sealed partial class PokeparkPage
{
    private sealed partial class WalkerWindow
    {
        private readonly ParkRoll _whoRoll = new(), _whereRoll = new();

        public override void DrawTouch()
        {
            if (_setup is { } setup) { if (setup.Where) Courses(setup); else Walkers(setup); return; }
            P.Heading("Pokéwalker", $"{Number(_state.Watts)} watts · {Number(_state.LifetimeSteps)} steps in all");
            if (_ask is { } ask)
            {
                P.Question(ask.Head, ask.Text, ask.Yes, null, () => P.PressNow(PadButton.A), "Not now", () => P.PressNow(PadButton.B));
                return;
            }
            var foot = P.Foot;
            var (pitch, wide) = ((foot - 60 - 46) / Pages.Length, 356f);
            for (var i = 0; i < Pages.Length; i++)
            {
                var index = i;
                var (y, h, on) = (MathF.Round(46 + i * pitch), MathF.Floor(pitch) - 3, Sel == i);
                var right = wide + (foot - y - h) * Slant;
                Pen.Blade(-40, y, right + 40, h, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant));
                Pen.Text(24, y + h / 2, Names[i], Pen.On(on ? 1 : 0));
                if (_ready) Pen.Text(right - 6, y + h / 2, ValueOf(Pages[i]), on ? T.Low : T.Soft, align: SKTextAlign.Right);
                if (!Searching) Pen.Hit(0, y - 1, right, pitch, () => { if (Sel != index) (Sel, _line, _lcd) = (index, "", ""); });
            }
            Road(foot);
            Device();
            if (Searching || P._words is not null) return;
            var act = Page switch
            {
                WalkerPage.Walk => _state.Walk is null ? "Start a walk" : _source == WalkerStepSource.NeedsPermission ? "Count my steps" : null,
                WalkerPage.Radar or WalkerPage.Dowsing => "Search",
                WalkerPage.Bag => "Come home",
                WalkerPage.Sync => "Sync",
                _ => _background.CountsClosed(_state) ? "Turn off" : "Turn on",
            };
            var how = new Thumb("How it works", () => P.PressNow(PadButton.Y));
            // The two stand under the device, side by side.
            if (act is not null && _ready) Pair(_busy ? "One moment…" : act, () => P.PressNow(PadButton.A), how);
            else Pair(null, null, how);
        }

        private void Pair(string? act, Action? go, Thumb how)
        {
            const float high = 52;
            var (y, x) = (Pen.H - 65, Pen.W);
            if (act is not null)
            {
                var w = Math.Max(150, ParkPen.Wide(act, 2) + 50);
                x -= w;
                Pen.Card(x, y, w + 20, high, T.Lit, 1, Slant);
                Pen.Text(x + w / 2 + 5, y + 26, act, T.Ink, 2, SKTextAlign.Center);
                Pen.Hit(x + 4, y, w, high, go!);
                x -= 3;
            }
            var small = ParkPen.Wide(how.Text) + 38;
            Pen.Blade(x - small, y, small + (act is null ? 20 : 0), high, new ParkBlade(Slope: Slant));
            Pen.Text(x - small / 2 + 4, y + 26, how.Text, T.Text, align: SKTextAlign.Center);
            Pen.Hit(x - small + 4, y, small, high, how.Tap);
        }

        private void Road(float foot)
        {
            var next = WalkerRules.NextLocked(_state);
            var from = next is { Index: > 0 } ? WalkerCourses.Find(next.Index - 1)!.Watts : 0;
            var f = next is null ? 1 : Math.Clamp((_state.LifetimeWatts - from) / (float)Math.Max(1, next.Watts - from), 0, 1);
            const float wide = 340;
            var y = foot - 34;
            var at = Pen.Go("road", f, 60, 16);
            Pen.Blade(-30, y, wide, 12, new ParkBlade(Fill: (at * (wide - 40) + 40) / wide));
            if (_state.Walk is { } walk) P.Icon(new SpriteLook(walk.Species, walk.Form, walk.Shiny), 4 + at * (wide - 40), y - 9 - MathF.Abs(Pen.Wave(180)) * 3);
            if (P._words is not null) return;
            var hint = Hint();
            var text = next is null ? "Every course is open" : _state.LifetimeWatts >= next.Watts ? $"{next.Name} needs a synced HeartGold or SoulSilver save"
                : $"{next.Name} opens in {Number(next.Watts - _state.LifetimeWatts)} W";
            // What the page has to say comes first; the road is told by its gauge.
            Pen.Air(16, y + 24, ParkPen.Cut(hint.Length > 0 ? hint : text, 400));
        }

        /// <summary>The device half as large again, so that the thumb finds what is on its screen.</summary>
        private void Device()
        {
            var k = P.WholeScale(Pen.H > 420 ? 5 / 3f : 4 / 3f);
            var (x, y) = (MathF.Round(Pen.W - WalkerDevice.Width * k - 16), Pen.H > 420 ? 60f : 14f);
            void Piece(SKImage image, float left, float top) => Pen.Cloth.Detailed(image, x + (left + image.Width / 2f) * k, y + (top + image.Height / 2f) * k, image.Width * k);
            if (_device is { } art)
            {
                Piece(art.Shell, 0, 0);
                for (var i = 0; i < 3; i++)
                {
                    var r = WalkerDevice.Buttons[i];
                    Piece(_down == i && Clock - _pressedAt < 160 ? art.Pressed[i] : art.Buttons[i], r.Left, r.Top);
                    if (Searching) continue;
                    var button = i switch { 0 => PadButton.L, 1 => PadButton.A, _ => PadButton.R };
                    var (cx, cy) = (x + r.MidX * k, y + r.MidY * k);
                    Pen.Hit(cx - 24, cy - 24, 48, 48, () => P.PressNow(button));
                }
            }
            var s = WalkerDevice.Screen;
            Piece(Lcd(), s.Left, s.Top);
            if (!Searching || _rustle >= 0 || _targets.Count == 0) return;
            // Each bush or patch answers over its whole share of the screen and of the shell round it.
            var across = _targets.Count / 2;
            var lcd = SKRect.Create(x + s.Left * k - 16, y + s.Top * k - 14, s.Width * k + 32, s.Height * k + 28);
            for (var i = 0; i < _targets.Count; i++)
            {
                var index = i;
                Pen.Hit(lcd.Left + i % across * lcd.Width / across, lcd.Top + i / across * lcd.Height / 2, lcd.Width / across, lcd.Height / 2, () => { _target = index; P.PressNow(PadButton.A); });
            }
        }

        /// <summary>Who goes: everyone who lives here, one tap.</summary>
        private void Walkers(Setup s)
        {
            P.Heading("Who goes for a walk?");
            const int across = 10;
            const float h = 56;
            var folk = Folk;
            var rows = Math.Max(1, (folk.Count + across - 1) / across);
            var area = new SKRect(0, 46, Pen.W, P.Foot);
            var (wide, step) = (Pen.W - 104, (Pen.W - 120) / across);
            if (P._padHand) _whoRoll.Show(s.Mon / across * (h + 3), (s.Mon / across + 1) * (h + 3), area.Height);
            P.Rolling(area, _whoRoll, rows * (h + 3) - 3, hit =>
            {
                for (var r = 0; r < rows; r++)
                {
                    var y = area.Top + r * (h + 3) - _whoRoll.At;
                    if (y + h < area.Top || y > area.Bottom) continue;
                    var x = 40 + (P.Foot - y - h) * Slant;
                    Pen.Blade(x, y, wide - 40, h, new ParkBlade(Slope: Slant));
                    for (var c = 0; c < across && r * across + c < folk.Count; c++)
                    {
                        var index = r * across + c;
                        var left = x + 4 + c * step * 0.99f;
                        P.BigIcon(folk[index], left + step / 2 + h / 2 * Slant, y + h / 2);
                        if (s.Mon == index) P.Rim(left, y, step, h);
                        hit(left + h / 2 * Slant, y, step, h + 3, () => { s.Mon = index; P.PressNow(PadButton.A); });
                    }
                }
            });
        }

        /// <summary>Where to: every open course with who lives there; one tap and it is off.</summary>
        private void Courses(Setup s)
        {
            var mon = Folk[Math.Min(s.Mon, Folk.Count - 1)];
            P.Heading($"Where to, {ParkPen.Cut(mon.Name, Pen.W - 260, 2)}?");
            const float h = 48;
            var open = Open;
            var types = HabitatCatalog.TypesFor(mon.Species, mon.Form);
            var area = new SKRect(0, 46, Pen.W, P.Foot);
            if (P._padHand) _whereRoll.Show(s.Course * (h + 3), (s.Course + 1) * (h + 3), area.Height);
            P.Rolling(area, _whereRoll, open.Count * (h + 3) - 3, hit =>
            {
                for (var i = 0; i < open.Count; i++)
                {
                    var (index, y) = (i, area.Top + i * (h + 3) - _whereRoll.At);
                    if (y + h < area.Top || y > area.Bottom) continue;
                    var right = Pen.W - 100 + (P.Foot - y - h) * Slant;
                    Pen.Blade(-40, y, right + 40, h, new ParkBlade(Slope: Slant));
                    Pen.Text(24, y + 16, open[i].Name, T.Text);
                    Pen.Text(23, y + 33, ParkPen.Cut(string.Join(", ", Enumerable.Range(0, 6).Select(slot => WalkerService.SlotName(open[index].Index, slot)).Distinct()), right - 40), T.Soft);
                    if (WalkerRules.HasAdvantage(open[i], types)) Pen.Text(right, y + 16, "Suits its type", T.Text, align: SKTextAlign.Right);
                    if (s.Course == i) P.Rim(-40, y, right + 40, h);
                    hit(0, y, right, h + 3, () => { s.Course = index; P.PressNow(PadButton.A); });
                }
            });
            P.Grip(Pen.W - 82, area.Top, area.Height, area.Height / (open.Count * (h + 3)), _whereRoll);
        }

        /// <summary>The device as the park's page shows it, twice its size, with the LCD of the widget's own preview.</summary>
        public static SKImage? Portrait(SKImage? widget)
        {
            if (LoadDevice() is not { } art) return null;
            const int k = 2;
            using var surface = SKSurface.Create(new SKImageInfo(WalkerDevice.Width * k, WalkerDevice.Height * k));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            var hard = new SKSamplingOptions(SKFilterMode.Nearest);
            canvas.DrawImage(art.Shell, SKRect.Create(WalkerDevice.Width * k, WalkerDevice.Height * k), hard);
            for (var i = 0; i < 3; i++)
            {
                var r = WalkerDevice.Buttons[i];
                canvas.DrawImage(art.Buttons[i], SKRect.Create(r.Left * k, r.Top * k, r.Width * k, r.Height * k), hard);
            }
            var s = WalkerDevice.Screen;
            if (widget is not null) canvas.DrawImage(widget, WidgetLcd, SKRect.Create(s.Left * k, s.Top * k, s.Width * k, s.Height * k), hard);
            canvas.Flush();
            var made = surface.Snapshot();
            foreach (var image in art.Buttons.Concat(art.Pressed).Append(art.Shell)) image.Dispose();
            return made;
        }

        // Where the LCD is in the widget's preview picture, in its pixels.
        private static readonly SKRect WidgetLcd = SKRect.Create(8, 43, 288, 192);
    }
}
