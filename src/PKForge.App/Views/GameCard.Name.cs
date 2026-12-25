using PKForge.App.Services;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Writing the save's name: on the plate where it will stay, with the shelf as it will read under it.</summary>
internal sealed partial class GameCard
{
    /// <summary>The most letters a name has.</summary>
    private const int LongestName = 32;

    private sealed record ReadyName(string Name, string From, string Icon);

    private IReadOnlyList<ReadyName> _ready = [];
    // 0 while writing, then the ready names.
    private int _nameRow;
    private NameField? _typing;

    /// <summary>What it is called without a name of the player's.</summary>
    private string OwnName => Plain(_save.Identity?.GameLabel ?? _save.GameLabel);

    private void OpenName()
    {
        var own = OwnName;
        var ready = new List<ReadyName> { new(own, "The game's name", "game") };
        if (_model.GuessOf(_save)?.SuggestedName is { Length: > 0 } file && !string.Equals(file, own, StringComparison.OrdinalIgnoreCase)) ready.Add(new(file, "The file's name", "file"));
        _ready = ready;
        _nameRow = 0;
        Go(GameCardFace.Name);
        // By touch it is written on the page for words: a field here would bring its keyboard over the rest.
        if (ByTouch) return;
        var unnamed = IsHack(_save) && _save.ArtLabel is null && _save.Identity?.IsRenamed != true;
        _typing = new NameField(Host, _save.Identity?.IsRenamed == true ? TitleOf(_save) : unnamed ? _model.GuessOf(_save)?.SuggestedName ?? "" : own, LongestName,
            () => { if (!Closed) Redraw(); }, KeepName);
    }

    private void CloseName()
    {
        _typing?.Dispose();
        _typing = null;
    }

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintName(ChipArt a, Func<int, float>? away)
    {
        var k = Rim;
        var typed = _nameRow == 0 ? _typing?.Text ?? "" : _ready[_nameRow - 1].Name;
        if (away is null) Keep(a, "naming", (_news, k, _nameRow), Offers, new SKRect(k - 110, -a.Page.Spare, a.Page.Width + 1, Foot(a)));
        else Slid(a, away(1), () => Offers(a));
        Slid(a, away?.Invoke(2) ?? 0, () => PaintShelf(a, k, typed.Trim() is { Length: > 0 } name ? name : OwnName));
        Slid(a, away?.Invoke(0) ?? 0, () => PaintTyped(a, k, typed));

        void Offers(ChipArt art)
        {
            for (var i = 0; i < _ready.Count; i++) if (i != _nameRow - 1) ReadyRow(art, i, false);
            if (_nameRow > 0) ReadyRow(art, _nameRow - 1, true);
        }

        void ReadyRow(ChipArt art, int i, bool on)
        {
            var top = 47 + Up(art) + i * 37;
            var ready = _ready[i];
            Row(art, k, top, top + 34, ready.Name, ready.From, ready.Icon, on, 20);
            Tap(Hung(art, k, top - 1, top + 36), () => { _nameRow = i + 1; KeepName(); });
        }
    }

    private void PaintTyped(ChipArt a, float k, string typed)
    {
        var up = Up(a);
        var y = 22.5f + up;
        PaintHead(a, k, "", doors: false);
        var count = $"{typed.Length} of {LongestName}";
        var width = a.Page.Width;
        a.Say(count, width - 12, y, Mix(T.Ink, T.GlossTop, .1f), SKTextAlign.Right, 16, Under);
        var x = k - 10 + Dial.E(23 + up) + 55;
        var room = width - 24 - ChipArt.Measure($"{LongestName} of {LongestName}", 16) - x;
        var size = DialShapes.SizeFor(typed, room, 28);
        typed = ChipArt.Fit(typed, room, size);
        if (_typing is { } field && _nameRow == 0)
        {
            // What is selected goes with the first letter typed.
            var (from, to) = field.Selected(typed.Length);
            if (to > from) a.Rect(x + ChipArt.Measure(typed[..from], size) - 1, y - size * .5f, x + ChipArt.Measure(typed[..to], size) + 1, y + size * .5f, Under.WithAlpha(150));
            a.Say(typed, x, y, T.Ink, size: size, shade: Under);
            var caret = ChipArt.Round(x + ChipArt.Measure(typed[..to], size) + (to > 0 ? 2 : 0));
            if (field.Caret) a.Rect(caret, y - 11, caret + 2, y + 11, T.Ink);
        }
        else a.Say(typed, x, y, T.Ink, size: size, shade: Under);
        Tap(new SKRect(k - 60, 3 + up, width + 1, 42 + up), () => { _nameRow = 0; _typing?.Focus(); Redraw(); });
    }

