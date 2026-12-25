using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The boxes' wallpapers, loaded once from the bundled art, for every page that shows a box. UI thread only.</summary>
internal static class BoxWalls
{
    // A few dozen at most. One object to a wallpaper, so a layer that shows it knows it has not changed; null: there is none.
    private static readonly Dictionary<string, DialWall?> Made = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<Action>> Waiting = new(StringComparer.Ordinal);

    /// <summary>The wallpaper a box shows: its own, or one of Emerald's where the game has none to tell.</summary>
    public static string Asset(int box, string? own) => own ?? $"box_wp{box % 16 + 1:00}e";

    /// <summary>The wallpaper a save's box wears.</summary>
    public static string AssetOf(ISaveEngineSession session, int box)
    {
        string? own = null;
        try
        {
            if (BoxLayoutService.SupportsWallpapers(session)) own = BoxLayoutService.GetBox(session, box).WallpaperAsset;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }
        return Asset(box, own);
    }

    /// <param name="ready">Called once it is in, when it still loads now.</param>
    /// <param name="known">False while it loads.</param>
    public static DialWall? Of(string asset, Action ready, out bool known)
    {
        known = Made.TryGetValue(asset, out var wall);
        if (known) return wall;
        if (Waiting.TryGetValue(asset, out var waiting))
        {
            if (!waiting.Contains(ready)) waiting.Add(ready);
            return null;
        }
        Waiting[asset] = [ready];
        _ = LoadAsync(asset);
        return null;
    }

    private static async Task LoadAsync(string asset)
    {
        DialWall? wall = null;
        try
        {
            wall = await Task.Run(async () =>
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync($"wallpapers/{asset}.png");
                using var bitmap = SKBitmap.Decode(stream);
                return bitmap is null ? null : new DialWall(SKImage.FromBitmap(bitmap), StoragePaint.AverageColor(bitmap));
            });
        }
        catch (Exception error) when (error is IOException or FileNotFoundException) { }
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Made[asset] = wall;
            if (!Waiting.Remove(asset, out var waiting)) return;
            foreach (var ready in waiting) ready();
        });
    }
}
