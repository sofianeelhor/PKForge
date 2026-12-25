using Microsoft.Maui.Handlers;
using PKForge.Chrome;

namespace PKForge.App.Views;

/// <summary>
/// The MAUI text in the pixel look: labels, buttons and fields draw the pixel face without
/// smoothing, like the painted screens do, so each of its pixels lands crisp.
/// </summary>
public static class PixelText
{
    private static bool _registered;

    /// <summary>Hooks the text handlers once (called from MauiProgram).</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        LabelHandler.Mapper.AppendToMapping(nameof(PixelText), (h, _) => Crisp(h.PlatformView));
        ButtonHandler.Mapper.AppendToMapping(nameof(PixelText), (h, _) => Crisp(h.PlatformView));
        EntryHandler.Mapper.AppendToMapping(nameof(PixelText), (h, _) => Crisp(h.PlatformView));
        EditorHandler.Mapper.AppendToMapping(nameof(PixelText), (h, _) => Crisp(h.PlatformView));
    }

    private static void Crisp(Android.Widget.TextView? view)
    {
        if (view is null || !PixelArt.On) return;
        view.PaintFlags &= ~(Android.Graphics.PaintFlags.AntiAlias | Android.Graphics.PaintFlags.SubpixelText);
    }
}
