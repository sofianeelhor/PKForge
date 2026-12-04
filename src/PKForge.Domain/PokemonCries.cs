namespace PKForge.Domain;

/// <summary>Which cries play: the save's own era (<see cref="Auto"/>), or always one set.</summary>
public enum CryStyle { Auto, Latest, Legacy }

/// <summary>
/// One cry file of the PokeAPI/cries set: a PokeAPI pokemon id (species 1-1025, forms 10001+)
/// in its <c>latest</c> (games from X/Y on) or <c>legacy</c> (the games before) folder.
/// </summary>
public sealed record CryFile(int ApiId, bool Legacy)
{
    public string Folder => Legacy ? "legacy" : "latest";

    /// <summary>Where it is downloaded from.</summary>
    public Uri Url => new($"{PokemonCries.RemoteRoot}{Folder}/{ApiId}.ogg");

    /// <summary>Its path in the on-device cache, e.g. "latest/25.ogg".</summary>
    public string CachePath => $"{Folder}/{ApiId}.ogg";
}

/// <summary>A cached cry file as the cache sees it, for <see cref="PokemonCries.Evictions"/>.</summary>
public readonly record struct CachedCry(string Path, long Bytes, DateTime LastUsedUtc);

/// <summary>
/// Pokémon cries from PokeAPI/cries (https://github.com/PokeAPI/cries; CC0 for the repository,
/// the sounds themselves are © The Pokémon Company), fetched one file at a time when first heard
/// and kept in a small cache. Which file: the PokeAPI id of the exact form when it has a cry of
/// its own (Mega, regional, Gigantamax...), else the species' cry; the legacy set for the saves of
/// games that used those cries (Generations 1 to 5), the latest elsewhere.
/// </summary>
public static class PokemonCries
{
    public const string RemoteRoot = "https://raw.githubusercontent.com/PokeAPI/cries/main/cries/pokemon/";

    // What the set holds (checked against the repository tree): latest 1-1025 and 10001-10326,
    // legacy 1-649 and 10001-10024.
    public const int LatestSpecies = 1025, LatestLastForm = 10326, LegacySpecies = 649, LegacyLastForm = 10024;
    private const int FirstForm = 10001;

    /// <summary>The newest generation whose games still used the legacy cries (Black 2 / White 2).</summary>
    public const int LastLegacyGeneration = 5;

    /// <summary>How much the cache keeps before the least recently heard cries go (a cry is 5-20 KB).</summary>
    public const long CacheBytes = 8L * 1024 * 1024;

    /// <summary>Rough size of every cry of one set, shown before "download all".</summary>
    public static string SizeHint(bool legacy) => legacy ? "~6 MB" : "~23 MB";

    /// <summary>Whether the set has a file for a PokeAPI id.</summary>
    public static bool Exists(int apiId, bool legacy) =>
        apiId is >= 1 && (apiId <= (legacy ? LegacySpecies : LatestSpecies) || (apiId >= FirstForm && apiId <= (legacy ? LegacyLastForm : LatestLastForm)));

    /// <summary>Whether a save of this generation hears the legacy cries.</summary>
    public static bool UsesLegacy(CryStyle style, int generation) => style switch
    {
        CryStyle.Legacy => true,
        CryStyle.Latest => false,
        _ => generation is >= 1 and <= LastLegacyGeneration,
    };

    /// <summary>
    /// The PokeAPI id of a species and form: the form's own id where PokeAPI has one (from the
    /// sprite-form table, whose HOME / Showdown stems are PokeAPI pokemon ids), else the species.
    /// </summary>
    public static int ApiId(int species, int form, bool gigantamax = false)
    {
        var entries = SpriteCatalog.Entries;
        if (gigantamax && entries.TryGetValue($"{species}-{form}g", out var g) && Numeric(g) is { } gmax) return gmax;
        if (form > 0 && entries.TryGetValue($"{species}-{form}", out var e) && Numeric(e) is { } id) return id;
        return species;

        static int? Numeric(SpriteCatalog.RemoteEntry entry) =>
            int.TryParse(entry.ShowdownStem, out var s) && s > 0 ? s
            : int.TryParse(entry.HomeStem, out var h) && h > 0 ? h : null;
    }

    /// <summary>
    /// The cry to play for a Pokémon, or null when there is none (no species, an egg, a ROM hack's
    /// own creature). <paramref name="generation"/> is the save's (0 when there is no save).
    /// A form with no cry of its own in the wanted set uses its species' cry there; a species the
    /// legacy set does not have (Generation 6 on) uses the latest one.
    /// </summary>
    public static CryFile? Resolve(int species, int form, int generation, CryStyle style, bool gigantamax = false, bool egg = false)
    {
        if (egg || species is < 1 or > LatestSpecies) return null;
        var id = ApiId(species, form, gigantamax);
        if (UsesLegacy(style, generation))
        {
            if (Exists(id, legacy: true)) return new CryFile(id, true);
            if (Exists(species, legacy: true)) return new CryFile(species, true);
        }
        return new CryFile(Exists(id, legacy: false) ? id : species, false);
    }

    /// <summary>Every file of one set, for "download all".</summary>
    public static IEnumerable<CryFile> All(bool legacy)
    {
        for (var id = 1; id <= (legacy ? LegacySpecies : LatestSpecies); id++) yield return new CryFile(id, legacy);
        for (var id = FirstForm; id <= (legacy ? LegacyLastForm : LatestLastForm); id++) yield return new CryFile(id, legacy);
    }

    /// <summary>
    /// The files to delete so the cache holds at most <paramref name="capBytes"/>: the least
    /// recently heard first. Kept files (a set the player downloaded whole) never go.
    /// </summary>
    public static IReadOnlyList<string> Evictions(IEnumerable<CachedCry> files, long capBytes, Func<string, bool>? kept = null)
    {
        var list = files.Where(f => kept?.Invoke(f.Path) != true).OrderBy(f => f.LastUsedUtc).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();
        var total = list.Sum(f => f.Bytes);
        var gone = new List<string>();
        foreach (var file in list)
        {
            if (total <= capBytes) break;
            gone.Add(file.Path);
            total -= file.Bytes;
        }
        return gone;
    }
}
