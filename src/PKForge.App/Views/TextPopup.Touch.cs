using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

// Typing with the fingers: the page stays in sight above, what is written stands on a band right over the phone's
// keyboard. A number needs no keyboard: it is on the drum, or on digits of its own.
public static partial class TextPopup
{
    private sealed partial class Prompt : ITouchGrip
    {
        private const float Band = 53, Slot = 33;

        private readonly bool _touch = TouchMode.On, _named;
        private TouchBoard? _board;
        // What was on screen when the prompt opened, and how large: the keyboard cuts the window, never the page behind.
        private SKCanvasView? _under;
        private SKImageInfo _full;
        private SKImage? _behind;
        private bool _again;
        private float _shift, _boxLeft;
        private TouchDrum? _drum;
        private TouchDigits? _digits;
        private bool _pasting;

        private void OpenTouch()
        {
            _under = Top(_host, _host.Width - 2, _host.Height - 2);
            _board = new(_canvas, _canvas.InvalidateSurface) { Busy = () => _closed };
            // A long number has digits; a short one turns.
            if (_kind == PromptKind.Number && _max is > 999) StartDigits();
        }

        // The page itself, not one of the small pieces over it.
        private static SKCanvasView? Top(IView view, double wide, double tall) => view switch
        {
            SKCanvasView { IsVisible: true } canvas when canvas.Width >= wide && canvas.Height >= tall => canvas,
            Layout { IsVisible: true } layout => layout.Children.Reverse().Select(c => Top(c, wide, tall)).FirstOrDefault(c => c is not null),
            _ => null,
        };

        private void StartDigits()
        {
            Settle();
            _digits = new() { Changed = v => SetText(v.ToString(CultureInfo.InvariantCulture)) };
            _digits.Start(long.TryParse(Text, out var now) ? now : 0, _max ?? 999);
        }

