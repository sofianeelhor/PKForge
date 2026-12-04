using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Domain.Strategy;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The shell the battle helper's screens share: a painted canvas over the grid background, a
/// footer of pad hints, the gamepad while open, and a close that hands control back. Same
/// pattern as <see cref="MonCompareScreen"/>.
/// </summary>
public abstract class BattleScreen : IPadHandler
{
    protected readonly Grid Host;
    protected readonly ISpriteService Sprites;
    protected readonly SKCanvasView Canvas = new() { EnableTouchEvents = true };
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Grid? _overlay;
    protected bool Busy;

    protected BattleScreen(Grid host, ISpriteService sprites)
    {
        Host = host;
        Sprites = sprites;
    }

    protected async Task RunAsync(params (string Button, string Label, PadButton Press)[] hints)
    {
        Canvas.PaintSurface += PaintGuard.Wrap(GetType().Name + ".OnPaint", (_, args) =>
        {
            args.Surface.Canvas.Clear(SKColors.Transparent);
            Paint(args.Surface.Canvas, args.Info);
        });
        Canvas.Touch += (_, args) =>
        {
            args.Handled = true;
            if (args.ActionType == SKTouchAction.Released && !Busy) Tap(args.Location);
        };
        var footer = DsChrome.Footer([.. hints.Select(h => (h.Button, h.Label, (Action?)(() => OnPadButton(h.Press))))]);
        var screen = new Grid
        {
            Padding = new Thickness(14, 12, 14, 0),
            RowSpacing = 10,
            RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Children = { Canvas, footer },
        };
        Grid.SetRow(footer, 1);
        _overlay = Kit.AttachOverlay(Host, new Grid { Children = { DsChrome.GridBackground(), screen } });
        var router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        router?.Push(this);
        try { await _closed.Task; }
        finally
        {
            router?.Remove(this);
            Host.Remove(_overlay);
        }
    }

    protected void Close() => _closed.TrySetResult();

    protected void Repaint() => MainThread.BeginInvokeOnMainThread(Canvas.InvalidateSurface);

    protected abstract void Paint(SKCanvas canvas, SKImageInfo info);

    protected abstract void Tap(SKPoint point);

    public abstract bool OnPadButton(PadButton button);

    /// <summary>A Pokémon's front sprite, or null while it loads (the canvas repaints when it arrives).</summary>
    protected SKImage? Sprite(SpriteLook look)
    {
        if (look.Species <= 0) return null;
        if (Sprites.GetSprite(look) is { } bitmap) return SpriteImages.Of(bitmap);
        Sprites.Warm(look, Repaint);
        return null;
    }

    protected static void PlateOf(SKCanvas c, SKRect r, int type) => TypePlates.Paint(c, r, type);

    protected static SKTypeface Face => BoxBrowserPage.PixelTypeface();
}

/// <summary>
/// Team check: the party or a box against every attacking type, with coverage, speed order,
/// common threats of the format and tips. L/R walk party and boxes, left/right turn the page,
/// up/down scroll it. Read-only, so Hardcore mode keeps it.
/// </summary>
public sealed class TeamCheckScreen : BattleScreen
{
    private readonly ISaveEngineSession _session;
    private readonly int _boxCount;
    private readonly string _stamp;
    private int _box;
    private int _tab;
    private float _scroll;
    private TeamReport? _report;
    private TeamCheckHits? _hits;

