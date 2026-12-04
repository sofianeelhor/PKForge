using PKForge.Domain;
using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>Short pixel-art bursts over the park, in art pixels: sparks, a flame puff, frost,
/// bubbles, wisps, droplets, pollen, hearts, a coin, an egg, psychic rings.</summary>
public static class ParkEffects
{
    public const int Duration = 1400;

    /// <summary>How bright the zap's flash over the whole screen is now, 0 to 1.</summary>
    public static float Flash(IEnumerable<ParkEffect> effects, long time) => effects
        .Where(e => e.Kind == ParkEffectKind.Zap && time - e.At is >= 0 and < 160)
        .Select(e => 1 - (time - e.At) / 160f).DefaultIfEmpty(0).Max();

    public static void Draw(SKCanvas canvas, SKPaint paint, ParkEffect effect, long time)
    {
        var age = time - effect.At;
        if (age < 0 || age > Duration) return;
        var t = age / (float)Duration;
        float x = effect.X, y = effect.Y;
        byte Fade(float start = .6f) => (byte)(255 * Math.Clamp((1 - t) / (1 - start), 0, 1));
        void Dot(float px, float py, SKColor color, float size = 1)
        {
            paint.Color = color;
            canvas.DrawRect(MathF.Round(px), MathF.Round(py), size, size, paint);
        }
        switch (effect.Kind)
        {
            case ParkEffectKind.Zap:
                // Zigzag sparks flickering out from the body.
                for (var i = 0; i < 6; i++)
                {
                    if ((age / 70 + i) % 3 == 0) continue;
                    var angle = i * MathF.PI / 3 + age / 300f;
                    float px = x + MathF.Cos(angle) * 9, py = y + MathF.Sin(angle) * 7;
                    var color = new SKColor(255, 240, 90, Fade());
                    Dot(px, py, color); Dot(px + 1, py + 1, color); Dot(px, py + 2, color); Dot(px + 1, py + 3, color);
                    Dot(px - 1, py - 1, new SKColor(255, 255, 230, Fade()));
                }
                break;
            case ParkEffectKind.Burn:
                for (var i = 0; i < 5; i++)
                {
                    var rise = (t * 14 + i * 3) % 14;
                    float px = x - 6 + i * 3 + MathF.Sin(age / 120f + i) * 1.5f, py = y + 4 - rise;
                    Dot(px, py, new SKColor(255, 150, 40, Fade()), 2);
                    Dot(px, py - 2, new SKColor(255, 220, 90, Fade()));
                }
                break;
            case ParkEffectKind.Frost:
                for (var i = 0; i < 6; i++)
                {
                    var angle = i * MathF.PI / 3;
                    var r = 4 + t * 12;
                    float px = x + MathF.Cos(angle) * r, py = y + MathF.Sin(angle) * r * .7f;
                    var color = new SKColor(210, 240, 255, Fade());
                    Dot(px, py, color); Dot(px - 1, py, color); Dot(px + 1, py, color); Dot(px, py - 1, color); Dot(px, py + 1, color);
                }
                break;
            case ParkEffectKind.Poison:
                for (var i = 0; i < 5; i++)
                {
                    var rise = (t * 16 + i * 4) % 16;
                    float px = x - 6 + i * 3, py = y + 2 - rise;
                    Dot(px, py, new SKColor(170, 90, 200, Fade()), (i % 2) + 1);
                }
                break;
            case ParkEffectKind.Ghost or ParkEffectKind.Scare:
                for (var i = 0; i < 4; i++)
                {
                    var angle = i * MathF.PI / 2 + age / 250f;
                    var r = 6 + t * 10;
                    Dot(x + MathF.Cos(angle) * r, y + MathF.Sin(angle) * r * .6f, new SKColor(150, 110, 210, Fade()), 2);
                }
                break;
            case ParkEffectKind.Splash:
                for (var i = 0; i < 6; i++)
                {
                    var dx = (i - 2.5f) * 3;
                    var h = MathF.Sin(t * MathF.PI) * (8 + i % 3 * 3);
                    Dot(x + dx * (1 + t), y + 8 - h, new SKColor(120, 190, 255, Fade()));
                }
                break;
            case ParkEffectKind.Pollen:
                for (var i = 0; i < 8; i++)
                    Dot(x - 8 + i * 2 + MathF.Sin(age / 200f + i) * 2, y - t * 10 + i % 3 * 2, new SKColor(220, 230, 90, Fade()));
                break;
            case ParkEffectKind.Sting or ParkEffectKind.Bite:
                for (var i = 0; i < 4; i++)
                {
                    var angle = -MathF.PI / 2 + (i - 1.5f) * .5f;
                    var r = 8 + t * 6;
                    float px = x + MathF.Cos(angle) * r, py = y - 4 + MathF.Sin(angle) * r;
                    var color = new SKColor(255, 255, 255, Fade());
                    Dot(px, py, color); Dot(px + MathF.Cos(angle), py + MathF.Sin(angle), color);
                }
                break;
            case ParkEffectKind.Lick:
                for (var i = 0; i < 3; i++) Dot(x - 4 + i * 4, y + t * 8 + i, new SKColor(255, 150, 190, Fade()), 2);
                break;
            case ParkEffectKind.Psychic:
                for (var ring = 0; ring < 2; ring++)
                {
                    var r = (t * 40 + ring * 12) % 40;
                    paint.Color = new SKColor(240, 120, 200, (byte)(200 * (1 - r / 40)));
                    paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = 1;
                    canvas.DrawOval(x, y + 6, r, r * .5f, paint);
                    paint.Style = SKPaintStyle.Fill;
                }
                break;
            case ParkEffectKind.Hearts:
                for (var i = 0; i < 3; i++)
                {
                    var rise = t * 14 + i * 2;
                    float px = x - 6 + i * 6, py = y - 2 - rise;
                    var color = new SKColor(230, 80, 110, Fade(.4f));
                    Dot(px, py, color); Dot(px + 2, py, color); Dot(px, py + 1, color, 3); Dot(px + 1, py + 2, color);
                }
                break;
            case ParkEffectKind.Rustle:
                // Leaves shake loose where something is hiding.
                for (var i = 0; i < 6; i++)
                {
                    var wobble = MathF.Sin(age / 60f + i * 1.3f) * 3;
                    Dot(x - 7 + i * 3 + wobble, y - 2 + (i % 2) * 3 + t * 6, new SKColor(110, 190, 80, Fade()), 2);
                }
                break;
            case ParkEffectKind.Gust:
            {
                // Wings beating at the ground: streaks of wind blown out to both sides and a little
                // dust, at the feet, over in half the usual time.
                var g = Math.Clamp(t * 2, 0, 1);
                var alpha = (byte)(220 * (1 - g));
                for (var side = -1; side <= 1; side += 2)
                    for (var i = 0; i < 3; i++)
                    {
                        var reach = 5 + g * (10 + i * 4);
                        paint.Color = new SKColor(236, 240, 246, alpha);
                        canvas.DrawRect(MathF.Round(x + side * reach - (side < 0 ? 4 : 0)), MathF.Round(y - 1 - i * 2 + g * i), 4, 1, paint);
                    }
                for (var i = 0; i < 6; i++)
                    Dot(x + (i - 2.5f) * (2 + g * 4), y - MathF.Sin(g * MathF.PI) * (2 + i % 3), new SKColor(150, 132, 104, alpha), 1);
                break;
            }
            case ParkEffectKind.Dirt:
                for (var i = 0; i < 8; i++)
                {
                    var dx = (i - 3.5f) * 2.2f;
                    var h = MathF.Sin(Math.Min(1, t * 1.6f) * MathF.PI) * (6 + i % 3 * 3);
                    Dot(x + dx * (1 + t * 1.5f), y + 10 - h, new SKColor(120, 85, 50, Fade()), i % 2 + 1);
                }
                break;
            case ParkEffectKind.Sparkle:
                for (var i = 0; i < 5; i++)
                {
                    var angle = i * MathF.PI * 2 / 5 + t * 2;
                    var r = 5 + t * 9;
                    float px = x + MathF.Cos(angle) * r, py = y + MathF.Sin(angle) * r * .7f;
                    var color = new SKColor(255, 250, 200, Fade());
                    Dot(px, py, color); Dot(px - 1, py, color); Dot(px + 1, py, color); Dot(px, py - 1, color); Dot(px, py + 1, color);
                }
                break;
            case ParkEffectKind.Shine:
                // The shiny stars of the games: three four-pointed stars that open and close one
                // after the other around the Pokémon.
                for (var i = 0; i < 3; i++)
                {
                    var local = Math.Clamp(t * 3 - i * .5f, 0, 1);
                    var size = MathF.Round(MathF.Sin(local * MathF.PI) * 3);
                    if (size <= 0) continue;
                    float sx = x + (i - 1) * 8, sy = y - 4 + (i == 1 ? -6 : 2);
                    var color = new SKColor(255, 255, 230, 240);
                    for (var d = -size; d <= size; d++) { Dot(sx + d, sy, color); Dot(sx, sy + d, color); }
                    Dot(sx - 1, sy - 1, color); Dot(sx + 1, sy - 1, color); Dot(sx - 1, sy + 1, color); Dot(sx + 1, sy + 1, color);
                }
                break;
            case ParkEffectKind.Teleport:
            {
                // A ring of light closing in, then a white flash and a few sparks.
                var r = MathF.Max(0, 14 * (1 - t * 2.2f));
                for (var i = 0; i < 12 && r > 0; i++)
                {
                    var angle = i * MathF.PI / 6 + t * 6;
                    Dot(x + MathF.Cos(angle) * r, y + MathF.Sin(angle) * r * .7f, new SKColor(220, 200, 255, Fade(.2f)));
                }
                if (t is > .4f and < .55f)
                    for (var dy = -8; dy <= 4; dy++) Dot(x, y + dy, new SKColor(255, 255, 255, 230));
                for (var i = 0; i < 4 && t > .45f; i++)
                    Dot(x + MathF.Cos(i * 1.7f) * (4 + t * 12), y + MathF.Sin(i * 1.7f) * (3 + t * 8), new SKColor(255, 240, 255, Fade()));
                break;
            }
            case ParkEffectKind.Smoke:
                // Puffs of violet smoke drifting up and spreading.
                for (var i = 0; i < 7; i++)
                {
                    var rise = t * (8 + i % 3 * 4);
                    float px = x + (i - 3) * 2.5f * (1 + t), py = y + 4 - rise;
                    var color = new SKColor(120, 80, 150, (byte)(Fade(.3f) * .8f));
                    Dot(px, py, color, 2); Dot(px + 1, py - 1, color);
                }
                break;
            case ParkEffectKind.Wave:
                // Rings of white water spreading wide over the surface.
                for (var ring = 0; ring < 3; ring++)
                {
                    var r = 6 + t * 26 + ring * 6;
                    for (var i = 0; i < 20; i++)
                    {
                        var angle = i * MathF.PI / 10;
                        Dot(x + MathF.Cos(angle) * r, y + 6 + MathF.Sin(angle) * r * .35f, new SKColor(220, 240, 255, Fade(.3f)));
                    }
                }
                break;
            case ParkEffectKind.Barrier:
            {
                // A pale psychic wall, a curve of light that shimmers and fades.
                for (var i = -6; i <= 6; i++)
                {
                    var shimmer = (age / 60 + i) % 4 == 0 ? 60 : 0;
                    var color = new SKColor(255, 190, 230, (byte)Math.Max(0, Fade(.5f) - shimmer));
                    Dot(x + i * 1.5f, y - 10 - MathF.Abs(i) * .6f, color);
                    Dot(x + i * 1.5f, y - 4 - MathF.Abs(i) * .3f, color);
                }
                break;
            }
            case ParkEffectKind.Nightmare:
                // A slow dark swirl over a sleeper's head.
                for (var i = 0; i < 8; i++)
                {
                    var angle = i * MathF.PI / 4 + t * 5;
                    var r = 4 + i % 2 * 2;
                    Dot(x + MathF.Cos(angle) * r, y - 6 + MathF.Sin(angle) * r * .6f, new SKColor(60, 30, 80, Fade(.4f)), 2);
                }
                break;
            case ParkEffectKind.Aura:
                // Blue aura flickering up around the body.
                for (var i = 0; i < 8; i++)
                {
                    if ((age / 90 + i) % 2 == 0) continue;
                    float px = x + (i - 3.5f) * 2, py = y + 4 - (i * 7 % 5) - t * 10;
                    Dot(px, py, new SKColor(90, 170, 255, Fade(.4f))); Dot(px, py - 1, new SKColor(170, 220, 255, Fade(.4f)));
                }
                break;
            case ParkEffectKind.Crackle:
                // A couple of little sparks off the cheeks, no flash.
                for (var i = 0; i < 3; i++)
                {
                    if ((age / 80 + i) % 2 == 0) continue;
                    float px = x + (i == 0 ? -6 : i == 1 ? 6 : 0), py = y - 2 - i;
                    var color = new SKColor(255, 240, 90, Fade());
                    Dot(px, py, color); Dot(px + 1, py + 1, color); Dot(px, py + 2, color);
                }
                break;
            case ParkEffectKind.Spray:
                // A jet of droplets bursting out and falling.
                for (var i = 0; i < 9; i++)
                {
                    var spread = (i - 4) * 1.4f;
                    float px = x + spread * (1 + t * 3), py = y - 8 * MathF.Sin(MathF.Min(1, t * 2) * MathF.PI) + t * 8 + MathF.Abs(spread) * .5f;
                    Dot(px, py, new SKColor(150, 210, 255, Fade(.5f)));
                }
                break;
            case ParkEffectKind.Miss:
                // A small puff where the player looked: nothing there.
                for (var i = 0; i < 4; i++)
                {
                    var angle = i * MathF.PI / 2 + .4f;
                    Dot(x + MathF.Cos(angle) * (2 + t * 6), y + MathF.Sin(angle) * (2 + t * 4), new SKColor(240, 240, 240, Fade(.3f)));
                }
                break;
            case ParkEffectKind.Coin or ParkEffectKind.Egg:
            {
                var h = MathF.Sin(Math.Min(1, t * 2) * MathF.PI) * 10;
                float px = x - 1, py = y - 6 - h;
                var (body, shine) = effect.Kind == ParkEffectKind.Coin
                    ? (new SKColor(240, 190, 50, Fade()), new SKColor(255, 245, 180, Fade()))
                    : (new SKColor(250, 245, 230, Fade()), new SKColor(255, 255, 255, Fade()));
                Dot(px, py, body, 3); Dot(px - 1, py + 1, body); Dot(px + 3, py + 1, body); Dot(px, py + 3, body, 3);
                if (effect.Kind == ParkEffectKind.Egg) Dot(px, py - 1, body, 3);
                Dot(px, py, shine);
                if ((age / 100) % 2 == 0) { Dot(px + 5, py - 3, shine); Dot(px - 3, py - 2, shine); }
                break;
            }
            default:
                DrawLegend(canvas, paint, effect, age);
                break;
        }
    }

