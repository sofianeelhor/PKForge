using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine.RadicalRed;

/// <summary>
/// Recovers the PKHeX form behind a CFRU form species. CFRU hacks store megas, regional
/// forms and cosmetic forms as separate species ids whose names carry the form as a
/// Showdown-style suffix ("Charizard-Mega-Y", "Tauros-Paldea-Aqua", "Unown-!"); the national
/// bridge keeps only the base species.
/// The suffix is matched against PKHeX's own form names (FormConverter.GetFormList), so a
/// form resolves only when PKHeX names the very same form; anything else stays form 0.
/// </summary>
internal static class RomhackForms
{
    private static readonly EntityContext[] Contexts =
        [EntityContext.Gen9, EntityContext.Gen9a, EntityContext.Gen8, EntityContext.Gen8a, EntityContext.Gen7, EntityContext.Gen7b, EntityContext.Gen4];

    private static readonly Dictionary<(int, string), (int Form, SpriteTraits Traits)> Cache = [];
    private static readonly Lock Gate = new();

    /// <summary>GS Chronicles' names for forms PKHeX names otherwise; species 0 stands for any.</summary>
    private static readonly Dictionary<(int National, string Suffix), string> OtherNames = new()
    {
        [(0, "fight")] = "fighting", // Arceus, Silvally
        [(0, "female")] = "f",
        [(0, "exclamation")] = "!",
        [(0, "question")] = "?",
        [(0, "caporiginal")] = "original", [(0, "caphoenn")] = "hoenn", [(0, "capsinnoh")] = "sinnoh", [(0, "capunova")] = "unova",
        [(0, "capkalos")] = "kalos", [(0, "capalola")] = "alola", [(0, "cappartner")] = "partner",
        [((int)Species.Cherrim, "sun")] = "sunshine",
        [((int)Species.Furfrou, "pharoah")] = "pharaoh",
        [((int)Species.Oricorio, "y")] = "pompom", [((int)Species.Oricorio, "paldea")] = "pau", [((int)Species.Oricorio, "s")] = "sensu",
        [((int)Species.Lycanroc, "n")] = "midnight",
        [((int)Species.Wishiwashi, "s")] = "school",
        [((int)Species.Sinistea, "chipped")] = "antique", [((int)Species.Polteageist, "chipped")] = "antique",
        [((int)Species.Urshifu, "rapid")] = "rapidstrike",
        [((int)Species.Calyrex, "icerider")] = "ice", [((int)Species.Calyrex, "shadowrider")] = "shadow",
        [((int)Species.Tauros, "paldea")] = "paldeacombat",
        [((int)Species.Cherrim, "sunny")] = "sunshine",
        [((int)Species.Darmanitan, "zengalar")] = "galarzen",
        [((int)Species.Zygarde, "10power")] = "10c", [((int)Species.Zygarde, "50power")] = "50c",
        [((int)Species.Zygarde, "cell")] = Usual, [((int)Species.Zygarde, "core")] = Usual,
        [((int)Species.Zygarde, "completemega")] = "mega",
        [((int)Species.Floette, "eternalmega")] = "mega",
        [((int)Species.Meowstic, "mega")] = "mmega",
        [((int)Species.Magearna, "paldea")] = "original", [((int)Species.Magearna, "originalcolor")] = "original",
        [((int)Species.Magearna, "mega")] = "normalmega", [((int)Species.Magearna, "paldeamega")] = "originalmega",
        [((int)Species.Tatsugiri, "mega")] = "curlymega",
        [((int)Species.Pyroar, "fmega")] = "mega",
        [((int)Species.Pumpkaboo, "xl")] = "super", [((int)Species.Pumpkaboo, "l")] = "large", [((int)Species.Pumpkaboo, "m")] = Usual,
        [((int)Species.Gourgeist, "xl")] = "super", [((int)Species.Gourgeist, "l")] = "large", [((int)Species.Gourgeist, "m")] = Usual,
        [((int)Species.Eiscue, "noice")] = "noiceface",
        [((int)Species.Dudunsparce, "three")] = "threesegment",
        [((int)Species.Maushold, "four")] = "familyoffour",
        [((int)Species.Basculin, "hisui")] = "white",
        [((int)Species.Rockruff, "tempo")] = "dusk",
        [((int)Species.Greninja, "bond")] = "battlebond",
        [((int)Species.Eevee, "starter")] = "partner",
        [((int)Species.Pichu, "spiky")] = "spikyeared",
        // PKHeX names a drive by its type.
        [((int)Species.Genesect, "douse")] = "water", [((int)Species.Genesect, "shock")] = "electric", [((int)Species.Genesect, "burn")] = "fire", [((int)Species.Genesect, "chill")] = "ice",
        [((int)Species.Ogerpon, "tealtera")] = "teal",
        [((int)Species.Xerneas, "natural")] = Usual,
        [((int)Species.Vivillon, "icysnow")] = Usual,
        [((int)Species.Minior, "meteor")] = Usual,
        [((int)Species.Necrozma, "dusk")] = "duskmane", [((int)Species.Necrozma, "dawn")] = "dawnwings",
        [(0, "emark")] = "!", [(0, "qmark")] = "?",
        [((int)Species.Tauros, "blazepaldea")] = "paldeablaze", [((int)Species.Tauros, "aquapaldea")] = "paldeaaqua",
    };

