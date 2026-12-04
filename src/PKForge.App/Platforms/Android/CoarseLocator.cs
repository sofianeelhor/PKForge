using Android.Content;
using Android.Locations;

namespace PKForge.App.Platforms.Android;

/// <summary>
/// One rough fix from the network provider (cell towers, Wi-Fi), for the park's real weather:
/// a recent last-known fix when there is one, otherwise one fresh fix with a timeout. Needs only
/// the coarse-location permission, which the caller has already been granted. No GPS, no updates
/// kept running, nothing stored here.
/// </summary>
internal static class CoarseLocator
{
    private static readonly TimeSpan RecentEnough = TimeSpan.FromHours(3);

    public static async Task<(double Latitude, double Longitude)?> FindAsync(TimeSpan timeout)
    {
        var context = global::Android.App.Application.Context;
        if (context.GetSystemService(Context.LocationService) is not LocationManager manager) return null;
        var providers = new List<string> { LocationManager.NetworkProvider, LocationManager.PassiveProvider };
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) providers.Insert(0, LocationManager.FusedProvider);

        global::Android.Locations.Location? best = null;
        foreach (var provider in providers)
        {
            try
            {
                if (manager.GetLastKnownLocation(provider) is { } fix && (best is null || fix.Time > best.Time)) best = fix;
            }
            catch (Java.Lang.Exception) { }
        }
        var now = Java.Lang.JavaSystem.CurrentTimeMillis();
        if (best is not null && now - best.Time < (long)RecentEnough.TotalMilliseconds) return (best.Latitude, best.Longitude);

        if (OperatingSystem.IsAndroidVersionAtLeast(30) && manager.IsProviderEnabled(LocationManager.NetworkProvider))
        {
            var found = new TaskCompletionSource<global::Android.Locations.Location?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel = new global::Android.OS.CancellationSignal();
            manager.GetCurrentLocation(LocationManager.NetworkProvider, cancel, context.MainExecutor!, new Consumer(found));
            var done = await Task.WhenAny(found.Task, Task.Delay(timeout));
            if (done == found.Task && found.Task.Result is { } fresh) return (fresh.Latitude, fresh.Longitude);
            cancel.Cancel();
        }
        // An older fix still beats none: the weather of a town is the same a few hours later.
        return best is null ? null : (best.Latitude, best.Longitude);
    }

    private sealed class Consumer(TaskCompletionSource<global::Android.Locations.Location?> found) : Java.Lang.Object, Java.Util.Functions.IConsumer
    {
        public void Accept(Java.Lang.Object? t) => found.TrySetResult(t as global::Android.Locations.Location);
    }
}
