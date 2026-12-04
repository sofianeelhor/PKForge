namespace PKForge.Domain;

/// <summary>
/// What one reading of a save says about its Pokédex, small enough to ride in the scan cache:
/// the seen and caught flags as national-dex bitsets (base64, bit n = species n) and the
/// alternate forms of the Pokémon it holds (species | form &lt;&lt; 16, form &gt; 0 only: the base
/// form is the species itself). A held Pokémon counts as caught, so a game whose dex PKForge
/// cannot read (most ROM hacks) still tells what it holds; caught always implies seen.
/// </summary>
public sealed record SaveDexDigest(string Seen, string Caught, int[] Forms)
{
    public const int MaxSpecies = CollectionDex.MaxSpecies;

    public static SaveDexDigest Empty { get; } = From([], [], []);

    /// <summary>Builds a digest; species outside 1..<see cref="MaxSpecies"/> are left out.</summary>
    public static SaveDexDigest From(IEnumerable<int> seen, IEnumerable<int> caught, IEnumerable<(int Species, int Form)> held)
    {
        var seenBits = new byte[MaxSpecies / 8 + 1];
        var caughtBits = new byte[MaxSpecies / 8 + 1];
        var forms = new SortedSet<int>();
        foreach (var species in seen) Set(seenBits, species);
        foreach (var species in caught)
        {
            Set(seenBits, species);
            Set(caughtBits, species);
        }
        foreach (var (species, form) in held)
        {
            if (!Valid(species)) continue;
            Set(seenBits, species);
            Set(caughtBits, species);
            if (form is > 0 and < 0x8000) forms.Add(FormKey(species, form));
        }
        return new SaveDexDigest(Convert.ToBase64String(seenBits), Convert.ToBase64String(caughtBits), [.. forms]);
    }

    /// <summary>What an open save holds: its dex flags where the game keeps them, and every Pokémon
    /// in its party and boxes (eggs left out). Read-only; a dex the session cannot read counts as empty.</summary>
    public static SaveDexDigest Read(ISaveEngineSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var seen = new List<int>();
        var caught = new List<int>();
        var last = Math.Min(session.MaxSpeciesId, MaxSpecies);
        for (var species = 1; species <= last; species++)
        {
            DexEntryState entry;
            try { entry = session.GetDexEntry(species); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
            {
                break; // a dex shorter than the species range: what was read stands
            }
            if (entry.Seen) seen.Add(species);
            if (entry.Caught) caught.Add(species);
        }
        // In a retail game a species past the game's own range is a slot that does not decode, never
        // a catch (the scan's reading, NationalDexReader, leaves it out the same way). A ROM hack's
        // slots are already national numbers beyond its base game's range (Gen IV-IX in a FireRed
        // hack): there only the national dex bounds them. Retail sessions are the ones with legality.
        var heldMax = session.SupportsLegalityAnalysis ? session.MaxSpeciesId : MaxSpecies;
        var held = session.Snapshot.Slots
            .Where(slot => slot.Species is > 0 && slot.Species <= heldMax && !slot.IsEgg)
            .Select(slot => (slot.Species!.Value, slot.Form));
        return From(seen, caught, held);
    }

    public static int FormKey(int species, int form) => species | (form << 16);
    public static int SpeciesOfKey(int key) => key & 0xFFFF;
    public static int FormOfKey(int key) => key >>> 16;

    public IEnumerable<int> SeenSpecies() => Members(Seen);
    public IEnumerable<int> CaughtSpecies() => Members(Caught);

    private static bool Valid(int species) => species is >= 1 and <= MaxSpecies;

    private static void Set(byte[] bits, int species)
    {
        if (Valid(species)) bits[species >> 3] |= (byte)(1 << (species & 7));
    }

    private static IEnumerable<int> Members(string base64)
    {
        byte[] bits;
        try { bits = Convert.FromBase64String(base64 ?? ""); }
        catch (FormatException) { yield break; }
        for (var species = 1; species <= MaxSpecies && (species >> 3) < bits.Length; species++)
            if ((bits[species >> 3] & (1 << (species & 7))) != 0) yield return species;
    }
}

/// <summary>Who told the National Pokédex about a species: one playthrough, or the Bank.</summary>
/// <param name="Id">The playthrough's key (see <see cref="NationalDex.GameKey"/>), or <see cref="NationalDex.BankId"/>.</param>
/// <param name="Label">The game as the shelf names it ("HeartGold").</param>
/// <param name="Trainer">The trainer's name, to tell two playthroughs of one game apart.</param>
public sealed record NationalDexSource(string Id, string Label, int Generation, string Trainer = "");

/// <summary>
/// One playthrough as the National Pokédex remembers it: when each species was first recorded
/// as seen or caught in it (unix seconds), and the alternate forms it was first seen holding.
/// Mutable on purpose: the store changes it under its own lock.
/// </summary>
public sealed class NationalDexGame
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Trainer { get; set; } = "";
    public int Generation { get; set; }
    public long FirstRead { get; set; }
    public long LastRead { get; set; }
    public Dictionary<int, long> Seen { get; set; } = [];
    public Dictionary<int, long> Caught { get; set; } = [];
    public Dictionary<int, long> Forms { get; set; } = [];

