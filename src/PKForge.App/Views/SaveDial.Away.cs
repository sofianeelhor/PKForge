using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The box of another game, shown on a page of its own.</summary>
internal sealed partial class SaveDial
{
    /// <summary>A box as its save page shows it, without the page around it: its bar, its wallpaper and who stands there.</summary>
    /// <param name="coming">Who would come, each in the slot it would take: the first one as it will stand, the others faint.</param>
    public void PaintAway(ChipArt a, Dial at, SaveScene s, IReadOnlyList<(int Slot, SlotSummary Mon)> coming)
    {
        PaintBox(a, at, s, s.Slots.Count(slot => slot.Species is not null));
        Standing(a.Canvas, a, at, s, 0);
        using var faint = new SKPaint { Color = SKColors.White.WithAlpha(150) };
        for (var i = 0; i < coming.Count; i++)
        {
            var (slot, mon) = coming[i];
            var p = at.Slot(slot, s.Slots.Count);
            Mon(a, mon, p.X, p.Y, Step, s.Bdsp, i == 0 ? null : faint);
        }
    }

    // ── On a page for the fingers, which has its own places for the slots ──

    /// <summary>A box's Pokémon at whole screen pixels to one of their own, whatever the screen.</summary>
    private static float StepOn(TouchPage p) => MathF.Max(1, MathF.Floor(Step * p.Unit / 3 + 0.01f)) * 3 / p.Unit;

    /// <summary>Everyone in a box, each in its place.</summary>
    internal void TouchStanding(TouchArt a, Func<int, SKPoint> at, SaveScene s) => On(a, () =>
    {
        var step = StepOn(a.P);
        for (var i = 0; i < s.Slots.Count; i++)
        {
            var slot = s.Slots[i];
            if (slot.Species is null) continue;
            var p = at(i);
            var tall = Mon(a.A, slot, p.X, p.Y, step, s.Bdsp);
            if (slot.IsShiny) a.A.Glyph(DialArt.Star, p.X + 14, p.Y - MathF.Min(24, tall / 2 + 4), Pksm.ShinyGold);
            if (slot.HasItem) BoxGridRenderer.DrawHeldItemBadge(a.A.Canvas, SKRect.Create(p.X - 22, p.Y - 22, 44, 44), false);
        }
    });

    /// <summary>Those who would come: the first one ringed in white, the others faint; all of them faint where they no longer land.</summary>
    internal void TouchComing(TouchArt a, IReadOnlyList<(float X, float Y, SlotSummary Mon)> coming, bool bdsp, bool faint = false) => On(a, () =>
    {
        var step = StepOn(a.P);
        using var pale = new SKPaint { Color = SKColors.White.WithAlpha(faint ? (byte)64 : (byte)150) };
        for (var i = coming.Count - 1; i >= 0; i--)
        {
            var (x, y, mon) = coming[i];
            if (i == 0 && !faint)
                foreach (var (dx, dy) in Around) Mon(a.A, mon, x + dx * step / 3, y + dy * step / 3, step, bdsp, MarkEdge);
            Mon(a.A, mon, x, y, step, bdsp, i == 0 && !faint ? null : pale);
        }
    });
}
