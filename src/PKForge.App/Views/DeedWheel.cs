using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>One slice of the right wheel, and what it does; no act where it can't be done.</summary>
internal readonly record struct Deed(string Name, string Icon, Action? Act, bool Red = false);

/// <summary>
/// What a comparison can do with the one at the head of the right wheel: six slices, the last of which turns the
/// wheel to the rest. The buttons go through them too, once X puts them there.
/// </summary>
internal sealed class DeedWheel(Action redraw)
{
    private readonly TouchWheel _wheel = new("deeds", true);
    private int _hot = -1;

    /// <summary>The rest is open.</summary>
    public bool More { get; private set; }
    /// <summary>The slice the buttons are on; -1 when they aren't here.</summary>
    public int Hot => _hot;

    public Deed Rest(bool any) => new("More", "px_all", any ? () => Show(!More) : null);

    public void Show(bool more)
    {
        if (more == More) return;
        MenuSounds.Play(more ? MenuSound.Open : MenuSound.Close);
        (More, _hot) = (more, _hot < 0 ? -1 : 0);
        redraw();
    }

    /// <summary>Back to what it opens with, without a sound.</summary>
    public void Reset() => (More, _hot) = (false, -1);

    /// <summary>A button; false when it isn't for the wheel.</summary>
    public bool Press(PadButton button, IReadOnlyList<Deed> deeds)
    {
        if (_hot < 0 && !More && button != PadButton.X) return false;
        switch (button)
        {
            case PadButton.X when _hot < 0: Walk(deeds, 1); break;
            case PadButton.Up or PadButton.Left: Walk(deeds, -1); break;
            case PadButton.Down or PadButton.Right: Walk(deeds, 1); break;
            case PadButton.A when _hot >= 0 && _hot < deeds.Count: deeds[_hot].Act?.Invoke(); break;
            case PadButton.B or PadButton.X when More: Show(false); break;
            case PadButton.B or PadButton.X: _hot = -1; redraw(); break;
            // The pages and the rest answer all the same.
            default: return false;
        }
        return true;
    }

    private void Walk(IReadOnlyList<Deed> deeds, int by)
    {
        var at = _hot < 0 && by < 0 ? 0 : _hot;
        for (var i = 0; i < deeds.Count; i++)
        {
            at = (at + by + deeds.Count) % deeds.Count;
            if (deeds[at].Act is null) continue;
            _hot = at;
            redraw();
            return;
        }
    }

    public void Paint(TouchArt a, IReadOnlyList<Deed> deeds) => _wheel.Paint(a,
        [.. deeds.Select((d, i) => new TouchSlice(d.Name, d.Icon, d.Act, d.Act is null ? TouchLook.Off : More && i == deeds.Count - 1 ? TouchLook.Lit : d.Red ? TouchLook.Red : TouchLook.Cold) { Hot = i == _hot })],
        More ? "more" : "deeds", Trips.CrownStep(a.P) * 6 / deeds.Count);
}
