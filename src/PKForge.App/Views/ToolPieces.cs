using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What several of the trainer's and the tools' windows paint the same way when they are made for two thumbs.</summary>
internal static class ToolPieces
{
    private static DialTone T => DialTone.Current;

    /// <summary>Where a shape's middle is at a height.</summary>
    public static float MiddleAt(ReadOnlySpan<DialPoint> shape, float y)
    {
        var (left, right) = TouchArt.Across(shape, y);
        return (left + right) / 2;
    }

    /// <summary>One column of several between two bent sides.</summary>
    public static DialPoint[] Column(Func<float, float> left, Func<float, float> right, int column, int columns, float top, float bottom, int span = 1)
    {
        float Edge(float y, int k) => left(y) + (right(y) - left(y) + TouchPage.Gap) * k / columns;
        return TouchPage.Band(y => Edge(y, column), y => Edge(y, column + span) - TouchPage.Gap, top, bottom);
    }

    /// <summary>A named value: its name small over it, the value large, both leaning with the plate.</summary>
    public static void Field(this TouchArt a, DialPoint[] shape, string name, string value, Action? act, bool on = false, string? icon = null, float chip = 0)
    {
        var look = on ? TouchLook.Lit : act is null ? TouchLook.Read : TouchLook.Cold;
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
        var (top, bottom) = (shape.Min(q => q.Y), shape.Max(q => q.Y));
        var m = (top + bottom) / 2;
        var apart = MathF.Min(13, (bottom - top) * 0.24f);
        var indent = icon is null ? 14f : 48f;
        var ink = on ? T.Ink : T.Rim;
        var shade = on ? SaveDial.Under : T.Shade;
        if (icon is not null) SaveDial.Icon(a.A, icon, TouchArt.Across(shape, m).Left + 26, m, TouchArt.InkOf(look), 5 / 3f);
        var (l0, r0) = TouchArt.Across(shape, m - apart);
        a.A.Text(ChipArt.Fit(name, r0 - l0 - indent - 8 - chip), l0 + indent, m - apart, on ? PksmPaint.Mix(T.Ink, T.Panel, 0.12f) : TouchArt.Soft, shade: shade);
        var (l1, r1) = TouchArt.Across(shape, m + apart);
        var (text, size) = TouchArt.Sized(value, r1 - l1 - indent - 8);
        a.A.Text(text, l1 + indent, m + apart, ink, size, shade: shade);
        if (act is not null) a.Hit(shape, act);
    }

    /// <summary>A name and a value that are only read: dark, without a rim.</summary>
    public static void Read(this TouchArt a, DialPoint[] shape, string name, string value)
    {
        a.A.Plate(shape, DialPlate.Flat(T.Dark));
        var m = (shape.Min(q => q.Y) + shape.Max(q => q.Y)) / 2;
        var (left, right) = TouchArt.Across(shape, m);
        a.A.Text(name, left + 14, m, T.Label);
        a.A.Text(ChipArt.Fit(value, right - left - 34 - ChipArt.Measure(name)), right - 12, m, T.Rim, align: SKTextAlign.Right);
    }

    /// <summary>What it is now, against what it becomes: grounds without a rim, for words to stand on.</summary>
    public static DialPlate Hurt => T.Light ? TouchArt.Danger with { Line = null, Width = 0 } : new(new(118, 36, 54), new(74, 20, 40), null, 0);
    public static DialPlate Heal => T.Light ? TouchArt.Fine with { Line = null, Width = 0 } : new(new(14, 84, 66), new(8, 56, 50), null, 0);

    /// <summary>The arrow that rides on the cut between the two.</summary>
    public static void Turns(TouchArt a, float x, float y)
    {
        a.A.Poly(T.Rim, new(x - 11, y - 12), new(x + 1, y - 12), new(x + 13, y), new(x + 1, y + 12), new(x - 11, y + 12));
        TouchArt.Chevron(a.A, x + 1, y, 1, T.Light ? T.Panel : T.Shade, 6);
    }

