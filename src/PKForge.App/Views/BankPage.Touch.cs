using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// A box, or a page of results, that follows the finger: the next one comes in at its edge, and the
/// finger lifting either brings it all the way or lets the first one spring back.
/// </summary>
internal sealed class BoxSlider(Action repaint)
{
    private const float SlideMs = 190;
    // With nothing beside it, a pull moves it this much only.
    private const float Stiff = 0.25f;
    private float _from, _ms;
    private float _pull, _give = 1;
    private VsyncLoop? _loop;

    /// <summary>How far it is from its place, in screen pixels.</summary>
    public float By { get; private set; }

    /// <summary>It goes along its leaning side, not along its foot.</summary>
    public bool Upright { get; private set; }

    /// <summary>On its way to its place, the finger gone.</summary>
    public bool Easing => _loop is { IsRunning: true };

    public bool Away => By != 0 || Easing;

    /// <summary>A finger caught it: it stays where it is.</summary>
    public void Catch()
    {
        _loop?.Stop();
        _pull = By / _give;
    }

    /// <param name="span">Where the next one stands in its place.</param>
    /// <param name="open">Whether one follows, for a pull this way (its sign).</param>
    public void Follow(float delta, bool upright, float span, Func<float, bool> open)
    {
        if (Easing) Catch();
        if (upright != Upright) (Upright, _pull) = (upright, 0);
        var most = MathF.Max(span, MathF.Abs(_pull));
        _pull = Math.Clamp(_pull + delta, -most, most);
        _give = _pull == 0 || open(_pull) ? 1 : Stiff;
        By = _pull * _give;
        repaint();
    }

    /// <summary>Another one takes its place, from <paramref name="by"/> pixels away.</summary>
    public void Bring(float by, bool upright)
    {
        (By, Upright, _give) = (by, upright, 1);
        Settle();
    }

    /// <summary>To its place, from where it is.</summary>
    public void Settle()
    {
        if (By == 0) { Rest(); return; }
        if (!MotionSetting.Any) { Rest(); return; }
        (_from, _ms) = (By, 0);
        _loop ??= new VsyncLoop(Step);
        _loop.Start();
        repaint();
    }

    /// <summary>In its place at once.</summary>
    public void Rest()
    {
        _loop?.Stop();
        (_pull, _give) = (0, 1);
        if (By == 0) return;
        By = 0;
        repaint();
    }

    private bool Step(float elapsed)
    {
        _ms += elapsed;
        var left = 1 - MathF.Min(1, _ms / SlideMs);
        By = _from * left * left * left;
        if (MathF.Abs(By) < 0.5f) (By, _pull, _give) = (0, 0, 1);
        repaint();
        return By != 0;
    }
}

