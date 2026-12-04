using System.Diagnostics;
using PKForge.Domain;
using PKForge.Domain.Achievements;
using PKForge.Engine;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// The achievements while PKForge runs. Everything that can unlock one (a scan, the Bank, the
/// Item Bank, the National Pokédex, the ledger, coming back to the app) asks for an evaluation
/// with <see cref="Request"/>; the requests of a moment become one, run 1.5 s later on a serial
/// background queue. The ledger's hooks (real steps, walks brought home, park days, befriends,
/// legends, bonds, playthroughs) credit what just happened on the same queue: never on the UI
/// thread, and the book is written only when something changed.
/// </summary>
public sealed class AchievementService(AchievementStore store, IServiceProvider services)
{
    /// <summary>Set once this device's first evaluation has been seeded from what it already holds.</summary>
    public const string BackfilledKey = DataTransfer.AchievementDevicePrefix + "backfilled.v1";

    /// <summary>Today's time with the Poképark in front ("yyyy-MM-dd|ms").</summary>
    public const string ParkForegroundKey = DataTransfer.AchievementDevicePrefix + "park-foreground";

    /// <summary>Tonight's time with the Poképark in front between midnight and 04:00 ("yyyy-MM-dd|ms").</summary>
    public const string ParkNightKey = DataTransfer.AchievementDevicePrefix + "park-night";

    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private Task _tail = Task.CompletedTask;
    private Timer? _debounce;
    private bool _started, _listening;
    private AchievementFactsBuilder? _builder;
    private AchievementFacts _facts = AchievementFacts.Empty;
    private StepClock? _lastCount;
    private ParkForeground? _park;
    private (DateOnly Day, bool Hardcore)? _parkDayWaiting;
    private ParkNight? _night;
    private long? _nightSince;
    private DateOnly? _nightCredited;
    private readonly HashSet<RealSky> _skiesCredited = [];

    /// <summary>The service, when the app is up (the step service and static helpers reach it here).</summary>
    public static AchievementService? Current => IPlatformApplication.Current?.Services.GetService<AchievementService>();

    public AchievementStore Store => store;

    /// <summary>
    /// Raised (on the queue's thread) after an evaluation that earned something, or met a newer
    /// catalog: what was earned, and how many achievements arrived with it.
    /// </summary>
    public event Action<AchievementEvaluation>? Unlocked;

    /// <summary>Every achievement with its progress, as of the last evaluation. Cheap: nothing is read but the book.</summary>
    public IReadOnlyList<AchievementProgress> Progress() => AchievementRules.Progress(store.Read(), Volatile.Read(ref _facts));

