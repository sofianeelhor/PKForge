using System.Globalization;
using System.Text.Json;

namespace PKForge.Domain;

/// <summary>The real weather of a place, as last fetched: where it is and when it was read.</summary>
/// <param name="Snow">It was snowing there (the park draws snow as its rain).</param>
public sealed record ParkWeatherReading(string City, double Latitude, double Longitude, ParkWeather Weather, DateTimeOffset FetchedAt, bool Snow = false);

/// <summary>The real skies the Weather Watcher asks the park to show.</summary>
public enum RealSky { Sun, Rain, Snow, Storm }

/// <summary>
/// One place a city search found, or the device's own rough location: its name, the region and
/// country that tell same-named towns apart, and the exact coordinates the weather is read for.
/// </summary>
public sealed record ParkPlace(string Name, string? Region, string? Country, double Latitude, double Longitude,
    string? District = null, long? Population = null)
{
    /// <summary>"Springfield, Illinois, United States": what the player picks and the menus show.</summary>
    public string Label => string.Join(", ", new[] { Name, Region, Country }
        .Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>The coordinates, rounded the way the weather request rounds them.</summary>
    public string Coordinates => string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.00}, {Longitude:0.00}");
}

/// <summary>
/// The park's sky from the real weather (opt-in): a city the player types is looked up on
/// Open-Meteo's free geocoding (only the name is sent) and, when several towns share it, the
/// player picks theirs; then the current weather there is read from Open-Meteo's forecast (only
/// the coordinates are sent). The player may instead use the device's rough location, asked for
/// only then; it is rounded to about a kilometre and only those coordinates are sent. No key,
/// nothing else. A reading is kept for an hour; offline, the park keeps its own sky.
/// </summary>
public static class ParkRealWeather
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);

    /// <summary>How many places a city search lists at most.</summary>
    public const int SearchCount = 10;

    /// <summary>The name a device location goes by (nothing is looked up to name it).</summary>
    public const string DeviceLocationName = "My location";

    /// <summary>The geocoding request for a city name: the name (and how many answers) and nothing else.</summary>
    public static Uri GeocodeUrl(string city, int count = 1) =>
        new($"https://geocoding-api.open-meteo.com/v1/search?count={Math.Clamp(count, 1, 100)}&format=json&name={Uri.EscapeDataString(city.Trim())}");

    /// <summary>Every place a geocoding answer names, in its order (most relevant first); empty when none.</summary>
    public static IReadOnlyList<ParkPlace> ParsePlaces(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return [];
            var places = new List<ParkPlace>();
            foreach (var r in results.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object
                    || !r.TryGetProperty("latitude", out var lat) || !lat.TryGetDouble(out var latitude)
                    || !r.TryGetProperty("longitude", out var lon) || !lon.TryGetDouble(out var longitude)) continue;
                places.Add(new ParkPlace(Text(r, "name") ?? "", Text(r, "admin1"), Text(r, "country") ?? Text(r, "country_code"),
                    latitude, longitude, Text(r, "admin2"),
                    r.TryGetProperty("population", out var pop) && pop.TryGetInt64(out var population) ? population : null));
            }
            return places;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }

        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } text ? text : null;
    }

    /// <summary>
    /// The menu labels for a list of places, one per place and all different: name, region and
    /// country; then the district (county) where two share those; then a number as a last resort.
    /// </summary>
    public static IReadOnlyList<string> PlaceLabels(IReadOnlyList<ParkPlace> places)
    {
        var labels = places.Select(p => p.Label).ToArray();
        var shared = labels.GroupBy(l => l).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        for (var i = 0; i < labels.Length; i++)
            if (shared.Contains(labels[i]) && places[i].District is { Length: > 0 } district)
                labels[i] = string.Join(", ", new[] { places[i].Name, district, places[i].Region, places[i].Country }.Where(p => !string.IsNullOrWhiteSpace(p)));
        var seen = new Dictionary<string, int>();
        for (var i = 0; i < labels.Length; i++)
        {
            var count = seen[labels[i]] = seen.GetValueOrDefault(labels[i]) + 1;
            if (count > 1) labels[i] = $"{labels[i]} ({count})";
        }
        return labels;
    }

    /// <summary>A device location as a place, rounded to about a kilometre: all the weather
    /// needs, and all that is kept or sent.</summary>
    public static ParkPlace FromDevice(double latitude, double longitude) =>
        new(DeviceLocationName, null, null, Math.Round(latitude, 2), Math.Round(longitude, 2));

    /// <summary>The current-weather request for a place: its coordinates and nothing else.</summary>
    public static Uri ForecastUrl(double latitude, double longitude) =>
        new(string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.##}&longitude={longitude:0.##}&current=weather_code"));

    /// <summary>The first place a geocoding answer names, or null.</summary>
    public static (string Name, double Latitude, double Longitude)? ParsePlace(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0) return null;
            var first = results[0];
            return (first.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "", first.GetProperty("latitude").GetDouble(), first.GetProperty("longitude").GetDouble());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>The park's weather from a forecast answer's current WMO weather code, or null.</summary>
    public static ParkWeather? ParseCurrent(string json) => ParseCurrentCode(json) is { } code ? FromWmo(code) : null;

    /// <summary>A forecast answer's current WMO weather code, or null.</summary>
    public static int? ParseCurrentCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("current", out var current) && current.TryGetProperty("weather_code", out var code) && code.TryGetInt32(out var value)
                ? value : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Snow fall, snow grains and snow showers (WMO 71-77, 85, 86).</summary>
    public static bool IsSnow(int code) => code is 71 or 73 or 75 or 77 or 85 or 86;

    /// <summary>
    /// The real sky the park shows now, or null when it shows none: the player picked a sky of their
    /// own, real weather is off or its reading is too old (the park's own weather then), or the sky is
    /// only cloudy. What <see cref="SkyFor"/> draws, read for the Weather Watcher.
    /// </summary>
    public static RealSky? RealSkyShown(ParkWeather? picked, ParkWeatherReading? reading, DateTimeOffset now)
    {
        if (picked is not null || !Live(reading, now)) return null;
        if (reading!.Snow) return RealSky.Snow;
        return reading.Weather switch
        {
            ParkWeather.Sunny => RealSky.Sun,
            ParkWeather.Rain => RealSky.Rain,
            ParkWeather.Storm => RealSky.Storm,
            _ => null,
        };
    }

    // A real reading the park still follows: three hours, so a short time offline keeps it.
    private static bool Live(ParkWeatherReading? reading, DateTimeOffset now) =>
        reading is not null && now >= reading.FetchedAt && now - reading.FetchedAt < TimeSpan.FromHours(3);

    /// <summary>A WMO weather code as one of the park's four skies.</summary>
    public static ParkWeather FromWmo(int code) => code switch
    {
        0 or 1 => ParkWeather.Sunny,
        2 or 3 or 45 or 48 => ParkWeather.Cloudy,
        >= 95 => ParkWeather.Storm,
        // Drizzle, rain, snow and showers all read as rain in the park.
        _ => ParkWeather.Rain,
    };

    /// <summary>Whether a reading is still good for a city at a time.</summary>
    public static bool Fresh(ParkWeatherReading? reading, string city, DateTimeOffset now) =>
        reading is not null && string.Equals(reading.City, city.Trim(), StringComparison.OrdinalIgnoreCase)
        && now - reading.FetchedAt < CacheFor && now >= reading.FetchedAt;

    /// <summary>The sky the park shows: the player's own pick first, then a real reading that is not
    /// too old (three hours, so a short time offline keeps it), else the park's own weather.</summary>
    public static ParkWeather SkyFor(ParkWeather? picked, ParkWeatherReading? reading, DateTimeOffset now, ParkWeather fallback) =>
        picked ?? (Live(reading, now) ? reading!.Weather : fallback);
}

/// <summary>
/// The park as a screensaver: after some minutes with no input it hides its menus and runs on its
/// own, more slowly to save battery; any input wakes it.
/// </summary>
public static class ParkScreensaver
{
    /// <summary>The idle times the player can pick, in minutes (0: never).</summary>
    public static readonly int[] Choices = [0, 2, 5, 10];

    public static bool ShouldSleep(int minutes, long lastInput, long now) => minutes > 0 && now - lastInput >= minutes * 60_000L;

    /// <summary>How many timer ticks (of 16 ms) go by per drawn frame: 30 fps awake (60 while
    /// moving), 15 asleep, 6 asleep with reduced motion, 2 with motion off (life still goes on).</summary>
    public static int FrameStride(bool asleep, bool moving, int motionLevel) => !asleep ? moving ? 1 : 2 : motionLevel switch
    {
        0 => 4,
        1 => 10,
        _ => 30,
    };
}
