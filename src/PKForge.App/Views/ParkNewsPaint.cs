using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The park's news in the plates' language, in design pixels (the screen 1920 wide). On the way
/// back, everything that happened while the player was away, in one list: a plate per story with
/// the faces of who is in it and when it happened. And the week's news by day, newest first, with
/// the kept pieces on a tab of their own. A kept piece wears a gold star.
/// </summary>
internal static class ParkNewsPaint
{
    /// <summary>A piece of news on show, and what goes with it: when it happened, or its time.</summary>
    public sealed record Row(ParkNewsItem Item, string When);
    private const float ListTop = 46, ListBottom = 22, AwayCap = 250, WeekCap = 160;
}
