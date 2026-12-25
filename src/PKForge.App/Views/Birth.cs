using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>One of the things decided about a new Pokémon.</summary>
/// <param name="Draw">What goes by while it is drawn.</param>
internal sealed record BirthValue(BirthStep Step, string Icon, string Name, Func<int, string> Draw)
{
    /// <summary>What it is: the player's choice, else what was found.</summary>
    public string Text { get; set; } = "";
}

/// <summary>A Pokémon being created: who, what is decided about it and when.</summary>
internal sealed class Birth
{
    public required string Name { get; init; }
    public required SpriteLook Look { get; init; }
    public required IReadOnlyList<int> Types { get; init; }
    public required IReadOnlyList<BirthValue> Values { get; init; }
    public required BirthTimeline Time { get; init; }
    public BirthBody? Body { get; set; }
    /// <summary>What the player chose, as the finished file will say it; the rest of it is not shown before it is known.</summary>
    public required MonSummary Draft { get; init; }
    /// <summary>It, once it is made.</summary>
    public MonSummary? Made { get; set; }
    /// <summary>Why it can't be.</summary>
    public GenerationRefusal? Refused { get; set; }
    /// <summary>Where it went: "BOX 02", "the Bank".</summary>
    public string Where { get; set; } = "";
    /// <summary>Whether it is legal is still being looked at.</summary>
    public bool Pending { get; set; } = true;
    /// <summary>The moment last painted, in the timeline's frames.</summary>
    public float Tick { get; set; }

    public MonSummary Shown => Made ?? Draft;

    /// <summary>What the key bar says: its name, and what is told of it.</summary>
    public (string Who, string Told, bool Bad) Says(float tick)
    {
        if (Refused is { } no && tick >= Time.Stop + 3) return no.Said(Name);
        return (Name, tick < Time.Full ? "is being made." : tick < Time.Home ? "is ready." : $"is in {Where}.", false);
    }

    /// <summary>What is told of a choice at a moment.</summary>
    public string ValueAt(int index, bool told, float tick) => told ? Values[index].Text : Values[index].Draw((int)tick / 2);

    /// <summary>A choice has been told by now: the file can say it.</summary>
    public bool Knows(BirthChoice choice, float tick, BirthChoice? instead = null) => Since(choice, tick, instead) >= 0;

    /// <summary>Frames since a choice was made; negative before.</summary>
    /// <param name="instead">The choice that tells it when this one is not told on its own.</param>
    public float Since(BirthChoice choice, float tick, BirthChoice? instead = null) =>
        tick - (Time.LockOf(choice) ?? (instead is { } other ? Time.LockOf(other) : null) ?? Time.Full);
}

/// <summary>
/// A new Pokémon's body: its own drawing from the feet up to where it is decided, and over that the
/// light it is still made of, in five blues and in lines that tremble.
/// </summary>
internal sealed class BirthBody : IDisposable
{
    private readonly SKImage _own, _light;
    private readonly SKRectI _drawn;
    private readonly float _grain;

    /// <summary>Its drawing's own pixels to one of the light's.</summary>
    public float Grain => _grain;
    /// <summary>What of the whole drawing it is cut to.</summary>
    public SKRectI Drawn => _drawn;

    /// <summary>The size of the whole drawing it was cut from.</summary>
    public SKSizeI Art => new(_own.Width, _own.Height);

    /// <summary>Where it stands when that drawing is laid down on a page, each of its pixels so many of the screen's.</summary>
    public (float X, float Foot, float Step) Placed(ChipPage page, (float Left, float Top, float Pixel) at) =>
        ((at.Left + (_drawn.Left + _drawn.Right) / 2f * at.Pixel) / page.Unit, (at.Top + _drawn.Bottom * at.Pixel) / page.Unit - page.Spare, 3 * at.Pixel * _grain / page.Unit);

    /// <summary>Its size, in the light's own pixels.</summary>
    public int Rows => _light.Height;
    public int Columns => _light.Width;

    /// <summary>Screen pixels, at 1080p, to one of them when it stands large: whole ones.</summary>
    public float Step { get; }

    /// <param name="tall">The most room it has, in screen pixels at 1080p.</param>
    public BirthBody(SKBitmap art, float tall = 740, float wide = 820)
    {
        _own = SpriteImages.Of(art);
        _drawn = ChipArt.Bounds(art);
        // A drawing far finer than the consoles' is lit in lines as wide as theirs.
        _grain = _drawn.Height > 160 || _drawn.Width > 200 ? MathF.Max(_drawn.Height / 104f, _drawn.Width / 130f) : 1;
        var (w, h) = (Math.Max(1, (int)MathF.Ceiling(_drawn.Width / _grain)), Math.Max(1, (int)MathF.Ceiling(_drawn.Height / _grain)));
        Step = Math.Clamp(MathF.Floor(MathF.Min(tall / h, wide / w)), 1, 6);
        _light = Lit(w, h);
    }

