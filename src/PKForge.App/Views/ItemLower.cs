using System.Globalization;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>A lower screen its page draws and that answers touch.</summary>
public interface ILowerPage
{
    /// <summary>It shows something else now: paint again.</summary>
    event Action? Changed;
    void Paint(SKCanvas canvas, SKImageInfo info);
    void Touch(SKTouchEventArgs args);
}

/// <summary>
/// The Items page's lower screen: the pouch as things on a table, what the Bank has of each at the
/// top of its place and what the game has at the foot. A tap goes to it above.
/// </summary>
internal sealed class ItemLower(Action<int> tapped) : ILowerPage
{
    private const int Columns = 6;
    private const float First = 42, Pitch = 66, Height = 58, Foot = 306;

    private readonly ChipLayer _ground = new();
    private ChipPage? _page;
    private List<ChipHit> _hits = [];
    private IReadOnlyList<ItemView> _items = [];
    private (string Title, string Bank, string Game, string First, string From, string About) _words = ("", "", "", "", "", "");
    private int _cursor;
    private float _scroll;
    private (float Y, float Scroll, bool Dragged)? _press;

    public event Action? Changed;

    public void Show(string title, string bank, string game, IReadOnlyList<ItemView> items, int cursor, string first, string from, string about)
    {
        var words = (title, bank, game, first, from, about);
        if (words == _words && cursor == _cursor && ReferenceEquals(items, _items)) return;
        var moved = cursor != _cursor || !ReferenceEquals(items, _items);
        (_words, _items, _cursor) = (words, items, cursor);
        if (moved && _press is null) Follow();
        Changed?.Invoke();
    }

    private float Room => Foot + (_page is { } page ? page.Spare * 2 : 0) - First;
    private float Most => MathF.Max(0, (_items.Count + Columns - 1) / Columns * Pitch - Room);

    private void Follow()
    {
        var y = _cursor / Columns * Pitch;
        if (y - _scroll < 0) _scroll = y;
        else if (y + Pitch - _scroll > Room) _scroll = y + Pitch - Room;
        _scroll = Math.Clamp(_scroll, 0, Most);
    }

    private void Redraw() => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());

    public void Touch(SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_page is not { } page) return;
        var at = page.ToArt(args.Location);
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _press = (at.Y, _scroll, false);
                break;
            case SKTouchAction.Moved when _press is { } press:
                if (!press.Dragged && MathF.Abs(at.Y - press.Y) < 8) break;
                _press = press with { Dragged = true };
                _scroll = Math.Clamp(press.Scroll - (at.Y - press.Y), 0, Most);
                Changed?.Invoke();
                break;
            case SKTouchAction.Released:
                var tap = _press?.Dragged == false;
                _press = null;
                if (!tap) break;
                foreach (var hit in _hits)
                    if (hit.Contains(at.X, at.Y, 3)) { tapped(hit.Index); break; }
                break;
            case SKTouchAction.Cancelled:
                _press = null;
                break;
        }
    }

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var page = _page = ChipPage.Lower(info);
        _ground.Draw(canvas, info, page, new SKRectI(0, 0, info.Width, info.Height), 0, a => a.Ground());
        canvas.Save();
        page.Enter(canvas);
        var a = new ChipArt(canvas, page);
        var t = a.T;
        var (top, foot) = (First - page.Spare, Foot + page.Spare);
        var left = ChipArt.Round((page.Width - (Columns * 64 - 8)) / 2);
        _scroll = Math.Clamp(_scroll, 0, Most);
        canvas.Save();
        canvas.ClipRect(new SKRect(0, top - 4, page.Width, foot));
        var row0 = Math.Max(0, (int)(_scroll / Pitch));
        for (var i = row0 * Columns; i < _items.Count; i++)
        {
            var y = ChipArt.Round(top + i / Columns * Pitch - _scroll);
            if (y >= foot) break;
            var item = _items[i];
            var x = left + i % Columns * 64;
            var on = i == _cursor;
            float K(float at) => (y + Height / 2 - at) / 3;
            void Part(float x0, float x1, float y0, float y1, SKColor color) =>
                a.Poly(color, new(x0 + K(y0), y0), new(x1 + K(y0), y0), new(x1 + K(y1), y1), new(x0 + K(y1), y1));
            var plate = on ? t.Mid : t.Plate;
            Part(x - 2, x + 58, y - 2, y + Height + 2, t.Light ? t.Mid : t.Out);
            Part(x, x + 56, y, y + Height, plate);
            Part(x, x + 56, y + Height - 7, y + Height, PksmPaint.Mix(plate, t.Light ? t.Mid : t.Panel, on ? 0.25f : 0.5f));
            Part(x, x + 56, y, y + 1, t.Lit);
            ItemChip.Item(a, item.Art, x + 28, y + Height / 2, 4, 44, Redraw);
            void Count(int n, float at, float cy, SKTextAlign align) =>
                a.Text(n.ToString(CultureInfo.InvariantCulture), at + K(cy), cy, n > 0 ? t.Ink : on ? t.Lit : t.Mid, align: align);
            Count(item.Left, x + 6, y + 10, SKTextAlign.Left);
            if (_words.Game.Length > 0) Count(item.Right, x + 51, y + Height - 13, SKTextAlign.Right);
            if (on) a.Corners(x - 1, x + 57, y - 1, y + Height + 1, 11);
            if (y > top - Height) a.Hits.Add(new ChipHit("item", i, x + K(y), x + 56 + K(y), MathF.Max(y, top - 4), y + Height));
        }
        canvas.Restore();
        // The head: the pouch, and which number is whose.
        var head = 18 - page.Spare;
        a.Text(_words.Title, 12, head, size: 24);
        a.Text(_words.Bank, page.Width - 12, head - (_words.Game.Length > 0 ? 6 : 0), t.Soft, align: SKTextAlign.Right);
        if (_words.Game.Length > 0) a.Text(_words.Game, page.Width - 12, head + 8, t.Soft, align: SKTextAlign.Right);
        // The foot: the chosen one's place, where it came from, and all of what it does.
        a.Rect(0, foot, page.Width + 1, 361 + page.Spare, t.Panel);
        a.Rect(0, foot, page.Width + 1, foot + 1, t.Mid);
        var first = ChipArt.Fit(_words.First, page.Width - 24);
        a.Text(first, 12, foot + 10);
        a.Text(ChipArt.Fit(_words.From, page.Width - 40 - ChipArt.Measure(first)), page.Width - 12, foot + 10, t.Soft, align: SKTextAlign.Right);
        var about = SummaryInk.Wrap(_words.About, 12, page.Width - 24);
        for (var i = 0; i < Math.Min(2, about.Count); i++)
            a.Text(i == 1 && about.Count > 2 ? ChipArt.Fit(string.Join(' ', about.Skip(1)), page.Width - 24) : about[i], 12, foot + 26 + 14 * i, t.Soft);
        _hits = a.Hits;
        canvas.Restore();
    }
}
