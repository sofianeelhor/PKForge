using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class ParkPlaceTests
{
    // The shape of an Open-Meteo geocoding answer, trimmed.
    private const string Springfields = """
        {"results":[
          {"id":4409896,"name":"Springfield","latitude":37.21533,"longitude":-93.29824,"country_code":"US","population":170188,"country":"United States","admin1":"Missouri","admin2":"Greene"},
          {"id":4250542,"name":"Springfield","latitude":39.80172,"longitude":-89.64371,"country_code":"US","population":114394,"country":"United States","admin1":"Illinois","admin2":"Sangamon"},
          {"id":1,"name":"Springfield","latitude":40.1,"longitude":-83.8,"country_code":"US","country":"United States","admin1":"Ohio","admin2":"Clark"},
          {"id":2,"name":"Springfield","latitude":39.9,"longitude":-83.9,"country_code":"US","country":"United States","admin1":"Ohio","admin2":"Clark"},
          {"id":3,"name":"Springfield","latitude":41.0,"longitude":-81.0,"country_code":"US","country":"United States","admin1":"Ohio","admin2":"Summit"},
          {"id":4,"name":"Broken"},
          {"id":5,"name":"Springfield","latitude":-43.33,"longitude":172.0,"country_code":"NZ"}
        ]}
        """;

    [Fact]
    public void Every_place_of_a_shared_name_is_listed_with_its_region_country_and_exact_coordinates()
    {
        var places = ParkRealWeather.ParsePlaces(Springfields);
        Assert.Equal(6, places.Count);
        Assert.Equal("Springfield, Missouri, United States", places[0].Label);
        Assert.Equal(39.80172, places[1].Latitude);
        Assert.Equal(-89.64371, places[1].Longitude);
        Assert.Equal(114394, places[1].Population);
        Assert.Equal("Springfield, NZ", places[5].Label);
        Assert.Equal("39.80, -89.64", places[1].Coordinates);
    }

    [Fact]
    public void Labels_are_told_apart_by_county_then_by_number()
    {
        var labels = ParkRealWeather.PlaceLabels(ParkRealWeather.ParsePlaces(Springfields));
        Assert.Equal(labels.Count, labels.Distinct().Count());
        Assert.Equal("Springfield, Illinois, United States", labels[1]);
        Assert.Equal("Springfield, Clark, Ohio, United States", labels[2]);
        Assert.Equal("Springfield, Clark, Ohio, United States (2)", labels[3]);
        Assert.Equal("Springfield, Summit, Ohio, United States", labels[4]);
    }

    [Fact]
    public void Nothing_found_or_a_broken_answer_is_an_empty_list()
    {
        Assert.Empty(ParkRealWeather.ParsePlaces("""{"generationtime_ms":0.1}"""));
        Assert.Empty(ParkRealWeather.ParsePlaces("not json"));
        Assert.Empty(ParkRealWeather.ParsePlaces("""{"results":"nope"}"""));
    }

    [Fact]
    public void A_device_location_is_rounded_to_about_a_kilometre_and_named_without_a_lookup()
    {
        var here = ParkRealWeather.FromDevice(45.764043, 4.835659);
        Assert.Equal(45.76, here.Latitude);
        Assert.Equal(4.84, here.Longitude);
        Assert.Equal(ParkRealWeather.DeviceLocationName, here.Label);
    }

    [Fact]
    public void A_picked_place_survives_a_round_trip_through_the_settings()
    {
        var place = ParkRealWeather.ParsePlaces(Springfields)[1];
        var back = System.Text.Json.JsonSerializer.Deserialize<ParkPlace>(System.Text.Json.JsonSerializer.Serialize(place));
        Assert.Equal(place, back);
    }
}
