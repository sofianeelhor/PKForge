using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The artist's drawings for the small signs in texts (✓ ✗ ● ♂ ♀):
/// a line that starts with one is drawn with the pixel icon, then its words.
/// </summary>
internal static class SymbolArt
{
    private static readonly Dictionary<string, SKImage?> Images = new(StringComparer.Ordinal);

    private static string? NameOf(char sign) => sign switch
    {
        '✓' => "legal",
        '✗' => "illegal",
        '●' => "selected",
        '♂' => "male",
        '♀' => "female",
        _ => null,
    };

    /// <summary>The sign a line starts with, when it has a drawing, and the words after it.</summary>
    public static (char Sign, string Text)? Split(string text) =>
        text.Length > 0 && NameOf(text[0]) is not null && (text.Length == 1 || text[1] == ' ') ? (text[0], text.Length > 2 ? text[2..] : "") : null;

    /// <summary>The square a sign takes beside text of a size: whole pixels, two or three to the art's one.</summary>
    public static float Side(float textSize) => textSize >= 44 ? 48 : 32;

    /// <summary>What a sign takes in a line, the space after it included.</summary>
    public static float Advance(float textSize) => Side(textSize) + 8;

    /// <summary>One sign, tinted, centred on <paramref name="cx"/> and <paramref name="cy"/>.</summary>
    public static bool Draw(SKCanvas c, char sign, float cx, float cy, float side, SKColor color)
    {
        if (NameOf(sign) is not { } name || ImageOf(name) is not { } image) return false;
        var box = PixelFit.Rect(image, SKRect.Create(cx - side / 2, cy - side / 2, side, side));
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
        c.DrawImage(image, box, PixelFit.Sampling(image, box), tint);
        return true;
    }

    private static SKImage? ImageOf(string name)
    {
        if (Images.TryGetValue(name, out var known)) return known;
        SKImage? image = null;
        try
        {
            using var bitmap = SKBitmap.Decode(PksmIcons.GetPng(name, PksmIcons.White));
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException or ArgumentException) { }
        return Images[name] = image;
    }
}
