using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Sinnoh's honey trees: who waits in each, which can be caught now, and this trainer's own
/// Munchlax trees. Y puts honey on the tree, its Pokémon can be caught right away.
/// </summary>
internal sealed class HoneyTreeEditor : SaveWindow
{
    private const int Munchlax = 446;
    private readonly IGameDataService? _data;
    private IReadOnlyList<HoneyTree> _trees = [];

    public static async Task<Sister?> ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        if (!HoneyTreeService.IsSupported(session))
        {
            await PadMenu.ShowAsync(host, "Honey trees", "Honey trees exist only in Diamond, Pearl and Platinum.", "OK");
            return null;
        }
        var window = new HoneyTreeEditor(host, sprites, session, viewModel);
        await window.Completion;
        return window.Next;
    }

    private HoneyTreeEditor(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
        : base(host, sprites, session, viewModel, SaveAction.EditWorld)
    {
        _data = IPlatformApplication.Current?.Services.GetService<IGameDataService>();
        Open();
    }

    protected override Sister? World => ByTouch ? Sister.Honey : null;

    // For two thumbs the left wheel has the sister pages: which trees are shown is chosen over them.
    private int _which;
    private int Which => ByTouch ? _which : _page;

    protected override IReadOnlyList<(string Name, string Icon)> Pages => ByTouch ? [("Honey trees", "art_tree")] : [("All", "art_tree"), ("Ready", "px_calendar"), ("Munchlax", "px_rarity")];

    private List<HoneyTree> Shown => Which switch { 1 => [.. _trees.Where(x => x.IsReady)], 2 => [.. _trees.Where(x => x.IsMunchlaxTree)], _ => [.. _trees] };

    private HoneyTree? Chosen => At("h") is { } i && Shown is var shown && i < shown.Count ? shown[i] : null;

    private static string When(HoneyTree tree) => tree.IsReady ? "Now" : tree.Time > HoneyTreeService.CatchableTime && tree.Group != HoneyTreeService.GroupNone
        ? $"In {Math.Ceiling((tree.Time - HoneyTreeService.CatchableTime) / 60.0):0} h" : "No honey";

    /// <summary>Its first name only: the label of a version pair names both games' Pokémon.</summary>
    private string NameOf(HoneyTree tree) => tree.Species == 0 ? "Nobody" : _data is { } data && tree.Species < data.SpeciesNames.Count ? data.SpeciesNames[tree.Species] : tree.SpeciesName;

    protected override void Lay()
    {
        _trees = HoneyTreeService.GetTrees(Session);
        if (ByTouch) Tabs("Honey trees", ["All", $"Ready {_trees.Count(x => x.IsReady)}", "Munchlax"], _which, i => _which = i);
        var shown = Shown;
        Many("h", shown.Count, 2, 44, Foot, 38, i =>
        {
            var tree = shown[i];
            return (Cell("", EditKind.Line) with
            {
                Look = tree.Species == 0 ? null : new SpriteLook(tree.Species, 0, false), Value = tree.Location.Replace(" Town", "").Replace(" City", "").Replace(" side", ""), Small = true, Note = tree.IsReady ? "Ready" : tree.IsMunchlaxTree && Which == 0 ? "Munchlax tree" : When(tree),
                On = tree.IsReady, Dark = tree.Species == 0 && !tree.IsMunchlaxTree,
            }, new Stop(ReadOnly ? null : () => WhoAsync(tree), tree.Location, tree.IsMunchlaxTree ? "one of your Munchlax trees." : "", Verb: "Who"));
        });
        if (shown.Count == 0) _empty = "No tree is ready. Honey takes 6 hours in the game.";
        var on = Chosen;
        Do("Ready now", "px_calendar", () => SetAsync(s => HoneyTreeService.Slather(s, on!.Index), x => $"{NameOf(x)} can be caught in {x.Location}."), "X", off: ReadOnly || on is null || on.IsReady || on.Species == 0);
        if (on?.IsMunchlaxTree == true) Do("Munchlax here", "px_rarity", () => SetAsync(s => HoneyTreeService.SetMunchlaxReady(s, on.Index), x => $"Munchlax waits in {x.Location}."), "Y", off: ReadOnly || (on.Species == Munchlax && on.IsReady));
        Do("Another Pokémon", "art_dex", () => WhoAsync(on!), off: ReadOnly || on is null);
        Do("Shakes", "px_level", ShakesAsync, "+", off: ReadOnly || on is null);
    }

    protected override EditScene Dress(EditScene scene)
    {
        scene = scene with { Title = "Honey trees", Emblem = "art_tree", Aside = ByTouch ? "" : $"{_trees.Count(x => x.IsReady)} ready", Note = ReadOnly ? Refused : "" };
        if (Chosen is not { } on) return Said(scene);
        return Said(scene with
        {
            Look = on.Species == 0 ? null : new SpriteLook(on.Species, 0, false), Types = on.Species == 0 ? [] : Session.GetSpeciesTypes(on.Species), Name = NameOf(on),
            Facts = [("Group", HoneyTreeService.GroupNames[Math.Min(on.Group, HoneyTreeService.GroupMunchlax)]), ("Shakes", $"{on.Shakes} of {HoneyTreeService.MaxShakes}"), ("Ready", When(on))],
        });
    }

    protected override IEnumerable<(string, string)> LastKeys => [("LR", "Trees"), ("B", "Close")];

    private Task SetAsync(Func<ISaveEngineSession, HoneyTree> edit, Func<HoneyTree, string> said) => WriteAsync(s => said(edit(s)));

    private async Task WhoAsync(HoneyTree tree)
    {
        // Munchlax caught in another trainer's tree would be illegal: it isn't offered there.
        var who = new List<PickItem> { new(0, "Nobody", Detail: "The tree is empty.") };
        for (var group = 1; group <= HoneyTreeService.GroupMunchlax; group++)
        {
            if (group == HoneyTreeService.GroupMunchlax && !tree.IsMunchlaxTree) continue;
            var species = HoneyTreeService.GetGroupSpecies(Session, group);
            for (var slot = 0; slot < (group == HoneyTreeService.GroupMunchlax ? 1 : species.Count); slot++)
                who.Add(new(group * 10 + slot, species[slot], Detail: $"{HoneyTreeService.GroupNames[group]}, slot {slot + 1}"));
        }
        if (await PickerMenu.ShowAsync(_host, tree.Location, who, tree.Group * 10 + (tree.Group is 0 or HoneyTreeService.GroupMunchlax ? 0 : tree.Slot)) is not { } picked) return;
        await SetAsync(s => HoneyTreeService.SetTree(s, tree.Index, tree.Time, picked.Id / 10, picked.Id % 10, tree.Shakes),
            x => x.Species == 0 ? $"{x.Location} is empty." : $"{NameOf(x)} is in {x.Location}.");
    }

    private async Task ShakesAsync()
    {
        if (Chosen is not { } on || await StatsPopup.ShowSingleAsync(_host, "Shakes", on.Shakes, HoneyTreeService.MaxShakes) is not { } next || next == on.Shakes) return;
        await SetAsync(s => HoneyTreeService.SetTree(s, on.Index, on.Time, on.Group, on.Slot, next), x => $"{x.Location} shakes {Words.Count(x.Shakes, "time")}.");
    }
}
