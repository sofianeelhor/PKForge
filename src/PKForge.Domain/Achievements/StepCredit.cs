namespace PKForge.Domain.Achievements;

/// <summary>
/// A moment on the phone's monotonic clock: the boot it belongs to (Android's boot count, null when
/// unknown) and the time since that boot (elapsed realtime, ms). Changing the date or time of the
/// phone moves neither.
/// </summary>
public readonly record struct StepClock(long? Boot, long ElapsedMs);

/// <summary>
/// How many of the Pokéwalker's new steps the achievements credit. Steps come only from the real
/// step counter; this caps them at <see cref="StepsPerSecond"/> of elapsed realtime since the last
/// count (since the boot when there is none, or the phone restarted), so a counter that jumps
/// never buys a step achievement. Nothing here ever adds a step: time alone credits nothing.
/// </summary>
public static class StepCredit
{
    /// <summary>A brisk run is about 3 steps a second; 4 leaves room and nothing more.</summary>
    public const int StepsPerSecond = 4;

    /// <summary>
    /// The steps to credit out of <paramref name="delta"/> new ones, counted at <paramref name="now"/>;
    /// <paramref name="last"/> is the previous count (null when there was none in this run).
    /// </summary>
    public static long Allowed(long delta, StepClock? last, StepClock now)
    {
        if (delta <= 0 || now.ElapsedMs <= 0) return 0;
        var window = last is { } before && SameBoot(before, now) && now.ElapsedMs >= before.ElapsedMs
            ? now.ElapsedMs - before.ElapsedMs
            // No count before, or another boot: every step was walked since this boot at most.
            : now.ElapsedMs;
        return Math.Min(delta, Cap(window));
    }

    /// <summary>The most steps a walk of that length can honestly hold (its own counter capped by its duration).</summary>
    public static int WalkSteps(int steps, DateTimeOffset started, DateTimeOffset ended)
    {
        if (steps <= 0 || ended <= started) return 0;
        return (int)Math.Min(steps, Cap((long)(ended - started).TotalMilliseconds));
    }

    private static long Cap(long milliseconds) => milliseconds <= 0 ? 0 : milliseconds / 1000 * StepsPerSecond + milliseconds % 1000 * StepsPerSecond / 1000;

    private static bool SameBoot(StepClock a, StepClock b) => a.Boot is null || b.Boot is null || a.Boot == b.Boot;
}

/// <summary>
/// How long the Poképark was in front today: a full day of goals only counts for the achievements
/// after <see cref="Required"/> of it, so goals done in a flash on a changed clock do not.
/// Pure: the caller keeps the state and the clock.
/// </summary>
/// <param name="Day">The local day the time belongs to.</param>
/// <param name="Milliseconds">Time in front that day, spans already closed.</param>
/// <param name="OpenSince">When the current span began (monotonic ms), or null while the park is not in front.</param>
public sealed record ParkForeground(DateOnly Day, long Milliseconds, long? OpenSince)
{
    public static readonly TimeSpan Required = TimeSpan.FromMinutes(3);

    /// <summary>The park comes to the front at <paramref name="clockMs"/> on <paramref name="today"/>.</summary>
    public ParkForeground Shown(DateOnly today, long clockMs) =>
        (Day == today ? this : new ParkForeground(today, 0, null)) with { OpenSince = clockMs };

    /// <summary>The park leaves the front: the span is added to the day it began on.</summary>
    public ParkForeground Hidden(DateOnly today, long clockMs)
    {
        var closed = this with { Milliseconds = Total(clockMs), OpenSince = null };
        return closed.Day == today ? closed : new ParkForeground(today, 0, null);
    }

    /// <summary>Time in front today so far, the open span included.</summary>
    public long Total(long clockMs) => Milliseconds + (OpenSince is { } since && clockMs > since ? clockMs - since : 0);

    /// <summary>Whether the park has been in front long enough on <paramref name="today"/>.</summary>
    public bool Enough(DateOnly today, long clockMs) => Day == today && Total(clockMs) >= (long)Required.TotalMilliseconds;
}

/// <summary>
/// How long the Poképark was in front during one night, 00:00 to 04:00 local time: a night counts
/// for the Night Owl once it reaches <see cref="Required"/>. Each span is measured on the monotonic
/// clock and only placed on the wall clock to find its overlap with the night, so a clock moved
/// during a span cannot stretch it. Pure: the caller keeps the state and the clocks.
/// </summary>
/// <param name="Day">The night the time belongs to (the date of its midnight).</param>
/// <param name="Milliseconds">Time in front within that night's window.</param>
public sealed record ParkNight(DateOnly Day, long Milliseconds)
{
    public static readonly TimeSpan Required = TimeSpan.FromMinutes(3);

    /// <summary>The night window ends at 04:00 (it starts at midnight).</summary>
    public static readonly TimeSpan Ends = TimeSpan.FromHours(4);

    /// <summary>
    /// A span in front that ended at <paramref name="end"/> (local wall time) and lasted
    /// <paramref name="elapsedMs"/> (monotonic): its overlap with the night of <paramref name="end"/>'s
    /// date is added, the count starting again on a new night.
    /// </summary>
    public ParkNight Add(DateTime end, long elapsedMs)
    {
        var day = DateOnly.FromDateTime(end);
        var known = Day == day ? this : new ParkNight(day, 0);
        if (elapsedMs <= 0) return known;
        var start = end - TimeSpan.FromMilliseconds(elapsedMs);
        var midnight = end.Date;
        var from = start > midnight ? start : midnight;
        var to = end < midnight + Ends ? end : midnight + Ends;
        return to > from ? known with { Milliseconds = known.Milliseconds + (long)(to - from).TotalMilliseconds } : known;
    }

    /// <summary>Whether this night has had enough of the park.</summary>
    public bool Enough => Milliseconds >= (long)Required.TotalMilliseconds;
}
