using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class NoPickerTests
{
    /// <summary>What Android answers names a type and an intent: the player reads PKForge's sentence, as a refusal.</summary>
    [Fact]
    public void AMissingFilePickerSaysWhatToTurnOn()
    {
        var error = new NoPickerException(new InvalidOperationException("No Activity found to handle Intent { act=android.intent.action.OPEN_DOCUMENT_TREE }"));
        var said = ErrorText.Plain(error);
        Assert.Equal("PKForge can't open a file picker on this device. Turn the Files app on in Android's settings.", said);
        Assert.Equal(NoticeTone.Problem, StatusNotice.ToneOf(said));
    }
}
