using PKForge.Domain;
using Android.Content;
using Android.Widget;

namespace PKForge.App;

internal static class WidgetCorners
{
    private static ISharedPreferences Preferences =>
        Android.App.Application.Context.GetSharedPreferences("widget_corners", FileCreationMode.Private)!;

    private static string Key(WidgetSlot slot, int? id) => id?.ToString() ?? $"default_{slot}";

    public static int Percent(WidgetSlot slot, int? id)
    {
        var fallback = Preferences.GetInt(Key(slot, null), 100);
        return id.HasValue ? Preferences.GetInt(Key(slot, id), fallback) : fallback;
    }

    public static void Save(WidgetSlot slot, int? id, int percent) =>
        Preferences.Edit()!.PutInt(Key(slot, id), percent)!.Apply();

    public static void Remove(int[]? ids)
    {
        if (ids is null) return;
        var editor = Preferences.Edit()!;
        foreach (var id in ids) editor.Remove(id.ToString());
        editor.Apply();
    }

    public static void Apply(RemoteViews views, int id, WidgetSlot slot)
    {
        // Always reset the background, including when a host reuses the previous view.
        var background = Percent(slot, id) switch
        {
            0 => Resource.Drawable.widget_background_0,
            25 => Resource.Drawable.widget_background_25,
            50 => Resource.Drawable.widget_background_50,
            75 => Resource.Drawable.widget_background_75,
            _ => Resource.Drawable.home_widget_background,
        };
        views.SetInt(Android.Resource.Id.Background, "setBackgroundResource", background);
    }
}
