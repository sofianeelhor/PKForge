using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware;
using Android.OS;
using AndroidX.Core.App;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App;

/// <summary>
/// Counts the Pokéwalker's steps with PKForge closed. On some devices (the AYN Thor) the step
/// counter only counts while an app holds a listener on it; nothing else does there, so steps
/// walked with PKForge closed were lost. During a walk, and only then, this foreground service
/// (type <c>health</c>) holds that listener, counts each batch with the Pokéwalker's own code
/// (<see cref="WalkerRules.Count"/>), keeps the walk file, the widget and a silent notification
/// up to date. The player can turn it off ("Count steps with the app closed", the Pokéwalker's
/// Info page) or stop it for one walk from the notification.
/// <para>
/// Battery, by design: no wakelock, no polling loop, no alarm, no network. The counter is
/// registered with a long batch latency (<see cref="WalkerBackground.ReportLatency"/>): the sensor
/// hub counts on its own and hands the steps over in one batch at most every few minutes (sooner
/// only when its FIFO fills), so the CPU wakes a handful of times an hour while walking and never
/// while still. The wakeup counter is preferred so a batch arrives with the screen off; the price
/// is that brief wake per batch. The non-wakeup one, where it is the only one, waits for the next
/// time the device wakes anyway (nothing is lost: the counter is cumulative). The step detector is
/// not held (it would report every step). Each batch is handled in a few milliseconds on its own
/// thread; the walk file is written at most once a minute (<see cref="WalkerBackground.ShouldPersist"/>),
/// the notification and the widget at most every few minutes or on a milestone
/// (<see cref="WalkerBackground.ShouldUpdate"/>). What is not written yet is never lost: the file
/// keeps its anchor and the next write counts from it; the service also writes on its way out
/// and when the device shuts down. The trade-off: the notification and the widget may be a few
/// minutes behind the steps, and a restart loses what the hub held since its last batch.
/// </para>
/// </summary>
[Service(Name = "org.pkforge.app.WalkerStepService", Exported = false, ForegroundServiceType = ForegroundService.TypeHealth)]
public sealed class WalkerStepService : Service
{
    private const int NoticeId = 0x5741_4C4B; // "WALK"
    private const string ChannelId = "pokewalker-walk";
    private const string ActionStopCounting = "org.pkforge.walker.STOP_COUNTING";

    private static volatile bool _running;

    private readonly Lock _sync = new();
    private HandlerThread? _thread;
    private Handler? _handler;
    private Listener? _listener;
    private BroadcastReceiver? _shutdown;

    // The highest reading heard (-1: none yet), the last one written and when, the notice shown and when.
    private long _latest = -1;
    private long? _written;
    private DateTimeOffset? _writtenAt;
    private WalkerNotice? _shown;
    private DateTimeOffset? _shownAt;
    private bool _queued;
    private bool _finished;

    // The walking Pokémon in LCD tones, converted once per Pokémon: the walk page's size and the folded strip's.
    private (int Species, int Form, bool Shiny)? _spriteKey;
    private WalkerSprite? _sprite;
    private WalkerSprite? _spriteSmall;

    // The step frame (0, 1): the next notice posted shows the other one, so each update reads as a step.
    private int _frame;

    // The pictures last painted and what they show: a notice built again for the same moment reuses them.
    private (WalkerNotice Notice, int Frame, WalkerSprite? Sprite, int Width)? _pictureKey;
    private Android.Graphics.Bitmap? _strip;
    private Android.Graphics.Bitmap? _screen;

    // One pixel of the LCD's lightest tone, in the pictures' format: the plate round them (see walker_notice_small.xml).
    private Android.Graphics.Bitmap? _fill;

    public override IBinder? OnBind(Intent? intent) => null;

    // ── Starting and stopping, from the app ──────────────────────────────────────────────────