    /// <summary>A small arrow between what it was and what it becomes.</summary>
    public static void Becomes(TouchArt a, float x, float y, SKColor ink)
    {
        a.A.Rect(x - 6, y - 1, x + 2, y + 1, ink);
        a.A.Poly(ink, new(x + 1, y - 5), new(x + 6, y), new(x + 1, y + 5));
    }

    /// <summary>A name between its two arrows, at the foot of the page: the one before, the one after, and a touch on it for all of them.</summary>
    public static void FootTurner(this TouchArt a, Func<float, float> left, Func<float, float> right, string name, Action<int> turn, Action? open = null)
    {
        var (top, bottom) = (a.P.Height - 52, a.P.Height - 8);
        var m = (top + bottom) / 2;
        foreach (var way in (int[])[-1, 1])
        {
            var shape = way < 0 ? TouchPage.Band(left, y => left(y) + 54, top, bottom) : TouchPage.Band(y => right(y) - 54, right, top, bottom);
            a.A.Plate(shape, DialPlate.Cold);
            TouchArt.Chevron(a.A, MiddleAt(shape, m), m, way, T.Light ? T.ColdInk : SKColors.White);
            a.Hit(shape, () => turn(way));
        }
        var plate = TouchPage.Band(y => left(y) + 57, y => right(y) - 57, top, bottom);
        a.A.Plate(plate, open is null ? DialPlate.Rest : DialPlate.Gloss, shadow: open is not null);
        var (x0, x1) = TouchArt.Across(plate, m);
        var (word, size) = TouchArt.Sized(name, x1 - x0 - (open is null ? 20 : 50));
        a.A.Text(word, (x0 + x1) / 2 - (open is null ? 0 : 13), m + 1, open is null ? T.Rim : T.Ink, size, SKTextAlign.Center, open is null ? T.Shade : SaveDial.Under);
        if (open is null) return;
        SaveDial.Icon(a.A, "art_boxes", x1 - 24, m, T.Ink, 1.3333f);
        a.Hit(plate, open);
    }

    /// <summary>A leaning plate on the page's top line, from a place to another at its head.</summary>
    public static DialPoint[] Strip(float left, float right) => DialArt.Lean(left, right, 1, 43, 14, 2);

    /// <summary>What is searched for, on the page's top line: a dark plate that opens the letters.</summary>
    public static void Search(this TouchArt a, float left, float right, string query, Action act, string hint = "Search")
    {
        var shape = Strip(left, right);
        a.A.Plate(shape, DialPlate.Flat(T.Dark) with { Line = T.Edge, Width = 1 });
        SaveDial.Icon(a.A, "art_search", left + 29, 22, T.ColdInk, 1.3333f);
        a.A.Text(ChipArt.Fit(query.Length > 0 ? query : hint, right - left - 46), left + 47, 23, query.Length > 0 ? T.Rim : TouchArt.Soft, shade: T.Shade);
        a.Hit(shape, act);
    }

    /// <summary>A word with its on/off chip, on the page's top line. Returns where the next one begins.</summary>
    public static float Flip(this TouchArt a, float left, string word, bool on, Action act)
    {
        var wide = ChipArt.Measure(word) + 78;
        var shape = Strip(left, left + wide - 3);
        a.A.Plate(shape, DialPlate.Cold);
        a.A.Text(word, left + 20, 23, T.ColdInk, shade: T.Shade);
        a.Chip(left + wide - 1, 22, on);
        a.Hit(shape, act);
        return left + wide;
    }

