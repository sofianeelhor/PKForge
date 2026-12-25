using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The About window: version, authorship and credits, painted as the app's other menus
/// (<see cref="AboutCard"/>). B, the Close key or a tap outside the card dismisses it.
/// </summary>
public static class AboutPopup
{
    public static Task ShowAsync(Grid host)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var version = AppInfo.Current.VersionString;
        var diagnostic = AppInfo.Current.PackageName?.EndsWith(".debug", StringComparison.OrdinalIgnoreCase) == true;

        SKImage? logo = null;
        if (ThemeLogo.Png() is { } png) logo = SKImage.FromEncodedData(png);
        var scene = new AboutScene(logo, diagnostic ? $"v{version} · diagnostic" : $"v{version}");

        var canvas = new SKCanvasView { EnableTouchEvents = true };
        var finger = new FingerTracker();
        SKRect card = SKRect.Empty;
        List<(string, SKRect)> keys = [];
        Grid overlay = null!;
        PadOverlay pad = null!;
        var closed = false;
        void Close()
        {
            if (closed) return;
            closed = true;
            host.Remove(overlay);
            pad?.Dispose();
            logo?.Dispose();
            result.TrySetResult();
        }

        canvas.PaintSurface += PaintGuard.Wrap("AboutPopup.OnPaint", (_, args) =>
        {
            args.Surface.Canvas.Clear(SKColors.Transparent);
            (card, keys) = AboutCard.Paint(args.Surface.Canvas, args.Info, scene);
        });
        canvas.Touch += TouchGuard.Wrap("AboutPopup.Touch", (_, args) =>
        {
            if (finger.Tap(canvas, args) is { } at && (keys.Any(k => k.Item2.Contains(at)) || !card.Contains(at))) Close();
        });
        overlay = Kit.AttachOverlay(host, new Grid { Children = { canvas } });
        // ↑↑↓↓←→←→ B A plays the easter egg. B and A keep closing the window unless they
        // finish the code.
        PadButton[] konami = [PadButton.Up, PadButton.Up, PadButton.Down, PadButton.Down,
            PadButton.Left, PadButton.Right, PadButton.Left, PadButton.Right, PadButton.B, PadButton.A];
        var entered = 0;
        bool Konami(PadButton button)
        {
            if (button == konami[entered]) entered++;
            else entered = button != PadButton.Up ? 0 : entered == 2 ? 2 : 1; // ↑↑↑ still has ↑↑
            if (entered == konami.Length)
            {
                entered = 0;
                _ = BadAppleEgg.PlayAsync(host);
                return true;
            }
            return entered >= konami.Length - 1; // the code's B: it does not close
        }
        pad = new PadOverlay(() => Close(), () => Close(), Konami);
        return result.Task;
    }
}
