using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A number that glides from where it is to where it goes; asks for another picture until it is there.</summary>
internal sealed class TouchGlide
{
    private float _from, _to, _ms;
    private long _since;

    public float Goal => _to;
    public bool Moving { get; private set; }

    public void Set(float value) => (_from, _to, Moving) = (value, value, false);

    public void Go(float from, float to, float ms) => (_from, _to, _ms, _since, Moving) = (from, to, MathF.Max(1, ms), Environment.TickCount64, from != to);

    public float Now(TouchBoard board)
    {
        if (!Moving) return _to;
        var t = (Environment.TickCount64 - _since) / _ms;
        if (t >= 1) { Moving = false; return _to; }
        board.Again();
        t = 1 - MathF.Max(0, t);
        return _to + (_from - _to) * t * t * t;
    }
}

/// <summary>One slice of a wheel: what it says and what it does. No act: nothing answers there.</summary>
/// <param name="Icon">The artist's icon, or none.</param>
internal sealed record TouchSlice(string Word, string? Icon, Action? Act, TouchLook Look = TouchLook.Cold)
{
    /// <summary>What is carried stands over it.</summary>
    public bool Hot { get; init; }
    /// <summary>Stands in place of the icon and the word, painted upright at the slice's middle; <see cref="FaceKey"/> tells one from another.</summary>
    public Action<TouchArt, SKPoint, bool>? Face { get; init; }
    public object? FaceKey { get; init; }
    public object? Tag { get; init; }
}

/// <summary>
/// A wheel under a thumb. Up to six slices share its rim, larger when they are few; of more, six and a half are
/// in sight and the thumb turns it. It turns into place when what it holds changes, its lit slice travels.
/// </summary>
internal sealed class TouchWheel(string name, bool right) : ITouchGrip
{
    private const float LitMs = 170, TurnMs = 300, RestMs = 312;
    private const int Sight = 6;

    /// <summary>Its icons keep their own size, and the word of its lit slice is the large one.</summary>
    public bool Plain { get; init; }

    private readonly TouchGlide _slide = new(), _lit = new(), _turn = new();
    private TouchBoard? _board;
    private string _holds = "";
    private int _count, _litTo = -1, _painted;
    private bool _held;
    private float _grab, _grabAt, _offset, _step;

    /// <summary>The degrees each slice takes.</summary>
    public static float StepOf(TouchPage p, int count) => p.Step * (count switch { >= 6 => 1, <= 2 => 2.8f, _ => MathF.Min(2, 6f / count) });

    private int Most => Math.Max(0, _count - Sight);

