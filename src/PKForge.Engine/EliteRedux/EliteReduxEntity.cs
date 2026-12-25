using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;

namespace PKForge.Engine.EliteRedux;

/// <summary>An Elite Redux Pokémon outside its save: the 52 bytes the game boxes (<see cref="EliteReduxMon"/>).</summary>
internal sealed class EliteReduxEntity : IHackRecord
{
    public static readonly EliteReduxEntity Instance = new();
    public const string Format = "PK3ER";
    private const string Game = EliteReduxEngineSession.GameName;

    private static EliteReduxData Data => EliteReduxData.Instance;

    string IHackRecord.Format => Format;
    string IHackRecord.Game => Game;
    string IHackRecord.SnapshotTag => EliteReduxEngineSession.SnapshotTag;
    public bool Fits(byte[] bytes) => bytes.Length == EliteReduxMon.BoxSize;
    public string? HomeRefusal(byte[] bytes) => "It can only go into a box: the game builds its party stats itself.";

    /// <summary>The record as a Pokémon (a private copy of the bytes), or null when it is not one.</summary>
    public static EliteReduxMon? Open(byte[] bytes) =>
        bytes.Length == EliteReduxMon.BoxSize && new EliteReduxMon(bytes.ToArray(), 0, false) is var mon && mon.LooksValid(Data) ? mon : null;

    /// <summary>National species, PKHeX form and sprite traits; a hack-only species reads as 0.</summary>
    public static (int National, int Form, SpriteTraits Traits) LookOf(EliteReduxMon mon)
    {
        var national = Data.NationalIdOf(mon.Species);
        var (form, traits) = RomhackForms.Resolve(national, Data.SpeciesName(mon.Species));
        return (national, form, traits with { Female = GenderOf(mon) == 1, Own = ShowdownCatalog.HackPicture(ShowdownCatalog.EliteRedux, mon.Species) });
    }

    private static int GenderOf(EliteReduxMon mon) => Data.GenderOf(mon.Pid, mon.Species);

    public static string NicknameOf(EliteReduxMon mon) => mon.Nickname is { Length: > 0 } nickname ? nickname : Data.SpeciesName(mon.Species);

    public BankEntryInfo? Describe(byte[] bytes, string sourceName)
    {
        if (Open(bytes) is not { } mon) return null;
        var (national, form, traits) = LookOf(mon);
        return new BankEntryInfo(national, form, mon.IsShiny, NicknameOf(mon), mon.Level, 3, sourceName, Format, Data.ItemToNational(mon.HeldItem), traits);
    }

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Open(bytes) is { } mon ? (mon.IsEgg, GenderOf(mon), Data.BallToNational(mon.Ball), Data.ItemToNational(mon.HeldItem)) : null;

    public string? Soul(byte[] bytes) =>
        Open(bytes) is { } mon ? ParkIdentity.Soul(mon.Pid, null, mon.OriginalTrainerName, (int)(mon.OtId & 0xFFFF)) : null;

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Open(bytes) is null) return null;
        var session = new EliteReduxEngineSession(displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Open(bytes) is not { } mon) return null;
        var before = mon.Level;
        if (mon.IsEgg) return (bytes.ToArray(), before, before, 0, 0);
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, EliteReduxMon.ExperienceAt(HackMon.LevelCap(maxLevel, before)));
        mon.Experience += gained;
        mon.Friendship += closer;
        return (mon.Raw(), before, mon.Level, gained, closer);
    }

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Open(bytes) is not { } mon) return null;
        var (national, form, traits) = LookOf(mon);
        var (name, formName) = Data.NameOf(mon.Species);
        var ability = Data.Ability(mon.Species, mon.AbilitySlot);
        return new HackMon
        {
            Game = Game,
            Species = name,
            National = national,
            Form = form,
            Traits = traits,
            FormName = formName,
            Pid = mon.Pid,
            TrainerId = mon.OtId,
            Nature = mon.Nature,
            Gender = GenderOf(mon),
            Shiny = mon.IsShiny,
            Nickname = mon.Nickname,
            TrainerName = mon.OriginalTrainerName,
            TrainerGender = mon.OtGender,
            Friendship = mon.Friendship,
            Ball = Data.BallToNational(mon.Ball),
            Level = mon.Level,
            Experience = mon.Experience,
            MetLevel = mon.MetLevel,
            IsEgg = mon.IsEgg,
            AbilitySlot = mon.AbilitySlot,
            Ability = Data.AbilityToNational(ability),
            OwnAbility = Data.AbilityName(ability),
            Moves = [.. mon.Moves.Where(move => move != 0).Select(move => new HackMove(Data.MoveToNational(move), Data.MoveName(move), 3))],
            HeldItem = Data.ItemToNational(mon.HeldItem),
            HeldItemName = Data.ItemName(mon.HeldItem),
            Ivs = mon.Ivs,
            Evs = mon.Evs,
        }.Read(origin, out refusal);
    }
}
