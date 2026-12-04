using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;

namespace PKForge.Engine.FireRedHacks;

/// <summary>
/// A Fire Red Extended or Crystal Advance Redux Pokémon outside its save: the 80 bytes the game boxes.
/// Crystal's two versions share a format, read through the later one's tables. Those name everything
/// the first version has, which refuses a record holding more.
/// </summary>
internal sealed class FireRedHackEntity : IHackRecord
{
    public static readonly FireRedHackEntity Extended = new("PK3FX", "FIREREDEXTENDED", FireRedHackGame.FireRedExtended);
    public static readonly FireRedHackEntity Crystal = new("PK3CA", "CRYSTALADVANCEREDUX", FireRedHackGame.CrystalAdvanceReduxExpanded);

    private readonly FireRedHackGame _game;

    private FireRedHackEntity(string format, string tag, FireRedHackGame game) => (Format, SnapshotTag, _game) = (format, tag, game);

    public static FireRedHackEntity Of(FireRedHackGame game) => game == FireRedHackGame.FireRedExtended ? Extended : Crystal;

    public string Format { get; }
    public string SnapshotTag { get; }
    public string Game => Tables.GameName;
    private FireRedHackTables Tables => FireRedHackTables.For(_game);

    public bool Fits(byte[] bytes) => bytes.Length == FireRedHackFormat.BoxRecordSize;

    /// <summary>The record as a Pokémon (a private copy of the bytes), or null when it is not one.</summary>
    public FireRedHackMon? Open(byte[] bytes) =>
        Fits(bytes) && new FireRedHackMon(bytes, _game == FireRedHackGame.FireRedExtended) is { LooksValid: true } mon ? mon : null;

    /// <summary>True when that version of the game has the species and the moves of the record.</summary>
    public static bool Knows(FireRedHackGame game, FireRedHackMon mon) =>
        game != FireRedHackGame.CrystalAdvanceRedux
        || (FireRedHackTables.IsRetailSpecies(mon.Species) && Enumerable.Range(0, 4).All(i => mon.Move(i) == 0 || FireRedHackTables.CrystalAdvanceRedux.MoveToNational(mon.Move(i)) != 0));

    public string? HomeRefusal(byte[] bytes) =>
        Open(bytes) is not { } mon ? null
        : !Knows(FireRedHackGame.CrystalAdvanceRedux, mon) && _game != FireRedHackGame.FireRedExtended
            ? "The first version of the game doesn't have all of it, and in a later one it can only go into a box."
        : !Tables.CanJoinParty(mon) ? "It can only go into a box: its party stats come from the game's own ROM."
        : null;

    /// <summary>The level a boxed Pokémon shows, 0 when only the ROM can tell.</summary>
    public static int LevelOf(FireRedHackMon mon) =>
        FireRedHackTables.LevelOf(mon.Species, mon.Experience) ?? FireRedHackTables.InferredLevel(mon.Experience);

    /// <summary>The gender shown: none for a species whose ratio is only in the ROM.</summary>
    public static int GenderOf(FireRedHackMon mon) => FireRedHackTables.RetailPersonal(mon.Species)?.Gender switch
    {
        null or PersonalInfo.RatioMagicGenderless => 2,
        PersonalInfo.RatioMagicFemale => 1,
        PersonalInfo.RatioMagicMale => 0,
        { } ratio => (mon.Pid & 0xFF) < ratio ? 1 : 0,
    };

    public BankEntryInfo? Describe(byte[] bytes, string sourceName) => Open(bytes) is { } mon
        ? new BankEntryInfo(Tables.NationalOf(mon.Species), Tables.FormOf(mon.Species, mon.Pid), mon.IsShiny, mon.Nickname, LevelOf(mon), 3,
            sourceName, Format, Tables.ItemToNational(mon.HeldItem), new SpriteTraits(Female: GenderOf(mon) == 1))
        : null;

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Open(bytes) is { } mon ? (mon.IsEgg, GenderOf(mon), mon.Ball, Tables.ItemToNational(mon.HeldItem)) : null;

    public string? Soul(byte[] bytes) => Open(bytes) is { } mon ? ParkIdentity.Soul(mon.Pid, null, mon.OriginalTrainerName, mon.Tid) : null;

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Open(bytes) is null) return null;
        var session = new FireRedHackEngineSession(_game, displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Open(bytes) is not { } mon || FireRedHackTables.Growth(mon.Species) is not { } growth) return null;
        var before = LevelOf(mon);
        if (mon.IsEgg) return (bytes.ToArray(), before, before, 0, 0);
        var cap = Experience.GetEXP((byte)HackMon.LevelCap(maxLevel, before), growth);
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, cap);
        mon.Experience += gained;
        mon.Friendship += closer;
        return (mon.Commit(), before, LevelOf(mon), gained, closer);
    }

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Open(bytes) is not { } mon) return null;
        var national = Tables.NationalOf(mon.Species);
        return new HackMon
        {
            Game = Game,
            Species = national > 0 ? Tables.SpeciesName(mon.Species) : null,
            National = national,
            Form = Tables.FormOf(mon.Species, mon.Pid),
            Pid = mon.Pid,
            TrainerId = mon.OtId,
            Nature = mon.Nature,
            Gender = FireRedHackTables.RetailPersonal(mon.Species) is null ? null : GenderOf(mon),
            Shiny = mon.IsShiny,
            Nickname = mon.Nickname,
            TrainerName = mon.OriginalTrainerName,
            TrainerGender = mon.TrainerGender,
            Friendship = mon.Friendship,
            Ball = mon.Ball,
            Level = LevelOf(mon) is > 0 and var level ? level : null,
            Experience = mon.Experience,
            MetLevel = mon.MetLevel,
            IsEgg = mon.IsEgg,
            AbilitySlot = mon.AbilityBit,
            Ability = Tables.ProvenAbility(mon.Species, mon.AbilityBit),
            Moves = [.. Enumerable.Range(0, 4).Where(i => mon.Move(i) != 0)
                .Select(i => new HackMove(Tables.MoveToNational(mon.Move(i)), null, mon.PpUps(i)))],
            HeldItem = Tables.ItemToNational(mon.HeldItem),
            HeldItemName = null,
            Ivs = [.. Enumerable.Range(0, 6).Select(mon.Iv)],
            Evs = [.. Enumerable.Range(0, 6).Select(mon.Ev)],
        }.Read(origin, out refusal);
    }
}
