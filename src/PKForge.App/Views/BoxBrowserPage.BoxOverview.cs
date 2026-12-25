using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    private BoxesWindow? _boxes;

    /// <summary>The box manager: every box of the save at a glance, each on its wallpaper.</summary>
    private void OpenBoxManager()
    {
        if (_viewModel.BoxCount == 0 || _boxes is not null || _groupHeld || _sessionsFor() is null) return;
        // Multi-select marks survive the trip: the box manager can add whole boxes to them.
        if (_selectHeld) { _selectHeld = false; _viewModel.CommitRectangle(); }
        _viewModel.CancelCarry();
        BoxesAsync().Observe("box", ReportScreenError);
    }

    /// <summary>The disc turns from the boxes to the tools that work on whole boxes; closing one of them comes back here.</summary>
    private async Task BoxesAsync()
    {
        while (_sessionsFor() is { } session)
        {
            _boxes = new BoxesWindow(this, session);
            int next;
            try
            {
                await _boxes.Completion;
                next = _boxes.Next;
            }
            finally { _boxes = null; }
            if (next == 1) await ShowSortMenuAsync();
            else if (next is 2 or 3) await ShowManyAsync(next - 2);
            else break;
        }
        RepaintStorage();
    }

    /// <summary>
    /// Opens a box (A), reorders them (Y), marks several (-) and acts on the marked ones, or on the
    /// one under the cursor. A drop and every action is one backed-up save write; the app's locks
    /// follow their box.
    /// </summary>
    private sealed class BoxesWindow : DialWindow
    {
        private readonly BoxBrowserPage _page0;
        private readonly ISaveEngineSession _session;
        private readonly HashSet<int> _marked = [];
        private SlotSummary?[][] _boxes = [];
        private int? _held;
        private bool _swap;

        /// <summary>The tool the disc was turned to, or 0.</summary>
        public int Next { get; private set; }

        public BoxesWindow(BoxBrowserPage page, ISaveEngineSession session) : base(page._hostGrid, page._sprites)
        {
            (_page0, _session) = (page, session);
            Reload();
            Point(page._viewModel.BoxIndex);
            Open();
        }

        private ViewModels.BoxBrowserViewModel Model => _page0._viewModel;

        // ── Model ──────────────────────────────────────────────────────────

        private void Reload()
        {
            var boxes = new SlotSummary?[Model.BoxCount][];
            for (var box = 0; box < boxes.Length; box++) boxes[box] = new SlotSummary?[Model.BoxCapacity];
            foreach (var slot in Model.AllSlots)
                if (slot.Species is not null && (uint)slot.Box < (uint)boxes.Length && (uint)slot.Slot < (uint)boxes[slot.Box].Length)
                    boxes[slot.Box][slot.Slot] = slot;
            _boxes = boxes;
            _marked.RemoveWhere(box => box >= boxes.Length);
        }

        private int Total => Enumerable.Range(0, _boxes.Length).Sum(Occupied);

        private int Occupied(int box) => _boxes[box].Count(slot => slot is not null);

        /// <summary>Those that go when the box is emptied: Let's Go's party and partner stand in its boxes, and stay.</summary>
        private int Leaving(int box) => _boxes[box].Count(slot => slot is { Also: null, IsPartner: false });

        private string NameOf(int box) => _session.GetBoxName(box) is { Length: > 0 } name ? name : $"Box {box + 1:00}";

        private int Box => Math.Clamp(At("b") ?? 0, 0, _boxes.Length - 1);

        private void Point(int box) => _cursor = _spot = $"b{Math.Clamp(box, 0, _boxes.Length - 1)}";

        protected override bool ShowsWalls => true;

        private void Mark(IEnumerable<int> boxes)
        {
            _marked.Clear();
            _marked.UnionWith(boxes);
        }

        // ── The page ───────────────────────────────────────────────────────

        protected override IReadOnlyList<(string Name, string Icon)> Pages =>
            [("Boxes", "art_boxes"), ("Sort", "art_sort"), ("Batch", "art_batch"), ("Presets", "art_preset")];

        protected override IEnumerable<(string, string)> LastKeys => _held is not null ? [("B", "Put back")] : [("LR", "Tool"), ("B", "Close")];

        protected override void TurnPage(int page)
        {
            page = (page + Pages.Count) % Pages.Count;
            if (page == 0 || _held is not null) return;
            Next = page;
            Close(Changed);
        }

        // What can be done is about the box under the cursor.
        protected override void Aimed() => Build();

        protected override void Lay()
        {
            Many("b", _boxes.Length, 4, 43, Foot, 54, i =>
            {
                var count = Occupied(i);
                var held = _held == i;
                return (Cell("", EditKind.Box) with
                {
                    Label = NameOf(i), Wall = _page0.WallOf(_session, i), Mons = _boxes[i], Dark = count == 0, On = _marked.Contains(i),
                    Icon = _page0.IsLocked(i) ? "art_lock" : null, Share = count / (float)Math.Max(1, _boxes[i].Length), Mood = held ? 1 : 0,
                }, _held is { } from
                    ? new Stop(() => DropAsync(from, i), NameOf(from), held ? "is here." : _swap ? $"and {NameOf(i)} trade places." : $"goes to place {i + 1}.", Verb: held ? "Put back" : "Place")
                    : new Stop(() => { Leave(i); return Task.CompletedTask; }, NameOf(i), _page0.IsLocked(i) ? "is locked: sorts and edits skip it." : "", Verb: "Open"));
            }, gap: 3.4f);
            if (_boxes.Length == 0) return;
            if (_held is { } lifted)
            {
                Do(_swap ? "Swap them" : "Move it here", "px_move", () => DropAsync(lifted, Box), off: lifted == Box);
                Do(_swap ? "Move it instead" : "Swap instead", "px_reverse", () => _swap = !_swap, "X");
                Do("Put it back", "art_undo", PutBack);
                return;
            }
            var several = _marked.Count > 0;
            int[] boxes = several ? [.. _marked.Order()] : [Box];
            var locked = boxes.All(_page0.IsLocked);
            if (!several) Do("Open", "art_boxes", () => Leave(Box));
            if (!several && _session.CanArrangeBoxes) Do("Move it", "px_move", PickUp, "+");
            Do(_marked.Contains(Box) ? "Unmark it" : several ? "Mark it too" : "Mark it", "art_selected", () => { if (!_marked.Remove(Box)) _marked.Add(Box); }, "Y");
            if (several) Do("Clear the marks", "px_deselect", () => Mark([]), "-");
            Do(locked ? "Unlock" : "Lock", "art_lock", () => SetLocks(boxes, !locked), off: _page0.DocumentId is null);
            Do("More", "art_settings", MenuAsync, "X");
        }

        protected override EditScene Dress(EditScene scene)
        {
            var several = _marked.Count > 0 && _held is null;
            return scene with
            {
                Title = "Boxes", Aside = $"{Total} of {_boxes.Sum(b => b.Length)}",
                Name = several ? Count(_marked.Count, "box", "boxes") : NameOf(Box),
                Preview = new(_page0.WallOf(_session, Box), _boxes[Box], several ? $"{_marked.Sum(Occupied)} Pokémon" : $"{Occupied(Box)} of {_boxes[Box].Length}"),
            };
        }

        // ── Moving a box ───────────────────────────────────────────────────

        private void PickUp()
        {
            if (_page0.Denied(SaveAction.Move)) return;
            if (Model.OneList && Box > LastWhole)
            {
                Model.Status = "Only full boxes can move: Let's Go leaves no empty spaces.";
                return;
            }
            (_held, _swap) = (Box, false);
            Point(Box);
        }

        // Let's Go's boxes fill one after the other: past its last full one, a box would not stay whole.
        private int LastWhole => Array.FindLastIndex(_boxes, box => Array.TrueForAll(box, slot => slot is not null));

        private void PutBack()
        {
            if (_held is { } from) Point(from);
            _held = null;
        }

        /// <summary>B puts a lifted box back first.</summary>
        public override Task<bool> LeaveAsync()
        {
            if (_held is null) return base.LeaveAsync();
            PutBack();
            Build();
            return Task.FromResult(false);
        }

        private void Leave(int? box)
        {
            Close(Changed);
            if (box is { } open && open != Model.BoxIndex) Model.ChangeBox(open - Model.BoxIndex);
        }

        private Task<int?> WallpaperAsync(string title, IReadOnlyList<BoxWallpaperOption> options, int current) =>
            new WallpaperWindow(_page0, title, options, current, _boxes[Box]).PickedAsync();

        // ── Writes ─────────────────────────────────────────────────────────

        private async Task DropAsync(int held, int target)
        {
            if (Model.OneList) target = Math.Min(target, LastWhole);
            if (held == target) { PutBack(); return; }
            var swap = _swap;
            var remap = swap ? BankBoxRemap.Swap(_boxes.Length, held, target) : BankBoxRemap.Move(_boxes.Length, held, target);
            var done = swap ? $"{NameOf(held)} and {NameOf(target)} swapped." : $"{NameOf(held)} moved to place {target + 1}.";
            var written = await WriteAsync(session =>
            {
                if (swap) session.SwapBoxes(held, target);
                else
                {
                    // Neighbour by neighbour, so the boxes in between slide over one.
                    var step = Math.Sign(target - held);
                    for (var at = held; at != target; at += step) session.SwapBoxes(at, at + step);
                }
                return new GenerationOutcome(true, done);
            }, SaveAction.Move, remap);
            _held = null;
            Point(written ? target : held);
        }

        /// <summary>
        /// One backed-up write. The marks, the box the screen was on and the app's locks follow
        /// the boxes; the marks on single Pokémon do not, since their slots may hold others now.
        /// </summary>
        private async Task<bool> WriteAsync(Func<ISaveEngineSession, GenerationOutcome> change, SaveAction action,
            BankBoxRemap? remap = null, IReadOnlyCollection<int>? emptied = null)
        {
            try
            {
                var open = Model.BoxIndex;
                if (!await Model.RunMutationAsync(change, Math.Max(0, Model.SelectedSlot), refreshSlot: false, action: action))
                    return false;
                Changed = true;
                Model.RefreshAllSlots();
                Model.ClearMarksQuietly();
                if (remap is not null)
                {
                    if (_page0.DocumentId is { } document) _page0.Protection.Remap(document, remap, emptied, FindByPid);
                    if (remap.Map(open) is { } followed) Model.BoxIndex = followed;
                    var marks = _marked.Select(box => remap.Map(box)).OfType<int>().ToList();
                    _marked.Clear();
                    _marked.UnionWith(marks);
                }
                // The editor shows what the open slot holds now.
                if (Model.SelectedSlot >= 0) Model.SelectSlot(Model.SelectedSlot);
                _page0.RefreshLockedSlots();
                return true;
            }
            finally
            {
                Reload();
            }
        }

        private (int Box, int Slot)? FindByPid(uint pid)
        {
            foreach (var slot in Model.AllSlots)
                if (slot.Box >= 0 && slot.Species is > 0 && _session.GetRngInfo(slot.Box, slot.Slot).Pid == pid) return (slot.Box, slot.Slot);
            return null;
        }

        // ── The box menu ───────────────────────────────────────────────────

        private async Task MenuAsync()
        {
            var several = _marked.Count > 0;
            int[] boxes = several ? [.. _marked.Order()] : [Box];
            var one = boxes.Length == 1;
            var what = one ? NameOf(boxes[0]) : $"{boxes.Length} boxes";
            var mons = boxes.Sum(Occupied);
            var rename = one && BoxLayoutService.SupportsNames(_session);
            var wallpaper = one && BoxLayoutService.SupportsWallpapers(_session);

            var select = new PadOption(one ? "Select its Pokémon" : "Select their Pokémon", IconPath: "select", Detail: "Opens multi-select with them marked.");
            var copy = new PadOption(one ? "Copy this box…" : "Copy these boxes…", IconPath: "copy", Detail: "Replaces the boxes you pick.");
            var export = new PadOption("Save as .pk files…", IconPath: "folder");
            var delete = new PadOption(one ? "Delete this box…" : "Delete these boxes…", IconPath: "delete", Detail: mons == 0 ? null : one ? "Its Pokémon move out first." : "Their Pokémon move out first.");
            var empty = new PadOption(one ? "Empty this box…" : "Empty these boxes…", IconPath: "clear", Detail: one ? "Releases its Pokémon." : "Releases their Pokémon.");
            var emptyAll = new PadOption("Empty all boxes…", IconPath: "clear", Detail: "The party stays.");
            var markAll = new PadOption("Mark all boxes", IconPath: "selectall");
            var unmark = new PadOption("Clear box marks", IconPath: "deselect");

            string? choice;
            choice = await PadMenu.ShowAsync(_host, what, Note(mons == 0 ? one ? "Empty box." : "All empty." : $"{mons} Pokémon."), Menu(
                
                
                rename ? Allowed(SaveAction.EditTrainer, new PadOption(BoxLayoutEditor.RenameLabel, IconPath: "rename")) : null,
                wallpaper ? Allowed(SaveAction.EditTrainer, new PadOption(BoxLayoutEditor.WallpaperLabel, IconPath: "palette")) : null,
                mons > 0 ? select : null,
                Allowed(SaveAction.Duplicate, copy),
                mons > 0 ? export : null,
                _session.CanArrangeBoxes && boxes.Length < _boxes.Length ? Allowed(SaveAction.Move, delete) : null,
                mons > 0 ? Allowed(SaveAction.Release, empty) : null,
                !several && Total > 0 ? Allowed(SaveAction.Release, emptyAll) : null,
                _marked.Count < _boxes.Length ? markAll : null,
                several ? unmark : null));

            if (choice is null) return;
            if (choice == markAll.Label) Mark(Enumerable.Range(0, _boxes.Length));
            else if (choice == unmark.Label) Mark([]);
            else if (choice == select.Label) SelectPokemon(boxes);
            else if (choice == BoxLayoutEditor.RenameLabel)
                await LayoutAsync(() => BoxLayoutEditor.RenameAsync(_host, _session, Model, boxes[0]));
            else if (choice == BoxLayoutEditor.WallpaperLabel)
                await LayoutAsync(() => BoxLayoutEditor.PickWallpaperAsync(_session, Model, boxes[0], WallpaperAsync));
            else if (choice == export.Label) await ExportAsync(boxes, what);
            else if (choice == copy.Label) await CopyAsync(boxes, what);
            else if (choice == delete.Label) await DeleteAsync(boxes, what);
            else if (choice == empty.Label) await EmptyAsync(boxes, what);
            else if (choice == emptyAll.Label) await EmptyAsync([.. Enumerable.Range(0, _boxes.Length)], "every box");
        }

        private void SelectPokemon(int[] boxes)
        {
            Leave(boxes.Contains(Model.BoxIndex) ? null : boxes.First(box => Occupied(box) > 0));
            if (!Model.SelectMode) Model.EnterSelectMode();
            Model.MarkBoxes(boxes);
            _page0.RepaintStorage();
        }

        private void SetLocks(int[] boxes, bool locked)
        {
            if (_page0.DocumentId is not { } document) return;
            foreach (var box in boxes)
                if (!Model.OneList || (!locked && _page0.Protection.IsBoxLocked(document, box)))
                {
                    if (_page0.Protection.IsBoxLocked(document, box) != locked) _page0.Protection.ToggleBox(document, box);
                }
                else
                    foreach (var slot in _boxes[box].OfType<SlotSummary>())
                        if (_session.GetRngInfo(box, slot.Slot).Pid is var pid && _page0.Protection.IsMonLocked(document, box, slot.Slot, pid, anywhere: true) != locked)
                            _page0.Protection.ToggleMon(document, box, slot.Slot, pid, anywhere: true);
            _page0.RefreshLockedSlots();
                    }

        private async Task LayoutAsync(Func<Task<bool>> edit)
        {
            if (await edit()) Reload();
        }

        private async Task ExportAsync(int[] boxes, string what)
        {
            await _page0.SavePkFilesAsync([.. boxes.SelectMany(box => _boxes[box]).OfType<SlotSummary>().Select(s => (s.Box, s.Slot))], what);
        }

        private const string AtTheEnd = "After your last Pokémon";

        private async Task CopyAsync(int[] boxes, string what)
        {
            var starts = new Dictionary<string, int>();
            var options = new List<PadOption>();
            // Let's Go fills its boxes one after the other: past the last one in use, only its end is a place.
            var end = Model.OneList ? Array.FindLastIndex(_boxes, box => Array.Exists(box, slot => slot is not null)) + 1 : int.MaxValue;
            for (var start = 0; start <= end && start + boxes.Length <= _boxes.Length; start++)
            {
                if (start == end)
                {
                    starts[AtTheEnd] = start;
                    options.Add(new PadOption(AtTheEnd, IconPath: "box", Detail: "Replaces nobody."));
                    break;
                }
                if (boxes.Length == 1 && start == boxes[0]) continue;
                var last = start + boxes.Length - 1;
                var label = boxes.Length == 1 ? $"{start + 1:00} · {NameOf(start)}" : $"{start + 1:00} to {last + 1:00} · {NameOf(start)} to {NameOf(last)}";
                var there = Enumerable.Range(start, boxes.Length).Sum(Leaving);
                starts[label] = start;
                options.Add(new PadOption(label, IconPath: "box", Detail: there == 0 ? "Empty." : $"Replaces its {there} Pokémon."));
            }
            if (options.Count == 0)
            {
                Model.Status = "There is no other box to copy to.";
                return;
            }
            int target;
            var choice = await PadMenu.ShowAsync(_host, $"Copy {what} to…", null, [.. options]);
            if (choice is null || !starts.TryGetValue(choice, out target)) return;
            int[] targets = [.. Enumerable.Range(target, boxes.Length)];
            if (RefuseLocked(targets)) return;
            var lost = targets.Sum(Leaving);
            if (lost > 0 && !await PadMenu.ConfirmAsync(_host, $"Copy {what}?",
                $"The copy replaces {lost} Pokémon. Restore points can undo it.", "Copy")) return;

            var capacity = Model.BoxCapacity;
            var first = new SlotRef(target, 0);
            var copied = await WriteAsync(session =>
            {
                var copies = boxes.Select(source => Enumerable.Range(0, capacity)
                    .Where(slot => !session.ReadEntity(source, slot).IsEmpty)
                    .Select(slot => (Slot: slot, Export: session.ExportSlot(source, slot))).ToArray()).ToArray();
                foreach (var box in targets) session.ClearBox(box);
                // One of Let's Go's party stayed where a copy goes: that one waits, and takes a free space after.
                var waiting = new Queue<SlotExport>();
                for (var i = 0; i < copies.Length; i++)
                    foreach (var copy in copies[i])
                        if (session.ReadEntity(target + i, copy.Slot).IsEmpty) session.ImportSlot(target + i, copy.Slot, copy.Export.Data, copy.Export.Format);
                        else waiting.Enqueue(copy.Export);
                if (waiting.Count > 0)
                    foreach (var free in SlotPlanning.FreeSlotsFrom(session.Snapshot.Slots, null).Take(waiting.Count).ToList())
                        if (waiting.Dequeue() is var copy) session.ImportSlot(free.Box, free.Slot, copy.Data, copy.Format);
                first = new SlotRef(target, copies.Length > 0 && copies[0].Length > 0 ? copies[0][0].Slot : 0);
                return new GenerationOutcome(true, (choice == AtTheEnd ? $"{what} copied after your last Pokémon."
                    : boxes.Length == 1 ? $"{what} copied to {NameOf(target)}." : $"{what} copied from {NameOf(target)} on.")
                    + (waiting.Count > 0 ? $" No room for {waiting.Count} of them." : ""));
            }, SaveAction.Duplicate);
            if (copied) Point(Model.Now(first).Box);
        }

        private async Task DeleteAsync(int[] boxes, string what)
        {
            if (RefuseLocked(boxes)) return;
            // A save keeps its number of boxes: the deleted one comes back empty at the end, and
            // everything it held needs a slot in the others.
            var room = (_boxes.Length - 1) * Model.BoxCapacity - Total;
            if (room < 0)
            {
                Model.Status = $"The other boxes are {-room} slot{(room == -1 ? "" : "s")} short of holding these Pokémon.";
                return;
            }
            var mons = boxes.Sum(Occupied);
            var message = (mons == 0 ? "" : mons == 1 ? "The Pokémon inside moves to a free slot in another box. " : $"The {mons} Pokémon inside move to free slots in other boxes. ")
                + (boxes.Length == 1 ? "The boxes after it move up, and an empty one is added at the end."
                    : "The boxes after them move up, and empty ones are added at the end.");
            if (!await PadMenu.ConfirmAsync(_host, $"Delete {what}?", message, "Delete")) return;
            if (await WriteAsync(session =>
            {
                foreach (var box in boxes.OrderByDescending(box => box)) session.DeleteBox(box);
                return new GenerationOutcome(true, $"{what} deleted.");
            }, SaveAction.Move, BankBoxRemap.ToEnd(_boxes.Length, boxes), boxes)) Mark([]);
        }

        private async Task EmptyAsync(int[] boxes, string what)
        {
            if (RefuseLocked(boxes)) return;
            var mons = boxes.Sum(Leaving);
            var stay = boxes.Sum(Occupied) - mons;
            if (mons == 0)
            {
                Model.Status = "Your party and your partner stay here.";
                return;
            }
            if (!await PadMenu.ConfirmAsync(_host, $"Empty {what}?",
                $"Releases {mons} Pokémon.{(stay > 0 ? " Your party and your partner stay." : "")} Restore points can undo it.", "Empty")) return;
            if (await WriteAsync(session =>
            {
                foreach (var box in boxes) session.ClearBox(box);
                return new GenerationOutcome(true, $"{mons} Pokémon released from {what}.");
            }, SaveAction.Release)) Mark([]);
        }

        /// <summary>Says so and returns true when a box, or a Pokémon in it, is locked.</summary>
        private bool RefuseLocked(int[] boxes)
        {
            var locked = boxes.Where(_page0.IsLocked).ToList();
            if (locked.Count > 0)
            {
                Model.Status = locked.Count == 1
                    ? $"{NameOf(locked[0])} is locked. Unlock it first."
                    : $"{locked.Count} of these boxes are locked. Unlock them first.";
                return true;
            }
            if (_page0.DocumentId is not { } document) return false;
            var mons = Model.OneList
                ? [.. boxes.SelectMany(box => _boxes[box]).OfType<SlotSummary>().Select(s => (s.Box, s.Slot, _session.GetRngInfo(s.Box, s.Slot).Pid))
                    .Where(m => _page0.Protection.IsMonLocked(document, m.Box, m.Slot, m.Pid, anywhere: true))]
                : _page0.Protection.LockedMonsIn(document, boxes)
                .Where(m => (uint)m.Slot < (uint)_boxes[m.Box].Length && _boxes[m.Box][m.Slot] is not null
                    && _session.GetRngInfo(m.Box, m.Slot).Pid == m.Pid).ToList();
            if (mons.Count == 0) return false;
            Model.Status = mons.Count == 1
                ? $"{_boxes[mons[0].Box][mons[0].Slot]!.Nickname} in {NameOf(mons[0].Box)} is locked. Unlock it first."
                : $"{mons.Count} Pokémon in these boxes are locked. Unlock them first.";
            return true;
        }
    }

    /// <summary>The game's wallpapers, the box shown on the one under the cursor.</summary>
    private sealed class WallpaperWindow : DialWindow
    {
        private readonly BoxBrowserPage _page0;
        private readonly IReadOnlyList<BoxWallpaperOption> _options;
        private readonly IReadOnlyList<SlotSummary?> _mons;
        private readonly string _name;
        private readonly int _now;
        private int? _picked;

        public WallpaperWindow(BoxBrowserPage page, string name, IReadOnlyList<BoxWallpaperOption> options, int current, IReadOnlyList<SlotSummary?> mons)
            : base(page._hostGrid, page._sprites)
        {
            (_page0, _name, _options, _now, _mons) = (page, name, options, current, mons);
            _cursor = _spot = $"w{Math.Max(0, options.ToList().FindIndex(o => o.Index == current))}";
            Open();
        }

        public async Task<int?> PickedAsync()
        {
            await Completion;
            return _picked;
        }

        protected override bool ShowsWalls => true;

        protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Paper", "px_palette")];

        private BoxWallpaperOption On => _options[Math.Clamp(At("w") ?? 0, 0, _options.Count - 1)];

        protected override void Aimed() => Build();

        protected override void Lay()
        {
            Many("w", _options.Count, 4, 43, Foot, 54, i =>
            {
                var o = _options[i];
                return (Cell("", EditKind.Box) with { Label = o.Name, Wall = _page0.WallNamed(o.AssetName), On = o.Index == _now },
                    new Stop(Pick, o.Name, o.Index == _now ? "is on it now." : "", Verb: ByTouch ? "Use this one" : "Choose"));
            }, gap: 3.4f);
            Do("Use this one", "px_palette", Pick, off: On.Index == _now);
        }

        private Task Pick()
        {
            _picked = On.Index;
            Close(true);
            return Task.CompletedTask;
        }

        protected override EditScene Dress(EditScene scene) => scene with
        {
            Title = "Wallpaper", Aside = _name, Name = On.Name, Preview = new(_page0.WallNamed(On.AssetName), _mons, ""),
        };
    }

}
