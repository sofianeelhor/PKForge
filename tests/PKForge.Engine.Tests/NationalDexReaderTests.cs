using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The scan reads a save's dex in its own parse (<see cref="NationalDexReader"/>), an opened save is
/// read through its session (<see cref="SaveDexDigest.Read"/>): both must tell the same story.
/// </summary>
public sealed class NationalDexReaderTests
{
    private static SaveFile Sample(GameVersion version)
    {
        var save = BlankSaveFile.Get(version, "Sof", LanguageID.English);
        save.SetSeen(25, true);
        save.SetSeen(4, true);
        save.SetCaught(4, true);
        var unown = new PK6 { Species = (ushort)Species.Unown, Form = 5, CurrentLevel = 5 };
        save.SetBoxSlotAtIndex(unown, 0, 0);
        return save;
    }

    [Fact]
    public void The_scan_reads_dex_flags_and_held_forms_from_the_save()
    {
        var save = Sample(GameVersion.X);

        var digest = NationalDexReader.FromSave(save)!;

        Assert.Contains(25, digest.SeenSpecies());
        Assert.DoesNotContain(25, digest.CaughtSpecies());
        Assert.Contains(4, digest.CaughtSpecies());
        // A Pokémon in a box counts as caught, with its form, whatever the dex flags say.
        Assert.Contains(201, digest.CaughtSpecies());
        Assert.Contains(SaveDexDigest.FormKey(201, 5), digest.Forms);
    }

    [Fact]
    public void The_scan_and_an_opened_session_read_the_same_dex()
    {
        var save = Sample(GameVersion.X);
        var scanned = NationalDexReader.FromSave(save)!;

        using var session = new SaveEngineSession(save, null);
        var opened = SaveDexDigest.Read(session);

        Assert.Equal(scanned.SeenSpecies(), opened.SeenSpecies());
        Assert.Equal(scanned.CaughtSpecies(), opened.CaughtSpecies());
        Assert.Equal(scanned.Forms, opened.Forms);
    }

    [Fact]
    public void Describing_a_save_carries_its_dex_for_the_scan_cache()
    {
        // A Black save (one the scan's detection is known to take from a blank) holding a Charmander.
        var save = BlankSaveFile.Get(GameVersion.B, "Sof", LanguageID.English);
        save.SetBoxSlotAtIndex(new PK5 { Species = (ushort)Species.Charmander, CurrentLevel = 5 }, 0, 0);
        var bytes = save.Write().ToArray();

        var description = new SaveEngine().TryDescribe(bytes);

        Assert.NotNull(description?.Dex);
        Assert.Contains(4, description!.Dex!.CaughtSpecies());
    }

    [Fact]
    public void The_local_saves_read_the_same_through_the_scan_and_a_session()
    {
        foreach (var file in new[] { "thor/nds/Pokemon - Platinum Version (Europe).sav", "thor/nds/Pokemon - Version Or HeartGold (France).sav" })
        {
            if (Local(file) is not { } bytes) continue;
            var engine = new SaveEngine();
            var scanned = engine.TryDescribe(bytes)?.Dex;
            Assert.NotNull(scanned);
            using var session = engine.OpenSession(bytes);
            var opened = SaveDexDigest.Read(session);
            Assert.Equal(scanned!.SeenSpecies(), opened.SeenSpecies());
            Assert.Equal(scanned.CaughtSpecies(), opened.CaughtSpecies());
        }
    }

    private static byte[]? Local(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", file);
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null; // gitignored: dev-only
    }
}
