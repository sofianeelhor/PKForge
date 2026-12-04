using PKForge.Domain;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Balls in the hacks built on pokeemerald-expansion (Soul Gold, Quetzal, Lazarus, Seaglass…):
/// they store 1 for a Poké Ball and 4 for a Master Ball, the reverse of the app's numbering, so
/// every Poké Ball was shown as a Master Ball. On real saves (gitignored; skipped when absent).
/// </summary>
public sealed class ExpansionBallTests
{
    private static byte[]? Sample(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        var path = directory is null ? null : Path.Combine(directory.FullName, ".local-testdata", relative);
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static readonly int Poke = (int)PKHeX.Core.Ball.Poke;

    [Theory]
    [InlineData("romhacks/soulgold.sav")]
    [InlineData("boxes-empty/soulgold-1.2.srm")]
    [InlineData("romhacks/lazarus.sav")]
    [InlineData("romhacks/emerald-seaglass.sav")]
    [InlineData("romhacks/emerald-enhanced.sav")]
    [InlineData("romhacks/heart-and-soul.sav")]
    [InlineData("romhacks/quetzal-9.1.sav")]
    public void PokeBallsAreShownAndWrittenAsPokeBalls(string file)
    {
        if (Sample(file) is not { } bytes) return;
        using var session = new SaveEngine().OpenSession(bytes, "test");
        var filled = session.Snapshot.Slots.Where(slot => slot.Species > 0).ToList();
        var balls = filled.Select(slot => session.ReadEntity(slot.Box, slot.Slot).Ball).ToList();
        // None of these early saves ever held a Master Ball.
        Assert.Equal(Poke, balls.GroupBy(ball => ball).MaxBy(group => group.Count())!.Key);

        var target = filled.First(slot => session.ReadEntity(slot.Box, slot.Slot).Ball == Poke);
        session.ApplyEdit(target.Box, target.Slot, new EntityEdit(Ball: Poke)); // what it already has
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));
        Assert.Throws<InvalidOperationException>(() => session.ApplyEdit(target.Box, target.Slot, new EntityEdit(Ball: (int)PKHeX.Core.Ball.LAFeather)));
        Assert.True(session.Serialize().Span.SequenceEqual(bytes));

        session.ApplyEdit(target.Box, target.Slot, new EntityEdit(Ball: (int)PKHeX.Core.Ball.Dusk));
        using var reopened = new SaveEngine().OpenSession(session.Serialize(), "test");
        Assert.Equal((int)PKHeX.Core.Ball.Dusk, reopened.ReadEntity(target.Box, target.Slot).Ball);
    }

    [Fact]
    public void EveryBallSurvivesTheRoundTrip()
    {
        for (var ball = 1; ball <= (int)PKHeX.Core.Ball.Beast; ball++)
            Assert.Equal(ball, ExpansionBalls.ToNational(ExpansionBalls.FromNational(ball, "test")));
        Assert.Equal((1, 4), (ExpansionBalls.FromNational(Poke, "test"), ExpansionBalls.FromNational((int)PKHeX.Core.Ball.Master, "test")));
    }
}
