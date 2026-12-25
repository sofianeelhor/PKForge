using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>What the overview closed on: the box to open, and the group the player was
/// looking at (null for all boxes), which L/R then stay within.</summary>
public sealed record BankOverviewResult(int Box, string? Group);

/// <summary>
/// Every Bank box at a glance: mini boxes of icons on their wallpapers, gathered under their
/// groups, the one under the cursor open beside them. The d-pad walks the cards, L/R jump
/// between groups, SELECT (or the banner's chevrons) shows one group alone. Pick a box up and
/// carry it (Y, or a long press); X switches to swap. Dropping a box among another group's
/// boxes puts it in that group. Rename, wallpaper, lock, group, insert and delete from the box
/// menu (X). Every whole-box change is one Bank write through <see cref="BankPage.ApplyBoxRemap"/>,
/// so names, wallpapers, locks, groups, marks and the living dex region follow their box.
/// </summary>
public sealed partial class BankBoxOverview : BoxOverview
{
    private const int Slots = IBankService.SlotsPerBox;

    private readonly TaskCompletionSource<BankOverviewResult?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly BankPage _page;
    private readonly IBankService _bank;

    private BankEntry?[][] _boxes = [];
    private IReadOnlyList<BankBoxGroup> _groups = [];
    private string? _view; // null: all boxes; else one group alone

    public static Task<BankOverviewResult?> ShowAsync(BankPage page, Grid host, IBankService bank, ISpriteService sprites, int currentBox, string? group) =>
        new BankBoxOverview(page, host, bank, sprites, currentBox, group)._result.Task;

    private BankBoxOverview(BankPage page, Grid host, IBankService bank, ISpriteService sprites, int currentBox, string? group)
        : base(host, sprites, fullPage: true)
    {
        _page = page;
        _bank = bank;
        Reload();
        _view = group is not null && BankBoxGroups.Exists(_groups, group) ? group : null;
        Cursor = Math.Clamp(currentBox, 0, _boxes.Length - 1);
        if (_view is not null && !Shown().Contains(Cursor)) Cursor = Shown().FirstOrDefault(Cursor);
        Open();
    }

    // ── Model ──────────────────────────────────────────────────────────────

    private void Reload()
    {
        var count = _bank.BoxCount;
        var boxes = new BankEntry?[count][];
        for (var box = 0; box < count; box++) boxes[box] = new BankEntry?[Slots];
        foreach (var entry in _bank.GetAll())
            if ((uint)entry.Box < (uint)count && (uint)entry.Slot < Slots) boxes[entry.Box][entry.Slot] = entry;
        _boxes = boxes;
        _groups = _bank.BoxGroups;
        if (_view is not null && !BankBoxGroups.Exists(_groups, _view)) _view = null;
        ForgetCards();
    }

    protected override int BoxCount => _boxes.Length;

    protected override string Title => _view ?? "All boxes";

    protected override string Summary => $"{_boxes.Length} boxes · {_boxes.Sum(b => b.Count(e => e is not null))} Pokémon";

    protected override string NameOf(int box) => BankBoxDecor.Label(box);

    protected override string EmptyNote => "Put boxes in it with their Group, or X here to rename it.";

    protected override int Occupied(int box) => _boxes[box].Count(e => e is not null);

    /// <summary>The runs on screen: one group alone, or every group then the rest.</summary>
    protected override IReadOnlyList<BankOverviewRun> Runs()
    {
        if (_view is not null) return [new BankOverviewRun(_view, BankBoxGroups.Members(_groups, _view), Heading: false)];
        if (_groups.Count == 0) return [new BankOverviewRun(null, [.. Enumerable.Range(0, _boxes.Length)], Heading: false)];
        return [.. BankBoxGroups.Sections(_groups, _boxes.Length).Select(s => new BankOverviewRun(s.Name, s.Boxes))];
    }

    /// <summary>The group of the run <paramref name="box"/> shows in (null: no group).</summary>
    private string? GroupOf(int box) => BankBoxGroups.GroupOf(_groups, box);

    protected override BankOverviewCard BuildCard(int box, ref bool complete)
    {
        var mons = _boxes[box].OfType<BankEntry>().Select(e => (e.Slot, e.Info.Look));
        return ChipMinis.Card(Sprites, Repaint, box, mons, _bank.LockedBoxes.Contains(box), ref complete);
    }

