using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The app's prompts, painted by <see cref="PromptCard"/>: a name, a number, a search, a pasted set.
/// The phone's keyboard types into a field nobody sees and the card paints what it holds, so the
/// prompt looks like the rest of the menus. A to save, B to cancel, from the pad or a tap on the keys.
/// </summary>
public static partial class TextPopup
{
    /// <summary>One line: a name, a number, a search.</summary>
    /// <param name="maxLength">The most letters; a short name (12 or fewer) gets a slot per letter.</param>
    /// <param name="art">What is named (a cartridge, a Pokémon), framed beside the field.</param>
    /// <param name="min">With <paramref name="max"/> and <paramref name="numeric"/>: a number between ▲ and ▼ the pad steps.</param>
    /// <param name="emptyLabel">What an empty number means ("Auto"); X empties it.</param>
    /// <param name="unit">A word before the number ("Lv.").</param>
    /// <param name="named">The page behind already shows, lit, what is typed (for the fingers).</param>
    public static Task<string?> ShowLineAsync(Grid host, string title, string hint, string current = "", string confirm = "Save", bool numeric = false,
        Action<string>? changed = null, int? maxLength = null, SKImage? art = null, int? min = null, int? max = null,
        string? emptyLabel = null, string? unit = null, bool named = false)
    {
        var kind = numeric && min is not null && max is not null ? PromptKind.Number
            : !numeric && maxLength is > 0 and <= 12 ? PromptKind.Slots
            : PromptKind.Field;
        return new Prompt(host, title, hint, current ?? "", confirm, kind, numeric, changed, maxLength, art, min, max, emptyLabel, unit, null, named).Result;
    }

    /// <summary>Several lines (a Showdown paste and friends).</summary>
    /// <param name="example">Shown in the empty field, like a Showdown set.</param>
    public static Task<string?> ShowAsync(Grid host, string title, string? hint = null, string confirm = "OK", string? example = null) =>
        new Prompt(host, title, hint, "", confirm, PromptKind.Lines, false, null, null, null, null, null, null, null, example).Result;

    /// <summary>
    /// A pasted set, made while the page of text waits under the scene: when it can't be, the text is
    /// still there, with why.
    /// </summary>
    internal static async Task MakeAsync(Grid host, string title, string confirm, string example, Func<IBirthSheet, string, Task<GenerationRefusal?>> make)
    {
        var prompt = new Prompt(host, title, null, "", confirm, PromptKind.Lines, false, null, null, null, null, null, null, null, example) { Stays = true };
        while (await prompt.Result is { } text && !string.IsNullOrWhiteSpace(text))
        {
            GenerationRefusal? why;
            try { why = await make(prompt, text); }
            catch
            {
                prompt.LetGo();
                throw;
            }
            // Made, or its page was left meanwhile.
            if (why is null || !WidgetLinks.IsFront(host)) break;
            prompt.Resume();
        }
        prompt.LetGo();
    }

    /// <summary>The Showdown set shown in an empty paste field.</summary>
    public const string ShowdownExample = "Pikachu @ Light Ball\nAbility: Static\nLevel: 50\nShiny: Yes\n- Thunderbolt\n…";

    private sealed partial class Prompt : IBirthSheet
    {
        private TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Grid _host;
        private readonly Grid _overlay;
        private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
        private readonly Entry? _entry;
        private readonly PromptEditor? _editor;
        /// <summary>Over a save's page, its own side panel asks.</summary>
        private readonly bool _dial;
        private PadOverlay _pad;
        private readonly IDispatcherTimer? _blink;
        private readonly string _title, _confirm;
        private readonly string? _hint, _emptyLabel, _unit;
        private readonly PromptKind _kind;
        private readonly int? _maxLength, _min, _max;
        private readonly SKImage? _art;
        private PromptHits? _hits;
        private readonly FingerTracker _finger = new();
        private readonly string _first;
        private bool _caret = true, _closed, _held;
        // Why the text could not be used, and that text: said until it changes.
        private (string Why, string Text)? _refused;

