using System.Reflection;
using System.Text.Json;
using PKHeX.Core;
using PKForge.Engine.RadicalRed;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// Boundless Black 2's tables, read from the v1.0.9 ROM by tools/BoundlessTables/generate.py
/// (see Data/README.md). Species ids are the game's internal ones: 1-649 are national, the
/// hack's 376 newer species are 710-1085 in its own dex order. Forms are the ROM's own
/// form numbers ("species-form" keys), each tied to the PKHeX form it is. Moves keep the
/// national ids; items keep them up to 638 (Black 2's), the rest map by name.
/// </summary>
internal sealed class BoundlessBlack2Data
{
    public static BoundlessBlack2Data Instance { get; } = new();

    private sealed record SpeciesEntry(string Name, int NatDex, int[] Base, int Growth, int[] Types, int Gender, int[] Abilities, int Forms, string? Rom);
    private sealed record FormEntry(string? Name, string Pk, int[] Base, int[] Types, int[] Abilities);
    private sealed record MoveEntry(string Name, int Pp);
    private sealed record ItemEntry(string Name, string Pocket, int National);
    private sealed record AbilityEntry(string Name, int National);

    private readonly Dictionary<int, SpeciesEntry> _species;
    private readonly Dictionary<string, FormEntry> _forms;
    private readonly Dictionary<int, MoveEntry> _moves;
    private readonly Dictionary<int, ItemEntry> _items;
    private readonly Dictionary<int, AbilityEntry> _abilities;
    private readonly Dictionary<int, int> _speciesOfNational;
    private readonly Dictionary<int, int> _abilityOfNational;
    private readonly Dictionary<int, int> _itemOfNational;
    private readonly Dictionary<string, int[][]> _evolutions;
    private readonly Dictionary<string, int[]> _learnsets;
    private readonly Dictionary<int, int[]> _eggMoves;
    private readonly Dictionary<int, int[]> _breeding;
    private readonly Dictionary<(int Species, int Form), (int Species, int Form)> _parents;

    private BoundlessBlack2Data()
    {
        _species = Load<int, SpeciesEntry>("species.json");
        _forms = Load<string, FormEntry>("forms.json");
        _moves = Load<int, MoveEntry>("moves.json");
        _items = Load<int, ItemEntry>("items.json");
        _abilities = Load<int, AbilityEntry>("abilities.json");
        _evolutions = Load<string, int[][]>("evolutions.json");
        _learnsets = Load<string, int[]>("learnsets.json");
        _eggMoves = Load<int, int[]>("eggmoves.json");
        _breeding = Load<int, int[]>("breeding.json");
        _speciesOfNational = _species.ToDictionary(pair => pair.Value.NatDex, pair => pair.Key);
        _abilityOfNational = Inverse(_abilities.Select(pair => (pair.Key, pair.Value.National)));
        _itemOfNational = Inverse(_items.Select(pair => (pair.Key, pair.Value.National)));
        MaxItem = _items.Keys.Max();
        _parents = Parents();
    }

    /// <summary>
    /// What each species and form evolves from. A form the evolution chooses (Lycanroc's time of day,
    /// Toxtricity's nature, a Hisuian form) comes from the plain form of the one before; a form the line
    /// keeps (Alolan Graveler) from the same form. Lists are read in key order, so a plain form wins.
    /// </summary>
    private Dictionary<(int, int), (int, int)> Parents()
    {
        var parents = new Dictionary<(int, int), (int, int)>();
        foreach (var (key, ways) in _evolutions.Select(pair => (Key: Split(pair.Key), Ways: pair.Value)).OrderBy(entry => entry.Key))
        {
            var (species, form) = key;
            // The plain list also stands for every form without a record of its own.
            var sources = form != 0 ? [form]
                : Enumerable.Range(0, FormCount(species)).Where(f => f == 0 || !_evolutions.ContainsKey($"{species}-{f}"));
            foreach (var source in sources)
            foreach (var way in ways)
            {
                var chosen = way[3] >= 0;
                var target = (way[2], chosen ? way[3] : source < FormCount(way[2]) ? source : 0);
                parents.TryAdd(target, (species, chosen ? 0 : source));
            }
        }
        return parents;

        static (int, int) Split(string key) => key.Split('-') is [var species, var form] ? (int.Parse(species), int.Parse(form)) : (int.Parse(key), 0);
    }