    public bool IsBank => Id == NationalDex.BankId;
}

/// <summary>The persisted National Pokédex: every playthrough read so far, and the ones the player left out.</summary>
public sealed class NationalDexBook
{
    public int Version { get; set; } = 1;
    public List<NationalDexGame> Games { get; set; } = [];
    public List<string> Excluded { get; set; } = [];
}

public enum NationalDexState { Missing, Seen, Caught }

/// <summary>When and where a species was first recorded.</summary>
public sealed record NationalDexFirst(NationalDexGame Game, DateTimeOffset At);

/// <summary>One playthrough's word on one species.</summary>
public sealed record NationalDexSighting(NationalDexGame Game, bool Caught, DateTimeOffset At);

/// <summary>One species of the National Pokédex.</summary>
/// <param name="Sightings">Every playthrough that saw or caught it, caught first then oldest first.</param>
/// <param name="Forms">Alternate forms (form numbers &gt; 0) any of your games or the Bank ever held.</param>
public sealed record NationalDexEntry(
    int Species,
    int Generation,
    NationalDexState State,
    NationalDexFirst? FirstSeen,
    NationalDexFirst? FirstCaught,
    IReadOnlyList<NationalDexSighting> Sightings,
    IReadOnlyList<int> Forms,
    bool EverInBank);

/// <summary>One generation's count.</summary>
public sealed record NationalDexSegment(int Generation, int Seen, int Caught, int Total);

public sealed record NationalDexReport(IReadOnlyList<NationalDexEntry> Entries, IReadOnlyList<NationalDexSegment> Segments)
{
    public int Total => Entries.Count;
    public int Seen => Entries.Count(e => e.State != NationalDexState.Missing);
    public int Caught => Entries.Count(e => e.State == NationalDexState.Caught);
}

/// <summary>
/// The National Pokédex: the union of every Pokédex you ever had. Each time a save is read
/// (scanned, opened) its seen and caught flags are merged in per playthrough, with the moment
/// each species was first recorded. It only grows: a later reading never takes a species back,
/// even when the save itself lost it (a new game on the same cartridge is another playthrough).
/// The only ways down are the player's own: leave one game out, or start over.
/// </summary>
public static class NationalDex
{
    public const string BankId = "bank";

    /// <summary>
    /// The key of a playthrough: the generation, trainer name and ID, so the same game read from
    /// a linked folder, a single file or a backup copy is one playthrough, and a new game on the
    /// same cartridge is another. Without a trainer name the file itself is the key.
    /// </summary>
    public static string GameKey(int generation, string? trainer, int trainerId, string documentId) =>
        string.IsNullOrWhiteSpace(trainer)
            ? "file:" + documentId
            : $"g{generation}|{trainer.Trim()}|{trainerId}";

