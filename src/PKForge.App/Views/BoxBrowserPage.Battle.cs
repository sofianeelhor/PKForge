using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Storage tools' Battle group: Team check for the party or a box, and Speed tiers and Common
/// sets for the selected Pokémon. Every write goes through the view model's mutation path,
/// which makes the restore point first.
/// </summary>
public sealed partial class BoxBrowserPage
{
    private Task ShowTeamCheckAsync(ISaveEngineSession session) =>
        TeamCheckScreen.ShowAsync(_hostGrid, _sprites, session, _viewModel.BoxIndex, _viewModel.BoxCount);

    /// <summary>The Pokémon under the cursor for a one-Pokémon battle tool, or null (with the reason shown).</summary>
    private (int Box, int Slot)? BattleTarget(ISaveEngineSession session, string tool)
    {
        var box = _viewModel.BoxIndex;
        var slot = _viewModel.SelectedSlot;
        var shown = _viewModel.LiveSlots.FirstOrDefault(s => s.Box == box && s.Slot == slot);
        if (slot < 0 || shown?.Species is null || session.ReadEntity(box, slot).IsEmpty)
        {
            _viewModel.Status = $"{tool}: select a Pokémon first, then open it again.";
            return null;
        }
        if (shown.IsEgg)
        {
            _viewModel.Status = $"{tool}: an egg has nothing to battle with yet.";
            return null;
        }
        return (box, slot);
    }

    private async Task ShowSpeedTiersAsync(ISaveEngineSession session)
    {
        if (BattleTarget(session, "Speed tiers") is not var (box, slot)) return;
        await SpeedTiersScreen.ShowAsync(_hostGrid, _sprites, session, box, slot, Guard.Allows(SaveAction.EditMon),
            (plan, description) => _viewModel.RunMutationAsync(s => StrategyService.ApplyOutspeed(s, box, slot, plan)
                    ? new GenerationOutcome(true, description + ".")
                    : new GenerationOutcome(false, "Nothing was changed."),
                slot, changeDescription: description, action: SaveAction.EditMon));
        _viewModel.RefreshAllSlots();
        _canvas.InvalidateSurface();
    }

    private async Task ShowBattleSetsAsync(ISaveEngineSession session)
    {
        if (BattleTarget(session, "Common sets") is not var (box, slot)) return;
        await SetsScreen.ShowAsync(_hostGrid, _sprites, session, box, slot,
            Guard.Allows(SaveAction.CreateMon), Guard.Allows(SaveAction.EditMon),
            text => ImportShowdownPreviewedAsync("Make this set", text),
            preview => _viewModel.RunMutationAsync(s => StrategyService.Apply(s, box, slot, preview)
                    ? new GenerationOutcome(true, $"{preview.Set.Title}: {preview.Accepted.Count} change(s) applied.")
                    : new GenerationOutcome(false, "Nothing changed."),
                slot, changeDescription: $"Apply set: {preview.Set.Title}", action: SaveAction.EditMon));
        _viewModel.RefreshAllSlots();
        _canvas.InvalidateSurface();
    }
}
