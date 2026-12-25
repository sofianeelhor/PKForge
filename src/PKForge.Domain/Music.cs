namespace PKForge.Domain;

/// <summary>A track in the user's music library: display name + SAF document id.</summary>
public sealed record MusicTrack(string DocumentId, string Title);

/// <summary>Play order for the background music.</summary>
public enum MusicOrder { InOrder, Shuffle }

/// <summary>Where the player is: each place can have its own music. <see cref="Menus"/> is every
/// screen without music of its own; Home, the boxes and the Bank follow it until given their own.
/// Stored by name, so new places go at the end.</summary>
public enum MusicPlace { Menus, ParkDay, ParkNight, Home, Boxes, Bank }

/// <summary>What a place plays. <see cref="Default"/> is PKForge's own music (the menus' for Home, the
/// boxes and the Bank). <see cref="AllTracks"/> is the player's whole library, <see cref="Shuffle"/> the
/// same shuffled, whatever the global order; <see cref="Menus"/> is whatever the menus play.</summary>
public enum MusicSourceKind { Default, AllTracks, Tracks, Silence, Shuffle, Menus }

/// <summary>A place's music: a kind, and the chosen tracks (document ids) for <see cref="MusicSourceKind.Tracks"/>.</summary>
public sealed record MusicSource(MusicSourceKind Kind, IReadOnlyList<string> Tracks)
{
    public static readonly MusicSource Default = new(MusicSourceKind.Default, []);
    public static readonly MusicSource AllTracks = new(MusicSourceKind.AllTracks, []);
    public static readonly MusicSource Silence = new(MusicSourceKind.Silence, []);
    public static readonly MusicSource Shuffle = new(MusicSourceKind.Shuffle, []);
    public static readonly MusicSource SameAsMenus = new(MusicSourceKind.Menus, []);

    public static MusicSource Of(IEnumerable<string> tracks)
    {
        var list = tracks.Distinct().ToArray();
        return list.Length == 0 ? Default : new(MusicSourceKind.Tracks, list);
    }

    public string Serialize() => Kind switch
    {
        MusicSourceKind.AllTracks => "all",
        MusicSourceKind.Silence => "silence",
        MusicSourceKind.Shuffle => "shuffle",
        MusicSourceKind.Menus => "menus",
        MusicSourceKind.Tracks => "tracks\n" + string.Join("\n", Tracks),
        _ => "",
    };

    public static MusicSource Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return Default;
        if (text == "all") return AllTracks;
        if (text == "silence") return Silence;
        if (text == "shuffle") return Shuffle;
        if (text == "menus") return SameAsMenus;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length > 0 && lines[0] == "tracks" ? Of(lines.Skip(1)) : Default;
    }
}

public static class MusicPlaces
{
    /// <summary>The choice as it stands: tracks that all left the library count as nothing chosen.</summary>
    public static MusicSource Resolve(MusicSource source, IReadOnlyList<MusicTrack> library) =>
        source.Kind == MusicSourceKind.Tracks && !PkforgeMusic.Tracks.Concat(library).Any(t => source.Tracks.Contains(t.DocumentId))
            ? MusicSource.Default : source;

    /// <summary>What a place plays, in order; null when it is silent. Chosen tracks that left the
    /// library are skipped (none left: the place falls back as if nothing was chosen), and with no
    /// library "all tracks" are PKForge's own.</summary>
    public static MusicTrack[]? Playlist(MusicPlace place, Func<MusicPlace, MusicSource> sourceOf, IReadOnlyList<MusicTrack> library)
    {
        var source = Resolve(sourceOf(place), library);
        if (FollowsMenus(place, source)) return Playlist(MusicPlace.Menus, sourceOf, library);
        return source.Kind switch
        {
            MusicSourceKind.Silence => null,
            MusicSourceKind.Tracks => [.. PkforgeMusic.Tracks.Concat(library).Where(t => source.Tracks.Contains(t.DocumentId))],
            MusicSourceKind.AllTracks or MusicSourceKind.Shuffle => [.. library.Count > 0 ? library : PkforgeMusic.Tracks],
            _ => [PkforgeMusic.For(place)],
        };
    }

    /// <summary>Home, the boxes and the Bank have no music of their own; the park has.</summary>
    public static bool FollowsMenus(MusicPlace place, MusicSource source) => place != MusicPlace.Menus
        && (source.Kind == MusicSourceKind.Menus || source.Kind == MusicSourceKind.Default && !HasItsOwn(place));

    public static bool HasItsOwn(MusicPlace place) => place is MusicPlace.Menus or MusicPlace.ParkDay or MusicPlace.ParkNight;