        /// <summary>What was typed stays in sight once it is confirmed, until <see cref="LetGo"/> or <see cref="Resume"/>.</summary>
        public bool Stays { get; init; }

        public Task<string?> Result => _result.Task;

        public Prompt(Grid host, string title, string? hint, string current, string confirm, PromptKind kind, bool numeric,
            Action<string>? changed, int? maxLength, SKImage? art, int? min, int? max, string? emptyLabel, string? unit, string? example, bool named = false)
        {
            _named = named;
            _host = host;
            _title = title;
            _hint = kind == PromptKind.Number && min is { } low && max is { } high && string.IsNullOrWhiteSpace(hint)
                ? $"{low.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} to {high.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}"
                : hint;
            _confirm = confirm;
            _kind = kind;
            _maxLength = maxLength;
            _art = art;
            _min = min;
            _max = max;
            _emptyLabel = emptyLabel;
            _unit = unit;

            View input;
            if (kind == PromptKind.Lines)
            {
                _editor = new PromptEditor
                {
                    FontFamily = DsChrome.PixelFont,
                    TextColor = Pksm.Ink.ToMauiColor(),
                    PlaceholderColor = Pksm.InkSoft.ToMauiColor(),
                    Placeholder = example,
                    BackgroundColor = Colors.Transparent,
                    HorizontalOptions = LayoutOptions.Start,
                    VerticalOptions = LayoutOptions.Start,
                };
                _editor.TextChanged += (_, _) => { if (_refused is { } no && no.Text != _editor.Text) { _refused = null; _canvas.InvalidateSurface(); Place(); } };
                input = _editor;
            }
            else
            {
                // The field the keyboard types into: there, but unseen and untouchable; the card paints it.
                _entry = new Entry
                {
                    Text = current,
                    Keyboard = numeric ? Keyboard.Numeric : Keyboard.Default,
                    IsSpellCheckEnabled = false,
                    IsTextPredictionEnabled = false,
                    ReturnType = ReturnType.Done,
                    Opacity = 0,
                    InputTransparent = true,
                    HorizontalOptions = LayoutOptions.Start,
                    VerticalOptions = LayoutOptions.Start,
                };
                if (kind == PromptKind.Number && max is { } top) _entry.MaxLength = Math.Max(1, top.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
                else if (maxLength is { } most) _entry.MaxLength = most;
                _entry.TextChanged += (_, args) =>
                {
                    var text = args.NewTextValue ?? "";
                    // A number keeps its digits only (a phone's number pad also offers - and .).
                    if (kind == PromptKind.Number && text.Any(ch => !char.IsAsciiDigit(ch)))
                    {
                        _entry.Text = string.Concat(text.Where(char.IsAsciiDigit));
                        return;
                    }
                    changed?.Invoke(text);
                    if (changed is not null) Follow();
                };
                _entry.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName is nameof(Entry.Text) or nameof(Entry.CursorPosition) or nameof(Entry.SelectionLength)) Wake();
                };
                _entry.Completed += (_, _) => Confirm();
                input = _entry;
            }

            _first = Written;
            // An item's counter keeps its own card.
            _dial = SaveDial.Over(host) && !CounterCard.Counts(Scene());
            _canvas.PaintSurface += PaintGuard.Wrap("TextPopup.OnPaint", OnPaint);
            _canvas.Touch += TouchGuard.Wrap("TextPopup.OnTouch", OnTouch);
            _canvas.SizeChanged += (_, _) => Place();
            if (_touch) OpenTouch();
            _overlay = Kit.AttachOverlay(host, new Grid { Children = { _canvas, input } });
            _pad = new PadOverlay(() => Close(null), Confirm, OnPad);

            if (kind != PromptKind.Lines)
            {
                _blink = host.Dispatcher.CreateTimer();
                _blink.Interval = TimeSpan.FromMilliseconds(530);
                _blink.Tick += (_, _) => { _caret = !_caret; _canvas.InvalidateSurface(); };
                _blink.Start();
            }

