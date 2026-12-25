using PKForge.Domain;
using PKForge.Engine.GsChronicles;
using PKForge.Engine.Unbound;
using PKHeX.Core;

namespace PKForge.Engine.RadicalRed;

/// <summary>
/// One CFRU hack's tables as a crossing reads them: its own ids on one side, national ids on
/// the other. Every hack built on CFRU boxes the same 58-byte record; only the ids differ.
/// </summary>
/// <param name="Abilities">The national ability ids of a species' two slots and hidden slot.</param>
internal sealed record CfruHack(
    string Format, string SnapshotTag, string Name, int MaxSpecies,
    Func<int, string> SpeciesName, Func<int, int> SpeciesToNational, Func<int, int> SpeciesFromNational,
    Func<int, string> MoveName, Func<int, int> MoveToNational, Func<int, int> MoveFromNational,
    Func<int, string> ItemName, Func<int, int> ItemToNational, Func<int, int> ItemFromNational,
    Func<int, (int A1, int A2, int Hidden)> Abilities,
    Func<uint, int, int> GenderOf, Func<int, int> GenderThreshold,
    Func<int, uint, int> LevelForExperience, Func<int, int, uint> ExperienceAtLevel)
{
    public static readonly CfruHack RadicalRed = Of(RadicalRedEngineSession.Profile);
    public static readonly CfruHack GsChronicles = Of(GsChroniclesEngineSession.Profile);
    public static readonly CfruHack Unbound = new(CfruEntity.Unbound, UnboundEngineSession.SnapshotTag, "Unbound", CfruForms.SharedWithUnbound,
        UnboundData.SpeciesName, UnboundData.NationalIdOf, UnboundData.SpeciesFromNational,
        UnboundData.MoveName, UnboundData.MoveToNational, UnboundData.MoveFromNational,
        UnboundData.ItemName, UnboundData.ItemToNational, UnboundData.ItemFromNational,
        UnboundAbilities, UnboundData.GenderOf, UnboundData.GenderThreshold,
        UnboundData.LevelForExperience, (species, level) => UnboundData.ExperienceAtLevel(UnboundData.GrowthRateFor(species), level));

    private static readonly CfruHack[] All = [RadicalRed, GsChronicles, Unbound];

    public static CfruHack? ByFormat(string? format) => Array.Find(All, hack => hack.Format == format);

    public static CfruHack? BySnapshot(string? tag) => Array.Find(All, hack => hack.SnapshotTag == tag);

    /// <summary>True for the species id the hack gives a national species' base form.</summary>
    public bool IsBase(int species) => SpeciesToNational(species) is > 0 and var national && SpeciesFromNational(national) == species;

    public static (int A1, int A2, int Hidden) UnboundAbilities(int species)
    {
        var (a1, a2, hidden) = UnboundData.AbilityIds(species);
        return (UnboundData.AbilityToNational(a1), UnboundData.AbilityToNational(a2), UnboundData.AbilityToNational(hidden));
    }

    private static CfruHack Of(CfruGameProfile profile)
    {
        var data = profile.Data;
        return new CfruHack(profile.EntityFormat, profile.SnapshotTag, profile.GameName, data.MaxSpeciesId,
            data.SpeciesName, data.NationalIdOf, data.SpeciesFromNational,
            data.MoveName, data.MoveToNational, data.MoveFromNational,
            data.ItemName, data.ItemToNational, data.ItemFromNational,
            data.AbilityIds, data.GenderOf, data.GenderThreshold,
            data.LevelForExperience, data.ExperienceAtLevel);
    }
}

/// <summary>
/// Which species id a hack gives a form. CFRU keeps no form byte: an Alolan Raichu is a species
/// of its own, named "Raichu-Alola" in Radical Red's and GS Chronicles' tables. Unbound's names
/// carry no form, but its ids are GS Chronicles' own up to Enamorus, so those names read them.
/// </summary>
internal static class CfruForms
{
    /// <summary>Unbound and GS Chronicles number every species alike up to here (Enamorus-Therian).</summary>
    internal const int SharedWithUnbound = 1259;

    /// <summary>All three hacks keep CFRU's numbering up to here, bar the ids Radical Red gave
    /// to other species (their national numbers differ, which tells them apart).</summary>
    private const int SharedByAll = 1185;

    /// <summary>Radical Red's 919 and 920 are its Primal Dialga and a second Palkia, the others' Origin Formes.</summary>
    private static bool Reused(int species) => species is 919 or 920;

    private static readonly Dictionary<string, Dictionary<(int, int), int>> Index = [];
    private static readonly Lock Gate = new();

    /// <summary>The PKHeX form a hack's species id stands for, 0 for a base form or one PKHeX does not name.</summary>
    public static (int Form, SpriteTraits Traits) Of(CfruHack hack, int species)
    {
        var national = hack.SpeciesToNational(species);
        if (national <= 0) return (0, default);
        return RomhackForms.Resolve(national, NameOf(hack, species, national));
    }

