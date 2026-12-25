using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// A send to another game, shown on the page: who leaves is noted (and drawn by every game on the
// way) before the write, and the trip plays once the write has succeeded.
public sealed partial class BoxBrowserPage
{
    private const int MostTravellers = 6;

    /// <summary>The page as it was before a trip's write, shown until the trip takes over: nobody blinks out of their slot first.</summary>
    private SaveScene? _stay;
    private ILowerPage? _stayLower;
    private SecondScreenClaim? _stayClaim;

    /// <summary>What is known of a trip before it is written. Disposing it stops what still loads.</summary>
    private sealed class TripPlan : IDisposable
    {
        public required bool Copy { get; init; }
        public required DetectedSave Target { get; init; }
        public required string FromName { get; init; }
        public required IReadOnlyList<VersionSprites.Game> Route { get; init; }
        public required IReadOnlyList<SlotSummary> Members { get; init; }
        public required IReadOnlyList<MonSummary?> Before { get; init; }
        public required int Count { get; init; }
        public required string Who { get; init; }
        public Task<TripArt?>[][] Art { get; set; } = [];
        private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Ends when the drawings are no longer waited for.</summary>
        public Task Over => _over.Task;
        public void StopWaiting() => _over.TrySetResult();
        public required Action LetGo { get; init; }
        public void Dispose()
        {
            StopWaiting();
            LetGo();
        }
    }

    /// <summary>Notes a trip and begins fetching its drawings; null with Animations not on Full.</summary>
    private TripPlan? PlanTrip(bool copy, DetectedSave target, IReadOnlyList<(int Box, int Slot)> slots)
    {
        if (!MotionSetting.Decorative || _viewModel.Save is not { } save || _sessionsFor() is not { } session) return null;
        var open = OpenGame();
        if (Drawing(open?.ArtLabel ?? open?.GameLabel, save.Generation) is not { } from || Drawing(target.ArtLabel ?? target.GameLabel, target.Generation) is not { } to) return null;
        var members = Standing(slots.Take(MostTravellers));
        if (members.Length == 0) return null;
        var route = VersionSprites.Route(from, to);
        var summaries = IPlatformApplication.Current?.Services.GetService<IMonSummaryService>();
        MonSummary?[] before = [.. members.Select(m => Summary(summaries, session, m.Box, m.Slot))];
        var plan = new TripPlan
        {
            LetGo = LetPageGo, Copy = copy, Target = target, Route = route, Members = members, Count = slots.Count,
            FromName = Plain(open?.GameLabel ?? from.Name.Split(" / ")[0]),
            Who = slots.Count > 1 ? $"{slots.Count} Pokémon" : members[0].IsEgg ? "Egg" : before[0]?.DisplayName ?? MonName(members[0].Box, members[0].Slot),
            Before = before,
        };
        plan.Art = [.. members.Select((m, who) => route.Select((game, i) => TripArtAsync(game, m, m.IsEgg || who > 0 || i == 0 || i == route.Count - 1, plan.Over)).ToArray())];
        _stay = Unmarked(Scene()) with { Keys = [], Trainer = plan.Who, Time = "Sending…" };
        _canvas.InvalidateSurface();
        if (Second is { } second)
        {
            second.TripLower = _stayLower = new TripLower.Waiting(plan.Who, plan.Count == 1 ? before[0] : null);
            _stayClaim = second.Routes.OpenOverlay(SecondScreenOwner.Trip);
        }
        return plan;
    }

    private void LetPageGo()
    {
        if (_stay is null) return;
        _stay = null;
        _stayClaim?.Dispose();
        _stayClaim = null;
        if (Second is { } second && _stayLower is not null && ReferenceEquals(second.TripLower, _stayLower)) second.TripLower = null;
        _stayLower = null;
        _canvas.InvalidateSurface();
    }

    private static SaveScene Unmarked(SaveScene scene) => scene with
    {
        Marking = false, Marked = Empty.Marked, TeamMarked = Empty.TeamMarked, Held = [], Lifted = Empty.Lifted, TeamLifted = Empty.TeamLifted,
        Landing = [], Menu = null, Fan = null,
    };

