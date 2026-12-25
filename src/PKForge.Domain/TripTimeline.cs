namespace PKForge.Domain;

/// <summary>Where a trip between two games is at one moment.</summary>
/// <param name="Place">The game it is in: 0 the first, 1 the next; between two, on its way.</param>
/// <param name="Grown">How large the Pokémon stands: 0 its box icon in its slot, 1 full size over the box.</param>
/// <param name="Turn">How far the disc has turned, in degrees.</param>
/// <param name="Lit">How far the disc's lit place is pulled out, 0 to 1.</param>
/// <param name="Up">Its small jump.</param>
/// <param name="Landed">How many stand in their new slot.</param>
/// <param name="Back">How far the page has gone back to the player's own box, 0 to 1.</param>
public readonly record struct TripMoment(float Place, float Grown, float Turn, float Lit, float Up, int Landed, float Back);

/// <summary>
/// The time of a trip from one game to another: the Pokémon grows out of its slot, every game on
/// the way passes under it, it settles in its new slot, and the page goes back to where it was.
/// </summary>
public sealed class TripTimeline
{
    public const int PerSecond = 25;
    /// <summary>Degrees of one place of the disc, and of the way from its party to its games.</summary>
    public const float PlaceStep = 11, HalfTurn = 66;
    private const int Grow = 13, Hold = 4, Pause = 1, Settle = 5, Land = 13, Gap = 4, Rest = 24, Return = 13;

    public TripTimeline(int legs, int members)
    {
        Legs = Math.Max(1, legs);
        Members = Math.Max(1, members);
        // Many games on the way go by faster, so a long trip never drags.
        Leg = Legs == 1 ? 20 : Legs <= 4 ? 12 : 8;
        Landing = Grow + Hold + Legs * (Leg + Pause) + Settle;
        Arrived = Landing + Land + Gap * (Members - 1);
        Length = Arrived + Rest + Return;
    }

    public int Legs { get; }
    public int Members { get; }
    public int Leg { get; }
    /// <summary>When the first begins to come down, when all of them stand in their slots, and when it is over.</summary>
    public int Landing { get; }
    public int Arrived { get; }
    public int Length { get; }

    public TripMoment At(float tick)
    {
        if (tick < Grow)
        {
            var u = MathF.Max(0, tick / Grow);
            return new(0, Ease(u), HalfTurn * Ease(u), MathF.Max(0, u * 3 - 2), 16 * MathF.Sin(MathF.PI * u), 0, 0);
        }
        var t = tick - Grow - Hold;
        if (t < 0) return new(0, 1, HalfTurn, 1, 0, 0, 0);
        if (tick < Landing)
        {
            var leg = Math.Min(Legs - 1, (int)(t / (Leg + Pause)));
            var u = MathF.Min(1, (t - leg * (Leg + Pause)) / Leg);
            var place = leg + Ease(u);
            return new(place, 1, HalfTurn + place * PlaceStep, 1, u < 1 ? 5 * MathF.Sin(MathF.PI * u) : 0, 0, 0);
        }
        var there = HalfTurn + Legs * PlaceStep;
        if (tick < Arrived)
        {
            var since = tick - Landing;
            var u = MathF.Min(1, since / Land);
            var landed = 0;
            while (landed < Members && since - landed * Gap >= Land) landed++;
            return new(Legs, 1 - Ease(u), there + HalfTurn * Ease(u), MathF.Max(0, 1 - 3 * u), 0, landed, 0);
        }
        return new(Legs, 0, there + HalfTurn, 0, 0, Members, Ease(Math.Clamp((tick - Arrived - Rest) / Return, 0, 1)));
    }

    /// <summary>How large one of several stands: they leave together and come down one after the other. And its jump.</summary>
    public (float Grown, float Up) Of(int member, float tick)
    {
        if (tick < Landing) { var all = At(tick); return (all.Grown, all.Up); }
        var u = Math.Clamp((tick - Landing - member * Gap) / Land, 0, 1);
        return (1 - Ease(u), 14 * MathF.Sin(MathF.PI * u));
    }

    private static float Ease(float t) => t * t * (3 - 2 * t);
}
