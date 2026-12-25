using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class PictureCopiesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pkforge-pictures-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Only_the_copies_of_earlier_versions_go()
    {
        string[] old = ["gameart-emerald.png", "gameart-v4-emerald.png", "gameart-v10-emerald.png", "gamehero-v1-x.png", "gamelogo-v10-let-s-go-eevee.png", "gameart-v10-emerald.png.0f"];
        string[] kept =
        [
            "gameart-v11-emerald.png", "gamehero-v11-x.png", "gamelogo-v11-y.png", "gameart-v11-emerald.png.0f",
            "custom-art-abc-Cartridge-638.png", "custom-art-gameart-v4-Logo-638.png", "gamearts.png", "sprite.png",
        ];
        foreach (var name in old.Concat(kept)) File.WriteAllText(Path.Combine(_folder, name), "");
        var inside = Directory.CreateDirectory(Path.Combine(_folder, "gameart-mine")).FullName;
        File.WriteAllText(Path.Combine(inside, "gameart-v4-emerald.png"), "");

        Assert.True(PictureCopies.Sweep(_folder, ["gameart", "gamehero", "gamelogo"], "v11"));

        Assert.Equal(kept.Order(StringComparer.Ordinal), Directory.GetFiles(_folder).Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(inside, "gameart-v4-emerald.png")));
    }

    [Fact]
    public void A_folder_that_cannot_be_read_is_worth_another_try() =>
        Assert.False(PictureCopies.Sweep(Path.Combine(_folder, "gone"), ["gameart"], "v11"));
}
