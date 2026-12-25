using PKForge.App.Services;

namespace PKForge.App.Views;

public sealed partial class CollectionDexPage
{
    private protected override DexTouch Touching(DexPageScene scene)
    {
        var tally = Tally(_scope);
        // Of the kind that counts, what is found or missing while something is looked for.
        string Of(bool shiny) => shiny == _shinyDex && Found is not null ? $"{_found} {(_query.Length > 0 ? "found" : "missing")}" : $"{(shiny ? tally.Shiny : tally.Owned)} of {tally.Total}";
        List<SlantTool> tools =
        [
            new("Autopilot", "gi_shuffle", () => Press(PadButton.Start)),
            new(_query.Length > 0 ? $"\"{_query}\"" : "Search", "art_search", () => { ShowChoices(null); _ = SearchAsync(); }, _query.Length > 0 ? TouchLook.Lit : TouchLook.Cold),
            new("National", "art_dex", () => Press(PadButton.X)),
            new("Show", "px_filter", () => ShowChoices(Choosing ? null : Choices()), Choosing || _missingOnly || _formsDex || _thisGame ? TouchLook.Lit : TouchLook.Cold),
        ];
        if (_query.Length > 0) tools.Add(new("Clear", "px_clear", () => { _query = ""; Count(); Repaint(); }));
        return new DexTouch(tools, (Of(false), Of(true), _shinyDex, shines => { if (shines == _shinyDex) return; var species = Here?.Species ?? 1; _shinyDex = shines; Fill(); GoToSpecies(species); }));
    }
}
