using System.Globalization;

namespace PKForge.Domain;

/// <summary>
/// The player's choice about counting steps with PKForge closed, kept beside the walk file.
/// </summary>
/// <param name="CountWhenClosed">"Count steps with the app closed", on by default: a foreground
/// service holds the step counter during a walk. Off, steps count only while PKForge is open.</param>
/// <param name="StoppedFor">The walk (by its start time) the notification's "Stop counting" was
/// tapped for: that walk counts only while PKForge is open; the next walk follows the setting again.</param>
/// <param name="NotificationsAsked">Whether Android's notification permission was asked for (once).</param>
public sealed record WalkerBackgroundSettings(bool CountWhenClosed = true, DateTimeOffset? StoppedFor = null, bool NotificationsAsked = false)
{
    /// <summary>Whether "Stop counting" was tapped for the walk in progress.</summary>
    public bool StoppedForWalk(WalkerState state) => state.Walk is { } walk && StoppedFor == walk.Started;

    /// <summary>Whether this walk counts with PKForge closed.</summary>
    public bool CountsClosed(WalkerState state) => CountWhenClosed && !StoppedForWalk(state);
}

/// <summary>
/// The pure rules of counting with PKForge closed: when the step service runs, how often it writes
/// the walk file, and when its notification and the widget are worth refreshing. The service only
/// wakes when the sensor hub hands over a batch of steps; these rules decide what such a wake does,
/// so most wakes do nothing but remember the reading.
/// </summary>
public static class WalkerBackground
{
    /// <summary>How long the sensor hub may hold steps before it hands them over (the batch latency):
    /// the device wakes at most this often while walking, and not at all while still.</summary>
    public static readonly TimeSpan ReportLatency = TimeSpan.FromMinutes(5);

    /// <summary>The walk file is written at most this often...</summary>
    public static readonly TimeSpan PersistEvery = TimeSpan.FromMinutes(1);

    /// <summary>...unless this many steps came in since the last write.</summary>
    public const int PersistSteps = 500;

    /// <summary>The notification and the widget change at most this often, milestones aside.</summary>
    public static readonly TimeSpan NoticeEvery = TimeSpan.FromMinutes(3);

    /// <summary>Every this many steps of the walk is a milestone the notification shows at once.</summary>
    public const int StepMilestone = 1000;

    /// <summary>Whether the step service should run: a walk in progress (not on its way home), steps
    /// that can count (a step counter, the permission), and counting with the app closed allowed.</summary>
    public static bool ShouldRun(WalkerState state, WalkerBackgroundSettings settings, WalkerStepSource source) =>
        state.Walk is not null && state.Homecoming is null && source == WalkerStepSource.Pedometer && settings.CountsClosed(state);

    /// <summary>
    /// The reading a batch leaves: the highest seen since the service started. Within one boot the
    /// counter only goes up, so a lower value is one Android replayed from before (on registration),
    /// never a reboot (a reboot ends the service): it must not reach <see cref="WalkerRules.Count"/>,
    /// which would take it for one.
    /// </summary>
    public static long Latest(long? seen, long reading) => seen is { } best && best > reading ? best : reading;

    /// <summary>
    /// Whether a new <paramref name="reading"/> is worth writing to the walk file: the first one, or
    /// a different one at least <see cref="PersistEvery"/> after the last write, or one
    /// <see cref="PersistSteps"/> steps ahead of it. Nothing is lost by waiting: the file keeps its
    /// anchor, and the next write counts every step since (<see cref="WalkerRules.Count"/>).
    /// </summary>
    public static bool ShouldPersist(long? written, DateTimeOffset? writtenAt, long reading, DateTimeOffset now)
    {
        if (written is not { } last || writtenAt is not { } at) return true;
        if (reading == last) return false;
        return WalkerRules.SensorDelta(last, reading) >= PersistSteps || now - at >= PersistEvery;
    }

    /// <summary>
    /// Whether the notification should show <paramref name="next"/>: nothing shown yet; or something
    /// changed and either a milestone was passed (<see cref="Milestone"/>) or the last change is at
    /// least <see cref="NoticeEvery"/> old.
    /// </summary>
    public static bool ShouldUpdate(WalkerNotice? shown, DateTimeOffset? shownAt, WalkerNotice next, DateTimeOffset now)
    {
        if (shown is null || shownAt is not { } at) return true;
        if (shown.SameAs(next)) return false;
        return Milestone(shown, next) || now - at >= NoticeEvery;
    }

    /// <summary>
    /// A moment worth showing at once: the walk passed another 1,000 steps, the Poké Radar or
    /// Dowsing became affordable, or the watts opened a new course. Another walk is one too.
    /// </summary>
    public static bool Milestone(WalkerNotice before, WalkerNotice after)
    {
        if (before.Name != after.Name || before.Course != after.Course) return true;
        if (after.WalkSteps / StepMilestone > before.WalkSteps / StepMilestone) return true;
        if ((after.CanRadar && !before.CanRadar) || (after.CanDowse && !before.CanDowse)) return true;
        return after.OpenCourses > before.OpenCourses;
    }
}

