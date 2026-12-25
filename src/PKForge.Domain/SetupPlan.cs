namespace PKForge.Domain;

/// <summary>What the setup goes through, in this order.</summary>
public enum SetupStep { Hello, Play, Link, Style, Colors, Sound, End }

/// <summary>
/// The setup: who is shown it, which of its steps, and where it goes on after it was left halfway.
/// It is shown once to everyone for each <see cref="Version"/>, to those who already use PKForge too.
/// </summary>
public static class SetupPlan
{
    /// <summary>Raised when there is something new to choose: everyone goes through the setup once more.</summary>
    public const int Version = 33;

    /// <param name="seen">The version of the setup the player finished last; 0 for none.</param>
    public static bool Due(int seen) => seen < Version;

    /// <summary>A shelf that already has games has nothing to link: that question is left out.</summary>
    public static IReadOnlyList<SetupStep> Steps(bool hasGames) => hasGames
        ? [SetupStep.Hello, SetupStep.Play, SetupStep.Style, SetupStep.Colors, SetupStep.Sound, SetupStep.End]
        : [SetupStep.Hello, SetupStep.Play, SetupStep.Link, SetupStep.Style, SetupStep.Colors, SetupStep.Sound, SetupStep.End];

    /// <summary>Which question a step is, and of how many; -1 for the welcome and the goodbye.</summary>
    public static (int Index, int Count) Question(IReadOnlyList<SetupStep> steps, SetupStep step)
    {
        var count = steps.Count(IsQuestion);
        return IsQuestion(step) ? (steps.Where(IsQuestion).ToList().IndexOf(step), count) : (-1, count);
    }

    private static bool IsQuestion(SetupStep step) => step is not (SetupStep.Hello or SetupStep.End);

    public static SetupStep Next(IReadOnlyList<SetupStep> steps, SetupStep step) => steps.FirstOrDefault(s => s > step, SetupStep.End);

    /// <summary>The question before, or null at the first one: the welcome is not said twice.</summary>
    public static SetupStep? Before(IReadOnlyList<SetupStep> steps, SetupStep step)
    {
        for (var i = steps.Count - 1; i >= 0; i--)
            if (steps[i] < step && IsQuestion(steps[i])) return steps[i];
        return null;
    }

    /// <summary>
    /// Where a setup that was left goes on. What was kept may be a step this setup no longer has
    /// (the games were linked meanwhile), or nothing that can be read: then it starts over.
    /// </summary>
    public static SetupStep Resume(IReadOnlyList<SetupStep> steps, string? kept)
    {
        if (!Enum.TryParse<SetupStep>(kept, out var step) || !Enum.IsDefined(step)) return SetupStep.Hello;
        return steps.Contains(step) ? step : Next(steps, step);
    }

    // ── What is said ──

    public static string Hello(bool returning) => returning
        ? "Welcome back! There are new things to show you."
        : "Hello! Welcome to PKForge!";

    /// <summary>What a link found. Nothing: the folder to look for is said again.</summary>
    public static string Linked(string name, string? folder, int games) => games switch
    {
        > 0 => $"{Games(games)}! Any other one?",
        _ when folder is not null => $"No games there. For {name}, pick {folder}.",
        _ => "No games there. Any other one?",
    };

    public static string Shelf(int games) => $"{Games(games)}! I'll back up every change.";

    public static string Games(int count) => count == 1 ? "1 game" : $"{count.ToString(System.Globalization.CultureInfo.InvariantCulture)} games";
}
