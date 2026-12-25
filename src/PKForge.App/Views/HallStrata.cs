using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// Every victory at once, as a cut through the ground from edge to edge: one layer per Pokémon, as thick as its
/// level, the founders at the bottom. The chosen victory is a lit shaft with its team written beside it.
/// One is kept per screen, and redrawn only when the victories, the size or the hour change.
/// </summary>
internal sealed class HallStrata : IDisposable
{
    /// <summary>What a Pokémon is as thick as in the games that keep no levels.</summary>
    private const int Unknown = 60;

    private readonly Dictionary<(HallRunner, int), float> _middle = [];
    private SKImage? _image;
    private (HallHistory? History, bool Pixel, int Wide, int Base, int Top, SKColor Night) _made;
    private float[] _at = [], _surface = [];
    private float _step, _scale, _base;
    private int _k = 1;

    private static int Thick(HallHistory h, HallRunner r, int at) => h.Took(r, at) ? h.LevelOf(r, at) ?? Unknown : 0;

    /// <summary>Where a victory is across the ground.</summary>
    public float X(float at)
    {
        if (_at.Length == 0) return 0;
        var k = Math.Clamp((int)at, 0, _at.Length - 1);
        return _at[k] + (k + 1 < _at.Length ? (_at[k + 1] - _at[k]) * (at - k) : 0);
    }

    /// <summary>The victory nearest to a point across the ground.</summary>
    public int Nearest(float x)
    {
        var best = 0;
        for (var k = 1; k < _at.Length; k++)
            if (MathF.Abs(_at[k] - x) < MathF.Abs(_at[best] - x)) best = k;
        return best;
    }

    /// <summary>The height of the ground's surface.</summary>
    private float Surface(float x) => _surface.Length == 0 ? _base : _surface[Math.Clamp((int)(x * _k), 0, _surface.Length - 1)];

    /// <summary>Lays the layers out and draws them once, down to <paramref name="foot"/> and up to about <paramref name="top"/>.</summary>
    public void Make(HallHistory history, bool pixel, float wide, float foot, float top, HallHour hour, Func<HallRunner, SKColor> typeOf)
    {
        // The hour turns by quarters here: the ground is not drawn again for every victory passed.
        var made = (history, pixel, (int)MathF.Ceiling(wide), (int)foot, (int)top, hour.Front);
        if (made == _made) return;
        _made = made;
        var n = history.Count;
        _k = pixel ? 1 : 3;
        _base = (int)foot;
        _middle.Clear();
        _image?.Dispose();
        _image = null;
        if (n == 0) return;

        // The victories the game threw away leave a wider step after the first one.
        var gap = history.Lost.Length > 0;
        var pad = n > 1 ? 34 : wide / 2 - 40;
        var first = gap ? (wide - 60) * 0.15f : 0;
        _step = (wide - pad * 2 - first) / Math.Max(1, n - (gap ? 2 : 1));
        _at = new float[n];
        _at[0] = pad;
        for (var k = 1; k < n; k++) _at[k] = _at[k - 1] + (gap && k == 1 ? first : _step);

        var runners = history.Runners;
        var most = Enumerable.Range(0, n).Max(k => runners.Sum(r => Thick(history, r, k)));
        _scale = (foot - top) / Math.Max(1, most);

        var (width, height) = (made.Item3 * _k, (int)foot * _k);
        using var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        sheet.Erase(SKColors.Transparent);
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(sheet.GetPixelSpan());
        var (low, tops, roll) = (new float[width], new float[width], new float[width]);
        for (var q = 0; q < width; q++) roll[q] = 3.2f * MathF.Sin(q / (float)_k / 37 + 1) + 2 * MathF.Sin(q / (float)_k / 17);
        var night = hour.Front;
        var stride = sheet.RowBytes / 4;
        var thick = new float[n];
        for (var j = 0; j < runners.Count; j++)
        {
            for (var k = 0; k < n; k++) thick[k] = Thick(history, runners[j], k);
            var colour = Earth(typeOf(runners[j]), night);
            var (body, light, shade, grain, grit) = (HallLand.Bits(colour), HallLand.Bits(Mix(colour, White, 0.3f)), HallLand.Bits(Mix(colour, night, 0.45f)),
                HallLand.Bits(Mix(colour, White, 0.11f)), HallLand.Bits(Mix(colour, night, 0.22f)));
            for (var q = 0; q < width; q++)
            {
                var x = q / (float)_k;
                var high = Across(thick, x) * _scale;
                var under = low[q];
                tops[q] = under + high;
                if (high < 0.6f) continue;
                var y0 = Math.Clamp((int)MathF.Round((foot - under - high + roll[q]) * _k), 0, height);
                var y1 = Math.Clamp((int)MathF.Round((foot - under + (j > 0 ? roll[q] : 0)) * _k), 0, height);
                for (var y = y0; y < y1; y++) pixels[y * stride + q] = body;
                var gx = (int)x;
                for (var z = 5; z < (int)high - 2; z += 5)
                {
                    var e = HallLand.NoiseOf(gx / 9 * 31 + z * 7 + j * 101);
                    if (e <= 0.52f || gx % 9 >= 3 + e * 6) continue;
                    for (var y = y0 + z * _k; y < Math.Min(y1, y0 + (z + 1) * _k); y++) pixels[y * stride + q] = e > 0.76f ? grain : grit;
                }
                if (high <= 3) continue;
                for (var y = y0; y < Math.Min(y1, y0 + _k); y++) pixels[y * stride + q] = light;
                for (var y = Math.Max(y0, y1 - _k); y < y1; y++) pixels[y * stride + q] = shade;
            }
            for (var k = 0; k < n; k++)
            {
                if (thick[k] <= 0) continue;
                var q = Math.Clamp((int)(_at[k] * _k), 0, width - 1);
                _middle[(runners[j], k)] = foot - (low[q] + tops[q]) / 2 + roll[q];
            }
            (low, tops) = (tops, low);
        }
        _surface = new float[width];
        for (var q = 0; q < width; q++) _surface[q] = foot - low[q] + roll[q];
        sheet.SetImmutable();
        _image = SKImage.FromBitmap(sheet);
    }

