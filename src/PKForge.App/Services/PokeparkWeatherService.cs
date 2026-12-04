using System.Text.Json;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// The park's real weather, opt-in and off by default. The player types a city, which is looked
/// up on Open-Meteo (the name only); when several towns share the name they pick theirs, and its
/// exact coordinates are kept. Or they use the device's rough location, asked for only on that tap
/// and rounded to about a kilometre. The current weather is then read for those coordinates only.
/// Nothing else is ever sent. A reading is kept for an hour; any failure (offline, unknown city,
/// no location) is silent and the park keeps its own sky.
/// </summary>
/// <remarks>
/// Before places were picked, only a city name was kept (<see cref="CityKey"/>): such a setting
/// keeps working as it did, the first match of the name, until the player picks a place.
/// </remarks>
public sealed class PokeparkWeatherService
{
    private const string CityKey = "pkforge.pokepark.weather.city.v1";
    private const string PlaceKey = "pkforge.pokepark.weather.place.v1";
    private const string ReadingKey = "pkforge.pokepark.weather.reading.v1";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private int _busy;

    /// <summary>The place picked from a search or the device location; null when real weather
    /// is off or only an older city name is kept.</summary>
    public ParkPlace? Place
    {
        get
        {
            try { return Preferences.Default.Get<string?>(PlaceKey, null) is { Length: > 0 } json ? JsonSerializer.Deserialize<ParkPlace>(json) : null; }
            catch (JsonException) { return null; }
        }
    }

    /// <summary>What the park follows, as the menus show it ("Springfield, Illinois, United States",
    /// "My location", or an older bare city name); null when real weather is off.</summary>
    public string? City => Place?.Label ?? (Preferences.Default.Get<string?>(CityKey, null) is { Length: > 0 } city ? city : null);

    /// <summary>Follows a picked place: its exact coordinates from now on.</summary>
    public void SetPlace(ParkPlace place)
    {
        Preferences.Default.Set(PlaceKey, JsonSerializer.Serialize(place));
        Preferences.Default.Set(CityKey, place.Label);
        AppLog.Info("pokepark", place.Name == ParkRealWeather.DeviceLocationName
            ? "Real weather follows the device's rough location"
            : $"Real weather follows {place.Label}");
    }

    /// <summary>Real weather off: the place, the name and the last reading are forgotten.</summary>
    public void TurnOff()
    {
        Preferences.Default.Remove(PlaceKey);
        Preferences.Default.Remove(CityKey);
        Preferences.Default.Remove(ReadingKey);
    }

    /// <summary>The places a typed name may mean (only the name is sent); null when the search
    /// could not be made (offline), empty when nothing matches.</summary>
    public async Task<IReadOnlyList<ParkPlace>?> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        try
        {
            var places = ParkRealWeather.ParsePlaces(await Http.GetStringAsync(ParkRealWeather.GeocodeUrl(query, ParkRealWeather.SearchCount), cancellationToken));
            AppLog.Info("pokepark", $"City search found {places.Count} place(s)");
            return places;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or OperationCanceledException) { return null; }
    }

    /// <summary>The last reading kept, whatever its age.</summary>
    public ParkWeatherReading? Reading
    {
        get
        {
            try { return Preferences.Default.Get<string?>(ReadingKey, null) is { } json ? JsonSerializer.Deserialize<ParkWeatherReading>(json) : null; }
            catch (JsonException) { return null; }
        }
        private set => Preferences.Default.Set(ReadingKey, JsonSerializer.Serialize(value));
    }

    /// <summary>The reading the park should use now (null when off or none yet). A reading made for
    /// other coordinates than the picked place's (an older, name-only reading) does not count.</summary>
    public ParkWeatherReading? Current => City is { } city && Reading is { } reading && Matches(reading, city, Place) ? reading : null;

    private static bool Matches(ParkWeatherReading reading, string city, ParkPlace? place) =>
        string.Equals(reading.City, city, StringComparison.OrdinalIgnoreCase)
        && (place is null || (Math.Abs(reading.Latitude - place.Latitude) < 0.005 && Math.Abs(reading.Longitude - place.Longitude) < 0.005));

    /// <summary>Reads the weather again when it is on and the kept reading is over an hour old.
    /// Returns the reading, or null when off or it could not be read.</summary>
    public async Task<ParkWeatherReading?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (City is not { } city) return null;
        var place = Place;
        if (Current is { } current && ParkRealWeather.Fresh(current, city, DateTimeOffset.Now)) return current;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return Current;
        try
        {
            double latitude, longitude;
            if (place is not null) (latitude, longitude) = (place.Latitude, place.Longitude);
            else if (Current is { } known) (latitude, longitude) = (known.Latitude, known.Longitude);
            else
            {
                // An older setting: the name alone, its first match, as before.
                var found = ParkRealWeather.ParsePlaces(await Http.GetStringAsync(ParkRealWeather.GeocodeUrl(city), cancellationToken));
                if (found.Count == 0) return null;
                (latitude, longitude) = (found[0].Latitude, found[0].Longitude);
            }
            if (ParkRealWeather.ParseCurrentCode(await Http.GetStringAsync(ParkRealWeather.ForecastUrl(latitude, longitude), cancellationToken)) is not { } code) return null;
            var weather = ParkRealWeather.FromWmo(code);
            var reading = new ParkWeatherReading(city, latitude, longitude, weather, DateTimeOffset.Now, ParkRealWeather.IsSnow(code));
            Reading = reading;
            AppLog.Info("pokepark", $"Real weather: {weather}");
            return reading;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or OperationCanceledException) { return null; }
        finally { Volatile.Write(ref _busy, 0); }
    }

    /// <summary>
    /// The device's rough (network) location, for the player who tapped "Use my device location":
    /// the coarse-location permission is asked for here and only here. Null when refused, off, or
    /// not found within a few seconds. Rounded to about a kilometre before anything else sees it.
    /// </summary>
    public static async Task<ParkPlace?> LocateAsync()
    {
#if ANDROID
        try
        {
            var status = await Permissions.CheckStatusAsync<CoarseLocation>();
            if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<CoarseLocation>();
            if (status != PermissionStatus.Granted)
            {
                AppLog.Info("pokepark", "Device location refused");
                return null;
            }
            var location = await Platforms.Android.CoarseLocator.FindAsync(TimeSpan.FromSeconds(8));
            if (location is not { } at) { AppLog.Info("pokepark", "Device location not found"); return null; }
            return ParkRealWeather.FromDevice(at.Latitude, at.Longitude);
        }
        catch (Exception e) when (e is PermissionException or InvalidOperationException or Java.Lang.Exception)
        {
            AppLog.Info("pokepark", $"Device location failed: {e.GetType().Name}");
            return null;
        }
#else
        await Task.CompletedTask;
        return null;
#endif
    }

#if ANDROID
    /// <summary>Only the coarse (about a kilometre) location: MAUI's own location permission
    /// would ask for the precise one too.</summary>
    private sealed class CoarseLocation : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            [(global::Android.Manifest.Permission.AccessCoarseLocation, true)];
    }
#endif
}
