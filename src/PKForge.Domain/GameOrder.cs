namespace PKForge.Domain;

/// <summary>The order games stand in wherever several are listed.</summary>
public static class GameOrder
{
    /// <summary>
    /// The year a game came out: Red/Blue (1996) through Legends: Z-A (2025), with the
    /// GameCube side games and ROM hacks next to the era they belong to. A name nobody
    /// knows comes after them all, by generation.
    /// </summary>
    public static int RankOf(string label, int generation)
    {
        return label switch
        {
            // Substring traps first: FireRed contains "Red", HeartGold contains "Gold",
            // Omega Ruby contains "Ruby", Brilliant Diamond contains "Diamond"...
            _ when Has("FireRed") || Has("LeafGreen") ||
                    Has("Unbound") || Has("Radical Red") ||
                    Has("GS Chronicles") || Has("Fire Red Extended") ||
                    Has("Crystal Advance") => 2004,
            // Emerald-engine hacks without a retail name in their label sit with Emerald.
            _ when Has("Quetzal") || Has("Heart and Soul") ||
                    Has("pokeemerald-expansion") || Has("Team Rocket Edition") ||
                    Has("R.O.W.E.") || Has("Elite Redux") ||
                    Has("Lazarus") || Has("Lucid") => 2004,
            _ when Has("HeartGold") || Has("SoulSilver") => 2009,
            _ when Has("Black 2") || Has("White 2") => 2012,
            _ when Has("Omega") || Has("Alpha") => 2014,
            _ when Has("Ultra") => 2017,
            _ when Has("Let's Go") => 2018,
            _ when Has("Brilliant") || Has("Shining") ||
                    Has("Luminescent") => 2021,
            _ when Has("Legends: Arceus") => 2022,
            _ when Has("Legends: Z-A") => 2025,
            _ when Has("Battle Revolution") => 2006,
            _ when Has("Colosseum") => 2003,
            _ when Has("XD") => 2005,
            _ when Has("Box") => 2002,
            _ when Has("Red") || Has("Blue") ||
                    Has("Green") => 1996,
            _ when Has("Yellow") => 1998,
            _ when Has("Gold") || Has("Silver") => 1999,
            _ when Has("Crystal") => 2000,
            _ when Has("Ruby") || Has("Sapphire") => 2002,
            _ when Has("Emerald") => 2004,
            _ when Has("Diamond") || Has("Pearl") => 2006,
            _ when Has("Platinum") => 2008,
            _ when Has("Black") || Has("White") => 2010,
            _ when Has("X") || Has("Y") => 2013,
            _ when Has("Sun") || Has("Moon") => 2016,
            _ when Has("Scarlet") || Has("Violet") ||
                    Has("Compass") => 2022,
            _ => generation * 1000,
        };

        bool Has(string word) => label.Contains(word, StringComparison.Ordinal);
    }

    /// <summary>The saves to send to: the live ones by release year then name, then the backups the same way.</summary>
    public static IReadOnlyList<DetectedSave> ToSendTo(IEnumerable<DetectedSave> saves) =>
        [.. saves.OrderBy(save => save.IsCopy).ThenBy(save => RankOf(save.EngineHint, save.Generation))
            .ThenBy(save => save.GameLabel, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Which of <paramref name="saves"/> to show first: the one last sent to, else the one the Pokémon would most
    /// naturally go to (the open save from the Bank, the next game after its own from a save).
    /// </summary>
    /// <param name="open">The open save, when it is one of the destinations.</param>
    /// <param name="fromRank">The release year of the game the Pokémon is in, null from the Bank.</param>
    public static int First(IReadOnlyList<DetectedSave> saves, string? lastSentTo, string? open, int? fromRank)
    {
        ArgumentNullException.ThrowIfNull(saves);
        for (var i = 0; i < saves.Count; i++)
            if (saves[i].DocumentId == lastSentTo) return i;
        for (var i = 0; i < saves.Count; i++)
            if (saves[i].DocumentId == open) return i;
        if (fromRank is { } from)
            for (var i = 0; i < saves.Count; i++)
                if (!saves[i].IsCopy && RankOf(saves[i].EngineHint, saves[i].Generation) >= from) return i;
        return 0;
    }
}
