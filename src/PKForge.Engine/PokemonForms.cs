using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// The one place that names a Pokémon's form and says which forms a game has. PKHeX's own words are
/// shorthand for its editor ("C-Red", "10%-C", "*Teal", "Large" for a Totem, "Ash" for the Greninja that
/// is only able to become Ash-Greninja), and change with the generation asked: in Gen 9's words, a Gen 4
/// Fire Arceus is called Water. So every screen asks here, in the words of the Pokémon's own game.
/// </summary>
public static class PokemonForms
{
    private const string Pc = "Power Construct";

    /// <summary>The names players know, by species and form index; a null keeps PKHeX's word.</summary>
    private static readonly Dictionary<Species, string?[]> Known = new()
    {
        [Species.Raticate] = [null, null, "Totem"],
        [Species.Marowak] = [null, null, "Totem"],
        [Species.Tauros] = ["", "Paldean Combat Breed", "Paldean Blaze Breed", "Paldean Aqua Breed"],
        [Species.Eevee] = ["", "Partner"],
        [Species.Pichu] = ["", "Spiky-eared"],
        [Species.Burmy] = ["Plant Cloak", "Sandy Cloak", "Trash Cloak"],
        [Species.Wormadam] = ["Plant Cloak", "Sandy Cloak", "Trash Cloak"],
        [Species.Mothim] = ["Plant Cloak", "Sandy Cloak", "Trash Cloak"],
        [Species.Shellos] = ["West Sea", "East Sea"],
        [Species.Gastrodon] = ["West Sea", "East Sea"],
        [Species.Basculin] = ["Red-Striped", "Blue-Striped", "White-Striped"],
        [Species.Darmanitan] = ["", "Zen Mode", "Galarian", "Galarian Zen Mode"],
        [Species.Genesect] = ["", "Douse Drive", "Shock Drive", "Burn Drive", "Chill Drive"],
        [Species.Greninja] = ["", "Battle Bond", "Ash"],
        [Species.Flabébé] = ["Red Flower", "Yellow Flower", "Orange Flower", "Blue Flower", "White Flower"],
        [Species.Floette] = ["Red Flower", "Yellow Flower", "Orange Flower", "Blue Flower", "White Flower", "Eternal Flower"],
        [Species.Florges] = ["Red Flower", "Yellow Flower", "Orange Flower", "Blue Flower", "White Flower"],
        [Species.Furfrou] = ["", "Heart Trim", "Star Trim", "Diamond Trim", "Debutante Trim", "Matron Trim", "Dandy Trim", "La Reine Trim", "Kabuki Trim", "Pharaoh Trim"],
        [Species.Meowstic] = ["Male", "Female", "Mega (male)", "Mega (female)"],
        [Species.Zygarde] = ["50%", "10%", $"10% ({Pc})", $"50% ({Pc})", "Complete"],
        [Species.Gumshoos] = ["", "Totem"],
        [Species.Vikavolt] = ["", "Totem"],
        [Species.Ribombee] = ["", "Totem"],
        [Species.Rockruff] = ["", "Own Tempo"],
        [Species.Araquanid] = ["", "Totem"],
        [Species.Lurantis] = ["", "Totem"],
        [Species.Salazzle] = ["", "Totem"],
        [Species.Togedemaru] = ["", "Totem"],
        [Species.Kommoo] = ["", "Totem"],
        [Species.Minior] = ["Red Meteor", "Orange Meteor", "Yellow Meteor", "Green Meteor", "Blue Meteor", "Indigo Meteor", "Violet Meteor",
            "Red Core", "Orange Core", "Yellow Core", "Green Core", "Blue Core", "Indigo Core", "Violet Core"],
        [Species.Mimikyu] = [null, null, "Totem", "Totem (Busted)"],
        [Species.Necrozma] = ["", "Dusk Mane", "Dawn Wings", "Ultra"],
        [Species.Magearna] = ["", "Original Color", "Mega", "Mega (Original Color)"],
        [Species.Toxtricity] = ["Amped", "Low Key"],
        [Species.Indeedee] = ["Male", "Female"],
        [Species.Zacian] = [null, "Crowned Sword"],
        [Species.Zamazenta] = [null, "Crowned Shield"],
        [Species.Calyrex] = ["", "Ice Rider", "Shadow Rider"],
        [Species.Basculegion] = ["Male", "Female"],
        [Species.Oinkologne] = ["Male", "Female"],
        [Species.Squawkabilly] = ["Green Plumage", "Blue Plumage", "Yellow Plumage", "White Plumage"],
        [Species.Tatsugiri] = ["Curly", "Droopy", "Stretchy", "Mega (Curly)", "Mega (Droopy)", "Mega (Stretchy)"],
        [Species.Ogerpon] = ["Teal Mask", "Wellspring Mask", "Hearthflame Mask", "Cornerstone Mask",
            "Teal Mask (Terastal)", "Wellspring Mask (Terastal)", "Hearthflame Mask (Terastal)", "Cornerstone Mask (Terastal)"],
    };

