using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The Pokémon editor of the save page: the disc turns between ten pages (L and R), the cursor walks
/// the open page's cells and what can be done at the right. Everything is changed on the open save in
/// memory, so every game's own engine answers; nothing is written until Save, once, with a restore
/// point, and leaving without it puts the save back as it was read.
/// </summary>
internal sealed partial class DialEditor : DialWindow
{
    private readonly BoxBrowserViewModel _viewModel;
    private readonly ISaveSessionService _sessions;
    private readonly ISpriteService _sprites;
    private readonly IGameDataService _data;
    private readonly ILegalizerService? _legalizer;
    private readonly IMonSummaryService? _summaries;
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private readonly string? _game;
    private readonly int _box, _slot;
    private EntityDetail _detail;
    private MonSummary? _read;
    private (int, int)? _power;
    private int _run;
    private bool _dirty, _dirtyBefore, _pending;
    // Changed more than this slot: a hatched egg is written in the Pokédex too.
    private bool _wide;

    /// <summary>The open save's own session: undoing opens a new one on the same save.</summary>
    private ISaveEngineSession Session => _sessions.CurrentSession ?? throw new InvalidOperationException("The save was closed.");

    public DialEditor(Grid host, BoxBrowserViewModel viewModel, ISaveSessionService sessions, ISpriteService sprites, string? game, int box, int slot, string? at = null) : base(host, sprites)
    {
        var services = IPlatformApplication.Current!.Services;
        (_viewModel, _sessions, _sprites, _game, _box, _slot) = (viewModel, sessions, sprites, game, box, slot);
        _data = services.GetRequiredService<IGameDataService>();
        _legalizer = services.GetService<ILegalizerService>();
        _summaries = services.GetService<IMonSummaryService>();
        _second = services.GetService<SecondScreenState>();
        _detail = Session.ReadEntity(box, slot);
        _cursor = at ?? "level";
        Open();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Compare);
        CheckLegality(0);
    }

    /// <summary>Runs what a cell does, as A on it: the page opens straight on the name when the name was touched.</summary>
    public void Press(string key)
    {
        Aim(key);
        Activate();
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => SaveDial.EditPages;

    protected override void Lay()
    {
        (_power, _asked) = (null, "");
        Do("Save", "art_legal", SaveAsync, "+", off: !_dirty);
        switch (_page)
        {
            case 1: Stats(); break;
            case 2: Moves(); break;
            case 3: Met(); break;
            case 4: Potential(); break;
            case 5: Awards(); break;
            case 6: Form(); break;
            case 7: Trainers(); break;
            case 8: Looks(); break;
            case 9: Egg(); break;
            default: Info(); break;
        }
        if (!ByTouch) return;
        LayTouch();
        PickerMenu.About = new(_detail.Look, _detail.Types ?? []);
    }

    protected override EditScene Dress(EditScene s)
    {
        var d = _detail;
        var egg = _read?.IsEgg ?? false;
        return s with
        {
            Look = d.Look, IsEgg = egg, Name = egg ? "Egg" : NameOf(d), Types = d.Types ?? [],
            Legal = _read?.Legal, Pending = _pending && Session.SupportsLegalityAnalysis, Game = _game, Power = _power,
        };
    }

    protected override bool TouchTakes => true;

    protected override bool KeysTwice => true;

    protected override (string Told, string More) Resting => (NameOf(_detail), _dirty ? "not saved yet" : "");

    protected override IEnumerable<(string, string)> LastKeys => _dirty ? [("LR", "Page"), ("+", "Save"), ("B", "Cancel")] : [("LR", "Page"), ("B", "Close")];

    private static string NameOf(EntityDetail d) => string.IsNullOrWhiteSpace(d.Nickname) ? d.SpeciesName : d.Nickname;

    private static string Named(IReadOnlyList<string> names, int id) => (uint)id < (uint)names.Count && names[id].Length > 0 ? names[id] : $"#{id}";

    private IReadOnlyList<string> ItemNames => Session.GetHeldItemNames() is { Count: > 0 } names ? names : _data.ItemNames;

    protected override void OnHit(DialHit hit)
    {
        if (hit.Kind == "legal") Run(async () => Edited(await LegalityReportEditor.ShowAsync(_host, Session, _box, _slot)));
    }

    // ── Running a command ──────────────────────────────────────────────────

    private void Edited(bool changed = true)
    {
        _dirty |= changed;
        // Another change since the last number was turned: that one can't be put back alone any more.
        if (changed && _putBack is null) _last = null;
    }

    // A number put back leaves nothing to save that was not there before.
    protected override void Turning()
    {
        _dirtyBefore = _dirty;
        if (ByTouch) Began(_cursor);
    }

    protected override void TurnedBack() => _dirty = _dirtyBefore;

    private void Apply(EntityEdit edit)
    {
        Session.ApplyEdit(_box, _slot, edit);
        Edited();
    }

    protected override Task FailedAsync(Exception error)
    {
        // Refused before anything was changed: say why and stay.
        if (error is PKForge.Engine.NameNotStorableException) return PadMenu.ShowAsync(_host, "Name not changed", error.Message, "OK");
        if (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            AppLog.Warn("editor", $"Editor refused a change: {error.Message}");
            return EditorMenu.ShowAsync(_host, "Not changed", $"This change can't be made. {ErrorText.Plain(error)}", "OK");
        }
        AppLog.Error("editor", "An edit failed", error);
        return EditorMenu.ShowAsync(_host, "Not changed", ErrorText.Plain(error), "OK");
    }

    protected override void Refresh()
    {
        if (_sessions.CurrentSession is null) { Close(false); return; }
        _detail = Session.ReadEntity(_box, _slot);
        CheckLegality(_putBack is null ? 0 : 250);
    }

    /// <summary>The verdict is heavy: it is read off the main thread, and only the latest one counts. It brings the lower screen up to date too.</summary>
    private async void CheckLegality(int wait)
    {
        if (_summaries is not { } summaries) return;
        var run = ++_run;
        var session = Session;
        _pending = true;
        try
        {
            if (wait > 0) await Task.Delay(wait);
            if (run != _run || _closed) return;
            var read = await Task.Run(() => summaries.Build(session, _box, _slot, analyzeLegality: session.SupportsLegalityAnalysis));
            if (run != _run || _closed) return;
            (_read, _pending) = (read, false);
            if (_second is not null) _second.Compared = new InspectorContent(read, false, _dirty ? "Not saved yet" : null);
            Build();
        }
        catch (Exception error)
        {
            _pending = false;
            AppLog.Warn("editor", $"Legality not checked: {error.Message}");
        }
    }

    // ── Saving and leaving ─────────────────────────────────────────────────

    private async Task SaveAsync()
    {
        if (!KeepLevel()) return;
        if (!_dirty) { Close(false); return; }
        var written = await _viewModel.RunMutationAsync(_ => new GenerationOutcome(true, "Saved."), _slot, changeDescription: $"Edit {NameOf(_detail)} ({BoxBrowserViewModel.SlotLabel(_box, _slot)})",
            scope: _wide ? null : WriteScope.Only(new SlotRef(_box, _slot)));
        if (written) { _dirty = false; Close(true); return; }
        // Not written: the save is back as it was read, and so is this page.
        _dirty = false;
        await EditorMenu.ShowAsync(_host, "Not saved", _viewModel.Status, "OK");
        // Read again because the game wrote it, the save may hold nobody here any more.
        if (_sessions.CurrentSession?.ReadEntity(_box, _slot).IsEmpty == true) Close(false);
    }

    private async Task UndoAsync()
    {
        if (!_dirty || !await PadMenu.ConfirmAsync(_host, "Undo every change?", "It goes back to how it is in the save.", "Undo")) return;
        _viewModel.DropUnsavedEdits(_box, _slot);
        (_dirty, _level) = (false, null);
    }

    /// <summary>Asks about what is not saved. True when the editor closed.</summary>
    public override async Task<bool> LeaveAsync()
    {
        if (_closed) return true;
        if (_busy) return false;
        if (StepBack()) return false;
        if (!_dirty) { Close(false); return true; }
        _busy = true;
        string? choice;
        try
        {
            choice = await PadMenu.ShowAsync(_host, "Save your changes?", NameOf(_detail), "Save", "Don't save", "Keep editing");
            if (choice == "Save") await SaveAsync();
            else if (choice == "Don't save")
            {
                _viewModel.DropUnsavedEdits(_box, _slot);
                _dirty = false;
                Close(false);
            }
        }
        finally { _busy = false; }
        if (_closed) return true;
        _detail = Session.ReadEntity(_box, _slot);
        Build();
        return false;
    }

    protected override void Closing()
    {
        _run++;
        PickerMenu.About = null;
        foreach (var list in _lists.Values) list.Free();
        _claim?.Release();
        if (_second is not null) _second.Compared = null;
    }
}