    /// <summary>The game whose drawings a save's Pokémon wear; a ROM hack wears its generation's.</summary>
    internal static VersionSprites.Game? Drawing(string? label, int generation)
    {
        if (label?.Contains("Luminescent", StringComparison.OrdinalIgnoreCase) == true) return VersionSprites.ByKey("bdsp");
        var named = VersionSprites.Own(label is null ? null : Plain(label), generation);
        return named is null || generation == 0 || named.Generation == generation ? named : VersionSprites.Own(null, generation);
    }

    internal static string Plain(string label) => label.StartsWith("Pokémon ", StringComparison.Ordinal) ? label["Pokémon ".Length..] : label;

    private static MonSummary? Summary(IMonSummaryService? service, ISaveEngineSession session, int box, int slot)
    {
        try { return service?.Build(session, box, slot); }
        catch (Exception error)
        {
            AppLog.Error("scene", "A traveller's file could not be read", error);
            return null;
        }
    }

    /// <summary>The egg, its pixels as large as a big drawing needs them.</summary>
    private static TripArt? Shell()
    {
        if (EggSprite.Get() is not { } egg) return null;
        var info = new SKImageInfo(egg.Width * 4, egg.Height * 4);
        using var surface = SKSurface.Create(info);
        surface.Canvas.DrawImage(egg, SKRect.Create(info.Width, info.Height), ChipArt.Nearest);
        return new(surface.Snapshot(), new SKRectI(0, 0, info.Width, info.Height));
    }

    /// <summary>A Pokémon as a game drew it; where one must be shown, its usual drawing when that game has none.</summary>
    private async Task<TripArt?> TripArtAsync(VersionSprites.Game game, SlotSummary mon, bool shown, Task over)
    {
        if (mon.Species is null) return null;
        if (mon.IsEgg) return shown ? Shell() : null;
        var look = mon.Look;
        SKBitmap? art = null;
        if (VersionSprites.For(look with { Shiny = false }).Contains(game))
            while (!_sprites.TryGetVersionSprite(game, look, static () => { }, out art))
                if (await Task.WhenAny(over, Task.Delay(60)) == over) break;
        if (art is null && shown)
            while (!_sprites.TryGetShowdownFront(look, static () => { }, out art))
                if (await Task.WhenAny(over, Task.Delay(60)) == over) break;
        return art is null ? null : new(SpriteImages.Of(art), ChipArt.Bounds(art));
    }

    /// <summary>Plays the trip over the page, once it is written; false when it did not play.</summary>
    private async Task<bool> PlayTripAsync(TripPlan? plan, IReadOnlyList<SlotRef> landed, string line)
    {
        if (plan is null || landed.Count < plan.Members.Count || IPlatformApplication.Current?.Services.GetService<TransferService>() is not { } transfer) return false;
        TripLower? lower = null;
        SecondScreenClaim? claim = null;
        // The trip says it: the page's own notice would only flash before it.
        var notices = _hostGrid.Children.OfType<StatusToast>().ToList();
        foreach (var notice in notices) notice.Dismiss();
        var played = await StageOverlay.PlayAsync(_hostGrid, async () =>
        {
            if (await MakeTripAsync(plan, landed, transfer) is not { } trip) return null;
            var dial = new SaveDial(_sprites, static () => { });
            if (Second is { } second)
            {
                second.TripLower = lower = new TripLower(trip);
                // The lower screen is already the trip's since the write: only what it shows changes.
                (claim, _stayClaim, _stayLower) = (_stayClaim ?? second.Routes.OpenOverlay(SecondScreenOwner.Trip), null, null);
            }
            int Frames(int ticks) => (int)MathF.Ceiling(ticks * EvolutionScenePaint.FramesPerSecond / (float)TripTimeline.PerSecond);
            return new StageOverlay.Scene(Frames(trip.Time.Length), static (_, _) => 1, static (_, _, _, _, _) => null, line,
                () => claim?.Dispose(),
                () =>
                {
                    dial.EndTrip();
                    if (Second is { } was && ReferenceEquals(was.TripLower, lower)) was.TripLower = null;
                    lower?.Free();
                })
            {
                SaidAt = Frames(trip.Time.Arrived),
                Whole = (canvas, info, seconds) =>
                {
                    dial.PaintTrip(canvas, info, trip, seconds);
                    LetPageGo();
                    lower?.Follow(seconds);
                },
            };
        });
        if (!played) foreach (var notice in notices) notice.Show(line, NoticeTone.Success);
        return played;
    }

