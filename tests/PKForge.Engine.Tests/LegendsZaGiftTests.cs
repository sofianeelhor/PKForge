using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Legends: Z-A's Mystery Gifts: which cards a save is offered, and that each one arrives.</summary>
[Collection(nameof(EventDatabaseCollection))]
public sealed class LegendsZaGiftTests
{
    private static readonly EventDatabaseService Service = new();

    private static SaveEngineSession Open(int revision = 1, params string[] switches) => Open(LanguageID.English, revision, switches);

    private static SaveEngineSession Open(LanguageID language, int revision = 1, params string[] switches)
    {
        var save = LegendsZaSave.Blank(language);
        save.Blocks.GetBlock(SaveBlockAccessor9ZA.KSaveRevision).SetValue((ulong)revision);
        LegendsZaSave.Name(save.Blocks.Flags, switches);
        return LegendsZaSave.Open(save.Write().ToArray());
    }

    private static EventGift Card(SaveEngineSession session, int number) => Service.GetGifts(session).Single(g => g.CardId == number);

    private static int Held(SaveEngineSession session, string item)
    {
        var id = Array.IndexOf(GameInfo.Strings.itemlist, item);
        return session.SaveFile.Inventory.Pouches.SelectMany(p => p.Items).Where(i => i.Index == id).Sum(i => i.Count);
    }

    [Fact]
    public void ASaveIsOfferedTheGamesPokemonItemsAndMissions()
    {
        using var session = Open();
        var gifts = Service.GetGifts(session);

        Assert.All(gifts, g => Assert.Equal("WA9", g.Details!.Format));
        Assert.Equal((int)Species.Audino, gifts.Single(g => g.CardId == 101).Species);
        Assert.Equal("Gardevoirite", gifts.Single(g => g.CardId == 1601).Details!.HeldItemName);
        Assert.Equal(["Max Revive", "Full Restore", "Ultra Ball"], gifts.Single(g => g.CardId == 103).Details!.Items.Select(i => i.Name));
        // One card a pattern, each with its own name: they share a number, a title and a species.
        var patterns = gifts.Where(g => g.CardId == 1615).ToList();
        Assert.Equal(16, patterns.Count);
        Assert.Equal(16, patterns.Select(p => p.Title).Distinct().Count());
        Assert.Contains(gifts, g => g is { CardId: 2003, Title: "Project M", Kind: EventGiftKind.Item, Details.Opens: "Mewtwo's mission" });
    }

    [Fact]
    public void FactsComeFromLegendsZaAndNotFromScarlet()
    {
        using var session = Open();
        Assert.Equal("a lovely place", Card(session, 1601).Details!.MetLocation);
        Assert.Equal("Protean", Card(session, 603).Details!.FixedAbility);
    }

    [Theory]
    [InlineData(LanguageID.Japanese)]
    [InlineData(LanguageID.English)]
    [InlineData(LanguageID.French)]
    [InlineData(LanguageID.Italian)]
    [InlineData(LanguageID.German)]
    [InlineData(LanguageID.Spanish)]
    [InlineData(LanguageID.Korean)]
    [InlineData(LanguageID.ChineseS)]
    [InlineData(LanguageID.ChineseT)]
    [InlineData(LanguageID.SpanishL)]
    public void EveryPokemonArrivesLegalAndStaysAfterSaving(LanguageID language)
    {
        using var session = Open(language);
        var gifts = Service.GetGifts(session).Where(g => g.Kind == EventGiftKind.Pokemon).ToList();
        for (var slot = 0; slot < gifts.Count; slot++)
            Assert.True(Service.Receive(session, gifts[slot].Id, 0, slot).Success);

        using var reopened = LegendsZaSave.Open(session.Serialize().ToArray());
        for (var slot = 0; slot < gifts.Count; slot++)
        {
            var arrived = reopened.SaveFile.GetBoxSlotAtIndex(0, slot);
            Assert.Equal((gifts[slot].Species, gifts[slot].Details!.Form), (arrived.Species, arrived.Form));
            // PKHeX reads nine of a card's ten languages, and Greninja's tenth is Latin American Spanish: it doesn't know its own card.
            if (language == LanguageID.SpanishL && gifts[slot].CardId == 603) continue;
            var check = new LegalityAnalysis(arrived);
            Assert.True(check.Valid, $"{gifts[slot].CardId}: {check.Report()}");
        }
    }