    /// <summary>A suffix that spells the usual form out.</summary>
    private const string Usual = "=";

    /// <summary>Words the hacks add around a form's name, and PKHeX does not.</summary>
    private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
        { "Cap", "Cloak", "Sea", "Flower", "Trim", "Plumage", "Mask", "Breed", "Drive", "Style", "Striped", "Mode", "Construct", "Own" };

    /// <summary>GS Chronicles' Alcremie are told by their sweet.</summary>
    private static readonly string[] Sweets = ["strawberry", "berry", "love", "star", "clover", "flower", "ribbon"];

    /// <summary>
    /// What to call a hack's form for the player: null when PKHeX knows the form (<see cref="PokemonForms"/>
    /// names it) or when it is the usual one, else the hack's own word, so a Redux or a Sevii form drawn
    /// with its species' usual picture still says what it is.
    /// </summary>
    public static string? Word(int national, int form, SpriteTraits traits, string label)
    {
        if (traits.Gigantamax) return "Gigantamax";
        if (traits.Cosplay) return PokemonForms.Name(national, form, EntityContext.Gen6);
        if (form > 0 || label.Length == 0 || national <= 0) return null;
        return Suffix(national, label, out _) == Usual || Normalize(label) is "f" or "female" or "m" or "male" ? null : label.Replace('-', ' ');
    }

    /// <summary>The look's traits with the picture of a form only a hack has, when one was drawn (<see cref="Word"/> names it).</summary>
    public static SpriteTraits Drawn(int national, int form, SpriteTraits traits, string label) =>
        traits is { Gigantamax: false, Cosplay: false } && Word(national, form, traits, label) is not null
            ? traits with { Own = ShowdownCatalog.HackPicture(national, Normalize(label)) } : traits;

    /// <summary>The form part of a hack's species name ("Sevii" in "Noibat-Sevii"), "" when it has none.</summary>
    public static string LabelOf(int national, string romName)
    {
        if (national <= 0) return "";
        var baseName = GameInfo.GetStrings("en").specieslist[national];
        return romName.Replace('\'', '’').StartsWith(baseName + "-", StringComparison.OrdinalIgnoreCase) ? romName[(baseName.Length + 1)..] : "";
    }