    /// <summary>The caps of Gen 7 on; Omega Ruby and Alpha Sapphire use the same numbers for the cosplay outfits.</summary>
    private static readonly string?[] Caps = ["", "Original Cap", "Hoenn Cap", "Sinnoh Cap", "Unova Cap", "Kalos Cap", "Alola Cap", "Partner Cap", "Partner", "World Cap"];

    private static readonly Dictionary<string, string> Regions = new(StringComparer.Ordinal)
    { ["Alola"] = "Alolan", ["Galar"] = "Galarian", ["Hisui"] = "Hisuian", ["Paldea"] = "Paldean" };

    private static readonly EntityContext[] Newest = [EntityContext.Gen9, EntityContext.Gen9a, EntityContext.Gen8a, EntityContext.Gen8, EntityContext.Gen7, EntityContext.Gen6];

    /// <summary>The form as a player calls it in that game ("Alolan", "Plant Cloak", "Heat"); "" when the species has
    /// one look there, or when this is simply its usual one.</summary>
    public static string Name(int species, int form, EntityContext context)
    {
        if (species is <= 0 or > ushort.MaxValue || form < 0) return "";
        return NameIn(ListIn(species, context), species, form, context, usual: false);
    }

    /// <summary>The same with no game in mind: the newest game that has this form names it.</summary>
    public static string Name(int species, int form)
    {
        if (species is <= 0 or > ushort.MaxValue || form < 0) return "";
        foreach (var context in Newest)
            if (ListIn(species, context) is { } list && form < list.Length && list.Length > 1 && (form == 0 || list[form].Length > 0))
                return NameIn(list, species, form, context, usual: false);
        return form == 0 ? "" : $"Form {form}";
    }

    /// <summary>The name a list of forms gives each: as <see cref="Name(int, int, EntityContext)"/>, with "Standard" for the usual one.</summary>
    public static string Label(int species, int form, EntityContext context) =>
        NameIn(ListIn(species, context), species, form, context, usual: true) is { Length: > 0 } name ? name : "Standard";

    /// <summary>The picture of a form in this save's game: Omega Ruby's Pikachu wear costumes where later ones wear caps.</summary>
    public static SpriteLook Look(ISaveEngineSession? session, int species, int form, bool shiny = false) =>
        new(species, form, shiny, new SpriteTraits(Cosplay: species == (int)Species.Pikachu && form > 0
            && session is SaveEngineSession { SaveFile.Context: EntityContext.Gen6 }));

    /// <summary>The name of the form this Pokémon is in, whatever the save it is read from.</summary>
    public static string NameOf(ISaveEngineSession session, EntityDetail mon)
    {
        if (mon.FormName is { Length: > 0 } own) return own;
        if (session is SaveEngineSession engine && !Luminescent.LumiData.IsLumi(engine.SaveFile)) return Name(mon.Species, mon.Form, engine.SaveFile.Context);
        var names = session.GetFormChoices(mon.Species);
        if (names.Count > 1) return mon.Form > 0 && mon.Form < names.Count ? names[mon.Form] : "";
        // A ROM hack's own table resolved the form: the official word for it.
        return mon.Form > 0 ? Name(mon.Species, mon.Form) : "";
    }

    private static string[] ListIn(int species, EntityContext context)
    {
        var strings = GameInfo.Strings;
        return FormConverter.GetFormList((ushort)species, strings.Types, strings.forms, GameInfo.GenderSymbolUnicode, context);
    }