/// <summary>
/// The next milestone the walk's notification draws a bar to: the walk's next thousand steps, or
/// the next course the lifetime watts open, whichever comes first.
/// </summary>
/// <param name="Label">What is reached, as the LCD writes it ("NEXT: 2,000 STEPS", "NEXT: RUGGED ROAD").</param>
/// <param name="Left">How far it still is ("900 TO GO", "40 W TO GO").</param>
/// <param name="Done">How much of the way is behind, in <paramref name="Total"/>'s unit.</param>
/// <param name="Total">The whole way: 1,000 steps, or the watts from the last course opened to the next.</param>
public sealed record WalkerGoal(string Label, string Left, long Done, long Total)
{
    /// <summary>The share done, 0 to 1.</summary>
    public double Fraction => Total <= 0 ? 1 : Math.Clamp(Done / (double)Total, 0, 1);

    /// <summary>
    /// The goal for a walk as counted. A course comes first when its watts take fewer steps
    /// (<see cref="WalkerRules.StepsPerWatt"/> a watt) than the next thousand; a course that needs
    /// the National Dex the save does not have is never one (watts alone will not open it).
    /// </summary>
    public static WalkerGoal? For(WalkerState state)
    {
        if (state.Walk is not { } walk) return null;
        var steps = Math.Max(0, walk.Steps);
        var next = (steps / WalkerBackground.StepMilestone + 1) * WalkerBackground.StepMilestone;
        var toThousand = next - steps;
        var course = WalkerCourses.All
            .Where(c => !WalkerRules.IsUnlocked(state, c) && (!c.NeedsNationalDex || state.NationalDex) && c.Watts > state.LifetimeWatts)
            .MinBy(c => c.Watts);
        if (course is not null)
        {
            var wattsLeft = course.Watts - state.LifetimeWatts;
            if (wattsLeft * WalkerRules.StepsPerWatt < toThousand)
            {
                var from = WalkerCourses.All.Where(c => c.Watts <= state.LifetimeWatts).Select(c => (long)c.Watts).DefaultIfEmpty(0).Max();
                return new WalkerGoal($"NEXT: {course.Name.ToUpperInvariant()}", $"{Num(wattsLeft)} W TO GO",
                    state.LifetimeWatts - from, course.Watts - from);
            }
        }
        return new WalkerGoal($"NEXT: {Num(next)} STEPS", $"{Num(toThousand)} TO GO", steps % WalkerBackground.StepMilestone, WalkerBackground.StepMilestone);
    }

    private static string Num(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>
/// What the walk's notification says: "DRAGONITE is on a walk", its steps, the watts, the course,
/// and a "!" when the Poké Radar or Dowsing can be used. Worked out from the walk as counted.
/// The rest is for its picture: the course (its scenery), the walk's catches and items (the
/// LCD's ball and bag counts) and the next milestone (<see cref="WalkerGoal"/>).
/// </summary>
public sealed record WalkerNotice(string Name, string Course, int WalkSteps, long TodaySteps, int Watts,
    bool CanRadar, bool CanDowse, int OpenCourses, int Species, int Form, bool Shiny,
    int CourseIndex = 0, int Catches = 0, int Items = 0, WalkerGoal? Goal = null)
{
    public bool Alert => CanRadar || CanDowse;

    /// <summary>The title, the name as the device's LCD writes it.</summary>
    public string Title => $"{Name.ToUpperInvariant()} is on a walk";

    /// <summary>The one line of the folded notification: the walk's steps, today's, the watts.</summary>
    public string Text
    {
        get
        {
            var today = TodaySteps > 0 ? $" · {Num(TodaySteps)} today" : "";
            return $"{(Alert ? "! " : "")}{Num(WalkSteps)} steps{today} · {Num(Watts)} W";
        }
    }

    /// <summary>The unfolded notification: the same in full, and what the "!" means. The course
    /// is the notification's header (its sub-text), so it is not said twice.</summary>
    public string Detail
    {
        get
        {
            var lines = new List<string>
            {
                $"{Num(WalkSteps)} steps this walk" + (TodaySteps > 0 ? $", {Num(TodaySteps)} today" : ""),
                $"{Num(Watts)} watts",
            };
            if (CanRadar && CanDowse) lines.Add("! The Poké Radar and Dowsing are ready.");
            else if (CanRadar) lines.Add($"! The Poké Radar is ready ({WalkerRules.RadarCost} W).");
            else if (CanDowse) lines.Add($"! Dowsing is ready ({WalkerRules.DowsingCost} W).");
            return string.Join("\n", lines);
        }
    }

    /// <summary>Whether two notices would show the same thing.</summary>
    public bool SameAs(WalkerNotice other) => Title == other.Title && Detail == other.Detail && Course == other.Course
        && Species == other.Species && Form == other.Form && Shiny == other.Shiny && Goal == other.Goal;

    /// <summary>The notice for a counted walk; null with nobody on a walk.</summary>
    public static WalkerNotice? For(WalkerState state, long todaySteps)
    {
        if (state.Walk is not { } walk) return null;
        return new WalkerNotice(walk.Name, WalkerCourses.Find(walk.Course)?.Name ?? "", walk.Steps, Math.Max(0, todaySteps), state.Watts,
            WalkerWidget.CanRadar(state), WalkerWidget.CanDowse(state), WalkerRules.Unlocked(state).Count, walk.Species, walk.Form, walk.Shiny,
            walk.Course, walk.Catches.Count, walk.Items.Count, WalkerGoal.For(state));
    }

    private static string Num(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
