using PKForge.Domain;
using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>The park's own map around its flower arch, cut once from its layers: everything flat, and the arch alone, drawn over whoever is behind it.</summary>
public sealed class ParkGateArt : IDisposable
{
    /// <summary>The piece of the map the scene shows, in map pixels.</summary>
    internal static readonly SKRectI Window = new(204, 702, 804, 846);
    /// <summary>The middle of the path under the arch.</summary>
    internal const int PathX = 504;
    /// <summary>The arch's base: feet above it are behind the arch.</summary>
    internal const int ArchBase = 830;

    internal readonly SKImage Flat;
    internal readonly SKImage Arch;

    /// <summary>Reads the layers without keeping them; <paramref name="depth"/> holds every solid pixel's base (red: high byte, green: low byte).</summary>
    public ParkGateArt(SKBitmap ground, SKBitmap objects, SKBitmap depth)
    {
        using var flat = SKSurface.Create(new SKImageInfo(Window.Width, Window.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        flat.Canvas.DrawBitmap(ground, -Window.Left, -Window.Top);
        flat.Canvas.DrawBitmap(objects, -Window.Left, -Window.Top);
        Flat = flat.Snapshot();
        using var arch = new SKBitmap(Window.Width, Window.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        arch.Erase(SKColors.Transparent);
        for (var y = Window.Top; y < Window.Bottom; y++)
        for (var x = PathX - 60; x < PathX + 60; x++)
        {
            var d = depth.GetPixel(x, y);
            if ((d.Red << 8 | d.Green) != ArchBase || objects.GetPixel(x, y) is not { Alpha: 255 } c) continue;
            arch.SetPixel(x - Window.Left, y - Window.Top, c);
        }
        Arch = SKImage.FromBitmap(arch);
    }

    public void Dispose()
    {
        Flat.Dispose();
        Arch.Dispose();
    }
}

/// <summary>One frame of a park sprite: where its feet are from the frame's middle, its head's top from there, and the size the park draws it at.</summary>
public readonly record struct ParkArrivalFrame(SKBitmap Bitmap, SKRect Source, SKPoint Feet, float Head, float Scale);

/// <summary>Someone in the scene: its walking sprite (null while there is none), and its box icon to stand in.</summary>
/// <param name="Frame">Whether it walks, the way it faces (0 south, then SE, E… as the park) and the time, to a frame.</param>
public sealed record ParkArrivalMon(Func<bool, int, long, ParkArrivalFrame?> Frame, PortalMon? Icon);

/// <summary>
/// The arrival at the Poképark, played once a Pokémon has been sent there: the evolution scene's
/// band opens on the park's own arch, the newcomers walk in under it one after another and line
/// up, residents waiting on both sides hop and greet them, petals fall off the arch, and the line
/// says what happened. Drawn in the map's own pixels, stepped at 30 frames a second.
/// </summary>
public static class ParkArrivalPaint
{
    /// <summary>The most newcomers the scene shows; a bigger group still moves in, the rest unseen.</summary>
    public const int MaxNewcomers = 6;
    public const int MaxGreeters = 4;

    private const int StartAt = 5;
    private const int Pace = 3;
    private const int Behind = 9; // frames between two newcomers
    private const int Entry = 712; // the first row walked
    private const int Line = 842; // where they stand, in map rows
    private const int Rest = 62;
    private const int LettersPerFrame = 3;
    private static readonly int[] HopRise = [2, 4, 5, 4, 2, 0];
    private static readonly SKColor Shade = new(0x10, 0x24, 0x20, 0x50);
    private static readonly SKColor[] Petals = [new(0x5A, 0x6E, 0xB4), new(0x86, 0x9A, 0xDC), new(0xC8, 0xD2, 0xF4)];

    /// <summary>How many residents greet a group this size.</summary>
    public static int GreetersFor(int newcomers) => newcomers <= 3 ? MaxGreeters : 2;

    private static int Spot(int index, int count) => ParkGateArt.PathX + index * 22 - (count - 1) * 11;

    // The ones who stand furthest out come in first, so nobody crosses anybody.
    private static int[] Order(int count) => [.. Enumerable.Range(0, count).OrderByDescending(i => Math.Abs(Spot(i, count) - ParkGateArt.PathX)).ThenBy(i => i)];

    private static int Down => (Line - Entry + Pace - 1) / Pace;

    private static int Arrived(int turn, int spot) => StartAt + turn * Behind + Down + (Math.Abs(spot - ParkGateArt.PathX) + Pace - 1) / Pace;

    private static int AllIn(int count)
    {
        var last = 0;
        var order = Order(count);
        for (var turn = 0; turn < count; turn++) last = Math.Max(last, Arrived(turn, Spot(order[turn], count)));
        return last;
    }

    /// <summary>How many frames the scene lasts for <paramref name="count"/> newcomers (111 for one: 3.7 s).</summary>
    public static int Length(int count) => AllIn(Math.Clamp(count, 1, MaxNewcomers)) + Rest;

    /// <summary>
    /// Draws frame <paramref name="tick"/> on an art canvas (see <see cref="EvolutionScenePaint.ScaleFor"/>).
    /// Returns where the line goes once it shows.
    /// </summary>
    public static EvolutionCaption? Draw(SKCanvas c, int width, int height, ParkGateArt gate, IReadOnlyList<ParkArrivalMon> newcomers,
        IReadOnlyList<ParkArrivalMon> greeters, int letters, int tick, SKPaint dot)
    {
        if (tick < 0 || newcomers.Count == 0) return null;
        var p = EvolutionScenePaint.Palette.Current();
        var (band, plate) = EvolutionScenePaint.Layout(width, height);
        EvolutionScenePaint.Band(c, width, height, band, p, tick, null, dot);
        var half = (int)MathF.Round(band.Height * (Math.Min(4, tick + 1) / 4f) / 2f);
        var count = Math.Min(newcomers.Count, MaxNewcomers);
        var allIn = AllIn(count);
        var party = tick - allIn;

        c.Save();
        c.ClipRect(new SKRect(0, band.MidY - half + 1, width, band.MidY + half - 1));
        // Map pixel (0, 0) on the art canvas: the path in the middle, the line-up just over the band's edge.
        c.Translate(width / 2 - ParkGateArt.PathX, band.Bottom - 2 - ParkGateArt.Window.Bottom);
        c.DrawImage(gate.Flat, ParkGateArt.Window.Left, ParkGateArt.Window.Top);

        var order = Order(count);
        var all = new List<(ParkArrivalMon Mon, int X, int Y, int Lift, bool Walks, int Facing, int Index)>();
        for (var turn = 0; turn < count; turn++)
        {
            var spot = Spot(order[turn], count);
            var k = tick - StartAt - turn * Behind;
            if (k < 0) continue;
            var aside = (k - Down) * Pace;
            var span = Math.Abs(spot - ParkGateArt.PathX);
            var (x, y, facing, walks) = k < Down ? (ParkGateArt.PathX, Math.Min(Line, Entry + k * Pace), 0, true)
                : aside < span ? (ParkGateArt.PathX + Math.Sign(spot - ParkGateArt.PathX) * aside, Line, spot < ParkGateArt.PathX ? 6 : 2, true)
                : (spot, Line, 0, false);
            // They answer once the residents have greeted them.
            all.Add((newcomers[order[turn]], x, y, HopAt(party - 20 - order[turn] * 2), walks, facing, order[turn]));
        }
        var greeting = Math.Min(greeters.Count, GreetersFor(count));
        for (var i = 0; i < greeting; i++)
        {
            var side = i % 2 == 0 ? -1 : 1;
            var x = ParkGateArt.PathX + side * ((count - 1) * 11 + 34 + i / 2 * 26);
            // They look up the path, then at the newcomers, and hop twice.
            var lift = Math.Max(HopAt(party - 2 - i * 3), HopAt(party - 11 - i * 3));
            all.Add((greeters[i], x, Line - i / 2 * 5, lift, false, party > -14 ? side < 0 ? 2 : 6 : side < 0 ? 3 : 5, -1 - i));
        }
        foreach (var one in all.Where(a => a.Y < ParkGateArt.ArchBase).OrderBy(a => a.Y)) Mon(c, one, tick, dot);
        c.DrawImage(gate.Arch, ParkGateArt.Window.Left, ParkGateArt.Window.Top);
        foreach (var one in all.Where(a => a.Y >= ParkGateArt.ArchBase).OrderBy(a => a.Y)) Mon(c, one, tick, dot);

        Falling(c, party, dot);
        foreach (var one in all)
        {
            var since = one.Index < 0 ? party - 4 - (-1 - one.Index) * 5 : party - 22 - one.Index * 3;
            if (since is < 0 or > 34 || !Seen(one.Mon)) continue;
            var emote = one.Index >= 0 ? ParkEmote.Heart : (one.Index & 1) == 0 ? ParkEmote.Heart : ParkEmote.Note;
            ParkEmotes.Draw(c, dot, emote, one.X, HeadOf(one.Mon, one.Y, tick) - one.Lift - 2, since * 33L);
        }
        c.Restore();

        if (party < 0) return null;
        EvolutionScenePaint.Plate(c, plate, p, dot);
        return new EvolutionCaption(plate, Math.Clamp((party - 1) * LettersPerFrame, 0, letters));
    }

    // A resident whose sprite is still loading joins in when it is there.
    private static bool Seen(ParkArrivalMon mon) => mon.Icon is not null || mon.Frame(false, 0, 0) is not null;

    private static int HopAt(int k) => k >= 0 && k < HopRise.Length ? HopRise[k] : 0;

    private static float HeadOf(ParkArrivalMon mon, int y, int tick) =>
        mon.Frame(false, 0, tick * 33L) is { } f ? y - f.Feet.Y * f.Scale + f.Head * f.Scale : y - (mon.Icon?.Tall ?? 22);

    private static void Mon(SKCanvas c, (ParkArrivalMon Mon, int X, int Y, int Lift, bool Walks, int Facing, int Index) a, int tick, SKPaint dot)
    {
        if (!Seen(a.Mon)) return;
        dot.Color = Shade;
        for (var row = -2; row <= 2; row++)
        {
            var wide = row is -2 or 2 ? 5 : row is -1 or 1 ? 8 : 9;
            c.DrawRect(a.X - wide, a.Y + row, wide * 2, 1, dot);
        }
        var nearest = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        if (a.Mon.Frame(a.Walks, a.Facing, tick * 33L + a.Index * 70L + 700) is { } f)
        {
            float w = MathF.Round(f.Source.Width * f.Scale), h = MathF.Round(f.Source.Height * f.Scale);
            var left = MathF.Round(a.X - f.Feet.X * f.Scale - w / 2);
            var top = MathF.Round(a.Y - a.Lift - f.Feet.Y * f.Scale - h / 2);
            using var image = SKImage.FromBitmap(f.Bitmap);
            c.DrawImage(image, f.Source, SKRect.Create(left, top, w, h), nearest, null);
        }
        else if (a.Mon.Icon is { } icon)
        {
            // No walking sprite: its box icon comes along in little hops.
            var bob = a.Walks && tick / 3 % 2 == 0 ? 2 : 0;
            c.DrawImage(icon.Fade[0], a.X - PortalMon.Width / 2, a.Y + 1 - icon.Ground - a.Lift - bob);
        }
    }

    /// <summary>Petals off the arch's flowers, down in steps and a pixel to either side.</summary>
    private static void Falling(SKCanvas c, int party, SKPaint dot)
    {
        for (var i = 0; i < 26; i++)
        {
            var age = party + 6 - i * 5 % 17;
            if (age is < 0 or > 46) continue;
            var x = ParkGateArt.PathX - 62 + (int)(EvolutionScenePaint.Hash(i * 9 + 2) % 124) + (age / 5 % 2 == 0 ? 1 : -1);
            var y = 768 + (int)(EvolutionScenePaint.Hash(i * 5 + 8) % 18) + age * 3 / 2;
            if (y > Line + 4) continue;
            // A petal turns as it falls: flat, then on its edge.
            var turned = (age / 5 + i) % 2 == 0;
            dot.Color = Petals[i % Petals.Length];
            c.DrawRect(x, y, turned ? 3 : 2, turned ? 2 : 3, dot);
        }
    }
}
