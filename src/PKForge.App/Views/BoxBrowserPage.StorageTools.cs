using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App.Views;

/// <summary>
/// The storage tools that work on whole boxes: Sort, the batch editor and Presets, each a window on
/// the disc. Every write still goes
/// through <see cref="ViewModels.BoxBrowserViewModel.RunMutationAsync"/>: a restore point first,
/// the Hardcore guard, locked boxes left alone.
/// </summary>
public sealed partial class BoxBrowserPage
{
    private static string MonPresetPath => Path.Combine(FileSystem.AppDataDirectory, "mon-presets.json");

    /// <summary>Why a preset wasn't kept. A damaged file's own message only points at a character in it.</summary>
    private static string PresetRefusal(Exception error) =>
        error is System.Text.Json.JsonException ? "Your presets can't be read." : ErrorText.Plain(error);

    /// <summary>Auto-sort: choose a key, a direction and the boxes, watch the result, sort.</summary>
    private async Task ShowSortMenuAsync()
    {
        if (_sessionsFor() is not { } session) return;
        await new SortWindow(this, session).Completion;
        _canvas.InvalidateSurface();
    }

    private Task ShowPresetsMenuAsync() => ShowManyAsync(1);

    private Task RunBatchEditorAsync() => ShowManyAsync(0);

    /// <summary>
    /// What edits many Pokémon at once. The batch editor: switch operations on (level, IVs, EV spread,
    /// heal, training, friendship, nicknames, held items, expert lines), see who changes and how, then
    /// one backed-up write to the marked Pokémon, one box or every box, after a dry run on copies. The
    /// presets: one change each, tried on a Pokémon first. The disc turns from one to the other.
    /// </summary>
    private async Task ShowManyAsync(int tool)
    {
        if (Denied(SaveAction.BatchEdit)) return;
        while (tool >= 0 && _sessionsFor() is { } session)
        {
            ManyWindow window = tool == 0 ? new BatchWindow(this, session) : new PresetsWindow(this, session);
            await window.Completion;
            tool = window.Next;
        }
        _canvas.InvalidateSurface();
    }

    private abstract class ManyWindow : DialWindow
    {
        private readonly int tool;

        protected ManyWindow(Grid host, ISpriteService sprites, int tool) : base(host, sprites) => _page = this.tool = tool;

        /// <summary>The tool the disc was turned to, or -1.</summary>
        public int Next { get; private set; } = -1;

        protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Batch", "art_batch"), ("Presets", "art_preset")];

        protected override IEnumerable<(string, string)> LastKeys => [("LR", "Tool"), ("B", "Close")];

        protected override void TurnPage(int page)
        {
            page = (page + Pages.Count) % Pages.Count;
            if (page == tool) return;
            Next = page;
            Close(Changed);
        }
    }

    /// <summary>The unlocked boxes of the save (all when it has no document id).</summary>
    private List<int> UnlockedBoxes(IEnumerable<int> boxes) => [.. boxes.Where(box => !IsLocked(box))];

    /// <summary>
    /// A locked box. In Let's Go the Pokémon move from box to box whenever one leaves, so there the
    /// lock is on each of them, and a box is locked while all of its own are.
    /// </summary>
    private bool IsLocked(int box)
    {
        if (DocumentId is not { } docId || box < 0) return false;
        if (Protection.IsBoxLocked(docId, box)) return true;
        if (!_viewModel.OneList || !Protection.LocksAnyMon(docId) || _sessionsFor() is not { } session) return false;
        var held = _viewModel.AllSlots.Where(s => s.Box == box && s.Species is not null).ToList();
        return held.Count > 0 && held.All(s => Protection.IsMonLocked(docId, box, s.Slot, session.GetRngInfo(box, s.Slot).Pid, anywhere: true));
    }

