using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The sides of a game's card. The first one is what it opens on.</summary>
internal enum GameCardFace { Main, Points, Saves, WhichGame, Look, Name, Actions, Ask, Changed, Details }

/// <summary>How a card was left: the save to open in the boxes, if any, and the file it last showed.</summary>
internal sealed record GameCardEnd(DetectedSave? Open, string LastSeen);

/// <summary>
/// A save file's card: who plays it, its restore points, the other saves of its game, and what the
/// player says of it. The game's picture fills a curved window, and the window is a shutter: what
/// there are several of are blades packed on its rim, which spread over the screen when they are looked at.
/// </summary>
internal sealed partial class GameCard : DialScreen<GameCardEnd>
{
    /// <summary>Where the card is, and whose: going back finds the save it was on.</summary>
    private sealed record Place(GameCardFace Face, string Id);

    private readonly GameCardModel _model;
    private readonly Func<IReadOnlyList<DetectedSave>> _doors;
    private readonly List<Place> _path = [];
    private DetectedSave _save;
    private int _door;

    private RestoreShelfEntry? _shelf;
    private GameReading? _reading;
    private bool _unread;
    private IReadOnlyList<SaveLibraryGroup> _ofGame = [];
    private CancellationTokenSource _looking = new();
    private bool _pointsFirst;
    // Goes up with everything shown but the cursor: what is painted once is painted again.
    private int _news;

    private GameCardFace Face => _path[^1].Face;

    /// <summary>Shows a save's card and says how it was left.</summary>
    /// <param name="doors">The games L and R go to, asked again after every change.</param>
    /// <param name="points">Opens on its restore points, when it has any.</param>
    public static async Task<GameCardEnd> ShowAsync(Grid host, ISpriteService sprites, GameCardModel model, string documentId,
        Func<IReadOnlyList<DetectedSave>> doors, bool points = false)
    {
        ArgumentNullException.ThrowIfNull(doors);
        if (model.Find(documentId) is not { } save) return new GameCardEnd(null, documentId);
        await model.LoadAsync();
        var card = new GameCard(host, sprites, model, save, doors) { _pointsFirst = points };
        card.Open();
        card.Turn(save);
        return await card.Completion ?? new GameCardEnd(null, card._save.DocumentId);
    }

    private GameCard(Grid host, ISpriteService sprites, GameCardModel model, DetectedSave save, Func<IReadOnlyList<DetectedSave>> doors) : base(host, sprites)
    {
        (_model, _save, _doors) = (model, save, doors);
        _path.Add(new Place(GameCardFace.Main, save.DocumentId));
        _door = DoorOf(save);
        LowerMoves = true;
        model.Library.ActionReported += Reported;
        model.Picker.PropertyChanged += Scanned;
    }

    protected override void Closing()
    {
        LeaveLook();
        _looking.Cancel();
        CloseName();
        _model.Library.ActionReported -= Reported;
        _model.Picker.PropertyChanged -= Scanned;
    }

    private void Reported(string said) => Tell(said);

