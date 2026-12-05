using PKHeX.Core;
using PKForge.Domain;
using PKForge.Engine;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Legends: Z-A (SAV9ZA / PA9, entity context Gen9a) reaches the same save-side features as
/// the other Switch games: its Mystery Gift cards (PKHeX's wa9 database) and the save-free
/// encounter lookup.
/// </summary>
[Collection(nameof(EventDatabaseCollection))]
public sealed class LegendsZaSupportTests
{
    [Fact]
    public void ZaSaveListsItsOwnMysteryGifts()
    {
        var engine = new SaveEngine();
        using var session = engine.OpenBlankSession(GameVersion.ZA);
        var service = new EventDatabaseService();

        var gifts = service.GetGifts(session);

        // Every listed card is one of PKHeX's wa9 cards (duplicates and empty cards are dropped).
        var available = EncounterEvent.MGDB_G9A.Length + EncounterEvent.EGDB_G9A.Length;
        Assert.NotEmpty(gifts);
        Assert.InRange(gifts.Count, 1, available);
        Assert.All(gifts, g => Assert.Equal(9, g.Generation));
        Assert.All(gifts, g => Assert.InRange(g.Id, 0, available - 1));
        Assert.Contains(gifts, g => g.Kind == EventGiftKind.Pokemon);
    }

    [Fact]
    public void ZaGiftIsReceivedAsAPa9AndExportsAsAWa9Card()
    {
        var engine = new SaveEngine();
        using var session = engine.OpenBlankSession(GameVersion.ZA);
        var service = new EventDatabaseService();
        var gift = service.GetGifts(session).First(g => g.Kind == EventGiftKind.Pokemon);

        var outcome = service.Receive(session, gift.Id, 0, 0);

        Assert.True(outcome.Success, outcome.Message);
        var received = ((SaveEngineSession)session).GetEntity(0, 0);
        Assert.IsType<PA9>(received);
        Assert.Equal(gift.Species, received.Species);

        var card = service.ExportCard(session, gift.Id);
        Assert.NotNull(card);
        Assert.EndsWith(".wa9", card.FileName, StringComparison.Ordinal);

        var entity = service.ExportEntity(session, gift.Id);
        Assert.NotNull(entity);
        Assert.Equal(nameof(PA9), entity.Format);
    }

    [Fact]
    public void MuseumReadsTheGameClearSystemFlag()
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(GameVersion.ZA);
        // PKHeX's blank Z-A save leaves the play-time block untyped; a played save stores a double.
        ((SAV9ZA)session.SaveFile).Accessor.GetBlock(SaveBlockAccessor9ZA.KPlayedSeconds).ChangeStoredType(SCTypeCode.Double);
        Assert.False(MuseumService.Read(session).Cleared);

        // A cleared save holds SYS_FLAG_GAME_CLEAR in the hashed system flags. The blank save's
        // table is all zero keys (no free entry), so the first entry is written directly.
        var flags = ((SAV9ZA)session.SaveFile).Blocks.Flags;
        flags.SetKey(0, FnvHash.HashFnv1a_64("SYS_FLAG_GAME_CLEAR"));
        flags.SetValue(0, true);

        Assert.True(MuseumService.Read(session).Cleared);
    }

    [Fact]
    public void StartDateIsOfferedOnlyWhenTheSaveHoldsOne()
    {
        // Z-A leaves its enrollment date at zero (a cleared post-game save has none).
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(GameVersion.ZA);
        Assert.False(TrainerCardService.Get(session).StartDate.Supported);
        Assert.True(TrainerCardService.Get(session).LastSaved.Supported);

        var start = new DateTime(2025, 10, 16, 9, 30, 0);
        ((SAV9ZA)session.SaveFile).StartTime.Timestamp = start;
        var card = TrainerCardService.Get(session);
        Assert.True(card.StartDate.Supported);
        Assert.Equal(start, card.StartDate.Value);
    }

    [Fact]
    public void EncounterLookupIncludesLegendsZa()
    {
        // Pikachu is in Lumiose City's wild areas.
        var listings = new EncounterLookupService().Describe(25, 0);

        var za = Assert.Single(listings, l => l.GameName == GameInfo.GetVersionName(GameVersion.ZA));
        Assert.Equal(9, za.Generation);
        Assert.True(za.Obtainable);
        Assert.NotEmpty(za.Cards);
    }
}