    // ── Input ──────────────────────────────────────────────────────────────

    protected override IReadOnlyList<(string Key, string Label, PadButton Button)> Prompts() =>
    [
        ("A", "Open", PadButton.A), ("X", "Actions", PadButton.X),
        ("LR", Runs().Count(r => r.Boxes.Count > 0) > 1 ? "Group" : "Page", PadButton.R), ("B", "Close", PadButton.B),
    ];

    protected override void OpenMenu()
    {
        if (Shown().Contains(Cursor)) { _acting = 0; Repaint(); }
        else if (_view is not null) _ = GroupMenuAsync(null);
    }

    protected override void OnSelect() => CycleView(1);

    protected override void OnStart() => _ = AddBoxAsync(_boxes.Length, _view);

    protected override void OnClosed(int? box)
    {
        _minis?.Dispose();
        _minis = null;
        _result.TrySetResult(box is { } b ? new BankOverviewResult(b, _view) : null);
    }

    protected override bool CanCycleView => _groups.Count > 0;

    /// <summary>SELECT and the chevrons: all boxes, then each group alone, then all boxes again.</summary>
    protected override void CycleView(int delta)
    {
        if (_groups.Count == 0)
        {
            Status = "No groups yet: make one with a box's Group.";
            Repaint();
            return;
        }
        var views = new List<string?> { null };
        views.AddRange(_groups.Select(g => g.Name));
        var at = views.FindIndex(v => string.Equals(v, _view, StringComparison.OrdinalIgnoreCase));
        _view = views[((at + delta) % views.Count + views.Count) % views.Count];
        ForgetLayout();
        var shown = Shown();
        if (shown.Count > 0 && !shown.Contains(Cursor)) Cursor = shown[0];
        Status = _view is null ? "" : "L/R in the box stay within this group.";
        SnapNext = true;
        Repaint();
    }

    protected override void Drop(int held, int target, bool swap)
    {
        var heldGroup = GroupOf(held);
        var targetGroup = GroupOf(target);
        var remap = swap ? BankBoxRemap.Swap(_boxes.Length, held, target) : BankBoxRemap.Move(_boxes.Length, held, target);
        if (!_page.ApplyBoxRemap(remap)) { Reload(); return; }
        var moved = remap.Map(held) ?? held;
        // A box dropped among another group's boxes joins that group; swapped boxes trade groups,
        // so each lands where it was shown.
        if (!string.Equals(heldGroup, targetGroup, StringComparison.OrdinalIgnoreCase))
        {
            var other = remap.Map(target) ?? target;
            _page.ChangeGroups(groups =>
            {
                groups = BankBoxGroups.Assign(groups, moved, targetGroup);
                return swap ? BankBoxGroups.Assign(groups, other, heldGroup) : groups;
            }, null);
            Status = targetGroup is null ? $"{BankBoxDecor.Label(moved)} is in no group now." : $"{BankBoxDecor.Label(moved)} joined {targetGroup}.";
        }
        Reload();
        Cursor = moved;
    }

