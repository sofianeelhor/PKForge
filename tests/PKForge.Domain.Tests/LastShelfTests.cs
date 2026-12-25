using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class LastShelfTests : IDisposable
{
    private const long Install = 1_760_000_000_000;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"pkforge-shelf-{Guid.NewGuid():N}");
    private string FilePath => Path.Combine(_root, "last-shelf.json");

    private static readonly WatchedRoot Ds = new(EmulatorKind.MelonDS, "tree/ds", "DS");
    private static readonly WatchedRoot Gba = new(EmulatorKind.RetroArch, "tree/gba", "GBA");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private IReadOnlyList<ShelvedSave> Load(long install, IReadOnlyList<WatchedRoot> roots) =>
        LastShelf.StillLinked(LastShelf.Read(FilePath, install), roots);

    private static ShelvedSave Kept(WatchedRoot root, string file, int hour = 12) => new(root.TreeId, new DetectedSave(
        $"{root.TreeId}/{file}", file, "Platinum", root.Kind, false, new DateTimeOffset(2026, 9, 1, hour, 0, 0, TimeSpan.Zero), 4, "Lena", "10:20",
        SaveIdentityRules.Guess("Platinum", 4, file, null, file), IsCopy: true, TrainerId: 1234,
        Dex: SaveDexDigest.From([1, 2], [2], [(25, 0)]), Lead: new SpriteLook(25, 0, true, new SpriteTraits(Female: true))));

    [Fact]
    public void AShelfComesBackAsItWasKept()
    {
        ShelvedSave[] kept = [Kept(Ds, "b.sav"), Kept(Gba, "a.srm")];
        LastShelf.Save(FilePath, Install, kept);

        var back = Load(Install, [Gba, Ds]);

        Assert.Equal(kept.Select(k => k.Root), back.Select(k => k.Root));
        Assert.Equal(kept.Select(k => k.Save with { Dex = null }), back.Select(k => k.Save with { Dex = null }));
        Assert.Equal(kept[0].Save.Dex!.Forms, back[0].Save.Dex!.Forms);
    }

    [Fact]
    public void NothingOfAnUnlinkedFolderComesBack()
    {
        LastShelf.Save(FilePath, Install, [Kept(Ds, "a.sav"), Kept(Gba, "b.srm")]);

        Assert.Equal("a.sav", Assert.Single(Load(Install, [Ds])).Save.FileName);
        Assert.Empty(Load(Install, []));
        // The same folder, linked for another emulator since.
        Assert.Empty(Load(Install, [Ds with { Kind = EmulatorKind.DraStic }]));
    }

    [Fact]
    public void AnotherInstallStartsWithoutAShelf()
    {
        LastShelf.Save(FilePath, Install, [Kept(Ds, "a.sav")]);

        Assert.Empty(Load(Install + 1, [Ds]));
        Assert.Empty(Load(0, [Ds]));
    }

    [Fact]
    public void AnInstallThatCannotBeToldKeepsNothing()
    {
        LastShelf.Save(FilePath, 0, [Kept(Ds, "a.sav")]);

        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    [InlineData("{ \"Version\": 1, \"Install\": 1760000000000 }")]
    [InlineData("{ \"Version\": 1, \"Install\": 1760000000000, \"Saves\": [null, { \"Root\": \"tree/ds\" }, { \"Root\": \"tree/ds\", \"Save\": { \"Emulator\": 1 } }] }")]
    [InlineData("{ \"Version\": 0, \"Install\": 1760000000000, \"Saves\": [] }")]
    [InlineData("{ \"Version\": 1, \"Install\": 17600000")]
    public void AFileThatMakesNoSenseShowsNothing(string text)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(FilePath, text);

        Assert.Empty(Load(Install, [Ds, Gba]));
    }

    [Fact]
    public void AShelfKeptWithTheComputedValuesReadsTheSame()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(FilePath, """
            {"Version":1,"Install":1760000000000,"Saves":[{"Root":"tree/ds","Save":{"DocumentId":"tree/ds/a.sav","FileName":"a.sav",
            "GameLabel":"Platinum","Emulator":1,"RequiresExtraCare":false,"LastModified":"2026-09-01T12:00:00+00:00","Generation":4,
            "TrainerName":"Lena","PlayTime":"10:20","Guess":{"Label":"Platinum","Family":0,"Format":0,"SuggestedName":null,"ArtLabel":"Platinum"},
            "RomFileName":null,"FolderHint":null,"Identity":null,"Language":null,"IsCopy":true,"TrainerId":1234,
            "Dex":{"Seen":"Bg==","Caught":"BA==","Forms":[7]},
            "Lead":{"Species":25,"Form":3,"Shiny":true,"Traits":{"Female":true,"FormArgument":2,"Cosplay":true,"Gigantamax":false}},
            "EngineHint":"Platinum","Format":0,"ArtLabel":"Platinum","CustomArtKey":null}}]}
            """);

        var save = Assert.Single(Load(Install, [Ds])).Save;

        Assert.Equal((EmulatorKind.MelonDS, 4, "Lena", "10:20", true, (int?)1234), (save.Emulator, save.Generation, save.TrainerName, save.PlayTime, save.IsCopy, save.TrainerId));
        Assert.Equal(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero), save.LastModified);
        Assert.Equal(new SaveIdentityGuess("Platinum", 0, 0, null, "Platinum"), save.Guess);
        Assert.Equal(("Bg==", "BA=="), (save.Dex!.Seen, save.Dex.Caught));
        Assert.Equal([7], save.Dex.Forms);
        Assert.Equal(new SpriteLook(25, 3, true, new SpriteTraits(Female: true, FormArgument: 2, Cosplay: true)), save.Lead);
        Assert.Null(save.Identity);
    }

    [Fact]
    public void ASaveWithLittleKnownAboutItComesBack()
    {
        ShelvedSave[] kept =
        [
            new(Ds.TreeId, new DetectedSave("tree/ds/a.sav", "a.sav", "Pokémon save", Ds.Kind, false, null)),
            new(Ds.TreeId, new DetectedSave("tree/ds/b.sav", "b.sav", "Pokémon save", Ds.Kind, false, null, Lead: new SpriteLook(25, 0, false, new SpriteTraits(Own: "hack/25")))),
        ];
        LastShelf.Save(FilePath, Install, kept);

        Assert.Equal(kept, Load(Install, [Ds]));
        Assert.DoesNotContain("EngineHint", File.ReadAllText(FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void NoFileShowsNothing() => Assert.Empty(Load(Install, [Ds]));

    [Fact]
    public void AFileKeptTwiceIsShownOnce()
    {
        LastShelf.Save(FilePath, Install, [Kept(Ds, "a.sav", hour: 1), Kept(Ds, "a.sav", hour: 2)]);

        Assert.Equal(1, Assert.Single(Load(Install, [Ds])).Save.LastModified!.Value.Hour);
    }

    [Fact]
    public void TheNewestShelfReplacesTheOneBefore()
    {
        LastShelf.Save(FilePath, Install, [Kept(Ds, "a.sav"), Kept(Ds, "b.sav")]);
        LastShelf.Save(FilePath, Install, [Kept(Ds, "b.sav")]);

        Assert.Equal("b.sav", Assert.Single(Load(Install, [Ds])).Save.FileName);
        Assert.Equal([FilePath], Directory.GetFiles(_root));
    }
}
