using Android.Content;

namespace PKForge.App;

/// <summary>
/// The screen's density and size, read at once. Android hands every caller the same DisplayMetrics
/// object, and MAUI disposes its own use of it: a widget or the step service, painting on another
/// thread while the app starts, could find it disposed halfway through. A read that meets that
/// moment asks again and gets a live object.
/// </summary>
internal readonly record struct ScreenMetrics(float Density, int DensityDpi, int WidthPixels, int HeightPixels)
{
    private const int Tries = 5;

    public static ScreenMetrics Of(Context context)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var metrics = context.Resources!.DisplayMetrics!;
                return new ScreenMetrics(metrics.Density, (int)metrics.DensityDpi, metrics.WidthPixels, metrics.HeightPixels);
            }
            catch (ObjectDisposedException) when (attempt < Tries) { }
        }
    }
}
