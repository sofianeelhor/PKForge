using System.Text;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class PackageFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-package-files-" + Guid.NewGuid().ToString("N"));
    private int _opened;

    public PackageFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Func<Stream> Asset(string text) => () =>
    {
        Interlocked.Increment(ref _opened);
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    };

    [Fact]
    public void AFileIsCopiedOnceForAnInstall()
    {
        var path = new PackageFiles(_root, "1").Get("face.ttf", Asset("letters"));
        Assert.Equal("letters", File.ReadAllText(path));

        // The next launch.
        Assert.Equal(path, new PackageFiles(_root, "1").Get("face.ttf", Asset("other")));
        Assert.Equal("letters", File.ReadAllText(path));
        Assert.Equal(1, _opened);
        Assert.Equal([path], Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void AnotherInstallBringsItsOwnFilesAndClearsTheOldOnes()
    {
        File.WriteAllText(Path.Combine(_root, "face.ttf"), "older");
        Directory.CreateDirectory(Path.Combine(_root, "sounds"));
        File.WriteAllText(Path.Combine(_root, "sounds", "open.flac"), "older");
        File.WriteAllText(Path.Combine(_root, "scan.json"), "not ours");
        var first = new PackageFiles(_root, "1").Get("face.ttf", Asset("one"));

        var second = new PackageFiles(_root, "2", "face.ttf", "sounds", "never-there").Get("face.ttf", Asset("two"));

        Assert.Equal("two", File.ReadAllText(second));
        Assert.False(File.Exists(first));
        Assert.Equal(new[] { Path.Combine(_root, "scan.json"), second }.Order(), Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public void AFileThatIsGoneEmptyOrUnreadableIsCopiedAgain()
    {
        var files = new PackageFiles(_root, "1");
        var path = files.Get("face.ttf", Asset("letters"));

        File.Delete(path);
        Assert.Equal("letters", File.ReadAllText(files.Get("face.ttf", Asset("letters"))));
        File.WriteAllText(path, "");
        Assert.Equal("letters", File.ReadAllText(files.Get("face.ttf", Asset("letters"))));
        File.WriteAllText(path, "torn");
        Assert.Equal("letters", File.ReadAllText(files.Get("face.ttf", Asset("letters"), again: true)));
        // The system emptied the whole cache folder.
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        Assert.Equal("letters", File.ReadAllText(files.Get("face.ttf", Asset("letters"))));
    }

    [Fact]
    public void ACopyThatStopsHalfwayIsNeverTakenForTheFile()
    {
        var files = new PackageFiles(_root, "1");
        Assert.Throws<IOException>(() => files.Get("face.ttf", () => new Torn()));
        Assert.Empty(Directory.GetFiles(_root, "face.ttf", SearchOption.AllDirectories));
        Assert.Equal("letters", File.ReadAllText(files.Get("face.ttf", Asset("letters"))));
    }

    [Fact]
    public void ReadersAtTheSameTimeShareOneCopy()
    {
        var files = new PackageFiles(_root, "1");
        Parallel.For(0, 16, _ => Assert.Equal("letters", File.ReadAllText(files.Get("face.ttf", Asset("letters")))));
        Assert.Equal(1, _opened);
    }

    /// <summary>Gives a few bytes, then the storage is gone.</summary>
    private sealed class Torn : MemoryStream
    {
        private bool _given;

        public override void CopyTo(Stream destination, int bufferSize)
        {
            if (!_given) destination.Write("let"u8);
            _given = true;
            throw new IOException("gone");
        }
    }
}
