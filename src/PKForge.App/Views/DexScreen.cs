using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// What every Pokédex page shares (<see cref="DexChip"/> draws them): one grid over the page, a
/// cursor that walks it, the list a leg grows into, "How to get" in the grid's place, and the
/// family on the lower screen.
/// </summary>
public abstract partial class DexScreen : IPadPagingHandler
{
    private protected static readonly string[] Romans = ["All", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"];
    private protected static readonly string[] Regions = ["All", "Kanto", "Johto", "Hoenn", "Sinnoh", "Unova", "Kalos", "Alola", "Galar", "Paldea"];

    private protected readonly Grid Host;
    private protected readonly GamepadRouter? Router;
    private protected readonly BoxBrowserViewModel ViewModel;
    private protected readonly ISaveEngineSession? Session;
    private protected readonly IGameDataService Data;
    private protected readonly ISpriteService Sprites;
    private readonly Grid _overlay;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FrameInvalidator _frame;
    private readonly DexChip _chip;
    private readonly DexHunter _hunter;
    private readonly DexLower _lower;
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private IReadOnlyList<DexChoice>? _choices;
    private int _choice;
    private readonly FingerTracker _finger = new();
    private readonly RowTouchScroller _grid, _games, _ways;
    private bool _onMap;
    // Where a finger moved the grid away from the cursor: nothing pulls it back until one of these changes.
    private (int Cursor, int First, int Last)? _loose;
    private int _criedFor = -1;
    private long _crySince;
    private int _cryFor = -1;
    private IDispatcherTimer? _motion;

    /// <summary>False until there is something to walk: keys wait.</summary>
    private protected bool Loaded;
    private protected bool Busy;
    private protected int Cursor;
    private int _row;

    private protected DexScreen(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession? session, IGameDataService data, ISpriteService sprites)
    {
        (Host, ViewModel, Session, Data, Sprites) = (host, viewModel, session, data, sprites);
        var services = IPlatformApplication.Current?.Services;
        Router = services?.GetService<GamepadRouter>();
        _frame = new FrameInvalidator(_canvas);
        _chip = new DexChip(sprites, _frame.Request);
        _hunter = new DexHunter(host, viewModel, session, (species, form) => NameOf(species, form), Repaint);
        _lower = new DexLower(sprites, SpeciesName, GoToSpecies);
        _second = services?.GetService<SecondScreenState>();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.LivingDex);
        _before = _second?.DexLower;
        if (_second is not null) _second.DexLower = _lower;
        _canvas.PaintSurface += PaintGuard.Wrap(GetType().Name + ".Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap($"{GetType().Name}.OnTouch", OnTouch);
        // The rows' pitches: the grid's own, a game's and a way's.
        float Art(float units) => _chip.RowPitch(7) / 30 * units;
        _grid = new RowTouchScroller(host.Dispatcher, () => _row - Range.First / Columns, row => Scroll(Range.First / Columns + row),
            () => (Range.Last / Columns) - Range.First / Columns - Rows + 1, () => _chip.RowPitch(Rows), _ => Loaded && !_hunter.Open && _choices is null, FingerTracker.Slop());
        _games = new RowTouchScroller(host.Dispatcher, () => Hunt.Game, row => HuntTo("hunt", row), () => Hunt.Games.Count - 1, () => Art(26), at => Hunts(at, "hunt"), FingerTracker.Slop());
        _ways = new RowTouchScroller(host.Dispatcher, () => Hunt.Way, row => HuntTo("way", row), () => Hunt.Ways.Count - 1, () => Art(44), at => Hunts(at, "way"), FingerTracker.Slop());
        _overlay = new Grid { Children = { _canvas } };
        host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(host);
        TouchMode.Changed += OnStyleChanged;
    }

    /// <summary>The lower page of the Pokédex this one was opened from; it comes back with it.</summary>
    private readonly ILowerPage? _before;

    private protected void TearDown()
    {
        TouchMode.Changed -= OnStyleChanged;
        _motion?.Stop();
        StopLists();
        FreeTouch();
        if (_second is not null && ReferenceEquals(_second.DexLower, _lower)) _second.DexLower = _before;
        _claim?.Release();
        Router?.Remove(this);
        Host.Remove(_overlay);
    }

    // ── What a page says of itself ─────────────────────────────────────────

    /// <summary>The page, the shared parts aside (cursor, lists, "How to get").</summary>
    private protected abstract DexPageScene Compose();
    private protected abstract (int First, int Last) Range { get; }
    private protected virtual int Columns => 10;
    private protected virtual int Rows => 7;
    private protected abstract DexCell? At(int place);
    private protected virtual Func<int, bool>? Found => null;
    /// <summary>What stands under the cursor; null over nothing.</summary>
    private protected abstract (int Species, int Form)? Here { get; }
    /// <summary>True when the cursor's species stands for all its forms.</summary>
    private protected virtual bool AnyForm => true;
    private protected abstract string BackWord { get; }
    private protected abstract bool Has(int species);
    /// <summary>L and R.</summary>
    private protected abstract void Turn(int delta);
    private protected abstract void Tab(int index);
    /// <summary>The cursor walks off an end of the grid; true when the page went somewhere.</summary>
    private protected virtual bool Beyond(int direction, int column) => false;
    /// <summary>Every other key: A, B, X, Y, + and −.</summary>
    private protected abstract void Press(PadButton button);
    private protected abstract void Chosen(DexChoice choice);
    private protected abstract void GoToSpecies(int species);
    private protected virtual void Hall(int index) { }
    /// <summary>Something was caught: the counts are another.</summary>
    private protected abstract Task RecountAsync();
    private protected virtual void Moved() { }

    private protected string SpeciesName(int species) => (uint)species < (uint)Data.SpeciesNames.Count ? Data.SpeciesNames[species] : $"#{species}";

    private protected string NameOf(int species, int form)
    {
        var name = SpeciesName(species);
        var called = form > 0 ? LivingDexCatalogBuilder.FormName(species, form) : "";
        return called.Length == 0 ? name : $"{name} ({called})";
    }

    /// <summary>The games' own type numbers, from 0 (the habitats' count from 1).</summary>
    private protected static IReadOnlyList<int> TypesOf(int species, int form) =>
        [.. HabitatCatalog.TypesFor(species, form).Where(type => type > 0).Select(type => type - 1).Distinct()];

    private protected void Repaint()
    {
        _order = null;
        _frame.Request();
    }

    /// <summary>A picture from elsewhere arrived.</summary>
    private protected void PictureReady()
    {
        _chip.Redraw();
        if (TouchMode.On) Board.Arrived();
    }

    private protected Task<(string Game, int Ways)?> AtHomeAsync(int species, int form) => _hunter.AtHomeAsync(species, form);

    // ── Paint ──────────────────────────────────────────────────────────────

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        KeepInView();
        if (TouchMode.On) { PaintTouch(args.Surface.Canvas, args.Info); return; }
        var (first, last) = Range;
        var scene = Compose() with
        {
            At = At, First = first, Last = last, Row = _row, Cursor = Cursor, Columns = Columns, Rows = Rows, Found = Found,
            Choices = _choices, Choice = _choice,
        };
        if (_hunter.Open) scene = scene with { Hunt = _hunter.Scene(PictureReady), Keys = _hunter.Keys(BackWord), Left = _hunter.Left ?? scene.Left };
        else if (_choices is not null) scene = scene with { Keys = [("A", _choices[_choice].Id.StartsWith("mode:", StringComparison.Ordinal) ? "Open" : "Change"), ("B", "Close")] };
        _chip.Paint(args.Surface.Canvas, args.Info, scene, Cry());
    }

