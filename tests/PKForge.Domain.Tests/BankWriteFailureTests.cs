using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>What the Bank page counts on when it says nothing was changed: a write that fails leaves the Bank as it was.</summary>
public sealed class BankWriteFailureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static BankEntryInfo Info(int species, string name) => new(species, 0, false, name, 5, 8, "t", "PK8");

    /// <summary>The failures the page answers with a message; any other would go unsaid.</summary>
    private static void Refused(Action write) =>
        Assert.True(Record.Exception(write) is IOException or UnauthorizedAccessException or InvalidOperationException);

    [Fact]
    public void EveryChangeThePageMakesIsUndoneWhenTheIndexCannotBeWritten()
    {
        var bank = new FileBankService(_root);
        var a = bank.Add([1], Info(25, "Ann"));
        var b = bank.Add([2], Info(26, "Bo"));
        var blocker = Path.Combine(_root, "index.json.tmp");
        Directory.CreateDirectory(blocker);

        Refused(() => bank.Add([3], Info(27, "Cy")));
        Refused(() => bank.Place([(a.Id, b.Box, b.Slot), (b.Id, a.Box, a.Slot)]));
        Refused(() => bank.Remove(a.Id));
        Refused(() => bank.RemoveMany([a.Id, b.Id]));
        Refused(() => bank.Replace(a.Id, [9], Info(26, "Ann")));
        Refused(() => bank.SetBoxLocked(0, true));
        Refused(() => bank.RemapBoxes(BankBoxRemap.Remove(bank.BoxCount, 2)));
        Refused(() => bank.SetBoxGroups([new BankBoxGroup("Team", [0])]));

        void AsBefore(FileBankService seen)
        {
            Assert.Equal([a, b], seen.GetAll());
            Assert.Equal([1], seen.GetData(a.Id));
            Assert.Equal([2], seen.GetData(b.Id));
            Assert.Equal(3, seen.BoxCount);
            Assert.Empty(seen.LockedBoxes);
            Assert.Empty(seen.BoxGroups);
        }
        AsBefore(bank);
        Assert.Equal(2, Directory.GetFiles(_root, "*.bin").Length);
        Directory.Delete(blocker);
        AsBefore(new FileBankService(_root));

        // The storage answers again: the same change goes through.
        Assert.Equal(2, bank.Place([(a.Id, b.Box, b.Slot), (b.Id, a.Box, a.Slot)]));
        Assert.Equal((b.Box, b.Slot), new FileBankService(_root).GetAll().Where(e => e.Id == a.Id).Select(e => (e.Box, e.Slot)).Single());
    }

    [Fact]
    public void ALockedBoxAndAMissingFileAreRefusedInAWayThePageCanSay()
    {
        var bank = new FileBankService(_root);
        var held = bank.Add([1], Info(25, "Ann"));
        bank.SetBoxLocked(held.Box, true);

        Refused(() => bank.Remove(held.Id));
        Refused(() => bank.Place([(held.Id, 1, 0)]));
        Assert.Equal(0, bank.RemoveMany([held.Id]));
        File.Delete(Directory.GetFiles(_root, "*.bin").Single());
        Refused(() => bank.GetData(held.Id));

        Assert.Equal([held], bank.GetAll());
        Assert.Equal(ErrorText.Missing, ErrorText.Plain(Record.Exception(() => bank.GetData(held.Id))));
    }
}
