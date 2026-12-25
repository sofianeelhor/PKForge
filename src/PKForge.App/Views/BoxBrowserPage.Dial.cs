using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

// The save page as it is drawn: the party on the disc, the open box beside it, the Pokémon's file at
// the right. The party is always on show, so BoxIndex -1 only says the cursor stands on it; the box
// beside it is _shownBox.
public sealed partial class BoxBrowserPage : IPadRightStickHandler
{
    private SaveDial _dial = null!;
    private int _shownBox;
    private MonSummary? _shown;
    private (int Box, int Slot) _shownAt;
    private bool _shownPending;
    private bool _shownCries;
    private string? _expShort;

    private int BoxTotal => _viewModel.BoxCount;
    private bool OnTeam => _viewModel.BoxIndex == -1;

    private SlotSummary[] _boxSlots = [];
    private (IReadOnlyList<SlotSummary>? All, int Box) _boxSlotsOf;

    /// <summary>The slots of the box on show, wherever the cursor is.</summary>
    private SlotSummary[] BoxSlots()
    {
        // The view model never writes into its array: another one is another picture.
        var all = _viewModel.AllSlots;
        if (!ReferenceEquals(_boxSlotsOf.All, all) || _boxSlotsOf.Box != _shownBox)
        {
            _boxSlots = SlotsOf(_shownBox);
            _boxSlotsOf = (all, _shownBox);
        }
        return _boxSlots;
    }

    private SlotSummary[] SlotsOf(int box) => [.. _viewModel.AllSlots.Where(s => s.Box == box).OrderBy(s => s.Slot)];

    // ── The party ──────────────────────────────────────────────────────────

    private DialMember?[] _team = new DialMember?[6];
    private (ISaveEngineSession? Session, long Generation, IReadOnlyList<SlotSummary>? All) _teamOf;

    private DialMember?[] Team()
    {
        var session = _sessionsFor();
        var all = _viewModel.AllSlots;
        if (ReferenceEquals(_teamOf.Session, session) && _teamOf.Generation == _viewModel.MutationGeneration && ReferenceEquals(_teamOf.All, all)) return _team;
        _teamOf = (session, _viewModel.MutationGeneration, all);
        return _team = TeamOf(session, all);
    }