    private static string NameIn(string[] list, int species, int form, EntityContext context, bool usual)
    {
        if (list.Length <= 1 && form == 0) return "";
        var raw = form < list.Length ? list[form] : "";
        // PKHeX's words are translated; these are English, like the rest of the app.
        var name = GameInfo.CurrentLanguage == "en" ? Spoken((Species)species, form, raw, context) : raw;
        if (form > 0) return name.Length > 0 ? name : $"Form {form}";
        if (name == GameInfo.Strings.Types[0]) name = "";
        // The usual look of a Pokémon whose others only show in battle is no form to speak of.
        return !usual && Enumerable.Range(1, list.Length - 1).All(f => list[f].Length == 0 || BattleOnly(species, f, context)) ? "" : name;
    }

    private static string Spoken(Species species, int form, string raw, EntityContext context)
    {
        if (species == Species.Pikachu && context != EntityContext.Gen6) return form < Caps.Length ? Caps[form]! : raw;
        if (Known.TryGetValue(species, out var names) && form < names.Length && names[form] is { } known) return known;
        return Regions.GetValueOrDefault(raw, raw);
    }

    /// <summary>True for a look the Pokémon only takes for the time of a battle, or of a ride.</summary>
    public static bool BattleOnly(int species, int form, EntityContext context) =>
        FormInfo.IsBattleOnlyForm((ushort)species, (byte)form, context.Generation)
        || (Species)species is Species.Koraidon or Species.Miraidon && form > 0;

    // ── What can be made ────────────────────────────────────────────────────

    /// <summary>"Raichu (Alolan)": a species' name with its form, when it has one worth saying.</summary>
    public static string Called(string speciesName, int species, int form) =>
        form > 0 && Name(species, form) is { Length: > 0 } name ? $"{speciesName} ({name})" : speciesName;

    /// <summary>False for a species none of this save's games holds.</summary>
    public static bool Has(ISaveEngineSession session, int species)
    {
        return session is not SaveEngineSession engine || (engine.BlankGeneration is { } generation && !Luminescent.LumiData.IsLumi(engine.SaveFile)
            ? SaveEngine.BlankGames(generation).Any(game => Holds(GameData.GetPersonal(game))) : Holds(engine.SaveFile.Personal));
        bool Holds(IPersonalTable table) => species <= table.MaxSpeciesID && table.IsSpeciesInGame((ushort)species);
    }

    /// <summary>
    /// The forms this save can receive a Pokémon in, each with its own number and name: those its game
    /// holds, without battle looks nor the ones nobody ever obtained there. A species with one look has one.
    /// </summary>
    public static IReadOnlyList<FormChoice> Offered(ISaveEngineSession session, int species)
    {
        if (species is <= 0 or > ushort.MaxValue) return [];
        if (session is not SaveEngineSession engine)
        {
            var names = session.GetFormChoices(species);
            return [.. Enumerable.Range(0, names.Count).Where(f => f == 0 || names[f].Length > 0)
                .Select(f => new FormChoice(f, names[f].Length > 0 ? names[f] : "Standard", true, false))];
        }
        if (Luminescent.LumiData.IsLumi(engine.SaveFile)) return OfLumi(engine, species);
        if (engine.BlankGeneration is not { } generation) return In(engine.SaveFile.Personal, engine.SaveFile.Context, species);
        // A blank generation stands for each of its games.
        var all = new SortedDictionary<int, FormChoice>();
        foreach (var game in SaveEngine.BlankGames(generation))
            foreach (var choice in In(GameData.GetPersonal(game), game.Context, species))
                all.TryAdd(choice.Form, choice);
        return [.. all.Values];
    }

    private static List<FormChoice> In(IPersonalTable table, EntityContext context, int species)
    {
        var found = new List<FormChoice>();
        if (species > table.MaxSpeciesID || !table.IsSpeciesInGame((ushort)species)) return found;
        var list = ListIn(species, context);
        for (var form = 0; form < Math.Max(1, list.Length); form++)
        {
            if (!table.IsPresentInGame((ushort)species, (byte)form) && !FormInfo.IsValidOutOfBoundsForm((ushort)species, (byte)form, context.Generation)) continue;
            if (BattleOnly(species, form, context) || NeverThere((Species)species, form, context)) continue;
            found.Add(new FormChoice(form, NameIn(list, species, form, context, usual: true) is { Length: > 0 } name ? name : "Standard", true, false));
        }
        return found;
    }

