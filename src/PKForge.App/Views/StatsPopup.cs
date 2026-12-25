using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The window that edits one number by hand. A Pokémon's six stats have <see cref="TuneWheel"/>.</summary>
public static class StatsPopup
{
    /// <summary>
    /// One number (an item count, a level, a counter), in the prompts' number box: ▲▼ step it, L/R step
    /// it further, or it is typed. Null on cancel. <paramref name="hint"/> replaces the range under the box
    /// when it says more than the range; <paramref name="art"/> is what is counted (an item), framed beside it.
    /// </summary>
    public static async Task<int?> ShowSingleAsync(Grid host, string title, int current, int max, string? hint = null,
        SKImage? art = null, string? unit = null, int min = 0)
    {
        var typed = await TextPopup.ShowLineAsync(host, title, OnlyRange(hint) ? "" : hint ?? "",
            current.ToString(System.Globalization.CultureInfo.InvariantCulture), confirm: "Set", numeric: true,
            art: Cropped(art), min: min, max: max, unit: unit);
        if (typed is null) return null;
        return long.TryParse(typed.Trim(), out var value) ? (int)Math.Clamp(value, min, max) : null;
    }

    /// <summary>The art without its empty border, so it fills its frame.</summary>
    private static SKImage? Cropped(SKImage? art)
    {
        if (art is null) return null;
        using var bitmap = SKBitmap.FromImage(art);
        if (bitmap is null) return art;
        var bounds = PKForge.Chrome.StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));
        return bounds.Width > 0 && bounds.Height > 0 && (bounds.Width < art.Width || bounds.Height < art.Height)
            ? Kit.SubsetOf(art, bounds) : art;
    }

    /// <summary>A hint like "0 - 99": only the range, which the box already shows.</summary>
    private static bool OnlyRange(string? hint) =>
        hint is null || System.Text.RegularExpressions.Regex.IsMatch(hint.Trim(), @"^[\d,]+\s*(-|to)\s*[\d,]+$");
}
