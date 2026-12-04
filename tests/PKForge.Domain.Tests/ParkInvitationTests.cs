using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Sending one or many Pokémon to the Poképark: each one once, as many as there is room for, the rest counted by reason.</summary>
public sealed class ParkInvitationTests
{
    private sealed record Mon(string Name, string Soul);

    private static ParkInvitation<Mon> Invite(int residents, string[] sent, int most = 30, List<string>? read = null) => ParkInvitations.Invite(
        [.. Enumerable.Range(0, residents).Select(i => new Mon($"R{i}", $"soul:R{i}"))], sent,
        s => s.StartsWith("egg", StringComparison.Ordinal),
        s =>
        {
            read?.Add(s);
            return s.StartsWith("bad", StringComparison.Ordinal) ? null : new Mon(s, "soul:" + s);
        }, m => m.Soul, most);

    [Fact]
    public void Everyone_marked_moves_in_in_order()
    {
        var sent = Invite(2, ["A", "B", "C"]);

        Assert.Equal(["A", "B", "C"], sent.Joined.Select(m => m.Name));
        Assert.Equal("3 Pokémon now live in the Poképark.", ParkInvitations.Arrival(sent, m => m.Name));
        Assert.Null(ParkInvitations.Left(sent));
    }

    [Fact]
    public void One_moves_in_by_name()
    {
        Assert.Equal("Pixel now lives in the Poképark.", ParkInvitations.Arrival(Invite(0, ["Pixel"]), m => m.Name));
    }

    [Fact]
    public void A_pokemon_lives_there_once_even_when_sent_twice()
    {
        var sent = Invite(2, ["R1", "A", "A"]);

        Assert.Equal(["A"], sent.Joined.Select(m => m.Name));
        Assert.Equal(2, sent.AlreadyThere);
        Assert.Equal("2 were already in the Poképark.", ParkInvitations.Left(sent));
    }

    [Fact]
    public void The_park_fills_up_and_the_rest_stay_unread()
    {
        var read = new List<string>();
        var sent = Invite(28, ["A", "egg", "B", "C", "D"], read: read);

        Assert.Equal(["A", "B"], sent.Joined.Select(m => m.Name));
        Assert.Equal((2, 1), (sent.NoRoom, sent.Eggs));
        Assert.Equal(["A", "B"], read);
        Assert.Equal("1 Egg can go once it hatches. The park is full: 2 found no room.", ParkInvitations.Left(sent));
    }

    [Fact]
    public void One_sent_to_a_full_park_is_told_it_lives_there_already()
    {
        Assert.Equal(1, Invite(30, ["R4"]).AlreadyThere);
        var other = Invite(30, ["A"]);
        Assert.Equal(1, other.NoRoom);
        Assert.Null(ParkInvitations.Arrival(other, m => m.Name));
    }

    [Fact]
    public void What_cannot_be_read_is_said()
    {
        var sent = Invite(0, ["bad", "A"]);

        Assert.Single(sent.Joined);
        Assert.Equal("1 could not be read.", ParkInvitations.Left(sent));
    }
}
