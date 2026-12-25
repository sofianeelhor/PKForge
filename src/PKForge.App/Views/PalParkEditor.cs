using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The Gen 4 Pal Park: the six Pokémon a GBA migration leaves for the Catching Show stand on the
/// disc, and the box or the Bank they are picked from lies open beside it. A puts a copy in the
/// place the disc is turned to, converted like a real Gen 3 to 4 migration.
/// </summary>
internal sealed class PalParkEditor : SaveWindow
{
    private sealed record Source(string Name, int Box, bool Bank);
    private sealed record Choice(PalParkSource From, SpriteLook Look, string Name, bool Fits);

    private readonly IBankService? _bank;
    private readonly Func<int, DialWall?> _wall;
    private readonly List<Source> _sources = [];
    private readonly Dictionary<int, Choice?[]> _read = [];
    private int _source;
    private PalParkState _state;

    public static async Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel, Func<int, DialWall?> wall)
    {
        if (!PalParkService.IsSupported(session))
        {
            await PadMenu.ShowAsync(host, "Pal Park", "Only Diamond, Pearl, Platinum, HeartGold and SoulSilver have a Pal Park.", "OK");
            return;
        }
        await new PalParkEditor(host, sprites, session, viewModel, wall).Completion;
    }

    private PalParkEditor(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel, Func<int, DialWall?> wall)
        : base(host, sprites, session, viewModel, SaveAction.Duplicate)
    {
        _wall = wall;
        _bank = IPlatformApplication.Current?.Services.GetService<IBankService>();
        _state = PalParkService.GetState(session);
        if (viewModel.AllSlots.Any(s => s.Box == -1 && s.Species is not null)) _sources.Add(new("The party", -1, false));
        for (var box = 0; box < viewModel.BoxCount; box++) _sources.Add(new(NameOf(box), box, false));
        // Of the Bank, only the boxes with someone the Pal Park knows.
        foreach (var box in (_bank?.GetAll() ?? []).Where(e => e.Info.Species is > 0 and <= PalParkService.MaxSpecies).Select(e => e.Box).Distinct().Order())
            _sources.Add(new($"Bank {box + 1}", box, true));
        _source = Math.Max(0, _sources.FindIndex(s => !s.Bank && s.Box == viewModel.BoxIndex));
        _page = Math.Max(0, _state.Slots.ToList().FindIndex(s => !s.Occupied));
        Open();
    }

    private static string Species(int species) =>
        IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames is { } names && species < names.Count ? names[species] : $"#{species}";

    private string NameOf(int box)
    {
        try { return Session.GetBoxName(box) is { Length: > 0 } name ? name : $"BOX {box + 1}"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return $"BOX {box + 1}"; }
    }

    private Choice?[] Here
    {
        get
        {
            if (_read.TryGetValue(_source, out var known)) return known;
            var from = _sources[_source];
            Choice? Of(PalParkSource source, SpriteLook look, string name) => new(source, look, name, PalParkService.MayGoIn(Session, source, HaXMode.IsOn));
            var made = new Choice?[from.Bank ? 30 : from.Box < 0 ? 6 : 30];
            if (from.Bank)
            {
                foreach (var e in _bank!.GetAll().Where(e => e.Box == from.Box && e.Slot < made.Length && e.Info.Species > 0))
                    made[e.Slot] = Of(PalParkSource.FromBytes(_bank.GetData(e.Id), e.Info.Format), e.Info.Look, e.Info.Nickname);
            }
            else foreach (var s in ViewModel.AllSlots.Where(s => s.Box == from.Box && s.Slot < made.Length && s.Species is not null))
                made[s.Slot] = Of(PalParkSource.FromSave(s.Box, s.Slot), s.Look, s.Nickname is { Length: > 0 } called ? called : Species(s.Species!.Value));
            return _read[_source] = made;
        }
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [.. _state.Slots.Select(s => ($"Place {s.Index + 1}", ""))];

    private PalParkSlot Place => _state.Slots[_page];

    protected override void Lay()
    {
        Tabs("Pal Park", [.. _sources.Select(s => s.Name)], _source, i => (_source, _status) = (i, ""), turning: true);
        var here = Here;
        const int columns = 6;
        var rows = Math.Max(5, here.Length / columns);
        var (wide, tall) = ((Right - Left - 8) / columns, (Dial.BoxBottom - Dial.BoxTop - 6) / rows);
        for (var i = 0; i < here.Length; i++)
        {
            var (x, y) = (Left + 6 + i % columns * wide, Dial.BoxTop + 3 + i / columns * tall);
            var cell = new EditCell($"s{i}", EditKind.Slot, x, x + wide - 2, y, y + tall - 1);
            if (here[i] is not { } on) { Add(cell, new(null)); continue; }
            Add(cell with { Look = on.Look, Dark = !on.Fits }, new(ReadOnly ? null : () => PutInAsync(on), on.Name, on.Fits ? $"copied to place {_page + 1}." : "not from a GBA game.", Verb: "Put in"));
        }
        Do("Take it out", "px_delete", TakeOutAsync, "X", off: !Place.Occupied || Blocked(SaveAction.EditMon));
        Do("Fill from this box", "px_fill", FillAsync, "+", off: ReadOnly || !here.Any(c => c is { Fits: true }) || _state.Occupied == PalParkService.SlotCount);
        Do("Clear the lock", "px_unlink", ClearLockAsync, null, off: Blocked(SaveAction.EditTrainer) || (!_state.Lock.Armed && _state.Lock.TrainersRecorded == 0));
    }

    protected override EditScene Dress(EditScene scene)
    {
        var on = Place;
        var from = _sources[_source];
        return Said(scene with
        {
            Title = "Pal Park", Wall = from.Bank || from.Box < 0 ? null : _wall(from.Box),
            Faces = [.. _state.Slots.Select(s => s.Occupied ? ((SpriteLook, int)?)(LookOf(s), s.Level) : null)],
            Look = on.Occupied ? LookOf(on) : null, Emblem = "art_tree", Types = on.Occupied ? Session.GetSpeciesTypes(on.Species) : [],
            Legal = on.Occupied ? on.Legal : null,
            Name = on.Occupied ? on.Nickname : $"Place {_page + 1}",
            Note = on.Occupied ? "" : ReadOnly ? Refused : "Empty. Pick who goes in.",
            Facts = on.Occupied ? [("From", on.Origin), ("Level", $"{on.Level}")] : [("Lock", _state.Lock.Armed ? "One a day" : "None")],
        });
    }

    protected override bool ShowsWalls => true;

    private static SpriteLook LookOf(PalParkSlot slot) => new(slot.Species, slot.Form, slot.Shiny);

    protected override IEnumerable<(string, string)> LastKeys => [("LR", "Place"), ("B", "Close")];

    protected override void TurnPage(int page)
    {
        // The box stays open, and the cursor where it was.
        _page = (page + Pages.Count) % Pages.Count;
        _status = "";
        Build();
    }

    // ── What can be done ───────────────────────────────────────────────────

    private async Task<bool> SetAsync(Func<ISaveEngineSession, string> edit, SaveAction? action = null)
    {
        if (!await WriteAsync(edit, action)) return false;
        _state = PalParkService.GetState(Session);
        return true;
    }

    private async Task PutInAsync(Choice who)
    {
        var (index, hax) = (_page, HaXMode.IsOn);
        var preview = PalParkService.Preview(Session, who.From, hax);
        if (!preview.Allowed)
        {
            await PadMenu.ShowAsync(_host, "Can't go in", preview.Refusal, "OK");
            return;
        }
        List<string> told = [];
        if (Place.Occupied) told.Add($"{Place.Nickname} leaves place {index + 1}.");
        if (!preview.Legal) told.Add(preview.Verdict);
        told.AddRange(preview.Warnings);
        // Nothing to warn of: it goes straight in, X takes it out again.
        if (told.Count > 0 && !await PadMenu.ConfirmAsync(_host, $"Put {preview.SpeciesName} in?", string.Join("\n", told), "Put in")) return;
        if (!await SetAsync(s =>
        {
            var done = PalParkService.Put(s, index, who.From, hax);
            return done.Allowed ? $"{done.SpeciesName} waits in place {index + 1}." : throw new InvalidOperationException(done.Refusal);
        })) return;
        // The disc turns to the next free place, for the one after.
        for (var i = 1; i < PalParkService.SlotCount; i++)
            if (!_state.Slots[(index + i) % PalParkService.SlotCount].Occupied) { _page = (index + i) % PalParkService.SlotCount; break; }
    }

    private async Task TakeOutAsync()
    {
        var on = Place;
        if (!await SureAsync($"Take {on.Nickname} out?", "Take it out")) return;
        await SetAsync(s => { PalParkService.Clear(s, on.Index); return $"Place {on.Index + 1} is empty."; }, SaveAction.EditMon);
    }

    private async Task FillAsync()
    {
        var hax = HaXMode.IsOn;
        var who = Here.Where(c => c is { Fits: true }).Select(c => c!.From).ToList();
        var free = PalParkService.SlotCount - _state.Occupied;
        if (!await PadMenu.ConfirmAsync(_host, "Fill the Pal Park?", $"{Math.Min(free, who.Count)} of {_sources[_source].Name} copied in." + (hax ? " Those not from a GBA game won't be legal." : ""), "Fill")) return;
        await SetAsync(s =>
        {
            var (placed, skipped) = PalParkService.Fill(s, who, hax);
            return placed > 0 ? $"{placed} Pokémon put in." : skipped.Count > 0 ? skipped[0] : "Nobody could go in.";
        });
    }

    private async Task ClearLockAsync()
    {
        const string Lock = "Clear the lock", All = "Clear the history too";
        var choice = await PadMenu.ShowAsync(_host, "Transfer lock", "The game takes one migration a day from each GBA game.",
            new PadOption(Lock, IconPath: "link", Detail: "Another one can come today."),
            new PadOption(All, IconPath: "clear", Detail: $"{_state.Lock.TrainersRecorded} GBA trainers remembered."));
        if (choice is null) return;
        await SetAsync(s => PalParkService.ClearLock(s, choice == All) ? choice == All ? "Lock and history cleared." : "Lock cleared." : "There was nothing to clear.", SaveAction.EditTrainer);
    }
}
