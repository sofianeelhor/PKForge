using System.Security.Cryptography;

namespace PKForge.Engine.Roms;

/// <summary>
/// The exact identity of a ROM: a SHA-1 of its bytes. A save holds nothing that names the ROM
/// that wrote it, and hacks keep the retail header ("POKEMON EMER", BPEE), but a hack is
/// distributed as a patch applied to a known clean ROM, so every copy of one hack version hashes
/// the same (the way ROM databases and RetroAchievements identify games). A different base ROM or
/// a re-patched file hashes differently, so one game may be known by several hashes.
/// </summary>
public static class RomIdentity
{
    /// <summary>The ROM's SHA-1, in upper-case hex.</summary>
    public static string Sha1(ReadOnlySpan<byte> rom) => Convert.ToHexString(SHA1.HashData(rom));

    /// <summary>The 12-character title in the GBA header (0xA0), for display only: most hacks
    /// keep the retail one, a few write their own ("MARIOMON 1.5").</summary>
    public static string? HeaderTitle(ReadOnlySpan<byte> rom)
    {
        if (rom.Length < 0xAC)
            return null;
        var title = rom.Slice(0xA0, 12);
        var end = title.IndexOf((byte)0);
        var text = System.Text.Encoding.ASCII.GetString(end < 0 ? title : title[..end]).Trim();
        return text.Length == 0 || text.Any(c => c < 0x20 || c > 0x7E) ? null : text;
    }
}
