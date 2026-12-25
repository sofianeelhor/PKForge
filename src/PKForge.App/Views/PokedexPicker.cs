using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Picks a species, anywhere in the app: the regions on the disc, their species in tiles, the one
/// under the cursor at the right. Y searches a name, X opens the filters: types (a Pokémon has all
/// the lit ones), category, power and theme.
/// </summary>
internal sealed partial class PokedexPicker : DialWindow
{
    private static readonly string[] Categories =
    [
        "Any", "Legendary", "Mythical", "Ultra Beast", "Paradox", "Pseudo-Legendary", "Starter", "Fossil", "Baby", "Regional Form",
        "Mega-capable", "Gigantamax-capable", "Has Alternate Forms",
    ];
    private static readonly string[] Powers = ["Any", "400+ BST", "500+ BST", "600+ BST", "Physical Attacker", "Special Attacker", "Fast", "Sturdy"];
    private static readonly string[] Themes = ["Any", "Dragons", "Aquatic", "Felines", "Canines", "Birds", "Dinosaurs"];
    private static readonly SpeciesFormFlags Plain = new(false, false, false, false);

    private sealed record Entry(int Id, string Name, IReadOnlyList<int> Types, BaseStats Stats, SpeciesFormFlags Forms)
    {
        public int Total => Stats.Hp + Stats.Atk + Stats.Def + Stats.SpA + Stats.SpD + Stats.Spe;
    }

    private readonly List<Entry> _all;
    private readonly List<DexRegions.Region> _regions;
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private readonly HashSet<int> _types = [];
    private List<Entry> _shown = [];
    private string _query = "";
    private int _category, _power, _theme;
    private bool _filtering;
    private Entry? _picked;

    /// <param name="session">The save whose species are listed; null for every species there is.</param>
    /// <param name="current">The species the cursor starts on.</param>
    public static async Task<PickItem?> ShowAsync(Grid host, IGameDataService data, ISaveEngineSession? session, int? current = null)
    {
        var sprites = IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>();
        var window = new PokedexPicker(host, sprites, await Task.Run(() => Read(data, session)), current);
        await window.Completion;
        return window._picked is { } on ? new PickItem(on.Id, on.Name) : null;
    }

    private static List<Entry> Read(IGameDataService data, ISaveEngineSession? save)
    {
        var read = new List<Entry>(data.SpeciesNames.Count);
        var games = new Dictionary<int, ISaveEngineSession>();
        for (var id = 1; id < data.SpeciesNames.Count; id++)
        {
            if (save is not null && !HaXMode.IsOn && id > save.MaxSpeciesId) break;
            if (data.SpeciesNames[id].Length == 0 || save is not null && !HaXMode.IsOn && !PokemonForms.Has(save, id)) continue;
            if ((save ?? PokemonForms.NewestWith(id, games)) is not { } session) continue;
            read.Add(new(id, data.SpeciesNames[id], session.GetSpeciesTypes(id), session.GetBaseStats(id), id < data.FormFlags.Count ? data.FormFlags[id] : Plain));
        }
        foreach (var game in games.Values) game.Dispose();
        return read;
    }

