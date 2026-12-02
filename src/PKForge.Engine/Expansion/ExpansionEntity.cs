using PKForge.Domain;

namespace PKForge.Engine.Expansion;

/// <summary>
/// The entity format of a pokeemerald-expansion Pokémon in the Bank: the 80-byte boxed record
/// exactly as the save stores it (still under the Gen 3 cipher, which is keyed by the PID and
/// trainer id inside the record, so it can sit in any box slot), tagged with the hack it came
/// from.
///
/// These records are SEALED. The Bank keeps them for storage only: no PKHeX type reads them
/// (<see cref="EntityBytes.Parse(byte[], string?, PKHeX.Core.EntityContext)"/> returns null), so
/// they never reach an editor, a legality check, the Poképark or another game. Only a save of
/// the same hack takes the bytes back, unchanged, into an empty box slot. Hacks remap species
/// freely, so the tag names the hack, not just the expansion: a record never crosses into
/// another expansion hack, even one whose save layout is identical.
/// </summary>
internal static class ExpansionEntity
{
    /// <summary>One tag per hack (per <see cref="ExpansionGame"/>), and the profile whose tables describe it.</summary>
    private static readonly (string Format, ExpansionProfile Profile)[] Tags =
    [
        ("PK3XHS", ExpansionProfile.HeartAndSoul20),
        ("PK3XSTD", ExpansionProfile.StandardExpansion),
        ("PK3XPE", ExpansionProfile.PerfectEmerald),
        ("PK3XTRE", ExpansionProfile.TeamRocketEdition),
        ("PK3XBPE", ExpansionProfile.BlackPearlLegacy),
        ("PK3XFE", ExpansionProfile.FireEmerald),
        ("PK3XLAZ", ExpansionProfile.Lazarus),
        ("PK3XLUC", ExpansionProfile.Lucid),
        ("PK3XEE", ExpansionProfile.EmeraldEnhanced),
    ];

    public static readonly IReadOnlyList<string> Formats = [.. Tags.Select(tag => tag.Format)];

    /// <summary>The tag of a save's own records. Every profile of one hack shares it (the
    /// grown-SaveBlock2 standard layout is still the standard expansion).</summary>
    public static string FormatOf(ExpansionProfile profile) =>
        Tags.First(tag => tag.Profile.Game == profile.Game).Format;

    /// <summary>The sealed format a recorded format (type name, extension or file name) names, else null.</summary>
    public static string? Recognize(string? format) =>
        EntityBytes.Normalize(format) is { } name && Formats.Contains(name) ? name : null;

    /// <summary>The hack's display name for a sealed format, for refusals.</summary>
    public static string GameName(string format) => ProfileOf(format).GameName;

    private static ExpansionProfile ProfileOf(string format) => Tags.First(tag => tag.Format == format).Profile;

    /// <summary>The record as a readable mon, or null when the bytes are not one of this hack's records.</summary>
    private static ExpansionMon? Read(byte[] bytes, string format)
    {
        var profile = ProfileOf(format);
        if (bytes.Length != profile.BoxMonSize)
            return null;
        // One tag covers Team Rocket Edition's geometry whichever records it holds: Super
        // Mariomon's are the expansion's own, told apart by their header.
        var codec = profile.Codec == ExpansionMonCodec.TeamRocketEdition && ExpansionFormat.HasStandardHeader(bytes)
            ? ExpansionMonCodec.Standard
            : profile.Codec;
        var mon = new ExpansionMon(bytes.ToArray(), 0, false, profile.TableData, codec);
        return mon.IsEmpty || !mon.LooksValid ? null : mon;
    }

    /// <summary>
    /// The Bank's facts for a sealed record, read through its hack's tables. The species shown
    /// is the national twin the tables give; for a hack that changed what an id means it may be
    /// wrong, which only affects the picture: the bytes are never reinterpreted.
    /// </summary>
    public static BankEntryInfo? Describe(byte[] bytes, string format, string sourceName)
    {
        var name = Recognize(format);
        if (name is null || Read(bytes, name) is not { } mon)
            return null;
        var tables = ProfileOf(name).TableData;
        var species = tables.NationalIdOf(mon.Species);
        var nickname = mon.Nickname is { Length: > 0 } nick ? nick : tables.SpeciesName(mon.Species);
        // No held item: the record's item ids are the hack's own and have no national twin here.
        return new BankEntryInfo(species, 0, mon.IsShiny, nickname, mon.Level, 3, sourceName, name, 0, default(SpriteTraits));
    }

    /// <summary>The sealed record decoded (read-only use: nothing is ever written back), or null.</summary>
    internal static ExpansionMon? Mon(byte[] bytes, string? format) =>
        Recognize(format) is { } name ? Read(bytes, name) : null;

    /// <summary>The record's raw species id, as the hack numbers it, and its stored nickname
    /// field; null when unreadable.</summary>
    public static (int Species, string Nickname)? RawSpecies(byte[] bytes, string format) =>
        Recognize(format) is { } name && Read(bytes, name) is { } mon ? (mon.Species, mon.Nickname) : null;

    /// <summary>Egg flag, gender and ball for Bank sorting and filters; null when unreadable.</summary>
    public static (bool IsEgg, int Gender, int Ball, int HeldItem)? Facts(byte[] bytes, string format)
    {
        if (Recognize(format) is not { } name || Read(bytes, name) is not { } mon)
            return null;
        return (mon.IsEgg, mon.Gender, mon.Ball, 0);
    }
}
