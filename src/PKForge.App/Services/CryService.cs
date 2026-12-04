using System.Collections.Concurrent;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>What became of a cry asked for by the cry button, so it can say why it stayed silent.</summary>
public enum CryOutcome
{
    Played,
    /// <summary>Cries are off in the settings.</summary>
    Off,
    /// <summary>The cries' own volume is at 0.</summary>
    Silent,
    /// <summary>The device's media volume is at 0.</summary>
    Muted,
    /// <summary>No cry exists for it (an egg, an unknown species).</summary>
    NoCry,
    /// <summary>Not on the device and could not be downloaded (offline, slow, missing).</summary>
    Unavailable,
    /// <summary>The file was there but would not play (deleted, fetched afresh next time).</summary>
    Broken,
    /// <summary>Another cry was asked for meanwhile.</summary>
    Superseded,
}

/// <summary>
/// Pokémon cries, like HOME: one plays when a Pokémon's summary opens, when the Pokédex or the Bank
/// cursor rests on one, and when a Poképark resident is tapped. Files come from PokeAPI/cries one at
/// a time the first time they are heard (5-20 KB each, a few seconds at most, never blocking the
/// screen) and stay in a small cache that forgets the least recently heard; a whole set can be
/// downloaded for offline play from the settings. Silent when cries are off, when the device is
/// muted (silent or vibrate, or media volume at zero) and when offline with nothing cached.
/// </summary>
public sealed class CryService
{
    private const string EnabledKey = "cries_enabled", StyleKey = "cries_style", VolumeKey = "cries_volume",
        BrowseKey = "cries_browse", KeptKey = "cries_kept_";
    private const int DefaultVolume = 70;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(15), FailureMemory = TimeSpan.FromMinutes(2);
    private static readonly HttpClient Http = new() { Timeout = DownloadTimeout };

    private readonly ConcurrentDictionary<string, Task<bool>> _downloads = new();
    private readonly ConcurrentDictionary<string, DateTime> _failed = new();
    private CancellationTokenSource? _settle;
    private int _sequence;
    private int _evictPending;
    private string? _lastCry;
    private DateTime _lastCryAt;
#if ANDROID
    private global::Android.Media.MediaPlayer? _player;
#endif

    public static string Root => Path.Combine(FileSystem.AppDataDirectory, "cries");

    public bool Enabled
    {
        get => Preferences.Default.Get(EnabledKey, true);
        set => Preferences.Default.Set(EnabledKey, value);
    }

    public CryStyle Style
    {
        get => Enum.TryParse<CryStyle>(Preferences.Default.Get(StyleKey, nameof(CryStyle.Auto)), out var style) ? style : CryStyle.Auto;
        set => Preferences.Default.Set(StyleKey, value.ToString());
    }

    /// <summary>0..100, the music's scale and curve.</summary>
    public int Volume
    {
        get => MusicPlaces.ClampVolume(Preferences.Default.Get(VolumeKey, DefaultVolume));
        set => Preferences.Default.Set(VolumeKey, MusicPlaces.ClampVolume(value));
    }

    /// <summary>Whether a cry plays when the Pokédex or the Bank cursor rests on a Pokémon. Off unless
    /// chosen: the cry button plays it on demand.</summary>
    public bool WhileBrowsing
    {
        get => Preferences.Default.Get(BrowseKey, false);
        set => Preferences.Default.Set(BrowseKey, value);
    }

    /// <summary>Whether a whole set was downloaded: its files never leave the cache.</summary>
    public bool IsKept(bool legacy) => Preferences.Default.Get(KeptKey + (legacy ? "legacy" : "latest"), false);

    private void SetKept(bool legacy, bool kept) => Preferences.Default.Set(KeptKey + (legacy ? "legacy" : "latest"), kept);