    private static Dictionary<TKey, T> Load<TKey, T>(string file) where TKey : notnull
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"boundlessblack2.{file}")
                           ?? throw new InvalidOperationException($"Missing boundlessblack2.{file}.");
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<Dictionary<TKey, T>>(stream, options)
               ?? throw new InvalidOperationException($"boundlessblack2.{file} is empty.");
    }

    /// <summary>Hack id by national id; the lowest hack id wins where two share one.</summary>
    private static Dictionary<int, int> Inverse(IEnumerable<(int Id, int National)> pairs)
    {
        var inverse = new Dictionary<int, int>();
        foreach (var (id, national) in pairs.OrderBy(pair => pair.Id))
            if (national > 0)
                inverse.TryAdd(national, id);
        return inverse;
    }

    // ── Species and forms ──

    public IEnumerable<int> SpeciesIds => _species.Keys.Order();

    public bool IsKnownSpecies(int species) => _species.ContainsKey(species);

    public int NationalIdOf(int species) => _species.TryGetValue(species, out var entry) ? entry.NatDex : 0;

    public int SpeciesFromNational(int national) => _speciesOfNational.GetValueOrDefault(national);

    public string SpeciesName(int species) =>
        _species.TryGetValue(species, out var entry) ? entry.Name : $"Species {species}";

    /// <summary>The name the game itself writes into a Pokémon's nickname field: its own spelling, at
    /// most 10 characters ("Corvknight").</summary>
    public string GameName(int species) =>
        _species.TryGetValue(species, out var entry) ? entry.Rom ?? entry.Name : string.Empty;

    /// <summary>How many forms the game gives the species (1 for one with none).</summary>
    public int FormCount(int species) =>
        _species.TryGetValue(species, out var entry) ? Math.Max(entry.Forms, 1) : 1;

    private FormEntry? Form(int species, int form) => _forms.GetValueOrDefault($"{species}-{form}");

    /// <summary>The game's own name for a form ("Alolan Form"); empty for battle forms and form 0.</summary>
    public string FormName(int species, int form) => Form(species, form)?.Name ?? string.Empty;

    /// <summary>
    /// The PKHeX form behind a game form. "#n" is PKHeX form n itself, "#ng" form n as a
    /// Gigantamax and "Gmax" form 0 as one; anything else is a PKHeX form name.
    /// </summary>
    public (int Form, Domain.SpriteTraits Traits) FormOf(int species, int form)
    {
        if (Form(species, form) is not { } entry) return (form == 0 ? 0 : -1, default);
        if (entry.Pk == "Gmax") return (0, new Domain.SpriteTraits(Gigantamax: true));
        if (entry.Pk.StartsWith('#'))
        {
            var number = entry.Pk[1..];
            return (int.Parse(number.TrimEnd('g')), new Domain.SpriteTraits(Gigantamax: number.EndsWith('g')));
        }
        var national = NationalIdOf(species);
        var found = RomhackForms.Resolve(national, $"{GameInfo.GetStrings("en").specieslist[national]}-{entry.Pk}");
        return found == (0, default) ? (-1, default) : found;
    }

    /// <summary>The game form that is a PKHeX form of the species (never a Gigantamax one), or -1.</summary>
    public int GameForm(int species, int pkhexForm)
    {
        for (var form = 0; form < FormCount(species); form++)
            if (FormOf(species, form) is var (found, traits) && found == pkhexForm && !traits.Gigantamax)
                return form;
        return -1;
    }

    /// <summary>One way to evolve in the hack: the game's method and parameter, and the species and form
    /// it becomes (form -1: the form it has, when the new species has it).</summary>
    public readonly record struct Evolution(int Method, int Parameter, int Species, int Form);

    /// <summary>How the species in that form evolves, in the game's order. A form with a record of its
    /// own has its own list (empty for a costume Pikachu); any other evolves as its species does.</summary>
    public IReadOnlyList<Evolution> Evolutions(int species, int form) =>
        (form != 0 && _evolutions.TryGetValue($"{species}-{form}", out var ways)) || _evolutions.TryGetValue($"{species}", out ways)
            ? [.. ways.Select(way => new Evolution(way[0], way[1], way[2], way[3]))]
            : [];

    /// <summary>The species and form an egg of this line hatches as: back through what each evolves from.
    /// A form no evolution reaches (Alolan Raichu, a Vivillon pattern) goes back as its plain form.</summary>
    public (int Species, int Form) BaseOf(int species, int form)
    {
        var current = (species, form);
        for (var step = 0; step < 8; step++)
        {
            if (!_parents.TryGetValue(current, out var parent) && !(current.form != 0 && _parents.TryGetValue((current.species, 0), out parent)))
                break;
            current = parent;
        }
        return current;
    }

    /// <summary>The level-up moves in the game's order, as (move, level); level 0 is learned on evolving
    /// into it. A form with a list of its own has it, any other its species'.</summary>
    public IReadOnlyList<(int Move, int Level)> LevelUpMoves(int species, int form)
    {
        if (!(form != 0 && _learnsets.TryGetValue($"{species}-{form}", out var pairs)) && !_learnsets.TryGetValue($"{species}", out pairs))
            return [];
        return [.. Enumerable.Range(0, pairs.Length / 2).Select(i => (pairs[2 * i], pairs[2 * i + 1]))];
    }

    public IReadOnlyList<int> EggMoves(int species) => _eggMoves.GetValueOrDefault(species) ?? [];

    /// <summary>Egg cycles a fresh egg of the species starts with.</summary>
    public int HatchCycles(int species) => _breeding.TryGetValue(species, out var entry) ? entry[0] : 0;

    public int[] BaseStats(int species, int form = 0) =>
        Form(species, form)?.Base ?? (_species.TryGetValue(species, out var entry) ? entry.Base : [1, 1, 1, 1, 1, 1]);

    public IReadOnlyList<int> Types(int species, int form = 0) =>
        Form(species, form)?.Types ?? (_species.TryGetValue(species, out var entry) ? entry.Types : [0]);

    /// <summary>The game's ability ids (see <see cref="AbilityToNational"/>).</summary>
    public int[] Abilities(int species, int form = 0) =>
        Form(species, form)?.Abilities ?? (_species.TryGetValue(species, out var entry) ? entry.Abilities : [0, 0, 0]);

    public int GenderRatio(int species) => _species.TryGetValue(species, out var entry) ? entry.Gender : 255;

    public int GrowthRate(int species) => _species.TryGetValue(species, out var entry) ? entry.Growth : 0;

    // ── Moves, items, abilities ──

    public bool IsKnownMove(int move) => move == 0 || _moves.ContainsKey(move);

    /// <summary>The game's spelling (Black 2's: "Faint Attack"); the ids are PKHeX's.</summary>
    public string MoveName(int move) => _moves.TryGetValue(move, out var entry) ? entry.Name : $"Move {move}";

    public int MoveBasePp(int move) => _moves.TryGetValue(move, out var entry) ? entry.Pp : 0;

    public bool IsKnownItem(int item) => item == 0 || _items.ContainsKey(item);

    /// <summary>The highest item id the game has.</summary>
    public int MaxItem { get; }

    public string ItemName(int item) =>
        item <= 0 ? string.Empty : _items.TryGetValue(item, out var entry) ? entry.Name : $"Item {item}";

    public string ItemPocket(int item) => _items.TryGetValue(item, out var entry) ? entry.Pocket : string.Empty;

    /// <summary>The PKHeX item, or 0 for the hack's own (the "…ite G" stones, the DexNav).</summary>
    public int ItemToNational(int item) => _items.TryGetValue(item, out var entry) ? entry.National : 0;

    public int ItemFromNational(int national) => _itemOfNational.GetValueOrDefault(national);

    public string AbilityName(int ability) =>
        _abilities.TryGetValue(ability, out var entry) ? entry.Name : $"Ability {ability}";

    /// <summary>The PKHeX ability, or 0 for the hack's own (Piercing Drill, Canopy…).</summary>
    public int AbilityToNational(int ability) => _abilities.TryGetValue(ability, out var entry) ? entry.National : 0;

    public int AbilityFromNational(int national) => _abilityOfNational.GetValueOrDefault(national);
}