    /// <summary>A type's colour, buried.</summary>
    public static SKColor Earth(SKColor type, SKColor night) => Mix(Mix(type, night, 0.38f), new SKColor(36, 78, 156), 0.24f);

    /// <summary>A layer's thickness between two victories: flat around each, the step near the middle.</summary>
    private float Across(float[] thick, float x)
    {
        if (x <= _at[0]) return thick[0];
        if (x >= _at[^1]) return thick[^1];
        var k = 0;
        while (_at[k + 1] <= x) k++;
        var wide = _at[k + 1] - _at[k];
        return thick[k] + (thick[k + 1] - thick[k]) * Ease(((x - _at[k]) / wide - 0.5f) * Math.Max(1, wide / 26) + 0.5f);
    }

    /// <summary>The layers alone, <paramref name="down"/> units lower than their place.</summary>
    public void Paint(GiftCloth g, float down = 0)
    {
        if (_image is null) return;
        g.On(GiftPlane.Flat);
        g.Sheet(_image, 0, down, _image.Width / (float)_k);
        g.Rect(0, _base + down, g.W, g.H, _made.Night);
    }

    /// <summary>The victories' marks, the shaft and who stood there. <paramref name="at"/> slides between two while it moves.</summary>
    public void Mark(GiftCloth g, float at, bool lower, Func<HallRunner, (SKImage Sheet, SKRect Cell)?> icon)
    {
        if (_made.History is not { Count: > 0 } history) return;
        g.On(GiftPlane.Flat);
        var (n, chosen, night) = (history.Count, (int)MathF.Round(at), _made.Night);
        var settled = MathF.Abs(at - chosen) < 0.01f;
        var x = X(at);
        var half = n > 1 ? Math.Clamp(_step / 2, 2, 17) : 17;
        var broad = half > 10;
        if (broad) half = 17;
        using (var shaft = new SKPath())
        {
            shaft.MoveTo(x - half, _base);
            for (var i = x - half; i <= x + half; i++) shaft.LineTo(i, Surface(i));
            shaft.LineTo(x + half, _base);
            shaft.Close();
            g.Path(shaft, Mix(night, White, 0.92f).WithAlpha(96));
        }
        for (var k = 0; k < n; k++)
            if (k != chosen) g.Rect(_at[k] - 1, Surface(_at[k]) - 8, _at[k] + 1, Surface(_at[k]) - 6, White.WithAlpha(210));
        g.Disc(x, Surface(x) - 15, 8, White);
        if (!settled) return;

        var right = x < g.W - 130;
        var tx = right ? x + half + 7 : x - half - 7;
        var align = right ? SKTextAlign.Left : SKTextAlign.Right;
        var (from, to) = right ? (x - half - 4, x + half + 92) : (x - half - 92, x + half + 4);
        var lost = history.Lost;
        if (lost.Length > 0 && chosen != 0) g.Text((_at[0] + _at[1]) / 2 + 12, Surface(_at[1]) - 34, lost, new SKColor(190, 212, 246), align: SKTextAlign.Center);
        var team = history.Teams[chosen].Members;
        var here = Enumerable.Range(0, team.Count).Select(i => (Member: team[i], Runner: history.RunnerOf(chosen, i))).ToArray();
        var thin = here.Length == 0 ? 0 : here.Min(m => Thick(history, m.Runner, chosen)) * _scale;
        // From the lowest up, each name keeps clear of the one under it.
        var (floor, gap) = (_base - (lower ? 14f : 18f), thin >= 29 ? 27f : 13f);
        foreach (var (member, runner) in here.OrderByDescending(m => _middle.GetValueOrDefault((m.Runner, chosen), _base)))
        {
            var y = Math.Min(_middle.GetValueOrDefault((runner, chosen), _base), floor);
            floor = y - gap;
            var name = HallArt.NameOf(member);
            var level = member.Level is { } lv ? lv.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
            var pale = new SKColor(190, 226, 255);
            if (thin >= 29)
            {
                g.Text(tx, y - (level.Length > 0 ? 6 : 0), name, White, align: align, shade: night);
                if (level.Length > 0) g.Text(tx, y + 7, $"Lv. {level}", pale, align: align, shade: night);
            }
            else if (thin < 9) continue; // Too thin to write in: the names are in the team's own view.
            else if (right)
            {
                var end = g.Text(tx, y, name, White, shade: night);
                g.Text(end + 6, y, level, pale, shade: night);
            }
            else
            {
                g.Text(tx, y, level, pale, align: SKTextAlign.Right, shade: night);
                g.Text(tx - (level.Length > 0 ? GiftCloth.Wide(level) + 6 : 0), y, name, White, align: SKTextAlign.Right, shade: night);
            }
        }
        if (broad)
            foreach (var (_, runner) in here)
                if (_middle.TryGetValue((runner, chosen), out var y) && icon(runner) is { } mini) g.Picture(mini.Sheet, mini.Cell, x, y - 1, 1);

        // Everyone else is seen once, where they first joined.
        var joined = new Dictionary<int, int>();
        foreach (var runner in history.Runners)
        {
            var (k, last) = (history.FirstOf(runner), history.LastOf(runner));
            var j = joined[k] = joined.GetValueOrDefault(k, -1) + 1;
            var high = Thick(history, runner, k) * _scale;
            var narrow = high < 27;
            var ix = _at[k] + (narrow ? j % 2 * 34 - 14 : 10);
            if (high < 12 || ix > from - 16 && ix < to + 16 || _at[last] - _at[k] < 20 && narrow && j % 2 == 1) continue;
            if (icon(runner) is { } mini) g.Picture(mini.Sheet, mini.Cell, Math.Clamp(ix, 18, g.W - 18), _middle[(runner, k)] - 1, 1);
        }
    }

    public void Dispose()
    {
        _image?.Dispose();
        _image = null;
        _made = default;
    }
}
