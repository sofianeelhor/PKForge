using System.Text.Json;
using System.Text.Json.Serialization;
using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>
/// The National Pokédex on disk: one JSON file under <paramref name="root"/>, replaced atomically
/// (<see cref="AtomicFile"/>) and only when a merge added something, so rescanning an unchanged
/// shelf writes nothing. Every change goes through one lock; readers get a copy of their own.
/// A damaged file is set aside as <c>.damaged</c> and the dex starts again rather than refusing every merge.
/// </summary>
public sealed class NationalDexStore(string root)
{
    public const string Folder = "national-dex";
    public const string FileName = "national-dex.json";

    private readonly Lock _gate = new();
    private NationalDexBook? _book;

    public string Root { get; } = root;

    public string FilePath => Path.Combine(Root, FileName);

    /// <summary>Raised (on the writer's thread) after a change was written.</summary>
    public event Action? Changed;

    /// <summary>A copy of the book as it is now.</summary>
    public NationalDexBook Read()
    {
        lock (_gate) return Clone(Load());
    }

    /// <summary>Changes the book under the lock; written only when <paramref name="change"/> says something changed.</summary>
    public bool Update(Func<NationalDexBook, bool> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        bool changed;
        lock (_gate)
        {
            var book = Load();
            // Changed on a copy: a write that fails leaves the book in memory as it is on disk.
            var draft = Clone(book);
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

    /// <summary>Merges one reading of a save (see <see cref="NationalDex.Merge"/>).</summary>
    public bool Merge(NationalDexSource source, SaveDexDigest digest, DateTimeOffset now) =>
        Update(book => NationalDex.Merge(book, source, digest, now));

    /// <summary>Merges several readings in one write.</summary>
    public bool MergeMany(IReadOnlyList<(NationalDexSource Source, SaveDexDigest Digest)> readings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(readings);
        // Two files of one playthrough may carry two names: the last one names it for all, or each
        // reading would rename the game and the book would be written every time.
        var named = readings.Select(reading => reading.Source).GroupBy(source => source.Id, StringComparer.Ordinal)
            .ToDictionary(sources => sources.Key, sources => sources.Last(), StringComparer.Ordinal);
        return readings.Count > 0 && Update(book =>
        {
            var changed = false;
            foreach (var (source, digest) in readings) changed |= NationalDex.Merge(book, named[source.Id], digest, now);
            return changed;
        });
    }

    /// <summary>Takes in another copy (the PKForge folder's, an archive's): the union of both.</summary>
    public bool MergeIn(byte[] incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        var theirs = Parse(incoming) ?? throw new InvalidDataException("This is not a National Pokédex file.");
        return Update(book => NationalDex.Union(book, theirs));
    }

    /// <summary>The stored file's bytes as they are (null when there is none), for the folder mirror.</summary>
    public byte[]? ReadBytes()
    {
        lock (_gate) return File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null;
    }

    /// <summary>A National Pokédex file's content, or null when the bytes are not one.</summary>
    public static NationalDexBook? Parse(byte[] bytes)
    {
        try
        {
            var book = JsonSerializer.Deserialize(bytes, NationalDexJsonContext.Default.NationalDexBook);
            return book is { Games: not null } ? Normalize(book) : null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public static bool IsNationalDex(byte[] bytes) => Parse(bytes) is not null;

    private NationalDexBook Load()
    {
        if (_book is not null) return _book;
        if (!File.Exists(FilePath)) return _book = new NationalDexBook();
        var bytes = File.ReadAllBytes(FilePath);
        if (Parse(bytes) is { } book) return _book = book;
        // Kept aside, never deleted: it can still be looked at or restored by hand.
        try { File.Copy(FilePath, FilePath + ".damaged", overwrite: true); }
        catch (IOException) { }
        return _book = new NationalDexBook();
    }

    /// <summary>Nulls a hand-edited or partial file could carry never reach the merge.</summary>
    private static NationalDexBook Normalize(NationalDexBook book)
    {
        book.Excluded = [.. (book.Excluded ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)];
        book.Games = [.. book.Games.Where(game => game is not null && !string.IsNullOrWhiteSpace(game.Id)).GroupBy(game => game.Id).Select(group => group.First())];
        foreach (var game in book.Games)
        {
            game.Label ??= "";
            game.Trainer ??= "";
            game.Seen ??= [];
            game.Caught ??= [];
            game.Forms ??= [];
        }
        return book;
    }

    private static byte[] Serialize(NationalDexBook book) => JsonSerializer.SerializeToUtf8Bytes(book, NationalDexJsonContext.Default.NationalDexBook);

    private static NationalDexBook Clone(NationalDexBook book) => Parse(Serialize(book)) ?? new NationalDexBook();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(NationalDexBook))]
internal partial class NationalDexJsonContext : JsonSerializerContext
{
}

/// <summary>
/// The National Pokédex as <c>Pokedex/national-dex.json</c> in the PKForge folder. What comes in
/// is merged as a union (it only grows on every side), so a conflict never needs a copy, and a
/// deletion in the folder takes nothing away here: the next sync writes the file back.
/// </summary>
public sealed class NationalDexMirrorSource(NationalDexStore store) : IMirrorSource
{
    public const string FolderPath = "Pokedex/national-dex.json";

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
            if (!NationalDexStore.IsNationalDex(file.Bytes)) { leftAlone.Add((file.Path, "not a National Pokédex file PKForge can read")); continue; }
            try { store.MergeIn(file.Bytes); }
            catch (IOException) { leftAlone.Add((file.Path, "the National Pokédex here could not be written")); }
        }
        return ValueTask.FromResult(new MirrorApplied(leftAlone, 0));
    }

    public ValueTask<byte[]?> MergeConflictAsync(string path, byte[] theirs, CancellationToken cancellationToken)
    {
        if (!NationalDexStore.IsNationalDex(theirs)) return ValueTask.FromResult<byte[]?>(null);
        store.MergeIn(theirs);
        return ValueTask.FromResult(store.ReadBytes());
    }
}
