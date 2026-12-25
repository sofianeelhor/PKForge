using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The last question before a restore, for the fingers: what it undoes, the team it brings back, and that today's save
/// isn't lost. Staying is the lit answer; anything but Restore stays.
/// </summary>
internal sealed class RestoreAsk : IPadHandler, IPadSounds
{
    private readonly Grid _host, _overlay;
    private readonly string _title, _undone, _kept;
    private readonly IReadOnlyList<RestoreMember> _team;
    private readonly ISpriteService? _sprites;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly TouchBoard _board;
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // The answer a pad is on; null while fingers do it.
    private bool? _pad;
    private bool _closed, _stayed;

    public MenuSound? Opens => MenuSound.Warning;
    public MenuSound? Closes => _stayed ? MenuSound.Cancel : MenuSound.Close;

    /// <param name="undone">What is lost.</param>
    /// <param name="kept">What isn't; empty when there is nothing to say.</param>
    public static Task<bool> ShowAsync(Grid host, string title, string undone, string kept, IReadOnlyList<RestoreMember>? team, ISpriteService? sprites) =>
        new RestoreAsk(host, title, undone, kept, team ?? [], sprites)._result.Task;

    private RestoreAsk(Grid host, string title, string undone, string kept, IReadOnlyList<RestoreMember> team, ISpriteService? sprites)
    {
        (_host, _title, _undone, _kept, _team, _sprites) = (host, title, undone, kept, sprites is null ? [] : team, sprites);
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _board = new(_canvas, _canvas.InvalidateSurface) { Busy = () => _closed };
        _canvas.PaintSurface += PaintGuard.Wrap("RestoreAsk.Paint", (_, e) =>
        {
            e.Surface.Canvas.Clear(SKColors.Transparent);
            _board.Paint(e.Surface.Canvas, e.Info, Paint);
        });
        _canvas.Touch += TouchGuard.Wrap("RestoreAsk.Touch", (_, e) => _board.Touch(e));
        _overlay = Kit.AttachOverlay(host, _canvas);
        // The page darkens what is under it itself.
        _overlay.Children.RemoveAt(0);
        _router?.Push(this);
    }

    private void Paint(TouchArt b)
    {
        var (a, p, t) = (b.A, b.P, DialTone.Current);
        b.Cover();
        var y = b.Asked(_title);
        var end = p.Width - 20;
        var (line, size) = TouchArt.Sized(_undone, end - b.Leans(y, 16), 24);
        a.Text(line, b.Leans(y + 2, 16), y + 2, t.Rim, size, shade: t.Shade);
        y += 26;
        // A tall page shares what it has more around the team.
        var spare = Math.Max(0, b.ToldFoot - y - 72 - 60);
        if (_team.Count > 0)
        {
            var (top, bottom) = (y, y + 72 + spare * .4f);
            a.Plate([new(b.Leans(top, 2), top), new(p.Width + 2, top), new(p.Width + 2, bottom), new(b.Leans(bottom, 2), bottom)], DialPlate.Flat(t.Dark));
            a.Text("Your team then", b.Leans(top + 14, 20), top + 14, a.T.Soft);
            var big = bottom - top > 110;
            var middle = (top + 26 + bottom) / 2;
            var left = b.Leans(middle, 24);
            var six = Math.Min(6, _team.Count);
            for (var i = 0; i < six; i++)
            {
                var mon = _team[i];
                var x = left + (end + 10 - left) / 6 * (i + .5f);
                if (mon.IsEgg) BankChip.Icon(a, mon.Look, mon.Name, true, x, middle + (big ? 20 : 13), big ? 5 : 3, _sprites!, b.Board.Arrived);
                else BankChip.Icon(a, mon.Look, mon.Name, false, x, middle + (big ? 34 : 25), big ? 7 : 5, _sprites!, b.Board.Arrived);
            }
            y = bottom;
        }
        if (_kept.Length > 0)
        {
            var at = (y + b.ToldFoot) / 2;
            var from = b.Leans(at, 24);
            var rows = SaveDial.Wrap(_kept, end - from - 24).Take(2).ToList();
            at -= (rows.Count - 1) * 8;
            SaveDial.Icon(a, "art_reset", from + 8, at, t.Best, 1);
            foreach (var row in rows)
            {
                a.Text(row, from + 24, at + 1, t.Best, shade: t.Shade);
                at += 16;
            }
        }
        b.Answers([new("Restore", "art_reset", _pad == true ? TouchLook.Lit : TouchLook.Cold, () => Close(true)), new("Stay here", null, _pad == true ? TouchLook.Cold : TouchLook.Lit, () => Close(false))]);
    }

    public bool OnPadButton(PadButton button)
    {
        _board.Drop();
        switch (button)
        {
            case PadButton.Left or PadButton.Up: Point(true); break;
            case PadButton.Right or PadButton.Down: Point(false); break;
            case PadButton.A when _pad is null: Point(false); break; // The first press shows where it is.
            case PadButton.A: Close(_pad.Value); break;
            case PadButton.B: Close(false); break;
        }
        return true; // the question owns the pad while it is open
    }

    private void Point(bool restore)
    {
        if (_pad == restore) _router?.Still();
        _pad = restore;
        _canvas.InvalidateSurface();
    }

    private void Close(bool restore)
    {
        if (_closed) return;
        (_closed, _stayed) = (true, !restore);
        _board.Free();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _result.TrySetResult(restore);
    }
}
