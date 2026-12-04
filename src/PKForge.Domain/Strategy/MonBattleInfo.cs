namespace PKForge.Domain.Strategy;

/// <summary>
/// The battle sections of a Pokémon's summary: on STATS its tier, weaknesses and resistances and
/// its speed among the format's common Pokémon; on MOVES its moves' coverage. Null on the summary
/// where the helper stays silent (ROM hacks, Legends games, eggs).
/// </summary>
/// <param name="Tier">The Showdown tier in its game's main format ("OU", "UU"...), or null.</param>
/// <param name="FormatLabel">The format the tier, speeds and sets come from ("Gen 9 OU").</param>
/// <param name="Speed">Where its Speed lands among the format's common speeds, at <paramref name="SpeedLevel"/>.</param>
/// <param name="Month">The usage numbers' month ("October 2026").</param>
public sealed record MonBattleInfo(
    string GameKey,
    DefenseCard Defense,
    CoverageReport Coverage,
    string? Tier,
    string? FormatLabel,
    SpeedPlacement? Speed,
    int SpeedLevel,
    string Month,
    IReadOnlyDictionary<SpeciesForm, string> Names);
