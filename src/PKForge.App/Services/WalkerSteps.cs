using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// The phone's own pedometer: Android's hardware step counter (<c>TYPE_STEP_COUNTER</c>), cumulative
/// since boot. The counter is read when the Pokéwalker opens (and every 30 s while it is open) and
/// on every widget refresh; during a walk counted with the app closed, the step service
/// (<c>WalkerStepService</c>) also holds it, batched, and its readings serve the widget it refreshes. Each read prefers the wakeup counter (its batched
/// steps arrive with the screen off), asks for no batching and a flush, also listens to the step
/// detector, and waits up to <see cref="ReadTimeout"/> for the counter's own value instead of the
/// value Android replays on registration. While the Pokéwalker is open the counter and detector stay
/// registered (<see cref="Hold"/>). Nothing leaves the device.
/// </summary>
public static class WalkerSteps
{
    /// <summary>How long a read waits for the counter at most.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

#if ANDROID
    private sealed class ActivityPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(29) ? [(Android.Manifest.Permission.ActivityRecognition, true)] : [];
    }

    private static Android.Hardware.SensorManager? Manager =>
        Android.App.Application.Context.GetSystemService(Android.Content.Context.SensorService) as Android.Hardware.SensorManager;

    /// <summary>The wakeup step counter when the device has one, else the plain one.</summary>
    internal static Android.Hardware.Sensor? Sensor =>
        Manager?.GetDefaultSensor(Android.Hardware.SensorType.StepCounter, true) ?? Manager?.GetDefaultSensor(Android.Hardware.SensorType.StepCounter);

    private static Android.Hardware.Sensor? Detector =>
        Manager?.GetDefaultSensor(Android.Hardware.SensorType.StepDetector, true) ?? Manager?.GetDefaultSensor(Android.Hardware.SensorType.StepDetector);

    public static bool HasSensor => Sensor is not null;

    private static readonly Lazy<long?> BootCount = new(() =>
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(24)) return null;
        try
        {
            var count = Android.Provider.Settings.Global.GetInt(Android.App.Application.Context.ContentResolver,
                Android.Provider.Settings.Global.BootCount, -1);
            return count >= 0 ? count : null;
        }
        catch (Java.Lang.Exception) { return null; }
    });

    /// <summary>
    /// The boot the counter's readings belong to (Android's boot count, 7+; null when unknown): what
    /// tells a restart from a stale lower reading (<see cref="WalkerRules.Count"/>). Read once: a
    /// restart ends the process, so it never changes while PKForge runs.
    /// </summary>
    public static long? Boot => BootCount.Value;

    // The step service's last reading and when it came (elapsed realtime, ms): the widget it
    // refreshes reuses it instead of registering its own listener and waiting for a flush.
    private static long _recent = -1, _recentAt;

    /// <summary>Called by the step service on each batch.</summary>
    internal static void Heard(long reading)
    {
        Interlocked.Exchange(ref _recentAt, Android.OS.SystemClock.ElapsedRealtime());
        Interlocked.Exchange(ref _recent, reading);
    }

    /// <summary>The step service's reading when it is at most <paramref name="age"/> old, else null.</summary>
    public static long? Recent(TimeSpan age) =>
        Interlocked.Read(ref _recent) is var reading and >= 0 &&
        Android.OS.SystemClock.ElapsedRealtime() - Interlocked.Read(ref _recentAt) <= age.TotalMilliseconds ? reading : null;

    /// <summary>Whether the physical activity permission is granted; safe from any thread (the widget's too).</summary>
    public static bool IsAllowed =>
        !OperatingSystem.IsAndroidVersionAtLeast(29) ||
        AndroidX.Core.Content.ContextCompat.CheckSelfPermission(Android.App.Application.Context, Android.Manifest.Permission.ActivityRecognition)
            == Android.Content.PM.Permission.Granted;

    public static async Task<bool> RequestAsync() =>
        await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<ActivityPermission>()) == PermissionStatus.Granted;

    /// <summary>
    /// The counter's current value (steps since boot), or null when it gave nothing in time.
    /// On registration Android first replays the last value it holds, possibly old; the counter's
    /// own events (batched in hardware) come later. So the read asks for a flush and keeps the
    /// highest value seen (the counter only goes up between reboots) until a fresh event or the
    /// flush's end, or <paramref name="timeout"/>. It never answers 0 for "no answer".
    /// </summary>
    public static async Task<long?> ReadAsync(TimeSpan timeout)
    {
        if (Manager is not { } manager || Sensor is not { } sensor || !IsAllowed) return null;
        var listener = new Listener(Android.OS.SystemClock.ElapsedRealtimeNanos());
        // Batching period 0: every event is delivered as it happens.
        if (!manager.RegisterListener(listener, sensor, Android.Hardware.SensorDelay.Normal, 0)) return null;
        // The step detector too: a step taken during the read makes the counter report at once.
        if (Detector is { } detector) manager.RegisterListener(listener, detector, Android.Hardware.SensorDelay.Normal, 0);
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24)) manager.Flush(listener);
            await Task.WhenAny(listener.Done.Task, Task.Delay(timeout)).ConfigureAwait(false);
            if (listener.Done.Task.IsCompleted) await Task.Delay(300).ConfigureAwait(false); // the tail of a batch
            return listener.Best;
        }
        finally { manager.UnregisterListener(listener); }
    }

    private sealed class Listener(long registered) : Java.Lang.Object, Android.Hardware.ISensorEventListener2
    {
        private long _best = -1;
        public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public long? Best => Interlocked.Read(ref _best) is var best and >= 0 ? best : null;

        public void OnAccuracyChanged(Android.Hardware.Sensor? sensor, Android.Hardware.SensorStatus accuracy) { }

        public void OnSensorChanged(Android.Hardware.SensorEvent? e)
        {
            if (e?.Values is not { Count: > 0 } values || e.Sensor?.Type != Android.Hardware.SensorType.StepCounter) return;
            var value = (long)values[0];
            long seen;
            while (value > (seen = Interlocked.Read(ref _best)) && Interlocked.CompareExchange(ref _best, value, seen) != seen) { }
            // An event stamped after we registered is the counter itself, not the replayed value.
            if (e.Timestamp >= registered) Done.TrySetResult();
        }

        public void OnFlushCompleted(Android.Hardware.Sensor? sensor) => Done.TrySetResult();
    }

    /// <summary>
    /// Keeps the counter and the detector registered (no batching) while the Pokéwalker is open, so
    /// steps taken with it on screen are counted even on a device where nothing else holds the
    /// counter. Dispose to let go; nothing stays registered once the screen closes.
    /// </summary>
    public static IDisposable Hold()
    {
        if (Manager is not { } manager || Sensor is not { } sensor || !IsAllowed) return new Released(null, null);
        var listener = new Listener(long.MaxValue);
        manager.RegisterListener(listener, sensor, Android.Hardware.SensorDelay.Normal, 0);
        if (Detector is { } detector) manager.RegisterListener(listener, detector, Android.Hardware.SensorDelay.Normal, 0);
        return new Released(manager, listener);
    }

    private sealed class Released(Android.Hardware.SensorManager? manager, Listener? listener) : IDisposable
    {
        public void Dispose()
        {
            if (listener is not null) manager?.UnregisterListener(listener);
        }
    }
#else
    public static bool HasSensor => false;
    public static long? Boot => null;
    public static bool IsAllowed => false;
    public static Task<bool> RequestAsync() => Task.FromResult(false);
    public static Task<long?> ReadAsync(TimeSpan timeout) => Task.FromResult<long?>(null);
    public static IDisposable Hold() => new Nothing();
    private sealed class Nothing : IDisposable { public void Dispose() { } }
#endif

    /// <summary>Where steps come from right now: checked anew each time, so a permission granted later counts.</summary>
    public static WalkerStepSource Source =>
        !HasSensor ? WalkerStepSource.NoSensor : IsAllowed ? WalkerStepSource.Pedometer : WalkerStepSource.NeedsPermission;
}
