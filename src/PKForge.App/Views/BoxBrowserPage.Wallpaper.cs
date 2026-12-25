namespace PKForge.App.Views;

/// <summary>The boxes' wallpapers, as this page and its windows show them.</summary>
public sealed partial class BoxBrowserPage
{
    private static string WallpaperAsset(Domain.ISaveEngineSession session, int box) => BoxWalls.AssetOf(session, box);

    /// <summary>A wallpaper's art, or null while it loads (<paramref name="ready"/> false: what
    /// shows it repaints when it arrives) and when there is none.</summary>
    private DialWall? WallpaperOf(string asset, out bool ready) => BoxWalls.Of(asset, WallArrived, out ready);

    private void WallArrived()
    {
        _canvas.InvalidateSurface();
        DialWindow.WallpaperArrived();
    }
}
