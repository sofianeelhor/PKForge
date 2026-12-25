using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The box manager's rename and wallpaper actions (PKHeX SAV_BoxLayout). Names and wallpapers
/// are how the game shows the box, not Pokémon data; they are still save writes, so they go
/// through the restore-point pipeline and Hardcore mode refuses them (EditTrainer, like the
/// other in-save presentation settings).
/// </summary>
public static class BoxLayoutEditor
{
    public const string RenameLabel = "Rename box…";
    public const string WallpaperLabel = "Box wallpaper…";

    private const SaveAction Action = SaveAction.EditTrainer;

    public static async Task<bool> RenameAsync(Grid host, ISaveEngineSession session, BoxBrowserViewModel viewModel, int box)
    {
        if (HardcoreMode.Blocks(Action, out var status))
        {
            viewModel.Status = status;
            return false;
        }
        var current = BoxLayoutService.GetBox(session, box);
        var max = BoxLayoutService.GetNameMaxLength(session);
        var name = await TextPopup.ShowLineAsync(host, $"Rename box {box + 1:00}", "", current.Name, maxLength: max);
        if (string.IsNullOrWhiteSpace(name) || name == current.Name) return false;
        return await WorldEventsMenu.WriteAsync(viewModel, s =>
            $"Box {box + 1:00} is now \"{BoxLayoutService.Rename(s, box, name).Name}\".", Action);
    }

    public static async Task<bool> PickWallpaperAsync(ISaveEngineSession session, BoxBrowserViewModel viewModel, int box,
        Func<string, IReadOnlyList<BoxWallpaperOption>, int, Task<int?>> pick)
    {
        if (HardcoreMode.Blocks(Action, out var status))
        {
            viewModel.Status = status;
            return false;
        }
        var current = BoxLayoutService.GetBox(session, box);
        var picked = await pick(current.Name, BoxLayoutService.GetWallpapers(session), current.Wallpaper ?? 0);
        if (picked is not { } wallpaper || wallpaper == current.Wallpaper) return false;
        return await WorldEventsMenu.WriteAsync(viewModel, s =>
            $"{current.Name}: wallpaper {BoxLayoutService.SetWallpaper(s, box, wallpaper).WallpaperName}.", Action);
    }
}
