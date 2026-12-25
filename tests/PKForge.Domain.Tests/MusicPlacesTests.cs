using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class MusicPlacesTests
{
    private static readonly MusicTrack[] Library = [new("a", "Route 1"), new("b", "Lavender Town"), new("c", "Ecruteak")];

    private static string[]? Playlist(MusicPlace place, Dictionary<MusicPlace, MusicSource>? sources = null, MusicTrack[]? library = null) =>
        MusicPlaces.Playlist(place, p => (sources ?? []).GetValueOrDefault(p, MusicSource.Default), library ?? Library)?.Select(t => t.Title).ToArray();

    [Theory]
    [InlineData(MusicPlace.Menus, "Someone's PC")]
    [InlineData(MusicPlace.Home, "Someone's PC")]
    [InlineData(MusicPlace.Boxes, "Someone's PC")]
    [InlineData(MusicPlace.Bank, "Someone's PC")]
    [InlineData(MusicPlace.ParkDay, "Our Cozy Place (Day)")]
    [InlineData(MusicPlace.ParkNight, "Our Cozy Place (Night)")]
    public void Every_place_starts_on_PKForge_s_own_music_with_or_without_a_library(MusicPlace place, string title)
    {
        Assert.Equal([title], Playlist(place)!);
        Assert.Equal([title], Playlist(place, library: [])!);
    }

    [Fact]
    public void Each_place_can_have_its_own_tracks_or_silence()
    {
        var sources = new Dictionary<MusicPlace, MusicSource>
        {
            [MusicPlace.Menus] = MusicSource.Silence,
            [MusicPlace.ParkDay] = MusicSource.Of(["c", "a", PkforgeMusic.CozyDay.Track.DocumentId]),
            [MusicPlace.ParkNight] = MusicSource.AllTracks,
        };
        Assert.Null(Playlist(MusicPlace.Menus, sources));
        Assert.Null(Playlist(MusicPlace.Bank, sources));
        Assert.Equal(["Our Cozy Place (Day)", "Route 1", "Ecruteak"], Playlist(MusicPlace.ParkDay, sources)!);
        Assert.Equal(["Route 1", "Lavender Town", "Ecruteak"], Playlist(MusicPlace.ParkNight, sources)!);
        sources[MusicPlace.ParkNight] = MusicSource.SameAsMenus;
        Assert.Null(Playlist(MusicPlace.ParkNight, sources));
    }

    [Fact]
    public void Tracks_that_left_the_library_fall_back_on_the_default()
    {
        var sources = new Dictionary<MusicPlace, MusicSource>
        {
            [MusicPlace.Menus] = MusicSource.Of(["b"]),
            [MusicPlace.ParkDay] = MusicSource.Of(["gone"]),
            [MusicPlace.Bank] = MusicSource.Of(["gone"]),
        };
        Assert.Equal(["Our Cozy Place (Day)"], Playlist(MusicPlace.ParkDay, sources)!);
        Assert.Equal(["Lavender Town"], Playlist(MusicPlace.Bank, sources)!);
    }

    [Fact]
    public void A_player_with_a_library_keeps_hearing_what_they_heard()
    {
        // Before PKForge had music: the whole library in the menus, and the park followed them.
        MusicSource Kept(MusicPlace place) => MusicPlaces.KeepOwn(place, MusicSource.Of(["gone"]), Library);
        Assert.All(Enum.GetValues<MusicPlace>(), place => Assert.Equal(MusicPlaces.KeepOwn(place, MusicSource.Default, Library).Kind, Kept(place).Kind));
        foreach (var place in Enum.GetValues<MusicPlace>())
            Assert.Equal(["Route 1", "Lavender Town", "Ecruteak"], MusicPlaces.Playlist(place, Kept, Library)!.Select(t => t.Title));
        Assert.Equal(MusicSourceKind.Silence, MusicPlaces.KeepOwn(MusicPlace.ParkDay, MusicSource.Silence, Library).Kind);
    }

    [Fact]
    public void Sources_survive_a_round_trip_through_the_preferences()
    {
        foreach (var source in new[] { MusicSource.Default, MusicSource.AllTracks, MusicSource.Silence, MusicSource.Shuffle, MusicSource.SameAsMenus, MusicSource.Of(["a", "c"]) })
        {
            var back = MusicSource.Parse(source.Serialize());
            Assert.Equal(source.Kind, back.Kind);
            Assert.Equal(source.Tracks, back.Tracks);
        }
        Assert.Equal(MusicSourceKind.Default, MusicSource.Of([]).Kind);
    }

    [Fact]
    public void A_place_says_what_it_plays()
    {
        Assert.Equal("Someone's PC", MusicPlaces.Describe(MusicPlace.Menus, MusicSource.Default, Library));
        Assert.Equal("Same as menus", MusicPlaces.Describe(MusicPlace.Bank, MusicSource.Default, Library));
        Assert.Equal("Our Cozy Place (Day)", MusicPlaces.Describe(MusicPlace.ParkDay, MusicSource.Default, Library));
        Assert.Equal("Same as menus", MusicPlaces.Describe(MusicPlace.ParkDay, MusicSource.SameAsMenus, Library));
        Assert.Equal("Same as menus", MusicPlaces.Describe(MusicPlace.Boxes, MusicSource.Of(["gone"]), Library));
        Assert.Equal("Ecruteak", MusicPlaces.Describe(MusicPlace.ParkNight, MusicSource.Of(["c"]), Library));
        Assert.Equal("2 tracks", MusicPlaces.Describe(MusicPlace.Home, MusicSource.Of(["c", PkforgeMusic.CozyNight.Track.DocumentId]), Library));
    }

    [Fact]
    public void A_shuffle_place_plays_the_whole_library_shuffled_whatever_the_order()
    {
        var sources = new Dictionary<MusicPlace, MusicSource> { [MusicPlace.Boxes] = MusicSource.Shuffle };
        MusicSource Of(MusicPlace p) => sources.GetValueOrDefault(p, MusicSource.Default);
        Assert.Equal(3, Playlist(MusicPlace.Boxes, sources)!.Length);
        Assert.True(MusicPlaces.Shuffles(MusicPlace.Boxes, Of, MusicOrder.InOrder, Library));
        Assert.False(MusicPlaces.Shuffles(MusicPlace.Home, Of, MusicOrder.InOrder, Library));
        Assert.True(MusicPlaces.Shuffles(MusicPlace.Home, Of, MusicOrder.Shuffle, Library));
        sources[MusicPlace.Menus] = MusicSource.Shuffle;
        Assert.True(MusicPlaces.Shuffles(MusicPlace.Bank, Of, MusicOrder.InOrder, Library));
        Assert.False(MusicPlaces.Shuffles(MusicPlace.ParkDay, Of, MusicOrder.InOrder, Library));
        Assert.Equal("Shuffle", MusicPlaces.Describe(MusicPlace.Boxes, MusicSource.Shuffle, Library));
    }

    [Fact]
    public void Volume_steps_by_ten_within_bounds_and_full_volume_is_unchanged()
    {
        Assert.Equal(1f, MusicPlaces.Gain(100));
        Assert.Equal(0f, MusicPlaces.Gain(0));
        Assert.Equal(0.25f, MusicPlaces.Gain(50));
        Assert.Equal(100, MusicPlaces.StepVolume(100, 1));
        Assert.Equal(0, MusicPlaces.StepVolume(0, -1));
        Assert.Equal(70, MusicPlaces.StepVolume(80, -1));
        Assert.Equal(40, MusicPlaces.StepVolume(33, 1));
        Assert.Equal(100, MusicPlaces.ClampVolume(250));
    }
}
