using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

/// <summary>One choice: its label, an optional quiet line under it, and a sprite icon or a coloured glyph.</summary>
/// <param name="Mon">The icon is a Pokémon's box icon: drawn bigger, standing on the cap's floor.</param>
public sealed record PadMenuLine(string Label, string? Detail = null, SKImage? Icon = null, string? Glyph = null, SKColor? Accent = null, bool Mon = false,
    // The icon's own name, for a painter that draws it in its own colour.
    string? Name = null,
    // The icon is a game's own picture: a small square, drawn smooth.
    bool Game = false);

public sealed record PadMenuScene(
    string Title,
    string? Message,
    IReadOnlyList<PadMenuLine> Lines,
    int Columns,
    int Cursor,
    int Scroll,
    string Leave,
    // A message longer than the screen is read in pages; this is the one shown.
    int MessagePage = 0)
{
    /// <summary>Starts a line of the message that names the lines under it, as a report's routes do.</summary>
    public const string Heading = "## ";
}

public sealed record PadMenuHits(SKRect Panel, IReadOnlyList<(int Index, SKRect Rect)> Lines, int VisibleRows, SKRect Choose, SKRect Leave,
    int MessagePages = 1, SKRect Message = default);

/// <summary>
/// What the small menus share with the painted panels of this layer: the slanted key cap with
/// its letter. The menus themselves are painted in the app.
/// </summary>
public static class PadMenuPaint
{
    /// <summary>Draws a button's own picture. The pictures are in the app, which sets this.</summary>
    public static Action<SKCanvas, string, SKRect>? KeyArt { get; set; }

    /// <summary>A button and what it does; returns the whole hit area.</summary>
    internal static SKRect Key(SKCanvas c, string key, string text, float x, float mid, SKFont font)
    {
        var cap = SKRect.Create(x, mid - 24f, 48f, 48f);
        KeyArt?.Invoke(c, key, cap);
        var w = font.MeasureFallback(text);
        Text(c, text, cap.Right + 12f, mid, font, T.Value, w + 4f);
        // More room for a finger below the key and before it than its drawing, less above, where the list is.
        // The right edge stays put: the next key is drawn from it.
        return new SKRect(cap.Left - 28f, cap.Top - 10f, cap.Right + 12f + w + 8f, cap.Bottom + 30f);
    }
}