    /// <summary>
    /// Every form a new Pokémon can be asked in for this save: the ones <see cref="Offered"/>, then the looks
    /// its game only gives it in battle, each made with what brings it out.
    /// </summary>
    public static IReadOnlyList<CreatableForm> Creatable(ISaveEngineSession session, int species)
    {
        var kept = Offered(session, species);
        var all = kept.Select(f => new CreatableForm(f.Form, f.Name, f.Form)).ToList();
        if (kept.Count == 0 || session is not SaveEngineSession engine || Luminescent.LumiData.IsLumi(engine.SaveFile)) return all;
        if (engine.BlankGeneration is not { } generation) all.AddRange(BattleLooks(engine.SaveFile.Personal, engine.SaveFile.Context, (ushort)species));
        else
            foreach (var game in SaveEngine.BlankGames(generation))
                foreach (var look in BattleLooks(GameData.GetPersonal(game), game.Context, (ushort)species))
                    if (all.All(known => known.Name != look.Name)) all.Add(look);
        return all;
    }

    private static IEnumerable<CreatableForm> BattleLooks(IPersonalTable table, EntityContext context, ushort species)
    {
        if (species > table.MaxSpeciesID || !table.IsSpeciesInGame(species)) yield break;
        var kept = In(table, context, species);
        var list = ListIn(species, context);
        for (var form = 0; form < list.Length; form++)
        {
            // Eternamax is nobody's, Koraidon and Miraidon only change to be ridden, and a Totem's disguise is the same as any.
            if (!table.IsPresentInGame(species, (byte)form) || !FormInfo.IsBattleOnlyForm(species, (byte)form, context.Generation)
                || (Species)species is Species.Eternatus or Species.Koraidon or Species.Miraidon || (Species)species == Species.Mimikyu && form == 3) continue;
            var stored = (Species)species == Species.Necrozma ? 1 : FormInfo.GetOutOfBattleForm(species, (byte)form, context.Generation);
            if (kept.All(f => f.Form != stored)) continue;
            if (Brought((Species)species, form, list[form], context) is { } look)
                yield return look with { Form = form, Name = NameIn(list, species, form, context, usual: true), Stored = stored };
        }
        if (context == EntityContext.Gen8)
            foreach (var f in kept)
                if (Gigantamax.CanToggle(species, (byte)f.Form) && ((Species)species is not (Species.Alcremie or Species.Toxtricity) || f.Form == 0))
                    yield return new(f.Form, f.Form == 0 || kept.Count == 1 ? "Gigantamax" : $"Gigantamax ({f.Name})", f.Form, Gigantamax: true, Note: "Can Gigantamax in battle.");
    }

    /// <summary>What brings a battle look out, and how to say it; null when this game has no way to it.</summary>
    private static CreatableForm? Brought(Species species, int form, string raw, EntityContext context)
    {
        var strings = GameInfo.Strings;
        CreatableForm Holding(int item, string then) => new(0, "", 0, Item: item, Note: $"Comes with {strings.itemlist[item]} and {then} in battle.");
        CreatableForm Able(Ability ability) => new(0, "", 0, Ability: (int)ability, Note: $"Comes with {strings.abilitylist[(int)ability]} and changes in battle.");
        CreatableForm Knowing(Move move, string then) => new(0, "", 0, Move: (int)move, Note: $"Knows {strings.movelist[(int)move]} and {then} in battle.");
        if (FormInfo.IsPrimalForm((ushort)species, (byte)form)) return Holding(species == Species.Groudon ? 534 : 535, "changes");
        if (IsMega((ushort)species, (byte)form, context))
        {
            if (species == Species.Rayquaza) return Knowing(Move.DragonAscent, "Mega Evolves");
            // Nothing is held in Let's Go: the stone stays in the bag.
            if (context == EntityContext.Gen7b) return new(0, "", 0, Note: "Mega Evolves in battle with the stone from your bag.");
            return MegaStone((int)species, form, context) is > 0 and var stone && ItemRestrictions.IsHeldItemAllowed(stone, context) ? Holding(stone, "Mega Evolves") : null;
        }
        return species switch
        {
            Species.Necrozma => Holding(923, "becomes Ultra"),
            Species.Zacian => Holding(1103, "changes"),
            Species.Zamazenta => Holding(1104, "changes"),
            Species.Darmanitan => Able(Ability.ZenMode),
            Species.Greninja => Able(Ability.BattleBond),
            Species.Zygarde => Able(Ability.PowerConstruct),
            Species.Meloetta => Knowing(Move.RelicSong, "changes"),
            _ => new(0, "", 0, Note: "Changes in battle."),
        };
    }

