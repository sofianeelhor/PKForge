using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Picks one of a species' forms, seen rather than read: every form on offer in tiles, the one
/// under the cursor at the right with its types and what it is good at.
/// </summary>
internal sealed class FormWindow : DialWindow
{
    /// <summary>A form on offer, and the game to read it in.</summary>
    internal sealed record Tile(CreatableForm Form, Func<ISaveEngineSession> Session);

    private readonly IReadOnlyList<Tile> _forms;
    private readonly int _species;
    private readonly string _name;
    private readonly SpeciesCard?[] _cards;
    private int? _picked;

    /// <summary>The form's number, or null when the player backed out. A species with one form is not asked about.</summary>
    /// <param name="current">The form the cursor starts on.</param>
    public static async Task<int?> ShowAsync(Grid host, ISaveEngineSession session, int species, string name, int current = 0)
    {
        var forms = PokemonForms.Offered(session, species);
        if (forms.Count <= 1) return forms.Count == 1 ? forms[0].Form : 0;
        List<Tile> tiles = [.. forms.Select(f => new Tile(new(f.Form, f.Name, f.Form), () => session))];
        return await PickAsync(host, species, name, tiles, Math.Max(0, forms.ToList().FindIndex(f => f.Form == current))) is { } at ? forms[at].Form : null;
    }

    /// <summary>The place in <paramref name="tiles"/> of the one picked, or null when the player backed out.</summary>
    internal static async Task<int?> PickAsync(Grid host, int species, string name, IReadOnlyList<Tile> tiles, int current = 0)
    {
        if (tiles.Count <= 1) return 0;
        var window = new FormWindow(host, IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>(), species, name, tiles, current);
        await window.Completion;
        return window._picked;
    }

    internal static SpriteLook LookOf(ISaveEngineSession session, int species, CreatableForm form, bool shiny = false)
    {
        var look = PokemonForms.Look(session, species, form.Form, shiny);
        return form.Gigantamax ? look with { Traits = look.Traits with { Gigantamax = true } } : look;
    }

    private FormWindow(Grid host, ISpriteService sprites, int species, string name, IReadOnlyList<Tile> forms, int current) : base(host, sprites)
    {
        (_species, _name, _forms, _cards) = (species, name, forms, new SpeciesCard?[forms.Count]);
        _cursor = _spot = $"f{Math.Clamp(current, 0, forms.Count - 1)}";
        Open();
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Forms", "px_all")];

    private int? Chosen => At("f") is { } i && i < _forms.Count ? i : null;

    private SpeciesCard? CardOf(int i) => _cards[i] ??= InfoPickers.Info?.GetSpeciesCard(_forms[i].Session(), _species, _forms[i].Form.Form);

    protected override void Lay()
    {
        // Few forms get large pictures; the 28 Unown still take one page.
        var (columns, tall) = _forms.Count <= 9 ? (3, 79f) : _forms.Count <= 16 ? (4, 60f) : _forms.Any(f => f.Form.Name.Length > 3) ? (4, 46f) : (6, 46f);
        Many("f", _forms.Count, columns, 44, Foot, tall, i => (
            Cell("", EditKind.Form) with { Value = _forms[i].Form.Name, Look = LookOf(_forms[i].Session(), _species, _forms[i].Form) },
            new Stop(() => { _picked = i; Close(true); return Task.CompletedTask; }, _forms[i].Form.Name, _forms[i].Form.Note, Verb: "Choose")));
    }

    protected override EditScene Dress(EditScene scene)
    {
        if (Chosen is not { } i) return scene with { Title = _name };
        var facts = new List<(string, string)>();
        if (CardOf(i) is { BaseStats: var s } card)
            facts.AddRange([("HP", $"{s.Hp}"), ("Attack", $"{s.Atk}"), ("Defense", $"{s.Def}"), ("Sp. Atk", $"{s.SpA}"), ("Sp. Def", $"{s.SpD}"), ("Speed", $"{s.Spe}"), ("Total", $"{card.Total}")]);
        return scene with
        {
            Title = _name, Aside = $"{_forms.Count}", Look = LookOf(_forms[i].Session(), _species, _forms[i].Form), Name = _forms[i].Form.Name,
            Types = CardOf(i)?.Types ?? _forms[i].Session().GetSpeciesTypes(_species), Facts = facts,
        };
    }

    protected override IEnumerable<(string, string)> LastKeys => [("B", "Back")];
}
