using System.Globalization;
using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Living Dex Autopilot. It reads every save on the shelf plus the Bank, plans one living dex
/// (normal or shiny, species or every form) in the chosen place with Pokémon the player already
/// owns, dry-runs the whole plan in memory, and applies it: one restore point and one scoped write
/// per touched save, all-or-nothing.
/// <para>Three steps, three leaves of one picture (<see cref="AutopilotChip"/> draws them): where
/// it lives, what moves, and go. The lower screen shows the whole dex of the place that receives.</para>
/// </summary>
public sealed partial class LivingDexAutopilotPage : IPadHandler
{
    private const string DestinationKey = "livingdex_destination";
    private const string IntroSeenKey = "livingdex_intro_seen";
    private const string TourKey = "livingdex_tour_next";

    /// <summary>The first visit's tour: one sentence per stop, each shown the first time its step appears.</summary>
    private static readonly (Stage Stage, string Text)[] Tour =
    [
        (Stage.Destination, "A living dex is one of every Pokémon, boxed in Pokédex order. The Autopilot builds it with Pokémon you already own."),
        (Stage.Destination, "This number is how many of your Pokémon would move there."),
        (Stage.Review, "Nothing has changed yet. Pick a Pokémon to see where it goes."),
        (Stage.Confirm, "+ saves the changes to every game at once. Each one gets a restore point first."),
    ];

    private enum Stage { Intro, Destination, Review, Confirm, Running, Result }

    /// <summary>One list of the second step: what moves, what is left to catch, what can't.</summary>
    private sealed record Group(string Id, string Head, string Plate, IReadOnlyList<LivingDexStep> Steps, IReadOnlyList<LivingDexSkippedSource> Skipped)
    {
        public int Count => Steps.Count + Skipped.Count;
    }

    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FrameInvalidator _frame;
    private readonly AutopilotChip _chip;
    private readonly AutopilotLower _lower = new();
    private readonly GamepadRouter? _router;
    private readonly BoxBrowserViewModel _viewModel;
    private readonly IGameDataService _data;
    private readonly ISpriteService _sprites;
    private readonly IEncounterLookup? _encounters;
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;

    private Stage _stage = Stage.Destination;
    private Stage _beforeIntro = Stage.Destination;
    private LivingDexShelf? _shelf;
    private LivingDexPlan? _plan;
    private LivingDexStaging? _staging;
    private LivingDexRunResult? _run;
    private Dictionary<LivingDexStep, LivingDexStepOutcome> _outcomes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(int, int), string> _guideHints = [];
    private readonly Dictionary<string, LivingDexPlan> _previewPlans = new(StringComparer.Ordinal);
    private LivingDexOptions? _previewOptions;
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _stageCts;
    private CancellationTokenSource? _applyCts;
    private LivingDexOptions _options = new(LivingDexPlanner.BankId);
    private bool _busy;
    private bool _applying;
    private bool _closed;
    private bool _dryRunDone;
    private string _stageLine = "";
    private (int Done, int Total, string Message) _runProgress;
    private int _version;

    // Step 1: the place under the cursor, and the first one on screen.
    private int _place;
    private float _firstPlace;
    // Step 2: the list in the grid, then the cursor on it, on the other lists or on the options.
    private List<Group>? _groups;
    private string _open = Moves;
    private int _cell, _plate = -1, _option = -1;
    private float _firstRow;
    // A finger moved the list: it stays between two rows, and may leave the cursor behind.
    private bool _loose;
    private const string Moves = "moves", Skipped = "skipped";
    // Step 3: when each of the crew set off.
    private readonly List<long> _setOff = [];
    private readonly VsyncLoop _motion;
    private IDispatcherTimer? _beat;
    private int _tour;
    private readonly TouchScroller _scroller;

    public static async Task ShowAsync(Grid host, BoxBrowserViewModel viewModel, IGameDataService data, ISpriteService sprites)
    {
        if (HardcoreMode.IsOn)
        {
            await PadMenu.ShowAsync(host, "Living Dex Autopilot",
                "Hardcore mode doesn't allow the Autopilot's trade evolutions. " +
                "Turn it off in Settings.", "OK");
            return;
        }
        try
        {
            await new LivingDexAutopilotPage(host, viewModel, data, sprites)._result.Task;
        }
        catch (Exception error)
        {
            viewModel.Status = $"Living Dex Autopilot closed. {ErrorText.Plain(error)}";
        }
    }