public sealed partial class BankPage
{
    private readonly FingerTracker _finger;
    private readonly BoxSlider _slide;
    // What this touch does: it caught a box still sliding, or it pulls one.
    private bool _caught, _pulling;
    // The boxes beside the open one, as they come in; forgotten when anything changes.
    private readonly Dictionary<int, ChipBeside> _beside = [];

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (TouchMode.On) { TouchBank(args); return; }
        // Something opened over the page while the finger was down: that touch is over.
        if (IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false) { StandStill(); return; }
        var result = _finger.Handle(_canvas, args);
        if (args.ActionType == SKTouchAction.Pressed && args.Id == 0) Land(args.Location);
        switch (result)
        {
            case FingerResult.None: return;
            case FingerResult.Drag:
                if (_menu is not null) return;
                if (!_pulling)
                {
                    var (x, y) = (_finger.At.X - _finger.Start.X, _finger.At.Y - _finger.Start.Y);
                    if (!_chip.OnBox(_finger.Start) || !_caught && MathF.Abs(y) > MathF.Abs(x)) return;
                    _pulling = true;
                }
                _slide.Follow(_finger.Delta.X, false, _chip.Span(), pull => Neighbour(pull > 0 ? -1 : 1) is not null);
                return;
            case FingerResult.Tap when !_caught: TapAt(_finger.Start); break;
            case FingerResult.SwipeLeft or FingerResult.SwipeRight when _menu is null:
                var way = result == FingerResult.SwipeLeft ? 1 : -1;
                if (_pulling || _chip.OnBox(_finger.Start)) { TurnBox(way); break; }
                if (_chip.OnFile(_finger.Start)) TurnFile(way);
                break;
        }
        // Whatever was not turned goes back to its place.
        if (!_slide.Easing) _slide.Settle();
        (_caught, _pulling) = (false, false);
    }

    private void Land(SKPoint at)
    {
        (_caught, _pulling) = (_slide.Easing && _chip.OnBox(at), false);
        if (_caught) { _slide.Catch(); return; }
        if (_slide.Away) _slide.Rest();
        if (!_chip.OnBox(at)) return;
        // Their wallpapers are read now, or they would come in without one.
        foreach (var way in (int[])[-1, 1])
            if (Neighbour(way) is { } box) BankBoxArt.Art(box, _frame.Request);
    }

    /// <summary>The box goes back to its place at once, and the finger on it does nothing more.</summary>
    private void StandStill()
    {
        _finger.Drop();
        _slide.Rest();
        (_caught, _pulling) = (false, false);
    }

    /// <summary>The box beside the open one, where L and R would go; null at either end.</summary>
    private int? Neighbour(int way) => Neighbour(way, _boxIndex);

    private int? Neighbour(int way, int of)
    {
        var box = ScopeMembers() is { } members && BankBoxGroups.Step(members, of, way) is { } next ? next : of + way;
        return box != of && box >= 0 && box < _bank.BoxCount ? box : null;
    }

    /// <summary>The next box takes the open one's place, from where the finger left them. What is in hand stays in hand.</summary>
    private void TurnBox(int way)
    {
        if (Neighbour(way) is null) return;
        var by = _slide.By;
        // A held A no longer sweeps from a slot of the box before.
        _sweep = null;
        LeaveZone();
        ChangeBox(way);
        _slide.Bring(by + way * _chip.Span(), false);
    }

    /// <summary>A swipe on the Pokémon's file: its next tab, or the next sprites while they are being picked.</summary>
    private void TurnFile(int way)
    {
        if (_hand.Count > 0) return;
        if (_picking && CurrentPicker() is { } picker && (way > 0 ? picker.Cursor / BankChip.TilesPerPage < (picker.Games.Count - 1) / BankChip.TilesPerPage : picker.Cursor >= BankChip.TilesPerPage))
            OnPickerButton(way > 0 ? PadButton.R : PadButton.L);
        else TurnCardTab(way);
    }

    private ChipSlide? Slid()
    {
        if (!_slide.Away) return null;
        var way = _slide.By > 0 ? -1 : 1;
        var beside = new List<ChipBeside>(2);
        int? box = _boxIndex;
        for (var seen = MathF.Abs(_slide.By); seen > 0 && box is { } last && (box = Neighbour(way, last)) is { } next; seen -= _chip.Span())
        {
            if (!_beside.TryGetValue(next, out var there)) _beside[next] = there = Beside(next);
            beside.Add(there);
        }
        return new ChipSlide(_slide.By, false, beside);
    }

    private ChipBeside Beside(int box)
    {
        var slots = new SlotSummary?[Columns * Rows];
        foreach (var entry in _bank.GetAll())
            if (entry.Box == box && (uint)entry.Slot < (uint)slots.Length) slots[entry.Slot] = Slot(entry, entry.Slot);
        return new ChipBeside(box, slots, _hand.Count > 0 ? [] : [.. _marked.Where(m => m.Box == box).Select(m => m.Slot).Order()],
            [.. _hand.Where(e => e.Box == box).Select(e => e.Slot)]);
    }

    /// <summary>What the finger presses, when lifting there does something.</summary>
    private SKPoint? PressedNow()
    {
        if (_finger.Pressed is not { } at || _caught) return null;
        if (_chip.HitAt(at) is { } hit && Answers(hit)) return at;
        return _menu is null && _chip.HitAt(at) is null && _chip.Page is { } page && page.SlotAt(page.ToArt(at)) >= 0 ? at : null;
    }

    private bool Answers(ChipHit hit)
    {
        if (hit.Kind == "menu" || hit.Kind.StartsWith("key:", StringComparison.Ordinal)) return true;
        if (_menu is not null) return false;
        return hit.Kind is "tooth" or "title" or "cry" || _hand.Count == 0 && hit.Kind is "section" or "tool" or "tab" or "tabs" or "shiny" or "female" or "tile";
    }
}
