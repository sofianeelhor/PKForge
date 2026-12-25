using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>What the Bank's file shows of one Pokémon: its pages, whom, and the game's art it wears.</summary>
internal static class BankMonCard
{
    public static readonly string[] TabNames = ["Info", "Stats", "Moves", "Sprites"];
    public const int SpritesTab = 3;

    /// <param name="Dex">One Pokédex entry, wrapped, and the game it is from.</param>
    public sealed record Shown(BankEntry Entry, string SpeciesName, MonSummary? Summary, (List<string> Lines, string Version) Dex, bool CryPlaying);

    /// <summary>The Sprites tab: the games on offer, the cursor, the variant shown, and the one in use.</summary>
    public sealed record Picker(IReadOnlyList<VersionSprites.Game> Games, int Cursor, bool Shiny, bool Female, bool HasFemale,
        bool Focused, VersionSprites.Game? InUse, bool InUseShiny, bool InUseFemale);

    /// <summary>The game a Pokémon came from: the part after "Autopilot ·", a save's game name, else its generation.</summary>
    public static string GameOf(BankEntryInfo info)
    {
        var source = info.SourceName ?? "";
        var dot = source.LastIndexOf('·');
        if (dot >= 0) source = source[(dot + 1)..].Trim();
        if (source.StartsWith("Pokémon ", StringComparison.Ordinal)) source = source["Pokémon ".Length..];
        var looksLikeFile = source.Contains('.') || source.Length == 0 || source.Length > 22;
        return looksLikeFile ? $"Gen {info.Generation}" : source;
    }

    /// <summary>The game and look the stage shows.</summary>
    internal static (VersionSprites.Game? Game, SpriteLook Look) Wears(Shown shown, SpriteLook look, Picker? picking)
    {
        if (look.Traits.Own is not null) return (null, look); // no official game drew a ROM hack's own
        if (picking is { Focused: true } p && p.Cursor >= 0 && p.Cursor < p.Games.Count)
            return (p.Games[p.Cursor], look with { Shiny = p.Shiny, Traits = look.Traits with { Female = p.Female } });
        if (BankSpriteChoices.Applied(shown.Entry.Id, look) is { } chosen) return chosen;
        return (VersionSprites.Own(shown.Entry.Info.SourceName, shown.Entry.Info.Generation), look);
    }
}