        /// <summary>The page behind as it is when nothing covers it.</summary>
        private void Look(SKImageInfo info)
        {
            if (_full.Width != info.Width || _full.Height < info.Height)
            {
                _full = info;
                if (_under is { CanvasSize: { Width: > 0, Height: > 0 } size } && (int)size.Width == info.Width && size.Height > info.Height) _full = info.WithSize(info.Width, (int)size.Height);
                _again = true;
            }
            if (!_again) return;
            _again = false;
            if (_under is not ISKCanvasView under) return;
            using var surface = SKSurface.Create(new SKImageInfo(_full.Width, _full.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
            if (surface is null) return;
            under.OnPaintSurface(new SKPaintSurfaceEventArgs(surface, _full));
            _behind?.Dispose();
            _behind = surface.Snapshot();
        }

        /// <summary>What is written changed something on the page behind.</summary>
        private void Follow()
        {
            if (!_touch) return;
            _again = true;
            _canvas.InvalidateSurface();
        }

        private void PaintTouch(SKCanvas canvas, SKImageInfo info)
        {
            Look(info);
            if (_behind is { } behind) canvas.DrawImage(behind, 0, 0);
            _board!.Paint(canvas, _full, a =>
            {
                if (_behind is null) a.Ground();
                var shown = info.Height / a.P.Unit;
                if (_kind == PromptKind.Number) Number(a);
                else if (_kind == PromptKind.Lines) Lines(a, shown);
                else Line(a, shown);
            });
        }

        private void Beside()
        {
            // Beside the band, what was written is never lost: only the way back throws it away.
            if (Written == _first) Close(null);
            else PutKeyboardAway();
        }

        private string Main => _confirm is "Save" or "Set" or "OK" ? "Done" : _confirm;

        // ── A line ─────────────────────────────────────────────────────────

        private void Line(TouchArt a, float shown)
        {
            var (p, t) = (a.P, DialTone.Current);
            var foot = shown >= p.Height - 1 ? shown - 8 : shown;
            var (top, y0, y1) = (foot - Band, foot - Band + 4, foot - Band + 48);
            a.Hit(new SKRect(0, 0, p.Width, top), Beside);
            a.A.Rect(0, top, p.Width + 1, p.Height + 1, t.Dark);
            a.A.Rect(0, top, p.Width + 1, top + 1, t.GlossTop);
            Named(a, top);

            void Plate(float x, float wide, string word, string? icon, Action act, TouchLook look = TouchLook.Cold, float size = 12) =>
                a.Button([new(x, y0, 1), new(x + wide, y0, 1), new(x + wide, y1, 1), new(x, y1, 1)], word, icon, act, look, size);
            void Step(float x, int way)
            {
                Plate(x, 42, "", null, () => MoveCaret(way));
                TouchArt.Chevron(a.A, x + 21, (y0 + y1) / 2, way, t.ColdInk, single: true);
            }
            Step(8, -1);
            Step(p.Width - 346, 1);
            Plate(p.Width - 297, 80, "Paste", "px_file", () => PasteAsync().Observe("typing"));
            Plate(p.Width - 214, 80, "Clear", "px_clear", () => { SetText(""); Type(null); });
            Plate(p.Width - 131, 123, Main, null, Confirm, TouchLook.Lit, 24);

            // The letters: one place each when only a few fit, else as long as it is.
            var (left, right, m) = (53f, p.Width - 349, (y0 + y1) / 2 - 2);
            var slots = Slots(right - left);
            if (slots is { } many) right = MathF.Min(right, left + many * Slot + 4);
            DialPoint[] box = [new(left, y0, 1), new(right, y0, 1), new(right, y1, 1), new(left, y1, 1)];
            a.A.Plate(box, new(PksmPaint.Mix(t.Panel, t.Dark, 0.5f), PksmPaint.Mix(t.Panel, t.Dark, 0.5f), t.Edge, 1));
            _boxLeft = left + 10;
            var caret = Across(Cursor);
            _shift = slots is null ? Math.Clamp(_shift, MathF.Max(0, caret - (right - left - 24)), MathF.Max(0, caret)) : 0;
            var c = a.A.Canvas;
            c.Save();
            c.ClipRect(new SKRect(left + 1, y0 - 8, right - 1, y1 + 4));
            if (slots is { } places)
                for (var i = 1; i < places; i++) a.A.Rect(left + i * Slot + 1, y1 - 9, left + i * Slot + 2, y1 - 2, t.Edge);
            if (_entry!.SelectionLength > 0)
                a.A.Rect(_boxLeft - _shift + caret - 2, y0 + 4, _boxLeft - _shift + Across(Math.Min(Text.Length, Cursor + _entry.SelectionLength)) + 1, y1 - 11, PksmPaint.Mix(t.GlossBottom, t.Dark, 0.2f));
            if (Text.Length == 0 && Hint.Length > 0) a.A.Text(ChipArt.Fit(Hint, right - left - 24), _boxLeft + 5, m, TouchArt.Soft);
            for (var i = 0; i < Text.Length; i++)
            {
                if (slots is null) { a.A.Text(Text, _boxLeft - _shift, m, t.Rim, 24, shade: t.Shade); break; }
                a.A.Text(Text[i].ToString(), _boxLeft + i * Slot, m, t.Rim, 24, shade: t.Shade);
            }
            if (_caret && _entry.SelectionLength == 0)
            {
                var x = _boxLeft - _shift + caret - (slots is null ? 1 : 8);
                a.A.Rect(x - 1, y0 - 2, x + 2, y1 + 2, t.Best);
                a.A.Rect(x - 4, y0 - 2, x + 5, y0, t.Best);
                a.A.Rect(x - 4, y1, x + 5, y1 + 2, t.Best);
            }
            c.Restore();
            a.Hit(box, () => Type(LetterAt(_down.X)));
            a.Grip(box, this);
            a.Back(() => Close(null));
        }

        private string Hint => _hint?.Trim().TrimEnd('.') ?? "";

        private int? Slots(float room) => _maxLength is { } most and > 0 and <= 12 && most * Slot <= room ? most : null;

        private int Cursor => Math.Clamp(_entry!.CursorPosition, 0, Text.Length);

        private float Across(int letter) => Slots((_board?.Page?.Width ?? 800) - 402) is not null ? letter * Slot : ChipArt.Measure(Text[..letter], 24);

        private int LetterAt(float x)
        {
            var best = 0;
            for (var i = 1; i <= Text.Length; i++)
                if (MathF.Abs(Across(i) + _boxLeft - _shift - x) < MathF.Abs(Across(best) + _boxLeft - _shift - x)) best = i;
            return best;
        }

        /// <summary>What is asked, when the page behind doesn't show it lit.</summary>
        private void Named(TouchArt a, float foot)
        {
            var hint = Text.Length > 0 || _kind != PromptKind.Slots && _kind != PromptKind.Field ? Hint : "";
            if (_named && hint.Length == 0) return;
            var t = DialTone.Current;
            var wide = ChipArt.Measure(_title) + (hint.Length > 0 ? 14 + ChipArt.Measure(hint) : 0) + 28;
            a.A.Plate([new(-3, foot - 27), new(MathF.Min(a.P.Width - 20, wide), foot - 27, 1), new(MathF.Min(a.P.Width - 12, wide + 8), foot, 0), new(-3, foot)], new(t.Dark, t.Dark, t.GlossTop, 1));
            a.A.Text(_title, 12, foot - 13, t.Rim, shade: t.Shade);
            if (hint.Length > 0) a.A.Text(ChipArt.Fit(hint, a.P.Width - 60 - ChipArt.Measure(_title)), 26 + ChipArt.Measure(_title), foot - 13, TouchArt.Soft);
        }

        private async Task PasteAsync()
        {
            if (_pasting) return;
            _pasting = true;
            try
            {
                var text = await Clipboard.Default.GetTextAsync();
                if (_closed || string.IsNullOrEmpty(text)) return;
                if (_editor is { } editor)
                {
                    var place = Math.Clamp(editor.CursorPosition, 0, (editor.Text ?? "").Length);
                    editor.Text = (editor.Text ?? "").Insert(place, text);
                    editor.CursorPosition = place + text.Length;
                    return;
                }
                if (_entry is null) return;
                text = string.Concat(text.ReplaceLineEndings(" ").Trim());
                var (from, taken) = (Cursor, Math.Clamp(_entry.SelectionLength, 0, Text.Length - Cursor));
                var rest = Text.Remove(from, taken);
                if (_entry.MaxLength is > 0 and var most && rest.Length + text.Length > most) text = text[..Math.Max(0, most - rest.Length)];
                _entry.Text = rest.Insert(from, text);
                Type(from + text.Length);
            }
            finally { _pasting = false; }
        }

        // The caret goes with the finger.
        private SKPoint _down;

        bool ITouchGrip.Down(SKPoint at)
        {
            _down = at;
            return false;
        }

        bool ITouchGrip.Take(SKPoint from, SKPoint to)
        {
            if (_entry is null || MathF.Abs(to.X - from.X) < MathF.Abs(to.Y - from.Y)) return false;
            if (!_entry.IsFocused) _entry.Focus();
            return true;
        }

        void ITouchGrip.Move(SKPoint to)
        {
            if (_entry is null) return;
            _entry.SelectionLength = 0;
            _entry.CursorPosition = LetterAt(to.X);
            Wake();
        }

        void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut) { }

        // ── A page of text ─────────────────────────────────────────────────

        private static float LinesTop => 48;

        private void Lines(TouchArt a, float shown)
        {
            var (p, t) = (a.P, DialTone.Current);
            a.A.Rect(0, 0, p.Width + 1, p.Height + 1, t.Dark);
            var (x0, x1) = (p.Width - 131, p.Width - 8);
            void Plate(float from, float to, string word, string? icon, Action act, TouchLook look = TouchLook.Cold, float size = 12) =>
                a.Button([new(from, 2, 1), new(to, 2, 1), new(to, 44, 1), new(from, 44, 1)], word, icon, act, look, size);
            var main = MathF.Max(123, ChipArt.Measure(Main, 24) + 24);
            x0 = p.Width - 8 - main;
            Plate(x0, x1, Main, null, Confirm, TouchLook.Lit, 24);
            Plate(x0 - 83, x0 - 3, "Clear", "px_clear", () => { _editor!.Text = ""; _editor.Focus(); });
            Plate(x0 - 166, x0 - 86, "Paste", "px_file", () => PasteAsync().Observe("typing"));
            var room = x0 - 166 - 72;
            if (_refused is { } no)
            {
                var lines = TouchArt.Words(no.Why, room, 2);
                for (var i = 0; i < lines.Count; i++) a.A.Text(lines[i], 62, 23 + (i - (lines.Count - 1) / 2f) * 15, TouchArt.DangerInk, shade: t.Shade);
            }
            else a.Title(_title, 62, room, Hint.Contains('\n') ? "" : Hint);
            a.A.Plate([new(8, LinesTop, 2), new(x1, LinesTop, 2), new(x1, shown - 8, 2), new(8, shown - 8, 2)], new(t.Panel, t.Panel, t.Edge, 1));
            a.Back(() => Close(null));
        }

        /// <summary>Where the phone's own field stands, in the page's units.</summary>
        private void PlaceTouch()
        {
            if (_canvas.Width <= 0 || _canvas.Height <= 0) return;
            var density = (float)DeviceDisplay.Current.MainDisplayInfo.Density;
            var info = _full.Width > 0 ? _full : new SKImageInfo((int)(_canvas.Width * density), (int)(_canvas.Height * density));
            var page = new TouchPage(info);
            var k = (float)_canvas.Width / page.Width;
            var shown = (float)_canvas.Height / k;
            View input = (View?)_editor ?? _entry!;
            var well = _editor is null ? new SKRect(53, shown - Band + 4, page.Width - 349, shown - 5) : new SKRect(16, LinesTop + 4, page.Width - 16, shown - 12);
            input.Margin = new Thickness(well.Left * k, well.Top * k, 0, 0);
            input.WidthRequest = Math.Max(1, well.Width * k);
            input.HeightRequest = Math.Max(1, well.Height * k);
            if (_editor is not null) _editor.FontSize = 14 * k;
        }

        // ── A number ───────────────────────────────────────────────────────

        private void Number(TouchArt a)
        {
            var (p, t) = (a.P, DialTone.Current);
            a.Cover();
            float L(float y, float k) => p.Card + p.E(y) + k;
            var drum = _digits is null;
            var (least, most) = (_min ?? 0, _max ?? 999);
            var now = int.TryParse(Text, out var written) ? Math.Clamp(written, least, most) : (int?)null;
            a.Panel(p.Height - 290, drum);
            if (_art is { } art)
            {
                var step = MathF.Max(1, MathF.Floor(56 * p.Unit / Math.Max(art.Width, art.Height)));
                a.A.Picture(art, new(0, 0, art.Width, art.Height), p.Card + p.E(35) + 90, 35, step * 3 / p.Unit, standing: false);
            }
            var top = p.Height - 290;
            float Right(float y) => drum ? p.Before(y, 14) : p.Width - 10;
            if (drum)
            {
                _drum ??= new() { Kept = v => SetText(v.ToString(CultureInfo.InvariantCulture)) };
                _drum.Paint(a, now ?? least, least, most, tap: StartDigits);
                if (_drum.Turning) now = _drum.Now;
            }
            var word = now is null ? _emptyLabel ?? "0" : (_unit is { Length: > 0 } unit ? unit + " " : "") + (drum ? $"{now}" : long.TryParse(Text, out var full) ? full.ToString("N0", CultureInfo.InvariantCulture) : "0");
            var size = ChipArt.Measure(word, 48) < 130 ? 48f : 24;
            var y0 = top + 18;
            a.A.Text(ChipArt.Fit(_title, Right(y0) - L(y0, 16)), L(y0, 16), y0, TouchArt.Soft, shade: t.Shade);
            var y1 = top + 50;
            a.A.Text(word, L(y1, 16), y1, t.Rim, size, shade: t.Shade);
            var ends = string.Create(CultureInfo.InvariantCulture, $"{least:N0} to {most:N0}");
            // On the drum its two ends are plates.
            var range = Hint.Length > 0 && Hint != ends ? Hint : drum ? "" : ends;
            foreach (var (line, i) in TouchArt.Words(range, Right(y1) - L(y1, 30) - ChipArt.Measure(word, size), 2).Select((l, i) => (l, i)))
                a.A.Text(line, L(y1, 28) + ChipArt.Measure(word, size), y1 + 6 + i * 15, TouchArt.Soft);
            if (drum) a.Hit(new SKRect(L(y1, 8), y1 - 26, L(y1, 24) + ChipArt.Measure(word, size), y1 + 26), StartDigits);

            var foot = p.Height - 54;
            if (_emptyLabel is { Length: > 0 } empty)
            {
                a.Button(TouchPage.Band(y => L(y, 10), Right, foot - 43, foot - 1), empty, null, () => { _drum?.Owed(); SetText(""); if (_digits is not null) StartDigits(); }, now is null ? TouchLook.Lit : TouchLook.Cold);
                foot -= 46;
            }
            if (_digits is { } digits) digits.Paint(a, y => L(y, 10), Right, top + 82, foot - 1);
            else
                for (var i = 0; i < 2; i++)
                {
                    var (from, value) = (i, i == 0 ? least : most);
                    float Edge(float y, int k) => L(y, 10) + (Right(y) - L(y, 10) + 3) * k / 2;
                    a.Button(TouchPage.Band(y => Edge(y, from), y => Edge(y, from + 1) - 3, top + 90, MathF.Min(foot - 1, top + 162)), $"{value}", null, () => Give(value), size: 36);
                }
            a.Ends("Undo", () => { _drum?.Owed(); Close(null); }, Main, Confirm, wheel: drum);
            a.Back(() => { _drum?.Owed(); Close(null); });
        }

        private void Give(int value)
        {
            // From nothing the drum stands on its first value already.
            if (_drum is not { } drum || !int.TryParse(Text, out _) || drum.Now == value) { _drum?.Owed(); SetText(value.ToString(CultureInfo.InvariantCulture)); }
            else drum.Go(value);
        }

        /// <summary>A number still turning counts as where the finger left it.</summary>
        private void Settle()
        {
            if (_drum?.Owed() is { } value) SetText(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