    /// <summary>
    /// Starts the service (<paramref name="run"/>) or stops it, and enables the boot receiver only
    /// while a walk should count. Call from the foreground: Android 12+ refuses a foreground service
    /// started from the background (<c>ForegroundServiceStartNotAllowedException</c>, caught here:
    /// counting then waits for PKForge to open, as before the service).
    /// </summary>
    public static void Sync(Context context, bool run)
    {
        WalkerBootReceiver.Enable(context, run);
        using var intent = new Intent(context, typeof(WalkerStepService));
        if (!run)
        {
            if (_running) context.StopService(intent);
            return;
        }
        try { AndroidX.Core.Content.ContextCompat.StartForegroundService(context, intent); }
        catch (Java.Lang.IllegalStateException refused)
        {
            // ForegroundServiceStartNotAllowedException (12+) is one; so is "Not allowed to start service" (8-11).
            AppLog.Warn("walker", $"Android refused to start the step service now: {refused.Message}");
        }
        catch (Java.Lang.SecurityException refused)
        {
            AppLog.Warn("walker", $"The step service may not start: {refused.Message}");
        }
    }

    // ── The service ──────────────────────────────────────────────────────────────────────────

    public override void OnCreate()
    {
        base.OnCreate();
        _running = true;
        CreateChannel(this);
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        _finished = false;
        var state = PokewalkerStrolls.Read();
        var counted = ProjectedLocked(state);
        // Foreground first, on every start: Android ends the app when a service started for the
        // foreground stops before it called this.
        if (!GoForeground(counted))
        {
            Finish();
            return StartCommandResult.NotSticky;
        }
        if (intent?.Action == ActionStopCounting)
        {
            // "Stop counting": this walk counts only while PKForge is open; what was heard is written first.
            WalkerClosedCounting.StopForWalk(state);
            AppLog.Info("walker", "Counting with the app closed stopped for this walk (notification)");
            Finish();
            return StartCommandResult.NotSticky;
        }
        if (!WalkerBackground.ShouldRun(state, WalkerClosedCounting.Settings, WalkerSteps.Source))
        {
            Finish();
            return StartCommandResult.NotSticky;
        }
        if (!Listen())
        {
            Finish();
            return StartCommandResult.NotSticky;
        }
        // Killed for memory, Android starts it again; the walk's anchor in the file covers the gap.
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        Release();
        WriteHeard();
        _running = false;
        lock (_sync)
        {
            _strip?.Dispose();
            _screen?.Dispose();
            _fill?.Dispose();
            (_strip, _screen, _fill, _pictureKey) = (null, null, null, null);
        }
        base.OnDestroy();
    }

    /// <summary>The walk with what was heard counted, not written (the notice shows it).</summary>
    private WalkerState ProjectedLocked(WalkerState state) =>
        Interlocked.Read(ref _latest) is var reading and >= 0 ? PokewalkerStrolls.Count(state, reading) : state;

    private bool GoForeground(WalkerState state)
    {
        try
        {
            var notice = WalkerNotice.For(state, Today(null));
            // Health on 14+ (the type wants the activity permission); the manifest's own type before.
            var type = OperatingSystem.IsAndroidVersionAtLeast(34) ? (int)ForegroundService.TypeHealth
                : OperatingSystem.IsAndroidVersionAtLeast(29) ? (int)ForegroundService.TypeManifest : 0;
            lock (_sync) _frame ^= 1;
            ServiceCompat.StartForeground(this, NoticeId, Build(notice), type);
            lock (_sync) (_shown, _shownAt) = (notice, DateTimeOffset.Now);
            if (notice is not null) LoadSprites(notice);
            return true;
        }
        catch (Java.Lang.Exception refused) when (refused is Java.Lang.IllegalStateException or Java.Lang.SecurityException)
        {
            // Started again by Android from the background (12+), or the activity permission revoked
            // (14+ wants it for a health service): counting waits for PKForge to open.
            AppLog.Warn("walker", $"The step service could not come to the foreground: {refused.Message}");
            return false;
        }
    }

