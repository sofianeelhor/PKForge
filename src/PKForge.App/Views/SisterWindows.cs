using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>What the game world keeps for its rare Pokémon: four pages of one subject, side by side on the left wheel when the screen is held by two thumbs.</summary>
internal enum Sister { Roaming, OneTime, Honey, KeyItems }

internal static class SisterWindows
{
    public static readonly (Sister Page, string Name, string Icon)[] All =
        [(Sister.Roaming, "Roaming", "px_move"), (Sister.OneTime, "One-time", "px_refresh"), (Sister.Honey, "Honey", "art_tree"), (Sister.KeyItems, "Key items", "art_tickets")];

    public static bool Has(ISaveEngineSession session, Sister page) => page switch
    {
        Sister.Roaming => RoamerService.IsSupported(session),
        Sister.OneTime => EventResetService.IsSupported(session),
        Sister.Honey => HoneyTreeService.IsSupported(session),
        _ => KeyItemEventService.IsSupported(session),
    };

    /// <summary>One of them, then the one its wheel is turned to, until the player goes back. The save is asked for again each time: a refused write reopens it.</summary>
    public static async Task ShowAsync(Grid host, ISpriteService sprites, Func<ISaveEngineSession?> current, BoxBrowserViewModel viewModel, Sister page)
    {
        Sister? next = page;
        var before = page;
        while (next is { } here && current() is { } session)
        {
            next = here switch
            {
                Sister.Roaming => await RoamerEditor.ShowAsync(host, sprites, session, viewModel),
                Sister.Honey => await HoneyTreeEditor.ShowAsync(host, sprites, session, viewModel),
                Sister.KeyItems => await KeyItemsWindow.ShowAsync(host, session, viewModel),
                _ => await OneTimeAsync(),
            };
            if (here != Sister.OneTime) before = here;

            async Task<Sister?> OneTimeAsync()
            {
                await EventResetEditor.ShowAsync(host, session, viewModel);
                // A list of its own, over the page it was asked from.
                return before == Sister.OneTime ? null : before;
            }
        }
    }
}
