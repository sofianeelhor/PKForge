using PKForge.Domain;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    /// <summary>The save's Hall of Fame (<see cref="HallPage"/>); read only in Hardcore mode.</summary>
    private Task ShowHallOfFameAsync(ISaveEngineSession session) =>
        HallPage.ShowAsync(_hostGrid, _viewModel, _sprites, session, OpenGame()?.GameLabel ?? _viewModel.ConnectedName, Guard.Blocks(SaveAction.EditTrainer));
}