    public static Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int boxCount)
    {
        var screen = new TeamCheckScreen(host, sprites, session, box, boxCount);
        return screen.RunAsync(("LR", "Party / box", PadButton.R), ("◀▶", "Page", PadButton.Right), ("▲▼", "Scroll", PadButton.Down), ("B", "Close", PadButton.B));
    }

    private TeamCheckScreen(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int boxCount) : base(host, sprites)
    {
        _session = session;
        _boxCount = boxCount;
        _box = Math.Clamp(box, -1, boxCount - 1);
        var game = StrategyService.GameOf(session);
        var pack = StrategyData.Default;
        var format = game is null ? null : pack.Format(game.DefaultFormat);
        _stamp = format is null ? "Type chart of its game." : $"{format.Label} · Smogon usage, {pack.MonthLabel}";
        Load();
    }

    private void Load()
    {
        _report = StrategyService.CheckTeam(_session, _box);
        _scroll = 0;
        Canvas.InvalidateSurface();
    }

    protected override void Paint(SKCanvas canvas, SKImageInfo info)
    {
        if (_report is null) return;
        var scope = _box == -1 ? "PARTY" : $"BOX {_box + 1}";
        _hits = StrategyPaint.PaintTeamCheck(canvas, info, new TeamCheckScene(_report, scope, true, true, _tab, _scroll, Sprite,
            StrategyService.SpeciesName, PlateOf, _stamp), Face);
    }

    private void Walk(int direction)
    {
        // The party, then box 1, box 2... and around.
        var count = _boxCount + 1;
        _box = ((_box + 1 + direction) % count + count) % count - 1;
        Load();
    }

    private void Turn(int direction)
    {
        _tab = ((_tab + direction) % StrategyPaint.TeamTabs.Count + StrategyPaint.TeamTabs.Count) % StrategyPaint.TeamTabs.Count;
        _scroll = 0;
        Canvas.InvalidateSurface();
    }

    private void Scroll(int direction)
    {
        if (direction > 0 && _hits is { CanScrollDown: false }) return;
        _scroll = Math.Max(0, _scroll + direction * 160f);
        Canvas.InvalidateSurface();
    }

    protected override void Tap(SKPoint point)
    {
        if (_hits is not { } hits) return;
        if (hits.Previous.Contains(point)) { Walk(-1); return; }
        if (hits.Next.Contains(point)) { Walk(1); return; }
        for (var i = 0; i < hits.Tabs.Count; i++)
            if (hits.Tabs[i].Contains(point)) { _tab = i; _scroll = 0; Canvas.InvalidateSurface(); return; }
        if (hits.Panel.Contains(point)) Scroll(point.Y > hits.Panel.MidY ? 1 : -1);
    }

    public override bool OnPadButton(PadButton button)
    {
        switch (button)
        {
            case PadButton.L: Walk(-1); return true;
            case PadButton.R: Walk(1); return true;
            case PadButton.Left: Turn(-1); return true;
            case PadButton.Right: Turn(1); return true;
            case PadButton.Up: Scroll(-1); return true;
            case PadButton.Down: Scroll(1); return true;
            case PadButton.B: Close(); return true;
            default: return true;
        }
    }
}

/// <summary>
/// Speed tiers for one Pokémon: the format's common speeds as a ladder with this one in it.
/// A tap (or the cursor) picks a faster one; A applies the fewest Speed EVs (and a mint where
/// the game has them) that outspeed it, as one backed-up write. L/R switch the format.
/// </summary>
public sealed class SpeedTiersScreen : BattleScreen
{
    private readonly ISaveEngineSession _session;
    private readonly int _box, _slot;
    private readonly Func<OutspeedPlan, string, Task<bool>> _apply;
    private readonly bool _canEdit;
    private readonly IReadOnlyList<string> _formats;
    private int _format;
    private SpeedReport? _report;
    private List<(SpeedRung Rung, SpeedBenchmark? Benchmark)> _rungs = [];
    private int _cursor, _scroll;
    private OutspeedPlan? _plan;
    private string _status = "";
    private SpeedHits? _hits;
    private string _name = "";

