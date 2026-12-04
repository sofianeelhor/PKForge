using System.Security.Cryptography;
using System.Text.Json;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// The PKForge Pokéwalker: one Poképark resident at a time on a stroll, its steps from the phone's
/// pedometer (<see cref="WalkerSteps"/>), the watts, the Poké Radar and Dowsing (<see cref="WalkerRules"/>),
/// and coming home: legal EXP and friendship written back as the Poképark daycare does (same
/// write-back setting, fingerprint check, restore point), catches to the Bank, finds to the Item
/// Bank. Kept in <c>walker/walk.json</c>, mirrored as <c>Walker/walk.json</c> in the PKForge folder.
/// </summary>
public sealed class PokewalkerStrolls(PokeparkService park, IBankService bank, ISaveEngine engine, ISaveSessionService saves,
    BoxBrowserViewModel boxes, ItemBankStore items)
{
    public static string Folder => Path.Combine(FileSystem.AppDataDirectory, "walker");
    public static string FilePath => Path.Combine(Folder, "walk.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // One lock for the whole process: the Pokéwalker screen and the step service
    // (WalkerStepService) write the same file.
    private static readonly Lock Gate = new();

    public WalkerState Load() => Read();

    public void Save(WalkerState state) => Write(state);

    /// <summary>The walk file as it is now (a fresh state when there is none or it is unreadable).</summary>
    public static WalkerState Read()
    {
        lock (Gate) return ReadLocked();
    }

    private static WalkerState ReadLocked()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<WalkerState>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>Writes the walk file atomically, and mirrors it to the PKForge folder a moment later.</summary>
    public static void Write(WalkerState state)
    {
        lock (Gate) AtomicFile.WriteText(FilePath, JsonSerializer.Serialize(state, Json));
        IPlatformApplication.Current?.Services.GetService<PkforgeFolder>()?.RequestSync(TimeSpan.FromSeconds(3));
    }

    /// <summary>
    /// Reads, changes and writes the walk file in one go, under the lock every write takes: a
    /// search or a homecoming saved meanwhile is never overwritten by an older copy. Nothing is
    /// written when <paramref name="change"/> returns the same instance. Returns the state now.
    /// </summary>
    public static WalkerState Update(Func<WalkerState, WalkerState> change)
    {
        WalkerState after;
        lock (Gate)
        {
            var before = ReadLocked();
            after = change(before);
            if (ReferenceEquals(after, before)) return before;
            AtomicFile.WriteText(FilePath, JsonSerializer.Serialize(after, Json));
        }
        IPlatformApplication.Current?.Services.GetService<PkforgeFolder>()?.RequestSync(TimeSpan.FromSeconds(3));
        return after;
    }

    /// <summary>
    /// <paramref name="state"/> counted up to a step counter <paramref name="reading"/> taken in this
    /// boot (<see cref="WalkerSteps.Boot"/>): the one rule every walk count goes through, the screen,
    /// the step service and the widget alike (<see cref="WalkerRules.Count"/>). A lower reading in
    /// the same boot is stale and adds nothing; only another boot is a restart.
    /// </summary>
    public static WalkerState Count(WalkerState state, long? reading) => WalkerRules.Count(state, reading, WalkerSteps.Boot);

    /// <summary>
    /// Counts <paramref name="reading"/> into the walk file and saves it, read, counted and written
    /// under the walk file's lock (<see cref="Update"/>), so no other writer's count is undone or
    /// counted twice. Returns the walk now, and whether it changed.
    /// </summary>
    public static (WalkerState State, bool Changed) CountSaved(long? reading)
    {
        var changed = false;
        long steps = 0;
        var state = Update(s =>
        {
            var counted = Count(s, reading);
            changed = !ReferenceEquals(counted, s);
            steps = counted.LifetimeSteps - s.LifetimeSteps;
            return counted;
        });
        // The achievements credit the real steps this count added (capped, see StepCredit).
        if (changed) AchievementService.Current?.CreditSteps(steps);
        return (state, changed);
    }

    /// <summary>
    /// Reads the step counter (when a walk counts from it: the sensor and the permission are checked
    /// anew each time, so a permission granted mid-walk starts counting) and counts it into the walk
    /// file (<see cref="CountSaved"/>).
    /// </summary>
    public static async Task<(WalkerState State, bool Changed)> CountSavedAsync()
    {
        var reading = await ReadIfWalkingAsync(await Task.Run(Read).ConfigureAwait(false)).ConfigureAwait(false);
        return await Task.Run(() => CountSaved(reading)).ConfigureAwait(false);
    }

    private static async Task<long?> ReadIfWalkingAsync(WalkerState state) =>
        state.Walk is null || WalkerSteps.Source != WalkerStepSource.Pedometer ? null
            : await WalkerSteps.ReadAsync(WalkerSteps.ReadTimeout).ConfigureAwait(false);

    /// <summary>The walk file with its steps counted, saved: what coming home and a sync start from.</summary>
    private static async Task<WalkerState> CountAndSaveAsync() => (await CountSavedAsync().ConfigureAwait(false)).State;

    /// <summary>Sends a resident on a walk on a course, anchored at the step counter's reading
    /// when it answers (otherwise at the first reading that comes).</summary>
    public async Task<WalkerState> StartAsync(ParkPokemon mon, WalkerCourse course)
    {
        await ResumeAsync();
        var source = await Task.Run(() => park.SourceOf(mon)).ConfigureAwait(false);
        var types = HabitatCatalog.TypesFor(mon.Species, mon.Form);
        var fingerprint = source is null ? null : Fingerprint(source.Data);
        var seed = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);
        var now = DateTimeOffset.Now;
        // The first reading anchors the new walk; started and anchored in one write under the lock.
        long? reading = WalkerSteps.Source == WalkerStepSource.Pedometer ? await WalkerSteps.ReadAsync(WalkerSteps.ReadTimeout).ConfigureAwait(false) : null;
        var state = await Task.Run(() => Update(s =>
            Count(WalkerRules.Start(s, course, mon.Id, mon.Name, mon.Species, mon.Form, mon.Shiny, fingerprint, types, seed, now), reading))).ConfigureAwait(false);
        // Started from the player's tap, with PKForge in front: Android lets the step service start.
        WalkerClosedCounting.Sync();
        return state;
    }

    /// <summary>The walk ends: catches to the Bank, finds to the Item Bank, EXP and friendship to
    /// the Pokémon when allowed. Returns what happened, in a few sentences. The walk is cleared in
    /// the same write that records the homecoming, before anything is banked, and every step is
    /// saved as it lands (<see cref="WalkerHomecomings"/>), so a homecoming is never applied twice.</summary>
    public async Task<string> ComeHomeAsync(ParkPokemon? mon)
    {
        var counted = await CountAndSaveAsync();
        if (counted.Homecoming is null)
        {
            if (counted.Walk is null) throw new InvalidOperationException("Nobody is on a walk.");
            var source = mon is null ? null : park.SourceOf(mon);
            var trainer = WalkerService.TrainerFor(saves.CurrentSession, source?.Data, source?.Format);
            counted = await Task.Run(() => WalkerHomecomings.Begin(counted, trainer));
            var begun = counted;
            await Task.Run(() => Save(begun));
            // The walk ended: the step service and its notification go.
            WalkerClosedCounting.Sync();
        }
        return await FinishAsync(counted, mon);
    }

    /// <summary>Finishes a homecoming cut short (the app was closed while it was banking); null when there is none.</summary>
    public async Task<string?> ResumeAsync()
    {
        var state = await Task.Run(Load);
        if (state.Homecoming is not { } pending) return null;
        var mon = await Task.Run(() => park.LoadRoster().FirstOrDefault(r => r.Id == pending.Walk.ResidentId));
        return await FinishAsync(state, mon);
    }

    private async Task<string> FinishAsync(WalkerState state, ParkPokemon? mon)
    {
        // Legality work and file writes, off the UI thread.
        var (banked, lines) = await Task.Run(() => WalkerHomecomings.Bank(state, bank,
            (data, format) => engine.TryDescribeEntity(data, WalkerHomecomings.SourceName, format), items, Save));
        var pending = banked.Homecoming!;
        // Growing is applied once by itself: the Pokémon's fingerprint changes when it grows.
        lines.Insert(0, await GrowAsync(mon, pending.Walk, pending.Home));
        var home = banked with { Homecoming = null };
        await Task.Run(() => Save(home)).ConfigureAwait(false);
        AchievementService.Current?.RecordWalk(pending);
        return string.Join(" ", lines);
    }

    private async Task<string> GrowAsync(ParkPokemon? mon, WalkerWalk walk, WalkerHomecoming home)
    {
        var hello = $"{walk.Name} is back after {home.Steps:N0} steps.";
        if (mon is null || park.SourceOf(mon) is not { } source) return $"{hello} Its save is not open, so the walk stays a memory.";
        if (!park.Settings.DaycareWritesBack) return $"{hello} Writing back to saves is off (Poképark daycare), so the walk stays a memory.";
        if (walk.Fingerprint is null || walk.Fingerprint != Fingerprint(source.Data))
            return $"{hello} It was changed in its save since it left, so the Pokéwalker leaves it alone.";
        if (source.BankId is { } id)
        {
            var entry = bank.GetAll().FirstOrDefault(e => e.Id == id);
            if (entry is null) return $"{hello} Its Bank entry is gone.";
            var why = "";
            if (await Task.Run(() => WalkerService.ComeHome(source.Data, source.Format, home, out why)) is not { } grown) return $"{hello} {why}";
            bank.Replace(id, grown.Data, engine.TryDescribeEntity(grown.Data, entry.Info.SourceName, source.Format) ?? entry.Info);
            return $"{hello} {Grew(grown.Growth)} Its Bank entry is updated.";
        }
        var message = "";
        var written = await boxes.RunMutationAsync(session =>
        {
            var growth = WalkerService.ComeHomeSlot(session, source.Box, source.Slot, home, out var why);
            message = growth is null ? why : Grew(growth);
            return new GenerationOutcome(growth is not null, message);
        }, source.Slot, refreshSlot: false, changeDescription: $"Pokéwalker: {walk.Name} came home", action: SaveAction.EditMon);
        return written ? $"{hello} {message} Its save is updated." : $"{hello} {message}";
    }

    private static string Grew(WalkerGrowth growth)
    {
        var grew = growth.LevelAfter > growth.LevelBefore ? $"It grew to level {growth.LevelAfter}"
            : growth.ExpGained > 0 ? $"It gained {growth.ExpGained:N0} EXP" : null;
        return grew is null ? "It feels closer to you." : grew + (growth.FriendshipGained > 0 ? " and feels closer to you." : ".");
    }

    /// <summary>Syncs with the open HeartGold/SoulSilver save (steps, watts, one course), and learns its courses and National Dex.</summary>
    public async Task<string> SyncAsync()
    {
        var state = await CountAndSaveAsync();
        WalkerSync? sync = null;
        var written = await boxes.RunMutationAsync(session =>
        {
            sync = WalkerService.Sync(session, state);
            return new GenerationOutcome(true, "Synced with the Pokéwalker.");
        }, 0, refreshSlot: false, changeDescription: "Pokéwalker: sync", action: SaveAction.EditWorld);
        if (!written || sync is null) return $"The save could not be written: {boxes.Status}";
        Save(Load() with { UnsyncedSteps = 0, SyncedCourses = sync.SaveCourses, NationalDex = sync.NationalDex || state.NationalDex });
        var course = sync.CourseOpened is { } opened ? $" {WalkerCourses.Find(opened)?.Name} is now open in the game too." : "";
        return $"Synced: {sync.StepsAdded:N0} steps added to the game's Pokéwalker, {sync.Watts:N0} watts.{course}";
    }

    public static bool CanSync(ISaveEngineSession? session) => session is not null && PokewalkerService.IsSupported(session);

    private static string Fingerprint(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
}
