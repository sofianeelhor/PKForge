using Android.Views;

namespace PKForge.App.Services;

/// <summary>How PKForge is played: with a pad, its keys shown on screen, or with the fingers alone.</summary>
public enum PlayStyle { Handheld, Touch }

/// <summary>
/// Whether the menus are the ones made for the fingers. The player says so, in the first steps or in
/// Settings; until then the pad's menus stay as they are. Read once and kept: the painters ask at every frame.
/// </summary>
public static class TouchMode
{
    private const string Key = "play_style";
    private static PlayStyle? _chosen = Read();

    /// <summary>True when the menus are made for touch.</summary>
    public static bool On => _chosen == PlayStyle.Touch;

    /// <summary>The player has said how they play.</summary>
    public static bool Asked => _chosen is not null;

    /// <summary>The style changed: a screen still open lays itself out again. Heard on the thread of <see cref="Choose"/>, the screen's.</summary>
    public static event Action? Changed;

    public static void Choose(PlayStyle style)
    {
        var was = On;
        _chosen = style;
        Preferences.Default.Set(Key, style.ToString());
        if (On != was) Changed?.Invoke();
    }

    /// <summary>What this device looks made for: the answer to offer first, never one to take by itself.</summary>
    public static PlayStyle Guess()
    {
        try
        {
            var pads = (InputDevice.GetDeviceIds() ?? []).Select(InputDevice.GetDevice).OfType<InputDevice>()
                .Where(device => !device.IsVirtual && (device.Sources & InputSourceType.Gamepad) == InputSourceType.Gamepad).ToList();
            // Some handhelds wire their own buttons as a USB pad, which Android calls external.
            return pads.Any(BuiltIn) || pads.Count > 0 && AndroidSecondaryDisplayHost.ByHandheldMaker ? PlayStyle.Handheld : PlayStyle.Touch;
        }
        catch (Java.Lang.Exception error)
        {
            AppLog.Warn("touch", $"The input devices could not be read: {error.Message}");
            return PlayStyle.Touch;
        }
    }

    // Before Android 10 an app cannot ask, so a pad counts as the device's own.
    private static bool BuiltIn(InputDevice pad) => !OperatingSystem.IsAndroidVersionAtLeast(29) || !pad.IsExternal;

    private static PlayStyle? Read()
    {
        if (Forced() is { } forced) return forced;
        return Enum.TryParse<PlayStyle>(Preferences.Default.Get(Key, ""), out var style) ? style : null;
    }

    /// <summary>
    /// Diagnostic builds only: <c>adb shell setprop debug.pkforge.touch 1</c> (or 0, or "" for the player's
    /// own choice), then restart the app. The question then counts as answered.
    /// </summary>
    private static PlayStyle? Forced()
    {
#if DIAGNOSTIC
        try
        {
            using var asked = Java.Lang.Runtime.GetRuntime()?.Exec(["getprop", "debug.pkforge.touch"]);
            using var answer = new StreamReader(asked?.InputStream ?? Stream.Null);
            return answer.ReadToEnd().Trim() switch { "1" => PlayStyle.Touch, "0" => PlayStyle.Handheld, _ => null };
        }
        catch (Exception error) when (error is IOException or Java.Lang.Exception) { return null; }
#else
        return null;
#endif
    }
}
