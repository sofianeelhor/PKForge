using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class TrainerIdsTests
{
    [Fact]
    public void UpToGen6TheHalvesAreWhatTheGameShows()
    {
        var ids = new TrainerIds(1234, 54321);
        Assert.Equal((1234, 54321, "01234/54321"), (ids.ShownTid, ids.ShownSid, ids.ToString()));
        Assert.Equal(new TrainerIds(65535, 54321), ids.WithShownTid(70000));
        Assert.Equal(new TrainerIds(1234, 7), ids.WithShownSid(7));
    }

    [Fact]
    public void SinceGen7TheShownNumbersAreDecimalDigitsOfTheWhole()
    {
        // 1234 and 567890 make 1234567890, 0x499602D2.
        var ids = new TrainerIds(0x02D2, 0x4996, SixDigits: true);
        Assert.Equal((567890, 1234, "567890/1234"), (ids.ShownTid, ids.ShownSid, ids.ToString()));
        Assert.Equal("000042/0007", new TrainerIds(0, 0, true).WithShownTid(42).WithShownSid(7).ToString());
        Assert.Equal(ids, new TrainerIds(0, 0, true).WithShownSid(1234).WithShownTid(567890));
    }

    [Fact]
    public void TheTwoTogetherNeverPass32Bits()
    {
        var last = new TrainerIds(65535, 65535, true);
        Assert.Equal("967295/4294", last.ToString());
        Assert.Equal((967295, 4294), (last.MaxShownTid, last.MaxShownSid));
        Assert.Equal(last, last.WithShownTid(999999));
        var high = last.WithShownSid(0).WithShownTid(999999);
        Assert.Equal((999999, 4293), (high.ShownTid, high.MaxShownSid));
        Assert.Equal("999999/4293", high.WithShownSid(4294).ToString());
    }
}
