using System.Globalization;
using System.Text;

namespace PKForge.Domain;

/// <summary>
/// Pokémon Showdown's Black/White-style art for a look: the static front sprite (normal and
/// shiny) and the box icon on Showdown's icon sheet. The table is generated ahead of
/// time and covers every PKHeX form. A second one holds what only a ROM hack has (Elite Redux's
/// and Radical Red's own Pokémon and forms), under <see cref="SpriteTraits.Own"/>.
/// </summary>
public static class ShowdownCatalog
{
    /// <summary>One icon on the sheet, in pixels.</summary>
    public const int IconWidth = 40;
    public const int IconHeight = 30;

    /// <summary>Icons per row on the sheet.</summary>
    public const int SheetColumns = 12;

    /// <summary>The icon sheet's asset path.</summary>
    public const string IconSheetPath = "showdown/icons.png";

    public sealed record Entry(string Stem, bool Front, bool ShinyFront, int Icon);

    private static readonly Lazy<IReadOnlyDictionary<string, Entry>> Table = new(Load);

    /// <summary>The whole table: "species-form", with a letter for a costume, a Gigantamax or a female.</summary>
    public static IReadOnlyDictionary<string, Entry> Entries => Table.Value;

    private sealed record HackTable(IReadOnlyDictionary<string, Entry> Entries, IReadOnlyDictionary<(int National, string Form), string> ByForm);

    private static readonly Lazy<HackTable> Hacks = new(LoadHacks);

    /// <summary>Every ROM hack picture, by key: the hack's letters and its own species number.</summary>
    public static IReadOnlyDictionary<string, Entry> HackEntries => Hacks.Value.Entries;

    public const string EliteRedux = "er", RadicalRed = "rr";

    /// <summary>The picture a hack drew for one of its species ids, or null when it is a Pokémon the official art covers.</summary>
    public static string? HackPicture(string hack, int species) =>
        $"{hack}{species}" is var key && Hacks.Value.Entries.ContainsKey(key) ? key : null;

    /// <summary>The picture for a form no official game has, whichever hack drew it.</summary>
    /// <param name="form">The hack's word for it, lowercase letters and digits only ("sevii", "megax").</param>
    public static string? HackPicture(int national, string form) =>
        national > 0 ? Hacks.Value.ByForm.GetValueOrDefault((national, form)) : null;

    /// <summary>The front of a hack's own look, and whether it is in the look's shiny colours. Null for any other look.</summary>
    public static (string Path, bool Shiny)? HackFront(SpriteLook look)
    {
        if (look.Traits.Own is not { } own || !Hacks.Value.Entries.TryGetValue(own, out var entry)) return null;
        var shiny = look.Shiny && entry.ShinyFront;
        return ($"showdown/{(shiny ? "front-shiny" : "front")}/{entry.Stem}.png", shiny);
    }

    /// <summary>The entry for a look's form, or null when neither table knows it. The cosplay Pikachu ("c") share their numbers with the
    /// caps, a Gigantamax ("g") looks alike in every form but Urshifu's, and many females ("f") have
    /// a picture of their own.</summary>
    public static Entry? For(SpriteLook look)
    {
        var (species, form, _, traits) = look;
        if (traits.Own is { } own && Hacks.Value.Entries.TryGetValue(own, out var hack)) return hack;
        if (traits.Gigantamax) return Table.Value.GetValueOrDefault($"{species}-{form}g") ?? Table.Value.GetValueOrDefault($"{species}-0g");
        if (species == SpriteCatalog.Alcremie && traits.FormArgument > 0) return Table.Value.GetValueOrDefault($"{species}-{form}-{traits.FormArgument}");
        if (species == SpriteCatalog.Pikachu && traits.Cosplay && form > 0) return Table.Value.GetValueOrDefault($"{species}-{form}c");
        return traits.Female && Table.Value.TryGetValue($"{species}-{form}f", out var hers) ? hers : Table.Value.GetValueOrDefault($"{species}-{form}");
    }

    /// <summary>Asset path of the static front sprite, or null when Showdown has none for this look.</summary>
    public static string? FrontPath(SpriteLook look)
    {
        if (HackFront(look) is { } own) return own.Path;
        if (For(look) is not { } exact) return null;
        if (look.Shiny) return exact.ShinyFront ? $"showdown/front-shiny/{exact.Stem}.png" : null;
        return exact.Front ? $"showdown/front/{exact.Stem}.png" : null;
    }

    /// <summary>The sheet's first icon, a "?", on its own.</summary>
    public const string UnknownPath = "showdown/unknown.png";

    /// <summary>Where a look's icon sits on the sheet, or null when Showdown has none. Species 0, a ROM
    /// hack's Pokémon PKForge cannot name, is the sheet's "?".</summary>
    public static SheetCell? IconCell(SpriteLook look)
    {
        var entry = For(look);
        if (entry is null && look.Species == 0) return new SheetCell(0, 0, IconWidth, IconHeight);
        if (entry is not { Icon: >= 0 }) return null;
        var x = entry.Icon % SheetColumns * IconWidth;
        var y = entry.Icon / SheetColumns * IconHeight;
        return new SheetCell(x, y, IconWidth, IconHeight);
    }

    private static IReadOnlyDictionary<string, Entry> Load()
    {
        using var stream = typeof(ShowdownCatalog).Assembly.GetManifestResourceStream("PKForge.Domain.showdownsprites.tsv")
            ?? throw new InvalidOperationException("showdownsprites.tsv is not embedded");
        return Parse(new StreamReader(stream, Encoding.UTF8));
    }

    private static HackTable LoadHacks()
    {
        using var stream = typeof(ShowdownCatalog).Assembly.GetManifestResourceStream("PKForge.Domain.hacksprites.tsv")
            ?? throw new InvalidOperationException("hacksprites.tsv is not embedded");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var forms = new Dictionary<(int, string), string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#' || line.Split('\t') is not [var key, var flags, var icon, var national, var form]) continue;
            var drawn = int.Parse(flags, CultureInfo.InvariantCulture);
            entries[key] = new Entry(key, (drawn & 1) != 0, (drawn & 2) != 0, int.Parse(icon, CultureInfo.InvariantCulture));
            if (form.Length > 0) forms.TryAdd((int.Parse(national, CultureInfo.InvariantCulture), form), key);
        }
        return new HackTable(entries, forms);
    }

    /// <summary>Reads the table: comments and malformed rows are skipped.</summary>
    public static Dictionary<string, Entry> Parse(TextReader reader)
    {
        var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split('\t');
            if (p.Length < 4 || !int.TryParse(p[2], out var flags) || !int.TryParse(p[3], out var icon)) continue;
            map[p[0]] = new Entry(p[1], (flags & 1) != 0, (flags & 2) != 0, icon);
        }
        return map;
    }
}

/// <summary>An icon's rectangle on the sheet, in pixels.</summary>
public readonly record struct SheetCell(int X, int Y, int Width, int Height);
