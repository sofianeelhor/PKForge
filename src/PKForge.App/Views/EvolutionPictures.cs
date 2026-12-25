using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The pictures of what an evolution takes: the ones the app carries, then the player's item pictures.
/// Loaded once; an item none of them has is told by its icon.
/// </summary>
internal static class EvolutionPictures
{
    private static readonly Dictionary<int, (SKImage Image, SKRectI Drawn)?> Made = [];
    private static readonly HashSet<int> Loading = [], Missing = [];

    /// <summary>Nothing has a picture of it.</summary>
    public static bool None(int item, string name)
    {
        lock (Loading) return item <= 0 || Missing.Contains(item) && ChipItems.Of(name, static () => { }) is null;
    }

    /// <param name="item">PKHeX's modern id; 0 for an item only a hack has.</param>
    public static (SKImage Image, SKRectI Drawn)? Of(int item, string name, Action ready)
    {
        if (item <= 0) return null;
        lock (Loading)
        {
            if (Made.TryGetValue(item, out var known)) return known;
            if (Missing.Contains(item)) return ChipItems.Of(name, ready);
            if (!Loading.Add(item)) return null;
        }
        _ = Task.Run(async () =>
        {
            var made = await ReadAsync($"evolution/bitem_{item}.png").ConfigureAwait(false) ?? await ReadAsync($"evolution/aitem_{item}.png").ConfigureAwait(false);
            lock (Loading)
            {
                if (made is null) Missing.Add(item); else Made[item] = made;
                Loading.Remove(item);
            }
            ready();
        });
        return null;
    }

    private static async Task<(SKImage, SKRectI)?> ReadAsync(string path)
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(path).ConfigureAwait(false);
            using var bitmap = SKBitmap.Decode(stream);
            return bitmap is null ? null : (SKImage.FromBitmap(bitmap), ChipArt.Bounds(bitmap));
        }
        catch (Exception error) when (error is IOException or Java.IO.IOException) { return null; }
    }
}