    public static Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot, bool canEdit,
        Func<OutspeedPlan, string, Task<bool>> apply)
    {
        var screen = new SpeedTiersScreen(host, sprites, session, box, slot, canEdit, apply);
        return screen.RunAsync(("▲▼", "Pick", PadButton.Down), ("A", "Outspeed it", PadButton.A), ("LR", "Format", PadButton.R), ("B", "Close", PadButton.B));
    }

    private SpeedTiersScreen(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot, bool canEdit,
        Func<OutspeedPlan, string, Task<bool>> apply) : base(host, sprites)
    {
        _session = session;
        _box = box;
        _slot = slot;
        _canEdit = canEdit;
        _apply = apply;
        _formats = StrategyService.GameOf(session)?.Formats ?? [];
        Load(keepCursorOnSelf: true);
    }

    private void Load(bool keepCursorOnSelf)
    {
        _report = _formats.Count == 0 ? null : StrategyService.Speed(_session, _box, _slot, _formats[_format]);
        var detail = _session.ReadEntity(_box, _slot);
        _name = detail.Nickname is { Length: > 0 } nick ? nick : detail.SpeciesName;
        _rungs = [];
        if (_report is not null)
        {
            var self = new SpeedRung(Sprite(detail.Look), _name, SelfBasis(detail), _report.Speed, true);
            var placed = false;
            foreach (var b in _report.Benchmarks)
            {
                if (!placed && b.Speed <= _report.Speed) { _rungs.Add((self, null)); placed = true; }
                _rungs.Add((new SpeedRung(null, _report.Names.GetValueOrDefault(b.Mon, "?"), b.Basis, b.Speed, false), b));
            }
            if (!placed) _rungs.Add((self, null));
        }
        var selfIndex = _rungs.FindIndex(r => r.Rung.Self);
        if (keepCursorOnSelf) _cursor = Math.Max(0, selfIndex - 1);
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _rungs.Count - 1));
        _scroll = Math.Max(0, selfIndex - 4);
        Plan();
    }

    private static string SelfBasis(EntityDetail detail) =>
        detail.EVs.Count == 6 ? $"Its own: {detail.EVs[5]} Speed EVs, IV {detail.IVs[5]}" : "Its own spread";

    private void Plan()
    {
        _plan = null;
        if (_report is null || _cursor >= _rungs.Count || _rungs[_cursor].Benchmark is not { } target) { Canvas.InvalidateSurface(); return; }
        _plan = StrategyService.PlanOutspeed(_session, _box, _slot, _report.Format, target, _rungs[_cursor].Rung.Name);
        Canvas.InvalidateSurface();
    }

    protected override void Paint(SKCanvas canvas, SKImageInfo info)
    {
        if (_report is null)
        {
            using var font = new SKFont(Face, 40f * info.Width / StrategyPaint.DesignWidth);
            using var ink = new SKPaint { Color = ColorTheme.Current.Value };
            canvas.DrawText("No speed tiers for this game.", info.Width / 2f, info.Height / 2f, SKTextAlign.Center, font, ink);
            return;
        }
        var rungs = _rungs.Select(r => r.Benchmark is { } b ? r.Rung with { Sprite = Sprite(new SpriteLook(b.Mon.Species, b.Mon.Form, false)) } : r.Rung).ToList();
        var visible = StrategyPaint.SpeedVisibleRows(new SKSizeI(info.Width, info.Height));
        if (_cursor < _scroll) _scroll = _cursor;
        if (_cursor >= _scroll + visible) _scroll = _cursor - visible + 1;
        var target = _cursor < _rungs.Count ? _rungs[_cursor] : default;
        var detail = _session.ReadEntity(_box, _slot);
        string? title = target.Benchmark is null ? null : $"Outspeed {target.Rung.Name} ({target.Rung.Speed})";
        string[] lines = _plan is not null ? [_plan.Summary]
            : target.Benchmark is null ? ["Pick a Pokémon above it to see the EVs that outspeed it."]
            : _report.CanPlan ? [] : ["Game Boy stat experience is not planned here: max it with vitamins and battles."];
        var canApply = _canEdit && _plan is { Reachable: true } plan && (!plan.EVs.SequenceEqual(plan.Before) || plan.NeedsMint);
        var placement = $"Faster than {_report.Placement.BeatenCount} of the {_report.Placement.Total} common speeds in {_report.Format.Label}.";
        _hits = StrategyPaint.PaintSpeed(canvas, info, new SpeedScene(_name, Sprite(detail.Look), _report.Speed, _report.BaseSpeed, _report.Format.Label,
            _report.Level, rungs, _cursor, _scroll, placement, title, lines, canApply, "At 31 IVs, without boosts, weather or Trick Room.", _status, _formats.Count > 1), Face);
    }

    private void Move(int direction)
    {
        if (_rungs.Count == 0) return;
        _cursor = Math.Clamp(_cursor + direction, 0, _rungs.Count - 1);
        _status = "";
        Plan();
    }

    private async Task ApplyAsync()
    {
        if (Busy || _plan is not { Reachable: true } plan || _cursor >= _rungs.Count) return;
        if (plan.EVs.SequenceEqual(plan.Before) && !plan.NeedsMint) return;
        if (!_canEdit) { _status = "Hardcore mode keeps this Pokémon as it is."; Canvas.InvalidateSurface(); return; }
        Busy = true;
        try
        {
            var name = _rungs[_cursor].Rung.Name;
            if (!await PadMenu.ConfirmAsync(Host, $"Outspeed {name}?", plan.Summary + " Backed up first.", "Apply")) return;
            var done = await _apply(plan, $"Speed EVs to outspeed {name}");
            _status = done ? $"Done: {_name} now outspeeds {name}." : "Nothing was changed.";
            Load(keepCursorOnSelf: false);
        }
        finally { Busy = false; }
    }

    protected override void Tap(SKPoint point)
    {
        if (_hits is not { } hits) return;
        if (hits.Previous.Contains(point)) { Switch(-1); return; }
        if (hits.Next.Contains(point)) { Switch(1); return; }
        if (hits.Apply.Contains(point)) { _ = ApplyAsync(); return; }
        foreach (var (index, rect) in hits.Rows)
            if (rect.Contains(point))
            {
                // A tap selects, a second tap acts.
                if (index == _cursor) _ = ApplyAsync();
                else { _cursor = index; _status = ""; Plan(); }
                return;
            }
    }

    private void Switch(int direction)
    {
        if (_formats.Count < 2) return;
        _format = ((_format + direction) % _formats.Count + _formats.Count) % _formats.Count;
        _status = "";
        Load(keepCursorOnSelf: true);
    }

    public override bool OnPadButton(PadButton button)
    {
        if (Busy) return true;
        switch (button)
        {
            case PadButton.Up: Move(-1); return true;
            case PadButton.Down: Move(1); return true;
            case PadButton.Left: Move(-5); return true;
            case PadButton.Right: Move(5); return true;
            case PadButton.L: Switch(-1); return true;
            case PadButton.R: Switch(1); return true;
            case PadButton.A: _ = ApplyAsync(); return true;
            case PadButton.B: Close(); return true;
            default: return true;
        }
    }
}

