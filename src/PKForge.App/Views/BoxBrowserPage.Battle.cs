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
    /// <summary>The battle tools, from one to the other as the disc turns.</summary>
    private async Task ShowBattleAsync(ISaveEngineSession session, BattleTool tool)
    {
        var target = BattleTarget(session, tool == BattleTool.Team ? null : tool == BattleTool.Speed ? "Speed tiers" : "Common sets");
        if (tool != BattleTool.Team && target is null) return;
        for (BattleTool? next = tool; next is { } open;)
        {
            var (box, slot) = target ?? (0, 0);
            BattleWindow window = open switch
            {
                BattleTool.Team => new TeamWindow(_hostGrid, _sprites, session, _viewModel.BoxIndex, _viewModel.BoxCount, target is not null),
                BattleTool.Speed => new SpeedWindow(_hostGrid, _sprites, session, box, slot, Guard.Allows(SaveAction.EditMon),
                    (plan, description) => _viewModel.RunMutationAsync(s => StrategyService.ApplyOutspeed(s, box, slot, plan)
                            ? new GenerationOutcome(true, description + ".")
                            : new GenerationOutcome(false, "Nothing was changed."),
                        slot, changeDescription: description, action: SaveAction.EditMon)),
                _ => new SetsWindow(_hostGrid, _sprites, session, box, slot, Guard.Allows(SaveAction.CreateMon), Guard.Allows(SaveAction.EditMon),
                    preview => _viewModel.RunMutationAsync(s => StrategyService.Apply(s, box, slot, preview)
                            ? new GenerationOutcome(true, $"{preview.Set.Title}: {Words.Count(preview.Accepted.Count, "change")} applied.")
                            : new GenerationOutcome(false, "Nothing changed."),
                        slot, changeDescription: $"Apply set: {preview.Set.Title}", action: SaveAction.EditMon)),
            };
            await window.Completion;
            next = window.Next;
            // "Make a new one" runs the Showdown import once the window is gone.
            if (window is SetsWindow { Make: { } text }) await ImportShowdownPreviewedAsync("Make this set", text);
        }
        _viewModel.RefreshAllSlots();
        _canvas.InvalidateSurface();
    }

    /// <summary>The Pokémon under the cursor for a one-Pokémon battle tool, or null (with the reason shown).</summary>
    private (int Box, int Slot)? BattleTarget(ISaveEngineSession session, string? tool)
    {
        var box = _viewModel.BoxIndex;
        var slot = _viewModel.SelectedSlot;
        var shown = _viewModel.LiveSlots.FirstOrDefault(s => s.Box == box && s.Slot == slot);
        if (slot < 0 || shown?.Species is null || session.ReadEntity(box, slot).IsEmpty)
        {
            if (tool is not null) _viewModel.Status = $"{tool}: select a Pokémon first, then open it again.";
            return null;
        }
        if (shown.IsEgg)
        {
            if (tool is not null) _viewModel.Status = $"{tool}: an egg has nothing to battle with yet.";
            return null;
        }
        return (box, slot);
    }
}
