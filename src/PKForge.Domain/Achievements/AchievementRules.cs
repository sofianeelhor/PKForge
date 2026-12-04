using System.Globalization;

namespace PKForge.Domain.Achievements;

/// <summary>
/// The rules of the achievement book, pure: evaluating facts against the catalog (it only adds),
/// merging two books (a union), progress, and the ledger's mutators (each says whether anything
/// changed, so the store writes only then).
/// </summary>
public static class AchievementRules
{
    /// <summary>Hearts that make a best friend.</summary>
    public const int FullHearts = 5;

    // ── Evaluate ────────────────────────────────────────────────────────────

    /// <summary>
    /// Records every achievement <paramref name="facts"/> now reach that the book does not hold yet,
    /// and the catalog version seen. Nothing is ever taken back: an unlock stays when its facts fall.
    /// Retired achievements are no longer earned.
    /// </summary>
    public static AchievementEvaluation Evaluate(AchievementBook book, AchievementFacts facts, DateTimeOffset now, bool hardcore,
        IReadOnlyList<AchievementDefinition>? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(facts);
        catalog ??= AchievementCatalog.All;
        var version = catalog.Count == 0 ? 0 : catalog.Max(a => a.Since);
        var seen = book.CatalogSeen;
        var firstRun = seen == 0;
        var unlocked = new List<AchievementUnlocked>();
        foreach (var achievement in catalog)
        {
            if (achievement.Retired || book.Unlocks.ContainsKey(achievement.Id)) continue;
            if (Value(achievement, facts) < achievement.Target) continue;
            book.Unlocks[achievement.Id] = new AchievementUnlock { At = now.ToUnixTimeSeconds(), Hardcore = hardcore, CatalogVersion = version };
            unlocked.Add(new AchievementUnlocked(achievement, DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()), hardcore));
        }
        int arrived = 0, alreadyEarned = 0;
        if (version > seen)
        {
            // Said once, when a newer catalog is first evaluated: how many came, and how many of
            // those what the player had already done earned at once.
            if (!firstRun)
            {
                var fresh = catalog.Where(a => a.Since > seen && !a.Retired).ToList();
                arrived = fresh.Count;
                alreadyEarned = fresh.Count(a => unlocked.Any(u => u.Definition.Id == a.Id));
            }
            book.CatalogSeen = version;
        }
        if (unlocked.Count == 0 && arrived == 0) return AchievementEvaluation.None;
        // The rewards these unlocks completed: each asks for one of them, and now has all it asks for.
        var rewards = AchievementRewards.CompletedBy(unlocked.Select(u => u.Definition.Id), book.Unlocks.ContainsKey);
        return new AchievementEvaluation(unlocked, arrived, alreadyEarned, firstRun) { Rewards = rewards };
    }

    /// <summary>The raw progress of one achievement, never below zero.</summary>
    public static long Value(AchievementDefinition achievement, AchievementFacts facts) => Math.Max(0, achievement.Progress(facts));

    // ── Progress ────────────────────────────────────────────────────────────

    /// <summary>Every achievement of the catalog, with its progress clamped to the target (the target once earned).</summary>
    public static IReadOnlyList<AchievementProgress> Progress(AchievementBook book, AchievementFacts facts, IReadOnlyList<AchievementDefinition>? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(facts);
        catalog ??= AchievementCatalog.All;
        var list = new List<AchievementProgress>(catalog.Count);
        foreach (var achievement in catalog)
        {
            var earned = book.Unlocks.GetValueOrDefault(achievement.Id);
            // Retired and not earned: it is no longer shown.
            if (achievement.Retired && earned is null) continue;
            var value = earned is not null ? achievement.Target : Math.Min(achievement.Target, Value(achievement, facts));
            list.Add(new AchievementProgress(achievement, value, earned is null ? null : DateTimeOffset.FromUnixTimeSeconds(earned.At), earned?.Hardcore ?? false));
        }
        return list;
    }

    // ── Union ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Two books as one (another device's copy, an archive): every unlock of both with its earlier
    /// date, per-device counters at their larger side, every walk, park day and legend of both, and
    /// every high at its higher value. Idempotent and the same either way round. Returns whether
    /// <paramref name="into"/> changed.
    /// </summary>
    public static bool Union(AchievementBook into, AchievementBook other)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(other);
        var changed = false;
        if (other.Version > into.Version) { into.Version = other.Version; changed = true; }
        if (other.CatalogSeen > into.CatalogSeen) { into.CatalogSeen = other.CatalogSeen; changed = true; }
        foreach (var (id, theirs) in other.Unlocks ?? [])
        {
            if (string.IsNullOrWhiteSpace(id) || theirs is null) continue;
            if (!into.Unlocks.TryGetValue(id, out var mine))
            {
                into.Unlocks[id] = Copy(theirs);
                changed = true;
            }
            else if (Earlier(theirs, mine))
            {
                into.Unlocks[id] = Copy(theirs);
                changed = true;
            }
        }
        var ledger = into.Ledger;
        var them = other.Ledger ?? new ActivityLedger();
        changed |= Max(ledger.Steps, them.Steps);
        changed |= Max(ledger.Befriended, them.Befriended);
        changed |= Max(ledger.ShinyBefriended, them.ShinyBefriended);
        changed |= Max(ledger.BondHigh, them.BondHigh);
        foreach (var (day, hardcore) in them.ParkDays ?? [])
        {
            if (string.IsNullOrWhiteSpace(day)) continue;
            if (!ledger.ParkDays.TryGetValue(day, out var mine)) { ledger.ParkDays[day] = hardcore; changed = true; }
            else if (hardcore && !mine) { ledger.ParkDays[day] = true; changed = true; }
        }
        changed |= AddAll(ledger.Legends, them.Legends);
        changed |= AddAll(ledger.NightDays, them.NightDays);
        changed |= AddAll(ledger.RealSkies, them.RealSkies);
        foreach (var (key, walk) in them.Walks ?? [])
            if (!string.IsNullOrWhiteSpace(key) && walk is not null) changed |= MergeWalk(ledger, key, walk);
        foreach (var (key, playthrough) in them.Playthroughs ?? [])
            if (!string.IsNullOrWhiteSpace(key) && playthrough is not null) changed |= MergePlaythrough(ledger, key, playthrough);
        return changed;
    }

    /// <summary>The earlier unlock wins; at the same second, Hardcore and then the older catalog, so the order of merging never matters.</summary>
    private static bool Earlier(AchievementUnlock theirs, AchievementUnlock mine) =>
        theirs.At != mine.At ? theirs.At < mine.At
        : theirs.Hardcore != mine.Hardcore ? theirs.Hardcore
        : theirs.CatalogVersion < mine.CatalogVersion;

    private static AchievementUnlock Copy(AchievementUnlock unlock) =>
        new() { At = unlock.At, Hardcore = unlock.Hardcore, CatalogVersion = unlock.CatalogVersion };

    /// <summary>Adds what <paramref name="theirs"/> has that <paramref name="mine"/> lacks (a set kept as a list).</summary>
    private static bool AddAll(List<string> mine, List<string>? theirs)
    {
        var changed = false;
        foreach (var item in theirs ?? [])
            if (!string.IsNullOrWhiteSpace(item) && !mine.Contains(item, StringComparer.Ordinal)) { mine.Add(item); changed = true; }
        return changed;
    }

    private static bool Max<T>(Dictionary<string, T> mine, Dictionary<string, T>? theirs) where T : struct, IComparable<T>
    {
        var changed = false;
        foreach (var (key, value) in theirs ?? [])
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (mine.TryGetValue(key, out var known) && known.CompareTo(value) >= 0) continue;
            mine[key] = value;
            changed = true;
        }
        return changed;
    }

    // ── Ledger ──────────────────────────────────────────────────────────────

    /// <summary>Credits real steps to this device (already capped by <see cref="StepCredit"/>).</summary>
    public static bool CreditSteps(AchievementBook book, string device, long steps)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (steps <= 0 || string.IsNullOrWhiteSpace(device)) return false;
        book.Ledger.Steps[device] = book.Ledger.Steps.GetValueOrDefault(device) + steps;
        return true;
    }

    /// <summary>Real steps credited, every device together.</summary>
    public static long TotalSteps(AchievementBook book) => book.Ledger.Steps.Values.Sum();

    /// <summary>A walk brought home. A homecoming key counts once, however many times it is replayed.</summary>
    public static bool RecordWalk(AchievementBook book, string key, AchievementWalk walk)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(walk);
        if (string.IsNullOrWhiteSpace(key)) return false;
        return MergeWalk(book.Ledger, key, walk);
    }

    private static bool MergeWalk(ActivityLedger ledger, string key, AchievementWalk walk)
    {
        if (!ledger.Walks.TryGetValue(key, out var mine))
        {
            ledger.Walks[key] = new AchievementWalk { Course = walk.Course, Steps = walk.Steps, Catches = walk.Catches, Finds = walk.Finds, Hearts = walk.Hearts, At = walk.At };
            return true;
        }
        // The same homecoming seen twice (two devices, a replay): the larger reading of each value.
        var changed = false;
        if (walk.Steps > mine.Steps) { mine.Steps = walk.Steps; changed = true; }
        if (walk.Catches > mine.Catches) { mine.Catches = walk.Catches; changed = true; }
        if (walk.Finds > mine.Finds) { mine.Finds = walk.Finds; changed = true; }
        if (walk.Hearts > mine.Hearts) { mine.Hearts = walk.Hearts; changed = true; }
        if (walk.Course > mine.Course) { mine.Course = walk.Course; changed = true; }
        if (walk.At > 0 && (mine.At == 0 || walk.At < mine.At)) { mine.At = walk.At; changed = true; }
        return changed;
    }

    /// <summary>The key a park day is kept under.</summary>
    public static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A day with every park goal done. A day counts once; done in Hardcore once, it stays Hardcore.</summary>
    public static bool RecordParkDay(AchievementBook book, DateOnly day, bool hardcore)
    {
        ArgumentNullException.ThrowIfNull(book);
        var key = DayKey(day);
        if (book.Ledger.ParkDays.TryGetValue(key, out var known) && (known || !hardcore)) return false;
        book.Ledger.ParkDays[key] = hardcore || known;
        return true;
    }

    /// <summary>A legend witnessed. Only a legend that started on its own counts: a staged one (<paramref name="credit"/> false) never does.</summary>
    public static bool RecordLegend(AchievementBook book, ParkLegend legend, bool credit = true)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (!credit) return false;
        var name = legend.ToString();
        if (book.Ledger.Legends.Contains(name, StringComparer.Ordinal)) return false;
        book.Ledger.Legends.Add(name);
        return true;
    }

    /// <summary>A wild visitor befriended on this device.</summary>
    public static bool RecordBefriend(AchievementBook book, string device, bool shiny)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (string.IsNullOrWhiteSpace(device)) return false;
        book.Ledger.Befriended[device] = book.Ledger.Befriended.GetValueOrDefault(device) + 1;
        if (shiny) book.Ledger.ShinyBefriended[device] = book.Ledger.ShinyBefriended.GetValueOrDefault(device) + 1;
        return true;
    }

    /// <summary>A resident's hearts now: the ledger keeps the highest ever, and never lowers it.</summary>
    public static bool RecordBond(AchievementBook book, string resident, int hearts)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (string.IsNullOrWhiteSpace(resident) || hearts <= 0) return false;
        hearts = Math.Min(hearts, FullHearts);
        if (book.Ledger.BondHigh.TryGetValue(resident, out var known) && known >= hearts) return false;
        book.Ledger.BondHigh[resident] = hearts;
        return true;
    }

    /// <summary>One reading of a playthrough: each value rises to the best ever read, champion stays champion.</summary>
    public static bool RecordPlaythrough(AchievementBook book, AchievementPlaythrough reading)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(reading);
        if (string.IsNullOrWhiteSpace(reading.Key)) return false;
        return MergePlaythrough(book.Ledger, reading.Key, new AchievementPlaythroughRecord
        {
            Game = reading.Game, Generation = reading.Generation, Badges = reading.Badges, Champion = reading.Champion, BestStreak = reading.BestStreak,
        });
    }

    private static bool MergePlaythrough(ActivityLedger ledger, string key, AchievementPlaythroughRecord theirs)
    {
        if (!ledger.Playthroughs.TryGetValue(key, out var mine))
        {
            ledger.Playthroughs[key] = new AchievementPlaythroughRecord
            {
                Game = theirs.Game ?? "", Generation = theirs.Generation, Badges = theirs.Badges, Champion = theirs.Champion, BestStreak = theirs.BestStreak,
                Money = theirs.Money, Edited = theirs.Edited,
            };
            return true;
        }
        var changed = false;
        // A name only fills an empty one, or settles two by order, so merging is the same either way round.
        var game = theirs.Game ?? "";
        if (game.Length > 0 && (mine.Game.Length == 0 || string.CompareOrdinal(game, mine.Game) > 0)) { mine.Game = game; changed = true; }
        if (theirs.Generation > mine.Generation) { mine.Generation = theirs.Generation; changed = true; }
        if (theirs.Badges > mine.Badges) { mine.Badges = theirs.Badges; changed = true; }
        if (theirs.Champion && !mine.Champion) { mine.Champion = true; changed = true; }
        if (theirs.BestStreak > mine.BestStreak) { mine.BestStreak = theirs.BestStreak; changed = true; }
        if (theirs.Money > mine.Money) { mine.Money = theirs.Money; changed = true; }
        if (theirs.Edited && !mine.Edited) { mine.Edited = true; changed = true; }
        return changed;
    }

    /// <summary>The most money any game's purse holds: 999,999 on Game Boy saves (Generations I and II keep
    /// it in six decimal digits), 9,999,999 elsewhere (Generations III and IV stop at 999,999 too, but
    /// hacks of them such as Elite Redux reach 9,999,999). A reading above it is not a game's own.</summary>
    public static long MoneyCap(int generation) => generation is 1 or 2 ? 999_999 : 9_999_999;

    /// <summary>
    /// Money read on opening a save PKForge had never written, for its playthrough: the purse keeps the
    /// most ever read. A playthrough PKForge has written is not read again (its money may be an edit),
    /// and a reading above <see cref="MoneyCap"/> is no game's own and counts for nothing.
    /// </summary>
    public static bool RecordPurse(AchievementBook book, string key, string game, int generation, long money)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (string.IsNullOrWhiteSpace(key) || money <= 0 || money > MoneyCap(generation)) return false;
        if (book.Ledger.Playthroughs.TryGetValue(key, out var known) && known.Edited) return false;
        return MergePlaythrough(book.Ledger, key, new AchievementPlaythroughRecord { Game = game ?? "", Generation = generation, Money = money });
    }

    /// <summary>PKForge wrote a save of this playthrough: its purse stays as it was, never read again.</summary>
    public static bool MarkEdited(AchievementBook book, string key, string game, int generation)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (string.IsNullOrWhiteSpace(key)) return false;
        return MergePlaythrough(book.Ledger, key, new AchievementPlaythroughRecord { Game = game ?? "", Generation = generation, Edited = true });
    }

    /// <summary>A night the park was in front 3 minutes between midnight and 04:00 (<see cref="ParkNight"/>). A night counts once.</summary>
    public static bool RecordNight(AchievementBook book, DateOnly night)
    {
        ArgumentNullException.ThrowIfNull(book);
        var key = DayKey(night);
        if (book.Ledger.NightDays.Contains(key, StringComparer.Ordinal)) return false;
        book.Ledger.NightDays.Add(key);
        return true;
    }

    /// <summary>A real-weather sky the park showed while in front. Each sky counts once.</summary>
    public static bool RecordRealSky(AchievementBook book, RealSky sky)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (!Enum.IsDefined(sky)) return false;
        var name = sky.ToString();
        if (book.Ledger.RealSkies.Contains(name, StringComparer.Ordinal)) return false;
        book.Ledger.RealSkies.Add(name);
        return true;
    }

    /// <summary>
    /// What a museum reading says about a playthrough: its badges, whether it reached the Hall of
    /// Fame, and its best battle facility streak.
    /// </summary>
    public static AchievementPlaythrough Playthrough(string key, string game, int generation, MuseumReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var hall = new MuseumHall(key, ShortGame(game), generation, "", 0, 0, reading, 0, 0, 0, 0, null);
        return new AchievementPlaythrough(key, hall.Game, generation, hall.BadgesEarned, hall.IsChampion, BestStreak(reading.Records));
    }

    /// <summary>The best streak a save keeps at a battle facility (total wins are not a streak).</summary>
    public static int BestStreak(IEnumerable<MuseumRecord> records) =>
        records.Where(r => r.Facility.StartsWith("Battle ", StringComparison.Ordinal)
                && !r.Label.Equals("Wins", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Value).DefaultIfEmpty().Max();

    /// <summary>"HeartGold", as the shelf's labels say it without "Pokémon " in front.</summary>
    public static string ShortGame(string label) =>
        label.StartsWith("Pokémon ", StringComparison.Ordinal) && label.Length > "Pokémon ".Length ? label["Pokémon ".Length..] : label;

    // ── Facts from the ledger ───────────────────────────────────────────────

    /// <summary>
    /// <paramref name="facts"/> with the ledger's view added: steps, walks, park days, bonds,
    /// befriends, legends and playthroughs.
    /// </summary>
    public static AchievementFacts WithLedger(AchievementFacts facts, ActivityLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(ledger);
        var walks = ledger.Walks.Values;
        var perCourse = new Dictionary<int, long>();
        foreach (var walk in walks) perCourse[walk.Course] = perCourse.GetValueOrDefault(walk.Course) + walk.Steps;
        var legends = new HashSet<ParkLegend>();
        foreach (var name in ledger.Legends)
            if (Enum.TryParse<ParkLegend>(name, out var legend) && Enum.IsDefined(legend)) legends.Add(legend);
        var skies = new HashSet<RealSky>();
        foreach (var name in ledger.RealSkies)
            if (Enum.TryParse<RealSky>(name, out var sky) && Enum.IsDefined(sky) && sky.ToString() == name) skies.Add(sky);
        return facts with
        {
            Steps = ledger.Steps.Values.Sum(),
            Walks = ledger.Walks.Count,
            LongestWalk = walks.Select(w => w.Steps).DefaultIfEmpty().Max(),
            RadarCatches = walks.Sum(w => w.Catches),
            CoursesWalked = perCourse.Where(c => c.Value >= AchievementCatalog.CourseSteps).Select(c => c.Key).ToHashSet(),
            BuddyWalk = walks.Any(w => w.Steps >= AchievementCatalog.LongWalk && w.Hearts >= FullHearts),
            ParkDays = ledger.ParkDays.Count,
            HardcoreParkDays = ledger.ParkDays.Count(d => d.Value),
            BestBond = ledger.BondHigh.Values.DefaultIfEmpty().Max(),
            FiveHeartResidents = ledger.BondHigh.Values.Count(h => h >= FullHearts),
            Befriended = ledger.Befriended.Values.Sum(),
            ShinyBefriended = ledger.ShinyBefriended.Values.Sum(),
            Legends = legends,
            Playthroughs = [.. ledger.Playthroughs.Select(p => new AchievementPlaythrough(p.Key, p.Value.Game, p.Value.Generation, p.Value.Badges, p.Value.Champion, p.Value.BestStreak,
                Math.Clamp(p.Value.Money, 0, MoneyCap(p.Value.Generation))))],
            NightOwlDays = ledger.NightDays.Distinct(StringComparer.Ordinal).Count(),
            RealSkies = skies,
        };
    }
}
