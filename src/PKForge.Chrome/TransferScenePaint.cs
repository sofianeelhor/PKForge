using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// A game's cartridge in art pixels, as Home's shelf shows it: the save's plastic, the dark
/// contact strip on top and the game's own label. Built when a transfer lands, never per frame.
/// </summary>
public sealed class CartridgeArt : IDisposable
{
    public const int Width = 52;
    public const int Height = 58;
    /// <summary>The contact strip's height: Pokémon come out of it and go in through it.</summary>
    internal const int Strip = 8;

    internal readonly SKImage Colour;
    internal readonly SKImage Flash;

    /// <param name="plastic">The save's colour on the shelf.</param>
    /// <param name="label">The game's label art, or null for a game without one (a Poké Ball stands in).</param>
    public CartridgeArt(SKColor plastic, SKBitmap? label)
    {
        Colour = Paint(plastic, label, flash: false);
        Flash = Paint(plastic, label, flash: true);
    }

    private static SKImage Paint(SKColor plastic, SKBitmap? label, bool flash)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        using var dot = new SKPaint { IsAntialias = false };
        var t = ColorTheme.Current;
        var body = plastic.WithAlpha(255);
        Chamfered(c, new SKRectI(0, 0, Width, Height), 3, PksmPaint.Mix(body, SKColors.Black, 0.62f), dot);
        Chamfered(c, new SKRectI(1, 1, Width - 1, Height - 1), 2, body, dot);
        // Light from the top left, as on the box's own tiles.
        dot.Color = PksmPaint.Mix(body, SKColors.White, 0.34f);
        c.DrawRect(1, Strip + 2, 1, Height - Strip - 6, dot);
        c.DrawRect(1, Strip + 1, Width - 2, 1, dot);
        dot.Color = PksmPaint.Mix(body, SKColors.Black, 0.28f);
        c.DrawRect(3, Height - 3, Width - 6, 2, dot);
        c.DrawRect(Width - 3, Strip + 2, 2, Height - Strip - 5, dot);
        // The contact strip, its pins a step lighter.
        Chamfered(c, new SKRectI(1, 1, Width - 1, Strip + 1), 2, t.Void, dot);
        dot.Color = PksmPaint.Mix(body, t.Void, 0.45f);
        for (var x = 7; x < Width - 8; x += 5) c.DrawRect(x, 3, 3, 4, dot);
        // The label in its frame.
        var sticker = new SKRectI(6, Strip + 4, Width - 6, Height - 6);
        Chamfered(c, sticker, 1, PksmPaint.Mix(body, SKColors.Black, 0.62f), dot);
        var art = new SKRectI(sticker.Left + 1, sticker.Top + 1, sticker.Right - 1, sticker.Bottom - 1);
        dot.Color = flash ? SKColors.White : t.Deep;
        c.DrawRect(art, dot);
        if (!flash)
        {
            if (label is not null) Label(c, label, art);
            else Ball(c, art.MidX, art.MidY, t, dot);
        }
        return surface.Snapshot();
    }

    private static void Chamfered(SKCanvas c, SKRectI r, int corner, SKColor colour, SKPaint dot)
    {
        dot.Color = colour;
        for (var i = 0; i < corner; i++)
        {
            var inset = corner - i;
            c.DrawRect(r.Left + inset, r.Top + i, r.Width - inset * 2, 1, dot);
            c.DrawRect(r.Left + inset, r.Bottom - 1 - i, r.Width - inset * 2, 1, dot);
        }
        c.DrawRect(r.Left, r.Top + corner, r.Width, r.Height - corner * 2, dot);
    }

    /// <summary>The whole label, its own proportions kept, brought down to art pixels.</summary>
    private static void Label(SKCanvas c, SKBitmap label, SKRectI area)
    {
        var fit = Math.Min(area.Width / (float)label.Width, area.Height / (float)label.Height);
        var w = Math.Max(1, (int)MathF.Round(label.Width * fit));
        var h = Math.Max(1, (int)MathF.Round(label.Height * fit));
        using var image = SKImage.FromBitmap(label);
        c.DrawImage(image, SKRect.Create(0, 0, label.Width, label.Height),
            SKRect.Create(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
    }

    private static void Ball(SKCanvas c, int x, int y, ColorTheme t, SKPaint dot)
    {
        for (var row = -10; row <= 10; row++)
        {
            var half = (int)MathF.Round(MathF.Sqrt(10.5f * 10.5f - row * row));
            dot.Color = t.Cyan;
            c.DrawRect(x - half, y + row, half * 2, 1, dot);
            if (Math.Abs(row) is < 2 or > 9) continue;
            dot.Color = row < 0 ? t.Blue : t.Grid;
            c.DrawRect(x - half + 1, y + row, half * 2 - 2, 1, dot);
        }
        dot.Color = t.Cyan;
        c.DrawRect(x - 3, y - 3, 6, 6, dot);
        dot.Color = t.Deep;
        c.DrawRect(x - 1, y - 1, 2, 2, dot);
    }

    public void Dispose()
    {
        Colour.Dispose();
        Flash.Dispose();
    }
}

/// <summary>What a transfer did, and so which scene plays.</summary>
public enum TransferSceneKind
{
    /// <summary>It left one game for another.</summary>
    Move,
    /// <summary>It is in both games now: it splits in two, one goes back, one crosses.</summary>
    Copy,
    /// <summary>It is twice in the same game: it splits in two over the one cartridge, both go back in.</summary>
    Duplicate,
}

/// <summary>
/// The transfer between games, played once it has been written: the evolution scene's stage opens
/// with the two cartridges on their bases, the Pokémon rises out of its own game's contacts, hops
/// across and goes down into the other, whose label blinks as it lands; then the line says what
/// happened. A copy splits in two first. A group goes one after another. Drawn in art pixels,
/// stepped at 30 frames a second, never tweened, in the theme's colours.
/// </summary>
public static class TransferScenePaint
{
    /// <summary>The most Pokémon the scene shows (a split takes longer); a bigger group still goes, the rest unseen.</summary>
    public static int MaxMembers(TransferSceneKind kind) => kind == TransferSceneKind.Move ? 6 : 3;

    private const int BandHeight = 114;
    private const int PlateHeight = 17;

    /// <summary>
    /// The whole step art pixels are drawn at on a canvas this size: bigger than the evolution
    /// scene's (×7 on a 1080 p screen), as box icons are smaller than fronts.
    /// </summary>
    public static int ScaleFor(int pixelWidth, int pixelHeight) =>
        Math.Max(1, Math.Min((int)MathF.Round(pixelHeight / 154f), pixelWidth / 220));

    private const int ArriveAt = 3;
    private const int StartAt = 13;
    private const int Rise = 8;
    private const int Stand = 4;
    private const int Split = 12;
    private const int Hop = 12;
    private const int Sink = 6;
    /// <summary>How long the scene stays on its line once the last one has landed.</summary>
    private const int Rest = 40;
    private const int LettersPerFrame = 3;
    private const int Apart = 18;
    private static readonly int[] Rising = [3, 7, 11, 16, 21, 25, 28, 30];
    private static readonly int[] Parting = [1, 2, 4, 7, 10, 13, 15, 17, 18, 18, 18, 18];
    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);

    private static int Trip(TransferSceneKind kind) => Rise + Stand + (kind == TransferSceneKind.Move ? 0 : Split) + Hop + Sink;

    // The next one starts rising once the one before has left the cartridge it stood on, its twin gone down.
    private static int Stagger(TransferSceneKind kind) => kind == TransferSceneKind.Move ? 8 : Split + (kind == TransferSceneKind.Copy ? 10 : 18);

    private static int LandAt(TransferSceneKind kind, int index) => StartAt + index * Stagger(kind) + Trip(kind);

    /// <summary>How many frames the scene lasts for <paramref name="count"/> Pokémon (83 for one moved: 2.8 s).</summary>
    public static int Length(TransferSceneKind kind, int count) => LandAt(kind, Math.Clamp(count, 1, MaxMembers(kind)) - 1) + Rest;

    /// <summary>
    /// Draws frame <paramref name="tick"/> on an art canvas (see <see cref="ScaleFor"/>).
    /// <paramref name="to"/> is not used by a duplicate. Returns where the line goes once it shows.
    /// </summary>
    public static EvolutionCaption? Draw(SKCanvas c, int width, int height, TransferSceneKind kind, CartridgeArt from, CartridgeArt? to,
        IReadOnlyList<PortalMon> members, int letters, int tick, SKPaint dot)
    {
        if (tick < 0 || members.Count == 0) return null;
        var p = EvolutionScenePaint.Palette.Current();
        var ceiling = Math.Max(2, (height - BandHeight - 5 - PlateHeight) / 2);
        var band = new SKRectI(0, ceiling, width, ceiling + BandHeight);
        var plateWidth = Math.Min(width - 12, 212);
        var plate = new SKRectI((width - plateWidth) / 2, band.Bottom + 5, (width + plateWidth) / 2, band.Bottom + 5 + PlateHeight);
        EvolutionScenePaint.Band(c, width, height, band, p, tick, null, dot);
        if (tick < ArriveAt) return null;

        var count = Math.Min(members.Count, MaxMembers(kind));
        var alone = kind == TransferSceneKind.Duplicate || to is null;
        var reach = Math.Min(80, width / 2 - CartridgeArt.Width / 2 - 14);
        var leftX = alone ? width / 2 : width / 2 - reach;
        var rightX = alone ? leftX : width / 2 + reach;
        var floor = band.Top + 102;

        // The cartridges come in from their own sides in six steps.
        var slide = Math.Max(0, 5 - (tick - ArriveAt)) * 22;
        if (!alone) Arrows(c, leftX + 42, rightX - 42, floor - 26, tick < LandAt(kind, count - 1) ? tick : -1, p, dot);

        // It shakes as its Pokémon stirs, and drops a pixel under one that lands.
        var shake = tick is >= StartAt - 4 and < StartAt ? tick % 2 == 0 ? 1 : -1 : 0;
        var (leftDrop, leftFlash, rightDrop, rightFlash) = (0, false, 0, false);
        for (var i = 0; i < count; i++)
        {
            var landed = tick - LandAt(kind, i);
            var drop = landed switch { -1 or 2 => 1, 0 or 1 => 2, _ => 0 };
            var flash = landed is 0 or 1;
            if (alone) (leftDrop, leftFlash) = (Math.Max(leftDrop, drop), leftFlash || flash);
            else (rightDrop, rightFlash) = (Math.Max(rightDrop, drop), rightFlash || flash);
            // The one that stayed is home again before its twin lands.
            if (kind != TransferSceneKind.Copy) continue;
            var back = tick - (LandAt(kind, i) - Hop + 6);
            leftDrop = Math.Max(leftDrop, back is 0 or 1 ? 1 : 0);
        }
        var top = floor - CartridgeArt.Height;
        // Behind the cartridges: whatever is still inside shows only above the contacts.
        for (var i = count - 1; i >= 0; i--)
            Member(c, members[i], kind, tick - StartAt - i * Stagger(kind), alone, leftX, rightX, top, band.Top, p, dot);
        Cart(c, from, leftX - (alone ? 0 : slide) + shake, top + leftDrop, leftFlash);
        Dock(c, leftX - (alone ? 0 : slide), floor, leftFlash, p, dot);
        if (!alone)
        {
            Cart(c, to!, rightX + slide, top + rightDrop, rightFlash);
            Dock(c, rightX + slide, floor, rightFlash, p, dot);
        }

        for (var i = 0; i < count; i++) Burst(c, alone ? leftX : rightX, top, tick - LandAt(kind, i), i, p, dot);

        var said = tick - LandAt(kind, count - 1);
        if (said < 0) return null;
        EvolutionScenePaint.Plate(c, plate, p, dot);
        return new EvolutionCaption(plate, Math.Clamp((said - 1) * LettersPerFrame, 0, letters));
    }

    private static void Cart(SKCanvas c, CartridgeArt art, int x, int top, bool flash) =>
        c.DrawImage(flash ? art.Flash : art.Colour, x - CartridgeArt.Width / 2, top);

    /// <summary>The dock a cartridge stands in; its lamp lights when a Pokémon lands.</summary>
    private static void Dock(SKCanvas c, int x, int floor, bool lit, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        dot.Color = p.Void;
        c.DrawRect(x - 34, floor - 5, 68, 11, dot);
        c.DrawRect(x - 35, floor - 4, 70, 9, dot);
        dot.Color = p.Grid;
        c.DrawRect(x - 34, floor - 4, 68, 9, dot);
        dot.Color = p.Blue;
        c.DrawRect(x - 33, floor - 4, 66, 1, dot);
        dot.Color = p.Deep;
        c.DrawRect(x - 34, floor + 2, 68, 3, dot);
        dot.Color = lit ? SKColors.White : p.Cyan;
        c.DrawRect(x - 3, floor - 1, 6, 2, dot);
    }

    /// <summary>The way they go: pixel chevrons between the cartridges, lit one after another until the last has landed.</summary>
    private static void Arrows(SKCanvas c, int left, int right, int y, int tick, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        const int step = 14;
        var count = (right - left) / step;
        if (count < 1) return;
        var start = (left + right) / 2 - (count - 1) * step / 2 - 2;
        var lit = tick < 0 ? -9 : tick / 3 % (count + 2);
        for (var i = 0; i < count; i++)
        {
            dot.Color = i == lit ? p.Pale : i == lit - 1 ? p.Cyan : p.Grid;
            for (var row = -4; row <= 4; row++) c.DrawRect(start + i * step + 4 - Math.Abs(row), y + row, 2, 1, dot);
        }
    }

    private static void Member(SKCanvas c, PortalMon mon, TransferSceneKind kind, int k, bool alone, int leftX, int rightX, int top, int ceiling,
        EvolutionScenePaint.Palette p, SKPaint dot)
    {
        if (k < 0 || k >= Trip(kind)) return;
        var stand = top + 1; // feet on the cartridge's top edge
        if (k < Rise)
        {
            // Out of the contacts as light, its colours coming back in flat steps.
            var image = k < 3 ? mon.Flash : mon.Fade[Math.Clamp(7 - k, 0, 4)];
            Icon(c, mon, image, leftX, stand + 30 - Rising[k], clipBelow: top + 3);
            Light(c, leftX, top, k, p, dot);
            return;
        }
        k -= Rise;
        if (k < Stand)
        {
            Icon(c, mon, mon.Fade[0], leftX, stand - (k is 1 or 2 ? 2 : 0));
            return;
        }
        k -= Stand;
        var from = leftX;
        if (kind != TransferSceneKind.Move)
        {
            if (k < Split)
            {
                // White, then two of it drawing apart, rows a pixel off in turn until they are whole.
                var apart = Parting[k];
                var image = k < 5 ? mon.Flash : k < 9 ? mon.Fade[Math.Clamp(10 - k, 1, 4)] : mon.Fade[0];
                var torn = k is >= 1 and < 7;
                Icon(c, mon, image, leftX - apart, stand, torn: torn, tick: k);
                Icon(c, mon, image, leftX + apart, stand, torn: torn, tick: k + 1);
                return;
            }
            k -= Split;
            // The first of the pair steps back over its own cartridge and goes down.
            if (k < 4) Icon(c, mon, mon.Fade[0], leftX - Apart + (k + 1) * Apart / 4, stand - (k is 1 or 2 ? 5 : 2));
            else if (k < 4 + Sink) Sinking(c, mon, leftX, stand, top, k - 4);
            from = leftX + Apart;
        }
        if (k < Hop)
        {
            // Across in an arc of whole steps, a few pixels of light left behind it.
            var landing = alone ? leftX : rightX;
            var high = alone ? 10 : Math.Clamp(stand - ceiling - 4 - mon.Tall, 6, 24);
            SKPointI At(float e) => new((int)MathF.Round(from + (landing - from) * e), (int)MathF.Round(stand - high * MathF.Sin(e * MathF.PI)));
            for (var back = 1; back <= 5 && !alone; back++)
            {
                var e = (k + 1 - back * 1.2f) / Hop;
                if (e <= 0) break;
                var at = At(e);
                dot.Color = back < 3 ? p.Pale : back < 5 ? p.Cyan : p.Blue;
                var size = back < 4 ? 2 : 1;
                c.DrawRect(at.X - 2 + (back % 2) * 4, at.Y - 10 - (back * 5 % 9), size, size, dot);
            }
            var now = At((k + 1) / (float)Hop);
            Icon(c, mon, mon.Fade[0], now.X, now.Y);
            return;
        }
        Sinking(c, mon, alone ? leftX : rightX, stand, top, k - Hop);
    }

    private static void Sinking(SKCanvas c, PortalMon mon, int x, int stand, int top, int k)
    {
        if (k is < 0 or >= Sink) return;
        var image = k == 0 ? mon.Fade[0] : k < 3 ? mon.Flash : mon.Fade[Math.Min(4, k)];
        Icon(c, mon, image, x, stand + k * 6, clipBelow: top + 3);
    }

    /// <summary>A box icon with its feet on <paramref name="feet"/>; rows from <paramref name="clipBelow"/> down are inside the cartridge.</summary>
    private static void Icon(SKCanvas c, PortalMon mon, SKImage image, int x, int feet, int clipBelow = int.MaxValue, bool torn = false, int tick = 0)
    {
        var left = x - PortalMon.Width / 2;
        var top = feet - mon.Ground;
        for (var row = 0; row < PortalMon.Height; row++)
        {
            if (top + row >= clipBelow) break;
            var shift = torn ? ((row / 2 + tick) & 1) == 0 ? 2 : -2 : 0;
            c.DrawImage(image, SKRect.Create(0, row, PortalMon.Width, 1), SKRect.Create(left + shift, top + row, PortalMon.Width, 1), Nearest, null);
        }
    }

    /// <summary>Pixels of light rising off the contacts.</summary>
    private static void Light(SKCanvas c, int x, int top, int k, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        for (var i = 0; i < 10; i++)
        {
            var age = k - i % 4;
            if (age < 0) continue;
            dot.Color = age < 2 ? SKColors.White : age < 5 ? p.Pale : p.Cyan;
            var size = age < 4 ? 2 : 1;
            c.DrawRect(x - 20 + (int)(EvolutionScenePaint.Hash(i * 7 + 5) % 40), top - 2 - age * 3, size, size, dot);
        }
    }

    /// <summary>The landing: shards off the contacts and a twinkle.</summary>
    private static void Burst(SKCanvas c, int x, int top, int age, int index, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        if (age < 0) return;
        for (var i = 0; i < 8 && age <= 8; i++)
        {
            var angle = (200 + i * 20) * (MathF.PI / 180f);
            var distance = 12f + age * 5f;
            dot.Color = age < 3 ? SKColors.White : age < 6 ? p.Pale : p.Cyan;
            var size = age < 4 ? 2 : 1;
            c.DrawRect(MathF.Round(x + MathF.Cos(angle) * distance), MathF.Round(top + 2 + MathF.Sin(angle) * distance * 0.8f), size, size, dot);
        }
        EvolutionScenePaint.Sparkle(c, x - 18 + index * 13 % 40, top + 14, age - 3, p, dot);
        EvolutionScenePaint.Sparkle(c, x + 16 - index * 7 % 30, top + 34, age - 6, p, dot);
    }
}
