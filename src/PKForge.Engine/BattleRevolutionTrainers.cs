using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// The trainers of a Battle Revolution save. One file holds up to four of them, each with a party,
/// boxes and battle passes of their own; a session works on one and leaves the others as they are.
/// </summary>
internal static class BattleRevolutionTrainers
{
    private const int Places = 4;

    /// <summary>The trainers the file holds, by their place in it (1 to 4).</summary>
    public static IReadOnlyList<SaveTrainer> In(SAV4BR save)
    {
        var open = save.CurrentSlot;
        var trainers = new List<SaveTrainer>(Places);
        for (var place = 0; place < Places; place++)
        {
            save.CurrentSlot = place;
            // Read from the bytes: PKHeX's list names the free places too ("Empty 2").
            if (save.CurrentOT is { } name && !string.IsNullOrWhiteSpace(name)) trainers.Add(new(place + 1, name));
        }
        save.CurrentSlot = open;
        return trainers;
    }

    /// <summary>Puts the save on the trainer the player chose, or on the first one when nobody did.</summary>
    /// <exception cref="InvalidDataException">There is no such trainer: what goes in a free place is lost when a game starts there.</exception>
    public static void Open(SAV4BR save, string? chosenGame)
    {
        var trainers = In(save);
        if (trainers.Count == 0)
            throw new InvalidDataException("There's no trainer in this Battle Revolution save yet. Start the game, save once, then open it again.");
        var number = SaveIdentityRules.TrainerNumberOf(chosenGame) ?? trainers[0].Number;
        if (trainers.All(trainer => trainer.Number != number))
            throw new InvalidDataException($"Trainer {number} isn't in this Battle Revolution save anymore. Open it again from Home to choose another.");
        save.CurrentSlot = number - 1;
        ReadOwner(save);
    }

    /// <summary>PKHeX reads this game's trainer apart from <see cref="SaveFile.OT"/> and <see cref="SaveFile.ID32"/>,
    /// which stay on stand-ins: everything that asks whose save or whose Pokémon it is gets the real ones.</summary>
    public static void ReadOwner(SAV4BR save) => (save.OT, save.ID32) = (save.CurrentOT, (uint)save.SID16 << 16 | save.TID16);

    /// <summary>A Pokémon as <paramref name="save"/> keeps it: what is made or met as a DS game's goes into
    /// Battle Revolution in the Wii's byte order; any other save takes it as it is.</summary>
    public static PKM Native(SaveFile save, PKM pk) => save is SAV4BR && pk is PK4 ds ? Convert(ds, typeof(BK4), out _) ?? ds.ConvertToBK4() : pk;

    /// <summary>
    /// PKHeX's conversion, with what it forgets between the DS's byte order and the Wii's, the box
    /// markings (circle, triangle, heart...) first of all. Everything that may read or make a Battle Revolution
    /// Pokémon converts through here.
    /// </summary>
    public static PKM? Convert(PKM pk, Type destType, out EntityConverterResult result)
    {
        if (pk is BK4 wii && destType != typeof(BK4))
        {
            var ds = wii.ConvertToPK4();
            ds.MarkingValue = wii.MarkingValue;
            ds.RefreshChecksum();
            pk = ds;
            if (destType == typeof(PK4))
            {
                result = EntityConverterResult.Success;
                return pk;
            }
        }
        if (destType != typeof(BK4) || pk is BK4) return EntityConverter.ConvertToType(pk, destType, out result);
        if (EntityConverter.ConvertToType(pk, typeof(PK4), out result) is not PK4 there) return null;
        if (EntityConverter.ConvertToType(there, typeof(BK4), out result) is not BK4 arrived) return null;
        arrived.MarkingValue = there.MarkingValue;
        // PKHeX also takes off a form that doesn't show (the cloak a Mothim had as a Burmy).
        if (!IsLater(there.Species, there.Form)) arrived.Form = there.Form;
        arrived.RefreshChecksum();
        return arrived;
    }

    /// <summary>
    /// Says that a form isn't in Battle Revolution, or null when it is. The game is Diamond and Pearl's
    /// age: Rotom's appliances, Origin Giratina, Sky Shaymin and the Spiky-eared Pichu came after it.
    /// </summary>
    public static string? FormRefusal(SaveFile save, ushort species, byte form) => LacksForm(save, species, form)
        ? $"{GameInfo.GetStrings("en").specieslist[species]} ({PokemonForms.Name(species, form, save.Context)}) isn't in Battle Revolution."
        : null;

    public static bool LacksForm(SaveFile save, ushort species, byte form) => save is SAV4BR && IsLater(species, form);

    // PKHeX counts the Spiky-eared Pichu as every DS game's.
    private static bool IsLater(ushort species, byte form) =>
        form != 0 && (species == (ushort)Species.Pichu || !PersonalTable.DP.IsPresentInGame(species, form));

    /// <summary>The game whose learnsets a save goes by: Battle Revolution teaches nothing, so its
    /// Pokémon learn what Platinum teaches.</summary>
    public static GameVersion TaughtBy(SaveFile save) => save is SAV4BR ? GameVersion.Pt : save.Version;

    /// <summary>The places (0 to 3) whose bytes differ between two versions of a file.</summary>
    public static IReadOnlyList<int> Changed(SAV4BR before, SAV4BR after)
    {
        var changed = new List<int>();
        for (var place = 0; place < Places; place++)
        {
            before.CurrentSlot = after.CurrentSlot = place;
            if (!before.Data.SequenceEqual(after.Data)) changed.Add(place);
        }
        return changed;
    }
}
