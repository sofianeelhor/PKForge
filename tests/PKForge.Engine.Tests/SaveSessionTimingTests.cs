using PKForge.Domain;
using PKForge.Engine;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>An edit is written off the UI thread: a save may be opened again while that goes on.</summary>
[Collection(nameof(LegalityEraCollection))] // opening a save sets the process-wide Game Boy era
public sealed class SaveSessionTimingTests
{
    [Fact]
    public async Task ASaveWrittenWhileItIsOpenedAgainKeepsTheEdit()
    {
        var file = new SlowFile { Bytes = Corpus() };
        var service = new SaveSessionService(file, new SaveEngine());
        var document = new PickedDocument("content://save", "PKM Sun");
        await service.OpenAsync(document);

        // The file is read again just before the edit reaches it.
        file.Hold = new TaskCompletionSource();
        var opening = service.OpenAsync(document).AsTask();
        await file.Reading.Task;
        service.CurrentSession!.ApplyEdit(-1, 0, new EntityEdit(Nickname: "KEPT"));
        file.Bytes = service.CurrentSession.Serialize().ToArray();
        service.MarkWritten(document.DocumentId, file.Bytes);
        file.Hold.SetResult();
        await opening;

        Assert.Equal("KEPT", service.CurrentSession!.ReadEntity(-1, 0).Nickname);
        Assert.True(service.Current!.Snapshot.OriginalBytes.Span.SequenceEqual(file.Bytes));
    }

    [Fact]
    public async Task ASaveWrittenWhileAnotherIsOpenedDoesNotHoldItBack()
    {
        var file = new SlowFile { Bytes = Corpus() };
        var service = new SaveSessionService(file, new SaveEngine());
        await service.OpenAsync(new PickedDocument("content://save", "PKM Sun"));

        file.Hold = new TaskCompletionSource();
        var opening = service.OpenAsync(new PickedDocument("content://other", "PKM Sun")).AsTask();
        await file.Reading.Task;
        service.MarkWritten("content://save", file.Bytes);
        file.Hold.SetResult();
        await opening;

        Assert.Equal("content://other", service.Current!.Document.DocumentId);
        Assert.Equal(2, file.Reads);
    }

    private static byte[] Corpus()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "PKForge.sln"))) folder = folder.Parent;
        return File.ReadAllBytes(Path.Combine(folder!.FullName, "external", "PKHeX", "Tests", "PKHeX.Core.Tests", "TestData", "SM Project 802.main"));
    }

    /// <summary>A file whose bytes are taken at once and handed over later.</summary>
    private sealed class SlowFile : ISaveFileAccess
    {
        public byte[] Bytes = [];
        public TaskCompletionSource? Hold;
        public readonly TaskCompletionSource Reading = new();
        public int Reads;

        public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(string documentId, CancellationToken cancellationToken = default)
        {
            Reads++;
            var bytes = Bytes.ToArray();
            if (Hold is { } hold)
            {
                Reading.TrySetResult();
                await hold.Task;
            }
            return bytes;
        }

        public ValueTask WriteAtomicallyAsync(string documentId, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