            // Ready to type at once, what was there selected so typing replaces it.
            host.Dispatcher.Dispatch(() =>
            {
                if (_editor is not null) { _editor.Focus(); return; }
                if (_entry is null) return;
                // A number has its own digits on a page for the fingers.
                if (!_touch || _kind != PromptKind.Number) _entry.Focus();
                SelectAll();
            });
        }

        private string Text => _entry?.Text ?? "";

        private string Written => _editor?.Text ?? Text;

        /// <summary>What L/R step: 10, like the shops' box, or 1,000 for counters in the tens of thousands.</summary>
        private int BigStep => _max is >= 10000 ? 1000 : 10;

        private PromptScene Scene()
        {
            var cursor = _entry is null ? 0 : Math.Clamp(_entry.CursorPosition, 0, Text.Length);
            var selection = _entry is null ? 0 : Math.Clamp(_entry.SelectionLength, 0, Text.Length - cursor);
            var keys = new List<(string, string)>();
            if (_kind == PromptKind.Number)
            {
                keys.Add((PromptCard.Dpad, "±1"));
                // A short range (0 to 3 shakes) has no use for the long step.
                if (_max - _min > BigStep) keys.Add(("LR", $"±{BigStep:N0}"));
                if (_emptyLabel is { Length: > 0 } empty) keys.Add(("X", empty));
            }
            keys.Add(("A", _confirm));
            keys.Add(("B", "Cancel"));
            return new PromptScene(_title, _hint, _kind, Text, cursor, selection, _caret,
                _kind == PromptKind.Number ? _entry?.MaxLength : _maxLength, _art, _unit, _emptyLabel, keys) { Refused = _refused?.Why };
        }

        private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
        {
            args.Surface.Canvas.Clear(SKColors.Transparent);
            if (_touch) { PaintTouch(args.Surface.Canvas, args.Info); return; }
            if (_dial) { _hits = SaveDial.PaintPrompt(args.Surface.Canvas, args.Info, Scene()); return; }
            _hits = PromptCard.Paint(args.Surface.Canvas, args.Info, Scene());
        }

        private void Wake()
        {
            _caret = true;
            _canvas.InvalidateSurface();
        }

        /// <summary>Puts the field over its well: the paste field to be typed in, the unseen one so the screen keeps it in view.</summary>
        private void Place()
        {
            if (_touch) { PlaceTouch(); return; }
            if (_canvas.Width <= 0 || _canvas.Height <= 0) return;
            var k = (float)(_canvas.Width / UiScale.DesignWidth);
            SKRect well;
            if (_dial)
            {
                var density = (float)DeviceDisplay.Current.MainDisplayInfo.Density;
                var at = SaveDial.PromptWell(new((int)(_canvas.Width * density), (int)(_canvas.Height * density)), Scene());
                var scale = density * k;
                well = new(at.Left / scale, at.Top / scale, at.Right / scale, at.Bottom / scale);
            }
            else (_, well) = PromptCard.Layout(Scene(), (float)_canvas.Height / k);
            View input = (View?)_editor ?? _entry!;
            var inset = _editor is null ? 0 : 14;
            input.Margin = new Thickness((well.Left + inset) * k, (well.Top + inset / 2f) * k, 0, 0);
            input.WidthRequest = Math.Max(1, (well.Width - 2 * inset) * k);
            input.HeightRequest = Math.Max(1, (well.Height - inset) * k);
            if (_editor is not null) _editor.FontSize = PromptCard.LinesSize * k;
        }

        // ---------- Pad ----------

        private bool OnPad(PadButton button)
        {
            if (_closed) { _pad.Still(); return true; }
            // A button takes over from the finger.
            _board?.Drop();
            Settle();
            switch (_kind, button)
            {
                case (PromptKind.Number, PadButton.Up): Step(1); return true;
                case (PromptKind.Number, PadButton.Down): Step(-1); return true;
                case (PromptKind.Number, PadButton.Right or PadButton.R): Step(BigStep); return true;
                case (PromptKind.Number, PadButton.Left or PadButton.L): Step(-BigStep); return true;
                case (PromptKind.Number, PadButton.X) when _emptyLabel is not null: SetText(""); return true;
                case (PromptKind.Field or PromptKind.Slots, PadButton.Left): MoveCaret(-1); _pad.Still(); return true;
                case (PromptKind.Field or PromptKind.Slots, PadButton.Right): MoveCaret(1); _pad.Still(); return true;
                default: return false;
            }
        }

