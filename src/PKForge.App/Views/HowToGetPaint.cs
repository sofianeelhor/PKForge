using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// "How to get" in the living dex's language. At the left, a plate per game (its icon in the dark
/// cap, its generation and how it gives the Pokémon out, the open save's game tagged) or per way
/// (the kind's pixel icon, the place, the levels and the method, a gold star when it is surely shiny);
/// a game or a way that gives nothing sinks into the well. At the right, the card: the Pokémon large
/// on a battle base with its name over the card's edge, what the way under the cursor is, and the
/// counts by generation or by kind. Drawn through the pixel grid, so it follows the Pixel / Smooth setting.
/// </summary>
internal static class HowToGetPaint
{
    private static readonly Dictionary<string, SKImage?> Kinds = new(StringComparer.Ordinal);

    /// <summary>The kind as the player says it.</summary>
    public static string KindTitle(string kind) => kind switch
    {
        "Egg" => "Egg",
        "Wild" => "Wild",
        "Static" => "Gift or fixed",
        "Trade" => "In-game trade",
        "Event" => "Event",
        _ => "Special",
    };

    public static string Roman(int generation) => generation switch
    {
        1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", _ => $"{generation}",
    };

    /// <summary>A kind's 16 px pixel icon (ui/kinds), read once.</summary>
    public static SKImage? KindIcon(string kind)
    {
        var name = kind switch
        {
            "Egg" => "egg",
            "Wild" => "wild",
            "Static" => "static",
            "Trade" => "trade",
            "Event" => "event",
            _ => "special",
        };
        lock (Kinds)
        {
            if (Kinds.TryGetValue(name, out var known)) return known;
        }
        SKImage? image = null;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync($"ui/kinds/{name}.png").GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException) { }
        lock (Kinds) Kinds[name] = image;
        return image;
    }

    // ── The list ───────────────────────────────────────────────────────────

    // ── The card ───────────────────────────────────────────────────────────
}
