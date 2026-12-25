using System.Runtime.InteropServices;
using Android.Content;
using Android.Media;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Platforms.Android;

/// <summary>One track at work. Its events come on the main thread.</summary>
internal interface IMusicVoice : IDisposable
{
    void Start();
    /// <summary>Stops at once; <see cref="Start"/> goes on from there.</summary>
    void Pause();
    void SetVolume(float volume);
    /// <summary>What follows it may start now; it may still be ringing out.</summary>
    event Action? Due;
    /// <summary>There is nothing more of it to hear; with the reason when it broke.</summary>
    event Action<string?>? Over;
}

/// <summary>A file of the player's, read where it is.</summary>
internal sealed class FileVoice : IMusicVoice
{
    private readonly MediaPlayer _player = new();
    public event Action? Due;
    public event Action<string?>? Over;

    public FileVoice(Context context, string documentId)
    {
        try
        {
            _player.SetAudioAttributes(new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!);
            _player.SetDataSource(context, global::Android.Net.Uri.Parse(documentId)!);
            _player.Prepare();
            _player.Completion += (_, _) => MainThread.BeginInvokeOnMainThread(() =>
            {
                Due?.Invoke();
                Over?.Invoke(null);
            });
            _player.Error += (_, e) =>
            {
                e.Handled = true;
                MainThread.BeginInvokeOnMainThread(() => Over?.Invoke($"The player stopped ({e.What})."));
            };
        }
        catch
        {
            _player.Release();
            throw;
        }
    }

    public void Start() => _player.Start();
    public void Pause() { if (_player.IsPlaying) _player.Pause(); }
    public void SetVolume(float volume) => _player.SetVolume(volume, volume);
    public void Dispose() => _player.Release();
}

/// <summary>
/// One of PKForge's tracks, mixed by <see cref="LoopMixer"/> on a thread of its own and written to
/// an <see cref="AudioTrack"/>, so it comes round to the exact sample whatever the app is doing.
/// </summary>
internal sealed class LoopVoice : IMusicVoice
{
    private const int Rate = 44100, FrameBytes = 4, ChunkFrames = 2048;
    // Long enough to ride out a busy moment; the volume and a pause are heard at once all the same.
    private const double BufferSeconds = 0.5;

    private readonly AudioTrack _track;
    private readonly LoopMixer _mixer;
    private readonly ManualResetEventSlim _go = new(false);
    private readonly object _gate = new();
    private readonly string _name;
    private Thread? _thread;
    private volatile bool _closed;

    public event Action? Due;
    public event Action<string?>? Over;

    public LoopVoice(Context context, MusicLoop loop, bool repeats)
    {
        _name = loop.Track.Title;
        _mixer = new LoopMixer(loop, Rate, file => new OggSource(context, "music/" + file)) { Repeats = repeats };
        var least = AudioTrack.GetMinBufferSize(Rate, ChannelOut.Stereo, Encoding.Pcm16bit);
        _track = new AudioTrack(
            new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!,
            new AudioFormat.Builder()
                .SetSampleRate(Rate)!
                .SetChannelMask(ChannelOut.Stereo)!
                .SetEncoding(Encoding.Pcm16bit)!
                .Build()!,
            Math.Max(least, (int)(Rate * BufferSeconds) * FrameBytes), AudioTrackMode.Stream, AudioManager.AudioSessionIdGenerate);
        if (_track.State == AudioTrackState.Initialized) return;
        _track.Release();
        throw new InvalidOperationException("The device has no sound output left for the music.");
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_closed) return;
            _track.Play();
            _go.Set();
            if (_thread is not null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "PKForge music" };
            _thread.Start();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_closed) return;
            _go.Reset();
            _track.Pause();
        }
    }

    public void SetVolume(float volume)
    {
        lock (_gate)
            if (!_closed) _track.SetVolume(volume);
    }

    /// <summary>The thread lets everything go as it ends: it may be in the middle of a write.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            try
            {
                _track.Pause();
                _track.Flush();
            }
            catch (Java.Lang.IllegalStateException) { } // the system took the output away: released just below
            _go.Set();
            if (_thread is null) Release();
        }
    }

    private void Run()
    {
        global::Android.OS.Process.SetThreadPriority(global::Android.OS.ThreadPriority.Audio);
        string? broke = null;
        try
        {
            var chunk = new short[ChunkFrames * 2];
            var seamTold = false;
            while (!_closed)
            {
                _go.Wait();
                if (_closed) break;
                var turn = _mixer.Entries?.Last;
                var frames = _mixer.Read(chunk);
                if (_mixer.Entries is { } entries && entries.Last != turn) PerfTrace.Music(_name, entries.Last);
                if (frames == 0) { Drain(); break; }
                if (!Write(chunk, frames * 2)) break;
                if (_mixer.Seam is not { } seam || seamTold) continue;
                seamTold = true;
                var wait = (int)Math.Max(0, (seam - Heard()) * 1000 / Rate);
                _ = Task.Delay(wait).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() => { if (!_closed) Due?.Invoke(); }), TaskScheduler.Default);
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Java.Lang.Exception)
        {
            broke = error.Message;
            AppLog.Warn("music", $"{_name} stopped: {error.Message}");
        }
        var closed = _closed;
        lock (_gate)
        {
            _closed = true;
            Release();
        }
        if (!closed) MainThread.BeginInvokeOnMainThread(() => Over?.Invoke(broke));
    }

    /// <summary>Writes it all, however often it is paused on the way; false once closed.</summary>
    private bool Write(short[] samples, int count)
    {
        var at = 0;
        while (at < count)
        {
            _go.Wait();
            if (_closed) return false;
            var wrote = _track.Write(samples, at, count - at);
            if (wrote < 0) throw new InvalidOperationException($"The sound output refused the music ({wrote}).");
            at += wrote;
            // A pause that has just begun: the gate closes a moment before the track does.
            if (wrote == 0) Thread.Sleep(5);
        }
        return true;
    }

    private void Drain()
    {
        while (!_closed && Heard() < _mixer.Given)
        {
            _go.Wait();
            var before = Heard();
            Thread.Sleep(60);
            if (_go.IsSet && Heard() == before) break; // it will not go further
        }
    }

    // The head counts in 32 bits, unsigned: 27 hours at this rate.
    private long Heard() => (uint)_track.PlaybackHeadPosition;

    private void Release()
    {
        _mixer.Dispose();
        _track.Release();
    }
}

