using PKForge.Domain;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Any save goes back to any of its restore points without being opened first, and can come back from it.</summary>
public sealed class SaveRestorerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-restore-" + Guid.NewGuid().ToString("N"));
    private readonly SaveEngine _engine = new();
    private readonly MemoryAccess _files = new();
    private readonly FileBackupService _backups;
    private readonly SafeSaveWriter _writer;
    private readonly SaveSessionService _sessions;
    private readonly SaveRestorer _restorer;
    private static readonly DetectedSave Black = Save("content://black"), Other = Save("content://other");

    public SaveRestorerTests()
    {
        _backups = new FileBackupService(_root);
        _writer = new SafeSaveWriter(_engine, _backups, _files);
        _sessions = new SaveSessionService(_files, _engine);
        _restorer = new SaveRestorer(_files, _backups, _writer, _engine, _sessions);
        _files.Files[Black.DocumentId] = File(1);
        _files.Files[Other.DocumentId] = File(7);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task AClosedSaveGoesBackAndComesBackAgain()
    {
        await ChangeAsync(Black, File(1, 25));
        var point = Assert.Single(await _backups.ListAsync());

        Assert.True(await _restorer.RestoreAsync(Black, point));
        Assert.Equal((int[])[1], await SpeciesAsync(Black));
        Assert.Equal((int[])[7], await SpeciesAsync(Other));
        Assert.Null(_sessions.Current);

        // What was undone is a point of its own: the newest.
        var safety = (await _backups.ListAsync())[0];
        Assert.Equal(RestorePointKind.Restore, RestorePoints.KindOf(safety.ChangeDescription));
        Assert.True(await _restorer.RestoreAsync(Black, safety));
        Assert.Equal((int[])[1, 25], await SpeciesAsync(Black));
    }

    [Fact]
    public async Task ASaveThatIsOpenShowsWhatItWentBackTo()
    {
        await ChangeAsync(Black, File(1, 25));
        await _sessions.OpenAsync(new PickedDocument(Black.DocumentId, Black.EngineHint));
        Assert.True(await _restorer.RestoreAsync(Black, (await _backups.ListAsync())[0]));
        Assert.Equal([1], Species(_sessions.Current!.Snapshot));
        Assert.True(_sessions.Current.Snapshot.OriginalBytes.Span.SequenceEqual(_files.Files[Black.DocumentId]));
    }

    [Fact]
    public async Task AnotherSavesPointIsRefusedAndNothingIsWritten()
    {
        await ChangeAsync(Other, File(7, 25));
        var before = _files.Files[Black.DocumentId];
        await Assert.ThrowsAsync<InvalidOperationException>(() => _restorer.RestoreAsync(Black, _backups.ListAsync().AsTask().Result[0]));
        Assert.Same(before, _files.Files[Black.DocumentId]);
        Assert.Single(await _backups.ListAsync());
    }

    [Fact]
    public async Task APointTheSaveAlreadyMatchesWritesNothing()
    {
        await ChangeAsync(Black, File(1, 25));
        var point = (await _backups.ListAsync())[0];
        await _restorer.RestoreAsync(Black, point);
        Assert.False(await _restorer.RestoreAsync(Black, point));
        Assert.Equal(2, (await _backups.ListAsync()).Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public async Task ADamagedSaveGoesBack(int left)
    {
        await ChangeAsync(Black, File(1, 25));
        var point = Assert.Single(await _backups.ListAsync());
        _files.Files[Black.DocumentId] = _files.Files[Black.DocumentId][..left];
        await Assert.ThrowsAnyAsync<Exception>(() => _restorer.ReadAsync(Black));

        // The shelf no longer has it as a save: its point alone tells which file it is.
        var lost = new RestoreShelfEntry(null, "Black", [point]).TargetOf(point)!;
        Assert.True(await _restorer.RestoreAsync(lost, point));
        Assert.Equal((int[])[1], await SpeciesAsync(Black));

        // Even the damaged bytes are kept, as going back keeps everything it takes off.
        Assert.Equal(left, (await _backups.ReadAsync((await _backups.ListAsync())[0].BackupId)).Length);
    }

    [Fact]
    public async Task ADamagedSaveTakesNoPointThatMayBeAnothers()
    {
        await ChangeAsync(Other, File(7, 25));
        var point = Assert.Single(await _backups.ListAsync());
        _files.Files[Black.DocumentId] = [];
        await Assert.ThrowsAnyAsync<Exception>(() => _restorer.RestoreAsync(Black, point));
        await Assert.ThrowsAnyAsync<Exception>(() => _restorer.RestoreAsync(Black, point with { DocumentId = null }));
        Assert.Empty(_files.Files[Black.DocumentId]);
        Assert.Single(await _backups.ListAsync());
    }

    [Fact]
    public async Task GoingBackKeepsWhatTheGameSavedSinceItWasOpened()
    {
        await _sessions.OpenAsync(new PickedDocument(Black.DocumentId, Black.EngineHint));
        await ChangeAsync(Black, File(1, 25));
        var point = Assert.Single(await _backups.ListAsync());
        var played = _files.Files[Black.DocumentId] = File(1, 25, 7);
        // The page's own write, from the bytes it opened.
        await _writer.WriteScopedAsync(Black.DocumentId, _sessions.Current!.Snapshot, await _backups.ReadAsync(point.BackupId), WriteScope.Everything, "Restore");
        Assert.Equal(played, (await _backups.ReadAsync((await _backups.ListAsync())[0].BackupId)).ToArray());
    }

    [Fact]
    public async Task ASaveOpenedAgainAfterTheGameWroteItTakesTheChangeThen()
    {
        var document = new PickedDocument(Black.DocumentId, Black.EngineHint);
        await _sessions.OpenAsync(document);
        var played = _files.Files[Black.DocumentId] = File(1, 25);
        async Task RenameAsync()
        {
            var (current, session) = (_sessions.Current!, _sessions.CurrentSession!);
            session.ApplyEdit(0, 0, new EntityEdit(Nickname: "Lumi"));
            await _writer.WriteScopedAsync(Black.DocumentId, current.Snapshot, session.Serialize(), WriteScope.Only(new SlotRef(0, 0)));
        }

        await Assert.ThrowsAsync<SaveChangedOutsideException>(RenameAsync);
        Assert.Equal(played, _files.Files[Black.DocumentId]);
        Assert.Empty(await _backups.ListAsync());

        await _sessions.OpenAsync(document);
        await RenameAsync();
        Assert.Equal((int[])[1, 25], await SpeciesAsync(Black));
    }

    [Fact]
    public void AStateHoldsTheTeamAndTheNumbersOfItsMoment()
    {
        using var session = _engine.OpenSession(File(1, 25), Black.EngineHint);
        var state = RestoreState.Read(session);
        Assert.Equal(3, state.Pokemon);
        Assert.Equal((12 * 60) + 34, state.PlayMinutes);
        Assert.Equal(4321u, state.Money);
        var lead = Assert.Single(state.Team);
        Assert.Equal((495, "Snivy", 9), (lead.Look.Species, lead.Name, lead.Level));
    }

    private async Task ChangeAsync(DetectedSave save, byte[] to) =>
        await _writer.WriteScopedAsync(save.DocumentId, await _restorer.ReadAsync(save), to, WriteScope.Everything, "A change");

    private async Task<int[]> SpeciesAsync(DetectedSave save) => Species(await _restorer.ReadAsync(save));
    private static int[] Species(SaveSnapshot snapshot) => [.. snapshot.Slots.Where(slot => slot.Box == 0 && slot.Species is > 0).Select(slot => slot.Species!.Value)];

    private static DetectedSave Save(string id) => new(id, "b.sav", "Pokémon Black", EmulatorKind.MelonDS, false, null, 5);

    private static byte[] File(params ushort[] boxed)
    {
        var save = (SAV5BW)BlankSaveFile.Get(GameVersion.B, "ASH", LanguageID.English);
        (save.PlayedHours, save.PlayedMinutes, save.Money) = (12, 34, 4321);
        save.SetPartySlotAtIndex(Mon(save, 495, 9), 0, EntityImportSettings.None);
        for (var i = 0; i < boxed.Length; i++) save.SetBoxSlotAtIndex(Mon(save, boxed[i], 5), 0, i, EntityImportSettings.None);
        return save.Write().ToArray();
    }

    private static PKM Mon(SaveFile save, ushort species, byte level)
    {
        var mon = save.BlankPKM;
        (mon.Species, mon.CurrentLevel, mon.OriginalTrainerName, mon.TID16, mon.Move1) = (species, level, save.OT, save.TID16, 33);
        mon.Nickname = SpeciesName.GetSpeciesNameGeneration(species, (int)LanguageID.English, save.Generation);
        mon.RefreshChecksum();
        return mon;
    }

    private sealed class MemoryAccess : ISaveFileAccess
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(string documentId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ReadOnlyMemory<byte>>(Files[documentId].ToArray());
        public ValueTask WriteAtomicallyAsync(string documentId, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Files[documentId] = bytes.ToArray();
            return ValueTask.CompletedTask;
        }
    }
}