    /// <param name="holds">What the wheel is about: when it changes, the wheel turns to it.</param>
    /// <param name="step">Degrees to a slice, when they are not to share the rim.</param>
    /// <param name="from">Where the first one begins, in degrees; null for the middle.</param>
    public void Paint(TouchArt a, IReadOnlyList<TouchSlice> slices, string holds = "", float? step = null, float? from = null)
    {
        var (p, n) = (a.P, slices.Count);
        _board = a.Board;
        _count = n;
        _step = step ?? StepOf(p, n);
        var scrolls = n > Sight && step is null;
        var lit = -1;
        for (var i = 0; i < n; i++) if (slices[i].Look == TouchLook.Lit) lit = i;
        if (holds != _holds || lit != _litTo) Light(a, holds, lit);
        _offset = _held ? _offset : _slide.Now(a.Board);
        _offset = Math.Clamp(_offset, scrolls ? -0.3f : 0, scrolls ? Most + 0.3f : 0);
        if (!_held && !_slide.Moving || MathF.Abs(_offset - _painted) > 2) _painted = (int)MathF.Round(_offset);

        var t = DialTone.Current;
        var side = new SKRect(right ? p.Width - 170 : 0, 0, right ? p.Width + 1 : 170, p.Height + 1);
        a.Layer(name + "-disc", 0, b =>
        {
            b.A.Plate(p.Slice(right, 1, p.Radius + 3, -90, 90, 0, 0), DialPlate.Flat(t.Shade));
            b.A.Plate(p.Slice(right, 1, p.Hub, -90, 90, 0, 0), DialPlate.Flat(t.Dark));
        }, side);
        float First(float offset) => (from ?? (scrolls ? -Sight : -n) * _step / 2) - offset * _step;
        var sign = right ? -1 : 1;
        var turn = (_turn.Now(a.Board) + (_painted - _offset) * _step) * sign;
        var about = p.At(right, 0, 0);
        var key = (string.Join('|', slices.Select(s => $"{s.Word}/{s.Icon}/{s.Look is TouchLook.Lit}/{s.Look is TouchLook.Red}/{s.Look is TouchLook.Off}/{s.Act is null}")), new Faces(slices), _painted, _step, from);
        // Turned, it is cut at its foot only: what is over its first slice would show beside the way back.
        var over = -Sight * _step / 2 - 0.8f;
        if (scrolls)
        {
            using var sight = DialArt.Path(p.Slice(right, 1, p.Radius + 90, over, 100, 0, 0));
            a.A.Canvas.Save();
            a.A.Canvas.ClipPath(sight);
        }
        a.Spun(name, key, b =>
        {
            for (var i = 0; i < n; i++)
            {
                var c = First(_painted) + _step * (i + 0.5f);
                if (MathF.Abs(c) > 62) continue;
                Slice(b, slices[i], c, 0);
            }
        }, new(right ? p.Width - 190 : -90, -120, right ? p.Width + 90 : 190, p.Height + 120), about, turn);
        // Over them the one that is lit, wherever it is on its way.
        if (lit >= 0)
        {
            var at = _lit.Now(a.Board);
            var c = First(_offset) + _step * (at + 0.5f);
            a.A.Canvas.Save();
            if (_turn.Moving) a.A.Canvas.RotateDegrees(_turn.Now(a.Board) * sign, about.X, about.Y);
            a.A.Plate(p.Slice(right, p.Hub, p.Radius + 7, c - _step / 2, c + _step / 2), DialPlate.Gloss, shadow: true);
            if (MathF.Abs(at - lit) < 0.5f) Label(a, slices[lit], c, 7, true);
            a.A.Canvas.Restore();
        }
        if (scrolls) a.A.Canvas.Restore();
        for (var i = 0; i < n; i++)
        {
            var s = slices[i];
            var c = First(_offset) + _step * (i + 0.5f);
            if (MathF.Abs(c) > 55 || scrolls && c < over) continue;
            if (s.Hot && i != lit)
            {
                a.A.Plate(p.Slice(right, p.Hub, p.Radius + 7, c - _step / 2, c + _step / 2), DialPlate.Gloss, shadow: true);
                Label(a, s, c, 7, true);
            }
            if (s.Look != TouchLook.Off && s.Act is not null || s.Tag is not null) a.Hit(p.Slice(right, p.Hub, p.Radius + (i == lit ? 7 : 0), c - _step / 2, c + _step / 2, 0, 0), s.Look == TouchLook.Off ? null : s.Act, s.Tag);
        }
        if (scrolls) a.Grip(p.Slice(right, p.Hub - 40, p.Radius + 7, -60, 60, 0, 0), this);
    }

    // The faces' own keys, compared one by one.
    private sealed class Faces(IReadOnlyList<TouchSlice> slices) : IEquatable<Faces>
    {
        private readonly object?[] _keys = [.. slices.Select(s => s.FaceKey)];
        public bool Equals(Faces? other) => other is not null && _keys.SequenceEqual(other._keys);
        public override bool Equals(object? obj) => Equals(obj as Faces);
        public override int GetHashCode() => _keys.Length;
    }

    private void Light(TouchArt a, string holds, int lit)
    {
        var turned = holds != _holds;
        var first = _holds.Length == 0 && _litTo < 0;
        if (turned && MotionSetting.Decorative) _turn.Go(-15, 0, TurnMs); else if (turned) _turn.Set(0);
        if (turned || _litTo < 0 || lit < 0 || !MotionSetting.Decorative) _lit.Set(lit); else _lit.Go(_lit.Now(a.Board), lit, LitMs);
        (_holds, _litTo) = (holds, lit);
        // The lit slice stands where there are others at both its sides.
        var to = lit >= 0 ? Math.Clamp(lit - 2, 0, Most) : turned ? 0 : Math.Clamp(_slide.Goal, 0, Most);
        if (turned || first) { _slide.Set(to); _offset = to; }
        else if (to != _slide.Goal) _slide.Go(_offset, to, 170);
    }

