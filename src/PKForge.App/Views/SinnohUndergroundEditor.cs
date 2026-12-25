using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The Diamond, Pearl and Platinum Underground: its four pouches and its records on the disc.</summary>
internal sealed class SinnohUndergroundEditor : SaveWindow
{
    private static readonly UndergroundPocket[] Pockets = [UndergroundPocket.Goods, UndergroundPocket.Traps, UndergroundPocket.Treasures, UndergroundPocket.Spheres];
    private static readonly (string Word, SKColor Ink)[] Colours =
        [("Red", new(232, 72, 72)), ("Blue", new(72, 128, 240)), ("Green", new(70, 190, 96)), ("Pale", new(224, 230, 242)), ("Prism", new(236, 130, 214))];

    private IReadOnlyList<UndergroundSlot> _held = [];
    private IReadOnlyList<CountedEntry> _records = [];

    public static async Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        if (!SinnohUndergroundService.IsSupported(session)) await PadMenu.ShowAsync(host, "Underground", "The Underground pouches exist only in Diamond, Pearl and Platinum.", "OK");
        else await new SinnohUndergroundEditor(host, sprites, session, viewModel).Completion;
    }

    private SinnohUndergroundEditor(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
        : base(host, sprites, session, viewModel, SaveAction.EditInventory) => Open();

    protected override IReadOnlyList<(string Name, string Icon)> Pages =>
        [("Goods", "px_box"), ("Traps", "px_warning"), ("Treasure", "art_underground"), ("Spheres", "px_ball"), ("Records", "art_records")];

    private bool Records => _page == Pockets.Length;
    private UndergroundPocket Pocket => Pockets[_page];
    private bool Spheres => !Records && Pocket == UndergroundPocket.Spheres;
    private string Word => Pages[_page].Name;

    private UndergroundSlot? Chosen => !Records && At("u") is { } i && i < _held.Count ? _held[i] : null;

    private static SKColor? InkOf(string name) => Colours.FirstOrDefault(x => name.StartsWith(x.Word, StringComparison.Ordinal)) is { Word: not null } found ? found.Ink : null;

    /// <summary>Its picture goes by the name the item took later.</summary>
    private static string Art(string name) => name == "Thunderstone" ? "Thunder Stone" : name;

    protected override void Lay()
    {
        if (Records)
        {
            _records = SinnohUndergroundService.GetRecords(Session);
            Many("r", _records.Count, 1, 44, Foot, 32, i => (Cell("", EditKind.Line) with { Value = _records[i].Name, End = $"{_records[i].Count:N0}" },
                new Stop(ReadOnly ? null : () => RecordAsync(_records[i]), _records[i].Name, "", Verb: "Change")));
            return;
        }
        _held = SinnohUndergroundService.GetPocket(Session, Pocket);
        if (Pocket == UndergroundPocket.Treasures)
            Many("u", _held.Count, 3, 44, Foot, 52, i => (Cell("", EditKind.Tile) with { Item = Art(_held[i].Name), Value = _held[i].Name }, new Stop(null, _held[i].Name, $"slot {_held[i].Slot + 1}.")));
        else
            Many("u", _held.Count, 2, 44, Foot, 34, i => (Cell("", EditKind.Line) with { Value = Spheres ? _held[i].Name.Replace(" Sphere", "") : _held[i].Name, End = Spheres ? $"{_held[i].Count}" : "", Swatch = Spheres ? InkOf(_held[i].Name) : null },
                new Stop(Spheres && !ReadOnly ? () => SizeAsync(_held[i]) : null, _held[i].Name, Spheres ? $"size {_held[i].Count}." : $"slot {_held[i].Slot + 1}.", Verb: "Size")));
        if (_held.Count == 0) _empty = "Nothing in this pouch.";
        var full = _held.Count >= SinnohUndergroundService.PocketSize;
        Do("Add one", "px_create", AddAsync, "+", "Add", ReadOnly || full);
        Do("Take it out", "px_delete", TakeOutAsync, "X", off: ReadOnly || Chosen is null);
        Do("Fill the rest", "px_fill", FillAsync, null, off: ReadOnly || full);
        Do("Empty the pouch", "px_clear", EmptyAsync, null, off: ReadOnly || _held.Count == 0);
    }

    protected override EditScene Dress(EditScene scene)
    {
        scene = scene with { Title = Word, Aside = Records ? "" : $"{_held.Count} of {SinnohUndergroundService.PocketSize}", Emblem = Pages[_page].Icon, Note = ReadOnly ? Refused : "" };
        if (Records) return Said(At("r") is { } r && r < _records.Count ? scene with { Name = _records[r].Name, Facts = [("Count", $"{_records[r].Count:N0}"), ("Most", $"{_records[r].MaxCount:N0}")] } : scene);
        if (Chosen is not { } on) return Said(scene);
        return Said(scene with
        {
            Name = on.Name, Item = Pocket == UndergroundPocket.Treasures ? Art(on.Name) : null, EmblemInk = Spheres ? InkOf(on.Name) : null,
            Facts = Spheres ? [("Size", $"{on.Count} of {SinnohUndergroundService.MaxSphereSize}")] : [],
        });
    }

    protected override IEnumerable<(string, string)> LastKeys => [("LR", "Pouch"), ("B", "Close")];

    private async Task AddAsync()
    {
        var choices = SinnohUndergroundService.GetChoices(Pocket);
        if (await PickerMenu.ShowAsync(_host, $"Add to {Word.ToLowerInvariant()}", [.. choices.Select(x => new PickItem(x.Id, x.Name))]) is not { } picked) return;
        var size = SinnohUndergroundService.MaxSphereSize;
        if (Spheres)
        {
            if (await StatsPopup.ShowSingleAsync(_host, "Sphere size", size, size, min: 1) is not { } typed) return;
            size = typed;
        }
        var pocket = Pocket;
        if (await WriteAsync(s => SinnohUndergroundService.Add(s, pocket, picked.Id, size) ? $"{picked.Name} added." : "This pouch is full."))
            _cursor = _spot = $"u{SinnohUndergroundService.GetPocket(Session, pocket).Count - 1}";
    }

    private async Task TakeOutAsync()
    {
        if (Chosen is not { } on) return;
        var pocket = Pocket;
        await WriteAsync(s => { SinnohUndergroundService.Remove(s, pocket, on.Slot); return $"{on.Name} taken out."; });
    }

    private async Task FillAsync()
    {
        var pocket = Pocket;
        if (await SureAsync($"Fill the {Word.ToLowerInvariant()}?", "Fill", Spheres ? "Large spheres of size 99." : "One of each you don't have."))
            await WriteAsync(s => $"{SinnohUndergroundService.Fill(s, pocket)} added.");
    }

    private async Task EmptyAsync()
    {
        var pocket = Pocket;
        if (await SureAsync($"Empty the {Word.ToLowerInvariant()}?", "Empty"))
            await WriteAsync(s => { SinnohUndergroundService.Clear(s, pocket); return "The pouch is empty."; });
    }

    private async Task SizeAsync(UndergroundSlot on)
    {
        if (await StatsPopup.ShowSingleAsync(_host, on.Name, on.Count, SinnohUndergroundService.MaxSphereSize, min: 1) is not { } size || size == on.Count) return;
        await WriteAsync(s => $"{on.Name} is now size {SinnohUndergroundService.SetSphereSize(s, on.Slot, size)}.");
    }

    private async Task RecordAsync(CountedEntry on)
    {
        if (await StatsPopup.ShowSingleAsync(_host, on.Name, on.Count, on.MaxCount) is not { } value || value == on.Count) return;
        await WriteAsync(s => $"{on.Name}: {SinnohUndergroundService.SetRecord(s, on.Id, value):N0}.");
    }
}