    private static DialMember?[] TeamOf(ISaveEngineSession? session, IEnumerable<SlotSummary> all)
    {
        var team = new DialMember?[6];
        if (session is not null)
            foreach (var slot in all.Where(s => s.Box == -1 && s.Species is not null && s.Slot is >= 0 and < 6))
            {
                try
                {
                    var detail = session.ReadEntity(-1, slot.Slot);
                    var most = detail.Stats is { Count: > 0 } stats ? stats[0] : 0;
                    team[slot.Slot] = new(slot, detail.Level, most > 0 ? Math.Clamp(detail.CurrentHp / (float)most, 0, 1) : 1);
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
                {
                    team[slot.Slot] = new(slot, 0, 1);
                }
            }
        return team;
    }

    private void ForgetPictures()
    {
        _boxSlotsOf = default;
        _teamOf = default;
    }

    // ── The cursor over both ───────────────────────────────────────────────

    /// <summary>Brings the cursor to a slot of the box on show, or to a party member.</summary>
    private void PointAt(bool team, int slot)
    {
        if (team == OnTeam) _viewModel.SelectSlot(slot);
        else if (team) _viewModel.JumpTo(-1, slot);
        else _viewModel.JumpTo(_shownBox, Math.Clamp(slot, 0, Math.Max(0, BoxSlots().Length - 1)));
    }

    // Which party member stands beside each row of the box, and back.
    private static readonly int[] TeamBeside = [0, 2, 3, 4, 5], RowBeside = [0, 0, 1, 2, 3, 4];

    /// <summary>One step: left from the box's first column goes to the party, right comes back.</summary>
    private bool StepCursor(FocusDirection direction)
    {
        _grabTravelled = true;
        // An area being swept stays on its page.
        if (_viewModel.PendingRectangle is null)
        {
            var columns = Dial.ColumnsOf(BoxSlots().Length);
            if (OnTeam && direction == FocusDirection.Right && BoxTotal > 0)
            {
                PointAt(false, RowBeside[Math.Clamp(_viewModel.SelectedSlot, 0, 5)] * columns);
                return true;
            }
            if (!OnTeam && direction == FocusDirection.Left && Math.Max(0, _viewModel.SelectedSlot) % columns == 0)
            {
                PointAt(true, TeamBeside[Math.Clamp(_viewModel.SelectedSlot / columns, 0, 4)]);
                return true;
            }
        }
        return _viewModel.MoveCursor(direction);
    }

    /// <summary>L and R: the box beside the party turns; the cursor keeps its place.</summary>
    private void TurnBox(int by)
    {
        if (_viewModel.Save is null || BoxTotal == 0) return;
        _grabTravelled = true;
        PerfTrace.Mark("box");
        PerfTrace.Mark("box.settle");
        var next = (_shownBox + by + BoxTotal) % BoxTotal;
        if (OnTeam)
        {
            _shownBox = next;
            RefreshLockedSlots();
            _canvas.InvalidateSurface();
            return;
        }
        _viewModel.JumpTo(next, Math.Max(0, _viewModel.SelectedSlot));
    }

    /// <summary>The page always has a cursor: whatever dropped the selection gets the first slot back.</summary>
    private void EnsureCursor()
    {
        if (_viewModel.Save is null || _viewModel.SelectedSlot >= 0) return;
        Dispatcher.Dispatch(() =>
        {
            if (_attachedToViewModel && _viewModel.Save is not null && _viewModel.SelectedSlot < 0) _viewModel.SelectSlot(0);
        });
    }

    private void OnDialChanged(string? property)
    {
        switch (property)
        {
            case nameof(BoxBrowserViewModel.Save):
                ForgetPictures();
                if (_shownBox >= BoxTotal) _shownBox = 0;
                break;
            case nameof(BoxBrowserViewModel.BoxIndex):
                if (_viewModel.BoxIndex >= 0) _shownBox = _viewModel.BoxIndex;
                break;
            case nameof(BoxBrowserViewModel.SelectedSlot):
                EnsureCursor();
                break;
            case nameof(BoxBrowserViewModel.Selected) or nameof(BoxBrowserViewModel.LegalityBadge):
                if (property == nameof(BoxBrowserViewModel.Selected)) WarmFront();
                QueueFile();
                break;
        }
    }

    /// <summary>The picture for the file's head loads while the file is read: both are there for the first drawing.</summary>
    private void WarmFront()
    {
        var slots = _viewModel.VisibleSlots;
        if (_viewModel.Selected is { IsEmpty: false } && _viewModel.SelectedSlot is >= 0 and var at && at < slots.Count && slots[at] is { Species: not null, IsEgg: false } slot)
            _sprites.TryGetShowdownFront(slot.Look, static () => { }, out _);
    }

    // ── The Pokémon's file ─────────────────────────────────────────────────

    private bool _fileQueued;
    // The file before its verdict: one object for as long as the Pokémon is the same.
    private MonSummary? _shownBuilt;

    // Selected and its verdict change together on a cursor step: one read for both.
    private void QueueFile()
    {
        if (_fileQueued) return;
        _fileQueued = true;
        Dispatcher.Dispatch(() =>
        {
            _fileQueued = false;
            ReadFileAsync().Observe("box", ReportScreenError);
        });
    }

    private async Task ReadFileAsync()
    {
        var detail = _viewModel.Selected;
        if (detail is null) return; // between two boxes: the last one stays until the next is known
        var session = _sessionsFor();
        var service = IPlatformApplication.Current?.Services.GetService<IMonSummaryService>();
        MonSummary? built = null;
        if (!detail.IsEmpty && session is not null && service is not null)
            built = await SlotSummaries.Of(service, session, _viewModel.MutationGeneration, detail.Box, detail.Slot);
        if (!ReferenceEquals(_viewModel.Selected, detail)) return;
        var pending = false;
        _shown = session is null ? null : SlotSummaries.WithVerdict(built, _viewModel, session, out pending);
        _shownPending = pending;
        if (!ReferenceEquals(built, _shownBuilt)) _expShort = built is null || session is null ? null : ExpLeft(session, detail);
        _shownBuilt = built;
        _shownCries = _shown is { } m && CryButton.Shows(m.Species, m.Form, m.Generation, m.Traits.Gigantamax, m.IsEgg);
        if (_shownAt != (detail.Box, detail.Slot)) _criedAt = 0;
        _shownAt = (detail.Box, detail.Slot);
        _canvas.InvalidateSurface();
    }

    /// <summary>What is left to the next level, for the file's head.</summary>
    private static string? ExpLeft(ISaveEngineSession session, EntityDetail mon)
    {
        try
        {
            if (InfoPickers.Info?.GetExpToNext(session, mon.Box, mon.Slot, mon.Level) is not { } left) return null;
            return mon.Level >= 100 ? "Max level" : $"{left:N0} to Lv. {Math.Max(1, mon.Level) + 1}";
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return null; }
    }

    // ── The editor ─────────────────────────────────────────────────────────

    private DialEditor? _editor;
    private bool _settling;

    /// <summary>
    /// A menu says what will be done to a place, and an editor changes the open session itself: they open once every
    /// edit and move asked for is written. False when the player went on to something else meanwhile, or already waits.
    /// </summary>
    /// <param name="anywhere">It is not about the place under the cursor, which may go on.</param>
    private async Task<bool> SettledHereAsync(bool anywhere = false)
    {
        var settled = _viewModel.SettledAsync();
        if (settled.IsCompletedSuccessfully) return true;
        if (_settling) return false;
        _settling = true;
        var place = (_viewModel.BoxIndex, _viewModel.SelectedSlot);
        try { await settled; }
        finally { _settling = false; }
        return (anywhere || place == (_viewModel.BoxIndex, _viewModel.SelectedSlot)) && _viewModel.CarrySource is null
            && IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) != false;
    }