    private void Slice(TouchArt a, TouchSlice s, float c, float up)
    {
        var look = s.Look switch { TouchLook.Red => TouchArt.Danger, TouchLook.Off or TouchLook.Read => DialPlate.Rest, _ => DialPlate.Cold };
        a.A.Plate(a.P.Slice(right, a.P.Hub, a.P.Radius + up, c - _step / 2, c + _step / 2), look);
        if (s.Look != TouchLook.Lit) Label(a, s, c, up, false);
    }

    /// <summary>Its icon over its word, lying the way the slice does; larger when the slice has the room.</summary>
    private void Label(TouchArt a, TouchSlice s, float c, float up, bool lit)
    {
        var t = DialTone.Current;
        var (p, d) = (a.P, a.A);
        var at = p.At(right, p.Radius - 43 + up, c);
        if (s.Face is { } face) { face(a, at, lit); return; }
        var ink = lit ? t.Ink : s.Look == TouchLook.Off ? t.Faint : s.Look == TouchLook.Red ? TouchArt.DangerInk : t.ColdInk;
        var shade = lit ? SaveDial.Under : t.Shade;
        var room = _step * MathF.PI / 180 * (p.Radius - 43);
        var lines = TouchArt.Words(s.Word, 76, 2);
        var big = room > 70 && lines.Count > 0 && !Plain;
        var side = s.Icon is null ? 0 : big ? 32f : 16f;
        var size = Plain && lines.Count == 1 && lit && ChipArt.Measure(lines[0], 24) <= 84 ? 24f : 12f;
        // Two words under an icon stand close, or they would touch the next slice.
        var tight = !big && side > 0 && lines.Count > 1;
        // The large word fills its slice: it stands in the middle of what is seen of it.
        if (size == 24) at = p.At(right, p.Radius - 48 + up, c);
        var pitch = size == 24 ? 22 : tight ? room >= 45 ? 13 : 12 : 14;
        var under = big ? 6 : tight ? 0 : 2;
        var tall = side + (side > 0 && lines.Count > 0 ? under : 0) + lines.Count * pitch;
        var c0 = d.Canvas;
        c0.Save();
        c0.Translate(at.X, at.Y);
        c0.RotateDegrees(right ? -c : c);
        var y = -tall / 2;
        if (side > 0)
        {
            if (SaveDial.Picture(s.Icon!) is { } image)
            {
                d.Trace(image, 1, y + side / 2 + 1, side, shade);
                d.Trace(image, 0, y + side / 2, side, ink);
            }
            else if (s.Icon == "star")
            {
                // The menus draw this one square by square.
                var (star, k) = (DialArt.Star, big ? 3 : 2);
                for (var r = 0; r < star.Length; r++)
                    for (var i = 0; i < star[r].Length; i++)
                        if (star[r][i] == '#') d.Rect((i - star[r].Length / 2f) * k, y + side / 2 + (r - star.Length / 2f) * k, (i + 1 - star[r].Length / 2f) * k, y + side / 2 + (r + 1 - star.Length / 2f) * k, ink);
            }
            y += side + under;
        }
        foreach (var line in lines)
        {
            d.Text(line, 0, y + pitch / 2, ink, size, SKTextAlign.Center, shade);
            y += pitch;
        }
        c0.Restore();
    }

    // ── Under the thumb ────────────────────────────────────────────────────

    private float Angle(SKPoint at)
    {
        if (_board?.Page is not { } p) return 0;
        var middle = p.At(right, 0, 0);
        return MathF.Atan2(at.Y - middle.Y, (at.X - middle.X) * (right ? -1 : 1)) * 180 / MathF.PI;
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        var moving = _slide.Moving;
        if (_board is { } board && moving) _slide.Set(_offset = _slide.Now(board));
        return moving;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to)
    {
        if (MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y)) return false;
        (_held, _grab, _grabAt) = (true, Angle(to), _offset);
        return true;
    }

    void ITouchGrip.Move(SKPoint to)
    {
        _offset = Math.Clamp(_grabAt - (Angle(to) - _grab) / _step, -0.3f, Most + 0.3f);
        _board?.Redraw();
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_held) { if (_slide.Goal != MathF.Round(_slide.Goal)) Rest(0); return; }
        _held = false;
        Rest(cut || _board?.Page is not { } p ? 0 : -speed.Y * 180 / MathF.PI / p.Radius / _step);
    }

    // It stops with whole slices in sight.
    private void Rest(float speed)
    {
        var to = Math.Clamp(MathF.Round(_offset + speed * RestMs), 0, Most);
        _slide.Go(_offset, to, 170);
        _board?.Redraw();
    }
}

