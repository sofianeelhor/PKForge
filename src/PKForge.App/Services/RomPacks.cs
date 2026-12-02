using System.Collections.Concurrent;
using System.Text.Json;
using PKForge.Engine.Roms;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// Each ROM's extracted data (<see cref="Gen3RomPack"/>), kept on the device by the ROM's SHA-1: a
/// Bank entry stamped with that SHA-1 shows its game's species data, types and names long after
/// the ROM was read, moved or deleted. Written atomically; a pack from an older extraction version
/// is ignored (and remade the next time the ROM is read).
/// </summary>
public static class RomPacks
{
    private static readonly ConcurrentDictionary<string, Gen3RomPack?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static string Folder => Path.Combine(FileSystem.AppDataDirectory, "rom-packs");

    private static string PathOf(string sha1) => Path.Combine(Folder, sha1.ToUpperInvariant() + ".json");

    /// <summary>Keeps <paramref name="pack"/> for its ROM.</summary>
    public static void Save(Gen3RomPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        Cache[pack.Sha1] = pack;
        try
        {
            Directory.CreateDirectory(Folder);
            AtomicFile.WriteText(PathOf(pack.Sha1), JsonSerializer.Serialize(pack));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("rom-packs", $"Could not keep the data of ROM {pack.Sha1}: {error.Message}");
        }
    }

    /// <summary>The pack of the ROM with this SHA-1, or null when it was never read on this device.</summary>
    public static Gen3RomPack? Get(string sha1) => Cache.GetOrAdd(sha1, Load);

    private static Gen3RomPack? Load(string sha1)
    {
        try
        {
            var path = PathOf(sha1);
            if (!File.Exists(path))
                return null;
            var pack = JsonSerializer.Deserialize<Gen3RomPack>(File.ReadAllText(path));
            return pack is { Version: Gen3RomPack.CurrentVersion } ? pack : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }
}
