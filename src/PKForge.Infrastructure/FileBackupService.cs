using System.Security.Cryptography;
using System.Text.Json;
using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>
/// Durable backup store: raw save bytes plus a JSON metadata sidecar per version,
/// under an app-private directory. Each save file keeps its newest <see cref="_maxVersions"/>
/// versions, so a busy save never pushes out another save's restore points. Points the
/// player pinned are kept on top of that allowance and never dropped.
/// </summary>
public sealed class FileBackupService(string rootDirectory, int maxVersions = RestorePoints.Allowance) : IBackupService
{
    private readonly string _root = rootDirectory;
    private readonly int _maxVersions = maxVersions;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private const string Gone = "This restore point is gone.";
    private readonly Lock _gate = new();
    // Each sidecar as it was last read, by file name: there are hundreds of them, and every write lists them all.
    private readonly Dictionary<string, (long Length, DateTime Written, BackupInfo? Info)> _known = new(StringComparer.Ordinal);

    public ValueTask<BackupReceipt> CreateAsync(SaveSnapshot source, string? changeDescription = null, string? documentId = null,
        CancellationToken cancellationToken = default) => CreateAsync(source, changeDescription, documentId, pinned: false, cancellationToken);

    public ValueTask<BackupReceipt> CreatePinnedAsync(SaveSnapshot source, string changeDescription, string documentId, CancellationToken cancellationToken = default) =>
        CreateAsync(source, changeDescription, documentId, pinned: true, cancellationToken);

    private async ValueTask<BackupReceipt> CreateAsync(SaveSnapshot source, string? changeDescription, string? documentId, bool pinned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        Directory.CreateDirectory(_root);

        var createdUtc = DateTimeOffset.UtcNow;
        var id = $"{createdUtc:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        var bytes = source.OriginalBytes.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(bytes));
        var info = new BackupInfo(id, createdUtc, sha, source.DisplayName, source.Format, source.Generation, bytes.LongLength, changeDescription, documentId, pinned);

        // Bytes first, sidecar last: a backup without a sidecar is ignored, never half-trusted.
        await AtomicFile.WriteAsync(BytesPath(id), bytes, cancellationToken).ConfigureAwait(false);
        await AtomicFile.WriteAsync(SidecarPath(id), System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(info, JsonOptions)), cancellationToken).ConfigureAwait(false);

        Prune();
        return new BackupReceipt(id, createdUtc, sha);
    }

    public ValueTask<IReadOnlyList<BackupInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<BackupInfo>>(ReadAll());
    }

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(string backupId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupId);
        if (backupId.Contains('/') || backupId.Contains('\\') || backupId.Contains(".."))
            throw new ArgumentException("Invalid backup id.", nameof(backupId));

        var info = ReadSidecar(SidecarPath(backupId)) ?? throw new InvalidOperationException(Gone);
        // Still listed without its bytes: the PKForge folder tells it apart from one dropped since.
        if (!File.Exists(BytesPath(backupId))) throw new InvalidDataException(Gone);
        var bytes = await File.ReadAllBytesAsync(BytesPath(backupId), cancellationToken).ConfigureAwait(false);
        var sha = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(sha, info.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This restore point is damaged, so it can't be used.");
        return bytes;
    }

    public ValueTask SetPinnedAsync(string backupId, bool pinned, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupId);
        if (backupId.Contains('/') || backupId.Contains('\\') || backupId.Contains(".."))
            throw new ArgumentException("Invalid backup id.", nameof(backupId));
        var info = ReadSidecar(SidecarPath(backupId)) ?? throw new InvalidOperationException(Gone);
        if (info.Pinned == pinned) return ValueTask.CompletedTask;
        // Written beside the sidecar and moved over it: a crash never leaves half a sidecar.
        cancellationToken.ThrowIfCancellationRequested();
        AtomicFile.WriteText(SidecarPath(backupId), JsonSerializer.Serialize(info with { Pinned = pinned }, JsonOptions));
        lock (_gate) _known.Remove(backupId + ".json");
        // Letting a point go puts it back under the allowance.
        if (!pinned) Prune();
        return ValueTask.CompletedTask;
    }

    private List<BackupInfo> ReadAll()
    {
        if (!Directory.Exists(_root)) return [];
        var points = new List<BackupInfo>();
        lock (_gate)
        {
            // The folder is listed every time: an import and the PKForge folder add points from outside.
            var there = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*.json"))
            {
                there.Add(file.Name);
                try
                {
                    var (length, written) = (file.Length, file.LastWriteTimeUtc);
                    if (!_known.TryGetValue(file.Name, out var known) || known.Length != length || known.Written != written)
                        _known[file.Name] = known = (length, written, ParseSidecar(file.FullName));
                    if (known.Info is { } info) points.Add(info);
                }
                catch (IOException) { _known.Remove(file.Name); } // read again next time
            }
            foreach (var gone in _known.Keys.Where(name => !there.Contains(name)).ToList()) _known.Remove(gone);
        }
        return [.. points.OrderByDescending(x => x.CreatedUtc)];
    }

    /// <summary>Drops the oldest points beyond the allowance. One that can't be deleted waits for the next time:
    /// it is never a reason to refuse what the point was made for.</summary>
    private void Prune()
    {
        try
        {
            // Points made before they recorded their file share one allowance.
            foreach (var stale in ReadAll().Where(x => !x.Pinned).GroupBy(x => x.DocumentId).SelectMany(file => file.Skip(_maxVersions)))
            {
                try
                {
                    // Sidecar first: a point without its bytes would still be listed.
                    File.Delete(SidecarPath(stale.BackupId));
                    File.Delete(BytesPath(stale.BackupId));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static BackupInfo? ReadSidecar(string path)
    {
        if (!File.Exists(path)) return null;
        try { return ParseSidecar(path); }
        catch (IOException) { return null; }
    }

    /// <summary>Null when the file is not a restore point's.</summary>
    /// <exception cref="IOException">It could not be read this time.</exception>
    private static BackupInfo? ParseSidecar(string path)
    {
        try
        {
            // A sidecar names its own files: one whose id is not its file name (a path, another
            // point's) would make pruning delete something else, so it is not a restore point.
            var info = JsonSerializer.Deserialize<BackupInfo>(File.ReadAllText(path));
            return info is { BackupId: { } id, Sha256: not null } && id == Path.GetFileNameWithoutExtension(path) ? info : null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private string BytesPath(string id) => Path.Combine(_root, id + ".bin");
    private string SidecarPath(string id) => Path.Combine(_root, id + ".json");
}
