namespace PKForge.Domain;

/// <summary>Counts as a sentence says them.</summary>
public static class Words
{
    // The same for one and for many.
    private static readonly string[] Alike = ["Pokémon", "Pokédex", "Mega"];

    /// <summary>"1 item", "3 items", "3 Pokémon".</summary>
    public static string Count(int n, string one)
    {
        ArgumentException.ThrowIfNullOrEmpty(one);
        return Count(n, one, Array.Exists(Alike, word => one.EndsWith(word, StringComparison.Ordinal)) ? one : one + "s");
    }

    /// <summary>For a plural that isn't the word and an s: "1 copy", "2 copies".</summary>
    public static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