    /// <summary>
    /// Merges one reading into the book. Returns whether anything was added (the store writes only then).
    /// A left-out game is never merged; flags already recorded keep their first date.
    /// </summary>
    public static bool Merge(NationalDexBook book, NationalDexSource source, SaveDexDigest digest, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(digest);
        if (string.IsNullOrWhiteSpace(source.Id) || book.Excluded.Contains(source.Id, StringComparer.Ordinal)) return false;
        var at = now.ToUnixTimeSeconds();
        var changed = false;
        var game = book.Games.FirstOrDefault(g => g.Id == source.Id);
        if (game is null)
        {
            game = new NationalDexGame { Id = source.Id, FirstRead = at };
            book.Games.Add(game);
            changed = true;
        }
        // The shelf's newest name for the game; an empty label never replaces a known one.
        if (source.Label.Length > 0 && game.Label != source.Label) { game.Label = source.Label; changed = true; }
        if (source.Trainer.Length > 0 && game.Trainer != source.Trainer) { game.Trainer = source.Trainer; changed = true; }
        if (source.Generation > 0 && game.Generation != source.Generation) { game.Generation = source.Generation; changed = true; }
        foreach (var species in digest.SeenSpecies()) changed |= game.Seen.TryAdd(species, at);
        foreach (var species in digest.CaughtSpecies())
        {
            changed |= game.Seen.TryAdd(species, at);
            changed |= game.Caught.TryAdd(species, at);
        }
        foreach (var key in digest.Forms) changed |= game.Forms.TryAdd(key, at);
        if (changed) game.LastRead = at;
        return changed;
    }

    /// <summary>Leaves a game out: what it brought is forgotten and it is never merged again (until counted back).</summary>
    public static bool Exclude(NationalDexBook book, string id)
    {
        ArgumentNullException.ThrowIfNull(book);
        var removed = book.Games.RemoveAll(g => g.Id == id) > 0;
        if (book.Excluded.Contains(id, StringComparer.Ordinal)) return removed;
        book.Excluded.Add(id);
        return true;
    }

    /// <summary>Counts a left-out game again from its next reading on.</summary>
    public static bool Include(NationalDexBook book, string id)
    {
        ArgumentNullException.ThrowIfNull(book);
        return book.Excluded.RemoveAll(e => e == id) > 0;
    }

