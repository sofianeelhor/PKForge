using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

// ── Team check ────────────────────────────────────────────────────────────────

// ── Speed tiers ───────────────────────────────────────────────────────────────

// ── Sets ──────────────────────────────────────────────────────────────────────

/// <summary>
/// The battle helper's screens: the box banner across the left, the
/// box well holding the list (the type grid, the speed ladder, the sets), and the cyan-rimmed
/// panel on the right with slanted tabs. Flat fills only; type plates are the app's own (drawn
/// through <see cref="TypePlatePainter"/>). Sizes are design pixels on a 1872-wide screen.
/// </summary>
public static class StrategyPaint
{
    // Matchup colours carry a meaning, like the type colours: they never follow the theme.
    // Deep shades on a light theme's pale panels.
    public static SKColor WeakHard => Pksm.Illegal;
    public static SKColor Weak => Pksm.Signal(new(0xFF, 0x9A, 0x5A), new(0xA8, 0x48, 0x0C));
    public static SKColor Resist => Pksm.Legal;
    public static SKColor ResistHard => Pksm.Signal(new(0x3C, 0xC8, 0xC0), new(0x0F, 0x6E, 0x68));
    public static SKColor Immune => Pksm.Signal(new(0x9A, 0xA6, 0xC8), new(0x4A, 0x54, 0x70));

    /// <summary>The colour of a factor: red for ×4, orange for ×2, green for resists, grey-blue for none.</summary>
    public static SKColor FactorColor(double factor) => factor switch
    {
        >= 4 => WeakHard,
        > 1 => Weak,
        0 => Immune,
        <= 0.25 => ResistHard,
        < 1 => Resist,
        _ => T.SubInk,
    };

    // ══ Team check ═════════════════════════════════════════════════════════════

    // ══ Speed tiers ════════════════════════════════════════════════════════════

    // ══ Sets ═══════════════════════════════════════════════════════════════════

    // ══ Shared pieces ══════════════════════════════════════════════════════════
}
