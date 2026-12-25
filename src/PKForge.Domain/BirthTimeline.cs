namespace PKForge.Domain;

/// <summary>What is decided about a Pokémon being created.</summary>
public enum BirthChoice { Level, Nature, Ability, Item, Moves, Ball, Ivs, Ribbons, Shiny }

/// <param name="Set">Chosen by the player: it only goes by. The others are drawn.</param>
public readonly record struct BirthStep(BirthChoice Choice, bool Set)
{
    /// <summary>What a game's Pokémon have, in the order it is decided.</summary>
    /// <param name="set">What the player chose.</param>
    public static IReadOnlyList<BirthStep> For(int generation, IReadOnlySet<BirthChoice> set)
    {
        // The first two generations have no nature, no ability, no ribbons, and keep no ball.
        BirthChoice[] always = generation is 1 or 2
            ? [BirthChoice.Level, BirthChoice.Ivs, BirthChoice.Moves]
            : [BirthChoice.Level, BirthChoice.Nature, BirthChoice.Ability, BirthChoice.Ball, BirthChoice.Ivs, BirthChoice.Ribbons];
        // Its item and its moves are only told when they were asked for.
        BirthChoice[] order = generation is 1 or 2
            ? [BirthChoice.Level, BirthChoice.Item, BirthChoice.Ivs, BirthChoice.Moves]
            : [BirthChoice.Level, BirthChoice.Nature, BirthChoice.Ability, BirthChoice.Item, BirthChoice.Moves, BirthChoice.Ball, BirthChoice.Ivs, BirthChoice.Ribbons];
        return [.. order.Where(c => always.Contains(c) || set.Contains(c)).Select(c => new BirthStep(c, set.Contains(c)))];
    }
}

/// <summary>Where a creation is at one moment.</summary>
/// <param name="Decided">How many of its choices are made.</param>
/// <param name="Real">How much of it has its own colours, from the feet up, 0 to 1.</param>
/// <param name="Telling">The choice being told, or -1.</param>
/// <param name="Told">That choice is made: its value stands still.</param>
/// <param name="Refused">That choice is the one that can't be.</param>
/// <param name="Wheel">Which choice the wheel is turned to; between two, on its way.</param>
/// <param name="In">The party has left the wheel to the choices, 0 to 1.</param>
/// <param name="Out">The choices have left it to the party, 0 to 1.</param>
/// <param name="Lit">How far the wheel's lit place is pulled out, 0 to 1.</param>
/// <param name="Page">How far the page has come over the window, 0 to 1 (back to 0 when it can't be made).</param>
/// <param name="Light">Before the page is there: how far it has turned to light, 0 to 1.</param>
/// <param name="Travel">How far it has come from the window to its place, 0 to 1.</param>
/// <param name="Ground">How far the page's own ground has come back over the light, 0 to 1.</param>
/// <param name="Landing">How far it is on its way to its slot, 0 to 1.</param>
/// <param name="Up">Its small jumps.</param>
/// <param name="Going">It can't be: how far its light has gone out, 0 to 1.</param>
/// <param name="Rise">How high its colours stand, 0 to 1.</param>
/// <param name="Voice">Seconds since its cry, or null.</param>
public readonly record struct BirthMoment(int Decided, float Real, int Telling, bool Told, bool Refused, float Wheel, float In, float Out, float Lit,
    float Page, float Light, float Travel, float Ground, float Landing, float Up, float Going, float Rise, float? Voice);

/// <summary>
/// The time of a creation. It runs while the Pokémon is still being looked for: what the player set
/// goes by, and the first choice left to draw is drawn until <see cref="Known"/> or
/// <see cref="Refuse"/> says how it ended.
/// </summary>
public sealed class BirthTimeline
{
    public const int PerSecond = 30;
    /// <summary>When its first choice is told.</summary>
    public const int Begin = 28;
    private const int FirstDrawn = 4, NextSet = 7, NextDrawn = 13, Draw = 4;
    private static readonly int[] Jumps = [0, 3, 6, 8, 6, 3, 0, 0, 3, 4, 3, 0];

    private readonly BirthStep[] _steps;
    private readonly float[] _locks;
    private int _waiting;

    public BirthTimeline(IReadOnlyList<BirthStep> steps)
    {
        if (steps.Count == 0) throw new ArgumentException("A creation has something to decide.", nameof(steps));
        _steps = [.. steps];
        _locks = new float[_steps.Length];
        // Nothing drawn: the last choice waits in its place.
        _waiting = Array.FindIndex(_steps, s => !s.Set) is >= 0 and var drawn ? drawn : _steps.Length - 1;
        Array.Fill(_locks, float.PositiveInfinity);
        for (var i = 0; i < _waiting; i++) _locks[i] = Next(i);
    }

    private float Next(int i) => i == 0 ? Begin + (_steps[0].Set ? 0 : FirstDrawn) : _locks[i - 1] + (_steps[i].Set ? NextSet : NextDrawn);

