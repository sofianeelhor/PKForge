using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A save's wheel: its middle, its radius, and how wide the rim is that its Pokémon ride on.</summary>
internal readonly record struct SaveDisc(float X, float Y, float Radius, float Rim)
{
    public DialWheel Wheel => new(X, Y);
    public float Inner => Radius - Rim;
    /// <summary>The middle of the rim, where the Pokémon are.</summary>
    public float Ride => Radius - Rim / 2;

    public SaveDisc Moved(float by) => this with { X = X + by };

    public static SaveDisc Between(SaveDisc from, SaveDisc to, float t) => new(
        DialShapes.Between(from.X, to.X, t), DialShapes.Between(from.Y, to.Y, t), DialShapes.Between(from.Radius, to.Radius, t), DialShapes.Between(from.Rim, to.Rim, t));

    /// <summary>Where the edge passes at a height, on its left (-1) or its right (1).</summary>
    public float Edge(float y, int side, float more = 0) => X + side * MathF.Sqrt(MathF.Max(0, (Radius + more) * (Radius + more) - (y - Y) * (y - Y)));

    /// <summary>A length along the middle of the rim, as an angle.</summary>
    public float Degrees(float length) => length * 180 / MathF.PI / Ride;

    public bool Holds(float x, float y, float grow = 0) => (x - X) * (x - X) + (y - Y) * (y - Y) <= (Radius + grow) * (Radius + grow);

    public SKPath Circle(float grow = 0)
    {
        var path = new SKPath();
        path.AddCircle(X, Y, Radius + grow);
        return path;
    }

    /// <summary>The middle of what two wheels share, or of what is between them.</summary>
    public static float Amid(SaveDisc left, SaveDisc right) => (left.X + left.Radius + right.X - right.Radius) / 2;

    /// <summary>What two wheels share: all of one when it stands on the other, null when they don't meet.</summary>
    public static SKPath? Shared(SaveDisc a, SaveDisc b, float grow)
    {
        var apart = SKPoint.Distance(new(a.X, a.Y), new(b.X, b.Y));
        if (apart >= a.Radius + b.Radius + 2 * grow) return null;
        if (apart < 0.5f) return a.Circle(grow);
        using var one = a.Circle(grow);
        using var other = b.Circle(grow);
        return one.Op(other, SKPathOp.Intersect);
    }

    /// <summary>The wheel's own face: inside its rim, less what the other one covers.</summary>
    public SKPath Face(SaveDisc? other)
    {
        // Inside the rim's own line.
        var face = Circle(-Rim - 0.7f);
        if (other is not { } o) return face;
        using var over = o.Circle(6);
        using (face) return face.Op(over, SKPathOp.Difference);
    }

    /// <summary>Everywhere but on this wheel.</summary>
    public SKPath Around(float width)
    {
        using var all = new SKPath();
        all.AddRect(new SKRect(-200, -200, width + 200, 560));
        using var hole = Circle(4);
        return all.Op(hole, SKPathOp.Difference);
    }
}

/// <summary>
/// How a wheel's rim is cut: its words first, then a slice for each Pokémon as far as there is room.
/// Places go down the outside of the page: against the clock on the left wheel, with it on the right one.
/// </summary>
/// <param name="Words">How much of the rim the words take, in degrees.</param>
/// <param name="Slice">How much one Pokémon takes.</param>
/// <param name="Room">How many of them fit.</param>
/// <param name="Turn">How far the whole wheel is turned.</param>
internal readonly record struct RimCut(SaveDisc Disc, int Side, float Words, float Slice, int Room, float Turn)
{
    // Where the words end, beside the middle of the page; and where a rim behind a name plate stops.
    private const float Head = 304, Foot = 118, Long = 24.2f;

    /// <param name="words">How long the words are.</param>
    /// <param name="whole">Nothing hides a part of the rim: it is used all the way round.</param>
    public static RimCut Of(SaveDisc disc, int side, float words, int count, bool whole, float turn)
    {
        var (sector, slice) = (disc.Degrees(words), disc.Degrees(Long));
        var room = Math.Max(1, (int)((whole ? 360 - sector : Head - sector - Foot) / slice));
        // More than fit all the way round: what is left over is shared out, so no gap is.
        if (whole && count > room) slice = (360 - sector) / room;
        return new(disc, side, sector, slice, room, turn);
    }

    /// <summary>Where the first Pokémon's slice begins.</summary>
    public float First => Head - Words;

    /// <summary>An angle along this rim as one of the page's.</summary>
    public float Angle(float along) => (Side > 0 ? 180 - along : along) + Turn;

    public float Middle(float place) => First - (place + 0.5f) * Slice;

    /// <summary>A piece of the rim between two angles along it.</summary>
    public DialPoint[] Piece(float from, float to, float inward = 0, float outward = 0)
    {
        var (a, b) = (Angle(from), Angle(to));
        return Disc.Wheel.Slice(Disc.Inner - inward, Disc.Radius + outward, MathF.Min(a, b), MathF.Max(a, b), 2.5f);
    }

    public DialPoint[] Sector() => Piece(First + 0.35f, Head - 0.35f);

    /// <summary>One Pokémon's slice, <paramref name="outward"/> pulled out of the rim.</summary>
    public DialPoint[] Seat(float place, float gap = 0.35f, float inward = 0, float outward = 0) =>
        Piece(First - (place + 1) * Slice + gap, First - place * Slice - gap, inward, outward);

    /// <summary>What the slices leave of the rim, empty.</summary>
    public DialPoint[]? Rest(int shown) => First - shown * Slice - 0.5f is var end && end - (Head - 360 + 0.6f) > 1 ? Piece(Head - 360 + 0.6f, end) : null;

    public SKPoint At(float place, float outward = 0) => Disc.Wheel.At(Disc.Ride + outward, Angle(Middle(place)));

    /// <summary>The place under a point, or null when it isn't on the slices.</summary>
    public float? PlaceAt(SKPoint at)
    {
        var (radius, degrees) = Disc.Wheel.Of(at);
        if (radius < Disc.Inner - 6 || radius > Disc.Radius + 10) return null;
        var along = Side > 0 ? 180 - (degrees - Turn) : degrees - Turn;
        // Down from the words, whichever way round the angle was given.
        var down = ((First - along) % 360 + 360) % 360;
        return down / Slice;
    }
}
