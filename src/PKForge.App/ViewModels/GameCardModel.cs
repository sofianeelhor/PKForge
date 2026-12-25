using System.Security.Cryptography;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.ViewModels;

/// <summary>Everything a game's card shows of one save file, from one reading of it.</summary>
/// <param name="Shapes">The other emulators' files it can be written as; null when it is no cartridge save.</param>
public sealed record GameReading(
    SaveInsight Insight, RestoreState Now, IReadOnlyList<TrainerBadge> Badges, IReadOnlyList<EditionWitness> Witnesses,
    IReadOnlyList<SaveContainer>? Shapes, string Sha256)
{
    /// <summary>What the engine thinks of its layout; unknown until <see cref="Judged"/>.</summary>
    public LayoutRisk? Risk { get; init; }
    public bool Judged { get; init; }
}

/// <summary>
/// What a game's card is made of and what it does: the save read once, its restore points, the other
/// saves of its game, and what the player says of it.
/// </summary>
public sealed class GameCardModel(
    SaveLibraryViewModel library, RestoreLibrary points, SavePickerViewModel picker, ISafeSaveWriter writer,
    ISaveFileAccess files, ISaveEngine engine, ICustomGameArtStore art, IDocumentPicker documents)
{
    private readonly Dictionary<string, (string Hint, SaveFormat Format, GameReading Reading)> _readings = new(StringComparer.Ordinal);

    public SaveLibraryViewModel Library => library;
    public RestoreLibrary Points => points;
    public SavePickerViewModel Picker => picker;

    public Task LoadAsync() => library.LoadAsync(keepStatus: true);

    /// <summary>A save by its file, hidden ones and copies included; null while a scan hasn't found it.</summary>
    public DetectedSave? Find(string documentId) =>
        picker.Saves.FirstOrDefault(save => save.DocumentId == documentId) ?? picker.HiddenSaves.FirstOrDefault(save => save.DocumentId == documentId);

    /// <summary>The playthroughs of a save's game, its own first.</summary>
    public IReadOnlyList<SaveLibraryGroup> OfGame(DetectedSave save) => SaveLibrary.OfGame(library.Entries, save);

    public async Task<RestoreShelfEntry> PointsOfAsync(DetectedSave save) =>
        (await points.ShelfAsync()).FirstOrDefault(entry => entry.Save?.DocumentId == save.DocumentId) ?? new RestoreShelfEntry(save, save.EngineHint, []);

    /// <summary>When the file was last written: the scan's date, or PKForge's own last change when that came after it.</summary>
    public static DateTimeOffset? WrittenAt(DetectedSave save, IReadOnlyList<BackupInfo> points) =>
        points.Where(point => point.DocumentId == save.DocumentId && !SaveLibrary.IsSnapshot(point.ChangeDescription)).Select(point => (DateTimeOffset?)point.CreatedUtc)
            .Append(save.LastModified).Max();

    // ── Reading ─────────────────────────────────────────────────────────────

    /// <summary>What was read of this save before, to show at once.</summary>
    public GameReading? Known(DetectedSave save) =>
        _readings.TryGetValue(save.DocumentId, out var known) && known.Hint == save.EngineHint && known.Format == save.Format ? known.Reading : null;

    /// <summary>
    /// Reads the file and tells <paramref name="soon"/> as soon as it can be shown; judging its layout
    /// takes longer and comes with the answer. Null when it can't be read; that isn't remembered.
    /// </summary>
    public async Task<GameReading?> ReadAsync(DetectedSave save, IReadOnlyList<BackupInfo> made, Action<GameReading> soon, CancellationToken cancellation)
    {
        try
        {
            var bytes = await files.ReadAsync(save.DocumentId, cancellation);
            var sha = Convert.ToHexString(await Task.Run(() => SHA256.HashData(bytes.Span), cancellation));
            if (Known(save) is { Judged: true } known && known.Sha256 == sha) return known;
            var (reading, snapshot) = await Task.Run(() => Read(save, bytes, sha), cancellation);
            cancellation.ThrowIfCancellationRequested();
            Keep(save, reading);
            soon(reading);
            if (WrittenAt(save, made) is { } written && written > (save.LastModified ?? DateTimeOffset.MinValue) + TimeSpan.FromSeconds(5)
                && await Task.Run(() => engine.TryDescribe(bytes.ToArray(), save.FileName), cancellation) is { } described)
                picker.Refresh(save.DocumentId, described, written);
            var risk = await Task.Run(() => writer.LayoutRiskOf(save.DocumentId, snapshot), cancellation);
            Keep(save, reading = reading with { Risk = risk, Judged = true });
            return reading;
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            // Any failure, PKHeX's own on a damaged or exotic save included: the card tells it and stays.
            AppLog.Warn("card", $"Reading {save.FileName} failed: {error.GetType().Name}: {error.Message}");
            return null;
        }
    }

    private void Keep(DetectedSave save, GameReading reading) => _readings[save.DocumentId] = (save.EngineHint, save.Format, reading);

    private (GameReading Reading, SaveSnapshot Snapshot) Read(DetectedSave save, ReadOnlyMemory<byte> bytes, string sha)
    {
        using var session = engine.OpenSession(bytes, save.EngineHint, save.Format);
        // One part a game can't tell must not hide the others.
        static T Try<T>(Func<T> read, T otherwise)
        {
            try { return read(); }
            catch (Exception error) when (error is not OutOfMemoryException) { return otherwise; }
        }
        return (new GameReading(
            SaveLibraryViewModel.InsightOf(session, save), RestoreState.Read(session) with { Slots = [] },
            Try(() => TrainerCardService.Get(session).Badges, []), Try(() => engine.EditionWitnesses(bytes), []),
            save.Generation is >= 1 and <= 5
                ? [.. Try(() => SaveContainerConversion.Options(bytes.Span, save.FileName, save.Generation), []).Where(option => option.Result.Succeeded).Select(option => option.Target)]
                : null, sha), session.Snapshot);
    }

    /// <summary>Whether the save takes changes, as the writer itself decides it.</summary>
    public SaveAccess AccessOf(DetectedSave save, GameReading? reading) =>
        SaveAccess.Of(picker.Identities.Get(save.DocumentId), reading?.Risk, picker.Identities.Get(save.DocumentId)?.AcceptedHackRisk == true);

    // ── What the player says of it ──────────────────────────────────────────

    public SaveIdentity IdentityOf(DetectedSave save) => picker.Identities.Get(save.DocumentId) ?? new SaveIdentity(save.DocumentId);

    public void Tell(DetectedSave save, Func<SaveIdentity, SaveIdentity> said)
    {
        var (before, after) = (IdentityOf(save), said(IdentityOf(save)));
        // The store tells the whole shelf: only when there is something to tell.
        if (after != before) picker.Identities.Set(after);
    }

    /// <summary>What the save itself says it is, before the player's word.</summary>
    public SaveIdentityGuess? GuessOf(DetectedSave save) => (picker.DetectedFor(save.DocumentId) ?? save).Guess;

    public void Allow(DetectedSave save) => writer.ConfirmLayoutRisk(save.DocumentId);
    public void Withdraw(DetectedSave save) => writer.RevokeLayoutRisk(save.DocumentId);

    public Task SetOnShelfAsync(DetectedSave save, bool onShelf) =>
        library.RowOf(save.DocumentId) is { } row ? library.SetOnShelfAsync(row, onShelf) : Task.CompletedTask;

    /// <summary>Forgets what the player said of the save. Where it stands, on Home or aside, is no part of it.</summary>
    public void Forget(DetectedSave save)
    {
        var current = IdentityOf(save);
        Drop(current, CustomGameArt.Kinds);
        writer.RevokeLayoutRisk(save.DocumentId);
        picker.Identities.Set(new SaveIdentity(save.DocumentId, Hidden: current.Hidden, KeepShown: current.KeepShown));
    }

    // ── Its pictures ────────────────────────────────────────────────────────

    public bool IsOwn(DetectedSave save, GameArtKind kind) => art.PathOf(IdentityOf(save).ArtKey, kind) is not null;

    /// <summary>Asks for a picture and makes it ready to be shown; null when none was chosen.</summary>
    /// <exception cref="InvalidDataException">It is no picture PKForge can read.</exception>
    public async Task<(string Name, byte[] Png)?> PickAsync(GameArtKind kind)
    {
        PickedDocument? document;
        try { document = await documents.PickSaveAsync(); }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException and not NoPickerException) { return null; }
        if (document is null) return null;
        byte[]? png = null;
        try
        {
            var bytes = await files.ReadAsync(document.DocumentId);
            png = bytes.Length is > 0 and <= GameArtPaint.MaxInputBytes ? await Task.Run(() => GameArtPaint.Normalize(bytes.ToArray(), kind)) : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Warn("gameart", $"Could not read {document.DisplayName}: {error.Message}");
        }
        return png is null ? throw new InvalidDataException($"{document.DisplayName} is not an image PKForge can read, or is larger than 24 MB.") : (document.DisplayName, png);
    }

    public void Put(DetectedSave save, GameArtKind kind, byte[] png)
    {
        var current = IdentityOf(save);
        var key = current.ArtKey ?? CustomGameArt.NewKey(save.GameLabel, art.HasAny);
        art.Put(key, kind, png);
        // Told even when only the picture changed: the shelf shows it.
        picker.Identities.Set(current with { ArtKey = key });
    }

    /// <summary>The game's own pictures again, for these kinds.</summary>
    public void Restore(DetectedSave save, params IReadOnlyList<GameArtKind> kinds) => picker.Identities.Set(Drop(IdentityOf(save), kinds));

    private SaveIdentity Drop(SaveIdentity current, IReadOnlyList<GameArtKind> kinds)
    {
        if (current.ArtKey is not { } key) return current;
        foreach (var kind in kinds) art.Remove(key, kind);
        // A game with no picture left gives its key back.
        return art.HasAny(key) ? current : current with { ArtKey = null };
    }
}
