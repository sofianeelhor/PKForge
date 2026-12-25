using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>A key of the legend: the artist's glyph, what it does, and the button a tap on it presses.</summary>
internal sealed record Cap(string Glyph, string Does, PadButton Button);

/// <summary>The large sprites of the teams, and where each Pokémon stands in its team's portrait.</summary>
internal sealed class HallArt(ISpriteService sprites)
{
    private readonly Dictionary<SpriteLook, (GiftPicture Art, PortraitBody Body)> _known = [];
    private readonly Dictionary<string, IReadOnlyList<PortraitSpot>> _portraits = [];

    public static SpriteLook LookOf(HallOfFameMember m) => new(m.Species, m.Form ?? 0, m.IsShiny ?? false);

    public static string NameOf(HallOfFameMember m) => m.Nickname is { Length: > 0 } nick ? nick : m.SpeciesName;

    /// <summary>A large sprite and its outline; null while it loads.</summary>
    public (GiftPicture Art, PortraitBody Body)? ArtOf(SpriteLook look)
    {
        if (_known.TryGetValue(look, out var known)) return known;
        static void Nothing() { }
        if (!sprites.TryGetShowdownFront(look, Nothing, out var front)) return null;
        if (front is null && (front = sprites.GetSprite(look)) is null) { sprites.Warm(look, Nothing); return null; }
        var drawn = StoragePaint.OpaqueBounds(front, new SKRectI(0, 0, front.Width, front.Height));
        var rect = drawn.Width > 0 ? drawn : SKRect.Create(front.Width, front.Height);
        var art = new GiftPicture(GiftArt.ImageOf(front), rect, Math.Max(rect.Width, rect.Height) > 130);
        var body = new PortraitBody(rect.Width * ScaleOf(art), rect.Height * ScaleOf(art), (x, y) =>
            front.GetPixel(Math.Min(front.Width - 1, (int)(rect.Left + x * rect.Width)), Math.Min(front.Height - 1, (int)(rect.Top + y * rect.Height))).Alpha > 99);
        return _known[look] = (art, body);
    }

    /// <summary>Units of the sheet to one pixel of a sprite in the front row.</summary>
    public static float ScaleOf(GiftPicture art) => art.Large ? 1 : 2;

    /// <summary>A team in its portrait; one alone stands at <paramref name="alone"/>.</summary>
    public async Task<IReadOnlyList<HallStand>> StandAsync(IReadOnlyList<HallOfFameMember> members, float left, float right, float top, float foot, float scale, float alone, Func<bool> wanted)
    {
        var until = Environment.TickCount64 + 3000;
        while (members.Any(m => ArtOf(LookOf(m)) is null) && Environment.TickCount64 < until && wanted()) await Task.Delay(16);
        var art = members.Select(m => ArtOf(LookOf(m))).ToArray();
        // One without a picture keeps its place.
        PortraitBody[] bodies = [.. art.Select(a => scale < 1 && a is { } small ? new PortraitBody(small.Body.Width * scale, small.Body.Height * scale, (_, _) => true)
            : a?.Body ?? new PortraitBody(120 * scale, 120 * scale, (_, _) => true))];
        var key = string.Join('|', members.Select(m => LookOf(m))) + $"{left},{right},{top},{foot},{art.Count(a => a is null)}";
        if (!_portraits.TryGetValue(key, out var spots))
            _portraits[key] = spots = await Task.Run(() => HallPortrait.Compose(bodies, left, right, top, foot));
        return [.. spots.Select(s => new HallStand(s.Member, art[s.Member]?.Art, spots.Count == 1 && scale >= 1 ? alone : s.X, s.Y, s.Lift, bodies[s.Member].Width / 2, bodies[s.Member].Height))];
    }
}

/// <summary>What the two Halls of Fame draw the same way: a team, its names, the keys.</summary>
internal static class HallCrew
{
    private static readonly SKColor Ice = new(150, 214, 255), Soft = new(176, 204, 244);

    public readonly record struct Body(HallStand Stand, float X, float Y, float Scale, float Dark);

