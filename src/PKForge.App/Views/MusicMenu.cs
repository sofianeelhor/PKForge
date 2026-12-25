using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// Background music, the same menu from Home and from the Poképark's options: play/pause, skip,
/// the music of each place (PKForge's own, or the player's files), the library, order, autostart.
/// </summary>
public static class MusicMenu
{
    internal static readonly (MusicPlace Place, string Name, string Detail)[] Places =
    [
        (MusicPlace.Menus, "Menus", "Everywhere without its own music."),
        (MusicPlace.Home, "Home", ""),
        (MusicPlace.Boxes, "Boxes", ""),
        (MusicPlace.Bank, "Bank", ""),
        (MusicPlace.ParkDay, "Park by day", "Morning and afternoon."),
        (MusicPlace.ParkNight, "Park by night", "Evening and night."),
    ];

    public static async Task ShowAsync(Grid host, Action<string> status)
    {
        var music = IPlatformApplication.Current?.Services.GetService<IMusicPlayer>();
        if (music is null) return;
        string? last = null;

        while (true)
        {
            var order = music.Order == MusicOrder.Shuffle ? "Shuffle" : "In order";
            var auto = music.Autostart ? "ON" : "OFF";
            var message = music.IsPlaying && music.Current is { } track ? $"Playing: {track.Title}"
                : music.IsOn && music.IsSilent ? $"Silence here ({PlaceName(music.Place)})."
                : "";
            if (music is Platforms.Android.MusicPlayer { LastError: { } error })
                message = $"{message}\nLast error: {error}".Trim();
            PadOption[] options =
            [
                new(music.IsOn ? "Pause" : "Play", IconPath: music.IsOn ? "pause" : "play"),
                .. music.CanSkip ? new PadOption[] { new("Skip to next track", IconPath: "skip") } : [],
                new($"Volume: {music.Volume}%", IconPath: "music"),
                .. Places.Select(p => new PadOption($"{p.Name}: {MusicPlaces.Describe(p.Place, music.SourceFor(p.Place), music.Library)}",
                    IconPath: p.Place switch
                    {
                        MusicPlace.ParkDay or MusicPlace.ParkNight => "park",
                        MusicPlace.Boxes => "box",
                        MusicPlace.Bank => "bank",
                        _ => "music",
                    }, Detail: p.Detail)),
                new($"Add music files ({music.Library.Count})", IconPath: "folder"),
                .. music.Library.Count > 0
                    ? new PadOption[] { new("Clear library", IconPath: "delete", Detail: "Your audio files stay on the device.") }
                    : [],
                new($"Order: {order}", IconPath: "shuffle"),
                new($"Autostart: {auto}", IconPath: "settings", Detail: "When PKForge opens."),
            ];
            // Rows come and go and their values change: the cursor goes back to the same one by its name.
            var start = Math.Max(0, Array.FindIndex(options, o => Row(o.Label) == last));
            var choice = await PadMenu.ShowAtAsync(host, "Background music", message, start, options);
            last = choice is null ? null : Row(choice);
            if (Places.FirstOrDefault(p => choice?.StartsWith(p.Name + ": ", StringComparison.Ordinal) == true) is { Name: not null } place)
            {
                await PickAsync(host, music, place.Place, status);
                continue;
            }
            switch (choice)
            {
                case var v when v?.StartsWith("Volume: ", StringComparison.Ordinal) == true:
                    await VolumeAsync(host, music);
                    break;
                case "Play": music.Play(); break;
                case "Pause": music.Pause(); break;
                case "Skip to next track": music.Skip(); break;
                case var add when add?.StartsWith("Add music files", StringComparison.Ordinal) == true:
                    await AddAsync(music, status);
                    break;
                case "Clear library": await ClearAsync(host, music); break;
                case var o when o?.StartsWith("Order: ", StringComparison.Ordinal) == true:
                    music.SetOrder(music.Order == MusicOrder.InOrder ? MusicOrder.Shuffle : MusicOrder.InOrder);
                    break;
                case var a when a?.StartsWith("Autostart: ", StringComparison.Ordinal) == true:
                    music.SetAutostart(!music.Autostart);
                    break;
                default:
                    return;
            }
        }
    }

    private static async Task AddAsync(IMusicPlayer music, Action<string> status)
    {
        var picker = IPlatformApplication.Current?.Services.GetService<IDocumentPicker>();
        if (picker is null) return;
        var documents = await picker.PickManyAsync();
        if (documents.Count == 0) return;
        var added = music.Add(documents);
        status(added > 0 ? $"Added {Words.Count(added, "track")} to the music library." : "Those files are already in the library.");
    }

    private static async Task ClearAsync(Grid host, IMusicPlayer music)
    {
        if (await PadMenu.ConfirmAsync(host, "Clear music library?", "Your audio files stay on the device.", "Clear")) music.Clear();
    }

    /// <summary>The player's own files: adds some; once there are, they can all go too.</summary>
    internal static async Task FilesAsync(Grid host, IMusicPlayer music, Action<string> status)
    {
        if (music.Library.Count == 0) { await AddAsync(music, status); return; }
        var choice = await PadMenu.ShowAsync(host, "Music files", null,
            new PadOption("Add music files", IconPath: "folder"), new PadOption("Clear library", IconPath: "delete", Detail: "Your audio files stay on the device."));
        if (choice == "Add music files") await AddAsync(music, status);
        else if (choice == "Clear library") await ClearAsync(host, music);
    }

