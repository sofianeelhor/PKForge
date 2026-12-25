using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// The language a save is played in: the one its Pokémon are caught, named and traded in.
/// From Gen 4 on the save records it. Game Boy and Game Boy Advance saves only tell Japanese
/// (and Korean) from the rest, and PKHeX answers English for all the others: there, the
/// Pokémon the player caught say it.
/// </summary>
internal static class TrainerLanguage
{
    /// <summary>Null when nothing tells: a blank or damaged language, or one no game has.</summary>
    public static LanguageID? Of(SaveFile save)
    {
        var recorded = (LanguageID)save.Language;
        if (save.Generation <= 3 && recorded is not (LanguageID.Japanese or LanguageID.Korean) && SpokenByOwnPokemon(save) is { } spoken)
            return spoken;
        return Has(save, recorded) ? recorded : null;
    }

    /// <summary>Whether the game was made in it (Latin American Spanish came with Legends: Z-A).</summary>
    private static bool Has(SaveFile save, LanguageID language) =>
        language > LanguageID.None && Language.GetAvailableGameLanguages(save.Context).Contains((byte)language);

    private static LanguageID? SpokenByOwnPokemon(SaveFile save)
    {
        var mons = Enumerable.Range(0, SaveParser.PartySlots(save)).Select(slot => save.GetPartySlotAtIndex(slot))
            .Concat(save.HasBox ? Enumerable.Range(0, save.SlotCount).Select(index => save.GetBoxSlotAtIndex(index)) : []);
        var spoken = mons
            .Where(pk => pk is { Species: not 0, IsEgg: false } && pk.TID16 == save.TID16 && pk.OriginalTrainerName == save.OT)
            .Select(pk => (LanguageID)pk.Language)
            .Where(language => Has(save, language) && language is not (LanguageID.Japanese or LanguageID.Korean))
            .GroupBy(language => language)
            .OrderByDescending(group => group.Count())
            .Select(group => (Language: group.Key, Count: group.Count()))
            .ToList();
        // An English game catches nobody in another language, and English ones may have been made by PKForge
        // itself: however many of those there are, two caught in French say the game is French.
        return spoken.FirstOrDefault(own => own.Language is not LanguageID.English && own.Count > 1) is { Count: > 0 } native ? native.Language
            : spoken.Count > 0 ? spoken[0].Language : null;
    }
}
