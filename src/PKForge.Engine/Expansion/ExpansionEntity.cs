using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;

namespace PKForge.Engine.Expansion;

/// <summary>
/// A Pokémon of a pokeemerald-expansion hack outside its save: the 80 bytes the game boxes, encrypted
/// as it stores them. One format per game PKForge can tell apart, since each may add species of its own
/// or lay its record out otherwise. Hacks on the engine's standard save (Seaglass, Lazarus, Lucid…)
/// share <c>PK3EX</c>: their records are the same, and some of those saves name no game.
/// </summary>
internal sealed class ExpansionEntity : IHackRecord
{
    public const string StandardFormat = "PK3EX";
    private static readonly ExpansionEntity Standard = new(StandardFormat, ExpansionProfile.StandardExpansion);

    public static readonly IReadOnlyList<ExpansionEntity> All =
    [
        Standard,
        new("PK3EE", ExpansionProfile.EmeraldEnhanced),
        new("PK3HNS", ExpansionProfile.HeartAndSoul20),
        new("PK3PE", ExpansionProfile.PerfectEmerald),
        new("PK3TR", ExpansionProfile.TeamRocketEdition),
        new("PK3BP", ExpansionProfile.BlackPearlLegacy),
        new("PK3FE", ExpansionProfile.FireEmerald),
    ];

    private readonly ExpansionProfile _profile;

    private ExpansionEntity(string format, ExpansionProfile profile) => (Format, _profile) = (format, profile);

    public static ExpansionEntity Of(ExpansionProfile profile) => All.First(entity => entity.SnapshotTag == profile.SnapshotTag);

    public string Format { get; }
    public string Game => _profile.GameName;
    public string SnapshotTag => _profile.SnapshotTag;
    private ExpansionData Data => _profile.TableData;

    public bool Fits(byte[] bytes) => bytes.Length == _profile.BoxMonSize;

    public string? HomeRefusal(byte[] bytes) =>
        Open(bytes) is { } mon && (_profile.Codec == ExpansionMonCodec.TeamRocketEdition || !Data.IsNamedSpecies(mon.Species))
            ? "It can only go into a box: its party stats come from the game's own ROM." : null;

    /// <summary>What to know before a record goes into a save of its format, or null. The standard one is
    /// shared by several hacks, which only agree on the ids every release has.</summary>
    public static string? HomeWarning(byte[] bytes) =>
        Standard.Open(bytes) is { } mon && ExpansionData.SharedSince18 is var shared
        && !(mon.Species <= shared.MaxSpecies && mon.Moves.All(shared.IsKnownMove) && shared.IsKnownItem(mon.HeldItem))
            ? "Only send it back to the hack it came from: in another one its species, moves or item may be something else." : null;

    /// <summary>The record as a Pokémon (a private copy of the bytes), or null when it is not one.</summary>
    public ExpansionMon? Open(byte[] bytes) =>
        Fits(bytes) && new ExpansionMon(bytes.ToArray(), 0, false, Data, _profile.Codec) is { IsEmpty: false, LooksValid: true } mon ? mon : null;

    /// <summary>Species, form and sprite traits: national 0 for a species nothing proves.</summary>
    public static (int National, int Form, SpriteTraits Traits) LookOf(ExpansionMon mon, ExpansionData data)
    {
        var (form, traits) = data.FormOf(mon.Species);
        var national = data.NationalIdOf(mon.Species);
        return (national, form, RomhackForms.Drawn(national, form, traits, data.FormLabel(mon.Species)) with { Female = mon.Gender == 1 });
    }

    public BankEntryInfo? Describe(byte[] bytes, string sourceName)
    {
        if (Open(bytes) is not { } mon) return null;
        var (national, form, traits) = LookOf(mon, Data);
        return new BankEntryInfo(national, form, mon.IsShiny, mon.Nickname, mon.Level, 3, sourceName, Format, Data.ItemToNational(mon.HeldItem), traits);
    }

    public (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes) =>
        Open(bytes) is { } mon ? (mon.IsEgg, mon.Gender, ExpansionBalls.ToNational(mon.Ball), Data.ItemToNational(mon.HeldItem)) : null;

    public string? Soul(byte[] bytes) =>
        Open(bytes) is { } mon ? ParkIdentity.Soul(mon.Pid, null, mon.OriginalTrainerName, (int)(mon.Otid & 0xFFFF)) : null;

    public ISaveEngineSession? Host(byte[] bytes, string? displayName)
    {
        if (Open(bytes) is null) return null;
        var session = ExpansionEngineSession.Blank(_profile, displayName);
        if (session.ImportSlot(0, 0, bytes, Format)) return session;
        session.Dispose();
        return null;
    }

    public (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel)
    {
        if (Open(bytes) is not { } mon || !Data.IsNamedSpecies(mon.Species)) return null;
        var before = mon.Level;
        if (mon.IsEgg) return (bytes.ToArray(), before, before, 0, 0);
        var (gained, closer) = HackMon.Gain(mon.Experience, mon.Friendship, exp, friendship, Data.ExperienceAtLevel(mon.Species, HackMon.LevelCap(maxLevel, before)));
        mon.SetExperience(mon.Experience + gained);
        mon.SetFriendship(mon.Friendship + closer);
        mon.Commit();
        return (mon.RawRecord(), before, mon.Level, gained, closer);
    }

    public CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal)
    {
        refusal = null;
        if (Open(bytes) is not { } mon) return null;
        var (national, form, traits) = LookOf(mon, Data);
        var (ability, ups) = (mon.ActiveAbility, mon.MovePpUps);
        var known = mon.KnowsAbilitySlotNames && ability <= ExpansionData.LastNationalAbility;
        return new HackMon
        {
            Game = Game,
            Species = national > 0 ? Data.SpeciesName(mon.Species) : null,
            National = national,
            Form = form,
            Traits = traits,
            FormName = Data.FormLabel(mon.Species),
            Pid = mon.Pid,
            TrainerId = mon.Otid,
            Nature = mon.Nature,
            Gender = mon.Gender,
            Shiny = mon.IsShiny,
            Nickname = mon.Nickname,
            TrainerName = mon.OriginalTrainerName,
            TrainerGender = mon.TrainerGender,
            Friendship = mon.Friendship,
            Ball = mon.KnowsBall ? ExpansionBalls.ToNational(mon.Ball) : null,
            Level = mon.Level,
            Experience = mon.Experience,
            MetLevel = mon.MetLevel,
            IsEgg = mon.IsEgg,
            AbilitySlot = Data.Abilities(mon.Species) is var (_, second, hidden) && (mon.AbilitySlot, second, hidden) is (1, not 0, _) or (2, _, not 0) ? mon.AbilitySlot : 0,
            Ability = known ? ability : 0,
            OwnAbility = mon.KnowsAbilitySlotNames && !known ? Data.AbilityName(ability) : null,
            Moves = [.. mon.Moves.Select((move, i) => (Move: move, Ups: ups[i])).Where(m => m.Move != 0)
                .Select(m => new HackMove(Data.MoveToNational(m.Move), Data.IsKnownMove(m.Move) ? Data.MoveName(m.Move) : null, m.Ups))],
            HeldItem = Data.ItemToNational(mon.HeldItem),
            HeldItemName = Data.IsKnownItem(mon.HeldItem) ? Data.ItemName(mon.HeldItem) : null,
            Ivs = mon.Ivs,
            Evs = mon.Evs,
            HyperTrained = mon.HyperTrained,
        }.Read(origin, out refusal);
    }
}