    private static string Row(string label) => label.Split(':', '(')[0];

    /// <summary>A screen with music of its own came to the front.</summary>
    public static void Enter(MusicPlace place) =>
        IPlatformApplication.Current?.Services.GetService<IMusicPlayer>()?.EnterPlace(place);

    /// <summary>That screen left: the menus' music takes over, unless the next screen already
    /// claimed the music (pages can appear before the previous one disappears).</summary>
    public static void Leave(MusicPlace place)
    {
        if (IPlatformApplication.Current?.Services.GetService<IMusicPlayer>() is { } music && music.Place == place)
            music.EnterPlace(MusicPlace.Menus);
    }

    private static string PlaceName(MusicPlace place) => Places.First(p => p.Place == place).Name.ToLowerInvariant();

    /// <summary>
    /// The volume in steps of 10: picking one is heard at once and keeps the menu open on it, so
    /// the player can try a few; B goes back.
    /// </summary>
    private static async Task VolumeAsync(Grid host, IMusicPlayer music)
    {
        var steps = Enumerable.Range(0, 100 / MusicPlaces.VolumeStep + 1).Select(i => 100 - i * MusicPlaces.VolumeStep).ToArray();
        while (true)
        {
            var current = MusicPlaces.StepVolume(music.Volume, 0);
            var options = steps.Select(v => new PadOption($"{v}%", IconPath: v == current ? "legal" : "music",
                Detail: v == 0 ? "Muted." : null)).ToArray();
            var choice = await PadMenu.ShowAtAsync(host, "Music volume", "",
                Array.IndexOf(steps, current), options);
            if (choice is null || !int.TryParse(choice.TrimEnd('%'), out var volume)) return;
            music.SetVolume(volume);
        }
    }

    /// <summary>
    /// A place's music: PKForge's own, the menus', every track, silence, or the tracks ticked in the
    /// list (PKForge's, then the player's). Ticking a track keeps the menu open on it, so several can
    /// be ticked in a row; B goes back.
    /// </summary>
    internal static async Task PickAsync(Grid host, IMusicPlayer music, MusicPlace place, Action<string> status)
    {
        var (_, name, detail) = Places.First(p => p.Place == place);
        var start = 0;
        while (true)
        {
            var library = music.Library;
            var source = MusicPlaces.Resolve(music.SourceFor(place), library);
            MusicTrack[] tracks = [.. PkforgeMusic.Tracks, .. library];
            var titles = UniqueTitles(tracks);
            var ticked = source.Kind == MusicSourceKind.Tracks ? source.Tracks.ToHashSet() : [];
            PadOption Option(string label, bool on, string icon, string? optionDetail = null) =>
                new(label, IconPath: on ? "legal" : icon, Detail: optionDetail);
            var options = new List<PadOption>
            {
            };
            if (MusicPlaces.HasItsOwn(place))
                options.Add(Option("Default", source.Kind == MusicSourceKind.Default, "music", PkforgeMusic.For(place).Title));
            if (place != MusicPlace.Menus)
                options.Add(Option("Same as menus", MusicPlaces.FollowsMenus(place, source), "music"));
            options.Add(Option("All tracks", source.Kind == MusicSourceKind.AllTracks, "music", library.Count > 0 ? "Your whole library." : null));
            options.Add(Option("Shuffle", source.Kind == MusicSourceKind.Shuffle, "shuffle", ""));
            options.Add(Option("Silence", source.Kind == MusicSourceKind.Silence, "close", "No music here."));
            for (var i = 0; i < tracks.Length; i++)
                options.Add(Option(titles[i], ticked.Contains(tracks[i].DocumentId), "music"));
            var message = $"{detail} Tick one or more tracks.".Trim();
            var choice = await PadMenu.ShowAtAsync(host, $"Music: {name}", message, start, options.ToArray());
            if (choice is null) return;
            start = Math.Max(0, options.FindIndex(o => o.Label == choice));
            var track = Array.IndexOf(titles, choice);
            if (track >= 0)
            {
                var id = tracks[track].DocumentId;
                music.SetSource(place, MusicSource.Of(ticked.Contains(id) ? ticked.Where(t => t != id) : ticked.Append(id)));
                continue;
            }
            music.SetSource(place, choice switch
            {
                "Silence" => MusicSource.Silence,
                "Shuffle" => MusicSource.Shuffle,
                "All tracks" => MusicSource.AllTracks,
                "Same as menus" when MusicPlaces.HasItsOwn(place) => MusicSource.SameAsMenus,
                _ => MusicSource.Default,
            });
            status($"{name}: {MusicPlaces.Describe(place, music.SourceFor(place), library)}.");
            return;
        }
    }

    // Menu entries are told apart by their label: two files with one title get a number.
    private static string[] UniqueTitles(IReadOnlyList<MusicTrack> library)
    {
        var seen = new Dictionary<string, int>();
        var titles = new string[library.Count];
        for (var i = 0; i < library.Count; i++)
        {
            var title = library[i].Title;
            seen[title] = seen.GetValueOrDefault(title) + 1;
            titles[i] = seen[title] == 1 && title is not ("Default" or "All tracks" or "Same as menus" or "Silence" or "Shuffle") ? title : $"{title} ({seen[title]})";
        }
        return titles;
    }
}