    /// <summary>Registers the step counter on the service's own thread, batched. False when there is none to hold.</summary>
    private bool Listen()
    {
        if (_listener is not null) return true;
        _thread = new HandlerThread("pkforge-walker-steps");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
        _listener = new Listener(this);
        _shutdown = new Shutdown(this);
        RegisterReceiver(_shutdown, new IntentFilter(Intent.ActionShutdown));
        if (GetSystemService(SensorService) is not SensorManager manager || WalkerSteps.Sensor is not { } sensor) return false;
        var latency = (int)WalkerBackground.ReportLatency.TotalMicroseconds;
        if (!manager.RegisterListener(_listener, sensor, SensorDelay.Normal, latency, _handler))
        {
            AppLog.Warn("walker", "The step counter refused the step service's listener");
            return false;
        }
        AppLog.Info("walker", $"Step service holds the {(sensor.IsWakeUpSensor ? "wakeup" : "plain")} step counter, batched up to {WalkerBackground.ReportLatency.TotalMinutes:0} min");
        return true;
    }

    private void Release()
    {
        if (_listener is { } listener && GetSystemService(SensorService) is SensorManager manager) manager.UnregisterListener(listener);
        _listener = null;
        if (_shutdown is not null) UnregisterQuietly(_shutdown);
        _shutdown = null;
        _thread?.QuitSafely();
        _thread = null;
        _handler = null;
    }

    private void UnregisterQuietly(BroadcastReceiver receiver)
    {
        try { UnregisterReceiver(receiver); }
        catch (Java.Lang.IllegalArgumentException) { }
    }