    private LivingDexAutopilotPage(Grid host, BoxBrowserViewModel viewModel, IGameDataService data, ISpriteService sprites)
    {
        (_host, _viewModel, _data, _sprites) = (host, viewModel, data, sprites);
        var services = IPlatformApplication.Current?.Services;
        _router = services?.GetService<GamepadRouter>();
        _encounters = services?.GetService<IEncounterLookup>();
        _second = services?.GetService<SecondScreenState>();
        _frame = new FrameInvalidator(_canvas);
        _chip = new AutopilotChip(sprites, _frame.Request);
        _tour = Preferences.Default.Get(TourKey, Preferences.Default.Get(IntroSeenKey, false) ? Tour.Length : 0);

        TouchMode.Changed += Refresh;
        _canvas.PaintSurface += PaintGuard.Wrap("LivingDexAutopilotPage.Paint", (_, args) =>
        {
            if (TouchMode.On) { Board.Paint(args.Surface.Canvas, args.Info, PaintTouch); return; }
            _chip.Paint(args.Surface.Canvas, args.Info, Compose(), _version, Over, MotionSetting.Any && _stage == Stage.Confirm ? (int)(Environment.TickCount64 / 450) : 0);
        });
        _canvas.Touch += TouchGuard.Wrap("LivingDexAutopilotPage.OnTouch", OnTouch);
        _motion = new VsyncLoop(_ =>
        {
            _canvas.InvalidateSurface();
            return Walking;
        });
        _scroller = new TouchScroller(_canvas.Dispatcher, () => First * RowPitch, offset => Scroll(offset / RowPitch), () => MostFirst * RowPitch,
            () => (_stage == Stage.Destination ? AutopilotChip.PlacesShown : AutopilotChip.CellRows) * RowPitch, () => SKRect.Empty,
            FingerTracker.Slop(), grabWidth: 0, _chip.OnList);
        _overlay = new Grid { Children = { _canvas } };
        _host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, _host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, _host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(host);

        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Autopilot);
        if (_second is not null) _second.AutopilotLower = _lower;
        _router?.Push(this);
        _ = LoadAsync(firstLoad: true);
    }

    // ── Stages ─────────────────────────────────────────────────────────────

    private void SetStage(Stage stage)
    {
        var before = _stage;
        LetGo();
        RewindTouch();
        _stage = stage;
        if (stage == Stage.Destination)
        {
            // Opens on the place the plan uses now.
            _place = Math.Max(0, Places().FindIndex(s => s.Id == _options.DestinationId));
            _ = PreviewDestinationsAsync();
        }
        if (stage == Stage.Review && before == Stage.Destination) (_open, _cell, _firstRow, _plate, _option) = (Moves, 0, 0, -1, -1);
        if (stage == Stage.Confirm) _setOff.Clear();
        if (stage == Stage.Result && _run?.Committed == true)
            for (var at = Environment.TickCount64; _setOff.Count < CrewSize; at += 220) _setOff.Add(at);
        Move();
        Refresh();
    }

    /// <summary>What is on screen changed: both screens follow.</summary>
    private void Refresh()
    {
        if (_closed) return;
        _version++;
        _frame.Request();
        ShowLower();
    }

    /// <summary>One of the crew is on its way, or about to be.</summary>
    private bool Walking => MotionSetting.Any && !_closed && _stage is Stage.Running or Stage.Result && Enumerable.Range(0, _setOff.Count).Any(i => Over(i) < 1);

    /// <summary>The crew's own steps: a beat while it waits, every frame on its way.</summary>
    private void Move()
    {
        if (Walking) _motion.Start();
        if (!MotionSetting.Any || _closed || _stage != Stage.Confirm) { _beat?.Stop(); return; }
        if (_beat is null)
        {
            _beat = _canvas.Dispatcher.CreateTimer();
            _beat.Interval = TimeSpan.FromMilliseconds(450);
            _beat.Tick += (_, _) => { if (_router?.IsTop(this) != false) _canvas.InvalidateSurface(); };
        }
        _beat.Start();
    }

    /// <summary>How far one of the crew is, 0 at its old place and 1 at its new one.</summary>
    private float Over(int index)
    {
        if (index >= _setOff.Count) return 0;
        if (!MotionSetting.Any) return 1;
        var t = Math.Clamp((Environment.TickCount64 - _setOff[index]) / 1500f, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // ── Loading and planning ───────────────────────────────────────────────

    private async Task LoadAsync(bool firstLoad)
    {
        var loader = LoadingOverlay.Show(_host, "Living Dex Autopilot", "Reading the Bank and every game on your shelf…");
        _busy = true;
        try
        {
            // An edit made in the boxes may still be on its way to its file: the plan is made on what the files hold.
            await _viewModel.SettledAsync();
            _shelf = await LivingDexAutopilot.ReadShelfAsync(null, loader.Cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            loader.Close();
            Close();
            return;
        }
        catch (Exception error)
        {
            loader.Close();
            await PadMenu.ShowAsync(_host, "Living Dex Autopilot", $"PKForge couldn't read your shelf. {ErrorText.Plain(error)}", "OK");
            Close();
            return;
        }
        finally
        {
            _busy = false;
        }
        loader.Close();
        if (_closed) return;
        _previewPlans.Clear();
        _previewOptions = null;
        _groups = null;

        // The last destination when it is still usable, else the Bank: it spans every generation.
        var remembered = Preferences.Default.Get(DestinationKey, LivingDexPlanner.BankId);
        var destination = _shelf.Sources.FirstOrDefault(s => s.Id == remembered && !s.IsExcluded)?.Id ?? LivingDexPlanner.BankId;
        if (_shelf.Sources.All(s => s.Id != destination))
            destination = _shelf.Sources.FirstOrDefault(s => !s.IsExcluded)?.Id ?? LivingDexPlanner.BankId;
        _options = _options with { DestinationId = destination };
        if (firstLoad)
            SetStage(Stage.Destination); // a first visit gets the tour there
        else
        {
            await ReplanAsync();
            SetStage(Stage.Review);
        }
    }

    private LivingDexOptions EffectiveOptions(string destinationId) => _options with
    {
        DestinationId = destinationId,
        BankStartBox = destinationId == LivingDexPlanner.BankId ? LivingDexAutopilot.BankStartBox : null,
    };

    /// <summary>Step 1's cards: what each place would gain, planned in the background (pure, no I/O).</summary>
    private async Task PreviewDestinationsAsync()
    {
        if (_shelf is not { } shelf) return;
        var basis = _options with { DestinationId = "" };
        if (_previewOptions == basis && _previewPlans.Count > 0) return;
        _previewCts?.Cancel();
        var cts = _previewCts = new CancellationTokenSource();
                _previewPlans.Clear();
        _previewOptions = basis;
        foreach (var source in shelf.Sources.Where(s => !s.IsExcluded).OrderBy(s => s.Kind == LivingDexSourceKind.Bank ? 0 : 1))
        {
            var options = EffectiveOptions(source.Id);
            LivingDexPlan plan;
            try
            {
                plan = await Task.Run(() => LivingDexPlanner.Plan(shelf.Catalog, shelf.Sources, options), cts.Token);
            }
            catch (Exception)
            {
                continue;
            }
            if (cts.IsCancellationRequested || _closed) return;
            _previewPlans[source.Id] = plan;
            if (_stage == Stage.Destination) Refresh();
        }
    }

    private async Task ReplanAsync()
    {
        if (_shelf is null || _closed) return;
        _stageCts?.Cancel();
        _staging?.Dispose();
        _staging = null;
        _dryRunDone = false;
        _outcomes = new(ReferenceEqualityComparer.Instance);
        var shelf = _shelf;
        var options = EffectiveOptions(_options.DestinationId);
        _stageLine = "Planning…";
        Refresh();
        LivingDexPlan plan;
        try
        {
            plan = await Task.Run(() => LivingDexPlanner.Plan(shelf.Catalog, shelf.Sources, options));
        }
        catch (Exception error)
        {
            _stageLine = ErrorText.Plain(error);
            Refresh();
            return;
        }
        if (_closed) return;
        _plan = plan;
        _previewPlans[plan.Options.DestinationId] = plan;
        _groups = null;
        Refresh();
        _ = DryRunAsync(plan);
    }

    /// <summary>The mandatory dry run: every move staged in memory against fresh reads of the files.</summary>
    private async Task DryRunAsync(LivingDexPlan plan)
    {
        if (_shelf is null) return;
        if (!plan.HasWork)
        {
            // The headline already says it is complete, or that only catching is left.
            _stageLine = "";
            _dryRunDone = true;
            Refresh();
            return;
        }
        var cts = _stageCts = new CancellationTokenSource();
        var executor = LivingDexAutopilot.CreateExecutor();
        var shelf = _shelf;
        var progress = new Progress<LivingDexProgress>(p =>
        {
            if (cts.IsCancellationRequested || _closed) return;
            _stageLine = $"Checking {p.Done} of {p.Total}";
            Refresh();
        });
        try
        {
            var staging = await Task.Run(() => executor.StageAsync(plan, shelf.Saves, progress, cts.Token), cts.Token);
            if (cts.IsCancellationRequested || _closed || !ReferenceEquals(plan, _plan))
            {
                staging.Dispose();
                return;
            }
            _staging = staging;
            _outcomes = ByStep(staging.StepOutcomes);
            _stageLine = staging.Failed == 0
                ? $"All {staging.Staged} can move."
                : $"{staging.Staged} can move, {staging.Failed} can't.";
            _groups = null;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            if (!ReferenceEquals(plan, _plan)) return;
            _stageLine = $"The check stopped. {ErrorText.Plain(error)}";
        }
        _dryRunDone = true;
        Refresh();
    }

    private static Dictionary<LivingDexStep, LivingDexStepOutcome> ByStep(IEnumerable<LivingDexStepOutcome> outcomes)
    {
        var map = new Dictionary<LivingDexStep, LivingDexStepOutcome>(ReferenceEqualityComparer.Instance);
        foreach (var outcome in outcomes) map[outcome.Step] = outcome;
        return map;
    }

    // ── What it says ───────────────────────────────────────────────────────

    private List<LivingDexSource> Places() => _shelf is null ? [] :
        [.. _shelf.Sources.Where(s => !s.IsExcluded).OrderBy(s => s.Kind == LivingDexSourceKind.Bank ? 0 : 1), .. _shelf.Sources.Where(s => s.IsExcluded)];

    private string SpeciesName(int species) =>
        (uint)species < (uint)_data.SpeciesNames.Count ? _data.SpeciesNames[species] : $"#{species}";

    /// <summary>A place by its game's name; "Bank" for the Bank.</summary>
    private string Called(string? id) => id == LivingDexPlanner.BankId ? "Bank"
        : _shelf?.Sources.FirstOrDefault(s => s.Id == id)?.Label is { } label ? LivingDexAutopilot.CartridgeName(label) : "?";

    private string The(string? id) => id == LivingDexPlanner.BankId ? "the Bank" : Called(id);

    private string MonName(LivingDexStep step)
    {
        var form = step.Form > 0 ? LivingDexCatalogBuilder.FormName(step.Species, step.Form) : "";
        return $"{(step.Shiny ? "Shiny " : "")}{SpeciesName(step.Species)}{(form.Length > 0 ? $" ({form})" : "")}";
    }

    private static SpriteLook LookOf(LivingDexStep step) => new(step.Species, step.Form, step.Shiny);

    private SKBitmap? ArtOf(string id) => _shelf?.Saves.GetValueOrDefault(id) is { } save ? AutopilotArt.Save(save, Came) : null;

    private AutoPlace PlaceOf(LivingDexSource source)
    {
        var bank = source.Kind == LivingDexSourceKind.Bank;
        var plan = _previewPlans.GetValueOrDefault(source.Id);
        var trainer = _shelf?.Saves.GetValueOrDefault(source.Id)?.TrainerName;
        return new AutoPlace(Called(source.Id), bank ? "Any gen" : string.IsNullOrWhiteSpace(trainer) ? $"Gen {source.Generation}" : trainer, bank ? null : ArtOf(source.Id), bank)
        {
            Dex = plan is null ? null : (plan.CoveredBefore, plan.CoveredAfter, plan.TargetCount),
            Crew = plan is null ? [] : [.. plan.Steps.Where(s => s.Fills).Take(14).Select(LookOf)],
            Out = source.IsExcluded ? source.ExclusionReason ?? LivingDexPlanner.Describe(source.Exclusion) : null,
        };
    }

    private AutoPlace? Destination => _plan is { } plan && _shelf?.Sources.FirstOrDefault(s => s.Id == plan.Options.DestinationId) is { } source
        ? PlaceOf(source) with { Dex = (plan.CoveredBefore, _run?.Committed == true ? _run.CoveredAfter : plan.CoveredBefore + Staged, plan.TargetCount) } : null;

    /// <summary>How many go: what the dry run let through, or the plan's own count until then.</summary>
    private int Staged => _plan is not { } plan ? 0 : _staging is { } staging && ReferenceEquals(staging.Plan, plan) ? staging.Staged : plan.CoveredAfter - plan.CoveredBefore;

    private List<Group> Groups()
    {
        if (_groups is not null) return _groups;
        if (_plan is not { } plan) return [new Group(Moves, "2 What moves", "Moving", [], [])];
        var parts = LivingDexPlanSummary.Group(plan, s => _outcomes.GetValueOrDefault(s)?.Status == LivingDexStepStatus.Failed).ToLookup(g => g.Kind, g => g.Steps);
        IReadOnlyList<LivingDexStep> Of(params LivingDexGroupKind[] kinds) => [.. kinds.SelectMany(kind => parts[kind]).SelectMany(steps => steps).OrderBy(s => s.Ordinal)];
        var groups = new List<Group>
        {
            new(Moves, "2 What moves", "Moving", Of(LivingDexGroupKind.Move, LivingDexGroupKind.Evolve), []),
            new("catch", "2 Still to catch", "Still to catch", Of(LivingDexGroupKind.Catch), []),
            new("stuck", "2 Can't move", "Can't move", Of(LivingDexGroupKind.CannotMove), []),
            new("sort", "2 Sorted in the Bank", "Sorted", Of(LivingDexGroupKind.Sort), []),
            new(Skipped, "2 Games left out", "Games left out", [], plan.Skipped),
        };
        return _groups = [.. groups.Where(g => g.Id == Moves || g.Count > 0)];
    }

    private Group Opened => Groups() is var groups && groups.FirstOrDefault(g => g.Id == _open) is { } open ? open : groups[0];
    private List<Group> Others => [.. Groups().Where(g => !ReferenceEquals(g, Opened))];

    private AutoCell CellAt(int index)
    {
        var group = Opened;
        if (index < group.Steps.Count)
        {
            var step = group.Steps[index];
            var serious = group.Id == "stuck" || (group.Id == Moves && LivingDexPlanSummary.Caveats(step.Warnings, _outcomes.GetValueOrDefault(step)?.Legal).Any(c => c.Serious));
            return new AutoCell(LookOf(step), null, step.Kind == LivingDexStepKind.Guide, serious);
        }
        index -= group.Steps.Count;
        return new AutoCell(null, index < group.Skipped.Count ? ArtOf(group.Skipped[index].Id) : null, false, false);
    }

    /// <summary>Under the grid: who the cursor is on, where it goes, and what to know about it.</summary>
    private (string Name, string Where, string Note, bool Warn) InfoAt(int index)
    {
        var group = Opened;
        if (index >= group.Count) return ("", "", "", false);
        if (index >= group.Steps.Count)
        {
            var skipped = group.Skipped[index - group.Steps.Count];
            // Where the file is ("(nds/backup/…)") waits behind A.
            var at = skipped.Reason.IndexOf(" (", StringComparison.Ordinal);
            return (skipped.Label, "", at > 0 && skipped.Reason.EndsWith(").", StringComparison.Ordinal) ? skipped.Reason[..at] + "." : skipped.Reason, false);
        }
        var step = group.Steps[index];
        var outcome = _outcomes.GetValueOrDefault(step);
        if (group.Id == "catch")
        {
            WarmGuideHint(step);
            return (MonName(step), "", _guideHints.GetValueOrDefault((step.Species, step.Form)) ?? "", false);
        }
        if (group.Id == "stuck") return (MonName(step), $"Stays in {The(step.SourceId)}", step.Blocked ?? outcome?.Message ?? "It can't move.", true);
        var from = step.Holding is { IsParty: true } ? "party" : step.Holding is { } h ? $"box {h.Box + 1}" : "?";
        var to = step.Destination is { } d ? $"box {d.Box + 1}" : "?";
        if (group.Id == "sort") return (MonName(step), $"{from} to {to}".Replace("box", "Box", StringComparison.Ordinal), "", false);
        var caveats = LivingDexPlanSummary.Caveats(step.Warnings, outcome?.Legal);
        List<string> notes = [.. caveats.Select(c => c.Short)];
        if (step.Kind == LivingDexStepKind.EvolveAndMove) notes.Add($"evolves from {SpeciesName(step.FromSpecies)}");
        var note = string.Join(", ", notes);
        return (MonName(step), $"{Called(step.SourceId)}, {from}  to  {to}", note.Length > 0 ? char.ToUpperInvariant(note[0]) + note[1..] : "", caveats.Any(c => c.Serious));
    }

    private IReadOnlyList<(string Id, AutoPlate Plate)> Options()
    {
        static AutoPlate Switch(string label, bool on) => new(label, on ? "On" : "Off", on);
        List<(string, AutoPlate)> list =
        [
            ("shiny", Switch("Shiny", _options.Shiny)), ("forms", Switch("All forms", _options.Forms)), ("last", Switch("Only copy", _options.AllowLastCopies)),
            ("party", Switch("Party", _options.IncludeParty)), ("older", Switch("Old games", _options.AllowDowngrades)),
        ];
        if (_plan is { DestinationKind: LivingDexSourceKind.Bank } plan) list.Add(("boxes", new AutoPlate("From box", $"{plan.BankStartBox + 1}", true)));
        return list;
    }

    /// <summary>What an option allows, while the cursor is on it.</summary>
    private (string, string, string, bool) AboutOption(string id) => id switch
    {
        "shiny" => ("Shiny living dex", "", "Only shiny Pokémon count and move.", false),
        "forms" => ("Every form", "", "Like Alolan Vulpix and each Unown.", false),
        "last" => ("Take a game's only one", "", "A game may give away the only one it has.", false),
        "party" => ("Use party Pokémon", "", "Your games' parties may give some too.", false),
        "older" => ("Send to older games", "", "Moves, Ability or Ball may change.", false),
        _ => ("Living dex boxes", "", _plan is { } plan ? $"Bank boxes {plan.BankStartBox + 1} to {plan.BankStartBox + LivingDexPlanner.BoxesFor(plan.TargetCount)}, in Pokédex order." : "", false),
    };

    /// <summary>The sources of what moves, the largest first.</summary>
    private List<(string Id, int Count)> Givers(LivingDexPlan plan) => [.. plan.Steps
        .Where(s => s.Fills && s.SourceId is not null && _outcomes.GetValueOrDefault(s)?.Status != LivingDexStepStatus.Failed)
        .GroupBy(s => s.SourceId!, StringComparer.Ordinal).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2)];

    private string FromWhere(List<(string Id, int Count)> givers) => givers switch
    {
        [] => "nowhere",
        [var one] => The(one.Id),
        _ => givers.Any(g => g.Id == LivingDexPlanner.BankId) ? $"the Bank and {LivingDexPlanSummary.Count(givers.Count - 1, "game", "games")}" : $"{givers.Count} games",
    };

    private static string Boxes(IEnumerable<int> boxes)
    {
        var list = boxes.Where(b => b >= 0).ToList();
        return list.Count == 0 ? "-" : list.Min() == list.Max() ? $"Box {list.Min() + 1}" : $"Boxes {list.Min() + 1} to {list.Max() + 1}";
    }

    /// <summary>Step 1, for the place under the cursor: where they come from and where they land.</summary>
    private IReadOnlyList<(string, string)> PlaceFacts(LivingDexSource? source)
    {
        if (source is null || _previewPlans.GetValueOrDefault(source.Id) is not { } plan) return [];
        List<(string, string)> facts = [];
        var fills = plan.Steps.Where(s => s.Fills).ToList();
        if (fills.Count > 0)
        {
            var from = FromWhere([.. fills.GroupBy(s => s.SourceId!, StringComparer.Ordinal).Select(g => (g.Key, g.Count()))]);
            from = from.StartsWith("the ", StringComparison.Ordinal) ? from[4..] : from;
            // The column is narrow: "Bank + 3 games".
            facts.Add(("From", char.ToUpperInvariant(from[0]) + from[1..].Replace(" and ", " + ", StringComparison.Ordinal)));
            facts.Add(("Lands in", plan.DestinationKind == LivingDexSourceKind.Bank
                ? $"Boxes {plan.BankStartBox + 1} to {plan.BankStartBox + LivingDexPlanner.BoxesFor(plan.TargetCount)}" : Boxes(fills.Where(s => s.Destination is not null).Select(s => s.Destination!.Value.Box))));
        }
        if (plan.DestinationKind != LivingDexSourceKind.Bank) facts.Add(("Free spaces", $"{source.FreeSlots?.Count ?? 0}"));
        if (plan.BlockedCount > 0) facts.Add(("Can't move", $"{plan.BlockedCount}"));
        facts.Add(("Still to catch", $"{plan.Guides}"));
        return facts;
    }

    private AutoScene Compose()
    {
        var scene = new AutoScene { Heads = ["1 Where", "2 What", "3 Go"], Keys = [], Left = Mode };
        scene = _stage switch
        {
            Stage.Intro => scene with { Step = -1, Keys = [("A", "Show the tour"), ("B", "Back")] },
            Stage.Destination => Where(scene),
            Stage.Review => What(scene),
            _ => Go(scene),
        };
        return TourShown ? scene with { Tour = (_tour, Tour[_tour].Text, $"{_tour + 1} / {Tour.Length}", _tour == Tour.Length - 1) } : scene;
    }

    private string? Mode => (_options.Shiny, _options.Forms) switch { (true, true) => "Shiny dex, every form", (true, _) => "Shiny dex", (_, true) => "Every form", _ => null };

    private AutoScene Where(AutoScene scene)
    {
        var places = Places();
        _place = Math.Clamp(_place, 0, Math.Max(0, places.Count - 1));
        if (!_loose) _firstPlace = Math.Clamp(MathF.Round(_firstPlace), _place - AutopilotChip.PlacesShown + 1, _place);
        _firstPlace = Math.Clamp(_firstPlace, 0, Math.Max(0, places.Count - AutopilotChip.PlacesShown));
        var source = _place < places.Count ? places[_place] : null;
        return scene with
        {
            Step = 0,
            Heads = ["1 Where should it live?", "2 What", "3 Go"],
            Keys = [("-", "How it works"), ("A", source?.IsExcluded == true ? "Why" : "Choose"), ("B", "Close")],
            Places = [.. places.Select(PlaceOf)], Place = _place, First = _firstPlace,
            Moving = source is not null && _previewPlans.GetValueOrDefault(source.Id) is { } plan ? plan.CoveredAfter - plan.CoveredBefore : 0,
            Facts = PlaceFacts(source),
        };
    }

    private AutoScene What(AutoScene scene)
    {
        var group = Opened;
        var columns = _chip.Columns;
        _cell = Math.Clamp(_cell, 0, Math.Max(0, group.Count - 1));
        var row = _cell / columns;
        if (!_loose) _firstRow = Math.Clamp(MathF.Round(_firstRow), row - AutopilotChip.CellRows + 1, row);
        _firstRow = Math.Clamp(_firstRow, 0, Math.Max(0, (group.Count + columns - 1) / columns - AutopilotChip.CellRows));
        var others = Others;
        var inGrid = _plate < 0 && _option < 0;
        return scene with
        {
            Step = 1,
            Heads = ["1 Where", group.Head, "3 Go"],
            HeadWord = _plan is null || (!_dryRunDone && _stageLine.Length > 0) ? _stageLine : group.Id == Skipped ? $"{group.Count}" : $"{group.Count} Pokémon",
            Keys = [("-", "How it works"), ("A", _option >= 0 ? "Change" : "Look"), ("+", "Next"), ("B", group.Id == Moves ? "Back" : "What moves")],
            Chosen = Destination,
            Count = group.Count, At = CellAt, First = _firstRow, Cell = inGrid && group.Count > 0 ? _cell : -1, Plate = _plate, Option = _option,
            Info = _option >= 0 ? AboutOption(Options()[_option].Id) : InfoAt(_cell),
            Empty = _plan is null ? "" : LivingDexPlanSummary.Headline(_plan),
            Plates = [.. others.Select(g => new AutoPlate(g.Plate, $"{g.Count}"))],
            Options = [.. Options().Select(o => o.Plate)],
        };
    }

    private const int CrewSize = 7;

    private AutoScene Go(AutoScene scene)
    {
        if (_plan is not { } plan) return scene with { Step = 2 };
        var committed = _run?.Committed == true;
        var end = _stage switch { Stage.Running => AutoEnd.Running, Stage.Result => committed ? AutoEnd.Done : AutoEnd.Nothing, _ => AutoEnd.None };
        var moves = Groups()[0].Steps;
        var staged = end == AutoEnd.Done ? _run!.CoveredAfter - plan.CoveredBefore : Staged;
        var givers = Givers(plan);
        var part = _runProgress.Total > 0 ? Math.Clamp(_runProgress.Done / (float)_runProgress.Total, 0, 1) : 0;
        var over = end switch { AutoEnd.Done => staged, AutoEnd.Running => (int)MathF.Round(staged * part), AutoEnd.Nothing => 0, _ => staged };
        // Seven of them stand for all, spread over the whole line.
        var shown = Math.Min(CrewSize, moves.Count);
        List<(string, string)> facts = [];
        List<(string, bool)> notes = [];
        if (end == AutoEnd.None)
        {
            var staging = _staging is { } st && ReferenceEquals(st.Plan, plan) ? st : null;
            if (staging?.Failed > 0) facts.Add(("Can't move", $"{staging.Failed}"));
            if (staging?.IllegalResults > 0) facts.Add(("May be flagged", $"{staging.IllegalResults}"));
            if (plan.Downgrades > 0) facts.Add(("Older game", $"{plan.Downgrades}"));
            if (plan.Evolutions > 0) facts.Add(("Evolve", $"{plan.Evolutions}"));
            if (plan.Arranges > 0) facts.Add(("Sorted", $"{plan.Arranges}"));
            facts.Add((plan.TouchedSaves.Count == 1 ? "Restore point" : "Restore points", $"{plan.TouchedSaves.Count}"));
            // A reminder, not a state: Android can't tell PKForge whether another app is open.
            var cautions = plan.Sources.Where(s => s.Caution is not null && plan.TouchedSaves.Contains(s.Id)).ToList();
            notes.Add((cautions.Count switch
            {
                0 => "Close your emulators first.",
                1 => $"{Called(cautions[0].Id)}: {cautions[0].Caution}",
                _ when cautions.All(s => s.Caution == "Close the game first.") => $"Close these first: {string.Join(", ", cautions.Select(s => Called(s.Id)))}.",
                _ => string.Join("  ", cautions.Select(s => $"{Called(s.Id)}: {s.Caution}")),
            }, true));
            notes.Add((plan.Downgrades > 0 ? "Moves, Ability or Ball may change in an older game."
                : staging?.IllegalResults > 0 ? "Flagged ones still load in the game." : "They all move, or none do.", false));
        }
        else if (end == AutoEnd.Done)
        {
            var failed = _run!.Outcomes.Count(o => o.Status == LivingDexStepStatus.Failed);
            facts.Add(("In the dex", $"{_run.CoveredAfter}"));
            if (failed > 0) facts.Add(("Couldn't move", $"{failed}"));
            facts.Add(("Still to catch", $"{plan.Guides}"));
            facts.Add((_run.BackupIds.Count == 1 ? "Restore point" : "Restore points", $"{_run.BackupIds.Count}"));
            if (_run.BackupIds.Count > 0) notes.Add((TouchMode.On ? "Changed your mind? Restore points are in Settings, under Editing." : "Changed your mind? Home, then Restore points (R).", false));
        }
        else if (end == AutoEnd.Running) notes.Add((TouchMode.On ? "Keep PKForge open. Stop puts everything back." : "Keep PKForge open. Cancel puts everything back.", false));
        else if (_run is { } run)
            foreach (var line in TouchMode.On ? [run.Summary] : SummaryInk.Wrap(run.Summary, 12, 380).Take(2)) notes.Add((line, true));
        var into = plan.Options.DestinationId;
        return scene with
        {
            Step = 2, End = end,
            Heads = ["1 Where", "2 What", end switch { AutoEnd.None => "3 Ready to go", AutoEnd.Running => "3 Moving", AutoEnd.Done => "3 Done", _ => "3 Nothing changed" }],
            Keys = end switch
            {
                AutoEnd.None => [("+", staged > 0 ? $"Move {staged} Pokémon" : "Sort the Bank"), ("B", "Back")],
                AutoEnd.Running => [("B", "Cancel")],
                _ => [("A", "What's left"), ("B", "Close")],
            },
            Chosen = Destination, Moving = staged, Count = moves.Count, At = i => new AutoCell(LookOf(moves[i]), null, false, false),
            Crew = [.. Enumerable.Range(0, shown).Select(i => LookOf(moves[i * moves.Count / shown]))],
            Hero = _shelf?.Saves.GetValueOrDefault(into) is { } save ? AutopilotArt.HeroOf(save, Came) : null,
            From = (givers.Count == 0 ? "" : $"From {FromWhere(givers)}", over > 0 ? $"-{over}" : "0",
                givers.Count > 1 ? string.Join("   ", givers.Take(4).Select(g => $"{Called(g.Id)} {g.Count}")) + (givers.Count > 4 ? "   ..." : "") : ""),
            Into = ($"Into {The(into)}", over > 0 ? $"{plan.CoveredBefore} to {plan.CoveredBefore + over}" : $"{plan.CoveredBefore}", $"of {plan.TargetCount}"),
            Line = _runProgress.Message, Done = part, Facts = facts, Notes = notes,
        };
    }

    // ── The lower screen ───────────────────────────────────────────────────

    private (LivingDexPlan? Plan, bool Done, Stage Stage)? _below;

    /// <summary>The whole dex of the place in hand: there, arriving, lacking.</summary>
    private void ShowLower()
    {
        if (_shelf is not { } shelf || _stage is Stage.Intro or Stage.Running) return;
        var places = Places();
        var plan = _stage == Stage.Destination ? _place < places.Count ? _previewPlans.GetValueOrDefault(places[_place].Id) : null : _plan;
        var done = _stage == Stage.Result && _run?.Committed == true;
        if (_stage == Stage.Destination && plan is null && _place < places.Count)
        {
            _below = null;
            _lower.Show(PlaceOf(places[_place]), [], _ => "", false);
            return;
        }
        if (plan is null || _below == (plan, done, _dryRunDone ? Stage.Confirm : Stage.Review)) return;
        _below = (plan, done, _dryRunDone ? Stage.Confirm : Stage.Review);
        var marks = Enumerable.Repeat(AutopilotLower.Mark.There, plan.TargetCount).ToArray();
        foreach (var step in plan.Steps)
            if (step.Kind != LivingDexStepKind.Arrange && (uint)step.Ordinal < (uint)marks.Length)
                marks[step.Ordinal] = step.Fills && _outcomes.GetValueOrDefault(step)?.Status != LivingDexStepStatus.Failed ? AutopilotLower.Mark.Coming : AutopilotLower.Mark.Lacking;
        var source = shelf.Sources.First(s => s.Id == plan.Options.DestinationId);
        // The entries in the planner's own order.
        var cap = source.Kind == LivingDexSourceKind.Bank ? int.MaxValue : source.MaxSpeciesId;
        var entries = shelf.Catalog.Species.Where(id => id >= 1 && id <= cap)
            .SelectMany(id => (plan.Options.Forms ? shelf.Catalog.FormsOf(id) : [0]).Select(form => (Species: id, Form: form)))
            .Where(e => source.Storable is not { } storable || storable(e.Species, e.Form)).ToList();
        string Name(int i)
        {
            if (i >= entries.Count) return "";
            var form = entries[i].Form > 0 ? LivingDexCatalogBuilder.FormName(entries[i].Species, entries[i].Form) : "";
            return $"No. {entries[i].Species:000}  {SpeciesName(entries[i].Species)}{(form.Length > 0 ? $" ({form})" : "")}";
        }
        var place = ReferenceEquals(plan, _plan) && _stage != Stage.Destination ? Destination! : PlaceOf(source);
        _lower.Show(place, marks, Name, done);
    }

    // ── Choices ────────────────────────────────────────────────────────────

    private async Task ChooseDestinationAsync(string id)
    {
        if (_applying) return;
        var changed = id != _options.DestinationId || _plan is null;
        _options = _options with { DestinationId = id };
        Preferences.Default.Set(DestinationKey, id);
        MenuSounds.Play(MenuSound.Open);
        SetStage(Stage.Review);
        if (changed) await ReplanAsync();
    }

    /// <summary>Lets the player put the Bank living dex region on boxes they already made for it.</summary>
    private async Task PickBankStartAsync()
    {
        if (_plan is not { } plan || plan.Sources.FirstOrDefault(s => s.Id == LivingDexPlanner.BankId) is not { } bank) return;
        var span = LivingDexPlanner.BoxesFor(plan.TargetCount);
        var perBox = bank.Holdings.Where(h => !h.IsParty).GroupBy(h => h.Box).ToDictionary(g => g.Key, g => g.Count());
        const string automatic = "First empty boxes";
        var choices = new List<PadOption>
        {
            new(automatic, Detail: $"From box {LivingDexPlanner.FirstEmptyStretch(bank, span) + 1}"),
        };
        for (var box = 0; box <= bank.BoxCount; box++)
        {
            var inside = Enumerable.Range(box, span).Sum(b => perBox.GetValueOrDefault(b));
            var where = $"Boxes {box + 1} to {box + span}";
            choices.Add(new PadOption($"Box {box + 1}", Detail: inside == 0 ? $"{where} are empty." : $"{where} hold {inside} Pokémon."));
        }

        var choice = await PadMenu.ShowAsync(_host, "Start the living dex at…",
            "Other Pokémon already in those boxes stay put and take up the space.",
            [.. choices]);
        if (choice is null) return;
        LivingDexAutopilot.BankStartBox = choice == automatic ? null : int.Parse(choice.AsSpan(4), CultureInfo.InvariantCulture) - 1;
        await ReplanAsync();
    }

    private string DetailLine(LivingDexStep step)
    {
        var name = MonName(step);
        if (step.Kind == LivingDexStepKind.Guide)
            return $"{name}: nobody on your shelf has one. " + (_guideHints.GetValueOrDefault((step.Species, step.Form)) ?? "Looking up where to catch it…");
        if (step.Blocked is not null) return $"{name} stays where it is: {step.Blocked}";

        var lines = new List<string>();
        var from = step.Holding is { IsParty: true } ? "the party" : step.Holding is { } h ? $"box {h.Box + 1}, space {h.Slot + 1}" : "?";
        var to = step.Destination is { } d ? $"box {d.Box + 1}, space {d.Slot + 1}" : "?";
        var into = Called(_plan?.Options.DestinationId);
        lines.Add(step.Kind switch
        {
            LivingDexStepKind.EvolveAndMove => $"{name}: a spare {SpeciesName(step.FromSpecies)} in {Called(step.SourceId)} ({from}) evolves by trade, then moves to {into} ({to}).",
            LivingDexStepKind.Arrange => $"{name}: already in the Bank; it moves to its own space ({to}).",
            _ => $"{name}: moves from {Called(step.SourceId)} ({from}) to {into} ({to}).",
        });
        var outcome = _outcomes.GetValueOrDefault(step);
        if (outcome?.Status == LivingDexStepStatus.Failed) lines.Add($"The check says it can't move: {outcome.Message} It stays where it is.");
        lines.AddRange(LivingDexPlanSummary.Caveats(step.Warnings, outcome?.Legal).Select(c => c.Long));
        if (outcome is { Status: not LivingDexStepStatus.Failed }) lines.AddRange(outcome.Warnings.Take(2));
        return string.Join(" ", lines);
    }

    /// <summary>Where to catch it, from the offline encounter data, in the player's own games first.</summary>
    private void WarmGuideHint(LivingDexStep step)
    {
        var key = (step.Species, step.Form);
        if (_guideHints.ContainsKey(key) || _encounters is null || _shelf is null) return;
        _guideHints[key] = "Looking up where to catch it…";
        var owned = _shelf.Saves.Values.Select(s => LivingDexAutopilot.CartridgeName(s.Identity?.GameLabel ?? s.GameLabel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _ = Task.Run(() =>
        {
            string hint;
            try
            {
                var games = _encounters.Describe(step.Species, step.Form).Where(g => g.Obtainable).Select(g => LivingDexAutopilot.CartridgeName(g.GameName)).Distinct().ToList();
                // Whole names only: "Red" is not "FireRed", "Gold" is not "HeartGold".
                var mine = games.Where(g => g.Split(['/', ',', '&'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Any(part => owned.Contains(part))).ToList();
                hint = mine.Count > 0 ? $"Catch it in {string.Join(", ", mine.Take(4))}."
                    : games.Count > 0 ? $"Not in your games. You can find it in {string.Join(", ", games.Take(3))}{(games.Count > 3 ? "…" : "")}."
                    : "It isn't found in the wild or as a gift, so look for an event or a trade.";
            }
            catch (Exception)
            {
                hint = "";
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _guideHints[key] = hint;
                if (_closed || _stage != Stage.Review) return;
                Refresh();
            });
        });
    }

    private Task ToggleShiny()
    {
        _options = _options with { Shiny = !_options.Shiny };
        return ReplanAsync();
    }

    private Task ToggleForms()
    {
        _options = _options with { Forms = !_options.Forms };
        return ReplanAsync();
    }

    private Task ToggleParty()
    {
        _options = _options with { IncludeParty = !_options.IncludeParty };
        return ReplanAsync();
    }

    private Task ToggleDowngrades()
    {
        _options = _options with { AllowDowngrades = !_options.AllowDowngrades };
        return ReplanAsync();
    }

    private async Task ToggleLastCopiesAsync()
    {
        if (!_options.AllowLastCopies && !await PadMenu.ConfirmAsync(_host, "Take a game's only one?",
                "A game could give away the only one it has of a species.", "Allow"))
            return;
        _options = _options with { AllowLastCopies = !_options.AllowLastCopies };
        await ReplanAsync();
    }

    private async Task ActivateAsync()
    {
        if (_applying || _busy) return;
        if (_stage == Stage.Destination)
        {
            var places = Places();
            if (_place >= places.Count) return;
            var source = places[_place];
            if (source.IsExcluded)
                await PadMenu.ShowAsync(_host, $"{source.Label} is left out", source.ExclusionReason ?? LivingDexPlanner.Describe(source.Exclusion), "OK");
            else await ChooseDestinationAsync(source.Id);
            return;
        }
        if (_stage != Stage.Review) return;
        if (_option >= 0)
        {
            await (Options()[_option].Id switch
            {
                "shiny" => ToggleShiny(), "forms" => ToggleForms(), "last" => ToggleLastCopiesAsync(), "party" => ToggleParty(), "older" => ToggleDowngrades(), _ => PickBankStartAsync(),
            });
            return;
        }
        if (_plate >= 0) { MenuSounds.Play(MenuSound.Open); OpenGroup(Others[_plate].Id); return; }
        var group = Opened;
        if (_cell < group.Steps.Count) await ShowDetailsAsync(group.Steps[_cell]);
        else if (_cell < group.Count && group.Skipped[_cell - group.Steps.Count] is { } skipped)
            await PadMenu.ShowAsync(_host, $"{skipped.Label} is left out", skipped.Reason, "OK");
    }

    private void OpenGroup(string id)
    {
        LetGo();
        RewindTouch();
        (_open, _cell, _firstRow, _plate, _option) = (id, 0, 0, -1, -1);
        Refresh();
    }

    private async Task ShowDetailsAsync(LivingDexStep step)
    {
        if (_applying) return;
        if (step.Kind == LivingDexStepKind.Guide)
        {
            // The same "How to get" answer the Collection dex gives, for every game.
            var session = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.CurrentSession;
            await EncounterGallery.ShowAllGamesForSpeciesAsync(_host, _viewModel, session, step.Species, () => { });
            return;
        }
        await PadMenu.ShowAsync(_host, MonName(step), DetailLine(step), "OK");
    }

    /// <summary>Review → Confirm, once the check has staged the plan.</summary>
    private async Task ContinueAsync()
    {
        if (_applying || _busy || _stage != Stage.Review || _plan is not { } plan) return;
        if (!plan.HasWork)
        {
            await PadMenu.ShowAsync(_host, "Nothing to move", plan.CoveredBefore >= plan.TargetCount ? "This living dex is complete." : "You have to catch the rest.", "OK");
            return;
        }
        if (_staging is not { } staging || !ReferenceEquals(staging.Plan, plan))
        {
            await PadMenu.ShowAsync(_host, "One moment", _dryRunDone
                ? _stageLine : "Still checking. Try again in a moment.", "OK");
            return;
        }
        if (staging.Staged == 0 && plan.Arranges == 0)
        {
            await PadMenu.ShowAsync(_host, "Nothing can move", "None of them can move. Open \"can't move\" to see why.", "OK");
            return;
        }
        MenuSounds.Play(MenuSound.Open);
        SetStage(Stage.Confirm);
    }

    // ── Apply ──────────────────────────────────────────────────────────────

    private async Task ApplyAsync()
    {
        if (_applying || _busy || _stage != Stage.Confirm || _plan is not { } plan || _shelf is null) return;
        if (_staging is not { } staging || !ReferenceEquals(staging.Plan, plan)) { SetStage(Stage.Review); return; }

        _applying = true;
        _runProgress = (0, 0, "Starting…");
        SetStage(Stage.Running);
        var cts = _applyCts = new CancellationTokenSource();
        var executor = LivingDexAutopilot.CreateExecutor();
        var progress = new Progress<LivingDexProgress>(p =>
        {
            if (!_applying) return;
            _runProgress = (p.Done, p.Total, p.Message);
            // One sets off for each part done.
            var due = p.Total <= 0 || p.Phase == LivingDexPhase.RollingBack ? 0 : (int)MathF.Round(CrewSize * Math.Clamp(p.Done / (float)p.Total, 0, 1));
            if (p.Phase == LivingDexPhase.RollingBack) _setOff.Clear();
            while (_setOff.Count < due) _setOff.Add(Math.Max(Environment.TickCount64, _setOff.Count > 0 ? _setOff[^1] + 220 : 0));
            Move();
            Refresh();
        });

        LivingDexRunResult result;
        try
        {
            result = await Task.Run(() => executor.CommitAsync(staging, progress, cts.Token));
        }
        catch (Exception error)
        {
            result = new LivingDexRunResult(false, false, $"Stopped. {ErrorText.Plain(error)}", [], new Dictionary<string, string>(), plan.CoveredBefore, plan.CoveredBefore, error.Message);
        }
        _applying = false;
        _applyCts = null;
        _outcomes = ByStep(result.Outcomes);
        _run = result;
        if (!result.Committed) _setOff.Clear();

        if (result.Committed && plan.DestinationKind == LivingDexSourceKind.Bank && LivingDexAutopilot.BankStartBox is null)
            LivingDexAutopilot.BankStartBox = plan.BankStartBox;
        await RefreshOpenSaveAsync(plan);
        SetStage(Stage.Result);
    }

    /// <summary>Result → the updated plan: re-read the shelf, the next plan starts from what the files now hold.</summary>
    private async Task FinishAsync()
    {
        if (_stage != Stage.Result || _busy) return;
        _staging?.Dispose();
        _staging = null;
        _run = null;
        await LoadAsync(firstLoad: false);
    }

    /// <summary>A touched save that is open in PKForge is reopened, so its boxes show the new truth.
    /// If that fails the save is closed: the old in-memory session must never be written back
    /// over the file, which would undo (or duplicate) what Autopilot moved.</summary>
    private async Task RefreshOpenSaveAsync(LivingDexPlan plan)
    {
        var sessions = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>();
        if (sessions?.Current is not { } current || !plan.TouchedSaves.Contains(current.Document.DocumentId)) return;
        try
        {
            await sessions.OpenAsync(current.Document);
            _viewModel.RefreshFromCurrentSession();
        }
        catch (Exception error)
        {
            sessions.Close();
            _viewModel.Disconnect();
            _viewModel.Status = $"Open the game again to see the changes. {ErrorText.Plain(error)}";
        }
    }

    private void CancelApply()
    {
        if (!_applying) return;
        _applyCts?.Cancel();
        _runProgress = (_runProgress.Done, _runProgress.Total, "Stopping after the current game…");
        Refresh();
    }

    // ── How it works, and the tour ─────────────────────────────────────────

    private void ShowIntro()
    {
        if (_applying || _stage is Stage.Intro or Stage.Result) return;
        _beforeIntro = _stage;
        MenuSounds.Play(MenuSound.Open);
        SetStage(Stage.Intro);
    }

    private void CloseIntro()
    {
        Preferences.Default.Set(IntroSeenKey, true);
        MenuSounds.Closed(this);
        SetStage(_beforeIntro);
    }

    /// <summary>The next stop belongs to this step, and what it points at is there.</summary>
    private bool TourShown => !_closed && !_busy && _shelf is not null && _tour < Tour.Length && Tour[_tour].Stage == _stage && _tour switch
    {
        1 => Places() is var places && _place < places.Count && _previewPlans.ContainsKey(places[_place].Id),
        2 => _dryRunDone && Opened.Count > 0,
        _ => true,
    };

    private void SaveTour(int next)
    {
        _tour = next;
        Preferences.Default.Set(TourKey, next);
        if (next >= Tour.Length) Preferences.Default.Set(IntroSeenKey, true);
        Refresh();
    }

    // ── Keys ───────────────────────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        if (TouchMode.On) { PressTouch(button); return true; }
        var before = (_place, _cell, _plate, _option);
        var taken = Answer(button);
        if ((_place, _cell, _plate, _option) == before) _router?.Still();
        return taken;
    }

    private bool Answer(PadButton button)
    {
        if (_applying)
        {
            if (button == PadButton.B) CancelApply();
            return true; // nothing else while saves are being written
        }
        if (_shelf is null || _busy) return true;
        if (TourShown)
        {
            if (button is PadButton.A or PadButton.Start) SaveTour(_tour + 1);
            else if (button == PadButton.B) SaveTour(Tour.Length); // never offered again on its own
            return true;
        }
        if (_stage == Stage.Intro)
        {
            if (button == PadButton.A) { SaveTour(0); MenuSounds.Closed(this); SetStage(Stage.Destination); }
            else if (button is PadButton.B or PadButton.Start or PadButton.Select) CloseIntro();
            return true;
        }
        _scroller.Stop();
        if (button is PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right or PadButton.A && Regrip()) return true;
        switch (button)
        {
            case PadButton.Up: Walk(0, -1); break;
            case PadButton.Down: Walk(0, 1); break;
            case PadButton.Left: Walk(-1, 0); break;
            case PadButton.Right: Walk(1, 0); break;
            case PadButton.A when _stage == Stage.Result: _ = FinishAsync(); break;
            case PadButton.A: _ = ActivateAsync(); break;
            case PadButton.B: Back(); break;
            case PadButton.Select: ShowIntro(); break;
            case PadButton.Start when _stage == Stage.Review: _ = ContinueAsync(); break;
            case PadButton.Start when _stage == Stage.Confirm: _ = ApplyAsync(); break;
        }
        return true;
    }

    private void Back()
    {
        if (_stage is Stage.Review or Stage.Confirm) MenuSounds.Closed(this);
        switch (_stage)
        {
            case Stage.Review when Opened.Id != Moves: OpenGroup(Moves); break;
            case Stage.Review: SetStage(Stage.Destination); break;
            case Stage.Confirm: SetStage(Stage.Review); break;
            default: Close(); break;
        }
    }

    private void Walk(int dx, int dy)
    {
        if (_stage == Stage.Destination)
        {
            _place = Math.Clamp(_place + dy + dx * 5, 0, Math.Max(0, Places().Count - 1));
            Refresh();
            return;
        }
        if (_stage != Stage.Review) return;
        var (count, columns, plates, options) = (Opened.Count, _chip.Columns, Others.Count, Options().Count);
        if (_option >= 0)
        {
            var to = _option + dx + dy * 3;
            if (dy < 0 && _option < 3)
            {
                var third = _option;
                _option = -1;
                if (plates > 0) _plate = third * plates / 3;
            }
            else if (dx == 0 ? to < options : to >= 0 && to < options && to / 3 == _option / 3) _option = to;
            else if (dy > 0 && _option / 3 < (options - 1) / 3) _option = options - 1;
        }
        else if (_plate >= 0)
        {
            if (dx != 0) _plate = Math.Clamp(_plate + dx, 0, plates - 1);
            else if (dy > 0) (_option, _plate) = (Math.Min(2, _plate * 3 / plates), -1);
            else if (count > 0) _plate = -1;
        }
        else if (dx != 0) _cell = Math.Clamp(_cell + dx, 0, Math.Max(0, count - 1));
        else if (_cell + dy * columns >= 0 && _cell + dy * columns < count) _cell += dy * columns;
        else if (dy > 0 && _cell / columns < (count - 1) / columns) _cell = count - 1;
        else if (dy > 0)
        {
            var column = _cell % columns;
            if (plates > 0) _plate = Math.Min(plates - 1, column * plates / columns);
            else _option = Math.Min(2, column * 3 / columns);
        }
        Refresh();
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (TouchMode.On) { _pad?.Hide(); Board.Touch(args); return; }
        if (_scroller.Handle(args) is not { } at) return;
        if (TourShown) OnPadButton(_chip.OnSkip(at) ? PadButton.B : PadButton.A);
        else if (_chip.HitAt(at) is { } hit) Tap(hit);
    }

    private float RowPitch => MathF.Max(1, _chip.Pitch(_stage == Stage.Destination ? 0 : 1));
    private float First => _stage == Stage.Destination ? _firstPlace : _firstRow;
    private int MostFirst => TourShown || _busy ? 0 : _stage switch
    {
        Stage.Destination => Math.Max(0, Places().Count - AutopilotChip.PlacesShown),
        Stage.Review => Math.Max(0, (Opened.Count + _chip.Columns - 1) / _chip.Columns - AutopilotChip.CellRows),
        _ => 0,
    };

    /// <summary>The list moves under the finger; the cursor stays on its own.</summary>
    private void Scroll(float first)
    {
        if (MostFirst is not (> 0 and var most)) return;
        first = Math.Clamp(first, 0, most);
        // Less than a pixel from a whole row is that row.
        if (MathF.Abs(first - MathF.Round(first)) < 0.005f) first = MathF.Round(first);
        if (MathF.Abs(first - First) < 0.0005f) return;
        if (_stage == Stage.Destination) _firstPlace = first;
        else _firstRow = first;
        _loose = true;
        _version++;
        _frame.Request();
    }

    /// <summary>The list goes back to whole rows around its cursor.</summary>
    private void LetGo()
    {
        _scroller.Stop();
        _loose = false;
    }

    /// <summary>The pad again after a finger. True when the cursor had been left behind: it comes back to what is in sight, and that is all.</summary>
    private bool Regrip()
    {
        if (!_loose || _stage is not (Stage.Destination or Stage.Review)) return false;
        LetGo();
        var (place, cell) = (_place, _cell);
        if (_stage == Stage.Destination)
        {
            var first = (int)MathF.Round(_firstPlace);
            _place = Math.Clamp(_place, first, first + AutopilotChip.PlacesShown - 1);
        }
        else if (Opened.Count > 0)
        {
            var (first, columns) = ((int)MathF.Round(_firstRow), _chip.Columns);
            _cell = Math.Min(Opened.Count - 1, Math.Clamp(_cell / columns, first, first + AutopilotChip.CellRows - 1) * columns + _cell % columns);
        }
        Refresh();
        return place != _place || (cell != _cell && _plate < 0 && _option < 0);
    }

    /// <summary>A finger chose this place: its row grows where it is, whole on the screen.</summary>
    private void Choose(int place)
    {
        if (_loose)
        {
            if (place > _place) _firstPlace -= AutopilotChip.TallPushed(_firstPlace, _place);
            _firstPlace = Math.Clamp(_firstPlace, place - AutopilotChip.PlacesShown + 1, place);
        }
        _place = place;
        Refresh();
    }

    private void Tap(ChipHit hit)
    {
        if (hit.Kind.StartsWith("key:", StringComparison.Ordinal))
        {
            OnPadButton(hit.Kind[4..] switch { "A" => PadButton.A, "B" => PadButton.B, "+" => PadButton.Start, _ => PadButton.Select });
            return;
        }
        if (_applying || _busy || _shelf is null) return;
        switch (hit.Kind)
        {
            case "place" when hit.Index == _place: _ = ActivateAsync(); break;
            case "place": Choose(hit.Index); break;
            case "cell" when hit.Index == _cell && _plate < 0 && _option < 0: _ = ActivateAsync(); break;
            case "cell":
                (_cell, _plate, _option) = (hit.Index, -1, -1);
                if (_loose) _firstRow = Math.Clamp(_firstRow, _cell / _chip.Columns - AutopilotChip.CellRows + 1, _cell / _chip.Columns);
                Refresh();
                break;
            case "plate": (_plate, _option) = (hit.Index, -1); _ = ActivateAsync(); break;
            case "option": (_plate, _option) = (-1, hit.Index); Refresh(); _ = ActivateAsync(); break;
            // A leaf already answered opens again; the one ahead is the next step.
            case "leaf" when hit.Index == 0 && _stage is Stage.Review or Stage.Confirm && hit.Index == 0: MenuSounds.Closed(this); SetStage(Stage.Destination); break;
            case "leaf" when hit.Index == 1 && _stage == Stage.Confirm: MenuSounds.Closed(this); SetStage(Stage.Review); break;
            case "leaf" when hit.Index == 1 && _stage == Stage.Destination: if (!Regrip()) _ = ActivateAsync(); break;
            case "leaf" when hit.Index == 2 && _stage == Stage.Review: _ = ContinueAsync(); break;
        }
    }

    private void Close()
    {
        if (_applying || _closed) return;
        _closed = true;
        TouchMode.Changed -= Refresh;
        FreeTouch();
        _motion.Stop();
        _beat?.Stop();
        _scroller.Stop();
        _stageCts?.Cancel();
        _previewCts?.Cancel();
        _staging?.Dispose();
        _staging = null;
        _router?.Remove(this);
        _claim?.Release();
        if (_second is not null && ReferenceEquals(_second.AutopilotLower, _lower)) _second.AutopilotLower = null;
        _host.Remove(_overlay);
        _result.TrySetResult(true);
    }
}