    [Fact]
    public void AGiftThatIsNeverShinyIsAlwaysTheCardsOwn()
    {
        var save = LegendsZaSave.Blank(LanguageID.English);
        var card = EncounterEvent.MGDB_G9A.First(g => g.CardID == 101);
        for (var i = 0; i < 20_000; i++)
        {
            var pk = EventDatabaseService.Create(card, save);
            Assert.False(pk.IsShiny);
            Assert.Equal(SeedCorrelationResult.Success, card.TryGetSeed(pk, out _));
        }
    }

    [Theory]
    [InlineData(9031)]
    [InlineData(9032)]
    [InlineData(9033)]
    public void AHomeStarterHasThreePerfectIvsAndTwentyElsewhere(int number)
    {
        using var session = Open();
        Assert.True(Service.Receive(session, Card(session, number).Id, 0, 0).Success);
        var arrived = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        Assert.Equal([20, 20, 20, 31, 31, 31], Enumerable.Range(0, 6).Select(arrived.GetIV).Order());
    }

    [Fact]
    public void AnItemCardFillsTheBag()
    {
        using var session = Open();
        Assert.True(Service.ReceiveItems(session, Card(session, 103).Id).Success);
        using var reopened = LegendsZaSave.Open(session.Serialize().ToArray());
        Assert.Equal((5, 10, 10), (Held(reopened, "Max Revive"), Held(reopened, "Full Restore"), Held(reopened, "Ultra Ball")));
    }

    [Fact]
    public void ProjectMGivesBothMewtwonitesAndTurnsItsSwitchOn()
    {
        using var session = Open(switches: ["flag_other", LegendsZaSave.ProjectM]);
        var outcome = Service.ReceiveItems(session, Card(session, 2003).Id);
        Assert.True(outcome.Success, outcome.Message);

        using var reopened = LegendsZaSave.Open(session.Serialize().ToArray());
        Assert.Equal((1, 1), (Held(reopened, "Mewtwonite X"), Held(reopened, "Mewtwonite Y")));
        var flags = ((SAV9ZA)reopened.SaveFile).Blocks.Flags;
        Assert.Equal((false, true), (flags.GetValue(0), flags.GetValue(1)));

        Assert.False(Service.ReceiveItems(reopened, Card(reopened, 2003).Id).Success); // open already
    }

    [Fact]
    public void AMissionOpensForAPlayerWhoAlreadyHasItsStones()
    {
        using var session = Open(switches: [LegendsZaSave.ProjectM]);
        var id = Card(session, 2003).Id;
        Assert.True(Service.ReceiveItems(session, id).Success);
        ((SAV9ZA)session.SaveFile).Blocks.Flags.SetValue(0, false);

        Assert.True(Service.ReceiveItems(session, id).Success);
        Assert.True(((SAV9ZA)session.SaveFile).Blocks.Flags.GetValue(0));
        Assert.Equal(1, Held(session, "Mewtwonite X"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void AMissionTheSaveDoesNotListChangesNothing(int revision)
    {
        using var session = Open(revision);
        var before = session.Serialize().ToArray();
        // Why it isn't listed can't be read: no cause is given, even less a cure.
        Assert.Equal(new GenerationOutcome(false, "This save doesn't list this mission, so PKForge can't open it."), Service.ReceiveItems(session, Card(session, 2003).Id));
        Assert.Equal(0, Held(session, "Mewtwonite X"));
        Assert.Equal(before.Length, session.Serialize().Length);
        Assert.All(Enumerable.Range(0, 8), i => Assert.Equal(0ul, ((SAV9ZA)session.SaveFile).Blocks.Flags.GetKey(i)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void TheDistortionOpensOnceTheGameHasIt(int revision, bool opens)
    {
        using var session = Open(revision, LegendsZaSave.Distortion);
        Assert.Equal(opens, Service.ReceiveItems(session, Card(session, 2004).Id).Success);
        Assert.Equal(opens, ((SAV9ZA)session.SaveFile).Blocks.Flags.GetValue(0));
    }

    [Fact]
    public void TheDistortionSaysItNeedsTheDlcAsTheSaveCannotTell()
    {
        using var session = Open(switches: LegendsZaSave.Distortion);
        var card = Card(session, 2004);
        Assert.Contains("DLC only", card.Details!.Opens);
        Assert.Contains("needs the Mega Dimension DLC", Service.ReceiveItems(session, card.Id).Message);
    }

    [Fact]
    public void AnotherGamesSaveSeesThemThroughAStandIn()
    {
        using var other = new SaveEngine().OpenBlankSession(5);
        Assert.Contains(Service.StandIns(other, 9), s => Service.GetGifts(s).Any(g => g.Details!.Format == "WA9"));
    }
}