    /// <summary>Whether a place shuffles its music: a Shuffle source does, following the menus'
    /// when it plays theirs; otherwise the global order decides.</summary>
    public static bool Shuffles(MusicPlace place, Func<MusicPlace, MusicSource> sourceOf, MusicOrder order, IReadOnlyList<MusicTrack> library)
    {
        var source = Resolve(sourceOf(place), library);
        if (source.Kind == MusicSourceKind.Shuffle) return true;
        if (FollowsMenus(place, source)) return Shuffles(MusicPlace.Menus, sourceOf, order, library);
        return order == MusicOrder.Shuffle;
    }

    /// <summary>
    /// What a place is set to once PKForge has music of its own, for a player who already had a
    /// library: "default" was their whole library in the menus, and the menus' music in the park.
    /// They keep hearing exactly that.
    /// </summary>
    public static MusicSource KeepOwn(MusicPlace place, MusicSource before, IReadOnlyList<MusicTrack> library) =>
        Resolve(before, library).Kind != MusicSourceKind.Default ? before : place switch
        {
            MusicPlace.Menus => MusicSource.AllTracks,
            MusicPlace.ParkDay or MusicPlace.ParkNight => MusicSource.SameAsMenus,
            _ => MusicSource.Default,
        };

    /// <summary>Music volume, 0 to 100 in steps of 10; anything else read from the preferences is clamped.
    /// It starts under the cries, the voices and the menu sounds.</summary>
    public const int DefaultVolume = 60, VolumeStep = 10;

    public static int ClampVolume(int volume) => Math.Clamp(volume, 0, 100);

    /// <summary>The next volume step up or down, clamped to 0..100.</summary>
    public static int StepVolume(int volume, int direction) =>
        ClampVolume((ClampVolume(volume) + VolumeStep / 2) / VolumeStep * VolumeStep + Math.Sign(direction) * VolumeStep);

    /// <summary>The player's gain for a volume: perceived loudness is logarithmic, so the slider
    /// follows a square curve (50 sounds about half as loud, not barely quieter); 0 is silent.</summary>
    public static float Gain(int volume)
    {
        var v = ClampVolume(volume) / 100f;
        return v * v;
    }

    /// <summary>The place's music in a few words, for the menus.</summary>
    public static string Describe(MusicPlace place, MusicSource source, IReadOnlyList<MusicTrack> library)
    {
        source = Resolve(source, library);
        switch (source.Kind)
        {
            case MusicSourceKind.Silence: return "Silence";
            case MusicSourceKind.AllTracks: return "All tracks";
            case MusicSourceKind.Shuffle: return "Shuffle";
            case MusicSourceKind.Tracks:
                var titles = PkforgeMusic.Tracks.Concat(library).Where(t => source.Tracks.Contains(t.DocumentId)).Select(t => t.Title).ToArray();
                if (titles.Length == 1) return titles[0];
                if (titles.Length > 1) return $"{titles.Length} tracks";
                break;
        }
        return FollowsMenus(place, source) ? "Same as menus" : PkforgeMusic.For(place).Title;
    }
}

/// <summary>
/// The background music player. PKForge's own tracks play until the player picks others; the files
/// they add persist as their library. Play/pause, skip, order. Each place (the menus, the park by
/// day, the park by night) can play its own tracks. Implementations own the platform's players;
/// the domain stays engine-clean.
/// </summary>
public interface IMusicPlayer
{
    /// <summary>The player's own files; PKForge's tracks are <see cref="PkforgeMusic.Tracks"/>.</summary>
    IReadOnlyList<MusicTrack> Library { get; }
    bool IsPlaying { get; }
    /// <summary>The player wants music (Play, or autostart), even where the place is silent.</summary>
    bool IsOn { get; }
    /// <summary>The place has no music.</summary>
    bool IsSilent { get; }
    /// <summary>What is playing, or paused; null in a silent place.</summary>
    MusicTrack? Current { get; }
    MusicOrder Order { get; }
    MusicPlace Place { get; }

    /// <summary>Adds tracks from user-picked documents; returns how many were added.</summary>
    int Add(IReadOnlyList<PickedDocument> documents);
    void Clear();

    void Play();
    void Pause();
    void Skip();
    /// <summary>Whether the place has another track to skip to.</summary>
    bool CanSkip { get; }
    /// <summary>Sets play order and persists it.</summary>
    void SetOrder(MusicOrder order);
    /// <summary>Whether the music starts with the app.</summary>
    void SetAutostart(bool on);
    bool Autostart { get; }

    MusicSource SourceFor(MusicPlace place);
    /// <summary>Sets and persists a place's music; heard at once when the player is there.</summary>
    void SetSource(MusicPlace place, MusicSource source);
    /// <summary>The player moved: the music fades to that place's, or carries on when it is the same.</summary>
    void EnterPlace(MusicPlace place);

    /// <summary>Music volume 0..100, persisted; <see cref="SetVolume"/> is heard at once.</summary>
    int Volume { get; }
    void SetVolume(int volume);
}
