using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The lower screen while the park is open: the park paints it (<see cref="PokeparkJournalState.Painter"/>).</summary>
public sealed class PokeparkJournalView : ContentView
{
    // Through the GPU like the park itself: a whole map moves down there.
    private readonly ParkCanvas _canvas = new("The park's lower screen");
    private readonly PokeparkJournalState? _state;
    private SKPoint _down;

    public PokeparkJournalView()
    {
        _state = IPlatformApplication.Current?.Services.GetService<PokeparkJournalState>();
        if (_state is not null) _state.Repainted += InvalidateSurface;
        _canvas.Touch += (_, e) =>
        {
            e.Handled = true;
            if (e.ActionType == SKTouchAction.Pressed) _down = e.Location;
            else if (e.ActionType == SKTouchAction.Released && SKPoint.Distance(_down, e.Location) < 30) _state?.Tapped?.Invoke(e.Location);
        };
        _canvas.Paint += (canvas, width, height) => _state?.Painter?.Invoke(canvas, width, height);
        Content = _canvas.View;
    }

    public void InvalidateSurface() => _canvas.InvalidateSurface();

    /// <summary>Stops listening to the park; call when the lower screen lets go of the view.</summary>
    public void Detach()
    {
        if (_state is not null) _state.Repainted -= InvalidateSurface;
    }
}