    /// <summary>Bytes the cache holds now.</summary>
    public static long CacheSize()
    {
        try { return Directory.Exists(Root) ? new DirectoryInfo(Root).EnumerateFiles("*.ogg", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch (IOException) { return 0; }
    }

    /// <summary>How many files of a set are on the device.</summary>
    public static int CountCached(bool legacy)
    {
        var folder = Path.Combine(Root, legacy ? "legacy" : "latest");
        try { return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.ogg").Count() : 0; }
        catch (IOException) { return 0; }
    }

    /// <summary>A Pokémon's cry, now. <paramref name="generation"/> is the save's (0: none).</summary>
    public void Play(int species, int form, int generation, bool gigantamax = false, bool egg = false) =>
        _ = PlayNowAsync(species, form, generation, gigantamax, egg);

    /// <summary>
    /// The cry button: a Pokémon's cry, now, and what became of it. A cry already playing (the one
    /// heard as the summary opened, say) stops and this one starts from the top: never two at once.
    /// </summary>
    public Task<CryOutcome> PlayNowAsync(int species, int form, int generation, bool gigantamax = false, bool egg = false)
    {
        _settle?.Cancel();
        return PlayAsync(species, form, generation, gigantamax, egg, ++_sequence, settled: false);
    }

    /// <summary>Whether a cry button belongs on this Pokémon: cries are on and it has a cry (not an egg, a known species).</summary>
    public bool HasCry(int species, int form, int generation, bool gigantamax = false, bool egg = false) =>
        Enabled && !egg && species > 0 && PokemonCries.Resolve(species, form, generation, Style, gigantamax, egg) is not null;

    /// <summary>A cursor rested on a Pokémon: its cry once it has stayed there a moment, so a fast
    /// sweep stays quiet. Does nothing when cries while browsing are off.</summary>
    public void PlaySettled(int species, int form, int generation, bool gigantamax = false, bool egg = false)
    {
        _settle?.Cancel();
        if (!Enabled || !WhileBrowsing) return;
        var settle = _settle = new CancellationTokenSource();
        var sequence = ++_sequence;
        _ = Task.Delay(450, settle.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled) _ = PlayAsync(species, form, generation, gigantamax, egg, sequence, settled: true);
        }, TaskScheduler.Default);
    }

    /// <summary>Stops any cry and any pending one (a screen closed).</summary>
    public void Stop()
    {
        _settle?.Cancel();
        _sequence++;
        MainThread.BeginInvokeOnMainThread(StopPlayer);
    }

    private async Task<CryOutcome> PlayAsync(int species, int form, int generation, bool gigantamax, bool egg, int sequence, bool settled)
    {
        try
        {
            if (!Enabled) return CryOutcome.Off;
            if (Volume == 0) return CryOutcome.Silent;
            if (PokemonCries.Resolve(species, form, generation, Style, gigantamax, egg) is not { } cry) return CryOutcome.NoCry;
            // A cursor that follows a summary (the Bank under it) does not repeat the cry just heard.
            if (settled && cry.CachePath == _lastCry && DateTime.UtcNow - _lastCryAt < TimeSpan.FromSeconds(3)) return CryOutcome.Superseded;
            if (IsMuted()) { AppLog.Info("cries", $"Muted device: no cry for #{species}"); return CryOutcome.Muted; }
            var path = Path.Combine(Root, cry.CachePath);
            if (!File.Exists(path) && !await FetchAsync(cry, path)) return CryOutcome.Unavailable;
            if (sequence != _sequence) return CryOutcome.Superseded;
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return await MainThread.InvokeOnMainThreadAsync(() =>
                sequence != _sequence ? CryOutcome.Superseded : StartPlayer(path, cry) ? CryOutcome.Played : CryOutcome.Broken);
        }
        catch (Exception error)
        {
            // A cry is a nicety: whatever goes wrong, the screen carries on in silence.
            AppLog.Warn("cries", $"No cry for #{species}: {error.GetType().Name}: {error.Message}");
            return CryOutcome.Broken;
        }
    }

    /// <summary>Downloads one cry into the cache (once, however many ask). False when offline, slow
    /// or missing; a failure is remembered for a couple of minutes so nobody waits on it again.</summary>
    private Task<bool> FetchAsync(CryFile cry, string path)
    {
        if (_failed.TryGetValue(cry.CachePath, out var at) && DateTime.UtcNow - at < FailureMemory) return Task.FromResult(false);
        if (Connectivity.Current.NetworkAccess is not (NetworkAccess.Internet or NetworkAccess.ConstrainedInternet)) return Task.FromResult(false);
        return _downloads.GetOrAdd(cry.CachePath, _ => DownloadAsync(cry, path, CancellationToken.None));
    }

    private async Task<bool> DownloadAsync(CryFile cry, string path, CancellationToken cancellation)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(cry.Url, cancellation);
            if (bytes.Length < 64) throw new IOException("Too short to be a cry.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".part";
            await File.WriteAllBytesAsync(temp, bytes, cancellation);
            File.Move(temp, path, overwrite: true);
            _failed.TryRemove(cry.CachePath, out _);
            ScheduleEviction();
            return true;
        }
        // Android's HTTP stack can surface its own Java exceptions (socket timeouts, TLS resets)
        // wrapped in types outside the usual set: a cry that can't be fetched is never fatal.
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!cancellation.IsCancellationRequested) _failed[cry.CachePath] = DateTime.UtcNow;
            AppLog.Info("cries", $"Could not fetch {cry.CachePath}: {error.GetType().Name}");
            return false;
        }
        finally { _downloads.TryRemove(cry.CachePath, out _); }
    }

    /// <summary>The cache past its size: the least recently heard cries go (never a set downloaded whole).</summary>
    private void ScheduleEviction()
    {
        if (Interlocked.Exchange(ref _evictPending, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(2000);
            Volatile.Write(ref _evictPending, 0);
            try
            {
                var files = new DirectoryInfo(Root).EnumerateFiles("*.ogg", SearchOption.AllDirectories)
                    .Select(f => new CachedCry(Path.GetRelativePath(Root, f.FullName).Replace('\\', '/'), f.Length, f.LastWriteTimeUtc));
                var (latest, legacy) = (IsKept(false), IsKept(true));
                foreach (var gone in PokemonCries.Evictions(files, PokemonCries.CacheBytes,
                    p => (latest && p.StartsWith("latest/", StringComparison.Ordinal)) || (legacy && p.StartsWith("legacy/", StringComparison.Ordinal))))
                    File.Delete(Path.Combine(Root, gone));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        });
    }

    /// <summary>
    /// Every cry of one set, for offline play: what is missing is fetched, a few at a time, and the
    /// set is kept whole from then on. Returns how many files are still missing (0: complete).
    /// </summary>
    public async Task<int> DownloadAllAsync(bool legacy, IProgress<(int Done, int Total)> progress, CancellationToken cancellation)
    {
        // Kept from the start, so the cache never trims the set while it is being filled.
        SetKept(legacy, true);
        var wanted = PokemonCries.All(legacy).Where(c => !File.Exists(Path.Combine(Root, c.CachePath))).ToList();
        var done = 0;
        var failed = 0;
        progress.Report((0, wanted.Count));
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellation }, async (cry, token) =>
        {
            _failed.TryRemove(cry.CachePath, out _);
            var ok = await DownloadAsync(cry, Path.Combine(Root, cry.CachePath), token);
            if (!ok) Interlocked.Increment(ref failed);
            progress.Report((Interlocked.Increment(ref done), wanted.Count));
        });
        AppLog.Info("cries", $"Download all ({(legacy ? "legacy" : "latest")}): {wanted.Count - failed} fetched, {failed} missing");
        return failed;
    }

    /// <summary>Deletes every cached cry; they come back one by one when heard again.</summary>
    public void ClearCache()
    {
        Stop();
        SetKept(false, false);
        SetKept(true, false);
        try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Warn("cries", $"Could not clear the cache: {error.Message}"); }
    }

