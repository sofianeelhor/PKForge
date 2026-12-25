using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The poffin case (DPPt, BDSP) and the Pokéblock case (RSE, ORAS): the disc sorts the treats by
/// their strongest flavour, the one under the cursor shows its five at the right. A Pokéblock kit
/// (ORAS) only counts each colour.
/// </summary>
internal sealed class ContestTreatsEditor : SaveWindow
{
    public static readonly string[] Flavors = ["Spicy", "Dry", "Sweet", "Bitter", "Sour"];
    public static readonly SKColor[] FlavorInks = [new(238, 96, 84), new(98, 146, 248), new(244, 130, 190), new(104, 206, 112), new(246, 202, 78)];
    private static readonly SKColor[] BlockInks = [FlavorInks[0], FlavorInks[1], FlavorInks[2], FlavorInks[3], FlavorInks[4], new(236, 240, 252)];

    private readonly TreatCaseKind _kind;
    private readonly string _case;
    private IReadOnlyList<ContestTreat> _all = [];
    private IReadOnlyList<CountedEntry> _counts = [];

    public static async Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        if (!TreatCaseService.IsSupported(session)) await PadMenu.ShowAsync(host, "Contest treats", "This game has no poffin or Pokéblock case.", "OK");
        else await new ContestTreatsEditor(host, sprites, session, viewModel).Completion;
    }

    private ContestTreatsEditor(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
        : base(host, sprites, session, viewModel, SaveAction.EditInventory)
    {
        _kind = TreatCaseService.GetKind(session);
        _case = Poffins ? "Poffins" : "Pokéblocks";
        Open();
    }

    private bool Poffins => _kind is TreatCaseKind.Poffins4 or TreatCaseKind.Poffins8b;
    private bool Counted => _kind == TreatCaseKind.PokeBlocks6;

    protected override IReadOnlyList<(string Name, string Icon)> Pages => Counted ? [("All", "px_all")] : [("All", ByTouch ? "" : "px_all"), .. Flavors.Select(f => (f, ""))];

    private static int[] FlavorsOf(ContestTreat x) => [x.Spicy, x.Dry, x.Sweet, x.Bitter, x.Sour];
    /// <summary>The flavour it's known for; none when it tastes of everything alike.</summary>
    private static int Strongest(ContestTreat x) => FlavorsOf(x) is var all && all.Max() is > 0 and var most && all.Min() < most ? Array.IndexOf(all, most) : -1;

    private List<ContestTreat> Shown => _page == 0 ? [.. _all] : [.. _all.Where(x => Strongest(x) == _page - 1)];

    protected override void Lay()
    {
        if (Counted) { LayCounts(); return; }
        _all = TreatCaseService.GetTreats(Session);
        var shown = Shown;
        Many("t", shown.Count, 2, 44, Foot, 38, i => (Cell("", EditKind.Line) with
        {
            Value = shown[i].Name.Replace(" Poffin", "").Replace(" Pokéblock", ""), Note = $"Lv. {shown[i].Level}", Swatch = Strongest(shown[i]) is >= 0 and var f ? FlavorInks[f] : BlockInks[5],
        }, new Stop(null, shown[i].Name, $"slot {shown[i].Slot + 1}.")));
        if (shown.Count == 0) _empty = _all.Count == 0 ? "The case is empty." : $"Nothing mostly {Flavors[_page - 1].ToLowerInvariant()}.";
        Do("Throw it away", "px_delete", ThrowAsync, "X", off: ReadOnly || Chosen is null);
        Do("Fill with the best", "px_fill", () => AllAsync(true), "+", off: ReadOnly || _all.Count >= TreatCaseService.Capacity(Session));
        Do("Empty the case", "px_clear", () => AllAsync(false), off: ReadOnly || _all.Count == 0);
    }

    private ContestTreat? Chosen => !Counted && At("t") is { } i && Shown is var shown && i < shown.Count ? shown[i] : null;
    private CountedEntry? Block => Counted && At("t") is { } i && i < _counts.Count ? _counts[i] : null;

    private void LayCounts()
    {
        _counts = TreatCaseService.GetBlockCounts(Session);
        Many("t", _counts.Count, 2, 44, Foot, 38, i => (Cell("", EditKind.Line) with { Value = _counts[i].Name.Replace(" Pokéblock", ""), End = $"{_counts[i].Count}", Swatch = BlockInks[i % 6] },
            new Stop(ReadOnly ? null : () => CountAsync(_counts[i]), _counts[i].Name, _counts[i].Count == 0 ? "none left." : "", Verb: "How many")));
        Do("Fill with the best", "px_fill", () => AllAsync(true), "+", off: ReadOnly || _counts.All(x => x.Count >= x.MaxCount));
        Do("Empty the case", "px_clear", () => AllAsync(false), off: ReadOnly || _counts.All(x => x.Count == 0));
    }

    protected override EditScene Dress(EditScene scene)
    {
        scene = scene with { Title = _case, Aside = Counted ? "" : $"{_all.Count} of {TreatCaseService.Capacity(Session)}", Note = ReadOnly ? Refused : "" };
        if (Block is { } block) scene = scene with { Name = block.Name, Facts = [("In the case", $"{block.Count} of {block.MaxCount}")] };
        else if (Chosen is { } on)
            scene = scene with { Name = on.Name, Flavors = FlavorsOf(on), Facts = [("Level", $"{on.Level}"), (Poffins ? "Smoothness" : "Feel", $"{on.Smoothness}")] };
        return Said(scene);
    }

    protected override IEnumerable<(string, string)> LastKeys => Counted ? [("B", "Close")] : [("LR", "Flavor"), ("B", "Close")];

    private async Task ThrowAsync()
    {
        if (Chosen is not { } on || !await SureAsync($"Throw {on.Name} away?", "Throw away")) return;
        await WriteAsync(s => { TreatCaseService.Delete(s, on.Slot); return $"{on.Name} thrown away."; });
    }

    private async Task AllAsync(bool fill)
    {
        if (!await SureAsync(fill ? "Fill the case?" : "Empty the case?", fill ? "Fill" : "Empty")) return;
        await WriteAsync(s =>
        {
            if (fill) TreatCaseService.Fill(s); else TreatCaseService.DeleteAll(s);
            return fill ? "The case is full." : "The case is empty.";
        });
    }

    private async Task CountAsync(CountedEntry on)
    {
        if (await StatsPopup.ShowSingleAsync(_host, on.Name, on.Count, on.MaxCount) is not { } count || count == on.Count) return;
        await WriteAsync(s => $"{on.Name}: {TreatCaseService.SetBlockCount(s, on.Id, count)}.");
    }
}