/// <summary>
/// A number under the right thumb: it turns like a wheel, one value to a notch, and the value it stops on is
/// <see cref="Kept"/>. An interrupted finger puts back what it was. The owner paints what the number is about.
/// </summary>
internal sealed class TouchDrum : ITouchGrip
{
    private const float Notch = 8.4f, RestMs = 312;

    private readonly TouchGlide _glide = new();
    private TouchBoard? _board;
    private float _at, _grab, _grabAt, _before;
    private int _least, _most, _value;
    private bool _held, _owes, _telling;

    /// <summary>The value the drum stopped on, when it isn't the one it was given.</summary>
    public Action<int>? Kept { get; set; }

    /// <summary>The value under the thumb now, also while it turns.</summary>
    public int Now => Math.Clamp((int)MathF.Round(_at), _least, _most);

    /// <summary>Still turning, or its value was not told yet.</summary>
    public bool Turning => _held || _glide.Moving;

    /// <summary>A value the finger chose that <see cref="Kept"/> was not told yet; it is the caller's from then on.</summary>
    public int? Owed()
    {
        if (!_held && !_owes && !_telling) return null;
        var value = _held ? Now : Math.Clamp((int)MathF.Round(_glide.Goal), _least, _most);
        (_held, _owes, _telling) = (false, false, false);
        _glide.Set(value);
        return value;
    }

    /// <summary>Turns to a value; <see cref="Kept"/> is told once it is there.</summary>
    public void Go(int value)
    {
        value = Math.Clamp(value, _least, _most);
        if (value == Now && !_glide.Moving) return;
        // Far away it comes in from close by: nothing is gained from seeing every value go past.
        var from = Math.Clamp(_at, value - 6, value + 6);
        _owes = true;
        _glide.Go(from, value, MotionSetting.Decorative ? 200 : 1);
        _board?.Redraw();
    }

    /// <param name="write">How a value is written, when it isn't by its digits.</param>
    /// <param name="tap">A touch on the value itself: to write it by its digits.</param>
    public void Paint(TouchArt a, int value, int least, int most, Func<int, string>? write = null, Action? tap = null)
    {
        _board = a.Board;
        (_least, _most) = (least, most);
        if (!_held && !_owes && !_telling)
        {
            // What it was given is what counts: an owner may have kept less than it was told.
            if (!_glide.Moving && value != _glide.Goal) _glide.Set(value);
            _value = value;
        }
        if (!_held) _at = _glide.Now(a.Board);
        if (!_held && _owes && !_glide.Moving) Tell();

        var t = DialTone.Current;
        var (p, d) = (a.P, a.A);
        var k = p.Step / 11;
        var notch = Notch * k;
        a.Layer("drum", 0, b =>
        {
            b.A.Plate(p.Slice(true, 1, p.Radius + 3, -90, 90, 0, 0), DialPlate.Flat(t.Shade));
            b.A.Plate(p.Slice(true, p.Hub - 30, p.Radius, -80, 80, 0, 0), new(t.Dark, t.Dark, t.Edge, 1));
        }, new(p.Width - 190, 0, p.Width + 1, p.Height + 1));
        var middle = (int)MathF.Round(_at);
        void Number(int v, float c, float size, SKColor ink, SKColor? shade)
        {
            var at = p.At(true, p.Radius - 54, c);
            d.Canvas.Save();
            d.Canvas.Translate(at.X, at.Y);
            d.Canvas.RotateDegrees(-c);
            d.Text(write?.Invoke(v) ?? v.ToString(CultureInfo.InvariantCulture), 0, 0, ink, size, SKTextAlign.Center, shade);
            d.Canvas.Restore();
        }
        float Angle(int v)
        {
            // The value under the thumb takes more of the rim than the others.
            var i = v - _at;
            return (i * Notch + Math.Clamp(i, -1, 1) * 3.6f) * k;
        }
        for (var v = Math.Max(least, middle - 5); v <= Math.Min(most, middle + 5); v++)
        {
            var c = Angle(v);
            var away = MathF.Min(5, MathF.Abs(v - _at));
            for (var j = -2; j <= 2 && v != middle; j++)
            {
                var (from, to) = (p.At(true, p.Radius - 2, c + j * notch / 5), p.At(true, p.Radius - (j == 0 ? 16 : 8), c + j * notch / 5));
                using var tick = new SKPaint { Color = PksmPaint.Mix(t.Dark, t.Edge, MathF.Max(0.15f, 0.8f - away * 0.13f)), StrokeWidth = 1, IsAntialias = !PixelArt.On };
                d.Canvas.DrawLine(from, to, tick);
            }
            if (v == middle) continue;
            Number(v, c, ChipArt.Measure(Longest(write, least, most), 24) > 76 ? 12 : 24, PksmPaint.Mix(t.Dark, t.ColdInk, MathF.Max(0.12f, 1 - away / 5.4f)), null);
            var there = v;
            a.Hit(p.Slice(true, p.Hub - 30, p.Radius, c - notch / 2, c + notch / 2, 0, 0), () => Go(there));
        }
        var lit = p.Slice(true, p.Hub - 30, p.Radius + 8, -6.2f * k, 6.2f * k);
        d.Plate(lit, DialPlate.Gloss, shadow: true);
        var word = write?.Invoke(Now) ?? Now.ToString(CultureInfo.InvariantCulture);
        d.Text(word, p.At(true, p.Radius - 54, 0).X, p.Cy, t.Ink, Largest(word, 96), SKTextAlign.Center, SaveDial.Under);
        if (tap is not null) a.Hit(lit, tap);
        a.Grip(p.Slice(true, p.Hub - 60, p.Radius + 8, -70, 70, 0, 0), this);
    }

