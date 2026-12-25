using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The lower screen: the ground under the team, with every victory in it, or the chosen Pokémon's card.</summary>
internal sealed partial class HallPage
{
    private readonly GiftCloth _lowerCloth = new();
    private string _published = "";

    /// <summary>Sends the lower screen its picture, only when it changes.</summary>
    private void Publish()
    {
        if (_second is null || _claim is null || !_arrived) return;
        var member = Seen == View.See && _history.Teams[_at].Members[_member] is { Moves.Count: > 0 } card && HallFigure.MovesOf(card).Count > 0 ? _member : -1;
        var key = $"{_history.Count}:{_at}:{member}:{GiftCloth.Ready}";
        if (key == _published) return;
        _published = key;
        var (history, at) = (_history, _at);
        _second.HallLower = (c, r) =>
        {
            if (_closed || !ReferenceEquals(history, _history)) return;
            var g = _lowerCloth;
            c.Save();
            c.Translate(r.Left, r.Top);
            g.Begin(c, r.Width, r.Height, 413);
            if (history.Count == 0) LowNone(g);
            else if (member >= 0) _figure.Card(g, at, member);
            else LowGround(g, at);
            g.End();
            c.Restore();
        };
    }

    private void LowGround(GiftCloth g, int at)
    {
        var hour = EarthHour(at);
        HallCrew.Backdrop(g, 230, hour.Top, Mix(hour.Middle, hour.Horizon, 0.3f), 9);
        MakeStrata(g, _lowStrata, at, g.H + 2, 98 + (g.H - 360) / 2 + (_history.Count > 1 ? 0 : 60));
        _lowStrata.Paint(g);
        _lowStrata.Mark(g, at, true, IconOf);
        g.On(GiftPlane.Flat);
        g.Text(14, 22, _history.TitleOf(at), White, 6);
        g.Text(14, 42, DayOf(at), new SKColor(214, 230, 255));
        g.Text(g.W - 14, 16, $"{at + 1} of {_history.Count}", White, align: SKTextAlign.Right);
        if (_played.Length > 0) g.Text(g.W - 14, 32, $"Play time {_played}", new SKColor(214, 230, 255), align: SKTextAlign.Right);
    }

    /// <summary>How far the adventure is, for a save that has no victory.</summary>
    private void LowNone(GiftCloth g)
    {
        var hour = HallHour.Night;
        HallLand.Sky(g, hour);
        Mountain(g, hour, g.W / 2);
        HallLand.Hill(g, hour);
        g.On(GiftPlane.Flat);
        var y = 40f;
        foreach (var (what, value) in new[] { ("Badges", _badges), ("Play time", _played) })
        {
            if (value.Length == 0) continue;
            g.Text(40, y, what, Soft, 6);
            g.Text(g.W - 40, y, value, White, 6, SKTextAlign.Right);
            y += 30;
        }
    }
}
