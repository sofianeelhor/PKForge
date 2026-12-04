using PKForge.Domain;
using PKForge.Domain.Achievements;
using PKForge.Engine;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// What the achievements read from a Bank Pokémon's stored bytes (ball, egg, fateful encounter,
/// origin, ribbons and marks, Champion ribbon, trainer), and the cache that parses each entry
/// once by (id, info) so a warm evaluation never opens the Bank's files.
/// </summary>
public sealed class AchievementBankFactsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-achbank-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private static PK4 HeartGoldGyarados()
    {
        var pk = new PK4
        {
            Species = (ushort)Species.Gyarados,
            Version = GameVersion.SS,
            Ball = (byte)Ball.Ultra,
            OriginalTrainerName = "Lyra",
            FatefulEncounter = true,
            RibbonChampionSinnoh = true,
            RibbonAbility = true,
            RibbonG3Cool = true,
            RibbonG3CoolSuper = true,
            Language = (int)LanguageID.English,
        };
        pk.RefreshChecksum();
        return pk;
    }

    private static BankEntry Entry(PKM pk, string format, string nickname = "Gyarados") =>
        new(Guid.NewGuid(), 0, 0, new BankEntryInfo(pk.Species, 0, false, nickname, 30, pk.Format, "SoulSilver", format), DateTimeOffset.UnixEpoch);

    [Fact]
    public void The_stored_bytes_give_ball_event_origin_ribbons_and_trainer()
    {
        var pk = HeartGoldGyarados();
        var facts = EntityBytes.AchievementFacts(Entry(pk, "PK4"), pk.Data.ToArray());

        Assert.NotNull(facts);
        Assert.Equal((false, (int)Ball.Ultra, true), (facts.IsEgg, facts.Ball, facts.Fateful));
        Assert.Equal((4, 4, BankMonFacts.SoulSilver), (facts.OriginGeneration, facts.Format, facts.Version));
        Assert.Equal(4, facts.Ribbons);
        Assert.True(facts.ChampionRibbon);
        Assert.Equal("Lyra", facts.Trainer);
    }

    [Fact]
    public void A_Gen_3_contest_ribbon_counts_every_rank_it_holds()
    {
        var pk = new PK3 { Species = (ushort)Species.Milotic, Version = GameVersion.E, Ball = (byte)Ball.Dive, OriginalTrainerName = "MAY",
            RibbonCountG3Beauty = 4, RibbonChampionG3 = true };
        pk.RefreshChecksum();
        var facts = EntityBytes.AchievementFacts(Entry(pk, "PK3", "Milotic"), pk.Data.ToArray())!;

        Assert.Equal((5, true, 3), (facts.Ribbons, facts.ChampionRibbon, facts.OriginGeneration));
    }

    [Fact]
    public void A_virtual_console_Mew_is_of_Generation_I_origin_five_formats_back()
    {
        var pk = new PK7 { Species = (ushort)Species.Mew, Version = GameVersion.RD, Ball = (byte)Ball.Poke, OriginalTrainerName = "RED" };
        pk.RefreshChecksum();
        var facts = EntityBytes.AchievementFacts(Entry(pk, "PK7", "Mew"), pk.Data.ToArray())!;

        Assert.Equal((1, 7), (facts.OriginGeneration, facts.Format));
        Assert.False(facts.ChampionRibbon);
        var bank = AchievementSources.WithBank(AchievementFacts.Empty, [Entry(pk, "PK7", "Mew")], new Dictionary<Guid, BankMonFacts>());
        Assert.False(bank.GenOneMew); // without its byte facts it is not proven
    }

    [Fact]
    public void The_stored_bytes_give_the_held_item_and_the_moves()
    {
        var pk = new PK6 { Species = (ushort)Species.Rayquaza, Version = GameVersion.OR, Ball = (byte)Ball.Poke, OriginalTrainerName = "Brendan",
            HeldItem = AchievementCatalog.RedOrb, Move1 = (ushort)Move.DragonAscent, Move2 = (ushort)Move.ExtremeSpeed };
        pk.RefreshChecksum();
        var facts = EntityBytes.AchievementFacts(Entry(pk, "PK6", "Rayquaza"), pk.Data.ToArray())!;

        Assert.Equal(AchievementCatalog.RedOrb, facts.HeldItem);
        Assert.Equal([AchievementCatalog.DragonAscent, (int)Move.ExtremeSpeed], facts.Moves());
        var bank = AchievementSources.WithBank(AchievementFacts.Empty, [Entry(pk, "PK6", "Rayquaza")], new Dictionary<Guid, BankMonFacts>());
        Assert.Empty(bank.BankMoves); // without its byte facts nothing is proven
    }

    [Fact]
    public void A_Gen_3_held_item_is_left_out_its_numbers_are_the_game_s_own()
    {
        // Item 534 is no Red Orb in Ruby: before Generation 4 the numbers are the game's own.
        var pk = new PK3 { Species = (ushort)Species.Groudon, Version = GameVersion.R, Ball = (byte)Ball.Ultra, OriginalTrainerName = "MAY", HeldItem = 13 };
        pk.RefreshChecksum();
        Assert.Equal(0, EntityBytes.AchievementFacts(Entry(pk, "PK3", "Groudon"), pk.Data.ToArray())!.HeldItem);
    }

    [Fact]
    public void XD_s_Shadow_Lugia_is_of_the_Colosseum_XD_version_and_fateful()
    {
        var pk = new XK3 { Species = (ushort)Species.Lugia, Version = GameVersion.CXD, Ball = (byte)Ball.Master, OriginalTrainerName = "Michael",
            FatefulEncounter = true, ShadowID = 0x3B };
        pk.RefreshChecksum();
        var entry = Entry(pk, "XK3", "Lugia");
        var facts = EntityBytes.AchievementFacts(entry, pk.Data.ToArray())!;
        Assert.Equal((BankMonFacts.ColosseumXD, 3, true), (facts.Version, facts.OriginGeneration, facts.Fateful));
        Assert.True(AchievementSources.WithBank(AchievementFacts.Empty, [entry], new Dictionary<Guid, BankMonFacts> { [entry.Id] = facts }).XdShadowLugia);
    }

    [Fact]
    public void Bytes_that_are_no_Pokemon_give_nothing()
    {
        Assert.Null(EntityBytes.AchievementFacts(Entry(new PK4(), "PK4"), [1, 2, 3]));
    }

    [Fact]
    public void The_cache_parses_each_entry_once_and_again_only_when_its_info_changed()
    {
        var bank = new FileBankService(Path.Combine(_root, "bank"));
        var pk = HeartGoldGyarados();
        var entry = bank.Add(pk.Data.ToArray(), new BankEntryInfo(pk.Species, 0, true, "Gyarados", 30, 4, "SoulSilver", "PK4"));
        var cacheDir = Path.Combine(_root, "cache");

        var first = new BankAchievementCache(cacheDir).Read(bank, bank.GetAll());
        Assert.Equal(BankMonFacts.SoulSilver, first[entry.Id].Version);
        Assert.True(File.Exists(Path.Combine(cacheDir, BankAchievementCache.FileName)));

        // The bytes are gone: a cached entry never needs them, in this run or the next.
        File.Delete(Path.Combine(_root, "bank", entry.Id.ToString("N") + ".bin"));
        Assert.Equal(first[entry.Id], new BankAchievementCache(cacheDir).Read(bank, bank.GetAll())[entry.Id]);

        // Its info changed (an edit): parsed again, and here the bytes cannot be read, so it waits.
        bank.UpdateInfo([(entry.Id, entry.Info with { Nickname = "Red" })]);
        var cache = new BankAchievementCache(cacheDir);
        Assert.Empty(cache.Read(bank, bank.GetAll()));
    }

    [Fact]
    public void Entries_that_left_the_bank_leave_the_cache()
    {
        var bank = new FileBankService(Path.Combine(_root, "bank"));
        var pk = HeartGoldGyarados();
        var kept = bank.Add(pk.Data.ToArray(), new BankEntryInfo(pk.Species, 0, false, "Kept", 30, 4, "SoulSilver", "PK4"));
        var gone = bank.Add(pk.Data.ToArray(), new BankEntryInfo(pk.Species, 0, false, "Gone", 30, 4, "SoulSilver", "PK4"));
        var cache = new BankAchievementCache(Path.Combine(_root, "cache"));
        Assert.Equal(2, cache.Read(bank, bank.GetAll()).Count);

        bank.Remove(gone.Id);
        var facts = cache.Read(bank, bank.GetAll());
        Assert.Equal([kept.Id], facts.Keys);
        Assert.DoesNotContain(gone.Id.ToString(), File.ReadAllText(cache.FilePath));
    }

    [Fact]
    public void A_damaged_cache_is_a_cache_started_again()
    {
        var bank = new FileBankService(Path.Combine(_root, "bank"));
        var pk = HeartGoldGyarados();
        var entry = bank.Add(pk.Data.ToArray(), new BankEntryInfo(pk.Species, 0, false, "Gyarados", 30, 4, "SoulSilver", "PK4"));
        Directory.CreateDirectory(Path.Combine(_root, "cache"));
        File.WriteAllText(Path.Combine(_root, "cache", BankAchievementCache.FileName), "{ broken");

        Assert.True(new BankAchievementCache(Path.Combine(_root, "cache")).Read(bank, bank.GetAll())[entry.Id].ChampionRibbon);
    }

    [Fact]
    public void The_bank_says_it_changed_once_its_lock_is_released()
    {
        var bank = new FileBankService(Path.Combine(_root, "bank"));
        using var heard = new ManualResetEventSlim();
        var seen = -1;
        bank.Changed += () =>
        {
            seen = bank.GetAll().Count; // a listener can read the bank at once
            heard.Set();
        };
        bank.Add([1, 2, 3], new BankEntryInfo(25, 0, false, "Pikachu", 5, 8, "test", "PK8"));

        Assert.True(heard.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, seen);
    }

    [Fact]
    public void The_item_bank_says_it_changed()
    {
        var store = new ItemBankStore(Path.Combine(_root, "items"));
        using var heard = new ManualResetEventSlim();
        store.Changed += heard.Set;
        store.Save(new ItemBank([new(ItemBankKeys.Item(298), "Flame Plate", 1, [])]));
        Assert.True(heard.Wait(TimeSpan.FromSeconds(5)));
    }
}
