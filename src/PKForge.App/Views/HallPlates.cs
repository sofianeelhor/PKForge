using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>One of the plates along the foot of a hall.</summary>
/// <param name="Main">The one the page is for: lit, its word large.</param>
internal readonly record struct HallAct(string Word, string? Icon, float Wide, Action Act, bool Main = false);

/// <summary>What fingers touch in the two Halls of Fame: plates cut from the hour's own colours, where the pad has its keys.</summary>
internal sealed class HallPlates
{
    /// <summary>How much higher the land stands when there are plates under it.</summary>
    public const float Up = 47;
    /// <summary>Where a title starts beside Back alone, and beside Back and the way to the one before.</summary>
    public const float Beside = 64, After = 122;

    private readonly record struct Look(SKColor From, SKColor To, SKColor Rim, float Edge);

    // The plate under the finger, while lifting there would be a tap.
    private SKPoint? _pressed;

    /// <summary>The finger's point, or none; true when the page has to be painted again.</summary>
    public bool Press(SKPoint? at)
    {
        if (_pressed == at) return false;
        _pressed = at;
        return true;
    }

    private static Look Rest(HallHour h) => new(Mix(h.Near, h.Front, 0.25f), Mix(h.Near, h.Front, 0.72f), Mix(h.Far, h.Near, 0.25f), 1);
    private static Look Main(HallHour h) => new(Mix(h.Horizon, h.Middle, 0.45f), Mix(h.Middle, h.Near, 0.55f), White, 2);
    private static Look Off(HallHour h) => new(Mix(h.Front, h.Near, 0.18f), Mix(h.Front, h.Near, 0.08f), Mix(h.Near, h.Front, 0.35f), 1);
    public static SKColor Shade(HallHour h) => Mix(h.Front, SKColors.Black, 0.4f);

    /// <summary>The way out, in the corner.</summary>
    public void Back(GiftCloth g, HallHour hour, Action act)
    {
        var look = Rest(hour);
        Quad(g, Lit(g, look, new SKRect(0, 0, 54, 46), act), 0, 50, 0, 38, 6, lean: false);
        g.Poly(White, new(12, 19), new(22, 9), new(22, 15), new(33, 15), new(33, 23), new(22, 23), new(22, 29));
    }

    /// <summary>To the one before and the one after; one that leads nowhere is dim.</summary>
    public void Sides(GiftCloth g, HallHour hour, Action? before, Action? after)
    {
        void Side(float left, int way, Action? act)
        {
            var look = act is null ? Off(hour) : Lit(g, Rest(hour), new SKRect(way < 0 ? left - 1 : left - 4, 0, way < 0 ? left + 58 : g.W, 47), act);
            Quad(g, look, left, left + 48, 1, 43, 6);
            var ink = act is null ? Mix(hour.Near, hour.Far, 0.3f) : White;
            foreach (var j in (ReadOnlySpan<int>)[-5, 4])
                for (var q = -7; q < 8; q++)
                {
                    var x = left + 27 + way * (7 - Math.Abs(q)) + j - 2;
                    g.Rect(x, 22 + q, x + 3, 23 + q, ink);
                }
        }
        g.On(GiftPlane.Flat);
        Side(56, -1, before);
        Side(g.W - 58, 1, after);
    }

    /// <summary>The older victory and the newer one, side by side.</summary>
    public void Steps(GiftCloth g, HallHour hour, float left, float top, Action? older, Action? newer)
    {
        void Step(float x, int way, Action? act)
        {
            var look = act is null ? Off(hour) : Lit(g, Rest(hour), new SKRect(x - 1, top - 3, x + 46, top + 46), act);
            Quad(g, look, x, x + 44, top, top + 42, 0);
            var ink = act is null ? Mix(hour.Near, hour.Far, 0.3f) : White;
            for (var q = -9; q < 10; q++)
            {
                var y = top + 21 + way * (4 - Math.Abs(q) * 0.9f);
                g.Rect(x + 22 + q, y - 1, x + 23 + q, y + 2, ink);
            }
        }
        g.On(GiftPlane.Flat);
        Step(left, -1, older);
        Step(left + 47, 1, newer);
    }

    /// <summary>The plates along the foot, the last one under the thumb; returns where they start.</summary>
    public float Foot(GiftCloth g, HallHour hour, params ReadOnlySpan<HallAct> acts) => Row(g, hour, g.W - 10, g.H - 53, acts);

