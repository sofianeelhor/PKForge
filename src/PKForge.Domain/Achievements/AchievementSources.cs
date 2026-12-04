namespace PKForge.Domain.Achievements;

/// <summary>
/// What one Bank Pokémon's stored bytes say for the achievements, read once and cached by
/// (entry id, entry info): its ball, egg flag, fateful encounter, origin generation and game,
/// the format it is kept in, its ribbons and marks, and its original trainer.
/// </summary>
/// <param name="Format">The generation of the format the bytes are (7 for a PK7).</param>
/// <param name="Version">The game it was caught in (PKHeX's GameVersion number).</param>
/// <param name="HeldItem">The held item's national id, 0 when none, and 0 too in a format before
/// Generation 4 (whose item numbers are the game's own, not the national list).</param>
/// <param name="Move1">The moves it knows, by national move id (0 for an empty slot).</param>
/// <param name="Language">The game language it was caught in (PKHeX's LanguageID), 0 when unknown.</param>
public sealed record BankMonFacts(bool IsEgg, int Ball, bool Fateful, int OriginGeneration, int Format, int Version,
    int Ribbons, bool ChampionRibbon, string Trainer, int HeldItem = 0, int Move1 = 0, int Move2 = 0, int Move3 = 0, int Move4 = 0, int Language = 0)
{
    /// <summary>
    /// The game languages a Pokémon can carry (PKHeX's LanguageID): Japanese 1, English 2, French 3,
    /// Italian 4, German 5, Spanish 7, Korean 8, Chinese 9 and 10, Latin American Spanish 11 (Legends: Z-A).
    /// 0 is none and 6 was never used.
    /// </summary>
    public static bool IsGameLanguage(int language) => language is >= 1 and <= 11 and not 6;

    /// <summary>
    /// The language it was caught in, or 0 when the bytes cannot be trusted to say: Generations I and II
    /// keep no language (a guess at Japanese or not, and a later format's language is filled in on transfer).
    /// </summary>
    public int TrustedLanguage => OriginGeneration >= 3 && Format >= 3 && IsGameLanguage(Language) ? Language : 0;

    /// <summary>Bytes that could not be read: they count for nothing.</summary>
    public static BankMonFacts Unknown { get; } = new(false, 0, false, 0, 0, 0, 0, false, "");

    /// <summary>HeartGold and SoulSilver (PKHeX's GameVersion.HG and SS).</summary>
    public const int HeartGold = 7, SoulSilver = 8;

    /// <summary>Colosseum and XD, which share one version number (PKHeX's GameVersion.CXD).</summary>
    public const int ColosseumXD = 15;

    /// <summary>The first format whose held item numbers are the national item list.</summary>
    public const int NationalItemsFormat = 4;

    /// <summary>The moves it knows (empty slots left out).</summary>
    public IEnumerable<int> Moves()
    {
        if (Move1 > 0) yield return Move1;
        if (Move2 > 0) yield return Move2;
        if (Move3 > 0) yield return Move3;
        if (Move4 > 0) yield return Move4;
    }
}

