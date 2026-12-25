namespace PKForge.Domain;

/// <summary>Which questions warn, and which answers call them off: they don't sound like the others.</summary>
public static class QuestionTone
{
    private static readonly string[] Grave =
        ["can't be undone", "cannot be undone", "for good", " are lost", "won't be legal", "not legal", "would become illegal", "exist twice"];

    /// <summary>In a question of two answers, those that drop something for good.</summary>
    private static readonly string[] Drops = ["Delete", "Let it go"];

    /// <summary>True for a question whose answer can't be taken back, or that the player is advised against.</summary>
    public static bool Warns(string? message, IReadOnlyCollection<string> answers) =>
        answers.Count > 1
        && (answers.Any(answer => answer.EndsWith(" anyway", StringComparison.OrdinalIgnoreCase))
            || (answers.Count == 2 && answers.Any(Drops.Contains))
            || Grave.Any(mark => message?.Replace("None would become illegal", "").Contains(mark, StringComparison.OrdinalIgnoreCase) == true));

    /// <summary>True when the player turned a question down: its Cancel was chosen, or it was left with B.</summary>
    public static bool CalledOff(string? answer, IReadOnlyCollection<string> answers) =>
        answers.Any(IsCancel) && (answer is null || IsCancel(answer));

    private static bool IsCancel(string answer) => answer == "Cancel" || answer.StartsWith("Cancel (", StringComparison.Ordinal);
}
