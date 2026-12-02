using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// A Bank Pokémon's own game's box icon, read from its ROM at deposit, when that game's species is
/// not the national one PKForge would draw (a ROM hack's fakemon); else null and the usual sprite
/// shows. One rule for the Bank's summary and the Poképark.
/// </summary>
public static class GameIcons
{
    /// <summary>The icon (PNG) of <paramref name="info"/>, or null.</summary>
    public static byte[]? Of(BankEntryInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Rom is not { Icon: { Length: > 0 } png, SpeciesName: { Length: > 0 } inGame })
            return null;
        var names = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames ?? [];
        var national = (uint)info.Species < (uint)names.Count ? names[info.Species] : "";
        return PKForge.Engine.Roms.Gen3RomMatch.SameName(inGame, national) ? null : png;
    }
}
