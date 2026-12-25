using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The player opens a Pokémon in the park: it stops for them, and the camera frames it.</summary>
public sealed class ParkAttentionTests
{
    private static ParkLife Life() => new(ParkMap.Park,
        [new("pikachu", "Pikachu", 25, [ParkType.Electric], ParkPersonality.Curious), new("eevee", "Eevee", 133, [ParkType.Normal], ParkPersonality.Curious)], seed: 3)
        { Today = new DateOnly(2026, 10, 15), Phase = ParkDayPhase.Day, Weather = ParkWeather.Sunny };

    private static long Until(ParkLife life, long from, Func<ParkActor, bool> what)
    {
        for (var t = from; t < from + 60 * 60 * 1000L; t += 50)
        {
            life.Advance(t);
            if (what(life["pikachu"]!)) return t;
        }
        throw new Xunit.Sdk.XunitException("It never happened.");
    }

    [Fact]
    public void A_strolling_Pokemon_stops_and_stays_while_the_player_is_with_it()
    {
        var life = Life();
        // On its way to something of its own, it goes on: the next stroll is waited for.
        var t = Until(life, 0, a =>
        {
            if (a.Activity == "Looking at you") return true;
            life.Attend(null);
            if (a.IsWalking) life.Attend("pikachu");
            return false;
        });
        life.Advance(t += 50);
        var (x, y) = (life["pikachu"]!.X, life["pikachu"]!.Y);
        for (var end = t + 5000; t < end; t += 50) life.Advance(t);
        Assert.Equal((x, y), (life["pikachu"]!.X, life["pikachu"]!.Y));
        life.Attend(null);
        Until(life, t, a => a.IsWalking);
    }

    [Fact]
    public void Nobody_there_or_someone_gone_is_no_trouble()
    {
        var life = Life();
        life.Advance(0);
        life.Attend("nobody");
        life.Attend("eevee");
        life.SetResidents([new("pikachu", "Pikachu", 25, [ParkType.Electric], ParkPersonality.Curious)]);
        for (long t = 50; t < 5000; t += 50) life.Advance(t);
        Assert.Null(life["eevee"]);
    }

    [Fact]
    public void Framing_glides_to_the_point_and_the_whole_scale_and_stays()
    {
        var view = new ParkViewport(1008, 1376);
        view.Resize(1920, 1080);
        view.Follow(200, 200);
        view.Frame(500, 850, view.MinScale + 2);
        for (var i = 0; i < 300 && (view.IsMoving || i < 2); i++) view.Step(16);
        Assert.False(view.IsMoving);
        Assert.False(view.Following);
        Assert.Equal(view.MinScale + 2, view.Scale);
        Assert.InRange(view.CenterX, 499, 501);
        Assert.InRange(view.CenterY, 849, 851);
        view.Frame(500, 850, 99);
        for (var i = 0; i < 300 && (view.IsMoving || i < 2); i++) view.Step(16);
        Assert.Equal(view.MaxScale, view.Scale);
    }
}
