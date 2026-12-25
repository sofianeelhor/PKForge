using System.Diagnostics;
using Android.Content;
using Android.Media;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Platforms.Android;

/// <summary>
/// The background music, on the main thread. Each place's music sits on a deck of its own that is
/// kept, paused, while the player is elsewhere: coming back goes on from where it was left. Nothing
/// is ever cut: a deck that leaves fades out by itself while the next one comes in. PKForge's tracks
/// are <see cref="LoopVoice"/>s, the player's files (SAF documents, never copied) <see cref="FileVoice"/>s.
/// </summary>
public sealed class MusicPlayer : IMusicPlayer, IDisposable
{
    private const int LeaveMs = 1200, PauseMs = 700, AwayMs = 450, ComeBackMs = 600, DuckMs = 250, SkipMs = 500;
    /// <summary>The next place's music waits for the old one to be mostly gone.</summary>
    private const int BreathMs = 800;
    private const float SteppedBack = 0.25f;

    /// <summary>A track and how loud it is, 0 to 1 before the player's own volume.</summary>
    private sealed class Deck(MusicTrack track, string key, IMusicVoice voice)
    {
        public MusicTrack Track { get; } = track;
        /// <summary>The playlist it belongs to.</summary>
        public string Key { get; } = key;
        public IMusicVoice Voice { get; } = voice;
        public float Level { get; set; }
        public bool Started { get; set; }
        public bool Gone { get; set; }
        /// <summary>Runs from its first note: a track that breaks at once is not one that broke after a while.</summary>
        public Stopwatch Age { get; init; } = new();
        /// <summary>When it was last left, to let the oldest go.</summary>
        public long Left { get; set; }
        /// <summary>Steps with every fade: an older one sees it is no longer wanted.</summary>
        public int Turn { get; set; }
    }

    private readonly Context _context = global::Android.App.Application.Context;
    private readonly List<MusicTrack> _library = [];
    private readonly Random _rng = new();
    private readonly Dictionary<string, Deck> _kept = [];
    private readonly HashSet<Deck> _leaving = [];
    private readonly AudioManager? _audio;
    private readonly AudioFocusRequestClass? _focus;
    private Deck? _deck;
    private MusicPlace _place = MusicPlace.Menus;
    private MusicTrack[]? _playlist;
    private bool _on, _started, _away, _taken;
    private int _coming, _failures;
    private float _duck = 1;
    private int _duckTurn;
    private bool _steppedBack, _ducked;

