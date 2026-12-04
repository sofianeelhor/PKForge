using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    private SaveBoxOverview? _boxOverview;

    /// <summary>The box manager: every box of the save at a glance, in the Bank overview's look.</summary>
    private void OpenBoxManager()
    {
        if (_viewModel.BoxCount == 0 || _boxOverview is not null || _groupHeld) return;
        if (_viewModel.HasPendingEdits) { _ = SettleThenAsync(OpenBoxManager); return; }
        if (_sessionsFor() is not { } session) return;
        // Multi-select marks survive the trip: the box manager can add whole boxes to them.
        if (_selectHeld) { _selectHeld = false; _viewModel.CommitRectangle(); }
        _viewModel.CancelCarry();
        _boxOverview = new SaveBoxOverview(this, session);
    }

    /// <summary>
    /// Opens a box (A), reorders them (Y), marks several (SELECT) and acts on the marked ones, or
    /// on the one under the cursor, from the box menu (X). A drop and every menu action is one
    /// backed-up save write; the app's locks follow their box.
    /// </summary>
    private sealed class SaveBoxOverview : BoxOverview
    {
        private readonly BoxBrowserPage _page;
        private readonly ISaveEngineSession _session;
        private readonly HashSet<int> _marked = [];
        private SlotSummary?[][] _boxes = [];

        public SaveBoxOverview(BoxBrowserPage page, ISaveEngineSession session) : base(page._hostGrid, page._sprites)
        {
            _page = page;
            _session = session;
            Reload();
            Cursor = Math.Clamp(page._viewModel.BoxIndex, 0, _boxes.Length - 1);
            Open();
        }

        private ViewModels.BoxBrowserViewModel Model => _page._viewModel;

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
            ForgetCards();
        }

        protected override int BoxCount => _boxes.Length;

        protected override string Title => "Boxes";

        protected override string Summary => _marked.Count > 0
            ? $"{Count(_marked.Count, "box", "boxes")} marked · {_marked.Sum(Occupied)} Pokémon"
            : $"{_boxes.Length} boxes · {Total} Pokémon";

        private int Total => Enumerable.Range(0, _boxes.Length).Sum(Occupied);

        protected override int Occupied(int box) => _boxes[box].Count(slot => slot is not null);

        protected override string NameOf(int box) => _session.GetBoxName(box) is { Length: > 0 } name ? name : $"Box {box + 1:00}";

        protected override IReadOnlyList<BankOverviewRun> Runs() =>
            [new BankOverviewRun(null, [.. Enumerable.Range(0, _boxes.Length)], Heading: false)];

        protected override BankOverviewCard BuildCard(int box, ref bool complete)
        {
            var slots = _boxes[box];
            var icons = new SKImage?[slots.Length];
            var places = new SKRect?[slots.Length];
            for (var slot = 0; slot < slots.Length; slot++)
                if (slots[slot] is { } mon) (icons[slot], places[slot]) = IconOf(mon.Look, mon.IsEgg, ref complete);
            var art = _page.WallpaperOf(WallpaperAsset(_session, box), out var ready);
            complete &= ready;
            return new BankOverviewCard(box, NameOf(box), Occupied(box), _page.IsLocked(box), LivingDex: false, icons,
                art?.Art, art?.Average ?? default, BoxGridRenderer.WallpaperAt(box), places, slots.Length, _marked.Contains(box));
        }

        /// <summary>A wallpaper arrived, or the screen's colours changed.</summary>
        public void ArtLoaded() => Repaint();

        // ── Input ──────────────────────────────────────────────────────────

        protected override IReadOnlyList<(string Key, string Label, PadButton Button)> Prompts()
        {
            var prompts = new List<(string, string, PadButton)> { ("A", "Open", PadButton.A) };
            if (_session.CanArrangeBoxes) prompts.Add(("Y", "Pick up", PadButton.Y));
            prompts.Add(("-", _marked.Contains(Cursor) ? "Unmark" : "Mark", PadButton.Select));
            prompts.Add(("X", _marked.Count > 0 ? $"Actions ({_marked.Count})" : "Box menu", PadButton.X));
            prompts.Add(("LR", "Page", PadButton.R));
            prompts.Add(("B", "Close", PadButton.B));
            return prompts;
        }

        protected override void OnSelect()
        {
            if (!_marked.Remove(Cursor)) _marked.Add(Cursor);
            ForgetCards();
        }

        private void Mark(IEnumerable<int> boxes)
        {
            _marked.Clear();
            _marked.UnionWith(boxes);
            ForgetCards();
        }

        protected override bool CanPickUp()
        {
            if (!_session.CanArrangeBoxes)
            {
                Model.Status = "This game's boxes can't be reordered.";
                return false;
            }
            return !_page.Denied(SaveAction.Move);
        }

        protected override void OpenMenu() => MenuAsync().Observe("box", _page.ReportScreenError);

        protected override void Drop(int held, int target, bool swap) =>
            DropAsync(held, target, swap).Observe("box", _page.ReportScreenError);

        protected override void OnClosed(int? box)
        {
            _page._boxOverview = null;
            if (box is { } open && open != Model.BoxIndex) Model.ChangeBox(open - Model.BoxIndex);
            _page.RepaintStorage();
        }

        // ── Writes ─────────────────────────────────────────────────────────

        private async Task DropAsync(int held, int target, bool swap)
        {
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
            if (written) Cursor = target;
            Repaint();
        }

        /// <summary>
        /// One backed-up write. The marks, the box the screen was on and the app's locks follow
        /// the boxes; the marks on single Pokémon do not, since their slots may hold others now.
        /// </summary>
        private async Task<bool> WriteAsync(Func<ISaveEngineSession, GenerationOutcome> change, SaveAction action,
            BankBoxRemap? remap = null, IReadOnlyCollection<int>? emptied = null)
        {
            Busy = true;
            Status = "Saving…";
            Repaint();
            try
            {
                var open = Model.BoxIndex;
                if (!await Model.RunMutationAsync(change, Math.Max(0, Model.SelectedSlot), refreshSlot: false, action: action))
                    return false;
                Model.RefreshAllSlots();
                Model.ClearMarksQuietly();
                if (remap is not null)
                {
                    if (_page.DocumentId is { } document) _page.Protection.Remap(document, remap, emptied, FindByPid);
                    if (remap.Map(open) is { } followed) Model.BoxIndex = followed;
                    var marks = _marked.Select(box => remap.Map(box)).OfType<int>().ToList();
                    _marked.Clear();
                    _marked.UnionWith(marks);
                }
                // The editor shows what the open slot holds now.
                if (Model.SelectedSlot >= 0) Model.SelectSlot(Model.SelectedSlot);
                _page.RefreshLockedSlots();
                return true;
            }
            finally
            {
                Busy = false;
                Status = "";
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
            int[] boxes = several ? [.. _marked.Order()] : [Cursor];
            var one = boxes.Length == 1;
            var what = one ? NameOf(boxes[0]) : $"{boxes.Length} boxes";
            var mons = boxes.Sum(Occupied);
            var allLocked = boxes.All(_page.IsLocked);
            var rename = one && BoxLayoutService.SupportsNames(_session);
            var wallpaper = one && BoxLayoutService.SupportsWallpapers(_session);

            var open = new PadOption("Open this box", IconPath: "box");
            var pickUp = new PadOption("Pick it up to move it", IconPath: "move");
            var select = new PadOption(one ? "Select its Pokémon" : "Select their Pokémon", IconPath: "select", Detail: "Opens multi-select with them marked.");
            var lockIt = new PadOption(allLocked ? one ? "Unlock this box" : "Unlock these boxes" : one ? "Lock this box" : "Lock these boxes",
                IconPath: "padlock", Detail: "Sorts and edits skip locked boxes.");
            var copy = new PadOption(one ? "Copy this box…" : "Copy these boxes…", IconPath: "copy", Detail: "Replaces the boxes you pick.");
            var export = new PadOption("Save as .pk files…", IconPath: "folder");
            var delete = new PadOption(one ? "Delete this box…" : "Delete these boxes…", IconPath: "delete", Detail: mons == 0 ? null : one ? "Its Pokémon move out first." : "Their Pokémon move out first.");
            var empty = new PadOption(one ? "Empty this box…" : "Empty these boxes…", IconPath: "clear", Detail: one ? "Releases its Pokémon." : "Releases their Pokémon.");
            var emptyAll = new PadOption("Empty all boxes…", IconPath: "clear", Detail: "The party stays.");
            var markAll = new PadOption("Mark all boxes", IconPath: "selectall");
            var unmark = new PadOption("Clear box marks", IconPath: "deselect");

            string? choice;
            Busy = true;
            try
            {
                choice = await PadMenu.ShowAsync(Host, what, Note(mons == 0 ? one ? "Empty box." : "All empty." : $"{mons} Pokémon."), Menu(
                    one ? open : null,
                    one && _session.CanArrangeBoxes ? pickUp : null,
                    rename ? Allowed(SaveAction.EditTrainer, new PadOption(BoxLayoutEditor.RenameLabel, IconPath: "rename")) : null,
                    wallpaper ? Allowed(SaveAction.EditTrainer, new PadOption(BoxLayoutEditor.WallpaperLabel, IconPath: "fashion")) : null,
                    mons > 0 ? select : null,
                    lockIt,
                    Allowed(SaveAction.Duplicate, copy),
                    mons > 0 ? export : null,
                    _session.CanArrangeBoxes && boxes.Length < _boxes.Length ? Allowed(SaveAction.Move, delete) : null,
                    mons > 0 ? Allowed(SaveAction.Release, empty) : null,
                    !several && Total > 0 ? Allowed(SaveAction.Release, emptyAll) : null,
                    _marked.Count < _boxes.Length ? markAll : null,
                    several ? unmark : null));
            }
            finally { Busy = false; }

            if (choice is null) return;
            if (choice == open.Label) Close(boxes[0]);
            else if (choice == pickUp.Label)
            {
                Cursor = boxes[0];
                PickUp(boxes[0]);
            }
            else if (choice == markAll.Label) Mark(Enumerable.Range(0, _boxes.Length));
            else if (choice == unmark.Label) Mark([]);
            else if (choice == select.Label) SelectPokemon(boxes);
            else if (choice == lockIt.Label) SetLocks(boxes, !allLocked);
            else if (choice == BoxLayoutEditor.RenameLabel)
                await LayoutAsync(() => BoxLayoutEditor.RenameAsync(Host, _session, Model, boxes[0]));
            else if (choice == BoxLayoutEditor.WallpaperLabel)
                await LayoutAsync(() => BoxLayoutEditor.PickWallpaperAsync(Host, _session, Model, boxes[0]));
            else if (choice == export.Label) await ExportAsync(boxes, what);
            else if (choice == copy.Label) await CopyAsync(boxes, what);
            else if (choice == delete.Label) await DeleteAsync(boxes, what);
            else if (choice == empty.Label) await EmptyAsync(boxes, what);
            else if (choice == emptyAll.Label) await EmptyAsync([.. Enumerable.Range(0, _boxes.Length)], "every box");
        }

        private void SelectPokemon(int[] boxes)
        {
            Close(boxes.Contains(Model.BoxIndex) ? null : boxes.First(box => Occupied(box) > 0));
            if (!Model.SelectMode) Model.EnterSelectMode();
            Model.MarkBoxes(boxes);
            _page.RepaintStorage();
        }

        private void SetLocks(int[] boxes, bool locked)
        {
            if (_page.DocumentId is not { } document) return;
            foreach (var box in boxes)
                if (_page.IsLocked(box) != locked) _page.Protection.ToggleBox(document, box);
            ForgetCards();
        }

        private async Task LayoutAsync(Func<Task<bool>> edit)
        {
            Busy = true;
            try
            {
                if (await edit()) Reload();
            }
            finally { Busy = false; }
        }

        private async Task ExportAsync(int[] boxes, string what)
        {
            Busy = true;
            try
            {
                await _page.SavePkFilesAsync([.. boxes.SelectMany(box => _boxes[box]).OfType<SlotSummary>().Select(s => (s.Box, s.Slot))], what);
            }
            finally { Busy = false; }
        }

        private async Task CopyAsync(int[] boxes, string what)
        {
            var starts = new Dictionary<string, int>();
            var options = new List<PadOption>();
            for (var start = 0; start + boxes.Length <= _boxes.Length; start++)
            {
                if (boxes.Length == 1 && start == boxes[0]) continue;
                var last = start + boxes.Length - 1;
                var label = boxes.Length == 1 ? $"{start + 1:00} · {NameOf(start)}" : $"{start + 1:00} to {last + 1:00} · {NameOf(start)} to {NameOf(last)}";
                var there = Enumerable.Range(start, boxes.Length).Sum(Occupied);
                starts[label] = start;
                options.Add(new PadOption(label, IconPath: "box", Detail: there == 0 ? "Empty." : $"Replaces its {there} Pokémon."));
            }
            if (options.Count == 0)
            {
                Model.Status = "There is no other box to copy to.";
                return;
            }
            Busy = true;
            int target;
            try
            {
                var choice = await PadMenu.ShowAsync(Host, $"Copy {what} to…", null, [.. options]);
                if (choice is null || !starts.TryGetValue(choice, out target)) return;
                int[] targets = [.. Enumerable.Range(target, boxes.Length)];
                if (RefuseLocked(targets)) return;
                var lost = targets.Sum(Occupied);
                if (lost > 0 && !await PadMenu.ConfirmAsync(Host, $"Copy {what}?",
                    $"The copy replaces {lost} Pokémon. Restore points can undo it.", "Copy")) return;
            }
            finally { Busy = false; }

            var capacity = Model.BoxCapacity;
            var copied = await WriteAsync(session =>
            {
                var copies = boxes.Select(source => Enumerable.Range(0, capacity)
                    .Where(slot => !session.ReadEntity(source, slot).IsEmpty)
                    .Select(slot => (Slot: slot, Export: session.ExportSlot(source, slot))).ToArray()).ToArray();
                for (var i = 0; i < copies.Length; i++)
                {
                    session.ClearBox(target + i);
                    foreach (var copy in copies[i])
                        session.ImportSlot(target + i, copy.Slot, copy.Export.Data, copy.Export.Format);
                }
                return new GenerationOutcome(true, boxes.Length == 1
                    ? $"{what} copied to {NameOf(target)}."
                    : $"{what} copied from {NameOf(target)} on.");
            }, SaveAction.Duplicate);
            if (copied) Cursor = target;
            Repaint();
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
            Busy = true;
            try
            {
                if (!await PadMenu.ConfirmAsync(Host, $"Delete {what}?", message, "Delete")) return;
            }
            finally { Busy = false; }
            if (await WriteAsync(session =>
            {
                foreach (var box in boxes.OrderByDescending(box => box)) session.DeleteBox(box);
                return new GenerationOutcome(true, $"{what} deleted.");
            }, SaveAction.Move, BankBoxRemap.ToEnd(_boxes.Length, boxes), boxes)) Mark([]);
        }

        private async Task EmptyAsync(int[] boxes, string what)
        {
            if (RefuseLocked(boxes)) return;
            var mons = boxes.Sum(Occupied);
            Busy = true;
            try
            {
                if (!await PadMenu.ConfirmAsync(Host, $"Empty {what}?",
                    $"Releases {mons} Pokémon. Restore points can undo it.", "Empty")) return;
            }
            finally { Busy = false; }
            if (await WriteAsync(session =>
            {
                foreach (var box in boxes) session.ClearBox(box);
                return new GenerationOutcome(true, $"{mons} Pokémon released from {what}.");
            }, SaveAction.Release)) Mark([]);
        }

        /// <summary>Says so and returns true when a box, or a Pokémon in it, is locked.</summary>
        private bool RefuseLocked(int[] boxes)
        {
            var locked = boxes.Where(_page.IsLocked).ToList();
            if (locked.Count > 0)
            {
                Model.Status = locked.Count == 1
                    ? $"{NameOf(locked[0])} is locked. Unlock it first."
                    : $"{locked.Count} of these boxes are locked. Unlock them first.";
                return true;
            }
            if (_page.DocumentId is not { } document) return false;
            var mons = _page.Protection.LockedMonsIn(document, boxes)
                .Where(m => (uint)m.Slot < (uint)_boxes[m.Box].Length && _boxes[m.Box][m.Slot] is not null
                    && _session.GetRngInfo(m.Box, m.Slot).Pid == m.Pid).ToList();
            if (mons.Count == 0) return false;
            Model.Status = mons.Count == 1
                ? $"{_boxes[mons[0].Box][mons[0].Slot]!.Nickname} in {NameOf(mons[0].Box)} is locked. Unlock it first."
                : $"{mons.Count} Pokémon in these boxes are locked. Unlock them first.";
            return true;
        }
    }
}