    /// <summary>
    /// Two books as one (another device's copy, an imported archive): every game of both, each
    /// species with the earlier of its two dates, and a game left out on either side stays out.
    /// Returns whether <paramref name="into"/> changed.
    /// </summary>
    public static bool Union(NationalDexBook into, NationalDexBook other)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(other);
        var changed = false;
        foreach (var id in other.Excluded ?? [])
            if (id is not null && !into.Excluded.Contains(id, StringComparer.Ordinal)) changed |= Exclude(into, id);
        foreach (var theirs in other.Games ?? [])
        {
            if (theirs is null || string.IsNullOrWhiteSpace(theirs.Id) || into.Excluded.Contains(theirs.Id, StringComparer.Ordinal)) continue;
            var mine = into.Games.FirstOrDefault(g => g.Id == theirs.Id);
            if (mine is null)
            {
                mine = new NationalDexGame { Id = theirs.Id, Label = theirs.Label ?? "", Trainer = theirs.Trainer ?? "", Generation = theirs.Generation, FirstRead = theirs.FirstRead, LastRead = theirs.LastRead };
                into.Games.Add(mine);
                changed = true;
            }
            if (mine.Label.Length == 0 && !string.IsNullOrEmpty(theirs.Label)) { mine.Label = theirs.Label; changed = true; }
            changed |= Earliest(mine.Seen, theirs.Seen);
            changed |= Earliest(mine.Caught, theirs.Caught);
            changed |= Earliest(mine.Forms, theirs.Forms);
            foreach (var species in mine.Caught.Keys) changed |= mine.Seen.TryAdd(species, mine.Caught[species]);
            if (theirs.FirstRead > 0 && (mine.FirstRead == 0 || theirs.FirstRead < mine.FirstRead)) { mine.FirstRead = theirs.FirstRead; changed = true; }
            if (theirs.LastRead > mine.LastRead) { mine.LastRead = theirs.LastRead; changed = true; }
        }
        return changed;
    }

    private static bool Earliest(Dictionary<int, long> mine, Dictionary<int, long>? theirs)
    {
        var changed = false;
        foreach (var (key, at) in theirs ?? [])
        {
            if (mine.TryGetValue(key, out var known) && known <= at) continue;
            mine[key] = at;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// The National Pokédex over <paramref name="species"/> (the national dex numbers in scope).
    /// "First" is the earliest recording; games recorded at the same moment (the first scan reads
    /// them all at once) are ordered oldest generation first, as a Gen I to IX challenge plays them.
    /// </summary>
    public static NationalDexReport Compute(NationalDexBook book, IEnumerable<int> species)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(species);
        var games = book.Games.Where(g => !book.Excluded.Contains(g.Id, StringComparer.Ordinal)).ToList();
        var formsOf = games.SelectMany(g => g.Forms.Keys).Distinct()
            .ToLookup(SaveDexDigest.SpeciesOfKey, SaveDexDigest.FormOfKey);
        var entries = new List<NationalDexEntry>();
        foreach (var id in species.Distinct().Order())
        {
            var sightings = new List<NationalDexSighting>();
            NationalDexFirst? firstSeen = null, firstCaught = null;
            var forms = new SortedSet<int>(formsOf[id]);
            var inBank = false;
            foreach (var game in games)
            {
                var caught = game.Caught.TryGetValue(id, out var caughtAt);
                var seen = game.Seen.TryGetValue(id, out var seenAt) || caught;
                if (!seen) continue;
                if (!game.Seen.ContainsKey(id)) seenAt = caughtAt;
                if (game.IsBank) inBank = true;
                sightings.Add(new NationalDexSighting(game, caught, DateTimeOffset.FromUnixTimeSeconds(caught ? caughtAt : seenAt)));
                if (Earlier(seenAt, game, firstSeen)) firstSeen = new NationalDexFirst(game, DateTimeOffset.FromUnixTimeSeconds(seenAt));
                if (caught && Earlier(caughtAt, game, firstCaught)) firstCaught = new NationalDexFirst(game, DateTimeOffset.FromUnixTimeSeconds(caughtAt));
            }
            var state = firstCaught is not null ? NationalDexState.Caught : firstSeen is not null ? NationalDexState.Seen : NationalDexState.Missing;
            entries.Add(new NationalDexEntry(id, OriginDex.IntroGeneration(id), state, firstSeen, firstCaught,
                [.. sightings.OrderByDescending(s => s.Caught).ThenBy(s => s.At).ThenBy(s => Order(s.Game))], [.. forms], inBank));
        }
        var segments = entries.GroupBy(e => e.Generation).OrderBy(g => g.Key)
            .Select(g => new NationalDexSegment(g.Key, g.Count(e => e.State != NationalDexState.Missing), g.Count(e => e.State == NationalDexState.Caught), g.Count()))
            .ToList();
        return new NationalDexReport(entries, segments);
    }

    private static bool Earlier(long at, NationalDexGame game, NationalDexFirst? best)
    {
        if (best is null) return true;
        var bestAt = best.At.ToUnixTimeSeconds();
        if (at != bestAt) return at < bestAt;
        var order = Order(game).CompareTo(Order(best.Game));
        // The same moment and generation: by name, so the answer never depends on reading order.
        return order != 0 ? order < 0 : string.CompareOrdinal(game.Label, best.Game.Label) < 0;
    }

    /// <summary>Games before the Bank, older generations first.</summary>
    private static int Order(NationalDexGame game) => game.IsBank ? 100 : game.Generation <= 0 ? 50 : game.Generation;

    /// <summary>How many species a game brought (seen, caught), for the games list.</summary>
    public static (int Seen, int Caught) Tally(NationalDexGame game) =>
        (game.Seen.Keys.Union(game.Caught.Keys).Count(), game.Caught.Count);

    /// <summary>"HeartGold · Lyra", "Bank".</summary>
    public static string Describe(NationalDexGame game) =>
        game.IsBank ? "Bank" : game.Trainer.Length > 0 ? $"{(game.Label.Length > 0 ? game.Label : "A game")} · {game.Trainer}" : game.Label.Length > 0 ? game.Label : "A game";
}
