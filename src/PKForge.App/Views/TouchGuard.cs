using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// A touch or a button is answered inside Android's own call, where an exception closes the app.
/// Guarded, it is logged once and said on the page in front, and the next one is answered as usual.
/// </summary>
public static class TouchGuard
{
    private const long SayEveryMs = 3000;
    private static readonly HashSet<string> Reported = [];
    private static long _saidAt = -SayEveryMs;

    public static EventHandler<SKTouchEventArgs> Wrap(string area, EventHandler<SKTouchEventArgs> touch) =>
        (sender, args) =>
        {
            try { ScreenEdge.Touch(sender, args, touch); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // Without it Android stops sending this finger, and its end is never known.
                args.Handled = true;
                Failed("touch", area, error);
            }
        };

    /// <summary>The same guard for what a tap or a long press starts.</summary>
    public static void Run(string area, Action act)
    {
        try { act(); }
        catch (Exception error) when (error is not OutOfMemoryException) { Failed("touch", area, error); }
    }

    /// <summary>Logs a press or a touch that failed and tells the player.</summary>
    public static void Failed(string log, string what, Exception error)
    {
        bool first;
        // Many keys share one area: two failures are the same only when they come from the same place.
        lock (Reported) first = Reported.Add($"{log}/{what}/{error.GetType().Name}/{error.StackTrace?.GetHashCode(StringComparison.Ordinal)}");
        if (first) AppLog.Error(log, $"{what} failed", error);
        // A held direction fails many times a second.
        var now = Environment.TickCount64;
        if (now - _saidAt < SayEveryMs) return;
        _saidAt = now;
        try
        {
            if (WidgetLinks.Front is PokeparkPage park) park.Failed(error);
            else if (WidgetLinks.Front?.Content is Grid host) host.Children.OfType<StatusToast>().FirstOrDefault()?.Show(ErrorText.Plain(error), NoticeTone.Problem);
        }
        catch (Exception unsaid) when (unsaid is not OutOfMemoryException) { AppLog.Warn(log, $"The failure could not be shown: {unsaid.Message}"); }
    }
}
