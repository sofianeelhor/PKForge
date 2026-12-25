namespace PKForge.App.Services;

/// <summary>
/// The look of the painted screens: pixel art like the Gen 4/5 menus (shapes on a grid of
/// whole art pixels, stepped corners, crisp text) or the smooth one.
/// </summary>
public static class PixelLookSetting
{
    private const string Key = "pixel_look";

    public static bool On
    {
        get => Preferences.Default.Get(Key, true);
        set
        {
            Preferences.Default.Set(Key, value);
            Apply();
        }
    }

    /// <summary>Hands the choice and the grid for this screen (3 device pixels at 1080) to the painters.</summary>
    public static void Apply()
    {
        var display = DeviceDisplay.MainDisplayInfo;
        PKForge.Chrome.PixelArt.Grid = PKForge.Chrome.PixelArt.GridFor(Math.Min(display.Width, display.Height));
        PKForge.Chrome.PixelArt.On = On;
    }
}