    // ── The legends' effects: everything in whole pixels and in steps, no smooth fades ──────────

    // Opacity in four steps over the effect's life (full, then three steps down).
    private static byte Stepped(long age, long span) => (age * 4 / Math.Max(1, span)) switch { 0 or 1 => 255, 2 => 170, _ => 90 };

    private static void DrawLegend(SKCanvas canvas, SKPaint paint, ParkEffect effect, long age)
    {
        float x = MathF.Round(effect.X), y = MathF.Round(effect.Y);
        var alpha = Stepped(age, Duration);
        void Dot(float px, float py, SKColor color, float size = 1)
        {
            paint.Color = color.WithAlpha(alpha);
            canvas.DrawRect(MathF.Round(px), MathF.Round(py), size, size, paint);
        }
        // The frame of a short flip-book: 70 ms a frame.
        var frame = (int)(age / 70);
        switch (effect.Kind)
        {
            case ParkEffectKind.Quake:
                // Dust kicked up off the ground at both sides, in hops; cracks for a moment.
                for (var i = 0; i < 4; i++)
                {
                    var reach = 6 + Math.Min(frame, 8) * 2 + i * 3;
                    var hop = (frame + i) % 3 == 0 ? 2 : (frame + i) % 3 == 1 ? 1 : 0;
                    Dot(x - reach, y - hop, new SKColor(150, 120, 84), 2);
                    Dot(x + reach - 1, y - hop, new SKColor(150, 120, 84), 2);
                }
                if (frame < 8)
                {
                    var crack = new SKColor(60, 44, 30);
                    for (var i = 0; i < 4 + frame; i++) { Dot(x - 2 - i, y + 1 + i % 2, crack); Dot(x + 2 + i, y + 2 - i % 2, crack); }
                }
                break;
            case ParkEffectKind.Streak:
            {
                // Straight down out of the sky: a green column with yellow dashes running down it,
                // then rings of dust on the ground where it lands.
                SKColor green = new(64, 168, 80), dark = new(30, 96, 52), yellow = new(248, 214, 64);
                if (frame < 16)
                {
                    for (var dy = -160; dy < 0; dy += 2)
                    {
                        Dot(x - 2, y + dy, dark); Dot(x - 1, y + dy, green, 3); Dot(x - 1, y + dy + 1, green, 3);
                        if ((dy / 2 + frame * 3) % 9 == 0) { Dot(x - 4, y + dy, yellow); Dot(x + 3, y + dy - 3, yellow); }
                        if ((dy / 2 - frame * 4) % 11 == 0) Dot(x, y + dy, yellow, 1);
                    }
                }
                if (frame >= 14)
                {
                    var r = 6 + (frame - 14) * 4;
                    for (var i = 0; i < 16; i++)
                    {
                        var angle = i * MathF.PI / 8;
                        Dot(x + MathF.Cos(angle) * r, y + 10 + MathF.Sin(angle) * r * .4f, i % 2 == 0 ? green : yellow, 2);
                    }
                }
                break;
            }
            case ParkEffectKind.Rift:
            {
                // A tear in the air, opening then closing, with dark shards flung out of it.
                SKColor black = new(20, 10, 30), red = new(200, 40, 60), violet = new(110, 60, 160);
                var open = frame < 10 ? Math.Min(frame, 4) : Math.Max(0, 14 - frame);
                for (var dy = -18; dy <= 8; dy++)
                {
                    var jag = (dy * 7 & 3) - 1;
                    var half = open * (1 - MathF.Abs(dy + 5) / 14f);
                    if (half <= 0) continue;
                    Dot(x + jag - half, y + dy, black, MathF.Max(1, MathF.Round(half * 2)));
                    Dot(x + jag - half - 1, y + dy, red); Dot(x + jag + half, y + dy, red);
                }
                for (var i = 0; i < 6; i++)
                {
                    var angle = i * MathF.PI / 3 + .5f;
                    var r = 4 + frame * 2;
                    Dot(x + MathF.Cos(angle) * r, y - 5 + MathF.Sin(angle) * r * .7f, i % 2 == 0 ? violet : black, 2);
                }
                break;
            }
            case ParkEffectKind.Glaciate:
            {
                // A sudden cold: ice crystals spread over the ground in a ring, snow falling.
                SKColor ice = new(210, 240, 255), blue = new(120, 180, 240);
                var r = 6 + Math.Min(frame, 10) * 3;
                for (var i = 0; i < 12; i++)
                {
                    var angle = i * MathF.PI / 6;
                    float px = x + MathF.Cos(angle) * r, py = y + 10 + MathF.Sin(angle) * r * .45f;
                    Dot(px, py, ice); Dot(px - 1, py, blue); Dot(px + 1, py, blue); Dot(px, py - 1, blue); Dot(px, py + 1, blue);
                }
                for (var i = 0; i < 10; i++)
                    Dot(x - 20 + i * 4 + (i * 5 % 3), y - 24 + (frame * 2 + i * 7) % 34, ice);
                break;
            }
            case ParkEffectKind.Rainbow:
            {
                // Feathers of every colour, falling and swaying, one pixel step at a time.
                SKColor[] colors = [new(230, 60, 50), new(245, 150, 40), new(250, 220, 60), new(90, 190, 80), new(70, 150, 230), new(150, 90, 200), new(255, 255, 240)];
                for (var i = 0; i < 14; i++)
                {
                    var sway = (frame / 2 + i) % 4 is 0 or 1 ? 1 : -1;
                    float px = x - 26 + i * 4 + sway, py = y - 46 + (frame * 3 + i * 11) % 50;
                    Dot(px, py, colors[i % colors.Length], 2); Dot(px + sway, py + 2, colors[i % colors.Length]);
                }
                break;
            }
            case ParkEffectKind.Mind:
            {
                // Three rings, knowledge, emotion and willpower, spreading out one after another.
                SKColor[] colors = [new(250, 220, 70), new(250, 130, 180), new(90, 160, 250)];
                for (var ring = 0; ring < 3; ring++)
                {
                    var r = (frame - ring * 3) * 4;
                    if (r <= 0) continue;
                    for (var i = 0; i < 20; i++)
                    {
                        var angle = i * MathF.PI / 10;
                        Dot(x + MathF.Cos(angle) * r, y + 8 + MathF.Sin(angle) * r * .5f, colors[ring], 2);
                    }
                }
                break;
            }
        }
    }

