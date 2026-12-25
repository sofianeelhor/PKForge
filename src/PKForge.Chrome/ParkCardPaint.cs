using PKForge.Domain;

namespace PKForge.Chrome;

/// <summary>
/// What the Poképark's resident card shows (its data, pages and choices), its Bonds page, the
/// lower screen's journal and the little pixel icons they share. The card and the dialogue box
/// themselves are painted by the app's ParkPanelPaint. Sizes are design pixels (the 1920×1080
/// screen) scaled by a unit.
/// </summary>
public static class ParkCardPaint
{
    /// <summary>Another resident and how this one feels about it: by species (love, family, rivals…)
    /// and by what happened in the park (friendship −100…100, rivalry 0…100).</summary>
    public sealed record BondRow(string Name, ParkPairKind Kind, int Friendship, int Rivalry);

    /// <summary>A line of the About page: a title and what it means.</summary>
    public sealed record AboutRow(string Title, string Text);

    /// <summary>A word for a bond: the species' own feeling first, then what happened in the park.</summary>
    public static string BondWord(BondRow row) => row.Kind switch
    {
        ParkPairKind.Love => "in love",
        ParkPairKind.Family => "family",
        ParkPairKind.Friends => "friends",
        ParkPairKind.Rivals => "sworn rivals",
        ParkPairKind.Fears => "scared of it",
        ParkPairKind.Hunts => "hunts it",
        _ when row.Rivalry >= 40 => "rivals",
        _ when row.Friendship >= 40 => "close friends",
        _ when row.Rivalry >= 15 => "tense",
        _ when row.Friendship >= 15 => "getting along",
        _ => "barely knows it"
    };
}