    /// <summary>A number being written, over its digits: whose it is, what it was, and the keys. The rest is <see cref="TouchArt.Ends"/>.</summary>
    /// <param name="left">Where the keys' side begins, on the wheels' middle line.</param>
    public static void Digits(this TouchArt a, TouchDigits digits, float left, string name, string shown, string was)
    {
        var p = a.P;
        var foot = p.Height - 54;
        var top = MathF.Max(104, foot - 4 * 78);
        a.Layer("digits-card", (name, shown, was, left), b =>
        {
            b.Panel(top - 8, false, left);
            var right = p.Width - 24;
            var from = left + p.E(30) + 30;
            var (word, size) = TouchArt.Sized(name, right - from - (was.Length > 0 ? ChipArt.Measure(was) + 10 : 0));
            b.A.Text(word, from, 22, TouchArt.Soft, size, shade: T.Shade);
            if (was.Length > 0) b.A.Text(was, right, 22, TouchArt.Soft, align: SKTextAlign.Right, shade: T.Shade);
            var (number, large) = TouchArt.Sized(shown, right - from, 48);
            b.A.Text(number, right, (34 + top - 8) / 2 + 2, T.Rim, large, SKTextAlign.Right, T.Shade);
        }, new(left - 80, 0, p.Width + 1, p.Height + 1));
        digits.Paint(a, y => left + 12 + p.E(y), _ => p.Width - 8, top, foot);
    }
}

/// <summary>
/// A list's rail that follows the right wheel, or the screen's side: its thumb is held and dragged, or comes under the
/// finger. The list itself is turned by the finger as any other.
/// </summary>
internal sealed class WheelRail(TouchList list) : ITouchGrip
{
    private const float Wide = TouchList.ThumbWide;
    private TouchPage? _page;
    private TouchRows? _rows;
    private TouchBoard? _board;
    private float _grab;

    private static float Tall(TouchRows r) => MathF.Max(54, (r.Bottom - r.Top) * (r.Bottom - r.Top) / r.Tall);
    private float Foot(TouchRows r) => MathF.Min(r.Bottom, _page!.Height - 6);

    /// <param name="side">Its right side; near the wheel's rim when there is none.</param>
    public void Paint(TouchArt a, TouchRows rows, Func<float, float>? side = null)
    {
        side ??= y => a.P.Before(y, 5);
        (_page, _rows, _board) = (a.P, rows, a.Board);
        if (rows.Most <= 0) return;
        var (p, t) = (a.P, DialTone.Current);
        var (tall, foot) = (Tall(rows), Foot(rows));
        var top = rows.Top + (foot - rows.Top - tall) * Math.Clamp(list.Offset / rows.Most, 0, 1);
        DialPoint[] Beside(float from, float to, float y0, float y1, float round) => TouchPage.Band(y => side(y) - from, y => side(y) - to, y0, y1, round);
        a.A.Plate(Beside(Wide - 8, 6, rows.Top + 4, foot, 0), DialPlate.Flat(t.Light ? t.Line : t.Shade));
        a.A.Plate(Beside(Wide, 0, top, top + tall, 2), DialPlate.Gloss, shadow: true);
        for (var i = -1; i <= 1; i++)
        {
            var y = top + tall / 2 + i * 5;
            var x = side(y) - Wide / 2;
            a.A.Rect(x - 6, y, x + 7, y + 1, t.Ink);
        }
        a.Grip(Beside(Wide + 10, -5, rows.Top, rows.Bottom, 0), this);
    }

    public bool Down(SKPoint at)
    {
        if (_rows is not { Most: > 0 } rows) return false;
        var tall = Tall(rows);
        var top = rows.Top + (Foot(rows) - rows.Top - tall) * Math.Clamp(list.Offset / rows.Most, 0, 1);
        _grab = at.Y >= top && at.Y <= top + tall ? at.Y - top : tall / 2;
        Move(at);
        return true;
    }

    public bool Take(SKPoint from, SKPoint to) => true;

    public void Move(SKPoint to)
    {
        if (_rows is not { Most: > 0 } rows || Foot(rows) - rows.Top - Tall(rows) is not (> 0 and var room)) return;
        list.Set(Math.Clamp((to.Y - _grab - rows.Top) / room, 0, 1) * rows.Most);
        _board?.Redraw();
    }

    public void Let(SKPoint at, SKPoint speed, bool cut) { }
}
