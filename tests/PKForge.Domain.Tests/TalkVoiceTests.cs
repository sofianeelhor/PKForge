using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class TalkVoiceTests
{
    private static List<(long At, TalkBeat Beat)> Say(string text, TalkVoice? voice = null)
    {
        var talk = new Talk(text, voice ?? TalkVoice.Narrator);
        var heard = new List<(long, TalkBeat)>();
        for (long now = 0; now < talk.LengthMs + 400; now += 8)
            if (talk.At(talk.Written(now), now) is { } beat) heard.Add((now, beat));
        return heard;
    }

    [Fact]
    public void AVoiceLastsAsLongAsItsLine()
    {
        var little = Say("Hello there");
        var lot = Say("Hello there and welcome to the place where all of them sleep");
        Assert.True(lot.Count > little.Count * 4);
        Assert.InRange(lot[^1].At, 54 * Talk.LetterMs, 61 * Talk.LetterMs);
    }

    [Fact]
    public void TheSameLineIsAlwaysSaidTheSame() => Assert.Equal(Say("It is happy to see you."), Say("It is happy to see you."));

    [Fact]
    public void AnotherLineHasAnotherTune() =>
        Assert.NotEqual(Say("It is happy to see you.").Select(x => x.Beat), Say("Go on, look under it.").Select(x => x.Beat));

    [Fact]
    public void TheBiggerTheDeeper()
    {
        var (joltik, absol, wailord) = (TalkVoice.Of(595, .1), TalkVoice.Of(359, 1.2), TalkVoice.Of(321, 14.5));
        Assert.True(joltik.Height > absol.Height && absol.Height > wailord.Height);
        Assert.True(Say("Hello there", joltik)[0].Beat.Rate > Say("Hello there", wailord)[0].Beat.Rate);
    }

    [Fact]
    public void EveryVoiceStaysWhatThePlayerCanPlay()
    {
        foreach (var metres in new double?[] { null, 0, .1, 1, 20, 100 })
            foreach (var mood in new[] { "Joyous", "Sad", "Normal" })
                foreach (var (_, beat) in Say("Is it you? I waited, you know! Oui, où ça… 3.5 m", TalkVoice.Of(25, metres, mood)))
                    Assert.True(beat is { Rate: >= .5f and <= 2f, Volume: > 0 and <= 1 });
    }

    [Fact]
    public void ItTakesABreathAfterASentence()
    {
        var heard = Say("It is here. It is home.");
        Assert.True(heard.Zip(heard.Skip(1)).Max(pair => pair.Second.At - pair.First.At) >= 170);
    }

    [Fact]
    public void ANumberIsNotTwoSentences()
    {
        var heard = Say("It is 3.5 metres tall");
        Assert.True(heard.Zip(heard.Skip(1)).Max(pair => pair.Second.At - pair.First.At) < 150);
    }

    [Fact]
    public void AQuestionGoesUpAtItsEnd() =>
        Assert.True(Say("Is that a banana?")[^1].Beat.Rate > Say("It is that banana.")[^1].Beat.Rate);

    [Theory]
    [InlineData(.1)]
    [InlineData(20)]
    public void EvenTheSmallestAndTheBiggestHaveRoomToSing(double metres)
    {
        Assert.True(Say("Is that a banana?", TalkVoice.Of(1, metres))[^1].Beat.Rate > Say("It is that banana.", TalkVoice.Of(1, metres))[^1].Beat.Rate);
        Assert.NotEqual(TalkVoice.Of(1, metres, "Joyous"), TalkVoice.Of(1, metres, "Normal"));
    }

    [Fact]
    public void EveryMoodOfTheParkIsHeard()
    {
        foreach (var mood in new[] { "Happy", "Joyous", "Sigh", "Angry", "Worried", "Surprised", "Teary-Eyed" })
            Assert.NotEqual(TalkVoice.Of(1, 1), TalkVoice.Of(1, 1, mood));
    }

    [Theory]
    [InlineData("Mr. Mime sniffs your shoes.")]
    [InlineData("Look, Mime Jr. sniffs your shoes")]
    public void TheDotOfANameIsNoBreath(string line)
    {
        var talk = new Talk(line, TalkVoice.Narrator);
        var dot = line.IndexOf("r.") + 1;
        long When(int letters) { long at = 0; while (talk.Written(at) < letters) at++; return at; }
        Assert.Equal(Talk.LetterMs, When(dot + 2) - When(dot + 1));
    }

    [Fact]
    public void AShortSentenceIsSaidToo()
    {
        var line = "It touches its nose to yours. Static. You both jump.";
        var talk = new Talk(line, TalkVoice.Narrator);
        var letters = new List<int>();
        for (long now = 0; now < talk.LengthMs + 100; now += 16)
            if (talk.At(talk.Written(now), now) is not null) letters.Add(talk.Written(now) - 1);
        Assert.Contains(letters, at => at >= line.IndexOf("Static") && at < line.IndexOf(" You"));
    }

    [Fact]
    public void TheWholeLineIsWrittenInTheEnd()
    {
        var talk = new Talk("Oh. Is it you, there?", TalkVoice.Narrator);
        Assert.Equal(0, talk.Written(0));
        Assert.Equal(talk.Text.Length - 1, talk.Written(talk.LengthMs - 1));
        Assert.Equal(talk.Text.Length, talk.Written(talk.LengthMs));
        Assert.Equal(0, new Talk("", TalkVoice.Narrator).Written(1000));
    }

    [Fact]
    public void ALineShownWholeAtOnceIsNotSaid()
    {
        var talk = new Talk("A whole line at once, nobody says it.", TalkVoice.Narrator);
        Assert.Null(talk.At(37, 1000));
        Assert.Null(talk.At(37, 5000));
    }

    [Fact]
    public void BeatsDoNotPileUp()
    {
        foreach (var metres in new[] { .1, 1.0, 20 })
        {
            var heard = Say("wouldn't you believe how many words it has to say today", TalkVoice.Of(1, metres));
            foreach (var (first, second) in heard.Zip(heard.Skip(1))) Assert.True(second.At - first.At >= Math.Floor(61 / first.Beat.Rate) || second.At - first.At >= 48);
        }
    }
}
