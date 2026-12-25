using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What a plate that answers the finger is made of: its colour from top to foot, its rim, its words and its picture.</summary>
internal sealed record GiftPlate(SKColor Top, SKColor Foot, SKColor Rim, SKColor Ink, SKColor Tint)
{
    public static readonly GiftPlate Cold = new(new(104, 46, 112), new(58, 22, 70), GiftInk.Pink, GiftInk.White, GiftInk.Pale);
    /// <summary>What is chosen, and a page's main act.</summary>
    public static readonly GiftPlate Lit = new(GiftInk.Cloth, new(236, 222, 240), GiftInk.White, GiftInk.Ink, GiftInk.Ink);
    /// <summary>On the white turn.</summary>
    public static readonly GiftPlate Dark = new(new(78, 30, 86), new(46, 14, 52), GiftInk.Ink, GiftInk.White, GiftInk.Pale);
    public static readonly GiftPlate Red = new(new(150, 44, 56), new(98, 24, 40), new(236, 112, 112), GiftInk.White, GiftInk.Pale);
    /// <summary>It can't be done now.</summary>
    public static readonly GiftPlate Off = new(new(52, 24, 62), new(40, 16, 50), new(112, 92, 124), new(170, 148, 184), new(150, 124, 164));
    /// <summary>The same on the white turn.</summary>
    public static readonly GiftPlate Faint = new(new(232, 222, 236), new(224, 212, 230), new(200, 178, 206), new(150, 124, 160), new(150, 124, 160));

    /// <summary>A plate cut in a turn of the ribbon, in the turn's own dye.</summary>
    public static GiftPlate Of(SKColor dye) => new(GiftInk.Mix(dye, GiftInk.White, 0.06f), GiftInk.Mix(dye, GiftInk.Dark, 0.3f), GiftInk.Mix(dye, GiftInk.White, 0.4f), GiftInk.White, GiftInk.Pale);
}

// What the pages made for the fingers are cut from.
internal sealed partial class GiftCloth
{
    private static readonly Dictionary<(float, float, SKColor, SKColor), SKShader> Falls = [];

    /// <summary>A colour that falls into another in seven steps.</summary>
    private static SKShader Fall(float y0, float y1, SKColor top, SKColor foot)
    {
        if (Falls.TryGetValue((y0, y1, top, foot), out var known)) return known;
        if (Falls.Count > 160)
        {
            foreach (var old in Falls.Values) old.Dispose();
            Falls.Clear();
        }
        const int steps = 7;
        var (colours, places) = (new SKColor[steps * 2], new float[steps * 2]);
        for (var i = 0; i < steps; i++)
        {
            colours[i * 2] = colours[i * 2 + 1] = GiftInk.Mix(top, foot, i / (steps - 1f));
            (places[i * 2], places[i * 2 + 1]) = (i / (float)steps, (i + 1) / (float)steps);
        }
        return Falls[(y0, y1, top, foot)] = SKShader.CreateLinearGradient(new(0, y0), new(0, y1), colours, places, SKShaderTileMode.Clamp);
    }

    /// <summary>A plate whose sides lean as the crossing does, by its sides at half its height.</summary>
    public void Plate(float x0, float x1, float y0, float y1, GiftPlate look)
    {
        if (Pixel) (x0, x1, y0, y1) = (MathF.Round(x0), MathF.Round(x1), MathF.Round(y0), MathF.Round(y1));
        var k = (y1 - y0) * Slope / 2;
        Slab(look, [new(x0 - k, y0), new(x1 - k, y0), new(x1 + k, y1), new(x0 + k, y1)],
            [new(x0 - k + 1.1f, y0 + 1), new(x1 - k - 0.9f, y0 + 1), new(x1 + k - 1.1f, y1 - 1), new(x0 + k + 0.9f, y1 - 1)]);
    }

    /// <summary>A plate of any shape: the outline of its rim, and what the rim goes round.</summary>
    public void Slab(GiftPlate look, SKPoint[] rim, SKPoint[] inside)
    {
        Poly(look.Rim, rim);
        _path.Rewind();
        _path.AddPoly(inside);
        Shaded(_path, Fall(inside[0].Y, inside[^1].Y, look.Top, look.Foot));
    }

    /// <summary>One of the artist's icons, 16 units square whatever its file's size.</summary>
    public void Symbol(string name, float x, float y, SKColor c)
    {
        if (IconOf(name) is { } icon) Picture(icon, SKRect.Create(icon.Width, icon.Height), x, y, icon.Width > 20 ? 0.5f : 1, tint: c);
    }

    /// <summary>A point of the canvas, in the sheet's units.</summary>
    public SKPoint Flat(SKPoint device) => new(device.X / Unit, device.Y / Unit);

    /// <summary>A point of the canvas, on the ribbon.</summary>
    public SKPoint Lean(SKPoint device)
    {
        var at = Flat(device);
        return new(at.X, at.Y - Down + (at.X - Extra) * Slope);
    }
}