    /// <summary>Writes what was heard, takes the notification down and stops.</summary>
    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        Release();
        WriteHeard();
        // No walk to count any more (or Android refused): the boot receiver only while one counts.
        try { WalkerBootReceiver.Enable(this, WalkerClosedCounting.ShouldRun()); }
        catch (Java.Lang.Exception error) { AppLog.Warn("walker", $"Boot receiver left as it was: {error.Message}"); }
        ServiceCompat.StopForeground(this, ServiceCompat.StopForegroundRemove);
        StopSelf();
    }

    // ── Steps ────────────────────────────────────────────────────────────────────────────────

    /// <summary>A reading came (a batch's event, on the service's thread): kept, and handled once the batch is in.</summary>
    private void Heard(long reading)
    {
        long seen, latest;
        do
        {
            seen = Interlocked.Read(ref _latest);
            latest = WalkerBackground.Latest(seen >= 0 ? seen : null, reading);
        } while (Interlocked.CompareExchange(ref _latest, latest, seen) != seen);
        WalkerSteps.Heard(latest);
        lock (_sync)
        {
            if (_queued || _handler is not { } handler) return;
            _queued = true;
            // Posted, not run: the looper hands over the whole batch first, then this runs once.
            handler.Post(HandleBatch);
        }
    }

    /// <summary>One batch handled: the walk file when due, the notification and the widget when due.</summary>
    private void HandleBatch()
    {
        try
        {
            WalkerState state;
            WalkerNotice? notice;
            var now = DateTimeOffset.Now;
            lock (_sync)
            {
                _queued = false;
                if (_finished || Interlocked.Read(ref _latest) is not (var reading and >= 0)) return;
                if (WalkerBackground.ShouldPersist(_written, _writtenAt, reading, now))
                {
                    state = PokewalkerStrolls.CountSaved(reading).State;
                    (_written, _writtenAt) = (reading, now);
                }
                else state = PokewalkerStrolls.Count(PokewalkerStrolls.Read(), reading);
                notice = WalkerNotice.For(state, Today(reading));
                if (!WalkerBackground.ShouldRun(state, WalkerClosedCounting.Settings, WalkerSteps.Source)) notice = null;
                else if (!WalkerBackground.ShouldUpdate(_shown, _shownAt, notice!, now)) return;
                else (_shown, _shownAt) = (notice, now);
            }
            if (notice is null)
            {
                // The walk ended (come home), the setting went off, or the permission went: stop.
                new Handler(Looper.MainLooper!).Post(Finish);
                return;
            }
            Show(notice);
            HomeWidgets.Refresh(HomeWidgetKind.Walker);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            AppLog.Error("walker", "The step service could not handle a batch", error);
        }
    }

    /// <summary>Writes the last reading heard if the file does not have it yet.</summary>
    private void WriteHeard()
    {
        try
        {
            lock (_sync)
            {
                if (Interlocked.Read(ref _latest) is not (var reading and >= 0) || reading == _written) return;
                PokewalkerStrolls.CountSaved(reading);
                Today(reading);
                (_written, _writtenAt) = (reading, DateTimeOffset.Now);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("walker", "The step service could not write the walk", error);
        }
    }

    /// <summary>Today's steps (the widget's day count, kept up to date with a reading); 0 when unknown.</summary>
    private static long Today(long? reading) => reading is { } now ? HomeWidgetStore.CountToday(now) : HomeWidgetStore.Today;

    // ── The notification ─────────────────────────────────────────────────────────────────────

    /// <summary>A low channel: silent, no vibration, no light, no badge. Shown in the shade, never heard.</summary>
    private static void CreateChannel(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || context.GetSystemService(NotificationService) is not NotificationManager manager) return;
        using var channel = new NotificationChannel(ChannelId, "Pokéwalker walk", NotificationImportance.Low)
        {
            Description = "Shown while a Pokémon is on a walk and PKForge counts your steps with the app closed. Silent.",
        };
        channel.SetShowBadge(false);
        channel.EnableVibration(false);
        channel.EnableLights(false);
        channel.SetSound(null, null);
        manager.CreateNotificationChannel(channel);
    }

    private Notification Build(WalkerNotice? notice)
    {
        var builder = new NotificationCompat.Builder(this, ChannelId);
        builder.SetSmallIcon(Resource.Drawable.walker_notification);
        // The text stays, for accessibility and for a device that does not draw the custom views.
        builder.SetContentTitle(notice?.Title ?? "Pokéwalker");
        builder.SetContentText(notice?.Text ?? "Counting your steps");
        builder.SetOngoing(true);
        builder.SetOnlyAlertOnce(true);
        builder.SetSilent(true);
        builder.SetShowWhen(false);
        builder.SetLocalOnly(true);
        builder.SetCategory(NotificationCompat.CategoryWorkout);
        builder.SetPriority(NotificationCompat.PriorityLow);
        builder.SetVisibility(NotificationCompat.VisibilityPublic);
        // The Pokéwalker shell's red: the header's icon and the actions.
        builder.SetColor(WalkerNoticePaint.Argb(WalkerNoticePaint.ShellRed));
        // Shown at once, not after Android's ten-second grace: the player just started the walk.
        builder.SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate);
        // The tap opens the Pokéwalker through the widgets' deep link (WidgetLinks).
        builder.SetContentIntent(HomeWidgets.OpenIntent(this, "walker", NoticeId));
        builder.AddAction(Resource.Drawable.walker_notification, "Come home", HomeWidgets.OpenIntent(this, "walkerhome", NoticeId));
        builder.AddAction(Resource.Drawable.walker_notification, "Stop counting", StopIntent());
        if (notice is not null)
        {
            builder.SetSubText(notice.Course);
            // A mini Pokéwalker in Android's own frame (its header, the actions): the LCD strip folded, the whole screen unfolded.
            var (strip, screen) = Pictures(notice);
            var said = $"{notice.Title}. {notice.Detail.Replace('\n', ' ')}";
            builder.SetStyle(new NotificationCompat.DecoratedCustomViewStyle());
            builder.SetCustomContentView(Lcd(Resource.Layout.walker_notice_small, strip, said));
            builder.SetCustomBigContentView(Lcd(Resource.Layout.walker_notice_big, screen, said));
        }
        return builder.Build()!;
    }

    private Android.Widget.RemoteViews Lcd(int layout, Android.Graphics.Bitmap picture, string said)
    {
        var views = new Android.Widget.RemoteViews(PackageName, layout);
        Android.Graphics.Bitmap fill;
        lock (_sync)
            fill = _fill ??= Android.Graphics.Bitmap.CreateBitmap([WalkerNoticePaint.Argb(WalkerPaint.LcdTones[0])], 1, 1, Android.Graphics.Bitmap.Config.Rgb565!)!;
        views.SetImageViewBitmap(Resource.Id.walker_notice_fill, fill);
        views.SetImageViewBitmap(Resource.Id.walker_notice_lcd, picture);
        views.SetContentDescription(Resource.Id.walker_notice_lcd, said);
        return views;
    }

    // The room the pictures get, in dp, Android's notification frame taken off: its card's margins
    // and its content's insets (the icon column at the start, the expand button at the end when
    // folded), and the bezel round the plate (3 dp a side, 2 to spare). Erring small is safe: the plate, in the LCD's
    // lightest tone, carries the screen on round a picture narrower than the room; erring large
    // would make Android shrink it, smoothed. The folded content is 48 dp tall at most; unfolded,
    // the screen stays short enough to leave the actions in sight on a landscape screen.
    private const int CardMaxDp = 420, CardInsetDp = 16 + 56 + 16, ExpandButtonDp = 40, PlateDp = 10;
    private const int StripDp = 36, ScreenMaxDp = 150;

    /// <summary>
    /// The LCD strip and the walk screen for <paramref name="notice"/> on the current step frame,
    /// painted at whole LCD pixels for this screen (RGB 565: the plate is opaque, and half the bytes
    /// of ARGB). Made only when a notice is posted, and kept: built again for the same moment, the
    /// same pictures go out.
    /// </summary>
    private (Android.Graphics.Bitmap Strip, Android.Graphics.Bitmap Screen) Pictures(WalkerNotice notice)
    {
        var metrics = ScreenMetrics.Of(this);
        var density = metrics.Density;
        var screenDp = Resources?.Configuration?.ScreenWidthDp ?? (int)(metrics.WidthPixels / density);
        var roomDp = Math.Min(screenDp - 16, CardMaxDp) - CardInsetDp - PlateDp;
        int Px(int dp) => Math.Max(1, (int)(dp * density));
        lock (_sync)
        {
            var key = (notice, _frame, _sprite, roomDp);
            if (_pictureKey == key && _strip is { } kept && _screen is { } keptScreen) return (kept, keptScreen);
            var strip = ToBitmap(WalkerNoticePaint.Strip(notice, _spriteSmall, _frame, Px(roomDp - ExpandButtonDp), Px(StripDp)), metrics.DensityDpi);
            var screen = ToBitmap(WalkerNoticePaint.Expanded(notice, _sprite, _frame, Px(roomDp), Px(ScreenMaxDp)), metrics.DensityDpi);
            _strip?.Dispose();
            _screen?.Dispose();
            (_strip, _screen, _pictureKey) = (strip, screen, key);
            return (strip, screen);
        }

        static Android.Graphics.Bitmap ToBitmap(WalkerNoticePicture picture, int dpi)
        {
            var bitmap = Android.Graphics.Bitmap.CreateBitmap(picture.Argb, picture.Width, picture.Height, Android.Graphics.Bitmap.Config.Rgb565!)!;
            // Shown at the screen's own density: one picture pixel, one screen pixel.
            bitmap.Density = dpi;
            return bitmap;
        }
    }

    private PendingIntent StopIntent()
    {
        using var intent = new Intent(this, typeof(WalkerStepService)).SetAction(ActionStopCounting);
        var flags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) flags |= PendingIntentFlags.Immutable;
        return PendingIntent.GetService(this, NoticeId, intent, flags)!;
    }

    private void Show(WalkerNotice notice)
    {
        LoadSprites(notice);
        lock (_sync) _frame ^= 1;
        try { NotificationManagerCompat.From(this)!.Notify(NoticeId, Build(notice)); }
        catch (Java.Lang.SecurityException)
        {
            // No notification permission (13+): Android keeps its own short notice for the service.
        }
    }

    /// <summary>
    /// Converts the walking Pokémon to LCD tones once (its saved sprite, fetched when missing), at the
    /// walk page's size and the folded strip's, then shows them. Until then the Poké Ball stands in.
    /// </summary>
    private void LoadSprites(WalkerNotice notice)
    {
        var key = (notice.Species, notice.Form, notice.Shiny);
        lock (_sync)
        {
            if (_spriteKey == key) return;
            (_spriteKey, _sprite, _spriteSmall) = (key, null, null);
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var sprite = await HomeWidgets.WalkerSpriteAsync(key.Species, key.Form, key.Shiny, TimeSpan.FromSeconds(8)).ConfigureAwait(false);
                // The saved file is there now (or nothing came): the small one never waits.
                var small = sprite is null ? null
                    : await HomeWidgets.WalkerSpriteAsync(key.Species, key.Form, key.Shiny, null, StripSprite.Width, StripSprite.Height).ConfigureAwait(false);
                WalkerNotice? shown;
                lock (_sync)
                {
                    if (_spriteKey != key || _finished || sprite is null) return;
                    (_sprite, _spriteSmall) = (sprite, small);
                    shown = _shown;
                }
                // The same moment, now with the Pokémon: no step taken (the frame stays).
                if (shown is not null) NotificationManagerCompat.From(this)!.Notify(NoticeId, Build(shown));
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or Java.Lang.Exception)
            {
                AppLog.Warn("walker", $"The walk notification's Pokémon could not be drawn: {error.Message}");
            }
        });
    }

    // The folded strip's Pokémon fits its 24 LCD rows, standing on the course's ground.
    private static readonly (int Width, int Height) StripSprite = (26, 22);

    // ── Listeners ────────────────────────────────────────────────────────────────────────────

    private sealed class Listener(WalkerStepService service) : Java.Lang.Object, ISensorEventListener
    {
        public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy) { }

        public void OnSensorChanged(SensorEvent? e)
        {
            if (e?.Values is { Count: > 0 } values && e.Sensor?.Type == SensorType.StepCounter) service.Heard((long)values[0]);
        }
    }

    /// <summary>The device shuts down: what was heard is written, so a restart loses only what the hub still held.</summary>
    private sealed class Shutdown(WalkerStepService service) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent?.Action == Intent.ActionShutdown) service.WriteHeard();
        }
    }
}

/// <summary>
/// Starts the step service again after a restart (or an update of PKForge) when a walk counts with
/// the app closed. Enabled only while one does (<see cref="Enable"/>): otherwise PKForge is not
/// woken at boot at all.
/// </summary>
[BroadcastReceiver(Name = "org.pkforge.app.WalkerBootReceiver", Enabled = false, Exported = true)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced })]
public sealed class WalkerBootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action is not (Intent.ActionBootCompleted or Intent.ActionMyPackageReplaced)) return;
        // Both broadcasts let an app start a foreground service from the background.
        WalkerClosedCounting.Sync();
    }

    public static void Enable(Context context, bool on)
    {
        if (context.PackageManager is not { } packages) return;
        using var component = new ComponentName(context, Java.Lang.Class.FromType(typeof(WalkerBootReceiver)));
        var current = packages.GetComponentEnabledSetting(component);
        // Default is the manifest's: disabled.
        var enabled = current == ComponentEnabledState.Enabled;
        if (enabled == on) return;
        packages.SetComponentEnabledSetting(component, on ? ComponentEnabledState.Enabled : ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
    }
}