/// <summary>
/// Common sets for one Pokémon: the most used build of each of its game's formats and Showdown's
/// random battle roles. "Make this set" goes through the Showdown import (a new Pokémon, legalized
/// offline); "Apply to this Pokémon" keeps who it is and writes only the changes its game allows
/// that PKHeX's legality check accepts, as one backed-up write.
/// </summary>
public sealed class SetsScreen : BattleScreen
{
    private readonly ISaveEngineSession _session;
    private readonly int _box, _slot;
    private readonly bool _canMake, _canEdit;
    private readonly Func<SetApplyPreview, Task<bool>> _apply;
    private IReadOnlyList<BattleSet> _sets = [];
    private readonly Dictionary<int, SetApplyPreview?> _previews = new();
    private int _cursor, _scroll, _action;
    private bool _inMenu;
    private string _status = "";
    private string _name = "";
    private SetsHits? _hits;
    private string? _makeText;

    public static async Task ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot,
        bool canMake, bool canEdit, Func<string, Task> make, Func<SetApplyPreview, Task<bool>> apply)
    {
        var screen = new SetsScreen(host, sprites, session, box, slot, canMake, canEdit, apply);
        await screen.RunAsync(("▲▼", "Choose", PadButton.Down), ("A", "Select", PadButton.A), ("B", "Back", PadButton.B));
        // "Make this set" runs the Showdown import once this screen is gone.
        if (screen._makeText is { } text) await make(text);
    }

    private SetsScreen(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot,
        bool canMake, bool canEdit, Func<SetApplyPreview, Task<bool>> apply) : base(host, sprites)
    {
        _session = session;
        _box = box;
        _slot = slot;
        _canMake = canMake;
        _canEdit = canEdit;
        _apply = apply;
        Load();
    }

    private void Load()
    {
        var detail = _session.ReadEntity(_box, _slot);
        _name = detail.Nickname is { Length: > 0 } nick ? nick : detail.SpeciesName;
        _sets = StrategyService.Sets(_session, new SpeciesForm(detail.Species, detail.Form));
        _previews.Clear();
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _sets.Count - 1));
        WarmPreview();
    }

    /// <summary>The apply preview runs PKHeX's legality check per step: off the UI thread, once per set.</summary>
    private void WarmPreview()
    {
        var index = _cursor;
        if (_sets.Count == 0 || _previews.ContainsKey(index)) { Canvas.InvalidateSurface(); return; }
        _previews[index] = null;
        var set = _sets[index];
        Task.Run(() => StrategyService.PreviewApply(_session, _box, _slot, set)).ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully) _previews[index] = task.Result;
            Repaint();
        }, TaskScheduler.FromCurrentSynchronizationContext());
        Canvas.InvalidateSurface();
    }

    protected override void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var detail = _session.ReadEntity(_box, _slot);
        var cards = _sets.Select(s => new SetCard(s.Title, s.Detail)).ToList();
        var visible = StrategyPaint.SetsVisibleRows(new SKSizeI(info.Width, info.Height));
        if (_cursor < _scroll) _scroll = _cursor;
        if (_cursor >= _scroll + visible) _scroll = _cursor - visible + 1;
        SetSheet? sheet = null;
        var preview = _previews.GetValueOrDefault(_cursor);
        var applyLabel = $"Apply to {_name}";
        if (_sets.Count > 0)
        {
            var set = _sets[_cursor];
            sheet = Sheet(set, preview);
            applyLabel = preview is null ? $"Apply to {_name}: checking…"
                : preview.Accepted.Count == 0 ? $"Apply to {_name}: nothing it can take"
                : $"Apply to {_name}: {preview.Accepted.Count} change{(preview.Accepted.Count == 1 ? "" : "s")}";
        }
        _hits = StrategyPaint.PaintSets(canvas, info, new SetsScene(_name, Sprite(detail.Look), cards, _cursor, _scroll, sheet, _inMenu, _action,
            _canMake, _canEdit && preview is { Accepted.Count: > 0 }, applyLabel, PlateOf, _status,
            "Usage: Smogon. Random battle sets: Pokémon Showdown."), Face);
    }

    private SetSheet Sheet(BattleSet set, SetApplyPreview? preview)
    {
        var fields = new List<(string, string)>();
        if (set.Item is { } item) fields.Add(("Item", item));
        if (set.Ability is { } ability) fields.Add(("Ability", StrategyService.AbilityName(ability)));
        if (set.Nature is { } nature) fields.Add(("Nature", StrategyService.NatureName(nature)));
        if (set.EVs is { } evs) fields.Add(("EVs", SetApply.EvText(evs)));
        var engine = _session as SaveEngineSession;
        var moves = set.Moves.Select(m => (m.Type ?? (engine is null ? null : StrategyService.MoveOf(engine, m.Move)?.Type) ?? DexFacts.Move(m.Move)?.Type ?? 0,
            m.Move == SetMove.HiddenPower && m.Type is { } t ? $"Hidden Power {TypeFacts.Name(t)}" : StrategyService.MoveName(m.Move))).ToList();
        var alternatives = set.Alternatives.Count > 0 ? "Also seen: " + string.Join(", ", set.Alternatives.Select(m => StrategyService.MoveName(m.Move))) : null;
        if (preview is null)
            return new SetSheet(set.Title, set.Detail, fields, set.TeraType, moves, alternatives, [], [], ["Checking what this Pokémon can take…"]);
        IReadOnlyList<string> notes = preview.Accepted.Count == 0 && preview.Plan.NeedsNewPokemon.Count == 0 && preview.Refused.Count == 0
            ? ["It already matches this set where its game allows.", .. preview.Plan.Notes] : preview.Plan.Notes;
        return new SetSheet(set.Title, set.Detail, fields, set.TeraType, moves, alternatives,
            [.. preview.Accepted.Select(s => s.Text)],
            [.. preview.Plan.NeedsNewPokemon, .. preview.Refused.Select(r => $"{r.Step.Text}: {r.Reason}")],
            notes);
    }

    private void Move(int direction)
    {
        if (_inMenu) { _action = Math.Clamp(_action + direction, 0, 1); Canvas.InvalidateSurface(); return; }
        if (_sets.Count == 0) return;
        _cursor = Math.Clamp(_cursor + direction, 0, _sets.Count - 1);
        _status = "";
        WarmPreview();
    }

    private async Task ActAsync()
    {
        if (Busy || _sets.Count == 0) return;
        if (!_inMenu) { _inMenu = true; Canvas.InvalidateSurface(); return; }
        var set = _sets[_cursor];
        if (_action == 0)
        {
            if (!_canMake) { _status = "Hardcore mode makes no new Pokémon."; Canvas.InvalidateSurface(); return; }
            _makeText = StrategyService.ShowdownText(set, _session.Generation);
            Close();
            return;
        }
        if (!_canEdit) { _status = "Hardcore mode keeps this Pokémon as it is."; Canvas.InvalidateSurface(); return; }
        if (_previews.GetValueOrDefault(_cursor) is not { Accepted.Count: > 0 } preview) return;
        Busy = true;
        try
        {
            var lines = string.Join("\n", preview.Accepted.Select(s => "· " + s.Text));
            if (!await PadMenu.ConfirmAsync(Host, $"Apply to {_name}?", lines, "Apply")) return;
            var done = await _apply(preview);
            _status = done ? $"Applied {preview.Accepted.Count} change(s) to {_name}." : "Nothing was changed.";
            _inMenu = false;
            Load();
        }
        finally { Busy = false; }
    }

    protected override void Tap(SKPoint point)
    {
        if (_hits is not { } hits) return;
        for (var i = 0; i < hits.Actions.Count; i++)
            if (hits.Actions[i].Contains(point))
            {
                if (_inMenu && _action == i) _ = ActAsync();
                else { _inMenu = true; _action = i; Canvas.InvalidateSurface(); }
                return;
            }
        foreach (var (index, rect) in hits.Rows)
            if (rect.Contains(point))
            {
                if (index == _cursor && !_inMenu) { _inMenu = true; Canvas.InvalidateSurface(); }
                else { _inMenu = false; _cursor = index; _status = ""; WarmPreview(); }
                return;
            }
    }

    public override bool OnPadButton(PadButton button)
    {
        if (Busy) return true;
        switch (button)
        {
            case PadButton.Up: Move(-1); return true;
            case PadButton.Down: Move(1); return true;
            case PadButton.A: _ = ActAsync(); return true;
            case PadButton.B:
                if (_inMenu) { _inMenu = false; Canvas.InvalidateSurface(); }
                else Close();
                return true;
            default: return true;
        }
    }
}
