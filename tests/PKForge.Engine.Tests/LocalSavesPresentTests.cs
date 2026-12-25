using System.Text.RegularExpressions;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The tests on real saves pass when the file isn't there, as on GitHub. Before a release, run them with
/// PKFORGE_REQUIRE_LOCAL_SAVES=1: this one then fails and names every save that is missing.
/// </summary>
public sealed partial class LocalSavesPresentTests
{
    [GeneratedRegex("\"((?:thor|issues|romhacks|reports|boxes-empty)/[^\"{}]+\\.(?:sav|srm|gci|dsv|bin|raw))\"")]
    private static partial Regex SavePath();

    [Fact]
    public void EverySaveTheTestsReadIsThere()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_REQUIRE_LOCAL_SAVES") != "1") return;
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var data = Path.Combine(directory.FullName, ".local-testdata");
        Assert.True(Directory.Exists(data), $"No saves at all: {data} doesn't exist.");
        var named = Directory.EnumerateFiles(Path.Combine(directory.FullName, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(file => SavePath().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value))
            .Concat(DetectionMatrixTests.Matrix.Select(row => (string)row[0]))
            .Concat(DetectionMatrixTests.BatchMatrix.Select(row => (string)row[0]))
            .Distinct().Order().ToList();
        Assert.NotEmpty(named);
        var missing = named.FindAll(file => !File.Exists(Path.Combine(data, file)));
        Assert.True(missing.Count == 0, $"Missing: {string.Join(", ", missing)}");
    }
}
