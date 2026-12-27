using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>
/// Platform-independent detection heuristics. File names are only a cheap pre-filter:
/// the authoritative detector is always an engine parse of the actual bytes.
/// </summary>
public static class EmulatorSaveHeuristics
{
    /// <summary>Extensions emulators use for flat save files (empty = extensionless, e.g. Switch "main").</summary>
    private static readonly string[] CandidateExtensions =
        ["", ".sav", ".srm", ".bin", ".dat", ".gci", ".dsv", ".bak", ".main"];

    /// <summary>Pokémon Switch title IDs, for friendly labels on Eden hits. Display-only.</summary>
    private static readonly Dictionary<string, string> SwitchTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["010003F003A34000"] = "Let's Go Pikachu",
        ["0100187003A36000"] = "Let's Go Eevee",
        ["0100ABF008968000"] = "Sword",
        ["01008DB008C2C000"] = "Shield",
        ["0100000011D90000"] = "Brilliant Diamond",
        ["010018E011D92000"] = "Shining Pearl",
        ["01001F5010DFA000"] = "Legends: Arceus",
        ["0100A3D008C5C000"] = "Scarlet",
        ["01008F6008C5E000"] = "Violet",
        ["0100F43008C44000"] = "Legends: Z-A",
    };

    public static bool IsCandidateFileName(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return CandidateExtensions.Contains(extension);
    }

    /// <summary>Dolphin links individual GCI saves, never whole multi-game memory cards, and the one
    /// file Battle Revolution writes in the Wii's storage.</summary>
    public static bool IsCandidateFileName(string fileName, EmulatorKind kind) =>
        kind == EmulatorKind.Dolphin
            ? fileName.EndsWith(".gci", StringComparison.OrdinalIgnoreCase) || fileName.Equals("PbrSaveData", StringComparison.OrdinalIgnoreCase)
            : IsCandidateFileName(fileName);

    /// <summary>Battle Revolution's disc in the Wii's storage, its code in hexadecimal: RPBE (America),
    /// RPBP (Europe) or RPBJ (Japan). The save is in data/GeniusPbr below it.</summary>
    private static readonly string[] BattleRevolutionTitles = ["52504245", "52504250", "5250424A"];

    /// <summary>
    /// A folder of the Wii's storage (Wii/title/00010000/&lt;disc&gt;) that is another game's or the
    /// console's own: Dolphin's holds thousands of files, and none of those is a Pokémon save.
    /// Anywhere else a folder is never left out by its name: a player's own may be a date (20241224).
    /// </summary>
    /// <param name="parent">The document id, or the path, of the folder that holds it.</param>
    public static bool IsOtherWiiTitle(string parent, string folder)
    {
        if (folder.Length != 8 || !folder.All(char.IsAsciiHexDigit)) return false;
        var above = parent.TrimEnd('/').Split('/', ':');
        bool Ends(params string[] path) =>
            above.Length >= path.Length && above[^path.Length..].SequenceEqual(path, StringComparer.OrdinalIgnoreCase);
        return Ends("Wii", "title") ? folder != "00010000"
            : Ends("Wii", "title", "00010000") && !BattleRevolutionTitles.Contains(folder, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsDolphinMemoryCard(string fileName) =>
        Path.GetExtension(fileName).Equals(".raw", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(fileName).Equals(".gcp", StringComparison.OrdinalIgnoreCase);

    /// <summary>Matches Eden's "main" / "*.bin" save file names (BDSP writes .bin, others extensionless "main").</summary>
    public static bool IsEdenSaveFileName(string fileName) =>
        fileName == "main" || fileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Derives a game label from a path-like document id by walking its segments backwards
    /// looking for a known Switch title ID directory name.
    /// </summary>
    public static string GuessSwitchGameLabel(string documentPath)
    {
        var parts = documentPath.Replace('\\', '/').Split('/');
        for (var i = parts.Length - 2; i >= 0; i--)
        {
            if (SwitchTitles.TryGetValue(PeanutsSaveLayout.FirstUser(parts[i]), out var name))
                return name;
        }
        return "Switch save";
    }

    private static readonly string[] RomExtensions = [".gba", ".gb", ".gbc", ".nds", ".3ds", ".cia", ".zip", ".7z"];

    /// <summary>
    /// A ROM beside the save with the same stem (Pizza Boy, Linkboy and "saves next to
    /// content" RetroArch setups). Its name is the strongest hint of which game wrote the save.
    /// </summary>
    public static string? FindSiblingRom(string saveFileName, IEnumerable<string>? siblingNames)
    {
        if (siblingNames is null) return null;
        var stem = Path.GetFileNameWithoutExtension(saveFileName);
        return siblingNames.FirstOrDefault(name =>
            !name.Equals(saveFileName, StringComparison.Ordinal) &&
            RomExtensions.Contains(Path.GetExtension(name).ToLowerInvariant()) &&
            Path.GetFileNameWithoutExtension(name).Equals(stem, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The folder a save sits in, from a path-like document id ("primary:RetroArch/saves/mGBA/x.srm"
    /// → "saves/mGBA"): enough to tell two same-named saves apart without leaking the whole path.
    /// </summary>
    public static string? FolderHint(string documentId)
    {
        var path = documentId.Replace('\\', '/');
        var colon = path.IndexOf(':');
        var slash = path.IndexOf('/');
        if (colon >= 0 && (slash < 0 || colon < slash)) path = path[(colon + 1)..]; // SAF volume prefix
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var folders = parts[..^1];
        return string.Join('/', folders[Math.Max(0, folders.Length - 2)..]);
    }

    /// <summary>NAND/SD-structured saves are the corruption-prone write path and get extra confirmation.</summary>
    public static bool RequiresExtraCare(EmulatorKind kind) =>
        kind is EmulatorKind.Azahar or EmulatorKind.CitraMmj or EmulatorKind.Eden or EmulatorKind.PeanutsNative;
}