    private async Task<TripScene?> MakeTripAsync(TripPlan plan, IReadOnlyList<SlotRef> landed, TransferService transfer)
    {
        var box = landed[0].Box;
        var summaries = IPlatformApplication.Current?.Services.GetService<IMonSummaryService>();
        // The other game as it now is, read once.
        var (there, asset, after) = await Task.Run(async () =>
        {
            using var session = await transfer.OpenGameAsync(plan.Target).ConfigureAwait(false);
            var all = session.Snapshot.Slots;
            var boxes = Math.Max(1, all.Count == 0 ? 1 : all.Max(s => s.Box) + 1);
            string title;
            try { title = session.GetBoxName(box); }
            catch (ArgumentException) { title = $"Box {box + 1}"; }
            var scene = Empty with
            {
                Box = box, Boxes = boxes, Title = title, Slots = [.. all.Where(s => s.Box == box).OrderBy(s => s.Slot)], Team = TeamOf(session, all),
                Game = plan.Target.ArtLabel, Cursor = landed[0].Slot, Bdsp = BdspIcons.AppliesTo(session.Snapshot.Format),
            };
            string[] walls = [WallpaperAsset(session, box), WallpaperAsset(session, (box + boxes - 1) % boxes), WallpaperAsset(session, (box + 1) % boxes)];
            return (scene, walls, plan.Members.Select((_, i) => (Slot: all.FirstOrDefault(s => s.Box == landed[i].Box && s.Slot == landed[i].Slot),
                Mon: Summary(summaries, session, landed[i].Box, landed[i].Slot))).ToArray());
        });
        if (after.Any(x => x.Slot is null)) return null;
        there = there with { Wall = await WallReadyAsync(asset[0]), Before = await WallReadyAsync(asset[1]), After = await WallReadyAsync(asset[2]) };

        // What still loads gets a moment more; a game whose drawing is missing is passed over.
        _ = Task.Delay(1500).ContinueWith(_ => plan.StopWaiting(), TaskScheduler.Default);
        var art = new List<TripArt?[]>();
        foreach (var each in plan.Art) art.Add(await Task.WhenAll(each));
        // An egg the other game cannot keep hatches on the way: what lands is what came out.
        for (var i = 0; i < art.Count; i++)
            if (plan.Members[i].IsEgg && after[i].Slot is { IsEgg: false } hatched) art[i][^1] = await TripArtAsync(plan.Route[^1], hatched, true, Task.Delay(1500));
        var kept = Enumerable.Range(0, plan.Route.Count).Where(i => i == 0 || i == plan.Route.Count - 1 || art[0][i] is not null).ToArray();

        var here = Unmarked(Scene());
        var gone = plan.Members.Where(m => m.Box == here.Box).Select(m => m.Slot).ToHashSet();
        var leaving = plan.Copy || _stay is not { } stay || stay.Box != here.Box ? here
            : here with { Slots = [.. stay.Slots.Select((slot, i) => gone.Contains(i) ? slot with { Species = null } : slot)] };
        var stops = new List<TripStop>();
        foreach (var i in kept)
        {
            var game = plan.Route[i];
            var end = i == 0 || i == plan.Route.Count - 1;
            var name = i == 0 ? plan.FromName : end ? Plain(plan.Target.GameLabel) : game.Name.Split(" / ")[0];
            var icon = i == 0 ? await IconAsync(OpenGame(), name) : end ? await IconAsync(plan.Target, name) : await IconAsync(null, name);
            stops.Add(new(name, end ? name : game.Short, VersionSprites.YearOf(name), icon, i == 0 ? here.Wall : end ? there.Wall : await WallReadyAsync(Ground(game.Generation))));
        }
        var members = plan.Members.Select((m, i) => new TripMember(m, after[i].Slot!, m.Box == here.Box ? m.Slot : -1, m.Box == -1 ? m.Slot : -1,
            landed[i].Box == box ? landed[i].Slot : -1, [.. kept.Select(k => art[i][k])])).ToArray();
        return new TripScene(stops, members, plan.Count, plan.Copy, here, leaving, there, plan.Before[0], plan.Who, plan.Target.GameLabel,
            Changes(plan.Before, [.. after.Select(x => x.Mon)]));
    }

