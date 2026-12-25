
namespace PKForge.Chrome;

/// <summary>
/// The PKForge statue's credits, painted as the games end their stories: the park dimmed behind,
/// little stars twinkling, the PKForge logo, then each section's heading in gold between two
/// diamonds, each name in white with what they did underneath, and the Pokémon living in the park
/// walking beside the names of those who drew them; the roll fades in at the bottom and out at
/// the top.
/// </summary>
public static class ParkCreditsPaint
{
    /// <summary>A name and what they did; a Pokémon's sprite to show beside it, if any.</summary>
    public sealed record Entry(string Name, string? Role = null, (int Species, int Form, bool Shiny)? Sprite = null);
    public sealed record Section(string Heading, IReadOnlyList<Entry> Entries);

}