    public static void Bodies(GiftCloth g, HallHour hour, IEnumerable<Body> bodies)
    {
        g.On(GiftPlane.Flat);
        foreach (var (stand, x, y, scale, dark) in bodies)
            if (stand.Art is { } art) g.Picture(art.Image, art.Drawn, x, y, HallArt.ScaleOf(art) * scale, feet: true, dark: dark, shadow: hour.Shade);
    }

    /// <summary>The back row, the ground it stands on, then the front row.</summary>
    public static void Group(GiftCloth g, HallHour hour, IReadOnlyList<HallStand> team, Func<HallStand, Body> pose, float sunk = 0, bool ground = true)
    {
        var rows = team.OrderByDescending(s => s.Lift).ToArray();
        Bodies(g, hour, rows.Where(s => s.Lift > HallLand.Back).Select(pose));
        if (ground) HallLand.Rise(g, hour, team, sunk);
        Bodies(g, hour, rows.Where(s => s.Lift <= HallLand.Back).Select(pose));
    }

    /// <summary>The team shown, its chosen Pokémon in front of the others and in full light.</summary>
    public static void Standing(GiftCloth g, HallHour hour, IReadOnlyList<HallStand> team, int chosen, float gone = 0, Action<int>? tap = null)
    {
        Body Pose(HallStand s) => new(s, s.X, s.Y, 1, gone > 0 ? gone : chosen < 0 || s.Member == chosen ? 0 : 0.5f);
        if (team.Count == 1)
        {
            var only = team[0];
            Bodies(g, hour, [new Body(only, only.X, only.Y, AloneScale(only), gone)]);
        }
        else if (chosen < 0) Group(g, hour, team, Pose);
        else
        {
            var rows = team.OrderByDescending(s => s.Lift).ToArray();
            Bodies(g, hour, rows.Where(s => s.Lift > HallLand.Back && s.Member != chosen).Select(Pose));
            HallLand.Rise(g, hour, team);
            Bodies(g, hour, rows.Where(s => s.Lift <= HallLand.Back && s.Member != chosen).Select(Pose));
            Bodies(g, hour, rows.Where(s => s.Member == chosen).Select(Pose));
        }
        if (tap is null) return;
        foreach (var s in team.OrderByDescending(t => t.Lift))
        {
            var wide = s.Wide * 2 * 0.7f;
            var member = s.Member;
            g.Hit(new SKRect(s.X - wide / 2, s.Y - s.High, s.X + wide / 2, s.Y + 34), () => tap(member));
        }
    }

    /// <summary>One alone is drawn larger, by whole pixels of its own.</summary>
    public static float AloneScale(HallStand stand) => stand.Art is { Large: true } ? 1 : 1.5f;

    /// <summary>Past its place, then back to it.</summary>
    public static float Spring(float x)
    {
        x = Math.Clamp(x, 0, 1) - 1;
        return 1 + 2.2f * x * x * x + 1.2f * x * x;
    }

    /// <summary>Each name on the hill, under its Pokémon; neighbours push apart when they would touch,
    /// and none goes further left than <paramref name="left"/>.</summary>
    public static void Names(GiftCloth g, IReadOnlyList<HallOfFameMember> members, IReadOnlyList<HallStand> team, int chosen, float y, float left, float alpha = 1)
    {
        if (alpha <= 0 || team.Count == 0) return;
        g.On(GiftPlane.Flat, alpha: alpha);
        var row = team.Where(s => s.Member < members.Count).OrderBy(s => s.X).ToArray();
        var names = row.Select(s => GiftCloth.Cut(HallArt.NameOf(members[s.Member]), 128, s.Member == chosen ? 6 : 3)).ToArray();
        var wide = names.Select((n, i) => Math.Max(GiftCloth.Wide(n, row[i].Member == chosen ? 6 : 3), 30) + 12).ToArray();
        var xs = row.Select(s => s.X).ToArray();
        for (var turn = 0; turn < 60; turn++)
        {
            for (var k = 0; k < xs.Length - 1; k++)
            {
                var over = (wide[k] + wide[k + 1]) / 2 - (xs[k + 1] - xs[k]);
                if (over <= 0) continue;
                xs[k] -= over / 2;
                xs[k + 1] += over / 2;
            }
            for (var k = 0; k < xs.Length; k++) xs[k] = Math.Clamp(xs[k], left + wide[k] / 2, g.W - 8 - wide[k] / 2);
        }
        for (var k = 0; k < row.Length; k++)
        {
            var on = row[k].Member == chosen;
            var level = members[row[k].Member].Level;
            g.Text(xs[k], level is null ? y + 1 : on ? y - 7 : y - 5, names[k], on || chosen < 0 ? White : new SKColor(134, 160, 206), on ? 6 : 3, SKTextAlign.Center);
            if (level is { } lv) g.Text(xs[k], on ? y + 12 : y + 9, $"Lv. {lv}", on || chosen < 0 ? Ice : new SKColor(104, 130, 180), align: SKTextAlign.Center);
        }
    }