/// <summary>Reads an Ogg file of the APK, sample by sample from its start.</summary>
internal sealed class OggSource : IPcmSource
{
    private const long WaitUs = 10_000;

    private readonly MediaExtractor _extractor = new();
    private readonly MediaCodec _codec;
    private readonly MediaCodec.BufferInfo _info = new();
    private int _held = -1, _at, _end;
    private Java.Nio.ByteBuffer? _bytes;
    private bool _fed, _over;
    private short[] _samples = [];

    public OggSource(Context context, string asset)
    {
        MediaCodec? codec = null;
        try
        {
            using (var file = context.Assets!.OpenFd(asset))
                _extractor.SetDataSource(file.FileDescriptor!, file.StartOffset, file.Length);
            var format = _extractor.GetTrackFormat(0);
            var (rate, channels) = (format.GetInteger(MediaFormat.KeySampleRate), format.GetInteger(MediaFormat.KeyChannelCount));
            if (rate != 44100 || channels != 2) throw new InvalidOperationException($"{asset} is {rate} Hz with {channels} channel(s), not 44100 Hz stereo.");
            _extractor.SelectTrack(0);
            codec = MediaCodec.CreateDecoderByType(format.GetString(MediaFormat.KeyMime)!);
            codec.Configure(format, null, null, MediaCodecConfigFlags.None);
            codec.Start();
            _codec = codec;
        }
        catch
        {
            codec?.Release();
            _extractor.Release();
            throw;
        }
    }

    public int Read(Span<short> stereo)
    {
        while (_held < 0)
        {
            if (_over) return 0;
            Feed();
            var index = _codec.DequeueOutputBuffer(_info, WaitUs);
            if (index < 0) continue; // nothing yet, or the format said again
            if ((_info.Flags & MediaCodecBufferFlags.EndOfStream) != 0) _over = true;
            if (_info.Size == 0) { _codec.ReleaseOutputBuffer(index, false); continue; }
            _bytes = _codec.GetOutputBuffer(index)!;
            (_held, _at, _end) = (index, _info.Offset, _info.Offset + _info.Size);
        }
        var some = Math.Min(stereo.Length, (_end - _at) / 2) / 2 * 2;
        if (_samples.Length < some) _samples = new short[some];
        Marshal.Copy(_bytes!.GetDirectBufferAddress() + _at, _samples, 0, some);
        _samples.AsSpan(0, some).CopyTo(stereo);
        _at += some * 2;
        if (_end - _at < 4)
        {
            _codec.ReleaseOutputBuffer(_held, false);
            _bytes!.Dispose();
            (_held, _bytes) = (-1, null);
        }
        return some / 2;
    }

    private void Feed()
    {
        while (!_fed)
        {
            var index = _codec.DequeueInputBuffer(0);
            if (index < 0) return;
            using var buffer = _codec.GetInputBuffer(index)!;
            var size = _extractor.ReadSampleData(buffer, 0);
            if (size < 0)
            {
                _codec.QueueInputBuffer(index, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                _fed = true;
                return;
            }
            _codec.QueueInputBuffer(index, 0, size, _extractor.SampleTime, MediaCodecBufferFlags.None);
            _extractor.Advance();
        }
    }

    public void Dispose()
    {
        _codec.Release();
        _extractor.Release();
        _info.Dispose();
    }
}