    /// <summary>The shelf as it will read: this cartridge between its neighbours.</summary>
    private void PaintShelf(ChipArt a, float k, string name)
    {
        var top = 126 + Up(a);
        var width = a.Page.Width;
        a.Plate(Hung(a, k, top, Foot(a) + 1).Select((point, i) => i == 0 ? point with { Radius = 0 } : point).ToArray(), new DialPlate(T.Panel, T.Panel, T.Best, 1.2f));
        var middle = (k + Dial.E(206) + width) / 2 + 4;
        var y = ChipArt.Round((top + Foot(a)) / 2 - 22);
        void Name(string text, float x, float at, float room, float size, SKColor ink) { size = DialShapes.SizeFor(text, room, size); a.Say(ChipArt.Fit(text, room, size), x, at, ink, SKTextAlign.Center, size); }
        if (Doors() is { } next)
        {
            foreach (var (save, x) in new[] { (next.Before, middle - 104), (next.After, middle + 104) })
            {
                if (CardPictures.Cover(CardGame.Of(save), 72, Arrived, out var none) is { } cover) cover.Middle(a, x, y);
                else if (none) Worn(a, save, 72, x, y);
                Name(TitleOf(save), x, y + 77, 84, 12, Idle);
            }
        }
        Worn(a, _save, 112, middle, y, 5);
        Name(name, middle, y + 77, 128, 20, T.Value);
        if (_save.Identity?.IsHidden != true) a.Say("on Home", middle, y + 96, Label, SKTextAlign.Center);
    }

    // ── Keys ───────────────────────────────────────────────────────────────

    private IReadOnlyList<(string, string)> NameKeys() => _nameRow == 0 ? [("A", "Keep it"), ("▲▼", "Take a ready one"), ("B", "Back")] : [("A", "Keep it"), ("B", "Back")];

    private void PressName(PadButton button)
    {
        switch (button)
        {
            case PadButton.Down: PickName(Math.Min(_ready.Count, _nameRow + 1)); break;
            case PadButton.Up: PickName(Math.Max(0, _nameRow - 1)); break;
            case PadButton.Left when _nameRow == 0: _typing?.Move(-1); break;
            case PadButton.Right when _nameRow == 0: _typing?.Move(1); break;
            case PadButton.A: KeepName(); break;
            case PadButton.B: Back(); break;
        }
    }

    private void PickName(int row)
    {
        if (row == _nameRow) return;
        _nameRow = row;
        if (row == 0) _typing?.Focus(); else _typing?.Rest();
        Redraw();
    }

    private void KeepName()
    {
        if (Closed || Face != GameCardFace.Name) return;
        if (_nameRow == 0 && _typing is null) { Run(WriteNameAsync); return; }
        TakeName(_nameRow == 0 ? _typing?.Text ?? "" : _ready[_nameRow - 1].Name);
    }

    private void TakeName(string name)
    {
        name = name.Trim();
        // The game's own name is no name of the player's: it follows the game if that changes.
        _model.Tell(_save, said => said with { DisplayName = name.Length == 0 || name == OwnName ? null : name });
        Follow();
        Back();
    }

    /// <summary>
    /// The field the keyboard types into: there, but unseen; the plate paints what it holds. Its
    /// first content is selected, so that typing replaces it.
    /// </summary>
    private sealed class NameField : IDisposable
    {
        private readonly Grid _host;
        private readonly Entry _entry;
        private readonly IDispatcherTimer _blink;
        private readonly Action _changed;
        private bool _gone;

        public bool Caret { get; private set; } = true;
        public string Text => _entry.Text ?? "";

        public NameField(Grid host, string text, int most, Action changed, Action done)
        {
            (_host, _changed) = (host, changed);
            _entry = new Entry
            {
                Text = text, MaxLength = most, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, ReturnType = ReturnType.Done,
                Opacity = 0, InputTransparent = true, HeightRequest = 40, WidthRequest = 200, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start,
            };
            _entry.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(Entry.Text) or nameof(Entry.CursorPosition) or nameof(Entry.SelectionLength)) Wake();
            };
            _entry.Completed += (_, _) => { if (!_gone) done(); };
            host.Add(_entry);
            Grid.SetRowSpan(_entry, Math.Max(1, host.RowDefinitions.Count));
            _blink = host.Dispatcher.CreateTimer();
            _blink.Interval = TimeSpan.FromMilliseconds(530);
            _blink.Tick += (_, _) => { Caret = !Caret; changed(); };
            _blink.Start();
            host.Dispatcher.Dispatch(() =>
            {
                if (_gone) return;
                _entry.Focus();
                (_entry.CursorPosition, _entry.SelectionLength) = (0, Text.Length);
            });
        }

        /// <summary>From which letter to which is selected; both are where the next one goes when nothing is.</summary>
        public (int From, int To) Selected(int length)
        {
            var from = Math.Clamp(_entry.CursorPosition, 0, length);
            return (from, Math.Clamp(from + _entry.SelectionLength, from, length));
        }

        public void Focus() => _entry.Focus();
        public void Rest() => _entry.Unfocus();

        public void Move(int by)
        {
            var (from, to) = Selected(Text.Length);
            _entry.SelectionLength = 0;
            _entry.CursorPosition = to > from ? by < 0 ? from : to : Math.Clamp(from + by, 0, Text.Length);
            Wake();
        }

        private void Wake()
        {
            Caret = true;
            if (!_gone) _changed();
        }

        public void Dispose()
        {
            if (_gone) return;
            _gone = true;
            _blink.Stop();
            _entry.Unfocus();
            _host.Remove(_entry);
        }
    }
}