    /// <summary>The form and whose picture it is, a form only the hack has included.</summary>
    public static (int Form, SpriteTraits Traits) LookOf(CfruHack hack, int species)
    {
        var (form, traits) = Of(hack, species);
        if (hack == CfruHack.RadicalRed && ShowdownCatalog.HackPicture(ShowdownCatalog.RadicalRed, species) is { } own) return (form, traits with { Own = own });
        var national = hack.SpeciesToNational(species);
        return (form, national <= 0 ? traits : RomhackForms.Drawn(national, form, traits, RomhackForms.LabelOf(national, NameOf(hack, species, national))));
    }

    /// <summary>What the hack calls the form, when PKHeX has no number for it; null when it does, or for the usual form.</summary>
    public static string? WordOf(CfruHack hack, int species)
    {
        var national = hack.SpeciesToNational(species);
        if (national <= 0) return null;
        var (form, traits) = Of(hack, species);
        return RomhackForms.Word(national, form, traits, RomhackForms.LabelOf(national, NameOf(hack, species, national)));
    }

    /// <summary>The species' name with its form. Unbound's table writes no form, Radical Red's leaves some out
    /// (its three Burmy are all "Burmy"): GS Chronicles names the same ids.</summary>
    private static string NameOf(CfruHack hack, int species, int national)
    {
        var own = hack.SpeciesName(species);
        var named = CfruHack.GsChronicles;
        if (hack.Format == named.Format || own.Contains('-') && RomhackForms.LabelOf(national, own).Length > 0) return own;
        var shared = hack.Format == CfruEntity.Unbound ? species <= SharedWithUnbound : species <= SharedByAll && !Reused(species);
        return shared && named.SpeciesToNational(species) == national ? named.SpeciesName(species) : own;
    }

    /// <summary>The species id <paramref name="hack"/> gives a national species' form, 0 when it has none.
    /// Forms a Pokémon only takes in battle are left out: no box holds one.</summary>
    public static int Find(CfruHack hack, int national, int form)
    {
        if (form == 0) return hack.SpeciesFromNational(national);
        Dictionary<(int, int), int>? map;
        lock (Gate)
        {
            if (!Index.TryGetValue(hack.Format, out map))
            {
                map = [];
                for (var id = 1; id <= hack.MaxSpecies; id++)
                {
                    var (found, traits) = Of(hack, id);
                    var of = hack.SpeciesToNational(id);
                    if (found == 0 || traits != default || FormInfo.IsBattleOnlyForm((ushort)of, (byte)found, Latest.Generation)) continue;
                    map.TryAdd((of, found), id);
                }
                Index[hack.Format] = map;
            }
        }
        return map.TryGetValue((national, form), out var species) ? species : 0;
    }

    /// <summary>The id <paramref name="to"/> gives the very species and form <paramref name="species"/>
    /// is in <paramref name="from"/>, 0 when it has none.</summary>
    public static int Cross(CfruHack from, int species, CfruHack to)
    {
        var national = from.SpeciesToNational(species);
        if (national <= 0) return 0;
        if (from.IsBase(species)) return to.SpeciesFromNational(national);

        var unboundAndGsc = from != CfruHack.RadicalRed && to != CfruHack.RadicalRed;
        var shared = unboundAndGsc ? species <= SharedWithUnbound : species <= SharedByAll && !Reused(species);
        if (shared && to.SpeciesToNational(species) == national && !to.IsBase(species)) return species;

        var (form, traits) = Of(from, species);
        return form == 0 || traits != default ? 0 : Find(to, national, form);
    }
}

/// <summary>
/// A Pokémon going from one CFRU hack to another. Their 58-byte record is the same, so it
/// crosses whole: only the ids the two games number apart (species, held item, moves) are
/// rewritten, and its PID when the other game would read another ability or gender from it.
/// A PK3 can't carry it: it holds nothing newer than Generation 3.
/// </summary>
internal static class CfruCrossing
{
    /// <summary>Generation 3's "in-game trade" met location: each hack has its own map table.</summary>
    internal const int InGameTradeLocation = 254;