    private SKImage Lit(int w, int h)
    {
        using var small = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var c = new SKCanvas(small))
        {
            c.Clear(SKColors.Transparent);
            c.DrawImage(_own, SKRect.Create(_drawn.Left, _drawn.Top, w * _grain, h * _grain), SKRect.Create(w, h), _grain > 1 ? ChipArt.Soft : ChipArt.Nearest);
        }
        var pixels = small.Pixels;
        static float Bright(SKColor p) => p.Red * 0.299f + p.Green * 0.587f + p.Blue * 0.114f;
        var seen = pixels.Where(p => p.Alpha > 100).Select(Bright).Order().ToArray();
        var (low, high) = seen.Length == 0 ? (0f, 1f) : (seen[seen.Length / 20], seen[^(seen.Length / 20 + 1)]);
        SKColor[] ramp = [.. new SKColor[] { new(9, 44, 98), new(20, 84, 158), new(52, 140, 208), new(120, 206, 246), new(214, 246, 255) }.Select(BirthArt.Toned)];
        for (var i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].Alpha <= 100) { pixels[i] = SKColors.Transparent; continue; }
            var c = ramp[Math.Clamp((int)((Bright(pixels[i]) - low) / MathF.Max(1, high - low) * 4.2f), 0, 4)];
            // One line in two is dimmer.
            pixels[i] = i / w % 2 == 1 ? new((byte)(c.Red * 0.8f), (byte)(c.Green * 0.8f), (byte)(c.Blue * 0.8f)) : c;
        }
        small.Pixels = pixels;
        return SKImage.FromBitmap(small);
    }

    private static readonly SKPaint White = Tint(SKColors.White), Pale = Tint(new(188, 240, 255));
    private static SKPaint Tint(SKColor c) => new() { ColorFilter = SKColorFilter.CreateBlendMode(c, SKBlendMode.SrcIn) };

    /// <summary>The body with its feet on a point.</summary>
    /// <param name="step">Screen pixels (at 1080p) to one of its own.</param>
    /// <param name="real">How much of it is its own drawing, from the feet up.</param>
    /// <param name="going">How far its light has gone out, from the head down.</param>
    /// <param name="shown">How much of it has come, from the feet up.</param>
    public void Draw(ChipArt a, float x, float feet, float step, float real, float tick, float going = 0, float shown = 1)
    {
        var u = a.Page.Unit;
        var k = step / 3f;
        var left = MathF.Round((x - Columns * k / 2) * u) / u;
        var top = MathF.Round((feet - Rows * k) * u) / u;
        var from = shown >= 1 ? 0 : (int)MathF.Round(Rows * (1 - shown));
        var cut = real >= 1 ? -3 : (int)MathF.Round(Rows * (1 - real));
        var sampling = _grain > 1 ? ChipArt.Soft : ChipArt.Nearest;

        if (Math.Max(from, cut + 3) is var first && first < Rows)
        {
            var y = first * _grain;
            a.Canvas.DrawImage(_own, SKRect.Create(_drawn.Left, _drawn.Top + y, _drawn.Width, _drawn.Height - y),
                SKRect.Create(left, top + first * k, _drawn.Width / _grain * k, (_drawn.Height - y) / _grain * k), sampling);
        }
        void Line(int row, int rows, int aside, SKPaint? ink)
        {
            if (row < from) (rows, row) = (rows - from + row, from);
            if (rows > 0) a.Canvas.DrawImage(_light, SKRect.Create(0, row, Columns, rows), SKRect.Create(left + aside * k, top + row * k, Columns * k, rows * k), ChipArt.Nearest, ink);
        }
        // Where the light ends and it begins: one white line, two pale ones.
        for (var row = Math.Max(0, cut); real > 0 && row < Math.Min(Rows, cut + 3); row++) Line(row, 1, 0, row == cut ? White : Pale);

        var beat = (int)tick / 2;
        var lit = Math.Min(Rows, real > 0 ? cut : Rows);
        if (going > 0)
        {
            for (var row = 0; row < lit; row++)
                if (row / (float)Rows + BirthArt.Chance(7, row / 2) * 0.35f >= going * 1.4f)
                    Line(row, 1, (int)((BirthArt.Chance((int)tick, row / 3) - 0.5f) * 9 * going), null);
            return;
        }
        // Five lines at a time, a few of them a step aside.
        static int Aside(int beat, int five) => BirthArt.Chance(beat, five) switch { > 0.93f => 1, < 0.05f => -1, _ => 0 };
        for (var row = 0; row < lit;)
        {
            var (start, aside) = (row, Aside(beat, row / 5));
            while (row < lit && Aside(beat, row / 5) == aside) row = Math.Min(lit, (row / 5 + 1) * 5);
            Line(start, row - start, aside, null);
        }
    }

    /// <summary>Its shape alone, in light laid over what is there.</summary>
    public void Shadow(ChipArt a, float x, float feet, float k, SKColor light)
    {
        using var ink = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(light, SKBlendMode.SrcIn), BlendMode = SKBlendMode.Plus };
        a.Canvas.DrawImage(_light, SKRect.Create(ChipArt.Round(x - Columns * k / 2), ChipArt.Round(feet - Rows * k), Columns * k, Rows * k), ChipArt.Nearest, ink);
    }

    public void Dispose() => _light.Dispose();
}

