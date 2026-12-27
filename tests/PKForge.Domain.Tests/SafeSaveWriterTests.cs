using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class SafeSaveWriterTests
{
    private static SaveSnapshot Snapshot(byte[] original) => new(
        "PKM Test",
        9,
        original,
        [],
        "test.sav");

    [Fact]
    public async Task InvalidCandidateDoesNotCreateBackupOrWrite()
    {
        var engine = new FakeSaveEngine(valid: false);
        var backup = new FakeBackupService();
        var access = new FakeFileAccess(1, 2, 3);
        var writer = new SafeSaveWriter(engine, backup, access);

        await Assert.ThrowsAsync<InvalidDataException>(() => writer.WriteAsync("content://save", Snapshot(new byte[] { 1, 2, 3 }), new byte[] { 4, 5, 6 }).AsTask());

        Assert.Equal(0, backup.Calls);
        Assert.Equal(0, access.Writes);
    }

    [Fact]
    public async Task ValidCandidateBacksUpBeforeSingleWrite()
    {
        var engine = new FakeSaveEngine(valid: true);
        var backup = new FakeBackupService();
        var access = new FakeFileAccess(1, 2, 3);
        var writer = new SafeSaveWriter(engine, backup, access);

        var receipt = await writer.WriteAsync("content://save", Snapshot(new byte[] { 1, 2, 3 }), new byte[] { 4, 5, 6 });

        Assert.Equal(1, backup.Calls);
        Assert.Equal(1, access.Writes);
        Assert.Equal(backup.CreatedOrder, access.WriteOrder - 1);
        Assert.Equal("backup-1", receipt.BackupId);
    }

    [Fact]
    public async Task EveryWriteIsLoggedAndOnlyARealWriteIs()
    {
        var root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var log = new SaveWriteLog(Path.Combine(root, "save-writes.json"));
            var writer = new SafeSaveWriter(new FakeSaveEngine(valid: true), new FakeBackupService(), new FakeFileAccess(1, 2, 3), written: log);

            await writer.WriteAsync("content://same", Snapshot([1, 2, 3]), new byte[] { 1, 2, 3 });
            Assert.False(log.HasWritten("content://same")); // nothing changed, nothing written

            var refused = new SafeSaveWriter(new FakeSaveEngine(valid: false), new FakeBackupService(), new FakeFileAccess(), written: log);
            await Assert.ThrowsAsync<InvalidDataException>(() => refused.WriteAsync("content://bad", Snapshot([1]), new byte[] { 2 }).AsTask());
            Assert.False(log.HasWritten("content://bad"));

            await writer.WriteAsync("content://save", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 });
            Assert.True(log.HasWritten("content://save"));
            Assert.True(new SaveWriteLog(log.FilePath).HasWritten("content://save")); // kept on disk
            Assert.False(new SaveWriteLog(log.FilePath).HasWritten("content://other"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_damaged_write_log_takes_every_file_as_written_and_stays_so()
    {
        var root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "save-writes.json");
            File.WriteAllText(path, "{ broken");
            var log = new SaveWriteLog(path);
            Assert.True(log.HasWritten("content://never"));
            log.Record("content://save");
            Assert.True(new SaveWriteLog(path).HasWritten("content://never"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task UnchangedCandidateCreatesNoBackupAndWritesNothing()
    {
        var engine = new FakeSaveEngine(valid: true);
        var backup = new FakeBackupService();
        var access = new FakeFileAccess(1, 2, 3);
        var writer = new SafeSaveWriter(engine, backup, access);

        var receipt = await writer.WriteAsync("content://save", Snapshot(new byte[] { 1, 2, 3 }), new byte[] { 1, 2, 3 });

        Assert.False(receipt.Changed);
        Assert.Equal(string.Empty, receipt.BackupId);
        Assert.Equal(0, backup.Calls);
        Assert.Equal(0, access.Writes);
    }

    [Fact]
    public async Task ChangeDescriptionFlowsIntoTheBackup()
    {
        var engine = new FakeSaveEngine(valid: true);
        var backup = new FakeBackupService();
        var writer = new SafeSaveWriter(engine, backup, new FakeFileAccess(1, 2, 3));

        await writer.WriteAsync("content://save", Snapshot(new byte[] { 1, 2, 3 }), new byte[] { 4, 5, 6 },
            "Edit Garchomp (Box 3, Slot 12)");

        Assert.Equal("Edit Garchomp (Box 3, Slot 12)", backup.LastDescription);
    }

    // ── The game wrote the file since it was read ───────────────────────────

    [Fact]
    public async Task AFileTheGameWroteMeanwhileIsLeftAlone()
    {
        var (writer, access, backup) = Writing(1, 2, 3);
        access.Held = [9, 9, 9];

        var refusal = await Assert.ThrowsAsync<SaveChangedOutsideException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 }).AsTask());

        Assert.Equal("The game saved in the meantime. Try again.", ErrorText.Plain(refusal));
        Assert.Equal([9, 9, 9], access.Held);
        Assert.Equal((0, 0), (access.Writes, backup.Calls));
    }

    [Fact]
    public async Task TwoEditsInARowEachStartFromWhatTheOneBeforeWrote()
    {
        var (writer, access, _) = Writing(1, 2, 3);
        await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 });
        await writer.WriteAsync("doc", Snapshot([4, 5, 6]), new byte[] { 7, 8, 9 });
        Assert.Equal([7, 8, 9], access.Held);

        access.Held = [1, 1, 1];
        await Assert.ThrowsAsync<SaveChangedOutsideException>(() => writer.WriteAsync("doc", Snapshot([7, 8, 9]), new byte[] { 2, 2, 2 }).AsTask());
        Assert.Equal([1, 1, 1], access.Held);
    }

    [Fact]
    public async Task GoingBackKeepsWhatTheFileHeldNotWhatWasRead()
    {
        var (writer, access, backup) = Writing(1, 2, 3);
        access.Held = [9, 9, 9];

        var receipt = await writer.WriteScopedAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 }, WriteScope.Everything);

        Assert.True(receipt.Changed);
        Assert.Equal([9, 9, 9], backup.LastBytes);
        Assert.Equal([4, 5, 6], access.Held);
    }

    [Fact]
    public async Task GoingBackToWhatWasReadStillWritesWhenTheFileMovedOn()
    {
        var (writer, access, _) = Writing(1, 2, 3);
        access.Held = [9, 9, 9];
        Assert.True((await writer.WriteScopedAsync("doc", Snapshot([1, 2, 3]), new byte[] { 1, 2, 3 }, WriteScope.Everything)).Changed);
        Assert.Equal([1, 2, 3], access.Held);
        // And nothing is written when the file is there already.
        Assert.False((await writer.WriteScopedAsync("doc", Snapshot([9, 9, 9]), new byte[] { 1, 2, 3 }, WriteScope.Everything)).Changed);
        Assert.Equal(1, access.Writes);
    }

    // ── A write that was cut ────────────────────────────────────────────────

    [Fact]
    public async Task AWriteThatIsCutIsPutBackAtOnce()
    {
        var (writer, access, backup) = Writing(1, 2, 3, 4);
        access.Cuts = 1;

        var error = await Assert.ThrowsAsync<IOException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 }).AsTask());

        Assert.Equal([1, 2, 3, 4], access.Held);
        Assert.Equal(ErrorText.Storage, ErrorText.Plain(error));
        Assert.Equal(1, backup.Calls);
    }

    [Fact]
    public async Task AWriteCutWithoutAWordIsSeenAndPutBack()
    {
        var (writer, access, _) = Writing(1, 2, 3, 4);
        access.SilentCuts = 1;
        await Assert.ThrowsAsync<IOException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 }).AsTask());
        Assert.Equal([1, 2, 3, 4], access.Held);
        Assert.Equal(2, access.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatCantBePutBackPointsToItsRestorePoints(bool silent)
    {
        var (writer, access, backup) = Writing(1, 2, 3, 4);
        if (silent) access.SilentCuts = 2;
        else access.Cuts = 2;

        var error = await Assert.ThrowsAsync<SaveWriteInterruptedException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 }).AsTask());

        Assert.Equal("The save file may be damaged. Put it back from Restore points.", ErrorText.Plain(error));
        Assert.Equal(2, access.Writes);
        Assert.Equal([1, 2, 3, 4], backup.LastBytes);
    }

    [Fact]
    public async Task AFileLeftCutTakesNoEditUntilItIsPutBack()
    {
        var (writer, access, backup) = Writing(1, 2, 3, 4);
        access.Cuts = 2;
        await Assert.ThrowsAsync<SaveWriteInterruptedException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 }).AsTask());
        await Assert.ThrowsAsync<SaveChangedOutsideException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 }).AsTask());
        Assert.Equal([1, 2], access.Held);

        Assert.True((await writer.WriteScopedAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 1, 2, 3, 4 }, WriteScope.Everything)).Changed);
        Assert.Equal([1, 2], backup.LastBytes);
        await writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 });
        Assert.Equal([5, 6, 7, 8], access.Held);
    }

    [Fact]
    public async Task AFileThatDoesNotOpenIsNotWrittenASecondTime()
    {
        var (writer, access, _) = Writing(1, 2, 3);
        access.Refuses = true;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 }).AsTask());
        Assert.Equal([1, 2, 3], access.Held);
        Assert.Equal(0, access.Writes);
    }

    [Fact]
    public async Task ACancelOnceTheFileIsOpenDoesNotKeepItFromBeingPutBack()
    {
        var (writer, access, _) = Writing(1, 2, 3, 4);
        using var cancel = new CancellationTokenSource();
        (access.Cuts, access.Opened) = (1, cancel.Cancel);
        await Assert.ThrowsAsync<IOException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3, 4]), new byte[] { 5, 6, 7, 8 }, null, cancel.Token).AsTask());
        Assert.Equal([1, 2, 3, 4], access.Held);
    }

    [Fact]
    public async Task AProviderThatServesTheLastWriteLateDoesNotStopTheNextOnes()
    {
        var (writer, access, backup) = Writing(1, 2, 3);
        access.Served = [1, 2, 3];
        await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 });
        await writer.WriteAsync("doc", Snapshot([4, 5, 6]), new byte[] { 7, 8, 9 });
        await writer.WriteAsync("doc", Snapshot([7, 8, 9]), new byte[] { 3, 2, 1 });
        Assert.Equal([3, 2, 1], access.Held);
        Assert.Equal(3, access.Writes); // no good write was undone
        Assert.Equal([7, 8, 9], backup.LastBytes);

        // Once it serves something else, that is the game's.
        access.Served = [8, 8, 8];
        await Assert.ThrowsAsync<SaveChangedOutsideException>(() => writer.WriteAsync("doc", Snapshot([3, 2, 1]), new byte[] { 5, 5, 5 }).AsTask());
    }

    [Fact]
    public async Task ASaveOpenedWhileItsLastWriteIsServedLateTakesNoChange()
    {
        var (writer, access, backup) = Writing(1, 2, 3);
        access.Served = [1, 2, 3];
        await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 });

        // Opened again from what is served: a change, or finding nothing to change, would forget the write.
        foreach (var candidate in new byte[][] { [1, 2, 9], [1, 2, 3] })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3]), candidate).AsTask());
            Assert.Equal("This save's last change isn't in its folder yet. Try again in a moment.", ErrorText.Plain(refusal));
        }
        Assert.Equal([4, 5, 6], access.Held);
        Assert.Equal((1, 1), (access.Writes, backup.Calls));

        // Once the write shows, the save has to be opened again, and then takes its changes.
        access.Served = null;
        await Assert.ThrowsAsync<SaveChangedOutsideException>(() => writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 1, 2, 9 }).AsTask());
        await writer.WriteAsync("doc", Snapshot([4, 5, 6]), new byte[] { 7, 8, 9 });
        Assert.Equal([7, 8, 9], access.Held);
    }

    [Fact]
    public async Task GoingBackWhileTheLastWriteIsServedLateKeepsThatWriteAndIsWritten()
    {
        var (writer, access, backup) = Writing(1, 2, 3);
        access.Served = [1, 2, 3];
        await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 });

        var receipt = await writer.WriteScopedAsync("doc", Snapshot([1, 2, 3]), new byte[] { 1, 2, 3 }, WriteScope.Everything);

        Assert.True(receipt.Changed);
        Assert.Equal([4, 5, 6], backup.LastBytes);
        Assert.Equal([1, 2, 3], access.Held);
        // The file and what is served are one again: the save takes changes.
        await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 7, 8, 9 });
        Assert.Equal([7, 8, 9], access.Held);
    }

    [Fact]
    public async Task AWriteThatCantBeReadBackIsTakenAtItsWord()
    {
        var said = new List<string>();
        var access = new FakeFileAccess(1, 2, 3) { UnreadableAfter = true };
        var writer = new SafeSaveWriter(new FakeSaveEngine(valid: true), new FakeBackupService(), access, warn: said.Add);
        Assert.True((await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 })).Changed);
        Assert.Equal([4, 5, 6], access.Held);
        Assert.Single(said);
    }

    // ── The layout, judged once for the same bytes ──────────────────────────

    [Fact]
    public async Task TheLayoutIsJudgedAgainOnlyForBytesThatWereNotChecked()
    {
        var engine = new FakeSaveEngine(valid: true);
        var writer = new SafeSaveWriter(engine, new FakeBackupService(), new FakeFileAccess(1, 2, 3));
        writer.WhyWritesAreRefused("doc", Snapshot([1, 2, 3]));
        writer.WhyWritesAreRefused("doc", Snapshot([1, 2, 3]));
        Assert.Equal(1, engine.Judged);
        await writer.WriteAsync("doc", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 });
        writer.WhyWritesAreRefused("doc", Snapshot([4, 5, 6]));
        Assert.Equal(1, engine.Judged);

        // What a restore brings back passed no check: its layout is its own.
        await writer.WriteScopedAsync("doc", Snapshot([4, 5, 6]), new byte[] { 7, 8, 9 }, WriteScope.Everything);
        writer.WhyWritesAreRefused("doc", Snapshot([7, 8, 9]));
        Assert.Equal(2, engine.Judged);
    }

    private static (SafeSaveWriter Writer, FakeFileAccess Access, FakeBackupService Backup) Writing(params byte[] held)
    {
        var (access, backup) = (new FakeFileAccess(held), new FakeBackupService());
        return (new SafeSaveWriter(new FakeSaveEngine(valid: true), backup, access), access, backup);
    }

    private sealed class FakeSaveEngine(bool valid) : ISaveEngine
    {
        public int Judged { get; private set; }
        public LayoutRisk? AssessLayoutRisk(ReadOnlyMemory<byte> bytes) { Judged++; return null; }
        public SaveSnapshot Open(ReadOnlyMemory<byte> bytes, string? displayName = null) => throw new NotImplementedException();
        public ISaveEngineSession OpenSession(ReadOnlyMemory<byte> bytes, string? displayName = null) => throw new NotImplementedException();
        public ReadOnlyMemory<byte> Serialize(SaveSnapshot snapshot) => throw new NotImplementedException();
        public bool Validate(ReadOnlyMemory<byte> bytes) => valid;
        public SaveDescription? TryDescribe(ReadOnlyMemory<byte> bytes, string? displayName = null) => throw new NotImplementedException();
        public BankEntryInfo? TryDescribeEntity(byte[] bytes, string sourceName, string? format = null) => throw new NotImplementedException();
        public ISaveEngineSession? OpenEntitySession(byte[] entityBytes, string? displayName = null, string? format = null) => throw new NotImplementedException();
        public ISaveEngineSession OpenBlankSession(int generation, string? displayName = null) => throw new NotImplementedException();
    }

    private sealed class FakeBackupService : IBackupService
    {
        public int Calls { get; private set; }
        public int CreatedOrder { get; private set; } = -1;
        public string? LastDescription { get; private set; }
        public byte[]? LastBytes { get; private set; }

        public ValueTask<BackupReceipt> CreateAsync(SaveSnapshot source, string? changeDescription = null, string? documentId = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastDescription = changeDescription;
            LastBytes = source.OriginalBytes.ToArray();
            CreatedOrder = Order++;
            return ValueTask.FromResult(new BackupReceipt($"backup-{Calls}", DateTimeOffset.UtcNow, "sha"));
        }

        public ValueTask<IReadOnlyList<BackupInfo>> ListAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(string backupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    [Fact]
    public async Task AWriteTheSavesOwnerWouldUndoIsRefusedBeforeAnythingHappensEvenForARestore()
    {
        var backup = new FakeBackupService();
        var access = new FakeFileAccess(1, 2, 3) { Unsafe = "The game has not finished saving." };
        var writer = new SafeSaveWriter(new FakeSaveEngine(valid: true), backup, access);

        var edit = await Assert.ThrowsAsync<UnsafeSaveWriteException>(() =>
            writer.WriteAsync("content://save", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 }).AsTask());
        await Assert.ThrowsAsync<UnsafeSaveWriteException>(() =>
            writer.WriteScopedAsync("content://save", Snapshot([1, 2, 3]), new byte[] { 4, 5, 6 }, WriteScope.Everything).AsTask());

        Assert.Equal("The game has not finished saving.", edit.Message);
        Assert.False(edit.RequiresConfirmation);
        Assert.Equal(0, backup.Calls);
        Assert.Equal(0, access.Writes);
    }

    /// <summary>A file, and what can go wrong with it.</summary>
    private sealed class FakeFileAccess(params byte[] held) : ISaveFileAccess
    {
        public string? Unsafe { get; init; }
        public ValueTask<string?> WhyWriteIsUnsafeAsync(string documentId, CancellationToken cancellationToken = default) => ValueTask.FromResult(Unsafe);

        public byte[] Held { get; set; } = held;
        public int Writes { get; private set; }
        public int WriteOrder { get; private set; } = -1;
        /// <summary>The next writes that stop halfway, and say so.</summary>
        public int Cuts { get; set; }
        /// <summary>The next writes that stop halfway without a word.</summary>
        public int SilentCuts { get; set; }
        /// <summary>The file does not open for writing.</summary>
        public bool Refuses { get; set; }
        public Action? Opened { get; set; }
        /// <summary>What a slow provider goes on serving.</summary>
        public byte[]? Served { get; set; }
        /// <summary>The file can't be read once it was written.</summary>
        public bool UnreadableAfter { get; set; }

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(string documentId, CancellationToken cancellationToken = default) =>
            UnreadableAfter && Writes > 0 ? throw new IOException("read") : new((Served ?? Held).ToArray());

        public ValueTask WriteAtomicallyAsync(string documentId, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Refuses) throw new UnauthorizedAccessException("open");
            Opened?.Invoke();
            Writes++;
            WriteOrder = Order++;
            var (cut, silent) = (Cuts > 0, SilentCuts > 0);
            Held = cut || silent ? bytes.ToArray()[..(bytes.Length / 2)] : bytes.ToArray();
            if (silent) SilentCuts--;
            if (!cut) return ValueTask.CompletedTask;
            Cuts--;
            throw new SaveWriteInterruptedException("The save could not be written.");
        }
    }

    private static int Order;
}