#if ANDROID
    private static bool IsMuted()
    {
        if (global::Android.App.Application.Context.GetSystemService(global::Android.Content.Context.AudioService) is not global::Android.Media.AudioManager audio) return false;
        // Cries play on the media stream, like the music: only its volume decides. The ringer
        // mode (silent / vibrate) mutes calls and notifications, not media, and handhelds such
        // as the Thor sit on vibrate, so it must not silence cries.
        return audio.GetStreamVolume(global::Android.Media.Stream.Music) == 0;
    }

    private bool StartPlayer(string path, CryFile cry)
    {
        StopPlayer();
        var player = new global::Android.Media.MediaPlayer();
        try
        {
            player.SetAudioAttributes(new global::Android.Media.AudioAttributes.Builder()
                .SetUsage(global::Android.Media.AudioUsageKind.Game)!
                .SetContentType(global::Android.Media.AudioContentType.Sonification)!
                .Build()!);
            player.SetDataSource(path);
            player.Prepare();
            var gain = MusicPlaces.Gain(Volume);
            player.SetVolume(gain, gain);
            player.Completion += (_, _) =>
            {
                if (_player != player) return;
                _player = null;
                player.Release();
            };
            _player = player;
            player.Start();
            (_lastCry, _lastCryAt) = (cry.CachePath, DateTime.UtcNow);
            AppLog.Info("cries", $"Cry {cry.CachePath}");
            return true;
        }
        catch (Exception error) when (error is Java.Lang.Exception or IOException or InvalidOperationException)
        {
            player.Release();
            if (_player == player) _player = null;
            // A broken file is deleted so the next time fetches it afresh.
            try { File.Delete(path); } catch (IOException) { }
            AppLog.Warn("cries", $"Could not play {cry.CachePath}: {error.Message}");
            return false;
        }
    }

    private void StopPlayer()
    {
        if (_player is not { } player) return;
        _player = null;
        try { player.Stop(); } catch (Java.Lang.IllegalStateException) { }
        player.Release();
    }
#else
    private static bool IsMuted() => true;
    private bool StartPlayer(string path, CryFile cry) => false;
    private void StopPlayer() { }
#endif
}
