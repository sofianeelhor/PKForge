using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The Pokémon in the player's hand while it moves between slots, shared by the save boxes
/// and the Bank: picked up with a little hop, it glides under the PKSM pointer to whichever
/// slot the cursor is on, a small shadow marking where it will land, and settles into its
/// new slot when dropped. Each frame only advances while something still moves.
/// </summary>
public sealed class CarryHand
{
    private readonly Spring _x = new(0);
    private readonly Spring _y = new(0);
    private readonly Spring _lift = new(0);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _last;
    private bool _holding;
    private Action<SKCanvas, SKRect>? _landing;
    private Action<SKCanvas, SKRect>? _lastHeld;
    private int _landingSlot = -1;
    private int _landingBox;

    /// <summary>The Pokémon in hand, or the last one there was.</summary>
    public Domain.SlotSummary? Held { get; private set; }

    /// <summary>The slot it was lifted from; null when that is not in a box the grid has shown since.</summary>
    public (int Box, int Slot)? From { get; private set; }

    /// <summary>Remembers what is in hand, and where it came from while that box is shown: a carry
    /// the player cancels puts it back there.</summary>
    public void Hold(Domain.SlotSummary held, int box, int? origin)
    {
        if (!_holding) From = null;
        Held = held;
        if (origin is { } slot) From = (box, slot);
    }

    /// <summary>
    /// Follows the page's carry state: starts a pick-up from <paramref name="origin"/> when a
    /// carry begins; when it ends, lands the Pokémon it was holding on slot
    /// <paramref name="cursorSlot"/> (<paramref name="cursor"/>), where it was dropped or put back. The landing spot and the
    /// Pokémon are fixed at that moment: moving the cursor, or the save write that follows the
    /// drop refreshing the grid a moment later, changes neither. Turning to another
    /// <paramref name="box"/> mid-landing ends it, so no slot of that box is hidden.
    /// </summary>
    public void Sync(bool carrying, SKRect origin, SKRect cursor, int cursorSlot, int box)
    {
        if (!_holding && _landingSlot >= 0 && box != _landingBox)
        {
            _landing = null;
            _landingSlot = -1;
        }
        if (carrying && !_holding)
        {
            _holding = true;
            _landing = null;
            _landingSlot = -1;
            _x.Snap(origin.MidX);
            _y.Snap(origin.MidY);
            _lift.Snap(0);
            _last = _clock.ElapsedTicks;
        }
        else if (!carrying && _holding)
        {
            _holding = false;
            _landing = _lastHeld;
            _landingSlot = cursorSlot;
            _landingBox = box;
            _x.Target = cursor.MidX;
            _y.Target = cursor.MidY;
            _last = _clock.ElapsedTicks;
        }
        if (_holding)
        {
            _x.Target = cursor.MidX;
            _y.Target = cursor.MidY;
        }
        _lift.Target = _holding ? 1 : 0;
    }

    /// <summary>
    /// Forgets the hand while another view draws the carry (the party deck): a carry that
    /// ends there must not land on the box's cursor slot when the grid is drawn again.
    /// </summary>
    public void Reset()
    {
        _holding = false;
        _landing = null;
        _landingSlot = -1;
    }

    /// <summary>True while a Pokémon is in hand (not while a dropped one settles).</summary>
    public bool Holding => _holding;

    /// <summary>True while the hand is drawn: holding, or still settling a dropped Pokémon.</summary>
    public bool Visible => _holding || _landingSlot >= 0;

    /// <summary>
    /// True while a dropped Pokémon is still settling onto <paramref name="slot"/> of
    /// <paramref name="box"/>: that slot skips its own sprite meanwhile. The box counts: the
    /// grid asks before <see cref="Sync"/> has seen a turn to another box, and the same slot
    /// there must still draw its Pokémon.
    /// </summary>
    public bool IsLandingOn(int slot, int box) => !_holding && _landingSlot >= 0 && slot == _landingSlot && box == _landingBox;

    /// <summary>
    /// Advances and draws the hand over the slot grid. Returns true while another frame is
    /// needed (still moving, or the landing just ended), so the caller asks for one.
    /// </summary>
    /// <param name="drawHeld">Draws the Pokémon in hand; it must capture that Pokémon, since it also draws the landing after the drop.</param>
    /// <param name="drawPointer">Draws the pointer over the Pokémon in hand; the PKSM move pointer when null.</param>
    public bool Draw(SKCanvas canvas, float cell, Action<SKCanvas, SKRect> drawHeld, Action<SKCanvas, SKRect>? drawPointer = null)
    {
        if (_holding) _lastHeld = drawHeld;
        if (!Visible) return false;
        var now = _clock.ElapsedTicks;
        var dt = Math.Clamp((float)((now - _last) / (double)Stopwatch.Frequency), 0, 0.05f);
        _last = now;
        _x.Step(dt, 700f, 52.9f);
        _y.Step(dt, 700f, 52.9f);
        _lift.Step(dt, 520f, _holding ? 30f : 45.6f); // a small hop up, a clean landing

        var lift = Math.Max(0, _lift.Value);
        var size = cell * 0.94f;
        var raise = cell * 0.34f * lift;
        var slot = SKRect.Create(_x.Value - size / 2, _y.Value - size / 2, size, size);

        // Where it will land: a flat shadow on the slot, smaller the higher it is.
        if (lift > 0.02f)
        {
            using var shadow = new SKPaint { Color = Pksm.LogoVoid.WithAlpha((byte)(90 * lift)), IsAntialias = true };
            var width = size * (0.62f - 0.12f * lift);
            canvas.DrawOval(SKRect.Create(slot.MidX - width / 2, slot.Bottom - size * 0.2f, width, size * 0.12f), shadow);
        }

        var held = new SKRect(slot.Left, slot.Top - raise, slot.Right, slot.Bottom - raise);
        (_holding ? drawHeld : _landing)?.Invoke(canvas, held);

        if (_holding && drawPointer is not null)
            drawPointer(canvas, held);
        else if (_holding && AutopilotArt.Icon("ui:pointer_arrow.png") is { } pointer)
        {
            // The PKSM move pointer (its tip is the image's top-left corner) holds the Pokémon
            // from below-right, as the storage cursor does.
            var height = cell * 0.42f;
            var width = height * pointer.Width / pointer.Height;
            var image = Services.SpriteImages.Of(pointer);
            canvas.DrawImage(image, SKRect.Create(held.MidX + size * 0.12f, held.MidY + size * 0.08f, width, height),
                BoxGridRenderer.SpriteSampling);
        }

        var moving = !_x.Settled || !_y.Settled || !_lift.Settled;
        if (!_holding && !moving)
        {
            // This frame skipped the landing slot's own sprite: ask for one more frame so the
            // slot draws it, or the Pokémon would stay invisible until something else repaints.
            _landing = null;
            _landingSlot = -1;
            return true;
        }
        return moving;
    }
}
