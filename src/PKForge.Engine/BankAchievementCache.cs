using System.Text.Json;
using PKForge.Domain;
using PKForge.Domain.Achievements;

namespace PKForge.Engine;

/// <summary>
/// The achievements' facts of every Bank Pokémon (<see cref="EntityBytes.AchievementFacts"/>), each
/// parsed once and kept by (entry id, entry info) in one file of the cache folder: a launch reads
/// the file, not the Bank's bytes, and only a new or changed entry is parsed again. Losing the file
/// costs one parse of each entry, nothing more.
/// </summary>
public sealed class BankAchievementCache(string directory)
{
    /// <summary>The file, named for the shape of its facts: a new field (held items and moves came
    /// in v2, the language in v3) starts a new file, so every entry is parsed once more and nothing reads an old shape.</summary>
    public const string FileName = "achievement-bank-facts.v3.json";

    /// <summary>Files of earlier shapes, removed when the cache first loads.</summary>
    private static readonly string[] Outdated = ["achievement-bank-facts.json", "achievement-bank-facts.v2.json"];

    private sealed record Cached(Guid Id, BankEntryInfo Info, BankMonFacts Facts);

    private readonly Lock _gate = new();
    private Dictionary<Guid, Cached>? _cache;

    public string FilePath => Path.Combine(directory, FileName);

    /// <summary>
    /// The facts of every entry of <paramref name="entries"/>, by id. Entries already cached with the
    /// same info cost a lookup; the others are read from <paramref name="bank"/> and parsed. The file
    /// is written only when something changed. An entry whose bytes cannot be read now is left out
    /// (and tried again next time).
    /// </summary>
    public IReadOnlyDictionary<Guid, BankMonFacts> Read(IBankService bank, IReadOnlyList<BankEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(entries);
        lock (_gate)
        {
            var cache = _cache ??= Load();
            var facts = new Dictionary<Guid, BankMonFacts>(entries.Count);
            var changed = false;
            foreach (var entry in entries)
            {
                if (cache.TryGetValue(entry.Id, out var known) && known.Info == entry.Info)
                {
                    facts[entry.Id] = known.Facts;
                    continue;
                }
                BankMonFacts parsed;
                try { parsed = EntityBytes.AchievementFacts(entry, bank.GetData(entry.Id)) ?? BankMonFacts.Unknown; }
                catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    continue; // gone or unreadable right now: not cached, read again next time
                }
                cache[entry.Id] = new Cached(entry.Id, entry.Info, parsed);
                facts[entry.Id] = parsed;
                changed = true;
            }
            // Entries that left the Bank leave the cache.
            if (cache.Count > facts.Count)
            {
                var held = entries.Select(e => e.Id).ToHashSet();
                var gone = cache.Keys.Where(id => !held.Contains(id)).ToList();
                foreach (var id in gone) cache.Remove(id);
                changed |= gone.Count > 0;
            }
            if (changed) Save(cache);
            return facts;
        }
    }

    private Dictionary<Guid, Cached> Load()
    {
        foreach (var old in Outdated)
        {
            try { File.Delete(Path.Combine(directory, old)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        try
        {
            if (!File.Exists(FilePath)) return [];
            var list = JsonSerializer.Deserialize<List<Cached>>(File.ReadAllBytes(FilePath)) ?? [];
            return list.Where(c => c is { Info: not null, Facts: not null }).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        }
        catch (Exception error) when (error is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return []; // a cache: started again
        }
    }

    private void Save(Dictionary<Guid, Cached> cache)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var temporary = FilePath + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(cache.Values.ToList()));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A cache that cannot be written is parsed again next launch.
        }
    }
}