    /// <summary>The label in PKHeX's words, <see cref="Usual"/> when it only spells the usual form out.</summary>
    private static string Suffix(int national, string label, out string whole)
    {
        whole = Normalize(label);
        var suffix = Normalize(string.Join('-', label.Split('-', ' ').Where(word => !Filler.Contains(word))));
        if (suffix.Length == 0) suffix = whole;
        if (national == (int)Species.Minior)
            suffix = suffix.StartsWith("meteor", StringComparison.Ordinal) && suffix.Length > 6 ? "m" + suffix[6..]
                : suffix.StartsWith("core", StringComparison.Ordinal) ? "c" + suffix[4..]
                : suffix is "red" or "orange" or "yellow" or "green" or "blue" or "indigo" or "violet" ? "c" + suffix : suffix;
        foreach (var said in (ReadOnlySpan<string>)[whole, suffix])
            if (OtherNames.TryGetValue((national, said), out var known) || OtherNames.TryGetValue((0, said), out known)) { suffix = known; break; }
        // Some call the usual form by its name ("Tatsugiri-Curly", "Squawkabilly-Green-Plumage").
        if (suffix != Usual && FormConverter.GetFormList((ushort)national, GameInfo.GetStrings("en").types, GameInfo.GetStrings("en").forms, GameInfo.GenderSymbolASCII, EntityContext.Gen9) is { Length: > 1 } list
            && list[0].Length > 0 && Normalize(list[0]) == suffix) suffix = Usual;
        return suffix;
    }

    /// <param name="national">The national id <paramref name="romName"/> bridged to.</param>
    /// <param name="romName">The hack's species name, e.g. "Charizard-Mega-Y".</param>
    public static (int Form, SpriteTraits Traits) Resolve(int national, string romName)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue((national, romName), out var hit)) return hit;
            var result = ResolveCore(national, romName);
            Cache[(national, romName)] = result;
            return result;
        }
    }

    private static (int, SpriteTraits) ResolveCore(int national, string romName)
    {
        if (national <= 0) return (0, default);
        var strings = GameInfo.GetStrings("en");
        // PKHeX writes Farfetch’d with a curly apostrophe, the hacks with a straight one.
        if (LabelOf(national, romName) is not { Length: > 0 } label) return (0, default);
        var suffix = Suffix(national, label, out var whole);
        if (suffix == Usual) return (0, default);
        if (suffix == "gmax") return (0, new SpriteTraits(Gigantamax: true));
        if (national == (int)Species.Alcremie && Array.IndexOf(Sweets, whole) is >= 0 and var sweet) return (0, new SpriteTraits(FormArgument: sweet));

        foreach (var context in Contexts)
        {
            var forms = FormConverter.GetFormList((ushort)national, strings.types, strings.forms, GameInfo.GenderSymbolASCII, context);
            for (var form = 1; form < forms.Length; form++)
                if (Normalize(forms[form]) is { Length: > 0 } raw && (raw == suffix || raw == whole)
                    || Normalize(PokemonForms.Name(national, form, context)) is { Length: > 0 } spoken && (spoken == suffix || spoken == whole))
                    return (form, default);
        }
        // ORAS cosplay Pikachu: PKHeX names these only in the Gen 6 context.
        if (national == SpriteCatalog.Pikachu)
        {
            var forms = FormConverter.GetFormList((ushort)national, strings.types, strings.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen6);
            for (var form = 1; form < forms.Length; form++)
                if (Normalize(forms[form]) == suffix)
                    return (form, new SpriteTraits(Cosplay: true));
        }
        // A female look of its own: the form is the usual one, the picture is hers.
        if (suffix == "f" && DexModeSources.IsGenderDifferent(national)) return (0, new SpriteTraits(Female: true));
        return (0, default);
    }

    /// <summary>Case- and punctuation-blind, keeping Unown's '!' and '?'.</summary>
    private static string Normalize(string text)
    {
        text = text.Normalize(System.Text.NormalizationForm.FormD); // "Poké Ball" is the hacks' "Pokeball"
        Span<char> buffer = stackalloc char[text.Length];
        var n = 0;
        foreach (var ch in text)
            if (char.IsAsciiLetterOrDigit(ch) || ch is '!' or '?')
                buffer[n++] = char.ToLowerInvariant(ch);
        return new string(buffer[..n]);
    }
}