    /// <summary>The keys on the ground's last line, each with what it does; the artist's own.</summary>
    public static void Legend(GiftCloth g, Action<PadButton> press, string says, params ReadOnlySpan<Cap> keys)
    {
        g.On(GiftPlane.Flat);
        var (x, y) = (g.W - 10, g.H - 13);
        for (var i = keys.Length - 1; i >= 0; i--)
        {
            var (glyph, does, button) = keys[i];
            var right = x;
            // A key with nothing written beside it shares the next one's words.
            if (does.Length == 0) x += 13;
            x -= GiftCloth.Wide(does);
            g.Text(x, y, does, White);
            x -= 13;
            g.Key(glyph, x, y, Ice);
            g.Hit(new SKRect(x - 13, g.H - 27, does.Length == 0 ? x + 11 : right + 4, g.H), () => press(button));
            x -= 21;
        }
        if (says.Length > 0) g.Text(12, y, GiftCloth.Cut(says, x - 4), Soft);
    }

    public static void Backdrop(GiftCloth g, float bottom, SKColor from, SKColor to, int bands)
    {
        using var shader = HallLand.Steps(g.Pixel, 0, bottom, from, to, bands);
        using var path = new SKPath();
        path.AddRect(new SKRect(0, 0, g.W, g.H));
        g.On(GiftPlane.Flat);
        g.Shaded(path, shader);
    }

    private static float Wave(float x, int k) => 3.2f * MathF.Sin(x / 37 + 1 + k * 0.5f) + 2 * MathF.Sin(x / 17 + k);

    /// <summary>One layer of rock across the sheet, its edges wavy and its grain in short runs; <paramref name="k"/> is its place from the top.</summary>
    public static void Rock(GiftCloth g, float top, float bottom, SKColor colour, SKColor deep, int k)
    {
        g.On(GiftPlane.Flat);
        void Strip(float from, int fromWave, float to, int toWave, SKColor c)
        {
            using var path = new SKPath();
            path.MoveTo(-2, from + Wave(-2, fromWave));
            for (var x = 0f; x <= g.W + 2; x += 2) path.LineTo(x, from + Wave(x, fromWave));
            for (var x = g.W + 2; x >= -2; x -= 2) path.LineTo(x, to + Wave(x, toWave));
            path.Close();
            g.Path(path, c);
        }
        Strip(top, k, bottom, k + 1, colour);
        for (var cell = 0; cell * 9 < g.W; cell++)
            for (var z = 5; z < bottom - top - 3; z += 5)
            {
                var e = HallLand.NoiseOf(cell * 31 + z * 7 + k * 101);
                if (e <= 0.52f) continue;
                var y = top + z + Wave(cell * 9 + 3, k);
                g.Rect(cell * 9, y, cell * 9 + 3 + e * 6, y + 1, Mix(colour, e > 0.76f ? White : deep, e > 0.76f ? 0.11f : 0.22f));
            }
        Strip(top, k, top + 1, k, Mix(colour, White, 0.3f));
        Strip(bottom - 1, k + 1, bottom, k + 1, Mix(colour, deep, 0.45f));
    }
}
