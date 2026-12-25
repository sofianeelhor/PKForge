using System.Globalization;
using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Chrome;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The story's switches and values, PKHeX's event flag editor on the page: their sections on the
/// disc, one line each, on or off at its end. Hardcore mode keeps them to look at.
/// </summary>
internal sealed partial class FlagsWindow : DialWindow
{
    private readonly BoxBrowserViewModel _viewModel;
    private readonly List<EventEntry> _flags, _values;
    private readonly bool _readOnly;
    private IReadOnlyList<string> _sections = [];
    private IReadOnlyList<EventEntry> _shown = [];
    private bool _onValues, _unnamed, _changedOnly;
    private string _query = "", _status = "";

    public static async Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        if (EventFlagService.UnsupportedReason(session) is { } reason)
        {
            await PadMenu.ShowAsync(host, "Story flags", reason, "OK");
            return;
        }
        var catalog = await Task.Run(() => EventFlagService.Load(session));
        await new FlagsWindow(host, sprites, viewModel, catalog).Completion;
    }

    private FlagsWindow(Grid host, ISpriteService sprites, BoxBrowserViewModel viewModel, EventCatalog catalog) : base(host, sprites)
    {
        _viewModel = viewModel;
        (_flags, _values) = ([.. catalog.Flags], [.. catalog.Work]);
        _readOnly = !HardcoreMode.Guard.Allows(SaveAction.EditWorld);
        if (_readOnly) _status = HardcoreMode.StatusLine;
        Find();
        Open();
    }

    private List<EventEntry> Source => _onValues ? _values : _flags;

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("All", ""), .. _sections.Select(s => (Short(s), ""))];

    private static string Short(string section) => section switch
    {
        "Event encounters" => "Encounters", "Hidden items" => "Hidden", "Achievements" => "Awards", "Field visibility" => "Field",
        "Unnamed blocks" => "Unnamed", "TMs & misc" or "TMs found" => "TMs",
        "Colorful Screws" => "Screws", "Items on the ground" => "Items", "Story events" => "Events", "Mega Dimension" => "DLC", "Mable's research" => "Mable", _ => section,
    };

    /// <summary>What the section, the search and the two filters let through.</summary>
    private void Find()
    {
        _sections = EventFlagService.Categories(Source, _unnamed || _changedOnly);
        if (_page > _sections.Count) _page = 0;
        _shown = EventFlagService.Filter(Source, new EventFilter(_page == 0 ? null : _sections[_page - 1], _query, _unnamed, _changedOnly));
        (_cursor, _spot, _row) = ("f0", "f0", 0);
    }

    private EventEntry? Chosen => At("f") is { } i && i < _shown.Count ? _shown[i] : null;

    protected override void Lay()
    {
        Add(Cell("search", EditKind.Line) with { Icon = "art_search", Value = _query.Length == 0 ? "Search a name or a number" : _query, Left = Left, Right = Right, Top = 44, Bottom = 68, Dark = _query.Length == 0 },
            new(SearchAsync, "Search", "a name or a number.", Verb: "Type"));
        Many("f", _shown.Count, 1, 72, Foot, 26, i =>
        {
            var entry = _shown[i];
            var cell = Cell("", EditKind.Line) with { Value = entry.DisplayName, Ink = entry.Changed ? Pksm.Legal : null };
            return entry.Kind == EventEntryKind.Flag
                ? (cell with { Mood = 1, On = entry.IsOn }, new Stop(_readOnly ? null : () => ToggleFlagAsync(entry), $"{entry.Id}", Told(entry), Verb: entry.IsOn ? "Turn off" : "Turn on"))
                : (cell with { End = entry.ValueName is { } name ? $"{entry.Value}, {name}" : entry.Value.ToString(CultureInfo.InvariantCulture) }, new Stop(_readOnly ? null : () => EditWorkAsync(entry), $"{entry.Id}", Told(entry)));
        });
        if (_shown.Count == 0) _empty = _query.Length > 0 ? $"Nothing matches \"{_query}\"." : _changedOnly ? "Nothing changed since you opened this." : "Nothing named here.";
        if (_values.Count > 0) Do(_onValues ? "The switches" : "The values", _onValues ? "art_selected" : "px_code", () => { _onValues = !_onValues; _page = 0; Find(); }, "X", _onValues ? "Switches" : "Values");
        Do("Search", "art_search", SearchAsync, "-");
        Do(_changedOnly ? "All of them" : "Changed only", "px_filter", () => { _changedOnly = !_changedOnly; Find(); }, "Y", _changedOnly ? "All" : "Changed");
        Do(_unnamed ? "Hide the unnamed" : "Show the unnamed", _unnamed ? "px_hide" : "px_show", () => { _unnamed = !_unnamed; Find(); });
    }

    private static string Told(EventEntry entry) => entry.Changed ? $"it was {(entry.Kind == EventEntryKind.Flag ? entry.Original != 0 ? "on" : "off" : entry.Original)}." : "";

    protected override EditScene Dress(EditScene scene)
    {
        var changed = Source.Count(e => e.Changed);
        return scene with
        {
            Title = _onValues ? "Story values" : "Story flags", Aside = $"{_shown.Count:N0} shown{(changed > 0 ? $", {changed} changed" : "")}",
            Emblem = "art_origin", Name = Chosen is { } on ? on.Category : "Story",
            Note = Chosen is { } e ? $"{e.DisplayName}{(e.Risky || !e.Labeled ? "\n" + Warning(e) : "")}" : "",
            Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More,
        };
    }

    protected override IEnumerable<(string, string)> LastKeys => [("LR", "Section"), ("B", "Close")];

    protected override void Aimed() => _status = "";

    protected override void TurnPage(int page)
    {
        _status = "";
        _page = (page + _sections.Count + 1) % (_sections.Count + 1);
        Find();
        Build();
    }

    private async Task SearchAsync()
    {
        if (await TextPopup.ShowLineAsync(_host, "Search", "Part of a name, or a number", _query, confirm: "Search") is not { } typed) return;
        _query = typed;
        Find();
    }

    private async Task ToggleFlagAsync(EventEntry entry)
    {
        var next = !entry.IsOn;
        // A named switch that can't lock the story turns at once, like any switch; the others ask.
        if ((entry.Risky || !entry.Labeled) && !await PadMenu.ConfirmAsync(_host, next ? "Turn it on?" : "Turn it off?",
            $"{entry.DisplayName}\n{Warning(entry)}\nRestore points can undo it.", next ? "Turn on" : "Turn off")) return;
        var (bank, index) = (entry.Bank, entry.Index);
        if (await Write(s => EventFlagService.SetFlag(s, bank, index, next)))
            Update(entry with { Value = next ? 1 : 0 });
    }

    private async Task EditWorkAsync(EventEntry entry)
    {
        const string Custom = "Enter a number…";
        var presets = entry.Presets.Where(p => p.Value >= entry.Min && p.Value <= entry.Max).ToList();
        long value;
        if (presets.Count != 0)
        {
            var options = presets.Select(p => new PadOption($"{p.Value}: {p.Name}",
                    Accent: p.Value == entry.Value ? UiTokens.Green : null))
                .Append(new PadOption(Custom)).ToArray();
            var choice = await PadMenu.ShowAsync(_host, entry.DisplayName,
                $"{entry.Reference} · now {entry.Value}{(entry.ValueName is { } n ? $" ({n})" : "")}", options);
            if (choice is null) return;
            if (choice != Custom)
            {
                value = presets[Array.FindIndex(options, o => o.Label == choice)].Value;
                await ConfirmWorkAsync(entry, value);
                return;
            }
        }
        var text = await TextPopup.ShowLineAsync(_host, entry.DisplayName,
            entry.Numbered ? $"Value #{entry.Id}: {entry.Min} to {entry.Max}" : $"It holds {entry.Range}.", entry.Value.ToString(CultureInfo.InvariantCulture));
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            || value < entry.Min || value > entry.Max)
        {
            await EditorMenu.ShowAsync(_host, "Out of range", $"{(entry.Numbered ? $"Value #{entry.Id}" : "It")} holds {entry.Range}.", "OK");
            return;
        }
        await ConfirmWorkAsync(entry, value);
    }

    private async Task ConfirmWorkAsync(EventEntry entry, long value)
    {
        if (value == entry.Value) return;
        var confirmed = await PadMenu.ConfirmAsync(_host, "Change this value?",
            $"{entry.DisplayName}\n{entry.Reference} · {entry.Value} → {value}\n{Warning(entry)}\nRestore points can undo it.", "Write");
        if (!confirmed) return;
        var index = entry.Index;
        if (await Write(s => EventFlagService.SetWork(s, index, value)))
            Update(entry with { Value = value });
    }

    private Task<bool> Write(Func<ISaveEngineSession, GenerationOutcome> operation) =>
        _viewModel.RunMutationAsync(operation, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.EditWorld);

    private void Update(EventEntry entry)
    {
        Changed = true;
        var i = Source.FindIndex(e => e.Bank == entry.Bank && e.Index == entry.Index);
        if (i >= 0) Source[i] = entry;
        _shown = [.. _shown.Select(e => e.Bank == entry.Bank && e.Index == entry.Index ? entry : e)];
    }

    private static string Warning(EventEntry entry) => entry.Risky ? "The story depends on it: a wrong change can lock the game."
        : entry.Labeled ? "" : "Nobody knows what this one does.";
}