    public MusicPlayer()
    {
        foreach (var entry in Preferences.Default.Get("music_library", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('\u0001');
            if (parts.Length == 2) _library.Add(new MusicTrack(parts[0], parts[1]));
        }
        KeepWhatWasPlayed();
        _audio = _context.GetSystemService(Context.AudioService) as AudioManager;
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        _focus = new AudioFocusRequestClass.Builder(AudioFocus.Gain)
            .SetAudioAttributes(new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!)!
            .SetWillPauseWhenDucked(false)!
            .SetAcceptsDelayedFocusGain(true)!
            .SetOnAudioFocusChangeListener(new FocusListener(OnFocus))!
            .Build();
    }

    // The first start with PKForge's own music: a player who has a library keeps hearing it.
    private void KeepWhatWasPlayed()
    {
        // Under the places' prefix: like them it describes this device, and is never imported.
        const string known = "music_place_migrated";
        if (Preferences.Default.Get(known, false)) return;
        Preferences.Default.Set(known, true);
        if (_library.Count == 0) return;
        foreach (var place in Enum.GetValues<MusicPlace>())
            Preferences.Default.Set(SourceKey(place), MusicPlaces.KeepOwn(place, SourceFor(place), _library).Serialize());
        if (!Preferences.Default.ContainsKey("music_autostart")) Autostart = false;
        if (!Preferences.Default.ContainsKey("music_volume")) Preferences.Default.Set("music_volume", 100);
    }

    // ── What is asked ──────────────────────────────────────────────────────

    public IReadOnlyList<MusicTrack> Library => _library;
    public bool IsPlaying => Heard && _deck is { Started: true };
    public bool IsOn => _on && !_taken;
    public bool IsSilent => _playlist is null;
    public bool CanSkip => _playlist is { Length: > 1 };
    public MusicTrack? Current => _deck?.Track;
    public MusicPlace Place => _place;

    /// <summary>Set when playback fails; the menu shows it, so a failure is never silent.</summary>
    public string? LastError { get; private set; }

    public MusicOrder Order
    {
        get => Enum.TryParse<MusicOrder>(Preferences.Default.Get("music_order", ""), out var order) ? order : MusicOrder.InOrder;
        private set => Preferences.Default.Set("music_order", value.ToString());
    }

    public void SetOrder(MusicOrder order) => Order = order;

    public bool Autostart
    {
        get => Preferences.Default.Get("music_autostart", true);
        private set => Preferences.Default.Set("music_autostart", value);
    }

    public void SetAutostart(bool on) => Autostart = on;

    public int Volume => MusicPlaces.ClampVolume(Preferences.Default.Get("music_volume", MusicPlaces.DefaultVolume));

    public void SetVolume(int volume)
    {
        Preferences.Default.Set("music_volume", MusicPlaces.ClampVolume(volume));
        ApplyAll();
    }

    public MusicSource SourceFor(MusicPlace place) => MusicSource.Parse(Preferences.Default.Get(SourceKey(place), ""));

    public void SetSource(MusicPlace place, MusicSource source)
    {
        Preferences.Default.Set(SourceKey(place), source.Serialize());
        EnterPlace(_place);
    }

    private static string SourceKey(MusicPlace place) => $"music_place_{place}";

    public int Add(IReadOnlyList<PickedDocument> documents)
    {
        var added = 0;
        foreach (var document in documents)
        {
            if (_library.Any(t => t.DocumentId == document.DocumentId)) continue;
            _library.Add(new MusicTrack(document.DocumentId, document.DisplayName));
            added++;
        }
        if (added > 0) LibraryChanged();
        return added;
    }

    public void Clear()
    {
        // Places that played the library go back to PKForge's music, and so do those that followed them.
        var menusPlayedIt = SourceFor(MusicPlace.Menus).Kind is MusicSourceKind.AllTracks or MusicSourceKind.Shuffle;
        foreach (var place in Enum.GetValues<MusicPlace>())
            if (SourceFor(place).Kind is var kind && (kind is MusicSourceKind.AllTracks or MusicSourceKind.Shuffle || kind == MusicSourceKind.Menus && menusPlayedIt))
                Preferences.Default.Set(SourceKey(place), "");
        _library.Clear();
        LibraryChanged();
    }

    // What plays goes on when it is still in its place's list, which may have grown around it.
    private void LibraryChanged()
    {
        Preferences.Default.Set("music_library", string.Join("\n", _library.Select(t => $"{t.DocumentId}\u0001{t.Title}")));
        foreach (var kept in _kept.Values) End(kept);
        _kept.Clear();
        _playlist = Playlist();
        if (_deck is { } deck && _playlist?.Contains(deck.Track) == true && deck.Key != Key(_playlist))
        {
            // Alone it went round for ever; in a longer list it makes way for the next.
            if (PkforgeMusic.Find(deck.Track.DocumentId) is null) _deck = Rename(deck, Key(_playlist));
        }
        Follow();
    }

    private Deck Rename(Deck deck, string key)
    {
        var renamed = new Deck(deck.Track, key, deck.Voice) { Level = deck.Level, Started = deck.Started, Turn = deck.Turn, Age = deck.Age };
        deck.Gone = true;
        deck.Turn++;
        Wire(renamed);
        if (renamed.Started && Heard) _ = FadeAsync(renamed, 1, ComeBackMs);
        return renamed;
    }

    public void Play()
    {
        _on = true;
        Take();
        _playlist = Playlist();
        Follow();
    }

    public void Pause()
    {
        _on = false;
        Settle(PauseMs);
        GiveBack();
    }

    public void Skip()
    {
        _playlist ??= Playlist();
        if (_playlist is null) return;
        _on = true;
        Take();
        Next(SkipMs);
    }

    public void EnterPlace(MusicPlace place)
    {
        _place = place;
        _playlist = Playlist();
        Follow();
    }

    /// <summary>The music starts with the app, once, unless the player turned that off or is listening to something else.</summary>
    public async void MaybeAutostart()
    {
        if (_started) return;
        _started = true;
        if (!Autostart) return;
        // The launcher's own sounds may still be fading as the app comes up.
        for (var tries = 0; _audio?.IsMusicActive == true; tries++)
        {
            if (tries == 8) return;
            await Task.Delay(500);
            if (_on) return;
        }
        Play();
    }

    /// <summary>The app left the screen (or the easter egg took it): the music fades out with it.</summary>
    public void PauseForBackground()
    {
        if (_away) return;
        _away = true;
        Settle(AwayMs);
    }

    /// <summary>The app is back: the music goes on.</summary>
    public void ResumeFromBackground()
    {
        if (!_away) return;
        _away = false;
        // Another app took the sound meanwhile and still has it: it keeps it.
        if (_taken && _audio?.IsMusicActive != true) Take();
        Follow();
    }

    /// <summary>Lowers the music under a short sound (an achievement), then brings it back.</summary>
    public void StepBack(bool on)
    {
        if (_steppedBack == on) return;
        _steppedBack = on;
        _ = DuckAsync();
    }

    public void Dispose()
    {
        foreach (var deck in _kept.Values.Concat(_leaving).ToArray()) End(deck);
        _kept.Clear();
        if (_deck is { } current) End(current);
        _deck = null;
        GiveBack();
    }

    // ── What plays ─────────────────────────────────────────────────────────

    private MusicTrack[]? Playlist() => MusicPlaces.Playlist(_place, SourceFor, _library);
    private bool Shuffling => MusicPlaces.Shuffles(_place, SourceFor, Order, _library);
    private static string Key(MusicTrack[] list) => string.Join('\n', list.Select(t => t.DocumentId));
    /// <summary>Whether the music may be heard at all now.</summary>
    private bool Heard => _on && !_away && !_taken;

    /// <summary>Puts on the place's music, if it is not already.</summary>
    private void Follow()
    {
        var key = _playlist is { } list ? Key(list) : null;
        if (_deck is { } same && same.Key == key) { Settle(ComeBackMs); return; }
        var turn = ++_coming;
        foreach (var ringing in _leaving.ToArray()) _ = LeaveAsync(ringing, LeaveMs, end: true);
        if (_deck is { } old)
        {
            _deck = null;
            // Kept where it is for the way back; one that never started has nothing to keep.
            if (old.Started) { Keep(old); _ = LeaveAsync(old, LeaveMs, end: false); }
            else End(old);
        }
        // Whatever still fades out is waited for, but not the one that comes back.
        var sounding = _kept.Values.Concat(_leaving).Any(deck => deck.Level > 0.05f && deck.Key != key);
        if (_playlist is null || !Heard) return;
        if (sounding) _ = AfterAsync();
        else PutOn();

        async Task AfterAsync()
        {
            await Task.Delay(BreathMs);
            if (turn == _coming) PutOn();
        }
    }

    private const int KeptAtMost = 4;

    private void Keep(Deck deck)
    {
        if (_kept.TryGetValue(deck.Key, out var before) && before != deck) End(before);
        _kept[deck.Key] = deck;
        deck.Left = Stopwatch.GetTimestamp();
        // Each holds a player of the system's: the places left longest ago start over.
        while (_kept.Count > KeptAtMost && _kept.Values.Where(d => d.Level <= 0.05f).MinBy(d => d.Left) is { } oldest)
        {
            _kept.Remove(oldest.Key);
            End(oldest);
        }
    }

    /// <summary>Another deck of the same playlist may have taken its place.</summary>
    private void Unkeep(Deck deck)
    {
        if (_kept.TryGetValue(deck.Key, out var kept) && kept == deck) _kept.Remove(deck.Key);
    }

    private void PutOn()
    {
        if (_playlist is not { } list || _deck is not null || !Heard) return;
        if (_kept.Remove(Key(list), out var kept) && !kept.Gone) _deck = kept;
        else if (!Open(Shuffling ? list[_rng.Next(list.Length)] : list[0], list)) return;
        Settle(ComeBackMs);
    }

    /// <summary>Makes a deck of a track; one that cannot be read gives way to the next.</summary>
    private bool Open(MusicTrack track, MusicTrack[] list)
    {
        for (; ; track = After(track, list))
            try
            {
                IMusicVoice voice = PkforgeMusic.Find(track.DocumentId) is { } loop
                    ? new LoopVoice(_context, loop, repeats: list.Length == 1)
                    : new FileVoice(_context, track.DocumentId);
                _deck = new Deck(track, Key(list), voice);
                Wire(_deck);
                LastError = null;
                return true;
            }
            catch (Exception error) when (error is Java.Lang.Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                LastError = $"{track.Title}: {error.Message}";
                AppLog.Warn("music", LastError);
                if (++_failures >= list.Length) { _failures = 0; return false; }
            }
    }

    private void Wire(Deck deck)
    {
        deck.Voice.Due += () =>
        {
            if (deck != _deck) return;
            _failures = 0;
            Next(0);
        };
        deck.Voice.Over += broke =>
        {
            if (deck.Gone) return;
            End(deck);
            Unkeep(deck);
            if (deck != _deck) return;
            _deck = null;
            if (_playlist is not { } list) return;
            if (broke is not null)
            {
                LastError = $"{deck.Track.Title}: {broke}";
                if (deck.Age.Elapsed.TotalSeconds > 5) _failures = 0;
                // One track that broke is not tried over and over; the others are, once round.
                if (list.Length < 2 || ++_failures >= list.Length) { _failures = 0; return; }
            }
            // It ended here, or its turn to hand over came while the player was elsewhere.
            if (Open(After(deck.Track, list), list)) Settle(0);
        };
    }

    private MusicTrack After(MusicTrack? track, MusicTrack[] list)
    {
        if (!Shuffling || list.Length < 2) return list[(Array.IndexOf(list, track) + 1) % list.Length];
        var others = list.Where(t => t != track).ToArray();
        return others[_rng.Next(others.Length)];
    }

    /// <summary>The next track of the list. The old one fades out, or rings out when it ended by itself (0).</summary>
    private void Next(int fadeMs)
    {
        if (_playlist is not { } list) return;
        _coming++;
        var old = _deck;
        _deck = null;
        if (old is not null)
        {
            _leaving.Add(old);
            if (fadeMs > 0) _ = LeaveAsync(old, fadeMs, end: true);
        }
        if (Open(After(old?.Track, list), list)) Settle(0);
    }

    // ── Fades ──────────────────────────────────────────────────────────────

    /// <summary>Makes the deck do what should be heard now: come in, or fade out and wait.</summary>
    private void Settle(int ms)
    {
        if (Heard)
        {
            if (_deck is null) { if (_playlist is not null) PutOn(); return; }
            var deck = _deck;
            if (!deck.Started)
            {
                // A track that starts has its own beginning: only one that comes back fades in.
                deck.Started = true;
                deck.Age.Start();
                deck.Level = 1;
                deck.Turn++;
                Apply(deck);
            }
            else if (deck.Level < 1) _ = FadeAsync(deck, 1, ms);
            else deck.Turn++; // a fade out that had only just begun is off
            Try(deck, voice => voice.Start());
            return;
        }
        _coming++;
        ms = Math.Max(ms, AwayMs); // never a cut, even when the next track was due right now
        foreach (var ringing in _leaving.ToArray()) _ = LeaveAsync(ringing, ms, end: true);
        foreach (var kept in _kept.Values) if (kept.Level > 0) _ = LeaveAsync(kept, ms, end: false);
        if (_deck is { Started: true } playing) _ = LeaveAsync(playing, ms, end: false);
    }

    /// <summary>Fades a deck out, then ends it or leaves it paused where it is.</summary>
    private async Task LeaveAsync(Deck deck, int ms, bool end)
    {
        if (end) _leaving.Add(deck);
        if (!await FadeAsync(deck, 0, ms)) return;
        if (end) End(deck);
        else Try(deck, voice => voice.Pause());
    }

    /// <summary>Moves a deck's level by the clock; false when another fade took over.</summary>
    private async Task<bool> FadeAsync(Deck deck, float to, int ms)
    {
        var turn = ++deck.Turn;
        var from = deck.Level;
        var clock = Stopwatch.StartNew();
        while (!deck.Gone)
        {
            var along = ms <= 0 ? 1 : Math.Min(1, clock.ElapsedMilliseconds / (float)ms);
            deck.Level = from + (to - from) * along;
            Apply(deck);
            if (along >= 1) return true;
            await Task.Delay(20);
            if (turn != deck.Turn) return false;
        }
        return false;
    }

    private async Task DuckAsync()
    {
        var turn = ++_duckTurn;
        var (from, to) = (_duck, _steppedBack || _ducked ? SteppedBack : 1);
        var clock = Stopwatch.StartNew();
        while (_duck != to)
        {
            _duck = from + (to - from) * Math.Min(1, clock.ElapsedMilliseconds / (float)DuckMs);
            ApplyAll();
            await Task.Delay(20);
            if (turn != _duckTurn) return;
        }
    }

    private void ApplyAll()
    {
        if (_deck is { } deck) Apply(deck);
        foreach (var other in _leaving.Concat(_kept.Values)) if (other.Level > 0) Apply(other);
    }

    // Squared, a fade is even to the ear: a straight one stays loud and then drops.
    private void Apply(Deck deck)
    {
        var level = deck.Level * deck.Level * MusicPlaces.Gain(Volume) * _duck;
        Try(deck, voice => voice.SetVolume(level));
    }

    /// <summary>A platform player that is no longer in a state to answer is let go, never a crash.</summary>
    private bool Try(Deck deck, Action<IMusicVoice> act)
    {
        if (deck.Gone) return false;
        try { act(deck.Voice); return true; }
        catch (Java.Lang.IllegalStateException error)
        {
            LastError = $"{deck.Track.Title}: {error.Message}";
            End(deck);
            Unkeep(deck);
            if (deck == _deck) _deck = null;
            return false;
        }
    }

    private void End(Deck deck)
    {
        _leaving.Remove(deck);
        if (deck.Gone) return;
        deck.Gone = true;
        deck.Turn++;
        deck.Voice.Dispose();
    }

    // ── The other apps ─────────────────────────────────────────────────────

    private void Take()
    {
        // Refused during a call: the music waits, and Android says when it is over.
        _taken = OperatingSystem.IsAndroidVersionAtLeast(26) && _audio is not null && _focus is not null
            && _audio.RequestAudioFocus(_focus) != AudioFocusRequest.Granted;
        if (_taken) return;
        _ducked = false;
        _ = DuckAsync();
    }

    private void GiveBack()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && _audio is not null && _focus is not null) _audio.AbandonAudioFocusRequest(_focus);
    }

    private void OnFocus(AudioFocus change)
    {
        switch (change)
        {
            case AudioFocus.Gain:
                (_taken, _ducked) = (false, false);
                _ = DuckAsync();
                Follow();
                break;
            case AudioFocus.LossTransientCanDuck:
                _ducked = true;
                _ = DuckAsync();
                break;
            case AudioFocus.Loss or AudioFocus.LossTransient:
                _taken = true;
                Settle(PauseMs);
                break;
        }
    }

    private sealed class FocusListener(Action<AudioFocus> changed) : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
    {
        public void OnAudioFocusChange(AudioFocus focusChange) => MainThread.BeginInvokeOnMainThread(() => changed(focusChange));
    }
}
