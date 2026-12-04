namespace PKForge.App.Services;

/// <summary>
/// A sound of Pokémon Crystal the app plays once, on the media stream like the cries. One at a
/// time, and the player's music steps back while it plays. Never heard with the app off the
/// screen, and a sound that cannot play leaves its scene silent.
/// </summary>
public sealed class GameSound
{
    /// <summary>An earned achievement: the gym badge fanfare (3.84 s).</summary>
    public static GameSound Achievement { get; } = new("achievement_sound", "gym-badge.m4a", TimeSpan.FromSeconds(5));

    /// <summary>
    /// The evolution scene: the evolution music, the evolved chime as the new Pokémon appears
    /// (1.93 s) and the fanfare under its line (5.41 s in all, <see cref="Chrome.EvolutionScenePaint.LengthWithSound"/>).
    /// </summary>
    public static GameSound Evolution { get; } = new("evolution_sound", "evolution.m4a", TimeSpan.FromSeconds(7));

    private const float Gain = 0.64f;

    private readonly string _key, _file;
    /// <summary>Longer than the sound: whatever the platform player does, nothing waits past this.</summary>
    private readonly TimeSpan _longest;

    private GameSound(string key, string file, TimeSpan longest) => (_key, _file, _longest) = (key, file, longest);

    private static readonly object Gate = new();
    private static Playing? _playing;
    private static bool _away;

    public bool IsOn
    {
        get => Preferences.Default.Get(_key, true);
        set
        {
            Preferences.Default.Set(_key, value);
            if (!value) Stop();
        }
    }

    /// <summary>Plays the sound when it is on; the task ends with it (or at once, when nothing plays).</summary>
    public async Task PlayAsync()
    {
        if (await StartAsync() is { } ended) await ended;
    }

    /// <summary>Starts the sound when it is on: a task that ends with it, or null when nothing plays.</summary>
    public async Task<Task?> StartAsync()
    {
        if (!IsOn || _away) return null;
        return await Task.Run(OpenAsync) is { } ended ? Task.WhenAny(ended, Task.Delay(_longest)) : null;
    }

    /// <summary>Cuts this sound if it is the one playing.</summary>
    public void Stop()
    {
        Playing? playing;
        lock (Gate) playing = _playing;
        if (playing?.Sound == this) End(playing);
    }

    /// <summary>The app left the screen: the sound stops with it.</summary>
    public static void PauseForBackground()
    {
        _away = true;
        StopAny();
    }

    /// <summary>The app is back; a sound it cut is not played again.</summary>
    public static void ResumeFromBackground() => _away = false;

    private sealed record Playing(GameSound Sound, global::Android.Media.MediaPlayer Player, TaskCompletionSource Ended);

    private static Platforms.Android.MusicPlayer? Music =>
        IPlatformApplication.Current?.Services.GetService<Domain.IMusicPlayer>() as Platforms.Android.MusicPlayer;

    private async Task<Task?> OpenAsync()
    {
        global::Android.Media.MediaPlayer? player = null;
        try
        {
            var path = await CopyAsync();
            player = new global::Android.Media.MediaPlayer();
            player.SetAudioAttributes(new global::Android.Media.AudioAttributes.Builder()
                .SetUsage(global::Android.Media.AudioUsageKind.Game)!
                .SetContentType(global::Android.Media.AudioContentType.Sonification)!
                .Build()!);
            player.SetDataSource(path);
            player.Prepare();
            player.SetVolume(Gain, Gain);
            var playing = new Playing(this, player, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            player.Completion += (_, _) => End(playing);
            player.Error += (_, e) =>
            {
                e.Handled = true;
                End(playing);
            };
            StopAny();
            lock (Gate)
            {
                // Turned off or left while it was being prepared.
                if (_away || !IsOn) { player.Release(); return null; }
                _playing = playing;
                player.Start();
            }
            BalanceMusic();
            AppLog.Info("sound", $"Playing {_file}");
            return playing.Ended.Task;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.Exception or InvalidOperationException)
        {
            lock (Gate)
                if (_playing is { } held && held.Player == player) _playing = null;
            player?.Release();
            AppLog.Warn("sound", $"{_file} could not play: {error.Message}");
            return null;
        }
    }

    /// <summary>MediaPlayer cannot read the APK's compressed assets: the sound plays from a copy in the cache.</summary>
    private async Task<string> CopyAsync()
    {
        var path = Path.Combine(FileSystem.CacheDirectory, _file);
        if (File.Exists(path)) return path;
        await using var asset = await FileSystem.OpenAppPackageFileAsync("sounds/" + _file);
        var partial = path + ".part";
        await using (var file = File.Create(partial)) await asset.CopyToAsync(file);
        File.Move(partial, path, overwrite: true);
        return path;
    }

    private static void StopAny()
    {
        Playing? playing;
        lock (Gate) playing = _playing;
        if (playing is not null) End(playing);
    }

    private static void End(Playing playing)
    {
        lock (Gate)
        {
            if (_playing != playing) return;
            _playing = null;
        }
        // Releasing a player stops it.
        playing.Player.Release();
        BalanceMusic();
        playing.Ended.TrySetResult();
    }

    // The music player is only touched on the main thread. The state is read there, so a sound that
    // ended before the first call ran does not leave the music low.
    private static void BalanceMusic() => MainThread.BeginInvokeOnMainThread(() =>
    {
        bool sounding;
        lock (Gate) sounding = _playing is not null;
        Music?.StepBack(sounding);
    });
}
