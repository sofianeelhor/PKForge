using System.Collections.Concurrent;
using Android.Media;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>The short sounds of the menus.</summary>
public enum MenuSound { Cursor, Open, Close, Cancel, Error, Warning, OpenGame, Talk }

/// <summary>A window that does not open or close with the usual sound: null for silence.</summary>
public interface IPadSounds
{
    MenuSound? Opens { get; }
    MenuSound? Closes { get; }
}

/// <summary>
/// The menus' own sounds, on the media stream like the cries. They are held ready in memory, so
/// one answers a press at once, and they play over the music without making it step back.
/// Never heard with the app off the screen; a sound that cannot be read is only missing.
/// </summary>
public static class MenuSounds
{
    private const string Key = "menu_sounds";
    private const float Gain = 0.8f;
    // After a choice, what comes next has this long to be heard instead of the window that closed.
    private const int CloseAfterMs = 150;
    // After going back, the menu that comes back within this time is not heard opening again.
    private const int ReturnMs = 150;
    // Two windows that go together are heard closing once.
    private const int TogetherMs = 60;
    /// <summary>One refusal told in two places is heard once.</summary>
    private const int ErrorEveryMs = 200;

    private static readonly (MenuSound Sound, string File)[] Files =
    [
        (MenuSound.Cursor, "menu-cursor.flac"), (MenuSound.Open, "menu-open.flac"), (MenuSound.Close, "menu-close.flac"),
        (MenuSound.Cancel, "menu-cancel.flac"), (MenuSound.Error, "menu-error.flac"), (MenuSound.Warning, "menu-warning.flac"),
        (MenuSound.OpenGame, "open-game.flac"), (MenuSound.Talk, "talk.flac"),
    ];

    private static readonly ConcurrentDictionary<MenuSound, int> Ready = new();
    private static readonly Dictionary<int, MenuSound> Loading = [];
    private static SoundPool? _pool;
    private static int _loadStarted, _closing;
    private static long _wentBack, _refused;
    private static bool _back;
    private static readonly Queue<int> Streams = new();
    private static volatile bool _away, _greet;
    private static bool? _on;

    public static bool IsOn
    {
        get => _on ??= Preferences.Default.Get(Key, true);
        set
        {
            _on = value;
            Preferences.Default.Set(Key, value);
            if (!value) return;
            // The first time they are read only now: the player still hears what they turned on.
            _greet = Ready.IsEmpty;
            Load();
        }
    }

    /// <summary>Reads the sounds in the background, once.</summary>
    public static void Load()
    {
        if (!IsOn || Interlocked.Exchange(ref _loadStarted, 1) != 0) return;
        _ = Task.Run(Read);
    }

    private static void Read()
    {
        try
        {
            var pool = new SoundPool.Builder()
                .SetMaxStreams(5)!
                .SetAudioAttributes(new AudioAttributes.Builder()
                    .SetUsage(AudioUsageKind.Game)!
                    .SetContentType(AudioContentType.Sonification)!
                    .Build()!)!
                .Build()!;
            pool.LoadComplete += (_, args) =>
            {
                lock (Loading)
                {
                    if (args.Status != 0 || !Loading.TryGetValue(args.SampleId, out var sound)) return;
                    Ready[sound] = args.SampleId;
                    if (!_greet || sound != MenuSound.Open) return;
                }
                _greet = false;
                Start(MenuSound.Open);
            };
            _pool = pool;
            foreach (var (sound, file) in Files)
            {
                var path = AppPackage.PathOf("sounds/" + file);
                lock (Loading)
                {
                    var id = pool.Load(path, 1);
                    if (id != 0) Loading[id] = sound;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.Exception or InvalidOperationException)
        {
            AppLog.Warn("sound", $"The menu sounds could not be read: {error.Message}");
        }
    }

    /// <summary>The app left the screen: nothing is heard until it is back.</summary>
    public static void PauseForBackground()
    {
        _away = true;
        Interlocked.Increment(ref _closing);
        lock (Streams)
            while (Streams.TryDequeue(out var stream)) _pool?.Stop(stream);
    }

    public static void ResumeFromBackground() => _away = false;

    /// <summary>Plays a sound now. A window that was about to be heard closing no longer is.</summary>
    public static void Play(MenuSound sound)
    {
        var now = System.Environment.TickCount64;
        if (sound == MenuSound.Error)
        {
            if (now - _refused < ErrorEveryMs) return;
            _refused = now;
        }
        if (sound == MenuSound.Open && now - _wentBack < ReturnMs) return;
        if (sound == MenuSound.Cancel) _wentBack = now;
        if (sound != MenuSound.Cursor) Interlocked.Increment(ref _closing);
        Start(sound);
    }

    /// <summary>A window opened, with its own sound if it has one.</summary>
    public static void Opened(object window)
    {
        if ((window is IPadSounds own ? own.Opens : MenuSound.Open) is not { } sound) return;
        Play(sound);
    }

    /// <summary>The last key pressed: going back is heard at once, a choice waits for what it brings.</summary>
    /// <param name="button">Null for a finger.</param>
    public static void Pressed(PadButton? button) => _back = button == PadButton.B;

    /// <summary>A window closed: heard at once on the way back, else a moment later unless something else is by then.</summary>
    public static void Closed(object window)
    {
        if ((window is IPadSounds own ? own.Closes : MenuSound.Close) is not { } sound || !IsOn) return;
        if (sound != MenuSound.Close) { Play(sound); return; }
        if (_back)
        {
            var now = System.Environment.TickCount64;
            if (now - _wentBack < TogetherMs) return;
            _wentBack = now;
            Play(sound);
            return;
        }
        var turn = Interlocked.Increment(ref _closing);
        _ = Task.Delay(CloseAfterMs).ContinueWith(_ =>
        {
            if (Volatile.Read(ref _closing) == turn) Start(sound);
        }, TaskScheduler.Default);
    }

    /// <summary>A line that writes itself is said as its letters come.</summary>
    public static void Say(Talk line, int shown)
    {
        if (line.At(shown, System.Environment.TickCount64) is { } beat) Start(MenuSound.Talk, beat.Rate, beat.Volume);
    }

    /// <summary>A Pokémon's voice, from its size.</summary>
    public static TalkVoice VoiceOf(int species, string? emotion = null) =>
        TalkVoice.Of(species, Engine.SpeciesSize.Of(species)?.Metres, emotion);

    private static void Start(MenuSound sound, float rate = 1, float volume = 1)
    {
        if (_away || !IsOn || _pool is not { } pool || !Ready.TryGetValue(sound, out var id)) return;
        // Off the screen's thread: starting a sound can wait on the system.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var stream = pool.Play(id, Gain * volume, Gain * volume, sound is MenuSound.Cursor or MenuSound.Talk ? 0 : 1, 0, rate);
                PerfTrace.Sound(sound, rate, stream);
                // The shortest ones are over before the app has left the screen.
                if (stream == 0 || sound is MenuSound.Cursor or MenuSound.Talk) return;
                lock (Streams)
                {
                    Streams.Enqueue(stream);
                    while (Streams.Count > 8) Streams.Dequeue();
                }
            }
            catch (Java.Lang.Exception) { }
        });
    }
}
