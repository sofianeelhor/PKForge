using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The same wallpapers for two thumbs: the games at the left, their wallpapers beside them, one tap picks.
public sealed partial class BankWallpaperPicker
{
    private const int TouchColumns = 5;
    private const float TouchTop = 50, Side = 150;

    private readonly bool _touch = TouchMode.On;
    private TouchBoard? _board;
    private RowSheet? _games, _tiles;
    private bool _padded, _begun;

    private void TouchPicker(SKTouchEventArgs args)
    {
        if (args.ActionType == SKTouchAction.Pressed) _padded = false;
        _board?.Touch(args);
    }

    private void PaintTouch(SKCanvas canvas, SKImageInfo info)
    {
        _board ??= new TouchBoard(_canvas, _frame.Request) { Busy = () => _router?.IsTop(this) == false };
        _games ??= new(_canvas.Dispatcher);
        _tiles ??= new(_canvas.Dispatcher);
        _board.Paint(canvas, info, Page);
    }

    private void Page(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        a.Ground();
        a.Back(() => Close(null));
        a.A.Text("Wallpaper", 62, 20, t.Rim, 24, shade: t.Shade);
        a.A.Text(ChipArt.Fit(_title[(_title.IndexOf('·') + 1)..].Trim(), p.Width - 260), 62 + ChipArt.Measure("Wallpaper", 24) + 14, 24, TouchArt.Soft, shade: t.Shade);

        // ── Where each game's begin ──
        var bottom = p.Height;
        const float head = 24;
        var (left, right) = (Side + 12, p.Width - 40);
        var pitch = (right - left + 6) / TouchColumns;
        var (wide, tall) = (pitch - 6, MathF.Round((pitch - 6) * 0.68f));
        var heads = new float[_sections.Count];
        var y = 0f;
        for (var s = 0; s < _sections.Count; s++)
        {
            heads[s] = y;
            y += head + (_sections[s].Items.Count + TouchColumns - 1) / TouchColumns * (tall + 6) + 6;
        }
        var all = y;
        SKRect Place(int flat)
        {
            var (section, i) = _flat[flat];
            return SKRect.Create(left + i % TouchColumns * pitch, heads[section] + head + i / TouchColumns * (tall + 6), wide, tall);
        }
        if (!_begun) _tiles!.Wanted = MathF.Max(0, Place(_cursor).Top - (bottom - TouchTop - tall) / 2);
        else if (_follow)
        {
            // The pad's cursor comes into sight.
            var at = Place(_cursor);
            if (at.Top - head < _tiles!.Offset) _tiles.Wanted = at.Top - head;
            else if (at.Bottom + 8 > _tiles.Offset + bottom - TouchTop) _tiles.Wanted = at.Bottom + 8 - bottom + TouchTop;
        }
        (_begun, _follow) = (true, false);
        var from = _tiles!.Lay(a, "tiles", TouchTop, bottom, all, _ => p.Width - 30, slim: false);
        var here = Math.Max(0, Array.FindLastIndex(heads, h => h <= _tiles.Offset + 40));

        // ── The games ──
        const float row = 45;
        var top = _games!.Lay(a, "games", TouchTop, bottom, _sections.Count * row + 4, _ => Side + 2);
        if (_games.Moves && here != _shown)
        {
            // The one that is read stays in sight in the list.
            _shown = here;
            if (here * row < _games.Offset || (here + 1) * row > _games.Offset + bottom - TouchTop) { _games.Set(here * row - (bottom - TouchTop) / 2); a.Board.Redraw(); }
        }
        a.Layer("games", (top, here), b => RowSheet.Within(b, TouchTop, bottom, c =>
        {
            for (var s = 0; s < _sections.Count; s++)
            {
                var (at, to) = (top + s * row, heads[s]);
                if (at > bottom || at + row < TouchTop) continue;
                c.Button(DialArt.Lean(-3, Side - 2, at, at + row - 3, 0, 1), _sections[s].Title, null, () => _tiles.Set(to), s == here ? TouchLook.Lit : TouchLook.Cold);
            }
        }), new(0, TouchTop, Side, bottom));
        _games.Rail(a, DialArt.Lean(0, Side + 6, TouchTop, bottom, 0, 0));

        // ── The wallpapers ──
        a.Layer("tiles", (from, _cursor, _padded), b => RowSheet.Within(b, TouchTop, bottom, c =>
        {
            for (var s = 0; s < _sections.Count; s++)
                if (from + heads[s] + head > TouchTop && from + heads[s] < bottom) c.A.Text(_sections[s].Title, left + 2, from + heads[s] + 13, TouchArt.Soft, shade: t.Shade);
            for (var i = 0; i < _flat.Count; i++)
            {
                var (at, flat) = (Place(i), i);
                at.Offset(0, from);
                if (at.Bottom < TouchTop || at.Top > bottom) continue;
                var shape = DialArt.Lean(at.Left, at.Right, at.Top, at.Bottom, 0, 2);
                using var path = DialArt.Path(shape);
                c.A.Canvas.Save();
                c.A.Canvas.ClipPath(path, SKClipOperation.Intersect, !PixelArt.On);
                BankBoxArt.Paint(c.A.Canvas, at, At(i), c.Board.Arrived);
                c.A.Canvas.Restore();
                c.A.Outline(path, i == _cursor ? t.Rim : t.Edge, i == _cursor ? 3 : 1);
                c.Hit(shape, () => Close(At(flat)));
            }
        }), new(left - 3, TouchTop, right + 3, bottom));
        _tiles.Rail(a, DialArt.Lean(Side + 8, p.Width, TouchTop, bottom, 0, 0));
    }

    private int _shown = -1;
}
