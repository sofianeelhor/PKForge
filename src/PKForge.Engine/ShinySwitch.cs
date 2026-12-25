using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>Turning shiny off, for every generation.</summary>
internal static class ShinySwitch
{
    /// <summary>
    /// PKHeX rolls a personality until the Pokémon stops being shiny. In Generations 1 and 2 there is none, the
    /// IVs decide: it would roll forever. There, one point of Speed is enough.
    /// </summary>
    public static bool TurnOff(PKM pk)
    {
        if (!pk.IsShiny) return false;
        if (pk is not GBPKM) return pk.SetUnshiny();
        pk.IV_SPE = 11;
        return true;
    }
}