    private static bool IsMega(ushort species, byte form, EntityContext context)
    {
        var words = GameInfo.GetStrings("en");
        var list = FormConverter.GetFormList(species, words.Types, words.forms, GameInfo.GenderSymbolUnicode, context);
        return form < list.Length && list[form].Contains("Mega", StringComparison.Ordinal);
    }

    /// <summary>The stone of a Mega, or 0. PKHeX has no table of them, but each is named after its Pokémon:
    /// Charizardite Y, Abomasite, Feraligite.</summary>
    internal static int MegaStone(int species, int form, EntityContext context)
    {
        var words = GameInfo.GetStrings("en");
        var list = FormConverter.GetFormList((ushort)species, words.Types, words.forms, GameInfo.GenderSymbolUnicode, context);
        if (form >= list.Length) return 0;
        var which = list[form].Length > 2 && list[form][^2] is ' ' or '-' && list[form][^1] is 'X' or 'Y' or 'Z' ? list[form][^1..] : "";
        var (name, best, at) = (words.specieslist[species], 4, 0);
        for (var item = 0; item < words.itemlist.Length; item++)
        {
            var stone = words.itemlist[item];
            var kind = stone.Length > 2 && stone[^2] == ' ' ? stone[^1..] : "";
            if (kind != which || !stone.AsSpan(0, stone.Length - (kind.Length > 0 ? 2 : 0)).EndsWith("ite")) continue;
            var same = stone.AsSpan().CommonPrefixLength(name);
            if (same > best && ItemRestrictions.IsHeldItemAllowed(item, context)) (best, at) = (same, item);
        }
        return at;
    }

    // ── Every game at once ──────────────────────────────────────────────────

    /// <summary>The games a Pokémon can be made in with no save open, newest first.</summary>
    private static readonly (GameVersion Game, string Name)[] Everywhere =
    [
        (GameVersion.VL, "Scarlet / Violet"), (GameVersion.ZA, "Legends: Z-A"), (GameVersion.SW, "Sword / Shield"), (GameVersion.PLA, "Legends: Arceus"),
        (GameVersion.BD, "Brilliant Diamond / Shining Pearl"), (GameVersion.UM, "Ultra Sun / Ultra Moon"), (GameVersion.GP, "Let's Go"),
        (GameVersion.AS, "Omega Ruby / Alpha Sapphire"), (GameVersion.X, "X / Y"), (GameVersion.B2, "Black 2 / White 2"), (GameVersion.B, "Black / White"),
        (GameVersion.HG, "HeartGold / SoulSilver"), (GameVersion.Pt, "Platinum"), (GameVersion.E, "Emerald"), (GameVersion.C, "Crystal"), (GameVersion.RD, "Red / Blue"),
    ];

    /// <summary>A game that has a form, and that form there.</summary>
    public sealed record FormSource(int Version, string Game, CreatableForm Form)
    {
        public ISaveEngineSession Open() => new SaveEngine().OpenBlankSession((GameVersion)Version);
    }

    /// <summary>Every form the species ever had in any game, each with the games that have it, newest first.
    /// The same form keeps one place whatever number a game gives it.</summary>
    public static IReadOnlyList<IReadOnlyList<FormSource>> AcrossGames(int species)
    {
        var found = new Dictionary<string, List<FormSource>>(StringComparer.Ordinal);
        foreach (var (game, name) in Everywhere)
        {
            var (table, context) = (GameData.GetPersonal(game), game.Context);
            foreach (var form in In(table, context, species).Select(f => new CreatableForm(f.Form, f.Name, f.Form)).Concat(BattleLooks(table, context, (ushort)species)))
            {
                if (!found.TryGetValue(form.Name, out var sources)) found[form.Name] = sources = [];
                sources.Add(new((int)game, name, form));
            }
        }
        return [.. found.Values.OrderBy(s => s[0].Form.Note.Length > 0).ThenBy(s => s[0].Form.Form)];
    }

    /// <summary>The newest game that has this species, to read its types and stats from; null when none has.</summary>
    public static ISaveEngineSession? NewestWith(int species, IDictionary<int, ISaveEngineSession> open)
    {
        foreach (var (game, _) in Everywhere)
        {
            var table = GameData.GetPersonal(game);
            if (species > table.MaxSpeciesID || !table.IsSpeciesInGame((ushort)species)) continue;
            return open.TryGetValue((int)game, out var session) ? session : open[(int)game] = new SaveEngine().OpenBlankSession(game);
        }
        return null;
    }

