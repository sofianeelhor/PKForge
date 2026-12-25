namespace PKForge.Domain;

/// <summary>
/// One of PKForge's own tracks and how it goes round: it starts again over its own end, once it
/// has reached <see cref="LoopAt"/>. Times are in seconds. A track with an intro starts with it,
/// and joins in when the intro has reached <see cref="IntroAt"/>.
/// </summary>
public sealed record MusicLoop(MusicTrack Track, string File, double LoopAt, string? Intro = null, double IntroAt = 0);

/// <summary>PKForge's own music: what each place plays until the player picks something else.</summary>
public static class PkforgeMusic
{
    /// <summary>The loop points are the composer's.</summary>
    public static readonly MusicLoop SomeonesPc = new(new("pkforge:someones_pc", "Someone's PC"), "someones_pc.ogg", 49.59);
    public static readonly MusicLoop CozyDay = new(new("pkforge:our_cozy_place_day", "Our Cozy Place (Day)"), "our_cozy_place_day.ogg", 90.89);
    public static readonly MusicLoop CozyNight = new(new("pkforge:our_cozy_place_night", "Our Cozy Place (Night)"), "our_cozy_place_night.ogg", 96.37,
        "our_cozy_place_night_intro.ogg", 4.80);

    public static readonly IReadOnlyList<MusicLoop> All = [SomeonesPc, CozyDay, CozyNight];
    public static readonly IReadOnlyList<MusicTrack> Tracks = [.. All.Select(loop => loop.Track)];

    public static MusicLoop? Find(string documentId) => All.FirstOrDefault(loop => loop.Track.DocumentId == documentId);

    public static MusicTrack For(MusicPlace place) => place switch
    {
        MusicPlace.ParkDay => CozyDay.Track,
        MusicPlace.ParkNight => CozyNight.Track,
        _ => SomeonesPc.Track,
    };
}

/// <summary>A decoded track, read from its start: 16-bit stereo.</summary>
public interface IPcmSource : IDisposable
{
    /// <summary>Fills what it can of <paramref name="stereo"/> (two samples a frame); returns the frames read, 0 at the end.</summary>
    int Read(Span<short> stereo);
}

/// <summary>
/// Plays a <see cref="MusicLoop"/> to the exact sample: the track comes in again over the end of the
/// one before it, which rings out underneath. Told not to repeat, it only rings out.
/// </summary>
public sealed class LoopMixer(MusicLoop loop, int rate, Func<string, IPcmSource> open) : IDisposable
{
    // The next one is opened this long before it is heard, so the opening is never waited for.
    private const double AheadSeconds = 0.5;

    private readonly List<IPcmSource> _sounding = [];
    private IPcmSource? _next;
    private long _untilNext;
    private bool _started, _seamGiven;
    private int[] _sum = [];
    private short[] _part = [];

    /// <summary>Whether the track comes in again at its loop point.</summary>
    public bool Repeats { get; init; } = true;

    /// <summary>The frames given so far.</summary>
    public long Given { get; private set; }

    /// <summary>For a track that does not repeat: the frame where what follows it may start; null until it is reached.</summary>
    public long? Seam { get; private set; }

    /// <summary>The frames where the track came in, the first one and the last.</summary>
    public (long First, long Last)? Entries { get; private set; }

    private long Frames(double seconds) => (long)Math.Round(seconds * rate);

    /// <summary>Mixes the next frames; returns how many, 0 when there is nothing more to hear.</summary>
    public int Read(Span<short> stereo)
    {
        if (!_started) Begin();
        var frames = stereo.Length / 2;
        var done = 0;
        while (done < frames)
        {
            if (_untilNext == 0) TurnOver();
            if (_next is null && !_seamGiven && _untilNext <= Frames(AheadSeconds)) _next = Comes() ? open(loop.File) : null;
            var some = frames - done;
            if (_untilNext > 0) some = (int)Math.Min(some, _untilNext);
            var mixed = Mix(stereo.Slice(done * 2, some * 2));
            // Silence is only given when something comes after it.
            if (mixed == 0 && _untilNext < 0) break;
            if (_untilNext > 0) _untilNext -= some;
            done += some;
            Given += some;
        }
        return done;
    }

    // Before the first body there is always one to come, even when the track is played once.
    private bool Comes() => Repeats || Entries is null;

    private void Begin()
    {
        _started = true;
        if (loop.Intro is { } intro)
        {
            _sounding.Add(open(intro));
            _untilNext = Frames(loop.IntroAt);
        }
        else _untilNext = 0;
    }

    /// <summary>The track comes in, over whatever still rings.</summary>
    private void TurnOver()
    {
        if (!Comes())
        {
            Seam = Given;
            _seamGiven = true;
            _untilNext = -1;
            return;
        }
        _sounding.Add(_next ?? open(loop.File));
        _next = null;
        Entries = (Entries?.First ?? Given, Given);
        _untilNext = Frames(loop.LoopAt);
    }

    /// <summary>Adds up what sounds; returns the longest any of it went.</summary>
    private int Mix(Span<short> stereo)
    {
        if (_sum.Length < stereo.Length) (_sum, _part) = (new int[stereo.Length], new short[stereo.Length]);
        var sum = _sum.AsSpan(0, stereo.Length);
        sum.Clear();
        var longest = 0;
        for (var i = _sounding.Count - 1; i >= 0; i--)
        {
            var frames = Fill(_sounding[i], _part.AsSpan(0, stereo.Length));
            for (var s = 0; s < frames * 2; s++) sum[s] += _part[s];
            longest = Math.Max(longest, frames);
            if (frames * 2 == stereo.Length) continue;
            _sounding[i].Dispose();
            _sounding.RemoveAt(i);
        }
        for (var s = 0; s < stereo.Length; s++) stereo[s] = (short)Math.Clamp(sum[s], short.MinValue, short.MaxValue);
        return longest;
    }

    private static int Fill(IPcmSource source, Span<short> stereo)
    {
        var frames = 0;
        while (frames * 2 < stereo.Length && source.Read(stereo[(frames * 2)..]) is > 0 and var read) frames += read;
        return frames;
    }

    public void Dispose()
    {
        foreach (var source in _sounding) source.Dispose();
        _sounding.Clear();
        _next?.Dispose();
        _next = null;
    }
}