    /// <summary>How far the screen is shaken now by a quake within the view, in whole art
    /// pixels: a few short jolts that die away.</summary>
    public static (int X, int Y) Shake(IEnumerable<ParkEffect> effects, long time, SKRect visible)
    {
        (int, int)[] jolts = [(2, 0), (-2, 1), (1, -1), (-2, 0), (2, 1), (-1, -1), (1, 0), (-1, 1), (1, 0), (0, -1), (1, 0), (-1, 0)];
        foreach (var effect in effects)
        {
            var age = time - effect.At;
            if (effect.Kind != ParkEffectKind.Quake || age is < 0 or >= 600 || !visible.Contains(effect.X, effect.Y)) continue;
            var (dx, dy) = jolts[age / 50];
            // The last jolts are half as strong.
            return age < 300 ? (dx, dy) : (Math.Sign(dx), Math.Sign(dy));
        }
        return (0, 0);
    }

    /// <summary>The whole screen flashing for a legend within the view, in three steps: its colour
    /// and opacity now (transparent when nothing flashes).</summary>
    public static SKColor ScreenFlash(IEnumerable<ParkEffect> effects, long time, SKRect visible)
    {
        foreach (var effect in effects)
        {
            var (color, from) = effect.Kind switch
            {
                // Rayquaza touching down, at the end of its streak.
                ParkEffectKind.Streak => (new SKColor(250, 255, 235), 1000L),
                ParkEffectKind.Rift => (new SKColor(40, 10, 60), 0L),
                ParkEffectKind.Glaciate => (new SKColor(225, 245, 255), 0L),
                ParkEffectKind.Rainbow => (new SKColor(255, 240, 205), 0L),
                ParkEffectKind.Mind => (new SKColor(255, 200, 235), 0L),
                _ => (SKColors.Transparent, -1L)
            };
            var age = time - effect.At - from;
            if (from < 0 || age is < 0 or >= 240 || !visible.Contains(effect.X, effect.Y)) continue;
            return color.WithAlpha((byte)(age < 80 ? 170 : age < 160 ? 110 : 50));
        }
        return SKColors.Transparent;
    }
}
