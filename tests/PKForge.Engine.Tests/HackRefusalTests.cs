using PKForge.Domain;
using PKForge.Engine;
using Xunit;

namespace PKForge.Engine.Tests;

public sealed class HackRefusalTests
{
    [Fact]
    public void ThePlayerReadsOneSentenceAndTheLogKeepsTheReason()
    {
        var refusal = HackRefusal.NotYet("Box sorting is not available for Pokémon Unbound yet.");
        Assert.Equal("PKForge can't do this in this ROM hack yet.", ErrorText.Plain(refusal));
        Assert.Equal(NoticeTone.Problem, StatusNotice.ToneOf(refusal.Message));
        Assert.Contains("Box sorting", refusal.ToString());
    }
}
