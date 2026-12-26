using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Poképark's drawing surface: through the GPU (SKGLView) by default, where scaling the
/// park up to the screen costs next to nothing, or through the CPU (SKCanvasView) for a device
/// whose GPU path misbehaves (Options, Drawing). The page sees one surface either way.
/// </summary>
public sealed class ParkCanvas
{
    public const string RendererKey = "pkforge.pokepark.renderer.v1";

    private readonly SKGLView? _gpu;
    private readonly SKCanvasView? _cpu;

    /// <summary>Draws a frame: the canvas, its width and height in pixels.</summary>
    public event Action<SKCanvas, int, int>? Paint;
    public event EventHandler<SKTouchEventArgs>? Touch;

    public static bool UsesGpu => Preferences.Default.Get(RendererKey, "gpu") != "cpu";

    /// <param name="area">What it draws, for the logs.</param>
    public ParkCanvas(string area = "The park")
    {
        if (UsesGpu)
        {
            _gpu = new SKGLView { EnableTouchEvents = true, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
            _gpu.PaintSurface += PaintGuard.WrapGl(area, (_, e) => Paint?.Invoke(e.Surface.Canvas, e.BackendRenderTarget.Width, e.BackendRenderTarget.Height));
            _gpu.Touch += TouchGuard.Wrap(area, (sender, e) => Touch?.Invoke(sender, e));
        }
        else
        {
            _cpu = new SKCanvasView { EnableTouchEvents = true, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
            _cpu.PaintSurface += PaintGuard.WrapWhole(area, (_, e) => Paint?.Invoke(e.Surface.Canvas, e.Info.Width, e.Info.Height));
            _cpu.Touch += TouchGuard.Wrap(area, (sender, e) => Touch?.Invoke(sender, e));
        }
        View.SizeChanged += (_, _) => View.Dispatcher.Dispatch(() => ScreenEdge.Reach(View));
    }

    public View View => (View?)_gpu ?? _cpu!;

    /// <summary>How much of a picture's width stands beside a phone's camera: painted, but nothing to read or touch there.</summary>
    public (int Left, int Right) Edges(int width) => ScreenEdge.Of(View, width);

    public SKSize CanvasSize => _gpu?.CanvasSize ?? _cpu!.CanvasSize;

    public void InvalidateSurface()
    {
        if (_gpu is not null) _gpu.InvalidateSurface();
        else _cpu!.InvalidateSurface();
    }
}