    /// <summary>The non-empty Pokémon of some boxes (box -1 is the party), read once.</summary>
    private static List<EntityDetail> ReadMons(ISaveEngineSession session, IEnumerable<int> boxes)
    {
        var list = new List<EntityDetail>();
        foreach (var box in boxes)
        {
            var count = box == -1 ? 6 : session.Snapshot.Slots.Count(s => s.Box == box) is > 0 and var real ? real : BoxGridRenderer.Columns * BoxGridRenderer.Rows;
            for (var slot = 0; slot < count; slot++)
            {
                try
                {
                    var mon = session.ReadEntity(box, slot);
                    if (!mon.IsEmpty) list.Add(mon);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { }
            }
        }
        return list;
    }

    private static string NameOf(IReadOnlyList<string> names, int id) =>
        (uint)id < (uint)names.Count && names[id].Length > 0 ? names[id] : "";

    // ══ Sort ══════════════════════════════════════════════════════════════

    /// <summary>The orders on the disc, and the box as it would be once sorted; nothing moves before Sort.</summary>
    private sealed class SortWindow : DialWindow
    {
        private static readonly (string Label, SortCriteria Criteria, string Normal, string Reversed)[] Keys =
        [
            ("Dex no.", SortCriteria.DexNumber, "Lowest first", "Highest first"),
            ("A to Z", SortCriteria.Alphabetical, "A to Z", "Z to A"),
            ("Level", SortCriteria.LevelDesc, "Strongest first", "Weakest first"),
            ("IV total", SortCriteria.IvTotalDesc, "Best first", "Worst first"),
            ("Type", SortCriteria.Type, "Normal to Fairy", "Fairy to Normal"),
            ("Age", SortCriteria.AgeOldest, "Oldest first", "Newest first"),
            ("Shiny first", SortCriteria.ShinyFirst, "Shinies first", "Shinies last"),
            ("Trainer (OT)", SortCriteria.OriginalTrainer, "A to Z", "Z to A"),
        ];

        private static readonly string[] Icons = ["px_code", "px_rename", "px_level", "art_stats", "px_type", "px_calendar", "icon_shiny", "art_card"];

        private readonly BoxBrowserPage _page0;
        private readonly ISaveEngineSession _session;
        private readonly Dictionary<(int, int), EntityDetail> _mons = [];
        private readonly Dictionary<int, List<(EntityDetail Mon, int Box, int Slot)?>> _after = [];
        private bool _reverse;
        private int _scope, _from, _to, _view, _count;
        private string _status = "";

        public SortWindow(BoxBrowserPage page, ISaveEngineSession session) : base(page._hostGrid, page._sprites)
        {
            (_page0, _session) = (page, session);
            var box = page._viewModel.BoxIndex;
            _scope = box >= 0 ? 0 : 2;
            _from = Math.Max(0, box);
            _to = Math.Min(page._viewModel.BoxCount - 1, _from + 1);
            Work();
            Open();
        }

        private int _key => base._page;

        private int BoxCount => _page0._viewModel.BoxCount;

        protected override IReadOnlyList<(string Name, string Icon)> Pages => [.. Keys.Select((k, i) => (Words[i], Icons[i]))];

        private static readonly string[] Words = ["Dex no.", "A to Z", "Level", "IVs", "Type", "Age", "Shiny", "Trainer"];

        /// <summary>The boxes the sort writes (locked ones out, except a single box chosen on purpose).</summary>
        private IReadOnlyList<int> Targets() => _scope switch
        {
            0 => _page0._viewModel.BoxIndex >= 0 ? [_page0._viewModel.BoxIndex] : [],
            1 => _page0.UnlockedBoxes(Enumerable.Range(Math.Min(_from, _to), Math.Abs(_to - _from) + 1)),
            _ => _page0.UnlockedBoxes(Enumerable.Range(0, BoxCount)),
        };

        /// <summary>The boxes the preview shows: the targets, plus the locked ones in the scope as they are.</summary>
        private IReadOnlyList<int> Shown() => _scope switch
        {
            0 => Targets(),
            1 => [.. Enumerable.Range(Math.Min(_from, _to), Math.Abs(_to - _from) + 1)],
            _ => [.. Enumerable.Range(0, BoxCount)],
        };

        private EntityDetail? Mon(int box, int slot)
        {
            if (_mons.TryGetValue((box, slot), out var mon)) return mon;
            try { mon = _session.ReadEntity(box, slot); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
            _mons[(box, slot)] = mon;
            return mon;
        }

        /// <summary>Where everyone would stand.</summary>
        private void Work()
        {
            var targets = Targets();
            IReadOnlyList<(int Box, int Slot)>? order = null;
            try { order = targets.Count == 0 ? [] : _session.PreviewSortOrder(Keys[_key].Criteria, targets, _reverse); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { }
            _status = order is null ? "This save can't be sorted here." : HardcoreMode.Blocks(SaveAction.Move, out var why) ? why : "";
            _count = order?.Count ?? 0;
            var placed = 0;
            _after.Clear();
            // A Gen 1 or 2 box holds 20: the sort fills each box only that far, and so does its preview.
            var capacity = _page0._viewModel.BoxCapacity;
            foreach (var box in Shown())
            {
                var stays = order is null || !targets.Contains(box);
                var slots = new List<(EntityDetail, int, int)?>(capacity);
                for (var slot = 0; slot < capacity; slot++)
                {
                    var (b, i) = stays ? (box, slot) : placed < order!.Count ? order[placed++] : (-1, -1);
                    slots.Add(b >= 0 && Mon(b, i) is { IsEmpty: false } mon ? (mon, b, i) : null);
                }
                _after[box] = slots;
            }
            _view = Math.Clamp(_view, 0, Math.Max(0, _after.Count - 1));
        }

        private int Box => Shown() is { Count: > 0 } shown ? shown[Math.Min(_view, shown.Count - 1)] : -1;

        private (EntityDetail Mon, int Box, int Slot)? Pointed =>
            At("s") is { } i && _after.TryGetValue(Box, out var slots) && i < slots.Count ? slots[i] : null;

        protected override void Lay()
        {
            if (Box < 0 || !_after.TryGetValue(Box, out var slots)) { _empty = "Pick a box first: the party can't be sorted."; Scopes(); return; }
            if (_after.Count > 1)
                Tabs(Title, [.. Shown().Select(SafeBoxName)], _view, i => _view = i, turning: true);
            var columns = slots.Count == 20 ? 5 : 6;
            var rows = (slots.Count + columns - 1) / columns;
            var (wide, tall) = ((Right - Left - 8) / columns, (Dial.BoxBottom - Dial.BoxTop - 6) / rows);
            for (var i = 0; i < slots.Count; i++)
            {
                var (x, y) = (Left + 6 + i % columns * wide, Dial.BoxTop + 3 + i / columns * tall);
                var cell = new EditCell($"s{i}", EditKind.Slot, x, x + wide - 2, y, y + tall - 1) { Look = slots[i]?.Mon.Look };
                Add(cell, slots[i] is not { } on ? new(null)
                    : new(null, on.Mon.SpeciesName, on.Box == Box && on.Slot == i ? "stays there." : on.Box == Box ? $"from slot {on.Slot + 1}." : $"from {SafeBoxName(on.Box)}, slot {on.Slot + 1}."));
            }
            Do(_count == 0 ? "Nothing to sort" : $"Sort {_count} Pokémon", "art_sort", SortAsync, "+", "Sort", _count == 0 || HardcoreMode.Blocks(SaveAction.Move, out _));
            Do(_reverse ? Keys[_key].Reversed : Keys[_key].Normal, "px_reverse", () => { _reverse = !_reverse; Work(); }, "X", "Reverse");
            Scopes();
        }

        private void Scopes()
        {
            Do(_scope switch { 0 => "This box", 1 => "From box to box", _ => "All the boxes" }, "art_boxes", () =>
            {
                _scope = (_scope + 1) % 3;
                if (_scope == 0 && _page0._viewModel.BoxIndex < 0) _scope = 1;
                _view = 0;
                Work();
            }, "-", "Boxes");
            if (_scope != 1) return;
            Do($"From {SafeBoxName(Math.Min(_from, _to))}", "px_range", () => AskAsync(true));
            Do($"To {SafeBoxName(Math.Max(_from, _to))}", "px_range", () => AskAsync(false));
        }

        private async Task AskAsync(bool first)
        {
            (_from, _to) = (Math.Min(_from, _to), Math.Max(_from, _to));
            if (await StatsPopup.ShowSingleAsync(_host, first ? "From box" : "To box", (first ? _from : _to) + 1, BoxCount, min: 1) is not { } number) return;
            if (first) _from = number - 1; else _to = number - 1;
            _view = 0;
            Work();
        }

        private string Title => Words[_key];

        protected override bool ShowsWalls => true;

        protected override EditScene Dress(EditScene scene)
        {
            var on = Pointed;
            return scene with
            {
                Title = Title, Aside = _after.Count > 1 ? "" : Box < 0 ? "" : Told(),
                Wall = Box < 0 ? null : _page0.WallOf(_session, Box),
                Look = on?.Mon.Look, Emblem = "art_sort", Types = on?.Mon.Types ?? [],
                Name = on is { } mon ? Shown0(mon.Mon) : "Once sorted",
                Note = _after.Count > 1 ? Told() : "",
                Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More,
            };
        }

        private static string Shown0(EntityDetail mon) => mon.Nickname.Length > 0 ? mon.Nickname : mon.SpeciesName;

        /// <summary>What the box would run from and to.</summary>
        private string Told()
        {
            if (_scope != 0 && _page0.IsLocked(Box)) return "Locked, it stays as it is.";
            var present = _after[Box].OfType<(EntityDetail Mon, int, int)>().Select(x => x.Mon).ToList();
            if (present.Count == 0) return "Empty";
            var (first, last) = (present[0], present[^1]);
            return Keys[_key].Criteria switch
            {
                SortCriteria.DexNumber => $"#{first.Species:000} to #{last.Species:000}",
                SortCriteria.LevelDesc => $"Lv. {first.Level} to {last.Level}",
                SortCriteria.IvTotalDesc => $"IVs {first.IVs.Sum()} to {last.IVs.Sum()}",
                SortCriteria.ShinyFirst => present.Count(m => m.IsShiny) is var n && n > 0 ? $"{n} shiny" : "No shiny",
                SortCriteria.OriginalTrainer => $"{first.OriginalTrainer} to {last.OriginalTrainer}",
                _ => $"{first.SpeciesName} to {last.SpeciesName}",
            };
        }

        protected override IEnumerable<(string, string)> LastKeys => [("LR", "Order"), ("B", "Close")];

        protected override void TurnPage(int page)
        {
            base._page = (page + Pages.Count) % Pages.Count;
            Work();
            Build();
        }

        private string SafeBoxName(int box)
        {
            try { return _session.GetBoxName(box) is { Length: > 0 } n ? n : $"BOX {box + 1}"; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return $"BOX {box + 1}"; }
        }

        private async Task SortAsync()
        {
            if (_count == 0) { _status = "Nothing to sort here"; return; }
            var boxes = Targets();
            var reverse = _reverse;
            var criteria = Keys[_key].Criteria;
            var directionNote = reverse ? " (reversed)" : "";
            var scopeText = _scope switch
            {
                0 => "This box only.",
                1 => $"Pokémon move between boxes {Math.Min(_from, _to) + 1:00} and {Math.Max(_from, _to) + 1:00}. Locked boxes stay as they are.",
                _ => "Pokémon move between boxes. Locked boxes stay as they are.",
            };
            var confirmed = await PadMenu.ConfirmAsync(_host, "Sort now?", $"{Keys[_key].Label}, {(reverse ? Keys[_key].Reversed : Keys[_key].Normal).ToLowerInvariant()}. {scopeText}", "Sort");
            if (!confirmed) return;
            var vm = _page0._viewModel;
            var sorted = await vm.RunMutationAsync(session =>
            {
                var placed = session.SortBoxes(criteria, boxes, reverse);
                return new GenerationOutcome(true, $"Sorted {placed} Pokémon{directionNote}.");
            }, Math.Max(0, vm.SelectedSlot), refreshSlot: false, action: SaveAction.Move);
            if (!sorted) { _status = vm.Status; return; }
            vm.RefreshAllSlots();
            Close(true);
        }
    }

    // ══ Batch editor ══════════════════════════════════════════════════════

    private sealed partial class BatchWindow : ManyWindow
    {
        private static readonly (string Label, string Summary, string[] Lines)[] Spreads =
        [
            ("Keep EVs as they are", "keep", []),
            ("Physical sweeper (252 Atk / 252 Spe / 4 HP)", "Atk/Spe 252+4", ["EV_HP=4", "EV_ATK=252", "EV_SPE=252"]),
            ("Special sweeper (252 SpA / 252 Spe / 4 HP)", "SpA/Spe 252+4", ["EV_HP=4", "EV_SPA=252", "EV_SPE=252"]),
            ("Physical wall (252 HP / 252 Def / 4 SpD)", "HP/Def 252+4", ["EV_HP=252", "EV_DEF=252", "EV_SPD=4"]),
            ("Special wall (252 HP / 252 SpD / 4 Def)", "HP/SpD 252+4", ["EV_HP=252", "EV_SPD=252", "EV_DEF=4"]),
            ("Reset EVs (all zero)", "reset", ["EV_HP=0", "EV_ATK=0", "EV_DEF=0", "EV_SPA=0", "EV_SPD=0", "EV_SPE=0"]),
        ];

        private const int Level = 0, Ivs = 1, Evs = 2, Heal = 3, Train = 4, Friend = 5, Names = 6, Items = 7, Expert = 8;

        private readonly BoxBrowserPage _page0;
        private readonly ISaveEngineSession _session;
        private readonly TrainingCaps _caps;
        private readonly IReadOnlyList<string> _itemNames;
        private readonly bool _hyperTraining;
        private readonly List<(string Label, int Kind)> _scopes = [];
        private readonly bool[] _on = new bool[9];
        private int _spread, _scope, _changing, _first;
        private IReadOnlyList<string> _expert = [];
        private List<EntityDetail> _mons = [], _order = [];
        private string _status = "";
        private string? _blocked;
        private IReadOnlyList<(int Box, int Slot)>? _slots;
        private IReadOnlyList<int>? _boxes;

        public BatchWindow(BoxBrowserPage page, ISaveEngineSession session) : base(page._hostGrid, page._sprites, 0)
        {
            (_page0, _session) = (page, session);
            _caps = session.GetTrainingCaps();
            // Hyper Training exists from Sun/Moon on: older games never offer it.
            _hyperTraining = session.Generation >= 7;
            try { _itemNames = session.GetItemNames(); }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { _itemNames = []; }
            var vm = page._viewModel;
            if (vm.MarkedCount > 0) _scopes.Add(($"{vm.MarkedCount} marked", 0));
            _scopes.Add((vm.BoxIndex == -1 ? "The party" : "This box", 1));
            _scopes.Add(("All boxes", 2));
            _cursor = "o0";
            SetScope(0);
            Open();
        }

        private IReadOnlyList<string> LinesOf(int op) => op switch
        {
            Level => ["Level=100"],
            Ivs => [.. new[] { "HP", "ATK", "DEF", "SPA", "SPD", "SPE" }.Select(stat => $"IV_{stat}={_caps.IvMax}")],
            Evs => Spreads[_spread].Lines,
            // PP Ups first so Heal's built-in PP refill tops off at the raised maximum.
            Heal => ["Move1_PPUps=3", "Move2_PPUps=3", "Move3_PPUps=3", "Move4_PPUps=3", "Heal"],
            Train => ["HyperTrain=$suggest"],
            Friend => ["Friendship=255"],
            Names => ["IsNicknamed=false"],
            Items => ["HeldItem=0"],
            _ => _expert,
        };

        private bool IsOn(int op) => op switch { Evs => _spread > 0, Expert => _expert.Count > 0, _ => _on[op] };

        private List<string> Plan()
        {
            var plan = new List<string>();
            for (var op = 0; op <= Expert; op++)
                if (IsOn(op)) plan.AddRange(LinesOf(op).Where(line => line.Length > 0));
            return plan;
        }

        private void SetScope(int index)
        {
            _scope = Math.Clamp(index, 0, _scopes.Count - 1);
            var vm = _page0._viewModel;
            _blocked = null;
            _slots = null;
            _boxes = null;
            switch (_scopes[_scope].Kind)
            {
                case 0:
                    _slots = vm.MarkedSlots.Where(m => !_page0.IsLocked(m.Box)).ToList();
                    if (_slots.Count == 0) _blocked = "Every marked box is locked";
                    break;
                case 1:
                    if (_page0.IsLocked(vm.BoxIndex)) _blocked = "This box is locked";
                    else _boxes = [vm.BoxIndex];
                    break;
                default:
                    _boxes = _page0.UnlockedBoxes(Enumerable.Range(0, vm.BoxCount));
                    if (_boxes.Count == 0) _blocked = "Every box is locked";
                    break;
            }
            _mons = _slots is not null
                ? [.. _slots.Select(s => Read(s.Box, s.Slot)).OfType<EntityDetail>()]
                : _boxes is not null ? ReadMons(_session, _boxes) : [];
            Work();
        }

        private EntityDetail? Read(int box, int slot)
        {
            try { return _session.ReadEntity(box, slot) is { IsEmpty: false } mon ? mon : null; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
        }

        private string ItemName(int id) => NameOf(_itemNames, id);

        /// <summary>Who changes, those first, so a handful among hundreds is not lost.</summary>
        private void Work()
        {
            var plan = Plan();
            var changes = _mons.Select(m => plan.Count > 0 && BatchForecast.Of(m, plan, ItemName).Any(l => l.Changes)).ToList();
            _changing = changes.Count(x => x);
            _order = [.. Enumerable.Range(0, _mons.Count).OrderBy(i => changes[i] ? 0 : 1).Select(i => _mons[i])];
            _first = 0;
            _status = _blocked ?? (HardcoreMode.Blocks(SaveAction.BatchEdit, out var why) ? why : "");
        }

        private const int Rows = 5;

        protected override void Lay()
        {
            Tabs("Batch", [.. _scopes.Select(x => x.Label)], _scope, SetScope);
            (string Name, string Icon, string End, string More)[] ops =
            [
                ("Level", "px_level", "100", "everyone at level 100."),
                (_caps.IvMax == 15 ? "DVs" : "IVs", "ivs", $"{_caps.IvMax} each", "all six at their best."),
                ("EVs", "art_stats", _spread == 0 ? "As they are" : Spreads[_spread].Summary, Spreads[_spread].Label + "."),
                ("Heal, PP Max", "px_heal", "", "full HP, no status, PP at the most."),
                ("Hyper Training", "px_train", _hyperTraining ? "" : "Not in this game", _hyperTraining ? "only where it's legal." : "it came with Sun and Moon."),
                ("Friendship", "art_friendship", "255", "as fond of you as can be."),
                ("Nicknames", "px_rename", "Take off", "back to the species' own names."),
                ("Held items", "art_helditems", "Take off", "the items are lost."),
                ("Your own lines", "px_code", _expert.Count == 0 ? "" : _expert.Count == 1 ? "1 line" : $"{_expert.Count} lines", "PKHeX style, one change to a line."),
            ];
            Many("o", ops.Length, 1, 44, Foot, 29, i =>
            {
                var (name, icon, end, more) = ops[i];
                var none = i == Train && !_hyperTraining;
                var cell = Cell("", EditKind.Line) with { Value = name, Icon = icon, End = end, Mood = none || i is Evs or Expert ? 0 : 1, On = IsOn(i), Dark = none };
                return (cell, new Stop(none ? null : i == Expert ? ExpertAsync : () => { Toggle(i, 1); return Task.CompletedTask; }, name, more,
                    i == Evs ? way => Toggle(i, way) : null, Verb: i == Expert ? "Write" : i == Evs ? "Next" : IsOn(i) ? "Turn off" : "Turn on"));
            });
            var held = _blocked is not null || HardcoreMode.Blocks(SaveAction.BatchEdit, out _);
            Do(_changing == 0 ? "Nothing to change" : $"Change {_changing}", "art_batch", ApplyAsync, "+", "Apply", held || _changing == 0);
            Do("Keep as a preset", "art_preset", SaveAsPresetAsync, "Y", "Keep", Plan().Count == 0);
            if (_order.Count > Rows) Do("The next ones", "px_next", () => _first = _first + Rows < _order.Count ? _first + Rows : 0, null, "Next ones");
        }

        /// <summary>Six numbers told as what they add up to: there is one line to a Pokémon.</summary>
        private static string Total(string value)
        {
            var six = value.Split('/');
            return six.Length == 6 && six.All(x => int.TryParse(x, out _)) ? six.Sum(int.Parse).ToString() : value;
        }

        private void Toggle(int op, int way)
        {
            if (op == Evs) _spread = (_spread + way + Spreads.Length) % Spreads.Length;
            else _on[op] = !_on[op];
            Work();
        }

        protected override bool TouchTakes => true;

        protected override EditScene Dress(EditScene scene)
        {
            var plan = Plan();
            // What the operation under the cursor does, or the first one that is on.
            var shown = At("o") is { } f && IsOn(f) ? f : Enumerable.Range(0, Expert + 1).FirstOrDefault(IsOn, -1);
            var lines = shown >= 0 ? LinesOf(shown) : [];
            var rows = new List<EditChange>();
            foreach (var mon in _order.Skip(_first).Take(Rows)) rows.Add(ChangeOf(mon, lines));
            var stay = _mons.Count - _changing;
            return scene with
            {
                Title = "Batch", Emblem = "art_batch", Name = plan.Count == 0 ? $"{_mons.Count} Pokémon" : $"{_changing} change",
                Note = _mons.Count == 0 ? "Nobody here." : plan.Count == 0 ? "" : stay == 0 ? "All of them." : stay == 1 ? "One stays as it is." : $"{stay} stay as they are.",
                Changes = rows,
                Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More,
            };
        }

        /// <summary>What an operation's lines make of one Pokémon, in one line.</summary>
        private EditChange ChangeOf(EntityDetail mon, IReadOnlyList<string> lines)
        {
            var line = lines.Count > 0 ? BatchForecast.Of(mon, lines, ItemName).FirstOrDefault() : null;
            var before = line?.Before ?? $"Lv. {mon.Level}";
            return new(mon.Look, mon.Nickname.Length > 0 ? mon.Nickname : mon.SpeciesName, Total(before), line is null ? before : line.Known ? Total(line.After) : line.After + "?");
        }

        private async Task ExpertAsync()
        {
            var text = await TextPopup.ShowAsync(_host, "Expert instructions",
                $"One per line, PKHeX style, added on top of the ticks (empty clears them):\nLevel=100\nIV_HP={_caps.IvMax}\nShiny=Yes\nEV_ATK={_caps.EvMax}");
            if (text is null) return;
            _expert = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Work();
        }

        /// <summary>The ticks as a personal preset, for the Presets screen.</summary>
        private async Task SaveAsPresetAsync()
        {
            var plan = Plan();
            if (plan.Count == 0) { _status = "Switch something on first."; return; }
            var name = await TextPopup.ShowLineAsync(_host, "Save as preset", "Its name.");
            if (string.IsNullOrWhiteSpace(name)) return;
            try
            {
                new MonPresetStore(MonPresetPath).Save(new MonPreset(Guid.NewGuid().ToString("N"), name.Trim(), plan));
                _status = $"{name.Trim()} is in Presets.";
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
            {
                _status = PresetRefusal(e);
            }
        }

        private async Task ApplyAsync()
        {
            if (_blocked is not null) { _status = _blocked; return; }
            var plan = Plan();
            if (plan.Count == 0) { _status = "Switch something on first."; return; }
            var vm = _page0._viewModel;
            var slots = _slots;
            var boxes = _boxes;
            var scopeText = slots is not null
                ? $"{slots.Count} marked Pokémon"
                : boxes!.Count == 1
                    ? (vm.BoxIndex == -1 ? "the party" : $"box {boxes[0] + 1:00}")
                    : (boxes.Count == vm.BoxCount ? "every box" : $"{boxes.Count} unlocked boxes");

            // Dry run first: the plan runs on copies so the confirm can say what would change
            // and what would turn illegal before anything is written.
            BatchDryRun? dryRun = null;
            string? refused = null;
            if (InfoPickers.Info is { } info)
            {
                var rehearsal = LoadingOverlay.Show(_host, "Checking…");
                try { dryRun = await Task.Run(() => info.DryRunBatch(_session, plan, boxes, slots)); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
                // A ROM hack's own batch reader refuses what its game can't take (an item, a line).
                catch (NotSupportedException e) { refused = e.Message; }
                finally { rehearsal.Close(); }
            }
            if (refused is not null)
            {
                await PadMenu.ShowAsync(_host, "Not applied", refused, "OK");
                return;
            }
            if (dryRun is { Targeted: > 0, Affected: 0 })
            {
                await PadMenu.ShowAsync(_host, "Nothing would change", $"The {dryRun.Targeted} Pokémon in {scopeText} already match every operation.", "OK");
                return;
            }
            var impact = dryRun is null
                ? $"{_mons.Count} Pokémon in {scopeText} will change."
                : $"{dryRun.Affected} of {dryRun.Targeted} Pokémon in {scopeText} would change." +
                  // A ROM hack's Pokémon are never judged: no line about legality there.
                  (!_session.SupportsLegalityAnalysis ? "" : dryRun.BecomeIllegal > 0 ? $"\n⚠ {dryRun.BecomeIllegal} would become illegal." : "\nNone would become illegal.") +
                  (dryRun.AlreadyIllegal > 0 ? dryRun.AlreadyIllegal == 1 ? "\n1 is already illegal." : $"\n{dryRun.AlreadyIllegal} are already illegal." : "");
            var confirmed = await PadMenu.ConfirmAsync(_host, dryRun is { BecomeIllegal: > 0 } ? "Apply anyway?" : "Apply batch edit?",
                $"{impact}\n{string.Join(" · ", plan)}", "Apply");
            if (!confirmed) return;

            var ok = await vm.RunMutationAsync(s =>
            {
                var touched = slots is not null ? s.BatchApplySlots(slots, plan) : s.BatchApply(plan, boxes);
                return touched > 0
                    ? new GenerationOutcome(true, $"Batch applied to {touched} Pokémon." + (s.SupportsLegalityAnalysis ? " Their legality was not checked again." : ""))
                    : new GenerationOutcome(false, "Nothing to edit in that scope.");
            }, Math.Max(0, vm.SelectedSlot), refreshSlot: false, action: SaveAction.BatchEdit);
            if (!ok) { _status = vm.Status; return; }
            vm.RefreshAllSlots();
            Close(true);
        }
    }

    // ══ Presets ═══════════════════════════════════════════════════════════

    private sealed class PresetsWindow : ManyWindow
    {
        private sealed record Entry(string Title, string Summary, IReadOnlyList<string> Lines, PresetKind Kind, MonPreset? Custom = null, bool Countable = true, string? Short = null);

        private readonly BoxBrowserPage _page0;
        private readonly ISaveEngineSession _session;
        private readonly TrainingCaps _caps;
        private readonly IReadOnlyList<string> _itemNames;
        private readonly MonPresetStore _store = new(MonPresetPath);
        private List<Entry> _entries = [];
        private List<int?> _counts = [];
        private IReadOnlyList<int> _boxes = [];
        private List<EntityDetail> _mons = [];
        private int _scope, _featured;
        private string _status = "";

        public PresetsWindow(BoxBrowserPage page, ISaveEngineSession session) : base(page._hostGrid, page._sprites, 1)
        {
            (_page0, _session) = (page, session);
            _caps = session.GetTrainingCaps();
            try { _itemNames = session.GetItemNames(); }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { _itemNames = []; }
            LoadEntries();
            _cursor = "p0";
            SetScope(0);
            Open();
        }

        private void LoadEntries()
        {
            var perfect = _caps.IvMax == 15 ? "6DV (perfect DVs)" : "6IV (perfect IVs)";
            var stats = new[] { "HP", "ATK", "DEF", "SPA", "SPD", "SPE" };
            _entries =
            [
                new("Level 50 flat", "Level → 50", ["Level=50"], PresetKind.Apply),
                new("Level 100", "Level → 100", ["Level=100"], PresetKind.Apply),
                new(perfect, $"Every {(_caps.IvMax == 15 ? "DV" : "IV")} → {_caps.IvMax}", [.. stats.Select(s => $"IV_{s}={_caps.IvMax}")], PresetKind.Apply, Short: _caps.IvMax == 15 ? "6 DVs" : "6 IVs"),
                new("0 Attack IV (special)", "Attack IV → 0, for special attackers", ["IV_ATK=0"], PresetKind.Apply, Short: "0 Attack IV"),
                new("0 Speed IV (Trick Room)", "Speed IV → 0, for Trick Room teams", ["IV_SPE=0"], PresetKind.Apply, Short: "0 Speed IV"),
                new("Reset EVs", "Every EV → 0", [.. stats.Select(s => $"EV_{s}=0")], PresetKind.Apply),
                new("Max friendship", "Friendship → 255", ["Friendship=255"], PresetKind.Apply),
            ];
            // Hyper Training exists from Sun/Moon on: older games never offer it.
            if (_session.Generation >= 7)
                _entries.Add(new("Hyper Train everything", "Hyper Training where legal", ["HyperTrain"], PresetKind.Apply, Countable: false, Short: "Hyper Train all"));
            try
            {
                foreach (var custom in _store.Read())
                    _entries.Add(new(custom.Name, string.Join(" · ", custom.Lines), custom.Lines, PresetKind.Apply, custom));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
            {
                _status = "Your presets couldn't be read";
            }
            _entries.Add(new("Export box (Showdown)", "", [], PresetKind.Other, Short: "Export box"));
            _entries.Add(new("Import Showdown sets to this box", "Into empty slots.", [], PresetKind.Other, Short: "Import Showdown"));
            _entries.Add(new("New preset", "Your own lines", [], PresetKind.New));
        }

        private void SetScope(int scope)
        {
            _scope = scope;
            var vm = _page0._viewModel;
            _boxes = scope == 0 ? [vm.BoxIndex] : _page0.UnlockedBoxes(Enumerable.Range(0, vm.BoxCount));
            _mons = ReadMons(_session, _boxes);
            _featured = 0;
            Count();
        }

        private void Count() => _counts = [.. _entries.Select(e => e.Kind == PresetKind.Apply && e.Countable ? _mons.Count(m => BatchForecast.Changes(m, e.Lines)) : (int?)null)];

        private string ItemName(int id) => NameOf(_itemNames, id);

        private Entry? Entry0 => At("p") is { } i && i < _entries.Count ? _entries[i] : null;

        private static string IconOf(Entry e) => e switch
        {
            { Kind: PresetKind.New } => "px_create",
            { Custom: not null } => "art_preset",
            { Kind: PresetKind.Other } => e.Title.StartsWith("Export", StringComparison.Ordinal) ? "art_export" : "art_showdown",
            _ => e.Lines[0] switch
            {
                var l when l.StartsWith("Level", StringComparison.Ordinal) => "px_level",
                var l when l.StartsWith("IV", StringComparison.Ordinal) => "ivs",
                var l when l.StartsWith("EV", StringComparison.Ordinal) => "art_stats",
                var l when l.StartsWith("Hyper", StringComparison.Ordinal) => "px_train",
                _ => "art_friendship",
            },
        };

        protected override void Lay()
        {
            Tabs("Presets", [_page0._viewModel.BoxIndex < 0 ? "The party" : "This box", "Unlocked boxes"], _scope, SetScope);
            Many("p", _entries.Count, 2, 44, Foot, 44, i =>
            {
                var e = _entries[i];
                var note = _counts[i] is { } n ? n == 0 ? "No change" : $"{n} to change" : e.Kind == PresetKind.New ? "Your own" : e.Countable ? "" : "Where it's legal";
                return (Cell("", EditKind.Line) with { Value = e.Short ?? e.Title, Note = note, Icon = IconOf(e), Dark = _counts[i] == 0 },
                    new Stop(() => TakeAsync(e), e.Short ?? e.Title, "", Verb: e.Kind == PresetKind.Apply ? "Apply" : "Open"));
            });
            if (Entry0 is not { } on) return;
            if (on.Kind == PresetKind.Apply)
            {
                var count = At("p") is { } at ? _counts[at] : null;
                Do(count is { } n ? n == 0 ? "Nothing to change" : $"Apply to {n}" : "Apply", "art_batch", () => TakeAsync(on), off: count == 0 || HardcoreMode.Blocks(SaveAction.BatchEdit, out _));
                if (_mons.Count > 1) Do("Another Pokémon", "px_next", () => _featured = (_featured + 1) % _mons.Count, null, "Another");
            }
            Do("New preset", "px_create", CreateAsync, "+", "New");
            if (on.Custom is not null) Do("Rename or delete", "px_rename", ManageAsync, "X", "Rename");
        }

        private async Task TakeAsync(Entry entry)
        {
            _status = "";
            if (entry.Kind == PresetKind.New) await CreateAsync();
            else if (entry.Kind == PresetKind.Apply) await ApplyAsync(entry);
            else if (entry.Title.StartsWith("Export", StringComparison.Ordinal)) await _page0.ExportBoxShowdownFromEngineAsync();
            else
            {
                await _page0.ImportShowdownSetsToBoxAsync();
                SetScope(_scope);
            }
        }

        protected override void Aimed()
        {
            _status = "";
            if (ActOf(_cursor) is null) Build();
        }

        protected override EditScene Dress(EditScene scene)
        {
            var mon = _mons.Count == 0 ? null : _mons[Math.Clamp(_featured, 0, _mons.Count - 1)];
            var rows = mon is null || Entry0 is not { Kind: PresetKind.Apply } on ? []
                : BatchForecast.Of(mon, on.Lines, ItemName).Take(5).Select(l => new EditChange(null, l.Field, l.Before, l.Known ? l.After : l.After + "?")).ToList();
            return scene with
            {
                Title = "Presets", Look = mon?.Look, Emblem = "art_preset", Types = mon?.Types ?? [],
                Name = mon is null ? "Nobody here" : mon.Nickname.Length > 0 ? mon.Nickname : mon.SpeciesName, Changes = rows,
                Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More,
            };
        }

        private async Task ApplyAsync(Entry entry)
        {
            if (_boxes.Count == 0) { _status = "Every box is locked"; return; }
            if (entry.Lines.Count == 0) return;
            var vm = _page0._viewModel;
            var boxes = _boxes;
            var scopeText = boxes.Count == vm.BoxCount ? "every unlocked box" : _scope == 1 ? $"{boxes.Count} unlocked boxes" : $"box {vm.BoxIndex + 1:00}";
            var confirmed = await PadMenu.ConfirmAsync(_host, "Apply preset?", $"{entry.Title} on {scopeText}. Restore points can undo it.", "Apply");
            if (!confirmed) return;
            var lines = entry.Lines;
            var ok = await vm.RunMutationAsync(s =>
            {
                var touched = s.BatchApply(lines, boxes);
                return touched > 0
                    ? new GenerationOutcome(true, $"Preset applied to {touched} Pokémon.")
                    : new GenerationOutcome(false, "Nothing to edit there.");
            }, Math.Max(0, vm.SelectedSlot), refreshSlot: false, action: SaveAction.BatchEdit);
            vm.RefreshAllSlots();
            _status = vm.Status;
            if (!ok) return;
            Changed = true;
            SetScope(_scope);
        }

        private async Task CreateAsync()
        {
            var name = await TextPopup.ShowLineAsync(_host, "New preset", "Its name.");
            if (string.IsNullOrWhiteSpace(name)) return;
            var lines = await TextPopup.ShowAsync(_host, "Preset lines",
                $"One per line, PKHeX style:\nLevel=50\nIV_SPE=0\nFriendship=255\nEV_ATK={_caps.EvMax}");
            if (string.IsNullOrWhiteSpace(lines)) return;
            Save(new MonPreset(Guid.NewGuid().ToString("N"), name.Trim(), Split(lines)), $"{name.Trim()} is ready.");
        }

        private static string[] Split(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private void Save(MonPreset preset, string done)
        {
            try
            {
                _store.Save(preset);
                LoadEntries();
                Count();
                _cursor = _spot = $"p{Math.Max(0, _entries.FindIndex(e => e.Custom?.Id == preset.Id))}";
                _status = done;
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
            {
                _status = PresetRefusal(e);
            }
        }

        /// <summary>X on one of the player's own cards: rename, change its lines or delete it.</summary>
        private async Task ManageAsync()
        {
            if (Entry0?.Custom is not { } preset)
            {
                _status = "Only your own presets can be renamed or deleted";
                return;
            }
            var choice = await PadMenu.ShowAsync(_host, preset.Name, string.Join(" · ", preset.Lines),
                new PadOption("Rename", IconPath: "script"),
                new PadOption("Change its lines", IconPath: "code"),
                new PadOption("Delete", IconPath: "close"));
            switch (choice)
            {
                case "Rename":
                    var name = await TextPopup.ShowLineAsync(_host, "Rename preset", "", preset.Name);
                    if (!string.IsNullOrWhiteSpace(name)) Save(preset with { Name = name.Trim() }, "Renamed.");
                    break;
                case "Change its lines":
                    var lines = await TextPopup.ShowAsync(_host, "Preset lines", $"Its lines now:\n{string.Join("\n", preset.Lines)}");
                    if (!string.IsNullOrWhiteSpace(lines)) Save(preset with { Lines = Split(lines) }, "Its lines are changed.");
                    break;
                case "Delete":
                    if (!await PadMenu.ConfirmAsync(_host, "Delete preset?", preset.Name, "Delete")) return;
                    try
                    {
                        _store.Delete(preset.Id);
                        LoadEntries();
                        Count();
                        _status = "Deleted.";
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
                    {
                        _status = PresetRefusal(e);
                    }
                    break;
            }
        }
    }
}
