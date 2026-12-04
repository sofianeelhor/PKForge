using PKForge.Domain;
using PKForge.Engine.EliteRedux;
using PKForge.Engine.Exceeded;
using PKForge.Engine.Expansion;
using PKForge.Engine.FireRedHacks;
using PKForge.Engine.OriginHeartGold;
using PKForge.Engine.Quetzal;
using PKForge.Engine.RadicalRed;
using PKForge.Engine.SoulGold;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>A ROM hack whose Pokémon the Bank stores as that game's own record, which no PKHeX type can hold.</summary>
internal interface IHackRecord
{
    string Format { get; }
    string Game { get; }
    string SnapshotTag { get; }

    /// <summary>True when the bytes have the size of this game's record.</summary>
    bool Fits(byte[] bytes);

    BankEntryInfo? Describe(byte[] bytes, string sourceName);

    (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes);

    string? Soul(byte[] bytes);

    /// <summary>A throwaway session of the game with the record in box 1 slot 1.</summary>
    ISaveEngineSession? Host(byte[] bytes, string? displayName);

    (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, uint exp, int friendship, Func<int, int>? maxLevel);

    /// <summary>What an official game reads. <paramref name="origin"/> is the game a Pokémon read whole says it
    /// comes from; what it leaves behind goes into the reading's notes.</summary>
    CfruTraveler.Reading? Read(byte[] bytes, GameVersion origin, out string? refusal);

    /// <summary>Why a save of this very game refuses a readable record, or null.</summary>
    string? HomeRefusal(byte[] bytes);
}

/// <summary>
/// The ROM hack records the Bank stores as their game boxes them: the CFRU hacks'
/// (<see cref="CfruEntity"/>) and each <see cref="IHackRecord"/>. Everything that reads stored
/// bytes asks here first.
/// </summary>
internal static class HackEntity
{
    private static readonly IReadOnlyList<IHackRecord> Records =
    [
        SoulGoldEntity.Instance, OriginHeartGoldEntity.Instance, .. ExpansionEntity.All, FireRedHackEntity.Extended, FireRedHackEntity.Crystal,
        ExceededEntity.Instance, EliteReduxEntity.Instance, QuetzalEntity.Instance,
    ];

    public static readonly IReadOnlyList<string> Formats = [.. CfruEntity.Formats, .. Records.Select(r => r.Format)];

    private static IHackRecord? RecordOf(string? format) => Records.FirstOrDefault(r => r.Format == format);

    /// <summary>The hack format a recorded format (type name, extension or file name) names, else null.</summary>
    public static string? Recognize(string? format) =>
        EntityBytes.Normalize(format) is { } name && Formats.Contains(name) ? name : null;

    /// <summary>The hack format of <paramref name="bytes"/>, null when they are not such a record whatever their label says.</summary>
    public static string? Recognize(string? format, byte[] bytes) =>
        CfruEntity.Recognize(format, bytes) ?? (RecordOf(Recognize(format)) is { } record && record.Fits(bytes) ? record.Format : null);

    public static string GameName(string format) => RecordOf(format)?.Game ?? CfruEntity.GameName(format);

    /// <summary>The format of the game whose snapshot reports <paramref name="snapshotTag"/>, else null.</summary>
    public static string? FormatOfSnapshot(string snapshotTag) =>
        Records.FirstOrDefault(r => r.SnapshotTag == snapshotTag)?.Format ?? CfruEntity.FormatOfSnapshot(snapshotTag);

    /// <summary>True when a record can go from one game to the other as it is: the CFRU games share theirs.</summary>
    public static bool Crosses(string source, string target) => CfruEntity.Formats.Contains(source) && CfruEntity.Formats.Contains(target);

    /// <summary>The game of a snapshot that takes nothing but its own Pokémon, else null.</summary>
    public static string? TakesOnlyItsOwn(string snapshotTag) => Records.FirstOrDefault(r => r.SnapshotTag == snapshotTag)?.Game;

    public static string? HomeRefusal(byte[] bytes, string format) => RecordOf(format)?.HomeRefusal(bytes);

    /// <summary>What the Bank shows for these bytes, or null when they are not a Pokémon of that game.</summary>
    public static BankEntryInfo? Describe(byte[] bytes, string format, string sourceName) =>
        RecordOf(format) is { } record ? record.Describe(bytes, sourceName) : CfruEntity.Describe(bytes, format, sourceName);

    /// <summary>A throwaway session of the record's own game, for the Bank's summary and viewers.</summary>
    public static ISaveEngineSession? Host(byte[] bytes, string format, string? displayName) =>
        RecordOf(format) is { } record ? record.Host(bytes, displayName) : CfruEntity.Host(bytes, format, displayName);

    public static (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes, string format) =>
        RecordOf(format) is { } record ? record.Facts(bytes) : CfruEntity.Facts(bytes, format);

    public static string? Soul(byte[] bytes, string format) =>
        RecordOf(format) is { } record ? record.Soul(bytes) : CfruEntity.Soul(bytes);

    /// <summary>Adds EXP and friendship to a record, in its own fields (<see cref="CfruEntity.Grow"/>).</summary>
    public static (byte[] Data, int LevelBefore, int LevelAfter, uint Exp, int Friendship)? Grow(byte[] bytes, string format,
        uint exp, int friendship, Func<int, int>? maxLevel = null) =>
        RecordOf(format) is { } record ? record.Grow(bytes, exp, friendship, maxLevel) : CfruEntity.Grow(bytes, format, exp, friendship, maxLevel);

    /// <summary>The PKHeX reading with no game in view, or null when there is none.</summary>
    public static PKM? View(byte[] bytes, string format) =>
        RecordOf(format) is { } record ? record.Read(bytes, GameVersion.SL, out _)?.Entity : CfruEntity.ToPk3(bytes, format);

    /// <summary>What <see cref="View"/> leaves behind.</summary>
    public static IReadOnlyList<string> ViewNotes(byte[] bytes, string format) =>
        RecordOf(format)?.Read(bytes, GameVersion.SL, out _)?.Notes ?? [];

    /// <summary>How <paramref name="target"/> reads the record, or null with the reason when it cannot have that Pokémon.</summary>
    public static CfruTraveler.Reading? For(byte[] bytes, string format, SaveFile target, out string? refusal) =>
        RecordOf(format) is { } record
            ? record.Read(bytes, CrossFormatConverter.OriginIn(target), out refusal)
            : CfruTraveler.For(bytes, format, target, out refusal);
}
