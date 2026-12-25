namespace PKForge.Domain;

/// <summary>What a comparison ends with, for the page underneath to do.</summary>
public enum CompareWish
{
    /// <summary>Those compared go back to wait, and one more is chosen.</summary>
    Another,
    Edit, Send, Move, Lock, Release,
    /// <summary>The others, not kept, are marked where they live.</summary>
    MarkOthers,
    /// <summary>The others, not kept, are released.</summary>
    ReleaseOthers,
}

/// <summary>One row of the actions: its name, a few words when the name isn't enough, its icon.</summary>
public sealed record CompareAction(CompareWish Wish, string Name, string Icon, string Why = "");

/// <summary>What can be done with a compared Pokémon, from the page the comparison lies over.</summary>
public static class CompareActions
{
    /// <summary>
    /// Only one at home on that page can be acted on: in a save, the open save's; in the Bank, the
    /// Bank's. Empty for any other. A locked Bank box lets nobody out.
    /// </summary>
    /// <param name="openDocument">The save open underneath; null in the Bank.</param>
    /// <param name="lockedBox">It lives in a Bank box that is locked.</param>
    /// <param name="locked">It can't be released, by the player's own lock.</param>
    public static IReadOnlyList<CompareAction> For(ComparePlace place, string? openDocument, bool inBank, SaveGuard guard, bool lockedBox, bool locked = false)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(guard);
        if (!AtHome(place, openDocument, inBank)) return [];
        var rows = new List<CompareAction>(5);
        if (guard.CanEditMon) rows.Add(new(CompareWish.Edit, "Edit", "art_edit"));
        if (!lockedBox) rows.Add(new(CompareWish.Send, "Send", "px_send", inBank ? "To a game" : "Game or Bank"));
        if (!lockedBox) rows.Add(new(CompareWish.Move, "Move", "px_move", "Another box"));
        if (!inBank) rows.Add(new(CompareWish.Lock, locked ? "Unlock" : "Lock", "art_lock"));
        if (!lockedBox) rows.Add(new(CompareWish.Release, "Release", "art_release"));
        return rows;
    }

    public static bool AtHome(ComparePlace place, string? openDocument, bool inBank) =>
        inBank ? place.Home == CompareHome.Bank : place.Home == CompareHome.Save && place.DocumentId is { } own && own == openDocument;

    /// <summary>Where one lives that isn't at home: "in the Bank", "in White 2".</summary>
    public static string Elsewhere(ComparePlace place, string? openGame) => place.Home == CompareHome.Bank ? "in the Bank"
        : place.Game is not { Length: > 0 } game || game == openGame ? "in another save" : $"in {game}";
}
