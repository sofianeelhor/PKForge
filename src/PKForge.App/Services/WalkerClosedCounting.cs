using System.Text.Json;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// "Count steps with the app closed": the setting (on by default, <c>walker/background.json</c>
/// beside the walk file) and the switch that starts or stops the Android step service
/// (<c>WalkerStepService</c>) to match the walk, the setting, the sensor and the permission.
/// Off, nothing runs in the background and steps count only while PKForge is open.
/// </summary>
public static class WalkerClosedCounting
{
    public static string FilePath => Path.Combine(PokewalkerStrolls.Folder, "background.json");

    private static readonly Lock Gate = new();

    public static WalkerBackgroundSettings Settings
    {
        get
        {
            lock (Gate)
            {
                try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<WalkerBackgroundSettings>(File.ReadAllText(FilePath)) ?? new() : new(); }
                catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException) { return new(); }
            }
        }
    }

    public static void Save(WalkerBackgroundSettings settings)
    {
        lock (Gate) AtomicFile.WriteText(FilePath, JsonSerializer.Serialize(settings));
    }

    /// <summary>Whether the step service should be running now, from the files as they are.</summary>
    public static bool ShouldRun() => WalkerBackground.ShouldRun(PokewalkerStrolls.Read(), Settings, WalkerSteps.Source);

    /// <summary>
    /// Starts the step service when a walk should count with PKForge closed, stops it otherwise.
    /// Call it from the foreground (a tap, the app opening): Android lets a foreground service start
    /// only from there. Never throws: a refused start leaves counting to the open app, as before.
    /// </summary>
    public static void Sync()
    {
#if ANDROID
        try { WalkerStepService.Sync(Android.App.Application.Context, ShouldRun()); }
        catch (Exception error) when (error is Java.Lang.Exception or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("walker", "The step service could not be started or stopped", error);
        }
#endif
    }

    /// <summary>Turns the setting on or off; on also lifts a "Stop counting" tapped for this walk.</summary>
    public static void Set(bool on)
    {
        var settings = Settings;
        Save(on ? settings with { CountWhenClosed = true, StoppedFor = null } : settings with { CountWhenClosed = false });
        Sync();
    }

    /// <summary>The notification's "Stop counting": this walk counts only while PKForge is open.</summary>
    public static void StopForWalk(WalkerState state)
    {
        if (state.Walk is not { } walk) return;
        Save(Settings with { StoppedFor = walk.Started });
    }

#if ANDROID
    private sealed class NotificationPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(33) ? [(Android.Manifest.Permission.PostNotifications, true)] : [];
    }

    /// <summary>Whether Android needs the notification permission asked for (13 and later, not granted, not asked yet).</summary>
    public static bool ShouldAskNotifications =>
        OperatingSystem.IsAndroidVersionAtLeast(33) && !Settings.NotificationsAsked &&
        AndroidX.Core.Content.ContextCompat.CheckSelfPermission(Android.App.Application.Context, Android.Manifest.Permission.PostNotifications)
            != Android.Content.PM.Permission.Granted;

    /// <summary>Asks Android once; denied, the service still runs and Android shows its own short notice.</summary>
    public static async Task RequestNotificationsAsync()
    {
        Save(Settings with { NotificationsAsked = true });
        await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<NotificationPermission>());
    }
#else
    public static bool ShouldAskNotifications => false;
    public static Task RequestNotificationsAsync() => Task.CompletedTask;
#endif
}