/// <summary>What a creation is drawn with on every page: the lab's light, and the words of what is being decided.</summary>
internal static class BirthArt
{
    /// <summary>A number from 0 to 1 that is always the same for the same place and moment.</summary>
    public static float Chance(int seed, int place, int more = 0)
    {
        unchecked
        {
            var h = (uint)seed * 374761393u + (uint)place * 668265263u + (uint)more * 2246822519u + 3266489917u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h = (h ^ (h >> 16)) * 2654435761u;
            return ((h ^ (h >> 15)) & 0xFFFFFF) / (float)0x1000000;
        }
    }

    /// <summary>A blue of the default theme, turned to the theme's own hue.</summary>
    public static SKColor Toned(SKColor blue)
    {
        ColorTheme.Current.Rim.ToHsv(out var here, out var strength, out _);
        ColorThemes.Default.Rim.ToHsv(out var usual, out _, out _);
        if (ReferenceEquals(ColorTheme.Current, ColorThemes.Default) || strength < 6) return blue;
        blue.ToHsv(out var h, out var s, out var v);
        return SKColor.FromHsv((h + here - usual + 720) % 360, s, v);
    }

    public static SKColor Edge => Toned(new(214, 228, 250));

    /// <summary>The lab's light over an area: ruled, darker downwards, the Pokémon's shape large in it.</summary>
    public static void Lab(ChipArt a, SKRect area, BirthBody? body, float x, float feet)
    {
        var (bright, deep) = (Toned(new(28, 100, 175)), Toned(new(14, 75, 147)));
        for (var y = MathF.Floor(area.Top); y < area.Bottom; y++)
        {
            var q = 1.12f - 0.34f * y / 330;
            var c = (int)y % 2 != 0 ? bright : deep;
            a.Rect(area.Left, y, area.Right, y + 1, new((byte)Math.Clamp(c.Red * q, 0, 255), (byte)Math.Clamp(c.Green * q, 0, 255), (byte)Math.Clamp(c.Blue * q, 0, 255)));
        }
        body?.Shadow(a, x + 34, feet + 46, 4, Toned(new(15, 26, 38)));
    }

    /// <summary>The line of light that climbs through it.</summary>
    public static void Scan(ChipArt a, SKRect area, float tick)
    {
        var y = 330 - (int)(tick * 4) % 400;
        foreach (var (down, light) in new[] { (0, (byte)60), (2, (byte)34), (4, (byte)16) })
        {
            if (y + down < area.Top || y + down >= area.Bottom) continue;
            using var ink = new SKPaint { Color = new(light, light, light), BlendMode = SKBlendMode.Plus };
            a.Canvas.DrawRect(SKRect.Create(area.Left, y + down, area.Width, 1), ink);
        }
    }

    private static readonly SKColor Refused = new(255, 104, 112);

    /// <summary>What is being decided, and what it comes to.</summary>
    /// <param name="left">Where a line of words begins, for its height.</param>
    public static void Tell(ChipArt a, Birth it, BirthMoment m, float tick, Func<float, float> left, float y, float room)
    {
        if (m.Telling < 0) return;
        var value = it.Values[m.Telling];
        var shade = Toned(new(10, 44, 96));
        var x = ChipArt.Round(left(y));
        SaveDial.Icon(a, value.Icon, x + 9, y + 1, shade, 1);
        SaveDial.Icon(a, value.Icon, x + 8, y, SKColors.White, 1);
        a.Text(value.Name, x + 21, y, Toned(new(190, 224, 250)), shade: shade);
        var ink = m.Refused ? Refused : m.Told ? SKColors.White : Toned(new(120, 226, 250));
        var text = it.ValueAt(m.Telling, m.Told, tick);
        x = ChipArt.Round(left(y + 23));
        if (value.Step.Choice == BirthChoice.Ivs && text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 6 } six)
        {
            // In columns: the numbers turn in place.
            for (var i = 0; i < 6; i++) a.Text(six[i], x + i * 29, y + 23, ink, 20, shade: shade);
            return;
        }
        if (value.Step.Choice == BirthChoice.Moves && ChipArt.Measure(text, 16) > room && text.Split(", ") is { Length: > 2 } many)
        {
            // Two by two, none cut short.
            a.Text(ChipArt.Fit(string.Join(", ", many.Take(2)), room, 16), x, y + 20, ink, 16, shade: shade);
            a.Text(ChipArt.Fit(string.Join(", ", many.Skip(2)), room, 16), ChipArt.Round(left(y + 36)), y + 36, ink, 16, shade: shade);
            return;
        }
        var size = 24f;
        while (size > 12 && ChipArt.Measure(text, size) > room) size -= 4;
        a.Text(ChipArt.Fit(text, room, size), x, y + 23, ink, size, shade: shade);
    }
}

internal static class BirthWords
{
    /// <summary>Why it can't be made, after its name; a sentence of its own stands alone.</summary>
    public static (string Who, string Told, bool Bad) Said(this GenerationRefusal why, string name) =>
        why.Message is { Length: > 0 } m && char.IsUpper(m[0]) ? ("", m, true) : (name, why.Message, true);
}