    /// <summary>The record <paramref name="to"/> boxes, or null with the reason one of its ids has
    /// no counterpart there (null too when the bytes are no Pokémon of <paramref name="from"/>).</summary>
    /// <param name="adjustments">Receives what changed to fit the other game (an ability it lacks).</param>
    public static byte[]? Cross(byte[] record, CfruHack from, CfruHack to, out string? refusal, List<string>? adjustments = null)
    {
        refusal = null;
        if (record.Length != RadicalRedFormat.PcMonSize) return null;
        var source = new RadicalRedMon(record.ToArray(), 0, false); // the raw fields only: the ids go through the hacks' tables
        if (!source.LooksValid) return null;
        var name = from.SpeciesName(source.Species);

        var species = CfruForms.Cross(from, source.Species, to);
        if (species <= 0)
        {
            var national = from.SpeciesToNational(source.Species);
            refusal = national > 0 && to.SpeciesFromNational(national) > 0 && !from.IsBase(source.Species)
                ? $"{name} is in a form {to.Name} does not have."
                : $"{name} does not exist in {to.Name}.";
            return null;
        }

        var moves = source.Moves;
        for (var i = 0; i < moves.Length; i++)
        {
            if (moves[i] == 0) continue;
            var landed = Counterpart(moves[i], from.MoveToNational, to.MoveFromNational, from.MoveName, to.MoveName);
            if (landed <= 0)
            {
                var move = from.MoveName(moves[i]);
                refusal = move.StartsWith('#')
                    ? $"{name} knows a newer move of {from.Name}'s ({move}) with no match in {to.Name}."
                    : $"{name} knows {move}, a move {to.Name} does not have.";
                return null;
            }
            moves[i] = landed;
        }

        var item = 0;
        if (source.HeldItem != 0)
        {
            item = Counterpart(source.HeldItem, from.ItemToNational, to.ItemFromNational, from.ItemName, to.ItemName);
            if (item <= 0)
            {
                refusal = $"{name} holds {from.ItemName(source.HeldItem)}, which {to.Name} does not have.";
                return null;
            }
        }

        var (a1, a2, hidden) = to.Abilities(species);
        if (a1 == 0)
        {
            refusal = $"{name} has no ability in {to.Name}'s data.";
            return null;
        }

        var target = new RadicalRedMon(record.ToArray(), 0, false) { Species = species, HeldItem = item, Moves = moves, MetLocation = InGameTradeLocation };
        var ability = Active(from.Abilities(source.Species), source);
        int? slot = null;
        if (ability != 0 && ability == a1) (target.HiddenAbility, slot) = (false, 0);
        else if (ability != 0 && ability == a2) (target.HiddenAbility, slot) = (false, 1);
        else if (ability != 0 && ability == hidden) target.HiddenAbility = true;
        else
        {
            if (hidden == 0) target.HiddenAbility = false;
            var strings = GameInfo.GetStrings("en").abilitylist;
            var landed = strings[Active((a1, a2, hidden), target)];
            adjustments?.Add(ability != 0
                ? $"Its ability {strings[ability]} becomes {landed}: {name} cannot have it in {to.Name}."
                : $"Its ability becomes {landed}, the one {to.Name} gives {name}.");
        }
        if (slot is { } wanted && Active((a1, a2, hidden), target) == ability) slot = null; // its own PID already picks it

        var gender = from.GenderOf(source.Pid, source.Species);
        if (slot is not null || (gender is 0 or 1 && to.GenderThreshold(species) is not (0 or 254 or 255) && to.GenderOf(target.Pid, species) != gender))
            target.Pid = CfruPid.Solve(target.Otid, target.Nature, target.IsShiny, to.GenderThreshold(species), gender == 1,
                target.HiddenAbility ? null : slot ?? (int)(target.Pid & 1));

        // A box stores EXP, not the level: a species the other game grows on another curve keeps its level.
        var level = from.LevelForExperience(source.Species, source.Experience);
        if (to.LevelForExperience(species, target.Experience) != level)
            target.Experience = Math.Max(1, to.ExperienceAtLevel(species, level));
        return target.Buffer;
    }

    private static int Active((int A1, int A2, int Hidden) slots, RadicalRedMon mon) =>
        mon.HiddenAbility && slots.Hidden != 0 ? slots.Hidden : (mon.Pid & 1) == 1 && slots.A2 != 0 ? slots.A2 : slots.A1;

    /// <summary>The other game's id for a move or item: through its national number, or, for one of
    /// CFRU's own that has none, the same id when both games name it alike.</summary>
    private static int Counterpart(int id, Func<int, int> toNational, Func<int, int> fromNational, Func<int, string> nameIn, Func<int, string> nameOut)
    {
        if (toNational(id) is > 0 and var national) return fromNational(national);
        var name = nameIn(id);
        return !name.StartsWith('#') && UnboundData.NormalizeName(name) is { Length: > 0 } key && UnboundData.NormalizeName(nameOut(id)) == key ? id : 0;
    }
}

/// <summary>
/// The PID solver of the CFRU games, which read nature, gender, shininess and ability slot from
/// the PID alone (a shiny's halves and trainer ID xor below 16).
/// </summary>
internal static class CfruPid
{
    /// <param name="threshold">The species' gender ratio; 0, 254 and 255 leave the low byte free.</param>
    /// <param name="abilitySlot">The parity to give it, null for any (a hidden ability).</param>
    public static uint Solve(uint otid, int nature, bool shiny, int threshold, bool female, int? abilitySlot)
    {
        var rnd = Random.Shared;
        for (var attempt = 0; attempt < 100_000; attempt++)
        {
            var low = (byte)rnd.Next(256);
            if (threshold is not (0 or 254 or 255) && low < threshold != female) continue;
            if (abilitySlot is { } slot && (low & 1) != (slot & 1)) continue;

            var free = (byte)rnd.Next(256);
            var partial = (int)(otid & 0xFFFF) ^ (int)(otid >> 16) ^ low ^ (free << 8);
            var high = ((shiny ? partial : partial ^ 0x0010) & 0xFFF0) | rnd.Next(16); // PID bit 0 comes from the low byte, not here
            var pid = (uint)high << 16 | (uint)free << 8 | low;
            if (pid % 25 == (uint)nature) return pid;
        }
        throw new InvalidOperationException("Could not solve a matching personality for this Pokémon.");
    }
}