    /// <summary>A scan ran under the card (a copy was written): its save is found again among the new ones.</summary>
    private async void Scanned(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(SavePickerViewModel.IsBusy) || _model.Picker.IsBusy || Closed) return;
        try
        {
            await _model.LoadAsync();
            Follow();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("card", "The saves could not be listed again", error);
            if (!Closed) Tell(ErrorText.Plain(error), NoticeTone.Problem);
        }
    }

    // ── What it shows ──────────────────────────────────────────────────────

    /// <summary>Another save's card.</summary>
    private void Turn(DetectedSave save)
    {
        _looking.Cancel();
        _looking = new CancellationTokenSource();
        _save = save;
        (_shelf, _reading, _unread) = (null, _model.Known(save), false);
        _ofGame = _model.OfGame(save);
        Forget();
        if (Face == GameCardFace.Actions) { Gather(); ReadJournal(); }
        News();
        _ = LookAsync(_looking.Token);
    }

    /// <summary>Its restore points first, which are only listed; then what the file holds.</summary>
    private async Task LookAsync(CancellationToken cancellation)
    {
        try
        {
            var save = _save;
            var shelf = await _model.PointsOfAsync(save);
            cancellation.ThrowIfCancellationRequested();
            var grown = _shelf is null && shelf.Points.Count > 0;
            _shelf = shelf;
            if (grown && _pointsFirst)
            {
                OpenPoints();
                // They are the first side then: leaving them leaves the card.
                _path.RemoveAt(0);
            }
            else if (grown) Play("pile", 0.32f);
            _pointsFirst = false;
            News();
            // Going through the games quickly reads none of those passed.
            await Task.Delay(120, cancellation);
            var reading = await _model.ReadAsync(save, shelf.Points, soon => { if (!cancellation.IsCancellationRequested) { _reading = soon; News(); } }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            (_reading, _unread) = (reading ?? _reading, reading is null);
            Follow();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("card", $"The restore points could not be listed: {error.Message}");
            _shelf ??= new RestoreShelfEntry(_save, _save.EngineHint, []);
            _unread = true;
            News();
        }
    }

    /// <summary>What the player or a scan said of the save is taken in; the list of saves is made again when it says otherwise.</summary>
    private void Follow()
    {
        if (Closed) return;
        TakeIn();
        if (_model.Library.RowOf(_save.DocumentId) is { } row && row.Entry.Save != _save) _ = ListAgainAsync();
    }

    private async Task ListAgainAsync()
    {
        try { await _model.LoadAsync(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("card", $"The saves could not be listed again: {error.Message}");
            return;
        }
        if (!Closed) TakeIn();
    }

    private void TakeIn()
    {
        // A save no scan finds any more stays as it was known.
        _save = _model.Find(_save.DocumentId) ?? _save;
        if (_model.OfGame(_save) is { Count: > 0 } saves) _ofGame = saves;
        _blades = [.. _blades.Select(blade => _model.Find(blade.DocumentId) ?? blade)];
        if (_doors().Any(IsHere)) _door = DoorOf(_save);
        if (Face == GameCardFace.Actions) Gather();
        News();
    }

    /// <summary>Something shown changed: all of it is painted again.</summary>
    private void News()
    {
        _news++;
        Redraw();
    }

    /// <summary>The picture of the game's own that a save shows, or the player's.</summary>
    private CardGame Game => CardGame.Of(_save);

    private static string TitleOf(DetectedSave save) => new SaveCard(save).ShelfTitle;
    private static SKColor PlasticOf(DetectedSave save) => SaveColors.For(save.Identity?.ColorKey, save.Generation).ToSKColor();
    private bool IsHack(DetectedSave save) => _model.GuessOf(save) is { } guess && SaveIdentityRules.IsHack(guess, save.Identity?.GameChoiceId);

    /// <summary>How many other saves share its cartridge on Home: the player's word is for this one only.</summary>
    private int Sharing => _model.Picker.Groups.FirstOrDefault(card => card.Saves.Any(save => save.DocumentId == _save.DocumentId))?.Saves.Count - 1 ?? 0;

    private (string Who, string More, bool Bad)? OnlyThis => Sharing switch
    {
        <= 0 => null,
        1 => ("Only this save", "the other one stays as it is", false),
        var n => ("Only this save", $"the other {n} stay as they are", false),
    };

    // ── The games next door ────────────────────────────────────────────────

    private bool IsHere(DetectedSave door) => door.DocumentId == _save.DocumentId
        || _model.Picker.Groups.Any(card => card.Saves[0].DocumentId == door.DocumentId && card.Saves.Any(save => save.DocumentId == _save.DocumentId));

    private int DoorOf(DetectedSave save)
    {
        var doors = _doors();
        for (var i = 0; i < doors.Count; i++) if (doors[i].DocumentId == save.DocumentId) return i;
        for (var i = 0; i < doors.Count; i++) if (IsHere(doors[i])) return i;
        return Math.Clamp(_door, 0, Math.Max(0, doors.Count - 1));
    }

    /// <summary>The games before and after this one; none when it is alone.</summary>
    private (DetectedSave Before, DetectedSave After)? Doors()
    {
        var doors = _doors();
        if (doors.Count == 0) return null;
        var here = _door < doors.Count && IsHere(doors[_door]);
        if (here && doors.Count == 1) return null;
        // Hidden while its card is open, it leaves a gap: what stood after it is where it was.
        return (doors[(_door - 1 + doors.Count) % doors.Count], doors[here ? (_door + 1) % doors.Count : _door % doors.Count]);
    }

    private void Door(int by)
    {
        if (Doors() is not { } next) return;
        LeaveLook();
        var save = by < 0 ? next.Before : next.After;
        _door = DoorAt(save);
        // The next game's card is one of its own: what was open under this one is this one's.
        var face = Face;
        _path.Clear();
        _path.Add(new Place(GameCardFace.Main, save.DocumentId));
        if (face == GameCardFace.Actions) _path.Add(new Place(face, save.DocumentId));
        _ofBlade = false;
        (_turned, _by) = (_save, by);
        Play("turn", 0.3f);
        Turn(save);
    }

    private int DoorAt(DetectedSave save)
    {
        var doors = _doors();
        for (var i = 0; i < doors.Count; i++) if (doors[i].DocumentId == save.DocumentId) return i;
        return 0;
    }

    // ── From a side to another ─────────────────────────────────────────────

    /// <summary>The sides whose blades take the whole screen; the others keep the window and change its plates.</summary>
    private static bool IsWide(GameCardFace face) => face is GameCardFace.Points or GameCardFace.Saves or GameCardFace.WhichGame or GameCardFace.Look;

    private GameCardFace _left = GameCardFace.Main;

    private void Go(GameCardFace face)
    {
        _left = Face;
        _path.Add(new Place(face, _save.DocumentId));
        MenuSounds.Play(MenuSound.Open);
        Moved();
    }

    private void Back()
    {
        LeaveLook();
        CloseName();
        if (_path.Count == 1) { Leave(new GameCardEnd(null, _save.DocumentId)); return; }
        _left = Face;
        _path.RemoveAt(_path.Count - 1);
        MenuSounds.Closed(this);
        if (_path[^1].Id != _save.DocumentId && _model.Find(_path[^1].Id) is { } before) Turn(before);
        Moved();
    }

    /// <summary>To the first side at once, whatever was open.</summary>
    private void Home()
    {
        _left = Face;
        if (_path.Count > 1) MenuSounds.Closed(this);
        _path.RemoveRange(1, _path.Count - 1);
        _path[0] = new Place(GameCardFace.Main, _save.DocumentId);
        Moved();
    }

    private void Moved()
    {
        foreach (var name in new[] { "spread", "gather", "swap", "blade" }) Skip(name);
        if (IsWide(Face) && !IsWide(_left)) Play("spread", 0.72f);
        else if (!IsWide(Face) && IsWide(_left)) Play("gather", 0.4f);
        else Play("swap", 0.34f);
        Redraw();
    }

    /// <summary>How far the blades have spread: 0 on the rim, 1 over the screen; and how far the open one's plates have risen.</summary>
    private (float Slide, float Spread, float Rise) Going()
    {
        // Eighteen steps, as the shutter was drawn: the plates leave, the blades follow, the open one fills last.
        var j = Playing("spread") ? At("spread") * 18 : Playing("gather") ? (1 - At("gather")) * 18 : IsWide(Face) ? 18 : 0;
        // The plates of the look come where those of the card stood: as soon as these are gone.
        var (from, over) = (IsWide(Face) ? Face : _left) == GameCardFace.Look ? (7, 8) : (12, 6);
        return (j, DialShapes.Settle((j - 2) / 10.5f), DialShapes.Settle((j - from) / over));
    }

    // ── Painting ───────────────────────────────────────────────────────────

    protected override void Paint(ChipArt a)
    {
        var (step, spread, rise) = Going();
        var wide = IsWide(Face) ? Face : _left;
        if (step >= 18) { PaintWide(a, wide, 1, 1); return; }
        if (step <= 0) { PaintRim(a); return; }
        // Between the two: the blades are on their way and the rim's plates slide off, one after the other.
        PaintWide(a, wide, spread, rise);
        var plates = IsWide(Face) ? _left : Face;
        PaintPlates(a, plates, i => 420 * Squared((step - .5f * MathF.Abs(i - RowOf(plates))) / 6) + Extra(a) * (step > 1 ? Squared(step / 6) : 0));
    }

    private static float Extra(ChipArt a) => MathF.Max(0, a.Page.Extra);
    private static float Squared(float t) { t = Math.Clamp(t, 0, 1); return t * t; }

    private void PaintWide(ChipArt a, GameCardFace face, float spread, float rise)
    {
        switch (face)
        {
            case GameCardFace.Points: PaintPoints(a, spread, rise); break;
            case GameCardFace.Saves: PaintSaves(a, spread, rise); break;
            case GameCardFace.WhichGame: PaintWhich(a, spread, rise); break;
            default: PaintLook(a, spread, rise); break;
        }
    }

    protected override IReadOnlyList<(string Key, string Text)> Keys => Face switch
    {
        GameCardFace.Points => PointKeys(),
        GameCardFace.Saves => SaveKeys(),
        GameCardFace.WhichGame => [("A", "This one"), ("B", "Back")],
        GameCardFace.Look => LookKeys(),
        GameCardFace.Name => NameKeys(),
        GameCardFace.Changed when _journal is { Facts.Count: > FactsShown } => [("▲▼", "Scroll"), ("B", "Back")],
        GameCardFace.Changed or GameCardFace.Details => [("B", "Back")],
        GameCardFace.Ask => [("A", "Choose"), ("B", "Back")],
        GameCardFace.Actions => Doors() is null ? [("A", "Choose"), ("B", "Back")] : [("A", "Choose"), ("LR", "Game"), ("B", "Back")],
        _ => MainKeys(),
    };

    protected override (string Who, string More, bool Bad) Told => Face switch
    {
        GameCardFace.Points => PointsTold(),
        GameCardFace.Saves => SavesTold(),
        GameCardFace.WhichGame => WhichTold(),
        GameCardFace.Look => OnlyThis ?? ("On the left", "as it will stand on Home", false),
        GameCardFace.Name => OnlyThis ?? ("Empty", $"gives {OwnName} back", false),
        GameCardFace.Ask => (Plain(_save.Identity?.GameLabel ?? _save.GameLabel), _save.Identity?.GameChoiceId is null ? "read from the save" : "set by you", false),
        GameCardFace.Actions when _action < _actions.Count && _actions[_action].Told is { } told => (told.Who, told.More, false),
        _ => MainTold(),
    };

    // The letters of a name are the keyboard's: moving among them makes no tick.
    protected override object CursorState => (Face, _row, _action, _answer, _fact, _lookRow, _color, _nameRow, _point, _sift, _blade, _choice);

    protected override void Press(PadButton button)
    {
        _padded = true;
        // A key pressed on the way to a side acts on that side: it is there already.
        switch (Face)
        {
            case GameCardFace.Points: PressPoints(button); break;
            case GameCardFace.Saves: PressSaves(button); break;
            case GameCardFace.WhichGame: PressWhich(button); break;
            case GameCardFace.Look: PressLook(button); break;
            case GameCardFace.Name: PressName(button); break;
            case GameCardFace.Actions: PressActions(button); break;
            case GameCardFace.Ask: PressAsk(button); break;
            case GameCardFace.Changed: PressChanged(button); break;
            case GameCardFace.Details: if (button == PadButton.B) Back(); break;
            default: PressMain(button); break;
        }
    }

    /// <summary>A game's name without "Pokémon", as the cartridges' titles are.</summary>
    private static string Plain(string label)
    {
        label = label.Normalize(System.Text.NormalizationForm.FormC);
        return label.StartsWith("Pokémon ", StringComparison.Ordinal) ? label["Pokémon ".Length..] : label;
    }
}
