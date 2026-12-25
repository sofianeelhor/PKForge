using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

/// <summary>
/// The trainer card, as the games print one: a card with its banner, the trainer's lines on
/// alternating bands at the left (name, ID, money, play time, every currency the game keeps),
/// and the trainer's name large with the badge case at the right. The line under the cursor says
/// at the bottom what A does to it.
/// </summary>
public static class TrainerCardPaint
{
    /// <summary>The art key of a badge, from the region and name the engine reports.</summary>
    public static string BadgeKey(string region, string name) => BadgeArt.KeyOf(region, name);

    /// <summary>The card's fine horizontal ruling, like the printed cards in the games.</summary>
    internal static void Stripes(SKCanvas c, SKRect area)
    {
        using var stripe = new SKPaint { Color = T.Rim.WithAlpha(22) };
        for (var y = area.Top; y < area.Bottom; y += 16f)
            c.DrawRectPx(new SKRect(area.Left, y, area.Right, MathF.Min(area.Bottom, y + 8f)), stripe);
    }
}