    /// <summary>True when Pokémon can be made for this save, not only in it.</summary>
    public static bool CanMakeFor(ISaveEngineSession? session) => session is SaveEngineSession or BoundlessBlack2.BoundlessBlack2EngineSession;

    private static List<FormChoice> OfLumi(SaveEngineSession engine, int species)
    {
        var table = engine.SaveFile.Personal;
        var names = engine.GetFormChoices(species);
        return [.. Enumerable.Range(0, names.Count)
            .Where(f => f == 0 || table.IsPresentInGame((ushort)species, (byte)f) && !FormInfo.IsBattleOnlyForm((ushort)species, (byte)f, 8))
            .Select(f => new FormChoice(f, f == 0 || names[f].Length == 0 ? "Standard" : names[f], true, false))];
    }

    /// <summary>Forms a game's data holds that no Pokémon was ever obtained in there.</summary>
    private static bool NeverThere(Species species, int form, EntityContext context) => (species, form, context) switch
    {
        // Gen 3 shows the Deoxys of the cartridge, whatever is stored.
        (Species.Deoxys, > 0, EntityContext.Gen3) => true,
        // The nobles of Hisui are fought, not caught.
        (_, > 0, EntityContext.Gen8a) when FormInfo.IsLordForm((ushort)species, (byte)form, context) => true,
        // AZ's Floette was only ever given out in Legends: Z-A.
        (Species.Floette, 5, not EntityContext.Gen9a) => true,
        // The Original Color Magearna is HOME's, so Gen 8 and later.
        (Species.Magearna, 1, EntityContext.Gen7) => true,
        // Roaming Gimmighoul is only met in GO.
        (Species.Gimmighoul, 1, _) => true,
        // Totem slots of Let's Go's data, left from Ultra Sun and Ultra Moon.
        (Species.Raticate or Species.Marowak, 2, EntityContext.Gen7b) => true,
        // The Poké Ball pattern was handed out as a Vivillon.
        (Species.Scatterbug or Species.Spewpa, 19, _) => true,
        // Z-A has one Vivillon line to catch, and two more from Mega missions, until HOME opens.
        (Species.Scatterbug, not (4 or 6), EntityContext.Gen9a) => true,
        (Species.Spewpa or Species.Vivillon, not (4 or 6 or 8), EntityContext.Gen9a) => true,
        (Species.Zygarde, not 3, EntityContext.Gen9a) => true,
        _ => false,
    };

    /// <summary>The item without which this form does not hold, or 0.</summary>
    internal static int ItemFor(int species, int form, EntityContext context)
    {
        if (form == 0 || context == EntityContext.Gen8a) return 0;
        return (Species)species switch
        {
            Species.Arceus => FormItem.GetItemArceus((byte)form, context.Generation),
            Species.Silvally => FormItem.GetItemSilvally((byte)form),
            Species.Genesect => FormItem.GetItemGenesect((byte)form),
            Species.Giratina => context.Generation >= 9 ? 1779 : 112,
            _ => 0,
        };
    }

    /// <summary>The form a species has in a game when none is said: 0, or the first the game gives it where it lacks
    /// that one (Typhlosion is only Hisuian in Legends: Arceus).</summary>
    internal static byte UsualIn(SaveFile save, ushort species) =>
        species > save.MaxSpeciesID || save.Personal.IsPresentInGame(species, 0) ? (byte)0 : (byte)(In(save.Personal, save.Context, species).FirstOrDefault()?.Form ?? 0);

    /// <summary>The gender this form stands for, or null.</summary>
    internal static byte? GenderFor(int species, int form) =>
        (Species)species is Species.Meowstic or Species.Indeedee or Species.Basculegion or Species.Oinkologne ? (byte)(form & 1) : null;

    /// <summary>The ability this form is told by, or 0.</summary>
    internal static int AbilityFor(int species, int form) => ((Species)species, form) switch
    {
        (Species.Greninja, 1) => (int)Ability.BattleBond,
        (Species.Rockruff, 1) => (int)Ability.OwnTempo,
        (Species.Zygarde, 2 or 3) => (int)Ability.PowerConstruct,
        _ => 0,
    };
}
