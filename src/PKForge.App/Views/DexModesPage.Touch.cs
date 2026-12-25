using System.Globalization;
using PKForge.App.Services;

namespace PKForge.App.Views;

public sealed partial class DexModesPage
{
    private static readonly string[] ShortModes = ["National", "Origin", "Every form", "Planner"];

    private protected override DexTouch Touching(DexPageScene scene)
    {
        var modes = Choosing && !_picking;
        List<SlantTool> tools =
        [
            new(ShortModes[(int)_mode], "art_dex", () => { if (modes) ShowChoices(null); else { if (Choosing) ShowChoices(null); Press(PadButton.X); } }, modes ? TouchLook.Lit : TouchLook.Cold),
            new(_mode == Mode.Boxes ? "Layout" : "Show", "px_filter", () => { if (Choosing && _picking) ShowChoices(null); else Press(PadButton.Select); },
                Choosing && _picking || (_mode == Mode.National ? _shown != Shown.All : _mode != Mode.Boxes && _missingOnly) ? TouchLook.Lit : TouchLook.Cold),
        ];
        if (_mode == Mode.National) tools.Add(new("Games", "px_game", () => Press(PadButton.Start)));
        else if (_mode == Mode.Boxes) tools.Add(new("Arrange the Bank", "boxes", () => Press(PadButton.Start), _layout.Count == 0 ? TouchLook.Off : TouchLook.Cold));
        var said = scene.Tabs.ElementAtOrDefault(scene.Tab)?.Word.Replace(" / ", " of ") ?? "";
        if (_mode == Mode.National) return new DexTouch(tools, null) { Count = said.Length == 0 ? "" : Found is null ? $"{said} caught" : said };
        if (_mode == Mode.Boxes) said = "";
        var touch = new DexTouch(tools, _origin is null ? null : (_shiny ? "" : said, _shiny ? said : "", _shiny, Shine));
        return _mode != Mode.Boxes ? touch : touch with
        {
            Plan = new DexPlan(_box, _layout.Count, _box < _layout.Count ? _layout[_box].Title : "Box planner", _layout, Planned, _bank is null || _layout.Count == 0 ? 0 : Math.Min(_bank.BoxCount - 1, (_plan ??= BankPlan()).StartBox + _box)),
        };
    }

    private void Shine(bool shines)
    {
        if (_shiny == shines) return;
        var species = Here?.Species;
        _shiny = shines;
        Recompute();
        if (species is { } id) GoToSpecies(id);
    }

    /// <summary>Whom a box of the plan holds, whichever is open.</summary>
    private IReadOnlyList<DexCell?> Planned(int box) => box >= _layout.Count ? [] :
        [.. _layout[box].Cells.Select(at => at is { } i && _extended!.Cells[i] is var cell ? new DexCell(LookOf(cell, _shiny), cell.Owned ? DexState.Owned : DexState.Missing) : (DexCell?)null)];

    private IReadOnlyList<DexChoice> ShownChoices() => [.. Enum.GetValues<Shown>().Select(s => new DexChoice($"shown:{(int)s}", Label(s), null))];

    /// <summary>What the National Pokédex shows, picked by its name.</summary>
    private bool TakeShown(DexChoice choice)
    {
        if (!choice.Id.StartsWith("shown:", StringComparison.Ordinal)) return false;
        _shown = (Shown)int.Parse(choice.Id[6..], CultureInfo.InvariantCulture);
        ShowChoices(null);
        Refind();
        return true;
    }

    /// <summary>Each way to lay the boxes out by its name; shiny ones have a plate of their own.</summary>
    private IReadOnlyList<DexChoice> TouchChoices(List<DexChoice> choices)
    {
        choices.RemoveAll(c => c.Id is "shiny" or "breaks");
        if (_mode == Mode.Boxes) choices.AddRange(Breaks.Select((b, i) => new DexChoice($"breaks:{i}", b.Label, null)));
        return choices;
    }

    private bool TakeBreaks(DexChoice choice)
    {
        if (!choice.Id.StartsWith("breaks:", StringComparison.Ordinal)) return false;
        var species = Here?.Species;
        _breaks = Breaks[int.Parse(choice.Id[7..], CultureInfo.InvariantCulture)].Breaks;
        Recompute();
        if (species is { } id) GoToSpecies(id);
        ShowChoices(null);
        Announce();
        return true;
    }

    private protected override bool IsOn(DexChoice choice) => choice.Id == $"mode:{(int)_mode}" || choice.Id == $"shown:{(int)_shown}" || choice.Id == $"breaks:{Array.FindIndex(Breaks, b => b.Breaks == _breaks)}";
}
