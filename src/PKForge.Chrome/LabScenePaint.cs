using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// Creating a Pokémon: a laboratory lights up, its glass tank fills, and everything keeps running
/// for as long as the Pokémon is being made (<see cref="HoldAt"/>). Once it exists, its shape is
/// built in the liquid from its feet up, flashes, the tank drains, the glass goes up into its cap
/// in steam, and it stands there in its own colours as the line says it was created. Drawn in art
/// pixels, stepped at 30 frames a second, never tweened; the light is the theme's.
/// </summary>
public static class LabScenePaint
{
    /// <summary>The frame the scene waits on, the machines running, until there is a Pokémon to show.</summary>
    public const int HoldAt = 24;
    /// <summary>The whole scene when nothing waits: 3.9 s, the last second on the Pokémon and its line.</summary>
    public const int Length = 118;

    private const int FillAt = 7;
    private const int BuildAt = 26;
    private const int FlashAt = 54;
    private const int DrainAt = 60;
    private const int LiftAt = 68;
    private const int HopAt = 78;
    private const int LettersPerFrame = 3;

    // The tank, from the band's top and the scene's middle.
    private const int Cap = 4;
    private const int GlassTop = 14;
    private const int Foot = 114;
    private const int GlassHalf = 56;

    private static readonly int[] FlashSteps = [2, 3, 4, 4, 3, 2];