    /// <summary>
    /// The group menu for <paramref name="box"/> (or for the group on screen when null): put
    /// the box in a group, take it out, make a group, rename or delete one. A group is only a
    /// label over boxes: deleting one never moves or deletes a box or a Pokémon.
    /// </summary>
    private async Task GroupMenuAsync(int? box)
    {
        var current = box is { } b ? GroupOf(b) : _view;
        var options = new List<PadOption>();
        var putIn = new Dictionary<string, string>();
        if (box is not null)
        {
            foreach (var group in _groups.Where(g => !string.Equals(g.Name, current, StringComparison.OrdinalIgnoreCase)))
            {
                var label = $"Put it in {group.Name}";
                if (putIn.TryAdd(label, group.Name))
                    options.Add(new PadOption(label, IconPath: "move", Detail: $"{group.Boxes.Count} box{(group.Boxes.Count == 1 ? "" : "es")}."));
            }
            options.Add(new PadOption("New group with this box…", IconPath: "create"));
            if (current is not null) options.Add(new PadOption($"Take it out of {current}", IconPath: "back"));
        }
        else options.Add(new PadOption("New group…", IconPath: "create"));
        if (current is not null)
        {
            options.Add(new PadOption($"Rename {current}…", IconPath: "rename"));
            options.Add(new PadOption($"Delete the group {current}…", IconPath: "delete",
                Detail: "The boxes and their Pokémon stay."));
        }

        Busy = true;
        string? choice;
        try
        {
            choice = await PadMenu.ShowAsync(Host, box is { } shown ? $"Group · {BankBoxDecor.Label(shown)}" : $"Group · {current}",
                current is null ? "In no group yet." : $"In {current}.", [.. options]);
        }
        finally { Busy = false; }
        if (choice is null) return;

        if (putIn.TryGetValue(choice, out var into) && box is { } moving)
        {
            Apply(groups => BankBoxGroups.Assign(groups, moving, into), $"{BankBoxDecor.Label(moving)} is in {into} now.");
            return;
        }
        if (choice.StartsWith("New group", StringComparison.Ordinal))
        {
            var name = await AskNameAsync("New group", "");
            if (name is null) return;
            Apply(groups => box is { } member ? BankBoxGroups.Create(groups, name, member) : BankBoxGroups.Create(groups, name),
                box is null ? $"Group {name} made." : $"Group {name} made with {BankBoxDecor.Label(box.Value)}.");
            return;
        }
        if (current is null) return;
        if (choice.StartsWith("Take it out", StringComparison.Ordinal) && box is { } leaving)
        {
            Apply(groups => BankBoxGroups.Assign(groups, leaving, null), $"{BankBoxDecor.Label(leaving)} left {current}.");
            return;
        }
        if (choice.StartsWith("Rename", StringComparison.Ordinal))
        {
            var name = await AskNameAsync($"Rename {current}", current);
            if (name is null) return;
            var renamed = BankBoxGroups.Clean(name);
            if (Apply(groups => BankBoxGroups.Rename(groups, current, renamed), $"{current} is now {renamed}.")
                && string.Equals(_view, current, StringComparison.OrdinalIgnoreCase))
                _view = renamed;
            return;
        }
        if (choice.StartsWith("Delete the group", StringComparison.Ordinal))
        {
            Busy = true;
            bool sure;
            try
            {
                sure = await PadMenu.ConfirmAsync(Host, $"Delete the group {current}?",
                    "The boxes and their Pokémon stay.", "Delete group");
            }
            finally { Busy = false; }
            if (!sure) return;
            if (Apply(groups => BankBoxGroups.Delete(groups, current), $"Group {current} deleted.")
                && string.Equals(_view, current, StringComparison.OrdinalIgnoreCase))
                _view = null;
        }
    }

    private async Task<string?> AskNameAsync(string title, string current)
    {
        Busy = true;
        try
        {
            var name = await TextPopup.ShowLineAsync(Host, title, "Like Shiny or Living dex.", current, maxLength: BankBoxGroups.MaxNameLength);
            name = name is null ? null : BankBoxGroups.Clean(name);
            return string.IsNullOrEmpty(name) ? null : name;
        }
        finally { Busy = false; }
    }

    private bool Apply(Func<IReadOnlyList<BankBoxGroup>, IReadOnlyList<BankBoxGroup>> change, string done)
    {
        var ok = _page.ChangeGroups(change, done);
        Status = ok ? done : _page.StatusText;
        Reload();
        SnapNext = true;
        Repaint();
        return ok;
    }

    private async Task RunAsync(Func<Task<bool>> action)
    {
        Busy = true;
        try
        {
            if (await action()) Reload();
            Repaint();
        }
        finally { Busy = false; }
    }

    /// <summary>A new empty box at <paramref name="at"/>, joining <paramref name="group"/>: the
    /// group on screen for "+", the neighbour's group when inserted beside a box.</summary>
    private Task AddBoxAsync(int at, string? group)
    {
        var remap = BankBoxRemap.Insert(_boxes.Length, at);
        if (_page.ApplyBoxRemap(remap))
        {
            if (group is not null) _page.ChangeGroups(groups => BankBoxGroups.Assign(groups, at, group), null);
            Reload();
            Cursor = at;
            Status = group is null ? $"{BankBoxDecor.Label(at)} added." : $"{BankBoxDecor.Label(at)} added to {group}.";
        }
        Repaint();
        return Task.CompletedTask;
    }

}
