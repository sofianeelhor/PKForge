using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The step-by-step "create a Pokémon" flow:
/// 1. WHO - searchable species picker with sprites, then its form, battle looks included.
/// 2. HOW - the features form (level, shiny, nature, ability, ball, moves), everything optional.
/// 3. The legalizer does the rest offline; the result lands in the slot, legal.
/// </summary>
public static class GenerateWizard
{
    /// <summary>A game this Pokémon can be made in, and its form there.</summary>
    internal sealed record Place(string Game, CreatableForm Form, Func<ISaveEngineSession> Open, string? Art = null);

    // The game picked last in the Bank: the next one is made there too when it can be.
    private static string? _lastGame;

    /// <summary>Makes what the window asks for; gives why when it can't be. The window stays under it, held.</summary>
    internal delegate Task<GenerationRefusal?> Maker(CreateWindow window, GenerationRequest request, ISaveEngineSession session);

    /// <summary>Has a window's request made; when it can't be, the window comes back with every choice. True when it is over.</summary>
    private static async Task<bool> MadeAsync(CreateWindow window, Func<ISaveEngineSession> session, Maker make)
    {
        while (window.Request is { } request)
        {
            GenerationRefusal? why;
            try { why = await make(window, request, session()); }
            catch
            {
                window.LetGo();
                throw;
            }
            // Made, or its page was left meanwhile.
            if (why is null || !window.OnTop) { window.LetGo(); return true; }
            window.Resume();
            await window.Completion;
            if (window.Another || window.Elsewhere is not null) return false;
        }
        return true;
    }

    /// <summary>Runs the flow for an open save until <paramref name="make"/> has made one, or the user backs out.</summary>
    /// <param name="session">The save as it is open now: one that could not be made has it read again.</param>
    internal static async Task RunAsync(Grid host, IGameDataService data, Func<ISaveEngineSession> session, Maker make)
    {
        int? last = null;
        while (true)
        {
            // Step 1 - the Pokémon, picked in the floating Pokédex.
            var species = await PokedexPicker.ShowAsync(host, data, session(), last);
            if (species is null) return;
            last = species.Id;
            var forms = PokemonForms.Creatable(session(), species.Id);
            var form = new CreatableForm(0, "Standard", 0);
            if (forms.Count > 0)
            {
                if (await FormWindow.PickAsync(host, species.Id, species.Name, [.. forms.Select(f => new FormWindow.Tile(f, session))]) is not { } at) continue;
                form = forms[at];
            }

            // Step 2 - the features.
            var window = new CreateWindow(host, IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>(), data, species, [new("", form, session)], 0);
            await window.Completion;
            if (!window.Another && await MadeAsync(window, session, make)) return;
        }
    }

    /// <summary>The same for the Bank, which no game limits: every species, every form it has in any game, then
    /// the game to make it in. The session <paramref name="make"/> is given is the one the request is for.</summary>
    internal static async Task RunForBankAsync(Grid host, IGameDataService data, ISaveEngineSession? open, Maker make)
    {
        if (!PokemonForms.CanMakeFor(open)) open = null;
        var opened = new Dictionary<int, ISaveEngineSession>();
        ISaveEngineSession Session(PokemonForms.FormSource source) => opened.TryGetValue(source.Version, out var known) ? known : opened[source.Version] = source.Open();
        int? last = null;
        while (true)
        {
            var species = await PokedexPicker.ShowAsync(host, data, null, last);
            if (species is null) return;
            last = species.Id;
            var forms = await Task.Run(() => PokemonForms.AcrossGames(species.Id));
            if (forms.Count == 0) continue;
            if (await FormWindow.PickAsync(host, species.Id, species.Name, [.. forms.Select(s => new FormWindow.Tile(s[0].Form, () => Session(s[0])))]) is not { } at) continue;

            var places = forms[at].Select(s => new Place(s.Game, s.Form, () => Session(s), s.Game == "Let's Go" ? "Let's Go Pikachu" : s.Game)).ToList();
            // The save that is open comes first: made there, it carries that save's trainer.
            if (open is not null && PokemonForms.Creatable(open, species.Id).FirstOrDefault(f => f.Name == forms[at][0].Form.Name) is { } here)
                places.Insert(0, new("The open save", here, () => open, BoxBrowserPage.OpenGame()?.ArtLabel));
            var place = Math.Max(0, places.FindIndex(p => p.Game == _lastGame));
            CreateWindow? before = null;
            while (true)
            {
                var window = new CreateWindow(host, IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>(), data, species, places, place, before);
                await window.Completion;
                if (!window.Another && window.Elsewhere is null && await MadeAsync(window, places[place].Open, make)) return;
                if (window.Elsewhere is { } other)
                {
                    (place, before, _lastGame) = (other, window, places[other].Game);
                    continue;
                }
                break;
            }
        }
    }
}
