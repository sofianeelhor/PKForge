using SkiaSharp;

namespace PKForge.App.Services;

/// <summary>What the lower screen and an open park say to each other.</summary>
public sealed class PokeparkJournalState
{
    /// <summary>The park paints its lower screen itself, in pixels; null while it is closed.</summary>
    public Action<SKCanvas, int, int>? Painter { get; set; }

    /// <summary>A finger lifted from the lower screen, in pixels.</summary>
    public Action<SKPoint>? Tapped { get; set; }

    public event Action? Repainted;

    public void Repaint() => Repainted?.Invoke();
}
