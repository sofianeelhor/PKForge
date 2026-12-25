namespace PKForge.Domain;

/// <summary>
/// The names of the pictures the app downloads: the item icons, and what an add-on's archive
/// may write under the app data directory.
/// </summary>
public static class SpritePack
{
    /// <summary>Where the icon filed under <paramref name="slug"/> is fetched from.</summary>
    public static string ItemUrl(string slug) => $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/items/{slug}.png";

    /// <summary>PokeAPI's item file stem: "Poké Ball" → "poke-ball", "King’s Rock" → "kings-rock".</summary>
    public static string ItemSlug(string itemName)
    {
        ArgumentNullException.ThrowIfNull(itemName);
        var plain = Hyphenated(itemName);
        if (Renamed.TryGetValue(plain, out var theirs)) return theirs;
        return plain.EndsWith("ium-z", StringComparison.Ordinal) && !plain.StartsWith("ilimas", StringComparison.Ordinal) ? plain + "--held" : plain;
    }

    /// <summary>A name's letters and digits alone, to search by: accents, spaces and hyphens don't matter.</summary>
    public static string Letters(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Hyphenated(name).Replace("-", "", StringComparison.Ordinal);
    }

    // Items PokeAPI files under another of their names: a later or an earlier game's.
    private static readonly Dictionary<string, string> Renamed = new(StringComparer.Ordinal)
    {
        ["upgrade"] = "up-grade", ["thunderstone"] = "thunder-stone", ["parlyz-heal"] = "paralyze-heal", ["parlyzheal"] = "paralyze-heal",
        ["elixer"] = "elixir", ["max-elixer"] = "max-elixir", ["leek"] = "stick", ["s-s-ticket"] = "ss-ticket",
        ["balmmushroom"] = "balm-mushroom", ["tinymushroom"] = "tiny-mushroom", ["energypowder"] = "energy-powder", ["ragecandybar"] = "rage-candy-bar",
        ["blackglasses"] = "black-glasses", ["brightpowder"] = "bright-powder", ["silverpowder"] = "silver-powder", ["nevermeltice"] = "never-melt-ice",
        ["twistedspoon"] = "twisted-spoon", ["deepseascale"] = "deep-sea-scale", ["deepseatooth"] = "deep-sea-tooth",
        ["health-feather"] = "health-wing", ["muscle-feather"] = "muscle-wing", ["resist-feather"] = "resist-wing", ["genius-feather"] = "genius-wing",
        ["clever-feather"] = "clever-wing", ["swift-feather"] = "swift-wing", ["pretty-feather"] = "pretty-wing",
        ["rainbow-feather"] = "rainbow-wing", ["silver-feather"] = "silver-wing", ["lunar-feather"] = "lunar-wing",
    };

    private static string Hyphenated(string itemName)
    {
        var folded = itemName.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(folded.Length);
        foreach (var ch in folded)
        {
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (ch is '\'' or '’') { }
            else if (char.GetUnicodeCategory(ch) is not System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append('-');
        }
        return sb.ToString().Replace("--", "-").Trim('-');
    }

    /// <summary>
    /// True when an archive entry name is a plain picture inside an add-on's folder
    /// ("bdsp/6-s.png"). Anything else (absolute paths, "..", other folders, odd characters)
    /// is rejected, so a damaged or hostile archive can never write outside the caches.
    /// </summary>
    public static bool IsSafeEntryName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 128) return false;
        var slash = name.IndexOf('/');
        if (slash <= 0 || name.IndexOf('/', slash + 1) >= 0) return false;
        if (name[..slash] != BdspIcons.Folder) return false;
        var file = name[(slash + 1)..];
        if (file.Length == 0 || file[0] == '.') return false;
        foreach (var ch in file)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')) return false;
        }
        return file.EndsWith(".png", StringComparison.Ordinal);
    }
}