    private PokedexPicker(Grid host, ISpriteService sprites, List<Entry> all, int? current) : base(host, sprites)
    {
        _all = all;
        _regions = [.. DexRegions.All.Where(r => all.Any(e => e.Id >= r.First && e.Id <= r.Last))];
        _second = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Pokedex);
        if (current is { } id && _regions.FindIndex(r => id >= r.First && id <= r.Last) is >= 0 and var region) _page = region + 1;
        Find(current);
        Open();
        Aimed();
    }

    protected override void Closing()
    {
        _claim?.Release();
        if (_second is not null) _second.PreviewSpecies = null;
    }

    // The first place holds every region: a filter looks through all of them there.
    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("All", ByTouch ? "" : "px_all"), .. _regions.Select(r => (r.Name, ""))];

    private int Filters => _types.Count + (_category > 0 ? 1 : 0) + (_power > 0 ? 1 : 0) + (_theme > 0 ? 1 : 0);

    private bool Passes(Entry e) =>
        _types.All(e.Types.Contains) && MatchesCategory(e, Categories[_category]) && MatchesPower(e, Powers[_power]) && MatchesTheme(e, Themes[_theme])
        && (_query.Length == 0 || e.Name.Contains(_query, StringComparison.CurrentCultureIgnoreCase) || e.Id.ToString() == _query.TrimStart('#', '0'));

    private void Find(int? on = null)
    {
        var region = _page == 0 ? null : _regions[_page - 1];
        _shown = [.. _all.Where(e => (region is null || (e.Id >= region.First && e.Id <= region.Last)) && Passes(e))];
        var at = on is { } id ? Math.Max(0, _shown.FindIndex(e => e.Id == id)) : 0;
        (_row, _cursor, _spot) = (0, $"d{at}", $"d{at}");
    }

    private Entry? Chosen => At("d") is { } i && i < _shown.Count ? _shown[i] : null;

    protected override void Lay()
    {
        if (_filtering) { LayFilters(); return; }
        Many("d", _shown.Count, ByTouch ? 6 : 8, 44, Foot, ByTouch ? 54 : 44, i =>
        {
            var e = _shown[i];
            return (Cell("", EditKind.Tile) with { Look = new SpriteLook(e.Id, 0, false), Value = $"{e.Id:000}" },
                new Stop(() => { _picked = e; Close(true); return Task.CompletedTask; }, e.Name, "", Verb: "Choose"));
        });
        if (_shown.Count == 0) _empty = _query.Length > 0 ? $"No species matches \"{_query}\"." : "No species has all of these.";
        Do(_query.Length > 0 ? $"\"{_query}\"" : "Search a name", "art_search", SearchAsync, "-", "Search");
        Do(Filters == 0 ? "Filters" : $"Filters, {Filters} on", "px_filter", () => { _filtering = true; MenuSounds.Play(MenuSound.Open); (_cursor, _spot) = ("", ""); }, "X");
        if (Filters > 0 || _query.Length > 0) Do("Show them all", "px_clear", Clear, null, "Show all");
    }

    private void LayFilters()
    {
        const float top = 62, tall = 27, gap = 3;
        Add(new("types", EditKind.Caption, Left, Right, 44, 58) { Label = "Types" });
        // A finger needs a wider plate, and a word room around it.
        var across = ByTouch ? 5 : 6;
        var down = ByTouch ? tall + gap : 0;
        var wide = (Right - Left + gap) / across;
        for (var type = 0; type < TypeFacts.Count; type++)
        {
            var id = type;
            var (x, y) = (Left + type % across * wide, top + type / across * (tall + gap));
            Add(new($"t{type}", EditKind.Type, x, x + wide - gap, y, y + tall) { Type = type, Value = ChipArt.TypeName(type), On = _types.Contains(type) },
                new(() => { if (!_types.Remove(id)) _types.Add(id); return Task.CompletedTask; }, ChipArt.TypeName(type), _types.Contains(type) ? "lit." : "has it, alone or with another.", Verb: _types.Contains(type) ? "Put out" : "Light"));
        }
        Choice("category", "px_rarity", "Category", Categories, () => _category, v => _category = v, 164 + down);
        Choice("power", "px_battle", "Power", Powers, () => _power, v => _power = v, 202 + down);
        Choice("theme", "px_filter", "Theme", Themes, () => _theme, v => _theme = v, 240 + down);
        Do("See them", "px_show", () => { _filtering = false; MenuSounds.Closed(this); Find(); }, "X");
        Do("Clear them", "px_clear", Clear, null, "Clear", off: Filters == 0);
    }

    /// <summary>A line whose value turns left and right; A lists them all.</summary>
    private void Choice(string key, string icon, string name, string[] values, Func<int> get, Action<int> set, float y) =>
        Add(new(key, EditKind.Line, Left, Right, y, y + 34) { Icon = icon, Value = name, End = values[get()], On = get() > 0 }, new(async () =>
        {
            if (await PadMenu.ShowAsync(_host, name, null, values) is { } picked && Array.IndexOf(values, picked) is >= 0 and var at) set(at);
        }, name, values[get()] + ".", Change: way => set((get() + way + values.Length) % values.Length)));

    private void Clear()
    {
        var on = Chosen?.Id;
        _types.Clear();
        (_category, _power, _theme, _query) = (0, 0, 0, "");
        if (!_filtering) Find(on);
    }

    private async Task SearchAsync()
    {
        if (await TextPopup.ShowLineAsync(_host, "Search", "Part of the name, or a number", _query, confirm: "Search") is not { } typed) return;
        _query = typed.Trim();
        // A name is looked for in every region.
        if (_query.Length > 0) _page = 0;
        Find();
    }

    protected override void TurnPage(int page)
    {
        _filtering = false;
        _page = (page + Pages.Count) % Pages.Count;
        Find();
        Build();
        Aimed();
    }

    protected override void Aimed()
    {
        if (_filtering) return;
        if (_second is not null) _second.PreviewSpecies = Chosen?.Id;
    }

    protected override EditScene Dress(EditScene scene)
    {
        if (_filtering)
        {
            var found = _all.Count(Passes);
            return scene with { Title = "Filters", Emblem = "px_filter", Name = found == 0 ? "None" : $"{found} species", Note = found == 0 ? "No species has all of these." : "" };
        }
        var on = Chosen;
        return scene with
        {
            Title = _page == 0 ? "Every region" : _regions[_page - 1].Name, Aside = $"{_shown.Count}",
            Look = on is null ? null : new SpriteLook(on.Id, 0, false), Emblem = "art_dex", Types = on?.Types ?? [], Name = on?.Name ?? "Nobody",
            Facts = on is null ? [] : [("Number", $"{on.Id:000}"), ("Base stats", $"{on.Total}")],
        };
    }

    protected override IEnumerable<(string, string)> LastKeys => _filtering ? [("B", "Back")] : [("LR", "Region"), ("B", "Cancel")];

    public override Task<bool> LeaveAsync()
    {
        if (!_filtering) return base.LeaveAsync();
        _filtering = false;
        MenuSounds.Closed(this);
        Find();
        Build();
        Aimed();
        return Task.FromResult(false);
    }

    // ── What a filter lets through ─────────────────────────────────────────

    private static bool MatchesCategory(Entry e, string category) => category switch
    {
        "Legendary" => SpeciesCategories.Legendary.Contains(e.Id),
        "Mythical" => SpeciesCategories.Mythical.Contains(e.Id),
        "Ultra Beast" => SpeciesCategories.UltraBeast.Contains(e.Id),
        "Paradox" => SpeciesCategories.Paradox.Contains(e.Id),
        "Pseudo-Legendary" => SpeciesCategories.PseudoLegendary.Contains(e.Id),
        "Starter" => SpeciesCategories.Starter.Contains(e.Id),
        "Fossil" => SpeciesCategories.Fossil.Contains(e.Id),
        "Baby" => SpeciesCategories.Baby.Contains(e.Id),
        "Regional Form" => e.Forms.Regional,
        "Mega-capable" => e.Forms.Mega,
        "Gigantamax-capable" => SpeciesCategories.GigantamaxCapable.Contains(e.Id),
        "Has Alternate Forms" => e.Forms.HasForms,
        _ => true,
    };

    private static bool MatchesPower(Entry e, string power) => power switch
    {
        "400+ BST" => e.Total >= 400,
        "500+ BST" => e.Total >= 500,
        "600+ BST" => e.Total >= 600,
        "Physical Attacker" => e.Stats.Atk >= 100 && e.Stats.Atk >= e.Stats.SpA + 15,
        "Special Attacker" => e.Stats.SpA >= 100 && e.Stats.SpA >= e.Stats.Atk + 15,
        "Fast" => e.Stats.Spe >= 100,
        "Sturdy" => e.Stats.Hp + e.Stats.Def + e.Stats.SpD >= 280,
        _ => true,
    };

    private static bool MatchesTheme(Entry e, string theme) => theme switch
    {
        "Dragons" => e.Types.Contains(15) || SpeciesCategories.Themes.DragonExtras.Contains(e.Id),
        "Aquatic" => e.Types.Contains(10) || SpeciesCategories.Themes.AquaticExtras.Contains(e.Id),
        "Felines" => SpeciesCategories.Themes.Felines.Contains(e.Id),
        "Canines" => SpeciesCategories.Themes.Canines.Contains(e.Id),
        "Birds" => SpeciesCategories.Themes.Birds.Contains(e.Id),
        "Dinosaurs" => SpeciesCategories.Themes.Dinosaurs.Contains(e.Id),
        _ => true,
    };
}
