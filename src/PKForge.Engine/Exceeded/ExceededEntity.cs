using PKForge.Domain;
using PKForge.Engine.Expansion;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;

namespace PKForge.Engine.Exceeded;

/// <summary>
/// An Emerald Exceeded Pokémon outside its save: the 88 bytes the game boxes, then one byte telling
/// how its save numbers the species past <see cref="SharedSpeciesRange"/> (1 like the expansion pack,
/// 0 like the older build), which the record itself does not say.
/// </summary>
internal sealed class ExceededEntity : IHackRecord
{
    public static readonly ExceededEntity Instance = new();
    public const string Format = "PK3XC";

    /// <summary>Raw ids up to this one are the national dex in every Exceeded build; past it
    /// the older build numbers its species differently (Data/README.md).</summary>
    internal const int SharedSpeciesRange = 905;

    /// <summary>Move ids below the expansion's Z-moves (851 on), where the builds' PP agree.</summary>
    internal const int MaxSharedMove = 850;

    private static ExpansionData Data => ExpansionData.Instance;

    string IHackRecord.Format => Format;
    string IHackRecord.Game => ExceededFormat.GameName;
    string IHackRecord.SnapshotTag => ExceededEngineSession.SnapshotTag;
    public bool Fits(byte[] bytes) => bytes.Length == ExceededFormat.BoxMonSize + 1;

    public string? HomeRefusal(byte[] bytes) => Open(bytes) switch
    {
        null => null,
        var (mon, _) when SameInEveryBuild(mon) => "It can only go into a box: the game works out its party stats with a formula of its own.",
        _ => "It can only go into a box, in the version of the game it comes from: another one numbers its Pokémon differently.",
    };

    /// <summary>The record as a Pokémon (a private copy of the bytes) and whether it follows the pack, or null when it is not one.</summary>
    public static (ExceededMon Mon, bool Pack)? Open(byte[] bytes) =>
        bytes.Length == ExceededFormat.BoxMonSize + 1 && bytes[^1] <= 1 && new ExceededMon(bytes.ToArray(), 0, false) is { IsEmpty: false } mon && mon.Species <= Data.MaxSpecies
            ? (mon, bytes[^1] == 1) : null;

    public static bool SameInEveryBuild(ExceededMon mon) => mon.Species <= SharedSpeciesRange && mon.Moves.All(move => move <= MaxSharedMove);

    /// <summary>Whether a record's species id means the same Pokémon in the pack.</summary>
    public static bool SpeciesKnown(ExceededMon mon, bool pack) => (mon.Species <= SharedSpeciesRange || pack) && Data.IsNamedSpecies(mon.Species);

    public static (int National, int Form, SpriteTraits Traits) LookOf(ExceededMon mon, bool pack)
    {
        if (!SpeciesKnown(mon, pack)) return (0, 0, default);
        var (form, traits) = Data.FormOf(mon.Species);
        var national = Data.NationalIdOf(mon.Species);
        return (national, form, RomhackForms.Drawn(national, form, traits, Data.FormLabel(mon.Species)) with { Female = GenderOf(mon, pack) == 1 });
    }

    public static int GenderOf(ExceededMon mon, bool pack) =>
        SpeciesKnown(mon, pack) ? ExpansionMon.GenderOf(mon.Pid, Data.GenderRatio(mon.Species)) : 2;

    /// <summary>The PKHeX id of a raw expansion move, below the Z-moves where both builds agree; 0 past it.</summary>
    public static int MoveToNational(int move) => move is > 0 and <= MaxSharedMove ? Data.MoveToNational(move) : 0;

    private static int LevelOf(ExceededMon mon, bool pack) => SpeciesKnown(mon, pack) ? Data.LevelForExperience(mon.Species, mon.Experience) : 0;

    public BankEntryInfo? Describe(byte[] bytes, string sourceName)
    {
        if (Open(bytes) is not var (mon, pack)) return null;
        var (national, form, traits) = LookOf(mon, pack);
        return new BankEntryInfo(national, form, mon.IsShiny, mon.Nickname, LevelOf(mon, pack), 3, sourceName, Format, Data.ItemToNational(mon.HeldItem), traits);
    }

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Open(bytes) is var (mon, pack) ? (mon.IsEgg, GenderOf(mon, pack), 0, Data.ItemToNational(mon.HeldItem)) : null;

    public string? Soul(byte[] bytes) =>
        Open(bytes) is var (mon, _) ? ParkIdentity.Soul(mon.Pid, null, mon.OriginalTrainerName, (int)(mon.Otid & 0xFFFF)) : null;

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Open(bytes) is not var (_, pack)) return null;
        var session = new ExceededEngineSession(pack, displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Open(bytes) is not var (mon, pack) || !SpeciesKnown(mon, pack)) return null;
        var before = LevelOf(mon, pack);
        if (mon.IsEgg) return (bytes.ToArray(), before, before, 0, 0);
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, Data.ExperienceAtLevel(mon.Species, HackMon.LevelCap(maxLevel, before)));
        mon.Experience += gained;
        mon.Friendship += closer;
        return ([.. mon.BoxPart, bytes[^1]], before, LevelOf(mon, pack), gained, closer);
    }

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Open(bytes) is not var (mon, pack)) return null;
        var (national, form, traits) = LookOf(mon, pack);
        var ups = mon.MovePpUps;
        return new HackMon
        {
            Game = ExceededFormat.GameName,
            Species = national > 0 ? Data.SpeciesName(mon.Species) : null,
            National = national,
            Form = form,
            Traits = traits,
            FormName = national > 0 ? Data.FormLabel(mon.Species) : "",
            Pid = mon.Pid,
            TrainerId = mon.Otid,
            Nature = mon.Nature,
            Gender = GenderOf(mon, pack),
            Shiny = mon.IsShiny,
            Nickname = mon.Nickname,
            TrainerName = mon.OriginalTrainerName,
            Friendship = mon.Friendship,
            Ball = null,
            Level = LevelOf(mon, pack),
            Experience = mon.Experience,
            IsEgg = mon.IsEgg,
            AbilitySlot = null,
            Moves = [.. mon.Moves.Select((move, i) => (Move: move, Ups: ups[i])).Where(m => m.Move != 0)
                .Select(m => new HackMove(MoveToNational(m.Move), m.Move <= MaxSharedMove ? Data.MoveName(m.Move) : null, m.Ups))],
            HeldItem = Data.ItemToNational(mon.HeldItem),
            HeldItemName = Data.IsKnownItem(mon.HeldItem) ? Data.ItemName(mon.HeldItem) : null,
            Ivs = null,
            Evs = null,
        }.Read(origin, out refusal);
    }
}