    // ── The cursor ─────────────────────────────────────────────────────────

    private void KeepInView()
    {
        var (first, last) = Range;
        Cursor = Math.Clamp(Cursor, first, Math.Max(first, last));
        if (_loose != (Cursor, first, last))
        {
            _loose = null;
            var row = Cursor / Columns;
            if (row < _row) _row = row;
            if (row >= _row + Rows) _row = row - Rows + 1;
        }
        _row = Math.Clamp(_row, first / Columns, Math.Max(first / Columns, last / Columns - Rows + 1));
    }

    private protected void Go(int place)
    {
        StopLists();
        (Cursor, _loose) = (place, null);
        KeepInView();
        Announce();
    }

    /// <summary>The cursor is on another Pokémon: the lower screen, the page and its cry follow.</summary>
    private protected void Announce()
    {
        Repaint();
        if (!Loaded) return;
        Moved();
        if (Here is not { } here) return;
        _lower.Show(here.Species, Has);
        var key = here.Species | here.Form << 16;
        if (key == _criedFor) return;
        _criedFor = key;
        IPlatformApplication.Current?.Services.GetService<CryService>()?.PlaySettled(here.Species, here.Form, Session?.Generation ?? 0);
    }

    private void Walk(int dx, int dy)
    {
        if (TouchMode.On && Ordered is { Count: > 0 } order) { WalkTouch(order, dx, dy); return; }
        var (first, last) = Range;
        var column = Cursor % Columns;
        if (Found is { } found)
        {
            // From one found to the next; up and down take the nearest of the closest row that has one.
            if (dx != 0)
            {
                for (var i = Cursor + dx; i >= first && i <= last; i += dx)
                    if (found(i)) { Go(i); return; }
                Router?.Still();
                return;
            }
            for (var row = Cursor / Columns + dy; row >= first / Columns && row <= last / Columns; row += dy)
            {
                var near = Enumerable.Range(row * Columns, Columns).Where(i => i >= first && i <= last && found(i)).OrderBy(i => Math.Abs(i % Columns - column)).ToList();
                if (near.Count > 0) { Go(near[0]); return; }
            }
            Router?.Still();
            return;
        }
        var to = Cursor + dx + dy * Columns;
        while (to >= first && to <= last && At(to) is null && dx != 0) to += dx;
        for (var row = to / Columns; dy != 0 && to >= first && row >= first / Columns && row <= last / Columns; row += dy)
        {
            // Over a hole in the row: its nearest Pokémon; over an empty row: the next one.
            var near = Enumerable.Range(row * Columns, Columns).Where(i => i >= first && i <= last && At(i) is not null).OrderBy(i => Math.Abs(i % Columns - column)).ToList();
            if (near.Count > 0) { Go(near[0]); return; }
        }
        if (dx != 0 && to >= first && to <= last) { Go(to); return; }
        if (!Beyond(dx + dy, dy != 0 ? column : -1)) Router?.Still();
    }

