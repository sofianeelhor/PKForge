using System.Text.Json;
using System.Text.Json.Serialization;
using PKForge.Domain;
using PKForge.Domain.Achievements;

namespace PKForge.Infrastructure;

/// <summary>
/// The achievement book on disk: one JSON file under <paramref name="root"/>, replaced atomically
/// (<see cref="AtomicFile"/>) and only when a change says something changed. Every change goes
/// through one lock; readers get a copy of their own. A damaged file is set aside as
/// <c>.damaged</c> and the book starts again rather than refusing every change.
/// </summary>
public sealed class AchievementStore(string root)
{
    public const string Folder = "achievements";
    public const string FileName = "achievements.json";

    private readonly Lock _gate = new();
    private AchievementBook? _book;

    public string Root { get; } = root;

    public string FilePath => Path.Combine(Root, FileName);

    /// <summary>Raised (on the writer's thread) after a change was written.</summary>
    public event Action? Changed;

    /// <summary>A copy of the book as it is now.</summary>
    public AchievementBook Read()
    {
        lock (_gate) return Clone(Load());
    }

    /// <summary>Changes the book under the lock; written only when <paramref name="change"/> says something changed.</summary>
    public bool Update(Func<AchievementBook, bool> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        bool changed;
        lock (_gate)
        {
            // Changed on a copy: a write that fails leaves the book in memory as it is on disk.
            var draft = Clone(Load());
            changed = change(draft);
            if (changed)
            {
                AtomicFile.Write(FilePath, Serialize(draft));
                _book = draft;
            }
        }
        if (changed) Changed?.Invoke();
        return changed;
    }

    /// <summary>Takes in another copy (the PKForge folder's, an archive's): the union of both.</summary>
    public bool MergeIn(byte[] incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        var theirs = Parse(incoming) ?? throw new InvalidDataException("This is not an achievements file.");
        return Update(book => AchievementRules.Union(book, theirs));
    }

    /// <summary>The stored file's bytes as they are (null when there is none), for the folder mirror.</summary>
    public byte[]? ReadBytes()
    {
        lock (_gate) return File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null;
    }

    /// <summary>An achievements file's content, or null when the bytes are not one.</summary>
    public static AchievementBook? Parse(byte[] bytes)
    {
        try
        {
            var book = JsonSerializer.Deserialize(bytes, AchievementJsonContext.Default.AchievementBook);
            return book is { Unlocks: not null } ? Normalize(book) : null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public static bool IsAchievements(byte[] bytes) => Parse(bytes) is not null;

    private AchievementBook Load()
    {
        if (_book is not null) return _book;
        if (!File.Exists(FilePath)) return _book = new AchievementBook();
        var bytes = File.ReadAllBytes(FilePath);
        if (Parse(bytes) is { } book) return _book = book;
        // Kept aside, never deleted: it can still be looked at or restored by hand.
        try { File.Copy(FilePath, FilePath + ".damaged", overwrite: true); }
        catch (IOException) { }
        return _book = new AchievementBook();
    }

    /// <summary>Nulls a hand-edited or partial file could carry never reach a merge.</summary>
    private static AchievementBook Normalize(AchievementBook book)
    {
        book.Unlocks = book.Unlocks.Where(u => !string.IsNullOrWhiteSpace(u.Key) && u.Value is not null)
            .ToDictionary(u => u.Key, u => u.Value, StringComparer.Ordinal);
        var ledger = book.Ledger ??= new ActivityLedger();
        ledger.Steps = Clean(ledger.Steps);
        ledger.Befriended = Clean(ledger.Befriended);
        ledger.ShinyBefriended = Clean(ledger.ShinyBefriended);
        ledger.BondHigh = Clean(ledger.BondHigh);
        ledger.ParkDays = Clean(ledger.ParkDays);
        ledger.Walks = (ledger.Walks ?? []).Where(w => !string.IsNullOrWhiteSpace(w.Key) && w.Value is not null)
            .ToDictionary(w => w.Key, w => w.Value, StringComparer.Ordinal);
        ledger.Playthroughs = (ledger.Playthroughs ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Key) && p.Value is not null)
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var playthrough in ledger.Playthroughs.Values) playthrough.Game ??= "";
        ledger.Legends = [.. (ledger.Legends ?? []).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.Ordinal)];
        return book;
    }

    private static Dictionary<string, T> Clean<T>(Dictionary<string, T>? map) =>
        (map ?? []).Where(e => !string.IsNullOrWhiteSpace(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

    private static byte[] Serialize(AchievementBook book) => JsonSerializer.SerializeToUtf8Bytes(book, AchievementJsonContext.Default.AchievementBook);

    private static AchievementBook Clone(AchievementBook book) => Parse(Serialize(book)) ?? new AchievementBook();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AchievementBook))]
internal partial class AchievementJsonContext : JsonSerializerContext
{
}

/// <summary>
/// The achievement book as <c>Achievements/achievements.json</c> in the PKForge folder. What comes in
/// is merged as a union (it only grows on every side), so a conflict never needs a copy, and a
/// deletion in the folder takes nothing away here: the next sync writes the file back.
/// </summary>
public sealed class AchievementMirrorSource(AchievementStore store) : IMirrorSource
{
    public const string FolderPath = "Achievements/achievements.json";

    public string Prefix => FolderPath;

    public ValueTask<IReadOnlyList<LocalMirrorFile>> SnapshotAsync(IReadOnlyDictionary<string, MirrorRecord> records, CancellationToken cancellationToken)
    {
        var bytes = store.ReadBytes();
        return ValueTask.FromResult<IReadOnlyList<LocalMirrorFile>>(bytes is null ? [] : [new LocalMirrorFile(FolderPath, MirrorPlan.Hash(bytes), () => bytes)]);
    }

    public ValueTask<MirrorApplied> ApplyAsync(IReadOnlyList<IncomingFile> pulled, IReadOnlyList<string> deleted, CancellationToken cancellationToken)
    {
        var leftAlone = new List<(string, string)>();
        foreach (var file in pulled)
        {
            if (!AchievementStore.IsAchievements(file.Bytes)) { leftAlone.Add((file.Path, "not an achievements file PKForge can read")); continue; }
            try { store.MergeIn(file.Bytes); }
            catch (IOException error) { leftAlone.Add((file.Path, $"the achievements here could not be written ({error.Message})")); }
        }
        return ValueTask.FromResult(new MirrorApplied(leftAlone, 0));
    }

    public ValueTask<byte[]?> MergeConflictAsync(string path, byte[] theirs, CancellationToken cancellationToken)
    {
        if (!AchievementStore.IsAchievements(theirs)) return ValueTask.FromResult<byte[]?>(null);
        store.MergeIn(theirs);
        return ValueTask.FromResult(store.ReadBytes());
    }
}
