using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Folders laid out as Peanuts Native writes them on shared storage (0.1.11 to 0.2.3).</summary>
public sealed class PeanutsSaveLayoutTests : IDisposable
{
    private const string OtherUser = "_user_1a2b3c4d5e6f708192a3b4c5d6e7f809";
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1]);
        }
    }

    private string[] Found(string linked = "") => PeanutsSaveLayout.FindSaves(Path.Combine(_root, linked),
            folder => Directory.EnumerateFileSystemEntries(folder)
                .Select(x => new TreeEntry<string>(Path.GetFileName(x), Directory.Exists(x), x)))
        .Select(x => Path.GetRelativePath(_root, x).Replace('\\', '/'))
        .Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Each_game_and_each_user_is_found_from_the_folder_above()
    {
        Put("Sword/main", "Sword/backup", "Sword/poke_trade", "Sword.lock", "Sword_device/common",
            $"Sword{OtherUser}/main", "Diamond/SaveData.bin", "0100A3D008C5C000/main");

        Assert.Equal(["0100A3D008C5C000/main", "Diamond/SaveData.bin", "Sword/main", $"Sword{OtherUser}/main"], Found());
    }

    [Fact]
    public void Working_copies_and_peanuts_backups_are_not_saves()
    {
        Put("Sword/main", "Sword.work/main", "Sword.new/main", "Sword.re/main", "Sword.restore/main", "Sword.old/main",
            $"Sword{OtherUser}/main", $"Sword{OtherUser}.work/main",
            "save-backups/0100ABF008968000/20261204-120000/main/main");

        Assert.Equal(["Sword/main", $"Sword{OtherUser}/main"], Found());
    }

    [Fact]
    public void A_folder_the_player_named_like_a_working_copy_is_still_a_save()
    {
        Put("Violet.new/main");
        Assert.Equal(["Violet.new/main"], Found());
    }

    /// <summary>Its one folder for every game, since 0.2.1: title ids only.</summary>
    [Fact]
    public void The_saves_folder_of_every_game_is_read()
    {
        const string sword = "0100ABF008968000";
        Put($"{sword}/main", $"{sword}/.dm-old-main", $"{sword}.work/main", $"{sword}.new/main", $"{sword}.lock", $"{sword}_device/common",
            $"{sword}{OtherUser}/main", $".{sword}.copying/main", "0100000011D90000/SaveData.bin");

        Assert.Equal(["0100000011D90000/SaveData.bin", $"{sword}/main", $"{sword}{OtherUser}/main"], Found());
        Assert.Equal("Sword", EmulatorSaveHeuristics.GuessSwitchGameLabel($"primary:Switch saves/{sword}/main"));
        Assert.Equal("Sword", EmulatorSaveHeuristics.GuessSwitchGameLabel($"primary:Switch saves/{sword}{OtherUser}/main"));
        Assert.Equal($"{sword}.lock", PeanutsSaveLayout.LockFile(sword + OtherUser));
    }

    [Fact]
    public void Old_versions_kept_by_a_sync_app_are_not_saves()
    {
        Put("Sword/main", ".stversions/Sword/main", "Sword/.stversions/main");
        Assert.Equal(["Sword/main"], Found());
    }

    [Fact]
    public void A_game_dump_beside_the_saves_is_not_searched()
    {
        Put("Peanuts/Sword/main", "SwordDump/base/exefs/main", "SwordDump/base/romfs/data.bin");
        Assert.Equal(["Peanuts/Sword/main"], Found());
    }

    [Fact]
    public void The_save_folder_linked_by_itself_shows_nothing_because_its_journal_is_out_of_reach()
    {
        Put("Sword/main");
        Assert.Empty(Found("Sword"));
    }

    [Theory]
    [InlineData("Sword.pend1", true)]
    [InlineData("Sword.pend2", true)]
    [InlineData("Sword.restore-set", true)]
    [InlineData("sword.PEND1", true)] // shared storage ignores case
    [InlineData("Sword.lock", false)] // stays after the game
    [InlineData("Sword.work", false)] // brought in line with the save at the next start
    [InlineData("Sword.new", false)] // without its marker, dropped at the next start
    [InlineData("Shield.pend1", false)]
    [InlineData("Sword" + OtherUser + ".pend1", false)]
    public void Only_this_saves_unfinished_journal_holds_a_write_back(string beside, bool pending) =>
        Assert.Equal(pending, PeanutsSaveLayout.HasPendingJournal("Sword", ["Sword", beside]));

    [Fact]
    public void The_first_users_unfinished_journal_holds_every_users_write_back()
    {
        Assert.True(PeanutsSaveLayout.HasPendingJournal("Sword" + OtherUser, ["Sword.restore-set"]));
        Assert.True(PeanutsSaveLayout.HasPendingJournal("Sword" + OtherUser, ["Sword" + OtherUser + ".pend2"]));
        Assert.False(PeanutsSaveLayout.HasPendingJournal("Sword" + OtherUser, ["Shield.pend1"]));
    }

    [Theory]
    [InlineData("Sword", "Sword.lock")]
    [InlineData("Sword" + OtherUser, "Sword.lock")] // the running game locks the first user's folder
    [InlineData("primary:Peanuts/Sword" + OtherUser, "primary:Peanuts/Sword.lock")]
    [InlineData("Sword_user_2", "Sword_user_2.lock")] // a name the player chose
    public void Every_user_is_under_the_first_ones_lock(string saveFolder, string lockFile) =>
        Assert.Equal(lockFile, PeanutsSaveLayout.LockFile(saveFolder));

    [Theory]
    [InlineData("Peanuts/Sword" + OtherUser, "User 1A2B, Peanuts/Sword")]
    [InlineData("Peanuts/Sword", "Peanuts/Sword")]
    [InlineData("Saves/0100ABF008968000", "Saves")]
    [InlineData("Saves/0100ABF008968000" + OtherUser, "User 1A2B, Saves")]
    [InlineData("0100ABF008968000", "0100ABF008968000")]
    [InlineData(null, null)]
    public void Folder_names_read_short(string? folder, string? shown) =>
        Assert.Equal(shown, PeanutsSaveLayout.ShortFolder(folder));

    [Fact]
    public void Peanuts_saves_take_the_careful_path()
    {
        Assert.Equal(14, (int)EmulatorKind.PeanutsNative);
        Assert.True(EmulatorSaveHeuristics.RequiresExtraCare(EmulatorKind.PeanutsNative));
        Assert.Equal("Legends: Arceus", EmulatorSaveHeuristics.GuessSwitchGameLabel("primary:Peanuts/01001F5010DFA000/main"));
    }
}
