using System.Text.Json;
using System.Text.RegularExpressions;

namespace PKForge.App.Services;

/// <summary>
/// What an item does, in the games' own words: the latest English bag text PokeAPI holds for it
/// ("Master Ball" → item/master-ball). Fetched once and kept beside the item's art; a miss is
/// retried after a day, like the art.
/// </summary>
public static partial class ItemText
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim Gate = new(3);
    private static readonly TimeSpan MissTtl = TimeSpan.FromHours(20);

    /// <summary>The item's text, or null (unknown item, or offline the first time).</summary>
    public static async Task<string?> GetAsync(string itemName)
    {
        if (string.IsNullOrWhiteSpace(itemName)) return null;
        var directory = Path.Combine(FileSystem.AppDataDirectory, "items");
        var cache = Path.Combine(directory, ItemArt.Slug(itemName) + ".txt");
        var miss = cache + ".miss";
        if (File.Exists(cache)) return await File.ReadAllTextAsync(cache).ConfigureAwait(false);
        if (File.Exists(miss) && DateTime.UtcNow - File.GetLastWriteTimeUtc(miss) < MissTtl) return null;

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (File.Exists(cache)) return await File.ReadAllTextAsync(cache).ConfigureAwait(false);
            Directory.CreateDirectory(directory);
            await using var stream = await Http.GetStreamAsync($"https://pokeapi.co/api/v2/item/{ItemArt.Slug(itemName)}/").ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
            var text = Latest(json.RootElement);
            if (text is null)
            {
                await File.WriteAllTextAsync(miss, "").ConfigureAwait(false);
                return null;
            }
            await File.WriteAllTextAsync(cache, text).ConfigureAwait(false);
            return text;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException)
        {
            try { await File.WriteAllTextAsync(miss, "").ConfigureAwait(false); } catch (IOException) { }
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>The last English bag text, on one line; else the short effect.</summary>
    private static string? Latest(JsonElement item)
    {
        string? found = null;
        if (item.TryGetProperty("flavor_text_entries", out var entries))
            foreach (var entry in entries.EnumerateArray())
                if (entry.GetProperty("language").GetProperty("name").GetString() == "en")
                    found = entry.GetProperty("text").GetString();
        if (found is null && item.TryGetProperty("effect_entries", out var effects))
            foreach (var entry in effects.EnumerateArray())
                if (entry.GetProperty("language").GetProperty("name").GetString() == "en")
                    found = entry.GetProperty("short_effect").GetString();
        return found is null ? null : Spaces().Replace(found.Replace("­\n", "").Replace("-\n", "-"), " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
