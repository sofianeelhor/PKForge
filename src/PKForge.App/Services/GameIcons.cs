using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Services;

/// <summary>The games' own pictures, small enough for a list's rows and read once.</summary>
public static class GameIcons
{
    private const int Side = 128;
    private static readonly Dictionary<string, SKImage> Made = [];

    /// <summary>A save's picture: the player's own, else its game's; null when there is none.</summary>
    public static async Task<SKImage?> OfAsync(DetectedSave? save) => save is null ? null : await ReadAsync(await GameArt.GetIconAsync(save));

    public static async Task<SKImage?> OfAsync(string? game) => game is null ? null : await ReadAsync(await GameArt.GetIconAsync(game));

    /// <summary>One picture a save, in their order.</summary>
    public static Task<SKImage?[]> OfAllAsync(IEnumerable<DetectedSave?> saves) => Task.WhenAll(saves.Select(OfAsync));

    public static Task<SKImage?[]> OfAllAsync(IEnumerable<string?> games) => Task.WhenAll(games.Select(OfAsync));

    private static async Task<SKImage?> ReadAsync(string? path)
    {
        if (path is null) return null;
        lock (Made)
            if (Made.TryGetValue(path, out var known)) return known;
        var image = await Task.Run(() => Read(path));
        if (image is null) return null;
        lock (Made)
        {
            // Two rows of one game read it at the same time: they share the first.
            if (Made.TryAdd(path, image)) return image;
            image.Dispose();
            return Made[path];
        }
    }

    private static SKImage? Read(string path)
    {
        try
        {
            using var whole = SKBitmap.Decode(path);
            if (whole is null) return null;
            var k = Math.Min(1f, Side / (float)Math.Max(whole.Width, whole.Height));
            if (k >= 1) return SKImage.FromBitmap(whole);
            using var small = whole.Resize(new SKImageInfo(Math.Max(1, (int)(whole.Width * k)), Math.Max(1, (int)(whole.Height * k))),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return small is null ? null : SKImage.FromBitmap(small);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null; // the row does without
        }
    }
}
