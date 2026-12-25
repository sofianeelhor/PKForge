using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App.ViewModels;

/// <summary>The restore points of every save: what each one held, and going back to it without opening the save.</summary>
public sealed class RestoreLibrary(
    SavePickerViewModel picker, IBackupService backups, ISaveFileAccess files, ISaveEngine engine, SaveRestorer restorer,
    IBankService bank, ISaveSessionService sessions, BoxBrowserViewModel boxes, IGameDataService data)
{
    public IReadOnlyList<string> SpeciesNames => data.SpeciesNames;

    /// <summary>The file of the save that is open, when one is.</summary>
    public string? Open => sessions.Current?.Document.DocumentId;

    public async Task<IReadOnlyList<RestoreShelfEntry>> ShelfAsync()
    {
        DetectedSave[] saves = [.. picker.Saves, .. picker.HiddenSaves];
        return await Task.Run(async () => RestoreShelf.Build(await backups.ListAsync(), saves));
    }

    /// <summary>Looks for the saves again: one that was damaged is found once it is put back.</summary>
    public async Task FindAgainAsync()
    {
        try { await picker.RescanAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // It is back all the same; the next scan finds it.
            AppLog.Warn("restore", $"The save put back was not looked for: {error.Message}");
        }
    }

    /// <summary>What the save held at a point; null when it cannot be read.</summary>
    public Task<RestoreState?> ThenAsync(DetectedSave? save, BackupInfo point, CancellationToken cancellation) =>
        ReadAsync(() => backups.ReadAsync(point.BackupId, cancellation), save?.EngineHint ?? point.DisplayName, save?.Format ?? SaveFormat.Auto, cancellation);

    /// <summary>What the save holds now.</summary>
    public Task<RestoreState?> NowAsync(DetectedSave save, CancellationToken cancellation) =>
        ReadAsync(() => files.ReadAsync(save.DocumentId, cancellation), save.EngineHint, save.Format, cancellation);

    private Task<RestoreState?> ReadAsync(Func<ValueTask<ReadOnlyMemory<byte>>> read, string? hint, SaveFormat format, CancellationToken cancellation) => Task.Run(async () =>
    {
        try
        {
            var bytes = await read();
            cancellation.ThrowIfCancellationRequested();
            using var session = engine.OpenSession(bytes, hint, format);
            return RestoreState.Read(session);
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException)) // a damaged save can fail in any way
        {
            AppLog.Warn("restore", $"A restore point could not be read: {error.Message}");
            return null;
        }
    }, cancellation);

    public Task KeepAsync(BackupInfo point, bool keep) => backups.SetPinnedAsync(point.BackupId, keep).AsTask();

    public async Task<bool> GoBackAsync(DetectedSave save, BackupInfo point)
    {
        // An edit of the open save still being written would land on top of what is restored.
        if (Open == save.DocumentId) await boxes.SettledAsync();
        var changed = await Task.Run(() => restorer.RestoreAsync(save, point));
        if (changed && Open == save.DocumentId) boxes.RefreshFromCurrentSession();
        return changed;
    }

    /// <summary>Hardcore mode's check: who left the save since this point and would exist twice. Null when it cannot be told.</summary>
    public async Task<RestoreResurrection?> ComingBackAsync(DetectedSave save, BackupInfo point)
    {
        try
        {
            var now = await restorer.ReadAsync(save);
            var bytes = await backups.ReadAsync(point.BackupId);
            var then = await Task.Run(() =>
            {
                using var session = engine.OpenSession(bytes, save.EngineHint, save.Format);
                return session.Snapshot.Slots;
            });
            return RestoreResurrection.Detect(then, now.Slots, [.. bank.GetAll().Select(entry => entry.Info)]);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