    private void NextMissing(int delta)
    {
        var (first, last) = Range;
        for (var i = Cursor + delta; i >= first && i <= last; i += delta)
        {
            if (At(i) is not { State: not DexState.Owned }) continue;
            Go(i);
            ShowHunt();
            return;
        }
        ViewModel.Status = "Nothing else is missing on this side.";
    }

    private protected void ShowHunt()
    {
        if (Here is { } here) _ = _hunter.ShowAsync(here.Species, here.Form, AnyForm);
    }

    private protected void ShowChoices(IReadOnlyList<DexChoice>? choices, int at = 0)
    {
        if (choices is null && _choices is { } left) MenuSounds.Closed(left);
        else if (choices is not null && _choices is null) MenuSounds.Play(MenuSound.Open);
        (_choices, _choice) = (choices, choices is null ? 0 : Math.Clamp(at, 0, choices.Count - 1));
        Repaint();
    }

    private protected bool Choosing => _choices is not null;

    // ── Keys and touch ─────────────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        if (!Loaded || Busy) { Router?.Still(); return true; }
        _byPad = true;
        StopLists();
        if (_hunter.Open)
        {
            if (button is PadButton.L or PadButton.R) { NextMissing(button == PadButton.L ? -1 : 1); return true; }
            var before = HuntCursor();
            _ = AfterHunt(_hunter.PressAsync(button));
            if (HuntCursor() == before) Router?.Still();
            return true;
        }
        if (_choices is { } choices)
        {
            switch (button)
            {
                case PadButton.Up: _choice = (_choice + choices.Count - 1) % choices.Count; Repaint(); break;
                case PadButton.Down: _choice = (_choice + 1) % choices.Count; Repaint(); break;
                case PadButton.A: Chosen(choices[_choice]); break;
                case PadButton.B or PadButton.X or PadButton.Start or PadButton.Select: ShowChoices(null); break;
                default: Router?.Still(); break;
            }
            return true;
        }
        if (button is PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down && !TouchMode.On && Regrip()) return true;
        switch (button)
        {
            case PadButton.Left: Walk(-1, 0); break;
            case PadButton.Right: Walk(1, 0); break;
            case PadButton.Up: Walk(0, -1); break;
            case PadButton.Down: Walk(0, 1); break;
            case PadButton.L: Turn(-1); break;
            case PadButton.R: Turn(1); break;
            case PadButton.R3: _ = CryAsync(); break;
            default: Press(button); break;
        }
        return true;
    }

    /// <summary>Where the cursor is in "How to get": the game, and the way once it is among them.</summary>
    private (int Game, int Way) HuntCursor()
    {
        var hunt = _hunter.Scene(PictureReady);
        return (hunt.Game, hunt.AtWays ? hunt.Way : -1);
    }

    private async Task AfterHunt(Task<bool> press)
    {
        Busy = true;
        try
        {
            if (!await press) return;
            _hunter.Forget();
            _hunter.Close();
            await RecountAsync();
        }
        catch (Exception error)
        {
            ViewModel.Status = $"Nothing was caught. {ErrorText.Plain(error)}";
        }
        finally { Busy = false; }
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (TouchMode.On) { args.Handled = true; _byPad = false; Board.Touch(args); return; }
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed is null && !_finger.Moving)
            _onMap = Loaded && !_hunter.Open && _choices is null && _chip.OnMap(args.Location, held: false) is not null;
        var result = _finger.Handle(_canvas, args);
        if (_onMap)
        {
            StopLists();
            if (_finger.Pressed is not null || _finger.Moving) FromMap(_finger.At);
            return;
        }
        // Each list hears the whole touch; one that was gliding stops, and that is no tap.
        var (grid, games, ways) = (_grid.Handle(args), _games.Handle(args), _ways.Handle(args));
        if (!Loaded || Busy) return;
        if (result is FingerResult.SwipeLeft or FingerResult.SwipeRight)
        {
            StopLists();
            if (_choices is null) OnPadButton(result == FingerResult.SwipeLeft ? PadButton.R : PadButton.L);
            return;
        }
        if (grid is not { } at || games is null || ways is null) return;
        if (_chip.HitAt(at) is { } hit) Tap(hit);
        else if (_choices is not null) ShowChoices(null);
    }

    private void StopLists() { _grid.Stop(); _games.Stop(); _ways.Stop(); }

    private DexHunt Hunt => _hunter.Scene(PictureReady);

    private bool Hunts(SKPoint at, string kind) => Loaded && !Busy && _hunter.Open && _chip.HitAt(at)?.Kind == kind;

    /// <summary>A finger runs through the games or the ways: the cursor goes along, and nothing is caught.</summary>
    private void HuntTo(string kind, int row)
    {
        if (Busy || !_hunter.Open || row == (kind == "way" ? Hunt.Way : Hunt.Game)) return;
        _ = _hunter.TapAsync(new ChipHit(kind, row, 0, 0, 0, 0));
    }

    /// <summary>The finger is on the map: the grid goes there.</summary>
    private void FromMap(SKPoint at)
    {
        if (_chip.OnMap(at, held: true) is not { } part) return;
        var (first, last) = Range;
        var rows = last / Columns - first / Columns + 1;
        Scroll(first / Columns + (int)(part * rows) - Rows / 2);
    }

    /// <summary>The grid moves under the finger; the cursor, and what the page says of it, stay on their Pokémon.</summary>
    private void Scroll(int row)
    {
        var (first, last) = Range;
        row = Math.Clamp(row, first / Columns, Math.Max(first / Columns, last / Columns - Rows + 1));
        if (row == _row) return;
        (_row, _loose) = (row, (Cursor, first, last));
        Repaint();
    }

    /// <summary>The pad after the finger: a cursor out of sight first comes back to the rows shown. False when it is among them.</summary>
    private bool Regrip()
    {
        var line = Cursor / Columns;
        if (line >= _row && line < _row + Rows) return false;
        line = Math.Clamp(line, _row, _row + Rows - 1);
        var near = Enumerable.Range(line * Columns, Columns).Where(i => i >= Range.First && i <= Range.Last && At(i) is not null).OrderBy(i => Math.Abs(i - line * Columns - Cursor % Columns)).ToList();
        if (near.Count == 0) return false;
        Go(near[0]);
        return true;
    }

    private void Tap(ChipHit hit)
    {
        if (hit.Kind.StartsWith("key:", StringComparison.Ordinal))
        {
            OnPadButton(hit.Kind[4..] switch
            {
                "LR" when hit.Index < 0 => PadButton.L,
                "A" => PadButton.A, "B" => PadButton.B, "X" => PadButton.X, "Y" => PadButton.Y, "+" => PadButton.Start, "-" => PadButton.Select,
                "◀" => PadButton.Left, "▶" => PadButton.Right, "L" => PadButton.L, _ => PadButton.R,
            });
            return;
        }
        if (_choices is { } choices)
        {
            if (hit.Kind == "choice") { _choice = hit.Index; Chosen(choices[hit.Index]); }
            else ShowChoices(null);
            return;
        }
        switch (hit.Kind)
        {
            case "hunt" or "way": _ = AfterHunt(_hunter.TapAsync(hit)); break;
            case "cell" when hit.Index == Cursor: Press(PadButton.A); break;
            case "cell": Go(hit.Index); break;
            case "tab": if (_hunter.Open) _hunter.Close(); Tab(hit.Index); break;
            case "section": Hall(hit.Index); break;
            case "cry": _ = CryAsync(); break;
        }
    }

    // ── The cry ────────────────────────────────────────────────────────────

    private float? Cry()
    {
        if (Here is not { } here || (here.Species | here.Form << 16) != _cryFor) return null;
        var at = (Environment.TickCount64 - _crySince) / 1000f;
        return at < Roar.Seconds ? at : null;
    }

    private async Task CryAsync()
    {
        if (Here is not { } here) return;
        var key = _criedFor = here.Species | here.Form << 16;
        var generation = Session?.Generation ?? 0;
        if (!CryButton.Shows(here.Species, here.Form, generation, false, false)) return;
        bool Still() => Here is { } now && (now.Species | now.Form << 16) == key;
        if (!await CryButton.PlayAsync(here.Species, here.Form, generation, false, false, notice => { if (Still()) ViewModel.Status = notice; })) return;
        if (!Still() || !MotionSetting.Any) return;
        (_cryFor, _crySince) = (key, Environment.TickCount64);
        if (_motion is null)
        {
            _motion = _canvas.Dispatcher.CreateTimer();
            _motion.Interval = TimeSpan.FromMilliseconds(1000 / Roar.PerSecond);
            _motion.Tick += (_, _) => { if (Cry() is null) _motion.Stop(); _canvas.InvalidateSurface(); };
        }
        _motion.Start();
    }
}
