using PKForge.Domain;

namespace PKForge.Engine.Roms;

/// <summary>How well a ROM fits a save's Pokémon (see <see cref="Gen3RomMatch"/>).</summary>
/// <param name="Checked">Pokémon compared (eggs and unreadable records are left out).</param>
/// <param name="Covered">Of those, how many have a name in the ROM at all.</param>
/// <param name="SpeciesNicknames">Of those, how many carry a nickname that is some species' name in the ROM.</param>
/// <param name="SpeciesNicknamesAgree">Of those, how many carry their own species' name.</param>
public sealed record RomAgreement(int Checked, int Covered, int SpeciesNicknames, int SpeciesNicknamesAgree)
{
    /// <summary>The share of the save's Pokémon the right ROM names: all of them, give or take a
    /// stray record; another game's ROM leaves the hack's own species unnamed.</summary>
    public const int RequiredCoveragePercent = 95;

    /// <summary>Species-name nicknames needed before they may speak against a ROM.</summary>
    public const int MinSpeciesNicknames = 3;

    /// <summary>Nothing to judge by: the save holds no comparable Pokémon.</summary>
    public bool Unknown => Checked == 0;

    /// <summary>Too many of the save's Pokémon have no name in the ROM: most likely another game's.</summary>
    public bool CoverageShort => Checked > 0 && Covered * 100 < Checked * RequiredCoveragePercent;

    /// <summary>Enough Pokémon still carry a species name, and most of those are another species
    /// in this ROM: a ROM of a related game that numbers its species differently.</summary>
    public bool NicknamesDisagree => SpeciesNicknames >= MinSpeciesNicknames && SpeciesNicknamesAgree * 2 < SpeciesNicknames;

    /// <summary>No reason to doubt the ROM.</summary>
    public bool Fits => !Unknown && !CoverageShort && !NicknamesDisagree;
}

/// <summary>
/// Whether a ROM belongs to a save, judged by the save's own Pokémon. Coverage decides: the
/// right ROM has a name for every species the save holds, while another game's ROM leaves the
/// hack's own species unnamed (measured on a Super Mariomon save: its own ROM named 176 of 176,
/// vanilla Emerald 0, Emerald Seaglass 77). Nicknames are a second check only: a Gen 3 game
/// writes the species name into the nickname field, but players rename freely, so only nicknames
/// that are a species name in the ROM count, and they must mostly name their own species.
/// </summary>
public static class Gen3RomMatch
{
    /// <summary>
    /// The raw species ids and nickname fields of a save's Gen 3 GBA Pokémon, party first, up to
    /// <paramref name="max"/>. Records the session cannot export are skipped.
    /// </summary>
    public static IReadOnlyList<(int Species, string Nickname)> Records(ISaveEngineSession session, int max = 120)
    {
        ArgumentNullException.ThrowIfNull(session);
        var records = new List<(int, string)>();
        var slots = Enumerable.Range(0, 6).Select(slot => (Box: -1, Slot: slot))
            .Concat(session.Snapshot.Slots.Where(s => s.Species is > 0 && !s.IsEgg).Select(s => (s.Box, s.Slot)));
        foreach (var (box, slot) in slots)
        {
            if (records.Count >= max) break;
            try
            {
                if (box == -1 && session.ReadEntity(box, slot) is { IsEmpty: true })
                    continue;
                var export = session.ExportSlot(box, slot);
                if (EntityBytes.RawGen3(export.Data, export.Format) is { } record && !IsEggName(record.Nickname))
                    records.Add(record);
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
            {
                // An empty party slot, or a record this engine cannot export: not evidence either way.
            }
        }
        return records;
    }

    /// <summary>How well <paramref name="names"/> fits <paramref name="records"/>: coverage, then species-name nicknames.</summary>
    public static RomAgreement Compare(Gen3SpeciesNameTable names, IReadOnlyList<(int Species, string Nickname)> records)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(records);
        var covered = records.Count(r => names.NameOf(r.Species) is not null);
        var speciesNicknames = records.Where(r => names.IsSpeciesName(r.Nickname)).ToList();
        var agree = speciesNicknames.Count(r => SameName(names.NameOf(r.Species), r.Nickname));
        return new RomAgreement(records.Count, covered, speciesNicknames.Count, agree);
    }

    /// <summary>True when a ROM's species name and a Pokémon's nickname field are the same name.</summary>
    public static bool SameName(string? romName, string nickname) =>
        romName is { Length: > 0 } && string.Equals(romName.Trim(), nickname.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsEggName(string nickname) => nickname.Trim().Equals("EGG", StringComparison.OrdinalIgnoreCase);
}