    /// <summary>Waits for the work already asked for (a screen reads after it).</summary>
    public Task WhenIdle()
    {
        lock (_gate) return _tail.ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>
    /// Starts listening, 5 s after Home first appears: the first evaluation then runs (after this
    /// device's backfill the first time), and every change of a source asks for another.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(StartDelay).ConfigureAwait(false);
            try
            {
                services.GetRequiredService<NationalDexStore>().Changed += () => Request("dex");
                services.GetRequiredService<IBankService>().Changed += () => Request("bank");
                services.GetRequiredService<ItemBankStore>().Changed += () => Request("item bank");
                store.Changed += () => Request("book");
                App.Resumed += () => Request("resume");
                // The backfill goes first: no evaluation runs before it, whatever asked meanwhile.
                Enqueue("backfill", Backfill);
                lock (_gate) _listening = true;
                Request("startup");
            }
            catch (Exception error) when (error is InvalidOperationException or IOException)
            {
                AppLog.Warn("achievements", $"The achievements could not start: {error.Message}");
            }
        });
    }

    /// <summary>Asks for an evaluation; requests within 1.5 s of each other are one. Before the start
    /// delay is over nothing runs: the startup evaluation covers what was asked.</summary>
    public void Request(string reason)
    {
        lock (_gate)
        {
            if (!_listening) return;
            _debounce ??= new Timer(_ => Enqueue("evaluate", Evaluate));
            _debounce.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private AchievementFactsBuilder Builder() => _builder ??= services.GetRequiredService<AchievementFactsBuilder>();

    private bool Evaluate()
    {
        var watch = Stopwatch.StartNew();
        var facts = Builder().Build(store.Read().Ledger);
        Volatile.Write(ref _facts, facts);
        var built = watch.Elapsed.TotalMilliseconds;
        var result = AchievementEvaluation.None;
        var hardcore = HardcoreMode.IsOn;
        store.Update(book =>
        {
            var seen = book.CatalogSeen;
            result = AchievementRules.Evaluate(book, facts, DateTimeOffset.UtcNow, hardcore);
            return result.Unlocked.Count > 0 || book.CatalogSeen != seen;
        });
        PerfTrace.Log("achievements.facts", built);
        PerfTrace.Log("achievements.evaluate", watch);
        if (result.IsEmpty) return false;
        AppLog.Info("achievements", $"Earned {result.Unlocked.Count}: {string.Join(", ", result.Unlocked.Select(u => u.Definition.Id))}");
        Unlocked?.Invoke(result);
        return true;
    }

    /// <summary>
    /// This device's first run: real steps already walked with the Pokéwalker (what other devices'
    /// steps in the book do not already hold) and every resident's hearts. Park days, legends and
    /// befriends start at zero: nothing kept them before.
    /// </summary>
    private bool Backfill()
    {
        if (Preferences.Default.Get(BackfilledKey, false)) return false;
        var walker = PokewalkerStrolls.Read();
        var care = services.GetService<PokeparkCareStore>()?.Load() ?? [];
        var device = DeviceId;
        var changed = store.Update(book =>
        {
            var grew = false;
            grew |= AchievementRules.CreditSteps(book, device, Math.Max(0, walker.LifetimeSteps - AchievementRules.TotalSteps(book)));
            foreach (var resident in care) grew |= AchievementRules.RecordBond(book, resident.Id, resident.Hearts());
            return grew;
        });
        Preferences.Default.Set(BackfilledKey, true);
        return changed;
    }

    // ── Ledger hooks ────────────────────────────────────────────────────────

    /// <summary>
    /// The Pokéwalker just counted <paramref name="steps"/> new real steps (0 when it only moved its
    /// anchor). Credited up to 4 a second of elapsed realtime since the last count.
    /// </summary>
    public void CreditSteps(long steps)
    {
        var now = Clock();
        long credited;
        lock (_gate)
        {
            credited = StepCredit.Allowed(steps, _lastCount, now);
            _lastCount = now;
        }
        if (credited <= 0) return;
        var device = DeviceId;
        Enqueue("steps", () => store.Update(book => AchievementRules.CreditSteps(book, device, credited)));
    }

    /// <summary>A walk was brought home (the same homecoming twice counts once).</summary>
    public void RecordWalk(WalkerPendingHome home)
    {
        var walk = home.Walk;
        var steps = StepCredit.WalkSteps(home.Home.Steps, walk.Started, DateTimeOffset.Now);
        Enqueue("walk", () =>
        {
            var hearts = services.GetService<PokeparkCareStore>()?.Load().FirstOrDefault(c => c.Id == walk.ResidentId)?.Hearts() ?? 0;
            var record = new AchievementWalk
            {
                Course = walk.Course, Steps = steps, Catches = home.Home.Catches.Count, Finds = home.Home.Items.Count,
                Hearts = hearts, At = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
            return store.Update(book => AchievementRules.RecordWalk(book, home.Key, record));
        });
    }

    /// <summary>The Poképark came to the front.</summary>
    public void ParkShown()
    {
        lock (_gate)
        {
            _park = LoadPark().Shown(Today, Environment.TickCount64);
            _nightSince = Environment.TickCount64;
        }
    }

    /// <summary>The Poképark left the front: its time is kept for today (and tonight), and a full day waiting for it is credited.</summary>
    public void ParkHidden()
    {
        ParkForeground park;
        lock (_gate) _park = park = LoadPark().Hidden(Today, Environment.TickCount64);
        Preferences.Default.Set(ParkForegroundKey, $"{AchievementRules.DayKey(park.Day)}|{park.Milliseconds}");
        FoldNight(stillShown: false);
        TryCreditParkDay();
    }

    /// <summary>
    /// The Poképark is in front (every half minute): tonight's time is counted, and the real sky it
    /// shows, if any (<see cref="ParkRealWeather.RealSkyShown"/>: never a sky the player picked nor
    /// the park's own weather), is credited to the Weather Watcher.
    /// </summary>
    public void ParkTick(RealSky? realSky)
    {
        FoldNight(stillShown: true);
        if (realSky is not { } sky) return;
        lock (_gate)
        {
            if (!_skiesCredited.Add(sky)) return;
        }
        Enqueue("real sky", () => store.Update(book => AchievementRules.RecordRealSky(book, sky)));
    }

    // The span in front since the last fold goes to tonight's count (measured on the monotonic clock,
    // placed on the wall clock); a night with 3 minutes of it is credited once.
    private void FoldNight(bool stillShown)
    {
        ParkNight night;
        bool credit;
        lock (_gate)
        {
            if (_nightSince is not { } since) return;
            var clock = Environment.TickCount64;
            night = _night = LoadNight().Add(DateTime.Now, clock - since);
            _nightSince = stillShown ? clock : null;
            credit = night.Enough && _nightCredited != night.Day;
            if (credit) _nightCredited = night.Day;
        }
        Preferences.Default.Set(ParkNightKey, $"{AchievementRules.DayKey(night.Day)}|{night.Milliseconds}");
        if (!credit) return;
        var day = night.Day;
        Enqueue("night", () => store.Update(book => AchievementRules.RecordNight(book, day)));
    }

    private ParkNight LoadNight()
    {
        if (_night is { } known) return known;
        var parts = Preferences.Default.Get(ParkNightKey, "").Split('|');
        if (parts.Length == 2 && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", out var day) && long.TryParse(parts[1], out var ms))
            return _night = new ParkNight(day, ms);
        return _night = new ParkNight(Today, 0);
    }

    /// <summary>Today's park goals were all done and rewarded. It counts once the park was in front 3 minutes today.</summary>
    public void RecordParkDay(DateOnly day)
    {
        lock (_gate) _parkDayWaiting = (day, HardcoreMode.IsOn);
        TryCreditParkDay();
    }

    private void TryCreditParkDay()
    {
        (DateOnly Day, bool Hardcore) waiting;
        lock (_gate)
        {
            if (_parkDayWaiting is not { } day || day.Day != Today) { _parkDayWaiting = null; return; }
            if (!LoadPark().Enough(Today, Environment.TickCount64)) return;
            waiting = day;
            _parkDayWaiting = null;
        }
        Enqueue("park day", () => store.Update(book => AchievementRules.RecordParkDay(book, waiting.Day, waiting.Hardcore)));
    }

    /// <summary>A wild visitor of the park was befriended.</summary>
    public void RecordBefriend(bool shiny)
    {
        var device = DeviceId;
        Enqueue("befriend", () => store.Update(book => AchievementRules.RecordBefriend(book, device, shiny)));
    }

    /// <summary>A park legend played; <paramref name="credit"/> is false for one started by hand (<see cref="ParkLife.StartLegend"/>).</summary>
    public void RecordLegend(ParkLegend legend, bool credit)
    {
        if (!credit) return;
        Enqueue("legend", () => store.Update(book => AchievementRules.RecordLegend(book, legend)));
    }

    /// <summary>The residents' care was saved: each one's hearts, of which the ledger keeps the highest.</summary>
    public void RecordBonds(IEnumerable<ParkCareState> residents)
    {
        var hearts = residents.Select(c => (c.Id, Hearts: c.Hearts())).Where(c => c.Hearts > 0).ToList();
        if (hearts.Count == 0) return;
        Enqueue("bond", () => store.Update(book =>
        {
            var changed = false;
            foreach (var (id, count) in hearts) changed |= AchievementRules.RecordBond(book, id, count);
            return changed;
        }));
    }

    /// <summary>A save just opened or written: its playthrough's badges, Hall of Fame and records, read here
    /// while the session is the opener's alone.</summary>
    public void ObserveOpen(PickedDocument document, ISaveEngineSession session)
    {
        var trainer = session.GetTrainer();
        var key = NationalDex.GameKey(session.Generation, trainer.Name, trainer.TID, document.DocumentId);
        var game = NationalDexService.KnownLabel(document.DocumentId) ?? session.GameNames.FirstOrDefault() ?? document.DisplayName;
        var playthrough = AchievementRules.Playthrough(key, game, session.Generation, MuseumService.Read(session));
        var money = (long)trainer.Money;
        var snapshot = session.Snapshot;
        var documentId = document.DocumentId;
        Enqueue("playthrough", () =>
        {
            // The purse is read only from a file PKForge has never written: after a write (this
            // callback also runs then) the playthrough is marked edited and its purse stays as it was.
            var written = WrittenByPkforge(documentId, snapshot);
            return store.Update(book =>
            {
                var changed = AchievementRules.RecordPlaythrough(book, playthrough);
                changed |= written
                    ? AchievementRules.MarkEdited(book, key, playthrough.Game, playthrough.Generation)
                    : AchievementRules.RecordPurse(book, key, playthrough.Game, playthrough.Generation, money);
                return changed;
            });
        });
    }

    /// <summary>
    /// Whether PKForge has ever written this save file: the write log (every write since it exists),
    /// or a restore point of the file (every write before it made one, and each file keeps its newest
    /// points). When either cannot be asked, the file counts as written.
    /// </summary>
    private bool WrittenByPkforge(string documentId, SaveSnapshot snapshot)
    {
        if (services.GetService<SaveWriteLog>() is not { } log || log.HasWritten(documentId)) return true;
        if (services.GetService<IBackupService>() is not { } backups) return true;
        try { return backups.ListAsync().AsTask().GetAwaiter().GetResult().Any(point => point.BelongsTo(documentId, snapshot)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return true;
        }
    }

    /// <summary>The museum just read every playthrough on the shelf.</summary>
    public void ObserveMuseum(IEnumerable<MuseumHall> halls)
    {
        var readings = halls.Select(h => AchievementRules.Playthrough(NationalDex.GameKey(h.Generation, h.Trainer, h.TrainerId, h.Key), h.Game, h.Generation, h.Reading)).ToList();
        if (readings.Count == 0) return;
        Enqueue("museum", () => store.Update(book =>
        {
            var changed = false;
            foreach (var reading in readings) changed |= AchievementRules.RecordPlaythrough(book, reading);
            return changed;
        }));
    }

    /// <summary>The shelf as a scan just found it.</summary>
    public void ObserveShelf(IReadOnlyList<DetectedSave> saves)
    {
        // On the queue: the builder brings the Bank, whose index is not read on the UI thread.
        Enqueue("scan", () =>
        {
            Builder().ObserveShelf(saves);
            return false;
        });
        Request("scan");
    }

    // ── Plumbing ────────────────────────────────────────────────────────────

    /// <summary>This device's id in the ledger (made the first time; never travels with an archive).</summary>
    private static string DeviceId
    {
        get
        {
            var id = Preferences.Default.Get(DataTransfer.AchievementDeviceKey, "");
            if (id.Length > 0) return id;
            id = Guid.NewGuid().ToString("N");
            Preferences.Default.Set(DataTransfer.AchievementDeviceKey, id);
            return id;
        }
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private static StepClock Clock() =>
#if ANDROID
        new(WalkerSteps.Boot, Android.OS.SystemClock.ElapsedRealtime());
#else
        new(null, Environment.TickCount64);
#endif

    // Today's park time: kept in memory, and in preferences when the park leaves the front.
    private ParkForeground LoadPark()
    {
        if (_park is { } known) return known;
        var stored = Preferences.Default.Get(ParkForegroundKey, "");
        var parts = stored.Split('|');
        if (parts.Length == 2 && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", out var day) && long.TryParse(parts[1], out var ms))
            return _park = new ParkForeground(day, ms, null);
        return _park = new ParkForeground(Today, 0, null);
    }

    private void Enqueue(string what, Func<bool> work)
    {
        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ =>
            {
                try { work(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
                {
                    AppLog.Warn("achievements", $"Achievements ({what}) failed: {error.Message}");
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
}