        /// <summary>Steps the number, round from one end to the other as the shops' box does; from empty, Up starts at the least.</summary>
        private void Step(int delta)
        {
            if (_min is not { } min || _max is not { } max) { _pad.Still(); return; }
            int next;
            if (!int.TryParse(Text, out var value)) next = delta > 0 ? min : max;
            else
            {
                next = value + delta;
                if (next > max) next = value == max ? min : max;
                if (next < min) next = value == min ? max : min;
            }
            var text = next.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (text == Text) _pad.Still();
            SetText(text);
        }

        private void SetText(string text)
        {
            if (_entry is null) return;
            _entry.Text = text;
            SelectAll();
            Wake();
        }

        private void SelectAll()
        {
            if (_entry is null) return;
            _entry.CursorPosition = 0;
            _entry.SelectionLength = _entry.Text?.Length ?? 0;
        }

        private void MoveCaret(int delta)
        {
            if (_entry is null) return;
            var at = _entry.SelectionLength > 0 ? (delta < 0 ? _entry.CursorPosition : _entry.CursorPosition + _entry.SelectionLength) : _entry.CursorPosition + delta;
            _entry.SelectionLength = 0;
            _entry.CursorPosition = Math.Clamp(at, 0, Text.Length);
            Wake();
        }

        // ---------- Touch ----------

        private void OnTouch(object? sender, SKTouchEventArgs args)
        {
            if (_board is { } board) { board.Touch(args); return; }
            if (_finger.Tap(_canvas, args) is not { } at || _hits is not { } hits || _closed) return;
            OnTap(hits, at);
        }

        private void OnTap(PromptHits hits, SKPoint at)
        {
            foreach (var (key, rect) in hits.Keys)
            {
                if (!rect.Contains(at)) continue;
                switch (key)
                {
                    case "A": Confirm(); break;
                    case "B": Close(null); break;
                    case "X": SetText(""); break;
                    case "L": Step(-BigStep); break;
                    case "LR": Step(BigStep); break;
                    case PromptCard.Dpad: Step(1); break;
                }
                return;
            }
            if (!hits.Card.Contains(at))
            {
                // Beside the card, what was written is never lost: the keyboard goes, and only Cancel throws it away.
                if (Written == _first) Close(null);
                else PutKeyboardAway();
                return;
            }
            if (hits.Up.Contains(at)) { Step(1); return; }
            if (hits.Down.Contains(at)) { Step(-1); return; }
            for (var i = 0; i < hits.Slots.Count; i++)
            {
                if (!hits.Slots[i].Contains(at)) continue;
                Type(Math.Min(i, Text.Length));
                return;
            }
            if (!hits.Well.Contains(at)) return;
            if (_kind == PromptKind.Number) { Type(null); return; }
            // A tap in a line of text puts the caret between the letters it landed on.
            if (hits.LetterAt is { } letter) { Type(letter(at.X)); return; }
            var unit = _canvas.CanvasSize.Width / UiScale.DesignWidth;
            var size = 46f;
            var left = hits.Well.Left / unit + 26;
            var caretX = SummaryInk.Width(Text[..Math.Clamp(_entry?.CursorPosition ?? 0, 0, Text.Length)], size);
            var shift = MathF.Max(0, caretX - (hits.Well.Width / unit - 52 - 12));
            var x = at.X / unit - left + shift;
            var best = 0;
            for (var i = 1; i <= Text.Length; i++)
                if (MathF.Abs(SummaryInk.Width(Text[..i], size) - x) < MathF.Abs(SummaryInk.Width(Text[..best], size) - x)) best = i;
            Type(best);
        }

        /// <summary>Brings the keyboard back, the caret where it was tapped (or everything selected).</summary>
        private void Type(int? at)
        {
            if (_entry is null) return;
            if (!_entry.IsFocused) _entry.Focus();
            _ = _entry.ShowSoftInputAsync(CancellationToken.None);
            if (at is { } index)
            {
                _entry.SelectionLength = 0;
                _entry.CursorPosition = index;
            }
            else SelectAll();
            Wake();
        }

