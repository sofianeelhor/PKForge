namespace PKForge.Domain;

/// <summary>Which of the shelf's saves a Mystery Gift can be received in, known before any is opened.</summary>
public static class GiftTargets
{
    /// <param name="format">The card's own format, as <see cref="EventGiftDetails.Format"/> says it ("PGF", "WC8"…).</param>
    public static bool Takes(DetectedSave save, string? format, int generation)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (save.Generation != generation) return false;
        // Hacks with a layout of their own take no card; Boundless Black 2 takes Black 2's.
        if (save.Format is not (SaveFormat.Auto or SaveFormat.Standard)) return save.Format == SaveFormat.BoundlessBlack2 && generation == 5;
        if (generation < 7) return true;
        // From Gen 7 on, a generation is several games, each with cards of its own.
        var game = VersionSprites.Own(save.EngineHint, generation)?.Key;
        return format?.ToUpperInvariant() switch
        {
            "WB7" => game == "lgpe",
            "WC7" => game != "lgpe",
            "WB8" => game == "bdsp",
            "WA8" => game == "pla",
            "WC8" => game is not ("bdsp" or "pla"),
            "WA9" => game == "za",
            "WC9" => game != "za",
            _ => false,
        };
    }

    /// <summary>The games that take a card: from Gen 7 on, its generation has others that don't.</summary>
    public static string GamesOf(string? format, int generation) => format?.ToUpperInvariant() switch
    {
        "WB7" => "Let's Go",
        "WC7" => "the Alola games",
        "WB8" => "the Sinnoh remakes",
        "WA8" => "Legends: Arceus",
        "WC8" => "Sword and Shield",
        "WA9" => "Legends: Z-A",
        "WC9" => "Scarlet and Violet",
        _ => $"Gen {generation} games",
    };
}
