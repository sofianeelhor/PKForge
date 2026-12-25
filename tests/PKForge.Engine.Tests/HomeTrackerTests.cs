using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Only HOME's servers issue a transfer tracker, so a HOME gift received in-app never has one: a
/// missing tracker is a warning, not a reason to call the Pokémon illegal.
/// </summary>
public sealed class HomeTrackerTests
{
    [Fact]
    public void AHomeGiftWithoutATrackerIsLegalWithAWarning()
    {
        using var session = new SaveEngineSession(BlankSaveFile.Get(GameVersion.SW, "PKForge", LanguageID.English), null);
        var gift = EncounterEvent.MGDB_G8.First(card => card.CardID == 9011); // shiny Zeraora
        var pk = gift.ConvertToPKM(session.SaveFile);
        Assert.Equal(0ul, ((IHomeTrack)pk).Tracker);

        var la = new LegalityAnalysis(pk);
        Assert.True(la.Valid, la.Report());
        Assert.Contains(la.Results, check => check.Judgement == Severity.Fishy);
    }
}
