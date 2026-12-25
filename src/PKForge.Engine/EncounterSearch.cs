using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// PKHeX's search for the ways a Pokémon can be obtained. The kinds of encounters it looks through are one
/// setting for the whole app, which making a Pokémon narrows for a while (no gifts, only what fits a ball):
/// a search made meanwhile on another thread would miss some, so they take turns.
/// </summary>
internal static class EncounterSearch
{
    internal static readonly object Gate = new();

    /// <summary>The encounters <paramref name="which"/> accepts, at most <paramref name="most"/> of them.</summary>
    internal static List<IEncounterable> Find(PKM pk, ITrainerInfo trainer, ReadOnlyMemory<ushort> moves, Func<IEncounterable, bool> which, int most, params GameVersion[] versions)
    {
        lock (Gate)
            return [.. EncounterMovesetGenerator.GenerateEncounters(pk, trainer, moves, versions).Where(which).Take(most)];
    }
}
