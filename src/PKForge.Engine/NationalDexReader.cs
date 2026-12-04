using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// Reads a parsed save's Pokédex for the National Pokédex during the scan's own parse, so the
/// merge never opens a save a second time: the dex flags, and the Pokémon in its party and boxes
/// (a held Pokémon counts as caught; its form is kept). Read-only. Null when the save cannot be read.
/// </summary>
public static class NationalDexReader
{
    public static SaveDexDigest? FromSave(SaveFile save)
    {
        ArgumentNullException.ThrowIfNull(save);
        try
        {
            var seen = new List<int>();
            var caught = new List<int>();
            var last = Math.Min((int)save.MaxSpeciesID, SaveDexDigest.MaxSpecies);
            for (var species = 1; species <= last; species++)
            {
                var id = (ushort)species;
                if (save.GetSeen(id)) seen.Add(species);
                if (save.GetCaught(id)) caught.Add(species);
            }
            var held = new List<(int, int)>();
            if (save.HasParty)
                for (var slot = 0; slot < save.PartyCount; slot++) Add(save.GetPartySlotAtIndex(slot));
            if (save.HasBox)
                for (var box = 0; box < save.BoxCount; box++)
                    for (var slot = 0; slot < save.BoxSlotCount; slot++)
                        Add(save.GetBoxSlotAtIndex(box, slot));
            return SaveDexDigest.From(seen, caught, held);

            void Add(PKM pk)
            {
                if (pk.Species is > 0 && !pk.IsEgg && pk.Species <= save.MaxSpeciesID) held.Add((pk.Species, pk.Form));
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A dex that does not read never costs the save its place on the shelf.
            return null;
        }
    }

    /// <summary>A ROM hack's session, read through its own surface (<see cref="SaveDexDigest.Read"/>); null when it cannot be.</summary>
    public static SaveDexDigest? FromSession(ISaveEngineSession session)
    {
        try { return SaveDexDigest.Read(session); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return null; // as above: the save is described all the same
        }
    }
}