    /// <summary>Opens the editor on the Pokémon under the cursor. With <paramref name="press"/>, straight
    /// on that field, as if it had been chosen there.</summary>
    private async Task EditAsync(string? press = null)
    {
        if (_editor is not null || Denied(SaveAction.EditMon) || !await SettledHereAsync()) return;
        if (_viewModel.Selected is not { IsEmpty: false } || _viewModel.SelectedSlot is not (>= 0 and var slot)) return;
        if (IPlatformApplication.Current?.Services.GetService<ISaveSessionService>() is not { CurrentSession: not null } sessions) return;
        _editor = new DialEditor(_hostGrid, _viewModel, sessions, _sprites, OpenGame()?.ArtLabel, _viewModel.BoxIndex, slot, press);
        if (press is not null) _editor.Press(press);
        try { await _editor.Completion; }
        finally { _editor = null; }
        ForgetPictures();
        await ReadFileAsync();
    }

    /// <summary>
    /// Something wants to take the player elsewhere (a widget, a shortcut, the system's back): what is
    /// not saved in the editor is asked about first. True when it may go on.
    /// </summary>
    internal async Task<bool> SettleBeforeLinkAsync() => _editor is null || await _editor.LeaveAsync();

    /// <summary>The system's back closes the editor first, after the same question as B.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (TouchMode.On) return LeaveStep();
        if (_editor is null) return base.OnBackButtonPressed();
        _editor.LeaveAsync().Observe("box", ReportScreenError);
        return true;
    }

    // ── What the page says ─────────────────────────────────────────────────

    private (ISaveEngineSession? Session, long Generation, string Trainer, string? Time) _who;

    private (string Trainer, string? Time) Who(ISaveEngineSession? session)
    {
        if (session is null) return ("", null);
        if (!ReferenceEquals(_who.Session, session) || _who.Generation != _viewModel.MutationGeneration)
        {
            string name = "";
            string? time = null;
            try
            {
                name = session.GetTrainer().Name;
                if (session.GetTrainerStats() is { SupportsPlayTime: true } stats) time = $"{stats.PlayTimeHours}:{stats.PlayTimeMinutes:00}";
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException) { }
            _who = (session, _viewModel.MutationGeneration, name, time);
        }
        return (_who.Trainer, _who.Time);
    }

    /// <param name="swaps">Setting down here what is held makes somebody leave.</param>
    private IReadOnlyList<(string Key, string Text)> LegendKeys(bool swaps)
    {
        if (_fan is { } fan)
            return
            [
                ("LR", fan.Face == 1 ? "Tools" : "Save"), ("A", "Open"), ("B", "Close"),
            ];
        if (_menu is { } menu) return [("A", menu.Chosen?.Page is null ? menu.Sheet.Verb : "Choose"), ("B", menu.Path.Count > 1 ? "Back" : "Close")];
        if (_groupHeld) return [("LR", "Box"), ("A", swaps ? "Swap" : $"Place {_viewModel.MarkedCount}"), ("B", "Put back")];
        if (_viewModel.SelectMode && !_marking)
            return [("-", "Boxes"), ("LR", "Box"), ("Y", "Select"), ("X", "Actions"), ("A", $"Grab {_viewModel.MarkedCount}"), ("B", "Clear")];
        if (_viewModel.SelectMode)
            return
            [
                ("A", _viewModel.IsMarked(_viewModel.BoxIndex, Math.Max(0, _viewModel.SelectedSlot)) ? "Unmark" : "Mark"),
                ("-", _viewModel.CurrentBoxFullyMarked ? "Clear box" : "Whole box"), ("LR", "Box"), ("X", "Actions"), ("B", "Done"),
            ];
        if (_viewModel.CarrySource is not null) return [("LR", "Box"), ("A", swaps ? "Swap" : "Place"), ("B", "Put back")];
        var slots = _viewModel.VisibleSlots;
        var bare = Math.Max(0, _viewModel.SelectedSlot) is var at && (at >= slots.Count || slots[at].Species is null);
        return bare
            ? [("-", "Boxes"), ("+", "Menu"), ("Y", "Select"), ("A", "Add"), ("B", "Back")]
            : [("-", "Boxes"), ("+", "Menu"), ("Y", "Select"), ("X", "Actions"), ("A", "Grab"), ("B", "Back")];
    }

    private DialWall? WallOf(ISaveEngineSession? session, int box)
    {
        if (session is null || box < 0) return null;
        if (!_wallAssets.TryGetValue(box, out var asset) || _wallsOf != (session, _viewModel.MutationGeneration))
        {
            if (_wallsOf != (session, _viewModel.MutationGeneration)) _wallAssets.Clear();
            _wallsOf = (session, _viewModel.MutationGeneration);
            _wallAssets[box] = asset = WallpaperAsset(session, box);
        }
        return WallNamed(asset);
    }

    private DialWall? WallNamed(string? asset) => asset is null ? null : WallpaperOf(asset, out _);

    private readonly Dictionary<int, string> _wallAssets = [];
    private (ISaveEngineSession? Session, long Generation) _wallsOf;

    private SaveScene Scene()
    {
        var session = _sessionsFor();
        var slots = BoxSlots();
        var team = OnTeam;
        var marks = _viewModel.SelectMode ? _viewModel.MarkedPlaces : [];
        var (boxMarks, teamMarks) = (new HashSet<int>(), new HashSet<int>());
        foreach (var (box, slot) in marks)
            if (box == _shownBox) boxMarks.Add(slot); else if (box == -1) teamMarks.Add(slot);
        // An area being swept already shows what letting go will do.
        if (_viewModel.PendingRectangle is { } area)
        {
            var here = team ? teamMarks : boxMarks;
            foreach (var slot in _viewModel.VisibleSlots)
                if (slot.Species is not null && _viewModel.InPendingRectangle(slot.Slot))
                    if (area.Mark) here.Add(slot.Slot); else here.Remove(slot.Slot);
        }

        IReadOnlyList<SlotSummary> held = [];
        HashSet<int> lifted = [], teamLifted = [];
        IReadOnlyList<int> landing = [];
        IReadOnlyList<DialTrade> trades = [];
        var cursor = Math.Max(0, _viewModel.SelectedSlot);
        if (_viewModel.CarrySource is { } source && _viewModel.CarriedSummary is { } carried)
        {
            held = [carried];
            // Let's Go shows a team member in the party and in the boxes: it is lifted from both.
            foreach (var place in new[] { new SlotRef(source.Box, source.Slot), carried.Also }.OfType<SlotRef>())
                if (place.Box == _shownBox) lifted.Add(place.Slot); else if (place.Box == -1) teamLifted.Add(place.Slot);
            var here = new SlotRef(team ? -1 : _shownBox, cursor);
            // Set down in the party by one already in it, the two only change places there.
            var home = team && carried.Also is { Box: -1 } own ? own : new SlotRef(source.Box, source.Slot);
            // The party has room for one more: whoever is dropped on it joins, nobody leaves.
            if (here != home && here != carried.Also && !(team && home.Box >= 0 && Team().Count(m => m is not null) < 6))
                trades = Trades([(here, home)]);
        }
        else if (_groupHeld)
        {
            held = _viewModel.MarkedSummaries(30);
            (lifted, teamLifted) = (boxMarks, teamMarks);
            if (!team && _viewModel.PlanDrop() is var drop) (landing, trades) = (drop.Landing, Trades(drop.Trades));
            (boxMarks, teamMarks) = ([], []);
        }

        var (trainer, time) = Who(session);
        if (_groupHeld || (_viewModel.SelectMode && _viewModel.MarkedCount > 0))
            (trainer, time) = ($"{_viewModel.MarkedCount} marked", _marking ? "hold A to sweep" : null);
        else if (_viewModel.SelectMode) (trainer, time) = ("Select", "hold A to sweep");
        else if (CompareFlow.Waiting is { } comparing) time = comparing;
        else if (HardcoreMode.IsOn) time = "Hardcore mode";
        else if (Access.Kind != SaveAccessKind.Open) time = "Read-only";

        if (_fan is not null) (trainer, time) = Who(session);
        else if (MenuTold() is { } told) (trainer, time) = told;
        else if (_menu is not null) (trainer, time) = Who(session);

        var version = OpenGame()?.ArtLabel;
        var (before, after) = WallsBeside(session, _shownBox);
        return new SaveScene
        {
            Box = _shownBox, Boxes = BoxTotal, Title = TitleOf(session, _shownBox), Slots = slots,
            Wall = WallOf(session, _shownBox), Before = before, After = after,
            Team = Team(), Game = version, OnTeam = team, Cursor = cursor,
            Marking = _viewModel.SelectMode && !_groupHeld, Selecting = _marking, Marked = boxMarks, TeamMarked = teamMarks,
            Held = held, Lifted = lifted, TeamLifted = teamLifted, Landing = landing, Trades = trades, Locked = _lockedSlots,
            Bdsp = BdspIcons.AppliesTo(_viewModel.Save?.Format),
            Shown = _shown, Built = _shownBuilt, Pending = _shownPending, Exp = _expShort, HasCry = _shownCries,
            Tab = (int)(Second?.InspectorPage ?? _page),
            CanLegalize = !team && session?.SupportsLegalityAnalysis == true, CanEdit = session is not null && held.Count == 0,
            Keys = LegendKeys(trades.Count > 0), Trainer = trainer, Time = time, Menu = MenuScene(), Fan = _fan,
        };
    }

    private string TitleOf(ISaveEngineSession? session, int box)
    {
        try { return session is not null && box < BoxTotal ? session.GetBoxName(box) : "No box"; }
        catch (ArgumentException) { return $"Box {box + 1}"; }
    }

    private (DialWall? Before, DialWall? After) WallsBeside(ISaveEngineSession? session, int box)
    {
        var boxes = Math.Max(1, BoxTotal);
        // The ones further on load too, to be there when they come beside the box.
        _ = WallOf(session, (box + 2) % boxes);
        _ = WallOf(session, (box - 2 + 2 * boxes) % boxes);
        return (WallOf(session, (box - 1 + boxes) % boxes), WallOf(session, (box + 1) % boxes));
    }

    /// <summary>The box next to the open one, as it will be once open: what shows as a finger slides it in.</summary>
    /// <param name="locks">Its locked slots when they are known: reading them takes the save.</param>
    private SaveScene Beside(int box, IReadOnlySet<int>? locks)
    {
        var session = _sessionsFor();
        var slots = SlotsOf(box);
        HashSet<int> marks = _viewModel.SelectMode ? [.. _viewModel.MarkedPlaces.Where(m => m.Box == box).Select(m => m.Slot)] : [];
        HashSet<int> lifted = _groupHeld ? marks : _viewModel.CarrySource is not { } source ? []
            : [.. new[] { new SlotRef(source.Box, source.Slot), _viewModel.CarriedSummary?.Also }.OfType<SlotRef>().Where(p => p.Box == box).Select(p => p.Slot)];
        var (before, after) = WallsBeside(session, box);
        return _scene! with
        {
            Box = box, Title = TitleOf(session, box), Slots = slots, Wall = WallOf(session, box), Before = before, After = after,
            Marked = _groupHeld ? [] : marks, Lifted = lifted, Landing = [], Trades = [], Locked = locks ?? LocksOf(slots), Cursor = -1, OnTeam = false,
        };
    }

    /// <summary>A box by the name the game gives it.</summary>
    private string SafeBoxName(int box)
    {
        try { return _sessionsFor()?.GetBoxName(box) is { Length: > 0 } name ? name : $"box {box + 1:00}"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return $"box {box + 1:00}"; }
    }

    /// <summary>Those who make room for what is held, by name, with the place each one goes to.</summary>
    private IReadOnlyList<DialTrade> Trades(IReadOnlyList<(SlotRef From, SlotRef To)> moves)
    {
        var all = _viewModel.AllSlots;
        var speciesNames = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames ?? [];
        var list = new List<DialTrade>();
        foreach (var (from, to) in moves)
        {
            if (all.FirstOrDefault(x => (x.Box, x.Slot) == (from.Box, from.Slot)) is not { Species: int species } who) continue;
            var name = who.IsEgg ? "Egg" : who.Nickname is { Length: > 0 } called ? called
                : (uint)species < (uint)speciesNames.Count ? speciesNames[species] : $"#{species}";
            list.Add(new(who, name, to.Box < 0 ? "To your party" : to.Box == _shownBox ? $"To slot {to.Slot + 1:00}" : $"To {SafeBoxName(to.Box)}, slot {to.Slot + 1:00}", to.Box == _shownBox ? to.Slot : -1));
        }
        return list;
    }

    private static SecondScreenState? Second => IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
    private SummaryPage _page;

    private void ShowTab(int tab)
    {
        _page = (SummaryPage)Math.Clamp(tab, 0, 4);
        if (Second is { } second) second.InspectorPage = _page;
        _canvas.InvalidateSurface();
    }

    private SaveScene? _scene;
    private long _sceneAt, _readAt;
    // The frame being asked for only turns the arrow, or goes on with a cry.
    private bool _beat;
    private const int ReadEveryMs = 500;

    /// <summary>The page's canvas. Asked to paint, it has the page read again; <see cref="Again"/> paints the same thing on its way.</summary>
    private sealed class PageCanvas : SKCanvasView
    {
        public bool Stale { get; set; } = true;

        public new void InvalidateSurface()
        {
            Stale = true;
            base.InvalidateSurface();
        }

        public void Again() => base.InvalidateSurface();
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        // One reading serves the frames of a movement; after a rest it is read again, and now and then under the beat, which never rests.
        var now = Environment.TickCount64;
        var old = _beat ? now - _readAt > ReadEveryMs : now - _sceneAt > 100;
        _beat = false;
        if (_canvas.Stale || _scene is null || old || _stay is not null)
        {
            _canvas.Stale = false;
            _readAt = now;
            _scene = _stay ?? Scene();
            if (_beside is { } beside && !TouchMode.On) _dial.Beside(_beside = Beside(beside.Box, beside.Locked));
        }
        _sceneAt = now;
        if (TouchMode.On) PaintTouch(args.Surface.Canvas, args.Info, _scene);
        else _dial.Paint(args.Surface.Canvas, args.Info, _scene, CryAt(), _finger.Pressed);
        KeepMoving();
        PerfTrace.Since("open", "open.firstpaint");
        PerfTrace.Since("box", "box.switch.firstpaint");
        if ((_sprites as SpriteService)?.PendingLoads == 0)
        {
            PerfTrace.Since("open.settle", "open.settled");
            PerfTrace.Since("box.settle", "box.switch.settled");
        }
    }

    // ── Motion: the turning arrow, and the cry ─────────────────────────────

    private const int BeatMs = 80;
    private IDispatcherTimer? _motion;
    private long _criedAt;

    private float? CryAt()
    {
        if (_criedAt == 0) return null;
        var at = (Environment.TickCount64 - _criedAt) / 1000f;
        if (at < Roar.Seconds) return at;
        _criedAt = 0;
        return null;
    }

    // The beat turns the pad's arrow: a finger has no use for it.
    private static bool Beats => MotionSetting.Decorative && !TouchMode.On;

    private void KeepMoving()
    {
        if (_motion is null)
        {
            _motion = Dispatcher.CreateTimer();
            _motion.Tick += (_, _) =>
            {
                var crying = CryAt() is not null;
                // Under a menu the arrow rests, the panel's own too: only the screen in front spends power.
                var front = IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) != false;
                if (!crying)
                {
                    if (!Beats) { _motion.Stop(); _canvas.InvalidateSurface(); return; }
                    if (_motion.Interval.TotalMilliseconds != BeatMs) _motion.Interval = TimeSpan.FromMilliseconds(BeatMs);
                }
                if ((!front || _fan is not null || _menu is not null) && !crying) return;
                _beat = true;
                _canvas.Again();
            };
            _motion.Interval = TimeSpan.FromMilliseconds(BeatMs);
        }
        if (!_motion.IsRunning && _secondClaim is not null && (Beats || CryAt() is not null)) _motion.Start();
    }

    private void StopMotion()
    {
        _motion?.Stop();
        _criedAt = 0;
    }

    private async Task CryAsync()
    {
        if (_shown is not { } mon || !_shownCries) return;
        var at = _shownAt;
        bool Same() => _shownAt == at;
        var played = await CryButton.PlayAsync(mon.Species, mon.Form, mon.Generation, mon.Traits.Gigantamax, mon.IsEgg,
            notice => { if (Same()) _viewModel.Status = notice; });
        if (!played || !Same() || !MotionSetting.Any) return;
        _criedAt = Environment.TickCount64;
        KeepMoving();
        if (_motion is { } motion)
        {
            motion.Stop();
            motion.Interval = TimeSpan.FromMilliseconds(1000 / Roar.PerSecond);
            motion.Start();
        }
        _canvas.InvalidateSurface();
    }

    private bool _stickAway;

    /// <summary>The right stick turns the file's pages, one a push.</summary>
    public void OnRightStick(float x, float y)
    {
        if (MathF.Abs(x) < 0.35f) { _stickAway = false; return; }
        if (_stickAway || MathF.Abs(x) < 0.65f || _menu is not null || _fan is not null) return;
        _stickAway = true;
        ShowTab(((int)(Second?.InspectorPage ?? _page) + (x > 0 ? 1 : 4)) % 5);
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    private readonly FingerTracker _finger;

    /// <summary>What a press is about. A tap acts only if all of it still stands as the finger lifts.</summary>
    private readonly record struct Pressed(DialHit? Hit, int Box, int Cursor, object? Menu, int? Face, bool Selecting, bool Group, object? Carried);

    private Pressed _pressed;
    // This press marks: it began on a slot while selecting.
    private bool _sweeping;
    // This press picked the marked ones up.
    private bool _handful;
    // This press slides the box (true), or something else (false); null until it has gone far enough to say.
    private bool? _pulling;
    private float _pulled;
    private int _pulledFrom;
    private SaveScene? _beside;

    private Pressed PressedAt(SKPoint at)
    {
        // Another box may be open already, not painted yet: what was touched was the one in sight.
        var hit = _scene is { } scene && scene.Box == _shownBox ? _dial.HitAt(at, scene) : null;
        return new(hit, _viewModel.BoxIndex, _viewModel.SelectedSlot, _menu?.Sheet, _fan?.Face, _viewModel.SelectMode, _groupHeld, _viewModel.CarrySource);
    }

    private static PadButton? ButtonOf(DialHit hit) => hit.Kind switch
    {
        "key:A" => PadButton.A, "key:B" => PadButton.B, "key:X" => PadButton.X, "key:Y" => PadButton.Y,
        "key:+" => PadButton.Start, "key:-" => PadButton.Select, "key:L" => PadButton.L, "key:R" => PadButton.R,
        "key:LR" => hit.Index < 0 ? PadButton.L : PadButton.R,
        _ => null,
    };

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        if (TouchMode.On) { TouchBoards(args); return; }
        var result = _finger.Handle(_canvas, args);
        if (result == FingerResult.Cancelled) LetGo();
        // Another finger on the glass is not followed: the press is still where the first one landed.
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed == args.Location) Land();
        switch (result)
        {
            case FingerResult.Tap: Tapped(); break;
            case FingerResult.Drag: Dragged(); break;
            case FingerResult.SwipeLeft: Slid(1); break;
            case FingerResult.SwipeRight: Slid(-1); break;
            case FingerResult.SwipeUp or FingerResult.SwipeDown or FingerResult.Lifted: Slid(0); break;
        }
    }

    private void Land()
    {
        // The end of the touch before may never have been heard.
        LetGo();
        // The page only shows a Pokémon leaving.
        if (_stay is not null || _scene is null) { _finger.Drop(); return; }
        _pressed = PressedAt(_finger.Start);
        if (_fan is null && _menu is null && _viewModel.SelectMode && _marking && !_groupHeld
            && _pressed.Hit is { Kind: "slot" or "team" } on) BeginSweep(on.Kind == "team", on.Index);
    }

    /// <summary>The touch was taken back: what it was doing is undone, and nothing is chosen.</summary>
    private void LetGo()
    {
        if (_sweeping && _touchDragSlot >= 0)
        {
            _viewModel.DropRectangle();
            _canvas.InvalidateSurface();
        }
        (_sweeping, _touchDragSlot) = (false, -1);
        EndHandful();
        (_pulling, _beside) = (null, null);
        _dial.Spring();
    }

    // The finger that picked a group up must not set it down: its end only frees the next press.
    private void EndHandful()
    {
        if (_handful) _groupAwaitsRelease = false;
        _handful = false;
    }

    private bool CarryByHold(SKPoint at) => _sweeping && (_handful = TryCarryGroup());

    private void Tapped()
    {
        if (_sweeping) { EndSweep(); return; }
        if (PressedAt(_finger.Start) != _pressed) return;
        var hit = _pressed.Hit;
        if (_fan is not null || _menu is not null)
        {
            TouchMenus(hit);
            return;
        }
        if (_groupHeld && _groupAwaitsRelease)
        {
            _groupAwaitsRelease = false;
            return;
        }
        if (hit is not { } at) return;
        if (ButtonOf(at) is { } button)
        {
            OnPadButton(button);
            if (button is PadButton.A or PadButton.Y) OnPadReleased(button);
            return;
        }
        switch (at.Kind)
        {
            case "slot" or "team" when _groupHeld:
                // Carrying a group: the slot tapped is where it is set down.
                PointAt(at.Kind == "team", at.Index);
                _ = DropGroupAsync();
                break;
            case "slot" or "team": TapSlot(at.Kind == "team", at.Index); break;
            case "boxes": OpenBoxManager(); break;
            case "tab": ShowTab(at.Index); break;
            case "face:1" or "face:2" when !_viewModel.SelectMode && _viewModel.CarrySource is null:
                ShowFacesAsync(at.Index).Observe("box", ReportScreenError);
                break;
            case "cry": CryAsync().Observe("box", ReportScreenError); break;
            case "add": OfferAddPokemonAsync(Math.Max(0, _viewModel.SelectedSlot)).Observe("box", ReportScreenError); break;
            case "edit": EditAsync().Observe("box", ReportScreenError); break;
            case "name": EditAsync("name").Observe("box", ReportScreenError); break;
            // These two write at once: a second tap waits for the first one's write.
            case "legalize" when !_viewModel.IsBusy:
                if (_viewModel.SelectedSlot is >= 0 and var slot) LegalizeSlotAsync(slot).Observe("box", ReportScreenError);
                break;
            case "mine" when !_viewModel.IsBusy: MakeMineAsync().Observe("box", ReportScreenError); break;
        }
    }

    private void Dragged()
    {
        if (_sweeping) { Sweep(); return; }
        if (_pulling == false || _finger.Held) return;
        if (_fan is not null || _menu is not null || _stay is not null || _pulling == true && _shownBox != _pulledFrom)
        {
            // Something else opened, or turned the box: the finger has it no more.
            (_pulling, _beside) = (false, null);
            _dial.Spring();
            return;
        }
        if (_pulling is null)
        {
            var (dx, dy) = (_finger.At.X - _finger.Start.X, _finger.At.Y - _finger.Start.Y);
            _pulling = MathF.Abs(dx) > MathF.Abs(dy) && BoxTotal > 1 && _dial.Slides(_finger.Start) == "box";
            if (_pulling == false) return;
            (_pulled, _pulledFrom) = (0, _shownBox);
        }
        _pulled += _finger.Delta.X;
        var way = _pulled < 0 ? 1 : -1;
        var box = (_shownBox + way + BoxTotal) % BoxTotal;
        if (_beside?.Box != box) _beside = Beside(box, null);
        _dial.Pull(_pulled, way, _beside);
        _canvas.Again();
    }

    /// <summary>The finger lifted after a slide.</summary>
    /// <param name="by">1 for the box after, -1 for the one before, 0 when it was no clear slide to a side.</param>
    private void Slid(int by)
    {
        EndHandful();
        if (_sweeping) { EndSweep(); return; }
        if (_finger.Held) return;
        if (_pulling is { } pulled)
        {
            var way = _pulled < 0 ? 1 : -1;
            // Laid down past the middle, it goes on by itself.
            if (by == 0 && _dial.Pulled > 0.5f && _finger.Speed.X * way < 0.1f) by = way;
            (_pulling, _beside) = (null, null);
            if (pulled && by == way && _shownBox == _pulledFrom && _fan is null && _menu is null) Turn(by);
            else if (!pulled && by != 0) Turned(by);
            if (_shownBox == _pulledFrom || !pulled) _dial.Spring();
        }
        else if (by != 0) Turned(by);
    }

    // Too quick to be followed, or not over the box.
    private void Turned(int by)
    {
        if (_stay is not null || PressedAt(_finger.Start) is var now && (now.Menu, now.Face, now.Box) != (_pressed.Menu, _pressed.Face, _pressed.Box)) return;
        if (_fan is not null || _menu is not null) Turn(by);
        else if (_dial.Slides(_finger.Start) is not { } part) return;
        else if (part == "box") Turn(by);
        else ShowTab(((int)(Second?.InspectorPage ?? _page) + (by > 0 ? 1 : 4)) % 5);
    }

    /// <summary>As R and L do, whatever is open: the next box, the other face, Send or Copy.</summary>
    private void Turn(int by) => OnPadButton(by > 0 ? PadButton.R : PadButton.L);

    private async Task MakeMineAsync()
    {
        // The write may wait for its turn: the page can be on another box by then.
        var (box, slot) = (_viewModel.BoxIndex, _viewModel.SelectedSlot);
        if (slot < 0) return;
        await _viewModel.RunMutationAsync(s => s.MakeMine(box, slot), slot);
        _canvas.InvalidateSurface();
    }

    /// <summary>A first tap brings the cursor, one more on the same Pokémon grabs it, the next one
    /// places it. An empty slot with empty hands offers the ways to fill it.</summary>
    private void TapSlot(bool team, int slot)
    {
        var there = team == OnTeam && _viewModel.SelectedSlot == slot;
        PointAt(team, slot);
        _canvas.InvalidateSurface();
        if (_viewModel.CarrySource is not null)
        {
            _ = DropAndRepaintAsync();
            return;
        }
        if (_viewModel.SelectMode)
        {
            // A second tap takes everything marked; the finger is already up.
            if (there) { CarryMarked(); (_groupAwaitsRelease, _grabbedAt) = (false, 0); }
            return;
        }
        var slots = _viewModel.VisibleSlots;
        if (slot < slots.Count && slots[slot].Species is null) OfferAddPokemonAsync(slot).Observe("box", ReportScreenError);
        else if (there) _viewModel.BeginCarry();
    }

    // Selecting by touch: a tap flips one mark, a drag sweeps the rectangle between where the finger
    // landed and where it is (the hold-A gesture, by hand). Held still, it carries the selection.
    private void BeginSweep(bool team, int slot)
    {
        PointAt(team, slot);
        (_sweeping, _touchDragSlot) = (true, slot);
        _viewModel.BeginRectangle(slot);
        _canvas.InvalidateSurface();
    }

    private void Sweep()
    {
        if (_touchDragSlot < 0 || PressedAt(_finger.At).Hit is not { Kind: "slot" or "team" } at) return;
        if (at.Index == _touchDragSlot || at.Kind == "team" != OnTeam) return;
        _touchDragSlot = at.Index;
        _viewModel.SelectSlot(at.Index);
        _viewModel.ExtendRectangle(at.Index);
        _canvas.InvalidateSurface();
    }

    private void EndSweep()
    {
        var open = _touchDragSlot >= 0;
        (_sweeping, _touchDragSlot) = (false, -1);
        if (!open) return;
        _viewModel.CommitRectangle();
        _canvas.InvalidateSurface();
    }
}