    private static string Longest(Func<int, string>? write, int least, int most) =>
        write is null ? most.ToString(CultureInfo.InvariantCulture) : write(least) is var a && write(most) is var b && a.Length > b.Length ? a : write(most);

    private static float Largest(string word, float room) => ChipArt.Measure(word, 36) <= room ? 36 : ChipArt.Measure(word, 24) <= room ? 24 : 12;

    private void Tell()
    {
        _owes = false;
        var now = Now;
        if (now == _value) return;
        _telling = true;
        // Not from within a picture: what it changes is laid out again.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            // Taken over meanwhile.
            if (!_telling) return;
            try { Kept?.Invoke(now); }
            finally { _telling = false; }
            _board?.Redraw();
        });
    }

    private float Turned(SKPoint at)
    {
        if (_board?.Page is not { } p) return 0;
        var middle = p.At(true, 0, 0);
        return -MathF.Atan2(at.Y - middle.Y, middle.X - at.X) * 180 / MathF.PI / (Notch * p.Step / 11);
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        if (!_glide.Moving) { _before = _at; return false; }
        // It stops where it is, and stays there unless it is turned on.
        _glide.Go(_at, Now, 60);
        _before = Now;
        return true;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to)
    {
        if (MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y)) return false;
        (_held, _grab, _grabAt) = (true, Turned(to), _at);
        return true;
    }

    void ITouchGrip.Move(SKPoint to)
    {
        var wanted = _grabAt + Turned(to) - _grab;
        _at = Math.Clamp(wanted, _least - 0.4f, _most + 0.4f);
        // Past an end the finger does not wind up.
        if (_at != wanted) (_grab, _grabAt) = (Turned(to), _at);
        _board?.Redraw();
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_held) return;
        _held = false;
        var unit = _board?.Page is { } p ? p.Radius * Notch * p.Step / 11 * MathF.PI / 180 : 44;
        // A long range answers a flick with a longer way.
        var gear = Math.Clamp((_most - _least) / 40f, 1, 8);
        var on = MathF.Abs(speed.Y) * RestMs < unit / 2 ? 0 : -speed.Y * RestMs / unit * (MathF.Abs(speed.Y) > 0.6f ? gear : 1);
        var to = cut ? _before : Math.Clamp(MathF.Round(_at + on), _least, _most);
        _owes = !cut;
        _glide.Go(cut ? to : _at, to, on == 0 ? 90 : 420);
        if (cut) _glide.Set(to);
        _board?.Redraw();
    }
}
