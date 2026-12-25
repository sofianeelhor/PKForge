
namespace PKForge.App.Views;

// The medal box for the fingers: every category under the left thumb, a medal shows itself at the first touch.
internal sealed partial class AchievementsScreen
{
    private TouchBoard? _board;

    private TouchBoard Board => _board ??= new(_canvas, _canvas.InvalidateSurface)
    {
        Busy = () => _closed.Task.IsCompleted,
        Swiped = TurnPage,
    };

    private void PaintTouch(TouchArt a)
    {
        var scene = Scene();
        a.Layer("box", (_category, _all), b => MedalBoxPaint.TouchBox(b, scene, to => TurnPage(to - _category), Move));
        a.Layer("medal", (_category, _cursor, _all), b => MedalBoxPaint.TouchMedal(b, scene));
        a.Back(() => _closed.TrySetResult());
    }
}
