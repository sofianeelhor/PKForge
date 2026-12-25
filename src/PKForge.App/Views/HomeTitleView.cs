using System.Diagnostics;
using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The lower screen while Home's cursor is on one of its buttons: that place's title.
/// Its pixels are always whole device pixels, whatever the screen, and it comes in from
/// the side the cursor is going.
/// </summary>
public sealed class HomeTitleView : SKCanvasView
{
    /// <summary>The titles, in the order of Home's buttons.</summary>
    public const string Bank = "hero_bank", Saves = "hero_saves", Dex = "hero_dex", Park = "hero_pkpark", Events = "hero_events", Settings = "hero_settings";
    private static readonly string[] Order = [Bank, Saves, Dex, Park, Events, Settings];

    /// <summary>One pixel of the drawing takes this many of the file.</summary>
    internal const int FilePixel = 4;
    private const float SlideMs = 160, SlidePixels = 14;

    private static readonly Dictionary<string, (SKImage Image, SKRectI Ink)?> Pictures = [];
    private readonly FrameInvalidator _frame;
    private readonly Stopwatch _slide = new();
    private SKPoint _from;
    private string? _title;

    public HomeTitleView()
    {
        InputTransparent = true;
        _frame = new FrameInvalidator(this);
        PaintSurface += PaintGuard.Wrap("HomeTitleView.Paint", (_, args) => Paint(args.Surface.Canvas, args.Info));
    }

    /// <summary>Null when the cursor is on none of them.</summary>
    public void Show(string? title)
    {
        if (title == _title) return;
        var (was, now) = (Array.IndexOf(Order, _title), Array.IndexOf(Order, title));
        _title = title;
        if (title is null) return;
        // Up from the buttons at first, then along with the cursor.
        _from = was < 0 ? new SKPoint(0, SlidePixels) : new SKPoint(Math.Sign(now - was) * SlidePixels, 0);
        if (MotionSetting.Decorative) _slide.Restart(); else _slide.Reset();
        _frame.Request();
    }

    private void Paint(SKCanvas c, SKImageInfo info)
    {
        c.Clear(SKColors.Transparent);
        if (_title is null || Picture(_title) is not { } picture) return;
        var (image, ink) = picture;
        var pixel = Math.Max(1, (int)Math.Min(info.Width * .9f * FilePixel / image.Width, info.Height * .9f * FilePixel / image.Height));
        var scale = pixel / (float)FilePixel;
        var left = _slide.IsRunning ? Math.Max(0, 1 - _slide.ElapsedMilliseconds / SlideMs) : 0;
        left *= left * left;
        // What is drawn is centred, not the file around it.
        var x = MathF.Round(info.Width / 2f - (ink.Left + ink.Right) / 2f * scale) + MathF.Round(_from.X * left) * pixel;
        var y = MathF.Round(info.Height / 2f - (ink.Top + ink.Bottom) / 2f * scale) + MathF.Round(_from.Y * left) * pixel;
        c.DrawImage(image, SKRect.Create(x, y, image.Width * scale, image.Height * scale), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        if (left > 0) _frame.Request(); else _slide.Reset();
    }

    internal static (SKImage, SKRectI)? Picture(string name)
    {
        if (Pictures.TryGetValue(name, out var known)) return known;
        (SKImage, SKRectI)? picture = null;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync($"ui/design/{name}.png").GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            if (bitmap is not null) picture = (SKImage.FromBitmap(bitmap), InkOf(bitmap));
        }
        catch (Exception error) when (error is IOException) { AppLog.Warn("home", $"{name}: {error.Message}"); }
        Pictures[name] = picture;
        return picture;
    }

    private static SKRectI InkOf(SKBitmap bitmap)
    {
        var ink = SKRectI.Empty;
        for (var y = 0; y < bitmap.Height; y += FilePixel)
            for (var x = 0; x < bitmap.Width; x += FilePixel)
                if (bitmap.GetPixel(x, y).Alpha > 0)
                {
                    var pixel = SKRectI.Create(x, y, FilePixel, FilePixel);
                    ink = ink.IsEmpty ? pixel : SKRectI.Union(ink, pixel);
                }
        return ink;
    }
}