    private static readonly SKColor Outline = new(0x1B, 0x1E, 0x2B);
    private static readonly SKColor MetalDark = new(0x3C, 0x43, 0x56);
    private static readonly SKColor Metal = new(0x6E, 0x78, 0x8E);
    private static readonly SKColor MetalLight = new(0xA8, 0xB2, 0xC6);
    private static readonly SKColor MetalShine = new(0xE2, 0xE8, 0xF2);
    private static readonly SKColor Green = new(0x6C, 0xE0, 0x7A);
    private static readonly SKColor Amber = new(0xFF, 0xC8, 0x4A);
    private static readonly SKColor Red = new(0xE8, 0x55, 0x55);

    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);

    /// <summary>
    /// Draws frame <paramref name="tick"/> on an art canvas (see <see cref="EvolutionScenePaint.ScaleFor"/>).
    /// <paramref name="beat"/> counts every frame, the wait on <see cref="HoldAt"/> included: the
    /// machines run on it. <paramref name="mon"/> may be null up to <see cref="HoldAt"/>.
    /// </summary>
    public static EvolutionCaption? Draw(SKCanvas c, int width, int height, EvolutionMon? mon, int letters, int tick, int beat, SKPaint dot)
    {
        if (tick < 0) return null;
        var p = EvolutionScenePaint.Palette.Current();
        var (band, plate) = EvolutionScenePaint.Layout(width, height);
        EvolutionScenePaint.Band(c, width, height, band, p, tick, null, dot);
        if (tick < 3) return null;
        var x = width / 2;
        var top = band.Top;
        var foot = top + Foot;

        c.Save();
        c.ClipRect(new SKRect(0, top + 1, width, band.Bottom - 1));
        Room(c, width, band, foot, p, dot);
        // The machines beside the tank, as many as the screen has room for.
        Console(c, x - 122, foot, tick - 4, beat, p, dot, helix: true);
        Console(c, x + 122, foot, tick - 6, beat, p, dot, helix: false);
        if (width >= 372)
        {
            Cylinder(c, x - 172, foot, tick - 5, beat, p, dot);
            Cylinder(c, x + 172, foot, tick - 8, beat + 7, p, dot);
        }
        Cables(c, x, foot, tick, beat, p, dot);
        Pedestal(c, x, foot, tick, beat, p, dot);

        var flash = tick - FlashAt;
        var lit = flash >= 0 && flash < FlashSteps.Length ? p.Ramp(FlashSteps[flash]) : (SKColor?)null;
        var glass = tick < LiftAt ? foot : Math.Max(top + GlassTop, foot - (tick - LiftAt) * 13);
        var level = Level(tick, top, foot);
        TankBack(c, x, top, glass, p, dot);
        if (level < foot) Liquid(c, x, level, foot, beat, tick, lit, p, dot);

        if (mon is not null && tick >= BuildAt) Creature(c, mon, x, foot, level, tick, p, dot);
        else if (tick >= FillAt + 8) Motes(c, x, foot, level, beat, p, dot);

        TankFront(c, x, top, glass, p, dot);
        CapPiece(c, x, top, tick, beat, p, dot);
        if (tick >= LiftAt - 2) Steam(c, x, foot, tick - (LiftAt - 2), p, dot);
        c.Restore();

        if (mon is null || tick < HopAt) return null;
        var r = tick - HopAt;
        for (var i = 0; i < 4; i++)
        {
            var sx = x - mon.Width / 2 + (int)(EvolutionScenePaint.Hash(i * 3 + 7) % (uint)Math.Max(1, mon.Width));
            var sy = foot - mon.Height + (int)(EvolutionScenePaint.Hash(i * 13 + 2) % (uint)Math.Max(1, mon.Height));
            EvolutionScenePaint.Sparkle(c, sx, sy, r - 5 - i * 4, p, dot);
        }
        EvolutionScenePaint.Plate(c, plate, p, dot);
        return new EvolutionCaption(plate, Math.Clamp((r - 2) * LettersPerFrame, 0, letters));
    }

    /// <summary>Where the liquid's surface is: it rises as the lab starts and drains once the Pokémon is whole.</summary>
    private static int Level(int tick, int top, int foot)
    {
        var full = top + GlassTop + 5;
        if (tick < FillAt) return foot;
        if (tick < DrainAt) return Math.Max(full, foot - (tick - FillAt) * 7);
        return Math.Min(foot, full + (tick - DrainAt) * 12);
    }

    private static void Room(SKCanvas c, int width, SKRectI band, int foot, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        // A tiled wall, then the floor.
        dot.Color = p.Grid;
        for (var x = width / 2 % 32; x < width; x += 32) c.DrawRect(x, band.Top + 1, 1, foot - band.Top, dot);
        for (var y = band.Top + 24; y < foot; y += 30) c.DrawRect(0, y, width, 1, dot);
        dot.Color = p.Deck;
        c.DrawRect(0, foot + 4, width, band.Bottom - foot - 4, dot);
        dot.Color = p.Blue;
        c.DrawRect(0, foot + 4, width, 1, dot);
        dot.Color = p.Grid;
        for (var y = foot + 9; y < band.Bottom; y += 6) c.DrawRect(0, y, width, 1, dot);
    }

    /// <summary>A metal block: outline, flat face, a light top and left, a dark bottom and right.</summary>
    private static void Block(SKCanvas c, int x, int y, int w, int h, SKPaint dot)
    {
        dot.Color = Outline;
        c.DrawRect(x, y, w, h, dot);
        dot.Color = Metal;
        c.DrawRect(x + 1, y + 1, w - 2, h - 2, dot);
        dot.Color = MetalLight;
        c.DrawRect(x + 1, y + 1, w - 2, 1, dot);
        c.DrawRect(x + 1, y + 1, 1, h - 2, dot);
        dot.Color = MetalDark;
        c.DrawRect(x + 2, y + h - 2, w - 3, 1, dot);
        c.DrawRect(x + w - 2, y + 2, 1, h - 3, dot);
    }

    /// <summary>A round metal piece seen from the front: its ends step in, light runs down its left, dark down its right.</summary>
    private static void Drum(SKCanvas c, int x, int y, int half, int h, SKPaint dot)
    {
        for (var row = 0; row < h; row++)
        {
            var edge = Math.Min(row, h - 1 - row);
            var inset = edge == 0 ? 3 : edge == 1 ? 1 : 0;
            var w = half - inset;
            dot.Color = Outline;
            c.DrawRect(x - w, y + row, w * 2, 1, dot);
            if (edge == 0) continue;
            dot.Color = Metal;
            c.DrawRect(x - w + 1, y + row, w * 2 - 2, 1, dot);
            dot.Color = MetalDark;
            c.DrawRect(x - w + 1, y + row, 3, 1, dot);
            c.DrawRect(x + w - 1 - half / 4, y + row, half / 4, 1, dot);
            dot.Color = row == 1 ? MetalShine : MetalLight;
            c.DrawRect(x - half + half / 5, y + row, half / 3, 1, dot);
            if (row != 1) continue;
            dot.Color = MetalLight;
            c.DrawRect(x - half + half / 5 + half / 3, y + row, half, 1, dot);
        }
    }

    private static void Console(SKCanvas c, int x, int foot, int on, int beat, EvolutionScenePaint.Palette p, SKPaint dot, bool helix)
    {
        // Its desk, then the screen on its arm.
        Block(c, x - 24, foot - 24, 48, 30, dot);
        Block(c, x - 4, foot - 34, 8, 12, dot);
        Block(c, x - 28, foot - 84, 56, 52, dot);
        var s = new SKRectI(x - 24, foot - 80, x + 24, foot - 37);
        dot.Color = Outline;
        c.DrawRect(s, dot);
        dot.Color = p.Void;
        c.DrawRect(s.Left + 1, s.Top + 1, s.Width - 2, s.Height - 2, dot);
        if (on == 0 || on == 1)
        {
            // It comes on like a tube: a white line first.
            dot.Color = SKColors.White;
            c.DrawRect(s.Left + 2, s.MidY - on * 4, s.Width - 4, 1 + on * 8, dot);
        }
        else if (on > 1)
        {
            dot.Color = p.Deep;
            c.DrawRect(s.Left + 2, s.Top + 2, s.Width - 4, s.Height - 4, dot);
            if (helix) Helix(c, s, beat, p, dot);
            else Readout(c, s, beat, p, dot);
        }
        // Two rows of keys; a few of them blink.
        for (var i = 0; i < 12; i++)
        {
            var kx = x - 20 + i % 6 * 7;
            var ky = foot - 20 + i / 6 * 7;
            var live = on > 2 + i % 6 && (beat / 5 + (int)(EvolutionScenePaint.Hash(i + (helix ? 1 : 40)) % 7)) % 4 != 0;
            dot.Color = Outline;
            c.DrawRect(kx, ky, 5, 5, dot);
            dot.Color = !live ? MetalDark : (EvolutionScenePaint.Hash(i * 5 + (helix ? 3 : 8)) % 4) switch { 0 => Amber, 1 => Red, 2 => Green, _ => p.Cyan };
            c.DrawRect(kx + 1, ky + 1, 3, 3, dot);
        }
    }

    /// <summary>Two strands turning round each other, their rungs between them.</summary>
    private static void Helix(SKCanvas c, SKRectI s, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        for (var row = 0; row < s.Height - 8; row += 2)
        {
            var turn = (row * 0.24f) + beat * 0.16f;
            var a = (int)MathF.Round(MathF.Sin(turn) * 12);
            var near = MathF.Cos(turn) > 0;
            var y = s.Top + 4 + row;
            if (row % 6 == 0)
            {
                dot.Color = p.Blue;
                c.DrawRect(s.MidX - Math.Abs(a), y, Math.Abs(a) * 2, 1, dot);
            }
            dot.Color = near ? p.Cyan : p.Pale;
            c.DrawRect(s.MidX - a - 1, y, 3, 2, dot);
            dot.Color = near ? p.Pale : p.Cyan;
            c.DrawRect(s.MidX + a - 1, y, 3, 2, dot);
        }
    }

    /// <summary>Six bars that never settle, over a running trace.</summary>
    private static void Readout(SKCanvas c, SKRectI s, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        for (var i = 0; i < 6; i++)
        {
            var was = (int)(EvolutionScenePaint.Hash(i * 31 + beat / 6) % 17);
            var next = (int)(EvolutionScenePaint.Hash(i * 31 + beat / 6 + 1) % 17);
            var h = 3 + was + (next - was) * (beat % 6) / 6;
            dot.Color = i % 2 == 0 ? p.Cyan : p.Blue;
            c.DrawRect(s.Left + 5 + i * 7, s.Bottom - 4 - h, 5, h, dot);
            dot.Color = p.Pale;
            c.DrawRect(s.Left + 5 + i * 7, s.Bottom - 4 - h, 5, 1, dot);
        }
        for (var i = 0; i < s.Width - 8; i++)
        {
            var at = (i + beat) % 22;
            var up = at switch { 8 => 3, 9 => 6, 10 => 2, 11 => -3, 12 => -1, _ => 0 };
            dot.Color = Green;
            c.DrawRect(s.Left + 4 + i, s.Top + 11 - up, 1, at is 9 or 11 ? 3 : 1, dot);
        }
    }

    /// <summary>A small side cylinder, full of the same liquid.</summary>
    private static void Cylinder(SKCanvas c, int x, int foot, int on, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        Drum(c, x, foot - 6, 13, 12, dot);
        Drum(c, x, foot - 76, 13, 10, dot);
        var b = new SKRectI(x - 10, foot - 67, x + 10, foot - 6);
        dot.Color = ColorTheme.Current.Light ? p.Deep : p.Void;
        c.DrawRect(b, dot);
        var h = Math.Clamp(on * 5, 0, b.Height - 8);
        if (h > 0)
        {
            dot.Color = p.Blue;
            c.DrawRect(b.Left + 1, b.Bottom - h, b.Width - 2, h, dot);
            dot.Color = p.Cyan;
            c.DrawRect(b.Left + 1, b.Bottom - h, b.Width - 2, 1, dot);
            for (var i = 0; i < 4; i++)
            {
                var rise = (beat + i * 13) % 52;
                if (rise > h - 4) continue;
                dot.Color = p.Pale;
                c.DrawRect(b.Left + 4 + i * 4 + (rise / 5 + i) % 2, b.Bottom - 3 - rise, i % 2 + 1, i % 2 + 1, dot);
            }
        }
        dot.Color = p.Pale;
        c.DrawRect(b.Left, b.Top, 1, b.Height, dot);
        c.DrawRect(b.Right - 1, b.Top, 1, b.Height, dot);
        dot.Color = SKColors.White;
        c.DrawRect(b.Left + 3, b.Top + 5, 1, 18, dot);
    }

    /// <summary>The cables on the floor, light running along them into the tank while it works.</summary>
    private static void Cables(SKCanvas c, int x, int foot, int tick, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        foreach (var side in new[] { -1, 1 })
        for (var i = 0; i < 2; i++)
        {
            var y = foot + 8 + i * 5;
            var from = x + side * (70 - i * 4);
            var to = x + side * (112 + i * 16);
            dot.Color = MetalDark;
            c.DrawRect(Math.Min(from, to), y, Math.Abs(to - from), 3, dot);
            c.DrawRect(to - 1, foot + 4, 3, y - foot - 1, dot);
            dot.Color = Outline;
            c.DrawRect(Math.Min(from, to), y + 2, Math.Abs(to - from), 1, dot);
            if (tick is < 8 or >= DrainAt) continue;
            for (var n = 0; n < 3; n++)
            {
                var run = (beat * 3 + n * 18 + i * 9) % 54;
                if (run >= Math.Abs(to - from) - 2) continue;
                dot.Color = run % 4 < 2 ? SKColors.White : p.Cyan;
                c.DrawRect(to - side * run - 1, y + 1, 3, 1, dot);
            }
        }
    }

    private static void Pedestal(SKCanvas c, int x, int foot, int tick, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        Drum(c, x, foot, GlassHalf + 6, 9, dot);
        Drum(c, x, foot + 7, GlassHalf + 14, 14, dot);
        // Its lights come on one after the other, then chase each other, then all stay green.
        for (var i = 0; i < 9; i++)
        {
            var lx = x - 50 + i * 12;
            dot.Color = Outline;
            c.DrawRect(lx - 1, foot + 11, 7, 5, dot);
            var on = tick >= 5 + i;
            var chase = (beat / 2 + 18 - i) % 9 < 3;
            dot.Color = !on ? MetalDark : tick >= FlashAt ? Green : chase ? p.Pale : p.Blue;
            c.DrawRect(lx, foot + 12, 5, 3, dot);
        }
    }

    private static void CapPiece(SKCanvas c, int x, int top, int tick, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        Drum(c, x, top - 6, 24, 12, dot);
        Drum(c, x, top + Cap, GlassHalf + 8, GlassTop - Cap + 2, dot);
        foreach (var side in new[] { -1, 1 })
        {
            dot.Color = Outline;
            c.DrawRect(x + side * 46 - 3, top + Cap + 4, 7, 5, dot);
            dot.Color = tick < 6 ? MetalDark : tick >= FlashAt ? Green : beat / 6 % 2 == 0 ? Amber : MetalDark;
            c.DrawRect(x + side * 46 - 2, top + Cap + 5, 5, 3, dot);
        }
    }

    private static void TankBack(SKCanvas c, int x, int top, int bottom, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        if (bottom <= top + GlassTop) return;
        // Empty, it is the room behind it, darker where the glass turns away.
        dot.Color = p.Deep;
        c.DrawRect(x - GlassHalf, top + GlassTop, GlassHalf * 2, bottom - top - GlassTop, dot);
        dot.Color = p.Grid;
        for (var i = -1; i <= 1; i++) c.DrawRect(x + i * 32, top + GlassTop, 1, bottom - top - GlassTop, dot);
        dot.Color = ColorTheme.Current.Light ? p.Grid : p.Void;
        foreach (var (inset, w) in new[] { (0, 6), (8, 2) })
        {
            c.DrawRect(x - GlassHalf + inset, top + GlassTop, w, bottom - top - GlassTop, dot);
            c.DrawRect(x + GlassHalf - inset - w, top + GlassTop, w, bottom - top - GlassTop, dot);
        }
    }

    private static void Liquid(SKCanvas c, int x, int level, int foot, int beat, int tick, SKColor? lit, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        dot.Color = lit ?? p.Blue;
        c.DrawRect(x - GlassHalf + 1, level, GlassHalf * 2 - 2, foot - level, dot);
        if (lit is null)
        {
            // Darker along the glass, so the tank is round.
            dot.Color = p.Grid;
            foreach (var (inset, w) in new[] { (1, 5), (8, 2) })
            {
                c.DrawRect(x - GlassHalf + inset, level, w, foot - level, dot);
                c.DrawRect(x + GlassHalf - inset - w, level, w, foot - level, dot);
            }
        }
        // The surface, a thin oval seen from a little above, its near edge moving a pixel at a time.
        for (var row = -2; row <= 2; row++)
        {
            var half = GlassHalf - 1 - Math.Abs(row) switch { 0 => 0, 1 => 3, _ => 11 };
            dot.Color = row < 0 ? p.Cyan : p.Pale;
            c.DrawRect(x - half, level + row, half * 2, 1, dot);
        }
        for (var i = 0; i < 8; i++)
        {
            dot.Color = SKColors.White;
            c.DrawRect(x - 40 + (i * 23 + beat / 3 * 3) % 80, level - 1 + i % 3, 5, 1, dot);
        }
        if (tick >= DrainAt) return;
        for (var i = 0; i < 16; i++)
        {
            var speed = 1 + i % 2;
            var rise = (beat * speed + i * 29) % 104;
            var y = foot - 2 - rise;
            if (y < level + 3) continue;
            var bx = x - 48 + (int)(EvolutionScenePaint.Hash(i * 7 + 2) % 96) + (rise / 6 + i) % 2;
            var size = i % 4 == 0 ? 4 : i % 4 == 1 ? 3 : 2;
            dot.Color = p.Cyan;
            c.DrawRect(bx, y, size, size, dot);
            if (size < 3) continue;
            dot.Color = lit ?? p.Blue;
            c.DrawRect(bx + 1, y + 1, size - 2, size - 2, dot);
            dot.Color = SKColors.White;
            c.DrawRect(bx, y, 1, 1, dot);
        }
    }

    /// <summary>What the Pokémon will be made of, circling in the liquid until there is one.</summary>
    private static void Motes(SKCanvas c, int x, int foot, int level, int beat, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        var middle = foot - 46;
        var core = beat / 4 % 4;
        dot.Color = p.Cyan;
        c.DrawRect(x - 3 - core % 2, middle - 3 - core % 2, 7 + core % 2 * 2, 7 + core % 2 * 2, dot);
        dot.Color = SKColors.White;
        c.DrawRect(x - 2, middle - 2, 5, 5, dot);
        for (var i = 0; i < 26; i++)
        {
            var ring = i % 3;
            var turn = i * 2.4f + beat * (0.13f - ring * 0.03f);
            var reach = 14 + ring * 12 + (beat / 5 + i) % 3;
            var mx = x + (int)MathF.Round(MathF.Cos(turn) * reach);
            var my = middle + (int)MathF.Round(MathF.Sin(turn) * reach * 0.62f);
            if (my < level + 2) continue;
            dot.Color = MathF.Sin(turn) > 0.2f ? SKColors.White : ring == 2 ? p.Cyan : p.Pale;
            var size = MathF.Sin(turn) > 0.2f ? 3 : 2;
            c.DrawRect(mx, my, size, size, dot);
        }
    }

    private static void Creature(SKCanvas c, EvolutionMon mon, int x, int foot, int level, int tick, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        var left = x - mon.Width / 2;
        var head = foot - mon.Height;
        if (tick < FlashAt)
        {
            // Built row by row from its feet, the rows above the line still arriving in pieces.
            var built = Math.Min(mon.Height, (tick - BuildAt) * mon.Height / (FlashAt - BuildAt - 3));
            var line = foot - built;
            c.Save();
            c.ClipRect(new SKRect(left, line, left + mon.Width, foot));
            c.DrawImage(mon.Silhouette, left, head, Nearest);
            c.Restore();
            if (built >= mon.Height) return;
            for (var i = 0; i < 30; i++)
            {
                // Down out of the liquid to the row being laid.
                var age = (tick + i * 5) % 12;
                var tx = left + (int)(EvolutionScenePaint.Hash(i * 11 + tick / 12) % (uint)Math.Max(1, mon.Width));
                var sway = (12 - age) * ((int)(EvolutionScenePaint.Hash(i + 5) % 5) - 2);
                var y = line - (12 - age) * 4;
                var mx = Math.Clamp(tx + sway, x - GlassHalf + 3, x + GlassHalf - 6);
                if (y < level + 2) continue;
                dot.Color = age > 8 ? SKColors.White : age > 4 ? p.Pale : p.Cyan;
                var size = age > 8 ? 2 : 3;
                c.DrawRect(mx, y, size, size, dot);
            }
            dot.Color = SKColors.White;
            c.DrawRect(x - GlassHalf + 4, line - 1, GlassHalf * 2 - 8, 1, dot);
            dot.Color = p.Cyan;
            c.DrawRect(x - GlassHalf + 4, line, GlassHalf * 2 - 8, 1, dot);
            return;
        }
        if (tick < DrainAt)
        {
            c.DrawImage((tick - FlashAt) % 2 == 0 ? mon.Flash : mon.Silhouette, left, head, Nearest);
            return;
        }
        var r = tick - HopAt;
        var hop = r switch { 1 => 2, 2 => 4, 3 => 5, 4 => 4, 5 => 2, _ => 0 };
        var squash = r == 6;
        var w = squash ? (int)MathF.Round(mon.Width * 1.06f) : mon.Width;
        var h = squash ? (int)MathF.Round(mon.Height * 0.94f) : mon.Height;
        c.DrawImage(mon.Fade[Math.Clamp(4 - (tick - DrainAt) / 3, 0, 4)], SKRect.Create(0, 0, mon.Width, mon.Height),
            SKRect.Create(x - w / 2, foot - h - hop, w, h), Nearest, null);
    }

    private static void TankFront(SKCanvas c, int x, int top, int bottom, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        var y = top + GlassTop;
        if (bottom <= y) return;
        dot.Color = p.Pale;
        c.DrawRect(x - GlassHalf - 1, y, 1, bottom - y, dot);
        c.DrawRect(x + GlassHalf, y, 1, bottom - y, dot);
        c.DrawRect(x - GlassHalf - 1, bottom - 1, GlassHalf * 2 + 2, 1, dot);
        // Light on the glass: a tall streak and a short one, and one on the far side.
        dot.Color = SKColors.White;
        var tall = Math.Min(44, bottom - y - 8);
        if (tall <= 0) return;
        c.DrawRect(x - GlassHalf + 5, y + 5, 2, tall, dot);
        c.DrawRect(x - GlassHalf + 9, y + 5, 1, tall * 2 / 3, dot);
        c.DrawRect(x + GlassHalf - 6, y + 5 + tall / 2, 1, tall / 2, dot);
    }

    /// <summary>Steam let out where the glass leaves its base: it rolls along the floor both ways, thins and goes.</summary>
    private static void Steam(SKCanvas c, int x, int foot, int age, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        // The shaded undersides first, so the puffs read as one cloud.
        foreach (var under in new[] { true, false })
        foreach (var side in new[] { -1, 1 })
        for (var i = 0; i < 12; i++)
        {
            var t = age - i / 2;
            var life = 14 + (int)(EvolutionScenePaint.Hash(i + 3) % 8);
            if (t < 0 || t > life) continue;
            var radius = t < 2 ? 3 : t < life / 3 ? 6 - i % 3 : t < life * 2 / 3 ? 4 - i % 2 : t < life - 2 ? 2 : 1;
            var speed = 2 + (int)(EvolutionScenePaint.Hash(i * 7 + 1) % 4);
            var px = x + side * (GlassHalf - 6 + t * speed);
            var py = foot - 3 - (int)(EvolutionScenePaint.Hash(i * 5 + 9) % 7) - (i % 3 == 0 ? t : t / 4);
            dot.Color = under ? p.Pale : SKColors.White;
            Puff(c, px, py + (under ? 2 : 0), radius, dot);
        }
    }

    private static void Puff(SKCanvas c, int x, int y, int radius, SKPaint dot)
    {
        for (var row = -radius; row <= radius; row++)
        {
            var half = (int)MathF.Round(MathF.Sqrt((radius + 0.4f) * (radius + 0.4f) - row * row));
            c.DrawRect(x - half, y + row, half * 2 + 1, 1, dot);
        }
    }
}