    /// <summary>When each choice is made; infinity while that is not known.</summary>
    public IReadOnlyList<float> Locks => _locks;
    public bool Waiting => !IsKnown && !IsRefused;
    public bool IsKnown { get; private set; }
    public bool IsRefused { get; private set; }

    /// <summary>All is decided; its ground comes back; it goes to its slot; it stands in it.</summary>
    public float Full { get; private set; } = float.PositiveInfinity;
    public float Wall => Full + 12;
    public float Land => Wall + 12;
    public float Home => Land + 12;

    /// <summary>It can't be made: the wheel goes to what stops it, the light falls, it is gone, the window comes back and is there.</summary>
    public float Stop { get; private set; } = float.PositiveInfinity;
    public float Fall => Stop + 16;
    public float Gone => Fall + 13;
    public float Back => Gone + 2;
    public int RefusedStep { get; private set; } = -1;

    /// <summary>When it is over, whichever way it went.</summary>
    public float Length => IsRefused ? Back + 13 : Home + 28;

    /// <summary>It has been made: the choices that waited are told from <paramref name="tick"/> on.</summary>
    public void Known(float tick)
    {
        if (!Waiting) return;
        IsKnown = true;
        for (var i = _waiting; i < _steps.Length; i++) _locks[i] = i == _waiting ? MathF.Max(Next(i), MathF.Ceiling(tick) + Draw) : Next(i);
        Full = _locks[^1] + 6;
    }

    /// <summary>It can't be made.</summary>
    /// <param name="step">The choice that stops it, or -1 when that is not one alone.</param>
    public void Refuse(float tick, int step)
    {
        if (!Waiting) return;
        IsRefused = true;
        RefusedStep = step;
        Stop = MathF.Max(MathF.Ceiling(tick), Next(_waiting) + 12);
    }

    public BirthMoment At(float tick)
    {
        var decided = _locks.Count(l => tick >= l);
        var real = decided == 0 ? 0 : (decided - 1 + Out3((tick - _locks[decided - 1]) / 5)) / _steps.Length;
        var wheel = 0f;
        for (var i = 0; i < _steps.Length - 1; i++) wheel += Ease((tick - _locks[i] - 2) / 6);
        var turned = Ease((tick - 8) / 12);
        var lit = Math.Clamp((tick - 16) / 4, 0, 1);
        var page = Ease((tick - 4) / 11);
        var light = Out3((tick - 3) / 8);
        var travel = Ease((tick - 4) / 12);

        var telling = Math.Min(_steps.Length - 1, decided);
        // The one just made stays a moment.
        if (decided > 0 && (decided == _steps.Length || tick - _locks[decided - 1] < (_steps[decided].Set ? 4 : 5))) telling = decided - 1;
        var told = telling < decided || _steps[telling].Set;
        if (tick < 18) telling = -1;

        if (IsRefused && tick >= Stop)
        {
            var rise = 0.3f + 0.7f * real;
            var aimed = RefusedStep >= 0;
            if (aimed) wheel += (RefusedStep - wheel) * Ease((tick - Stop) / 6);
            var refused = aimed && tick >= Stop + 3;
            return new(decided, real * (1 - Out3((tick - Stop) / 6)), tick >= Gone ? -1 : refused ? RefusedStep : telling, told || refused, refused, wheel,
                1 - Ease((tick - Gone) / 10), 0, 1 - Math.Clamp((tick - Gone) / 3, 0, 1), 1 - Ease((tick - Back) / 12), 1, 1, 0, 0, 0,
                Math.Clamp((tick - Fall) / (Gone - Fall), 0, 1), rise * (1 - Out3((tick - Stop) / 12)), null);
        }

        var jump = (int)MathF.Floor(tick - Full - 1);
        return new(decided, real, tick >= Wall ? -1 : telling, told, false, wheel, turned, Ease((tick - Full - 4) / 14),
            lit * (1 - Math.Clamp((tick - Full - 2) / 4, 0, 1)), page, light, travel, Ease((tick - Wall) / 11), Ease((tick - Land) / 12),
            jump >= 0 && jump < Jumps.Length ? Jumps[jump] : 0, 0, 0.3f + 0.7f * real, tick >= Full ? (tick - Full) / PerSecond : null);
    }

    /// <summary>When a choice was made, or null when it is not one of this creation's.</summary>
    public float? LockOf(BirthChoice choice) => Array.FindIndex(_steps, s => s.Choice == choice) is >= 0 and var i ? _locks[i] : null;

    // Infinity minus infinity is no number: what has not come yet has not begun.
    private static float Ease(float u)
    {
        u = u >= 0 ? MathF.Min(1, u) : 0;
        return u * u * (3 - 2 * u);
    }

    private static float Out3(float u)
    {
        u = 1 - (u >= 0 ? MathF.Min(1, u) : 0);
        return 1 - u * u * u;
    }
}
