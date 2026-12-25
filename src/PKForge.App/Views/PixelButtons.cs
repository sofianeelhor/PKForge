#if ANDROID
using System.Runtime.CompilerServices;
using Android.Graphics.Drawables;
using Google.Android.Material.Button;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using PKForge.Chrome;
using AColor = Android.Graphics.Color;

namespace PKForge.App.Views;

/// <summary>The native buttons in the pixel look: their own fill and edge, flat, with stepped corners; pressed, a shade darker.</summary>
public static class PixelButtons
{
    private static readonly ConditionalWeakTable<MaterialButton, StateListDrawable> Skins = new();

    /// <summary>Hooks the Button handler once (called from MauiProgram).</summary>
    public static void Register()
    {
        foreach (var property in new[]
                 {
                     nameof(IButton.Background), nameof(IButtonStroke.StrokeColor), nameof(IButtonStroke.StrokeThickness),
                     nameof(IButtonStroke.CornerRadius), nameof(IView.IsEnabled),
                 })
            ButtonHandler.Mapper.AppendToMapping(property, Apply);
        // Same defaults as ButtonHandler.CreatePlatformView, on a button that tolerates tight measures.
        ButtonHandler.PlatformViewFactory = h => new IconSafeButton(h.Context)
        {
            IconGravity = MaterialButton.IconGravityTextStart,
            IconTintMode = Android.Graphics.PorterDuff.Mode.Add,
            IconTint = Colors.Transparent.ToDefaultColorStateList(),
            SoundEffectsEnabled = false,
        };
    }

    private static void Apply(IButtonHandler handler, IButton view)
    {
        if (!PixelArt.On || view is not Button button || handler.PlatformView is not MaterialButton native) return;
        var body = button.BackgroundColor ?? (button.Background as SolidColorBrush)?.Color;
        if (body is null || body.Alpha <= 0) return;
        if (!button.IsEnabled) body = body.WithAlpha(body.Alpha * 0.55f);
        var edge = button.BorderWidth > 0 && button.BorderColor is { } border ? border : body;
        var radius = (float)(Math.Max(0, button.CornerRadius) * (native.Resources?.DisplayMetrics?.Density ?? 2f));
        var states = new StateListDrawable();
        states.AddState([Android.Resource.Attribute.StatePressed], new Face(edge.ToPlatform(), Darker(body).ToPlatform(), radius));
        states.AddState([], new Face(edge.ToPlatform(), body.ToPlatform(), radius));
        native.StrokeWidth = 0;
        native.RippleColor = null;
        var hooked = Skins.TryGetValue(native, out _);
        Skins.AddOrUpdate(native, states);
        Wear(native);
        // MAUI puts its own background back on attach and layout.
        if (!hooked) native.LayoutChange += (_, _) => Wear(native);
    }

    private static void Wear(MaterialButton native)
    {
        if (!Skins.TryGetValue(native, out var mine) || ReferenceEquals(native.Background, mine)) return;
        native.BackgroundTintList = null;
        native.Background = mine;
    }

    private static Color Darker(Color c) => new(c.Red * 0.88f, c.Green * 0.88f, c.Blue * 0.88f, c.Alpha);

    private sealed class Face(AColor edge, AColor fill, float radius) : Drawable
    {
        public override void Draw(Android.Graphics.Canvas canvas)
        {
            if (Bounds is not { } b || b.Width() <= 0 || b.Height() <= 0) return;
            var cell = (float)PixelArt.Grid;
            var cells = Math.Max(0, (int)MathF.Round(radius / cell, MidpointRounding.AwayFromZero));
            using var paint = new Android.Graphics.Paint { AntiAlias = false };
            paint.SetStyle(Android.Graphics.Paint.Style.Fill);
            Shape(b.Left, b.Top, b.Width(), b.Height(), cells, edge);
            Shape(b.Left + cell, b.Top + cell, b.Width() - 2 * cell, b.Height() - 2 * cell, Math.Max(0, cells - 1), fill);

            void Shape(float x, float y, float w, float h, int r, AColor color)
            {
                var outline = PixelArt.StepOutline(x, y, w, h, r, r, r, r, cell);
                if (outline.Count == 0 || color.A == 0) return;
                using var path = new Android.Graphics.Path();
                path.MoveTo(outline[0].X, outline[0].Y);
                for (var i = 1; i < outline.Count; i++) path.LineTo(outline[i].X, outline[i].Y);
                path.Close();
                paint.Color = color;
                canvas.DrawPath(path, paint);
            }
        }

        public override void SetAlpha(int alpha) { }
        public override void SetColorFilter(Android.Graphics.ColorFilter? colorFilter) { }
        public override int Opacity => (int)Android.Graphics.Format.Translucent;
    }

    /// <summary>MAUI shrinks an icon to the room left without stopping at zero, which makes MaterialButton throw on some screens.</summary>
    private sealed class IconSafeButton(Android.Content.Context context) : MauiMaterialButton(context)
    {
        public override int IconSize
        {
            get => base.IconSize;
            set => base.IconSize = Math.Max(0, value);
        }
    }
}
#endif
