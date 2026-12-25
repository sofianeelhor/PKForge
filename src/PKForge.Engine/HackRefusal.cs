namespace PKForge.Engine;

/// <summary>What is said when an engine can't do something in a ROM hack. The exact reason goes to the log, inside the error.</summary>
internal static class HackRefusal
{
    public const string Unsupported = "PKForge can't do this in this ROM hack yet.";

    public static NotSupportedException NotYet(string detail) => Because(Unsupported, detail);

    public static NotSupportedException Because(string said, string detail) => new(said, new NotSupportedException(detail));
}
