#if ANDROID
using Microsoft.Maui.Handlers;
using AImeFlags = Android.Views.InputMethods.ImeFlags;
using AImeAction = Android.Views.InputMethods.ImeAction;
#endif

namespace PKForge.App.Views;

/// <summary>
/// In landscape on a phone, Android's keyboard replaces the whole app with a white page holding
/// only the text being typed: the field, what it is for and the buttons beside it all disappear.
/// Every text field asks for the plain keyboard instead, with PKForge still visible above it.
/// </summary>
public static class InPlaceTyping
{
#if ANDROID
    private static bool _registered;

    /// <summary>Hooks the text field handlers once (called from MauiProgram).</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EntryHandler.Mapper.AppendToMapping(nameof(InPlaceTyping), (handler, _) => Watch(handler.PlatformView));
        EditorHandler.Mapper.AppendToMapping(nameof(InPlaceTyping), (handler, _) => Watch(handler.PlatformView));
    }

    // MAUI rewrites the keyboard's options after the field is built, and again with each of its own
    // properties. Set as the field takes the focus, the flags are there when the keyboard asks.
    private static void Watch(Android.Widget.TextView? field)
    {
        if (field is null) return;
        field.FocusChange -= OnFocusChange;
        field.FocusChange += OnFocusChange;
    }

    private static void OnFocusChange(object? sender, Android.Views.View.FocusChangeEventArgs args)
    {
        if (!args.HasFocus || sender is not Android.Widget.TextView field) return;
        field.ImeOptions = (AImeAction)((int)field.ImeOptions | (int)AImeFlags.NoExtractUi | (int)AImeFlags.NoFullscreen);
    }
#endif
}