        // ---------- Closing ----------

        private void Confirm()
        {
            Settle();
            if (_editor is not null) { Close(_editor.Text); return; }
            var text = Text.Trim();
            if (_kind == PromptKind.Number && _min is { } min && _max is { } max && long.TryParse(text, out var value))
                text = Math.Clamp(value, min, max).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Close(text);
        }

        private void Close(string? text)
        {
            if (_closed) return; // Enter reaches both the field and the pad
            _closed = true;
            _blink?.Stop();
            // Put the keyboard away and let go of the field first: removed while focused,
            // it left the on-screen keyboard up over the screen behind.
            PutKeyboardAway();
            _pad.Dispose();
            _board?.Drop();
            if (Stays && !string.IsNullOrWhiteSpace(text)) _held = true;
            else Gone();
            _result.TrySetResult(text);
        }

        private void PutKeyboardAway()
        {
            InputView? field = (InputView?)_editor ?? _entry;
            if (field is null) return;
            if (field.IsSoftInputShowing()) _ = field.HideSoftInputAsync(CancellationToken.None);
            field.Unfocus();
        }

        private void Gone()
        {
            _host.Remove(_overlay);
            _board?.Free();
            _behind?.Dispose();
            _behind = null;
        }

        // ---------- While it is made ----------

        public void Hide() => _overlay.IsVisible = false;

        public void LetGo()
        {
            if (!_held) return;
            _held = false;
            Gone();
        }

        public void Refuse(GenerationRefusal why, string name)
        {
            var (who, told, _) = why.Said(name);
            _refused = (who.Length > 0 ? $"{who} {told}" : told, _editor?.Text ?? "");
            _canvas.InvalidateSurface();
            // The reason takes room of its own on the card.
            Place();
        }

        /// <summary>Taken up again where it was left; the keyboard only comes back when the text is touched.</summary>
        public void Resume()
        {
            if (!_held) return;
            (_held, _closed) = (false, false);
            _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pad = new PadOverlay(() => Close(null), Confirm, OnPad);
            _canvas.InvalidateSurface();
        }

        public BirthStart? Leave(SKImageInfo info)
        {
            using var surface = SKSurface.Create(new SKImageInfo(info.Width, info.Height, info.ColorType, SKAlphaType.Premul));
            if (surface is null) return null;
            surface.Canvas.Clear(SKColors.Transparent);
            if (_touch) PaintTouch(surface.Canvas, info);
            else if (_dial) SaveDial.PaintPrompt(surface.Canvas, info, Scene());
            else PromptCard.Paint(surface.Canvas, info, Scene());
            Typed(surface.Canvas);
            return new(surface.Snapshot(), null, true);
        }

        /// <summary>The words as the phone's own field shows them.</summary>
        private void Typed(SKCanvas canvas)
        {
#if ANDROID
            if (_editor?.Handler?.PlatformView is not Android.Views.View { Width: > 0, Height: > 0 } field || _canvas.Handler?.PlatformView is not Android.Views.View under) return;
            using var picture = Android.Graphics.Bitmap.CreateBitmap(field.Width, field.Height, Android.Graphics.Bitmap.Config.Argb8888!);
            using (var ink = new Android.Graphics.Canvas(picture))
            {
                ink.Translate(-field.ScrollX, -field.ScrollY);
                field.Draw(ink);
            }
            using var image = SkiaSharp.Views.Android.AndroidExtensions.ToSKImage(picture);
            canvas.DrawImage(image, field.Left - under.Left, field.Top - under.Top);
#endif
        }
    }
}

/// <summary>The paste field: the card's well shows through it, with no line of its own under the text.</summary>
internal sealed class PromptEditor : Editor
{
    static PromptEditor()
    {
#if ANDROID
        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping(nameof(PromptEditor), (handler, view) =>
        {
            if (view is PromptEditor) handler.PlatformView.Background = null;
        });
#endif
    }
}
