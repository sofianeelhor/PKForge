using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using PKForge.Chrome;

namespace PKForge.App.Views;

/// <summary>
/// The rounded rectangle of the MAUI borders, in the look of the painted screens: with the pixel
/// look on its corners step by whole art pixels, as the painters draw theirs; off, it is the
/// plain rounded rectangle.
/// </summary>
public sealed class PixelRoundRectangle : Shape, IShape
{
    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(PixelRoundRectangle), new CornerRadius());

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    // With the look off, the plain rounded rectangle draws exactly as it always has.
    private readonly RoundRectangle _smooth = new();

    public override PathF GetPath() => Build(new Rect(0, 0, Width, Height));

    // The border hands its own bounds: the path is built from them, not from a measured size.
    PathF IShape.PathForBounds(Rect bounds)
    {
        if (PixelArt.On) return Build(bounds);
        _smooth.CornerRadius = CornerRadius;
        _smooth.StrokeThickness = StrokeThickness;
        return ((IShape)_smooth).PathForBounds(bounds);
    }

    private PathF Build(Rect bounds)
    {
        var path = new PathF();
        var inset = (float)StrokeThickness / 2f;
        var x = (float)bounds.X + inset;
        var y = (float)bounds.Y + inset;
        var w = (float)(bounds.Width - StrokeThickness);
        var h = (float)(bounds.Height - StrokeThickness);
        if (w <= 0 || h <= 0) return path;
        var r = CornerRadius;
        if (!PixelArt.On)
        {
            path.AppendRoundedRectangle(x, y, w, h, (float)r.TopLeft, (float)r.TopRight, (float)r.BottomLeft, (float)r.BottomRight);
            return path;
        }

        // One art pixel in layout units: the painters' grid over the density MAUI lays out with.
        var density = DeviceDisplay.MainDisplayInfo.Density * UiScaleSetting.AppliedLayoutFactor;
        var cell = (float)(PixelArt.Grid / (density > 0 ? density : 1));
        int Cells(double radius) => Math.Max(0, (int)MathF.Round((float)radius / cell, MidpointRounding.AwayFromZero));
        var outline = PixelArt.StepOutline(x, y, w, h, Cells(r.TopLeft), Cells(r.TopRight), Cells(r.BottomRight), Cells(r.BottomLeft), cell);
        path.MoveTo(outline[0].X, outline[0].Y);
        for (var i = 1; i < outline.Count; i++) path.LineTo(outline[i].X, outline[i].Y);
        path.Close();
        return path;
    }
}
