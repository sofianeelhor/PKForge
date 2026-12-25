using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>A portrait or a pose the network failed is asked for again, without flooding a park that is offline.</summary>
public sealed class ParkRetryTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static DateTime After(int seconds) => Start.AddSeconds(seconds);

    [Fact]
    public void What_never_failed_is_not_asked_again()
    {
        var retry = new ParkRetry();
        retry.Settled("a");
        Assert.False(retry.Due("a", After(3600)));
    }

    [Fact]
    public void What_failed_is_asked_again_a_minute_later()
    {
        var retry = new ParkRetry();
        retry.Failed("a", Start);
        Assert.False(retry.Due("a", After(59)));
        Assert.True(retry.Due("a", After(60)));
    }

    [Fact]
    public void Offline_they_are_asked_one_at_a_time_and_none_is_forgotten()
    {
        var retry = new ParkRetry();
        string[] all = ["a", "b", "c"];
        foreach (var id in all) retry.Failed(id, Start);
        var asked = new List<string>();
        for (var second = 0; second < 3600; second++)
        {
            var turn = all.Where(id => retry.Due(id, After(second))).ToArray();
            Assert.True(turn.Length <= 1);
            foreach (var id in turn) { asked.Add(id); retry.Failed(id, After(second)); }
        }
        Assert.Equal(all, asked.Distinct());
        Assert.InRange(asked.Count, 12, 24);
    }

    [Fact]
    public void Back_online_the_others_follow_at_once()
    {
        var retry = new ParkRetry();
        foreach (var id in new[] { "a", "b" }) retry.Failed(id, Start);
        Assert.True(retry.Due("a", After(60)));
        Assert.False(retry.Due("b", After(61)));
        retry.Failed("b", After(61));
        retry.Settled("a");
        Assert.True(retry.Due("b", After(62)));
        retry.Settled("b");
        Assert.False(retry.Due("a", After(3600)));
        Assert.False(retry.Due("b", After(3600)));
    }
}
