using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class LoopMixerTests
{
    private const int Rate = 100;

    /// <summary>A track whose every sample says who it is, read a few frames at a time as a decoder does.</summary>
    private sealed class Tone(short value, int frames, int atOnce = 7) : IPcmSource
    {
        private int _left = frames;
        public bool Closed { get; private set; }

        public int Read(Span<short> stereo)
        {
            Assert.False(Closed);
            var some = Math.Min(Math.Min(_left, atOnce), stereo.Length / 2);
            stereo[..(some * 2)].Fill(value);
            _left -= some;
            return some;
        }

        public void Dispose() => Closed = true;
    }

    private static readonly MusicTrack Track = new("t", "T");
    private readonly List<Tone> _opened = [];

    private IPcmSource Open(string file)
    {
        // The body lasts 120 frames and comes in again at 100; the intro 90, the body over it at 48.
        var tone = file == "intro" ? new Tone(1000, 90) : new Tone((short)(_opened.Count(t => t is not null) % 2 == 0 ? 10 : 20), 120);
        _opened.Add(tone);
        return tone;
    }

    private static short[] Take(LoopMixer mixer, int frames, int chunk = 13)
    {
        var all = new List<short>();
        var buffer = new short[chunk * 2];
        while (all.Count < frames && mixer.Read(buffer) is > 0 and var read)
            for (var i = 0; i < read; i++)
            {
                Assert.Equal(buffer[i * 2], buffer[i * 2 + 1]);
                all.Add(buffer[i * 2]);
            }
        return [.. all];
    }

    [Theory]
    [InlineData(1)]
    [InlineData(13)]
    [InlineData(256)]
    public void It_comes_in_again_over_its_own_end_to_the_exact_frame(int chunk)
    {
        using var mixer = new LoopMixer(new(Track, "body", 1.00), Rate, Open);
        var heard = Take(mixer, 330, chunk);
        for (var i = 0; i < 330; i++)
        {
            var one = i / 100 % 2 == 0 ? 10 : 20;
            Assert.Equal(i >= 100 && i % 100 < 20 ? 30 : one, heard[i]);
        }
        Assert.Equal(0, mixer.Entries!.Value.First);
        Assert.Null(mixer.Seam);
    }

    [Fact]
    public void The_intro_is_heard_once_and_rings_out_under_the_track()
    {
        using var mixer = new LoopMixer(new(Track, "body", 1.00, "intro", 0.48), Rate, Open);
        var heard = Take(mixer, 400);
        Assert.All(heard[..48], s => Assert.Equal(1000, s));
        Assert.All(heard[48..90], s => Assert.InRange(s, 1010, 1020));
        Assert.All(heard[90..400], s => Assert.InRange(s, 10, 30));
        Assert.Equal(48, mixer.Entries!.Value.First);
        Assert.InRange(heard[150], 30, 30); // the second turn, over the first one's end
    }

    [Fact]
    public void Played_once_it_tells_where_the_next_track_may_start_and_rings_out()
    {
        using var mixer = new LoopMixer(new(Track, "body", 1.00, "intro", 0.48), Rate, Open) { Repeats = false };
        var heard = Take(mixer, 10_000);
        Assert.Equal(148, mixer.Seam);
        Assert.InRange(heard.Length, 168, 168 + 13);
        Assert.Equal(2, _opened.Count);
        Assert.All(_opened, tone => Assert.True(tone.Closed));
    }

    [Fact]
    public void Nothing_wraps_around_when_two_loud_ends_meet()
    {
        using var mixer = new LoopMixer(new(Track, "loud", 1.00), Rate, _ => new Tone(30_000, 120));
        Assert.All(Take(mixer, 330), s => Assert.InRange(s, 30_000, short.MaxValue));
    }

    [Fact]
    public void Closing_it_closes_everything_it_opened()
    {
        var mixer = new LoopMixer(new(Track, "body", 1.00), Rate, Open);
        Take(mixer, 110);
        mixer.Dispose();
        Assert.All(_opened, tone => Assert.True(tone.Closed));
    }

    [Fact]
    public void PKForge_s_tracks_loop_where_their_composer_says()
    {
        Assert.Equal(49.59, PkforgeMusic.SomeonesPc.LoopAt);
        Assert.Equal(90.89, PkforgeMusic.CozyDay.LoopAt);
        Assert.Equal((96.37, 4.80), (PkforgeMusic.CozyNight.LoopAt, PkforgeMusic.CozyNight.IntroAt));
        Assert.Same(PkforgeMusic.CozyNight, PkforgeMusic.Find(PkforgeMusic.For(MusicPlace.ParkNight).DocumentId));
    }
}
