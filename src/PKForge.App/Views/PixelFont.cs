using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The bundled NDS12 pixel face for Skia painters. MAUI font aliases never resolve through
/// SKTypeface.FromFamilyName, and bundled fonts live at assets/NDS12.ttf (no Fonts/ prefix),
/// so this opens the package's own copy on the device once and caches the face.
/// </summary>
public static class PixelFont
{
    private static readonly object Gate = new(), Reading = new();
    private static SKTypeface? _face;
    private static Task? _loadTask;

    public static SKTypeface Face
    {
        get
        {
            var face = Volatile.Read(ref _face);
            if (face is not null) return face;
            _ = WarmAsync();
            // Font loading must never block a Skia paint callback. The next timer
            // repaint automatically picks up the bundled face after it is ready.
            return SKTypeface.Default;
        }
    }

    /// <summary>The face, read on the spot when it is not there yet: for a screen that keeps it from its start.</summary>
    internal static SKTypeface Read()
    {
        if (Volatile.Read(ref _face) is null) Load();
        return Volatile.Read(ref _face)!;
    }

    public static Task WarmAsync()
    {
        lock (Gate)
            return _loadTask ??= Task.Run(Load);
    }

    private static void Load()
    {
        lock (Reading)
        {
            if (Volatile.Read(ref _face) is not null) return;
            SKTypeface face;
            try
            {
                face = Open("NDS12.ttf") ?? SKTypeface.Default;
            }
            catch
            {
                face = SKTypeface.Default;
            }
            Volatile.Write(ref _face, face);
        }
    }

    /// <summary>A bundled font, or null. Reads storage.</summary>
    private static SKTypeface? Open(string asset) =>
        SKTypeface.FromFile(Services.AppPackage.PathOf(asset)) ?? SKTypeface.FromFile(Services.AppPackage.PathOf(asset, again: true));

    /// <summary>The bundled M PLUS Rounded face: full Latin + Japanese coverage, the
    /// UI's own rounded style. The fallback for text the pixel face cannot draw.</summary>
    public static SKTypeface FallbackFace
    {
        get
        {
            var face = Volatile.Read(ref _fallback);
            if (face is not null) return face;
            _ = WarmFallbackAsync();
            return SKTypeface.Default;
        }
    }

    private static SKTypeface? _fallback;

    public static Task WarmFallbackAsync()
    {
        lock (Gate)
            return _fallbackTask ??= Task.Run(() =>
            {
                SKTypeface face;
                try
                {
                    // MauiFont resources land at the assets root, not in Fonts/.
                    face = Open("MPLUSRounded1c-Regular.ttf") ?? SKTypeface.Default;
                }
                catch
                {
                    face = SKTypeface.Default;
                }
                Volatile.Write(ref _fallback, face);
                // Every Skia painter falls back to it for glyphs NDS12 lacks (Japanese, full-width).
                if (!ReferenceEquals(face, SKTypeface.Default)) PKForge.Chrome.TextFallback.Preferred = face;
            });
    }

    private static Task? _fallbackTask;
}