    /// <summary>Plates side by side, ending at <paramref name="right"/>.</summary>
    public float Row(GiftCloth g, HallHour hour, float right, float top, params ReadOnlySpan<HallAct> acts)
    {
        g.On(GiftPlane.Flat);
        var (bottom, shade) = (top + 43, Shade(hour));
        for (var i = acts.Length - 1; i >= 0; i--)
        {
            var (word, icon, wide, act, main) = acts[i];
            var left = right - wide;
            Quad(g, Lit(g, main ? Main(hour) : Rest(hour), new SKRect(left + 1, top - 3, right + 5, Math.Min(g.H, bottom + 10)), act), left, right, top, bottom, 6);
            var middle = (left + right + 6) / 2;
            if (!main)
            {
                g.Text(middle, icon is null ? (top + bottom) / 2 + 1 : bottom - 9, word, White, align: SKTextAlign.Center, shade: shade);
                if (icon is not null) Icon(g, icon, middle + 1, top + 16);
            }
            else
            {
                var size = GiftCloth.Wide(word, 6) + (icon is null ? 0 : 23) <= wide - 12 ? 6 : 3;
                var from = middle - (GiftCloth.Wide(word, size) + (icon is null ? 0 : 23)) / 2;
                if (icon is not null) Icon(g, icon, from + 8, (top + bottom) / 2);
                g.Text(from + (icon is null ? 0 : 23), (top + bottom) / 2, word, White, size, shade: shade);
            }
            right = left - 4;
        }
        return right;
    }

    /// <summary>A choice with what it does written under it, for the few that fill the foot.</summary>
    public void Choice(GiftCloth g, HallHour hour, float left, float right, string icon, string word, string detail, Action act)
    {
        var (top, bottom) = (g.H - 96, g.H - 10);
        g.On(GiftPlane.Flat);
        Quad(g, Lit(g, Rest(hour), new SKRect(left, top - 2, right + 3, g.H), act), left, right, top, bottom, 6);
        Icon(g, icon, left + 20, top + 16);
        g.Text(left + 34, top + 16, GiftCloth.Cut(word, right - left - 40), White, shade: Shade(hour));
        var room = right - left - 24;
        var (first, second) = GiftCloth.Two(detail, room);
        g.Text(left + 12, top + 40, first, new SKColor(150, 214, 255), shade: Shade(hour));
        g.Text(left + 12, top + 56, second, new SKColor(150, 214, 255), shade: Shade(hour));
    }

    /// <summary>One of the artist's icons, sixteen units wide however large its file is.</summary>
    private static void Icon(GiftCloth g, string name, float x, float y)
    {
        if (GiftCloth.IconOf(name) is { } icon) g.Picture(icon, SKRect.Create(icon.Width, icon.Height), x, y, 16f / Math.Max(icon.Width, icon.Height), tint: White);
    }

    private Look Lit(GiftCloth g, Look look, SKRect area, Action act)
    {
        g.Hit(area, act);
        if (_pressed is not { } p || !g.Hits[^1].Area.Contains(p)) return look;
        return look with { From = Mix(look.From, White, 0.28f), To = Mix(look.To, White, 0.28f) };
    }

    /// <summary>A plate leaning by <paramref name="lean"/> units from its foot to its top.</summary>
    private static void Quad(GiftCloth g, Look look, float left, float right, float top, float bottom, float slant, bool lean = true)
    {
        // The corner's plate only leans at its right.
        float Left(float y) => left + (lean ? slant * (bottom - y) / (bottom - top) : 0);
        float Right(float y) => (lean ? right : right - slant) + slant * (bottom - y) / (bottom - top);
        g.On(GiftPlane.Flat);
        g.Poly(look.Rim, new(Left(top), top), new(Right(top), top), new(Right(bottom), bottom), new(Left(bottom), bottom));
        var e = look.Edge;
        using var inside = new SKPath();
        inside.AddPoly([new(Left(top + e) + e, top + e), new(Right(top + e) - e, top + e), new(Right(bottom - e) - e, bottom - e), new(Left(bottom - e) + e, bottom - e)]);
        using var shade = HallLand.Steps(g.Pixel, top, bottom, look.From, look.To, 7);
        g.Shaded(inside, shade);
    }
}