    private static readonly SaveScene Empty = new()
    {
        Box = 0, Title = "", Slots = [], Team = [], Cursor = -1, Marked = new HashSet<int>(), TeamMarked = new HashSet<int>(), Held = [],
        Lifted = new HashSet<int>(), TeamLifted = new HashSet<int>(), Landing = [], Locked = new HashSet<int>(), Keys = [], Trainer = "",
    };

    // The older games' boxes had no picture: Ruby and Sapphire's stand in.
    private static string Ground(int generation) => generation switch
    {
        1 => "box_wp09rs",
        2 => "box_wp13rs",
        3 => "box_wp06e",
        4 => "box_wp02dp",
        5 => "box_wp11bw",
        6 or 7 => "box_wp01xy",
        8 => "box_wp01swsh",
        _ => "box_wp01sv",
    };

    private async Task<DialWall?> WallReadyAsync(string asset)
    {
        for (var i = 0; i < 100; i++)
        {
            _ = WallpaperOf(asset, out var ready);
            if (ready) break;
            await Task.Delay(20);
        }
        return WallNamed(asset);
    }

    private static async Task<SKImage?> IconAsync(DetectedSave? save, string game)
    {
        try
        {
            var path = save is null ? await GameArt.GetIconAsync(game) : await GameArt.GetIconAsync(save) ?? await GameArt.GetIconAsync(game);
            return path is null ? null : await Task.Run(() =>
            {
                using var bitmap = SKBitmap.Decode(path);
                return bitmap is null ? null : SKImage.FromBitmap(bitmap);
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>What the other game changed; for several, only what is the same for all of them.</summary>
    private static List<(string, string)> Changes(IReadOnlyList<MonSummary?> before, IReadOnlyList<MonSummary?> after)
    {
        List<(string Label, string Value)>? common = null;
        var any = false;
        for (var i = 0; i < before.Count; i++)
        {
            if (before[i] is not { } was || after[i] is not { } now) return [];
            var rows = new List<(string Label, string Value)>();
            // A game that has no such thing (Red has no natures) leaves its Pokémon with none.
            void Row(string label, string? from, string? to)
            {
                if (from is { Length: > 0 } && (from != to)) rows.Add((label, to is { Length: > 0 } ? to : "None"));
            }
            Row("Nature", was.NatureName, now.NatureName);
            Row("Ability", was.AbilityName, now.AbilityName);
            var gone = was.Moves.Select(m => m.Name).Except(now.Moves.Select(m => m.Name)).ToArray();
            if (gone.Length > 0) rows.Add(("Forgets", string.Join(", ", gone)));
            if (was.HeldItem != 0 && now.HeldItem == 0) rows.Add(("Item", "Left behind"));
            Row("Met", Place(was), Place(now));
            var (had, has) = (was.Stats.Sum(), now.Stats.Sum());
            if (had != has) rows.Add(("Stat total", $"{had} → {has}"));
            Row("Ball", was.BallName, now.BallName);
            Row("Form", was.FormName, now.FormName);
            any |= rows.Count > 0;
            common = common is null ? rows : [.. common.Where(rows.Contains)];
        }
        return common is { Count: > 0 } ? common : any ? [("Not the same for each", "")] : [];

        // A game that kept no such note reads as place number 0.
        static string? Place(MonSummary mon) => mon.Met?.MetLocationName is { } place && !place.StartsWith('#') ? place : null;
    }
}