/// <summary>
/// Builds <see cref="AchievementFacts"/> from each source, pure: the National Pokédex, the Bank
/// (its index and its byte facts), the shelf, the Item Bank and the park's stores. Each part
/// replaces only its own fields, so a caller rebuilds only the part whose source changed.
/// </summary>
public static class AchievementSources
{
    /// <summary>What the National Pokédex caught and the forms it ever held (games left out are not counted).</summary>
    public static AchievementFacts WithDex(AchievementFacts facts, NationalDexBook book)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(book);
        var caught = new HashSet<int>();
        var forms = new HashSet<int>();
        foreach (var game in book.Games)
        {
            if (book.Excluded.Contains(game.Id, StringComparer.Ordinal)) continue;
            foreach (var species in game.Caught.Keys) if (species is >= 1 and <= CollectionDex.MaxSpecies) caught.Add(species);
            foreach (var key in game.Forms.Keys) if (SaveDexDigest.FormOfKey(key) > 0) forms.Add(key);
        }
        return facts with { DexCaught = caught, FormsHeld = forms };
    }

    /// <summary>
    /// What the Bank holds: species, shinies and sources from its index; balls, events, ribbons and
    /// origins from each entry's byte facts (<paramref name="stored"/>, by entry id; a missing one counts for nothing).
    /// Eggs are left out of everything but the total.
    /// </summary>
    public static AchievementFacts WithBank(AchievementFacts facts, IReadOnlyList<BankEntry> entries, IReadOnlyDictionary<Guid, BankMonFacts> stored)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(stored);
        var species = new HashSet<int>();
        var shinySpecies = new HashSet<int>();
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var balls = new HashSet<int>();
        var events = new HashSet<int>();
        var holding = new HashSet<int>();
        var shinyHolding = new HashSet<int>();
        var moves = new HashSet<int>();
        var languages = new HashSet<int>();
        int shinies = 0, mostRibbons = 0, oldestGap = 0;
        bool champion = false, genOneMew = false, redGyarados = false, shadowLugia = false;
        foreach (var entry in entries)
        {
            var mon = stored.GetValueOrDefault(entry.Id) ?? BankMonFacts.Unknown;
            if (mon.IsEgg) continue;
            var info = entry.Info;
            if (info.Species > 0) species.Add(info.Species);
            if (info.Shiny)
            {
                shinies++;
                if (info.Species > 0) shinySpecies.Add(info.Species);
            }
            if (!string.IsNullOrWhiteSpace(info.SourceName)) sources.Add(info.SourceName.Trim());
            if (mon.Ball > 0) balls.Add(mon.Ball);
            if (mon.Fateful && info.Species > 0) events.Add(info.Species);
            champion |= mon.ChampionRibbon;
            mostRibbons = Math.Max(mostRibbons, mon.Ribbons);
            if (mon.TrustedLanguage > 0) languages.Add(mon.TrustedLanguage);
            if (mon.OriginGeneration > 0 && mon.Format > mon.OriginGeneration) oldestGap = Math.Max(oldestGap, mon.Format - mon.OriginGeneration);
            genOneMew |= info.Species == AchievementCatalog.Mew && mon.OriginGeneration == 1;
            redGyarados |= info.Species == AchievementCatalog.Gyarados && info.Shiny && mon.Version is BankMonFacts.HeartGold or BankMonFacts.SoulSilver;
            if (info.Species <= 0) continue;
            if (mon.HeldItem > 0 && mon.Format >= BankMonFacts.NationalItemsFormat)
            {
                holding.Add(AchievementFacts.Pair(info.Species, mon.HeldItem));
                if (info.Shiny) shinyHolding.Add(AchievementFacts.Pair(info.Species, mon.HeldItem));
            }
            foreach (var move in mon.Moves()) moves.Add(AchievementFacts.Pair(info.Species, move));
            // Lugia is in neither Colosseum nor any event of theirs: a Lugia of that version, met in a
            // fateful encounter, can only be XD's Shadow Lugia (snagged, then purified).
            shadowLugia |= info.Species == AchievementCatalog.Lugia && mon.Version == BankMonFacts.ColosseumXD
                && mon.OriginGeneration == 3 && mon.Fateful;
        }
        return facts with
        {
            BankTotal = entries.Count,
            BankSpecies = species,
            BankShinies = shinies,
            BankShinySpecies = shinySpecies,
            BankSources = sources,
            Balls = balls,
            EventSpecies = events,
            ChampionRibbon = champion,
            MostRibbons = mostRibbons,
            OldestGap = oldestGap,
            GenOneMew = genOneMew,
            HgssShinyGyarados = redGyarados,
            BankHolding = holding,
            BankShinyHolding = shinyHolding,
            BankMoves = moves,
            XdShadowLugia = shadowLugia,
            BankLanguages = languages,
        };
    }

    /// <summary>What the shelf shows: the generations, consoles and ROM hacks of its saves. Copies are left out
    /// (the caller passes the saves on the shelf: hidden ones are not there).</summary>
    public static AchievementFacts WithShelf(AchievementFacts facts, IEnumerable<DetectedSave> saves)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(saves);
        var generations = new HashSet<int>();
        var platforms = new HashSet<string>(StringComparer.Ordinal);
        var romHack = false;
        foreach (var save in saves)
        {
            if (save.IsCopy || save.Identity?.IsHidden == true) continue;
            romHack |= ShelfFilter.IsRomHack(save.Identity, save.Guess);
            if (save.Generation is < 1 or > 9) continue;
            generations.Add(save.Generation);
            platforms.Add(ShelfFilter.ConsoleOf(save.Generation, save.GameLabel));
        }
        return facts with { ShelfGenerations = generations, ShelfPlatforms = platforms, ShelfRomHack = romHack };
    }

    /// <summary>The Item Bank's kinds of items (those with at least one banked).</summary>
    public static AchievementFacts WithItems(AchievementFacts facts, ItemBank items)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(items);
        return facts with { ItemKeys = items.Entries.Where(e => e.Count > 0 && !string.IsNullOrWhiteSpace(e.Key)).Select(e => e.Key).ToHashSet(StringComparer.Ordinal) };
    }

    /// <summary>The park's own stores: the treasures found (by name) and the most visits a released friend paid.</summary>
    public static AchievementFacts WithPark(AchievementFacts facts, IEnumerable<string> treasures, IEnumerable<ParkWildFriend> wilds)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return facts with
        {
            Treasures = treasures.Where(t => !string.IsNullOrWhiteSpace(t)).ToHashSet(StringComparer.Ordinal),
            FriendVisits = wilds.Where(w => w is not null).Select(w => w.Visits).DefaultIfEmpty().Max(),
        };
    }
}
