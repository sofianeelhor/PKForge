using PKForge.App.Services;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The horizon for fingers: the land a little higher, and under it the plates that do what the pad's keys do.</summary>
internal sealed partial class HallPage
{
    private readonly HallPlates _plates = new();
    private bool _touch;
    private long _askedAt;

    /// <summary>How much higher the land stands.</summary>
    private float High => _touch ? HallPlates.Up : 0;
    private string Around => _touch ? "buttons" : "keys";

    private void OnStyleChanged() => Repaint();

    /// <summary>The pad's look or the fingers'; asked once per paint.</summary>
    private void Dress()
    {
        if (_touch == TouchMode.On) return;
        _touch = TouchMode.On;
        _size = default;
        _finger.Drop();
        _plates.Press(null);
        if (!_touch) (_figure.Head, _held) = (null, false);
        else if (Seen == View.Team) _member = -1;
    }

    private void Raise(GiftCloth g) => g.Moved = new(0, -High);

    /// <summary>The hill the team stands on, and under it the earth the plates lie on.</summary>
    private void Foreground(GiftCloth g, HallHour hour)
    {
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        if (_touch) HallTour.Earth(g, hour);
    }

    private Action Tapping(PadButton button) => () => OnPadButton(button);

    private static float Foot(GiftCloth g) => g.H - 360 + 255;

    private float TitleAt => _history.Count > 1 ? 110 : 14;

    private string Which(int at) => string.Join(" · ", new[] { DayOf(at), _history.Count > 1 ? $"{at + 1} of {_history.Count}" : "" }.Where(p => p.Length > 0));

    private void TouchNames(GiftCloth g, int at, IReadOnlyList<HallStand> team, int chosen, float alpha)
    {
        var said = Math.Max(GiftCloth.Wide(_history.TitleOf(at), 6), GiftCloth.Wide(Which(at)));
        HallCrew.Names(g, _history.Teams[at].Members, team, chosen, Foot(g) + 11, TitleAt + said + 10, alpha);
    }

    /// <summary>The victory, then whose save it is and how far it went.</summary>
    private void Told(GiftCloth g, int at, float alpha)
    {
        if (alpha <= 0) return;
        var (foot, shade) = (Foot(g), HallPlates.Shade(HourAt(at)));
        g.On(GiftPlane.Flat, alpha: alpha);
        g.Text(TitleAt, foot + 13, _history.TitleOf(at), White, 6, shade: shade);
        g.Text(TitleAt, foot + 34, Which(at), Ice, shade: shade);
        var end = g.W - 10 - TeamActs().Sum(a => a.Wide + 4) - 12;
        var x = g.Text(14, foot + 62, GiftCloth.Cut(_game, end - 130, 6), White, 6, shade: shade);
        g.Text(x + 10, foot + 65, GiftCloth.Cut(_trainer, end - x - 10), new SKColor(214, 230, 255), shade: shade);
        if (_says.Length > 0) { g.Text(14, foot + 86, GiftCloth.Cut(_says, end - 14), White); return; }
        x = 14;
        foreach (var (what, value) in new[] { ("Champion", _info.ClearCount is { } count ? $"{count} time{(count == 1 ? "" : "s")}" : ""), ("Played", _played), ("Badges", _badges) })
        {
            if (value.Length == 0 || x + GiftCloth.Wide(what) + 5 + GiftCloth.Wide(value) > end) continue;
            x = g.Text(x, foot + 86, what, Soft);
            x = g.Text(x + 5, foot + 86, value, White) + 14;
        }
    }

    // ── The team ───────────────────────────────────────────────────────────

    private List<HallAct> TeamActs()
    {
        var acts = new List<HallAct>();
        if (_history.Count == 0) return acts;
        if (_history.Count > 1) acts.Add(new("All teams", "px_all", 92, Tapping(PadButton.Select)));
        // With nothing to change, what is left to do is done at once.
        if (Deeds() is [Deed.Share]) acts.Add(new("Share", "art_export", 92, () => Ask(Deed.Share)));
        else acts.Add(new("Edit", "art_edit", 92, Tapping(PadButton.Start)));
        return acts;
    }

    private void TeamPlates(GiftCloth g, HallHour hour)
    {
        _plates.Back(g, hour, Tapping(PadButton.B));
        if (_history.Count > 1)
            _plates.Steps(g, hour, 8, Foot(g) + 1, _at > 0 ? () => WalkTo(_at - 1) : null, _at < _history.Count - 1 ? () => WalkTo(_at + 1) : null);
        _plates.Foot(g, hour, [.. TeamActs()]);
    }

    // ── One Pokémon ────────────────────────────────────────────────────────

    private void SeePlates(GiftCloth g)
    {
        var hour = _figure.EveningAt(_at);
        _plates.Back(g, hour, Tapping(PadButton.B));
        var many = _history.Teams[_at].Members.Count > 1;
        if (many) _plates.Sides(g, hour, () => Another(-1), () => Another(1));
        if (_history.Count < 2) return;
        var runner = _history.RunnerOf(_at, _member);
        Action? To(int way) => _history.Another(runner, _at, way) is var to && to != _at ? () => Jump(to) : null;
        _plates.Steps(g, hour, many ? HallPlates.After - 8 : HallPlates.Beside, 1, To(-1), To(1));
    }

    private float HeadOf() => (_history.Teams[_at].Members.Count > 1 ? HallPlates.After : HallPlates.Beside) + (_history.Count > 1 ? 94 : 0);

    // ── Every victory ──────────────────────────────────────────────────────

    private void AllTold(GiftCloth g, int at, float alpha)
    {
        if (alpha <= 0) return;
        var left = _history.Count > 1 ? HallPlates.After : HallPlates.Beside;
        g.On(GiftPlane.Flat, alpha: alpha);
        g.Text(left, 14, _history.TitleOf(at), White, 6);
        g.Text(left, 35, string.Join(" · ", new[] { Which(at), Crowned }.Where(p => p.Length > 0)), Pale);
    }

    private void AllPlates(GiftCloth g, int at)
    {
        var hour = EarthHour(at);
        _plates.Back(g, hour, Tapping(PadButton.B));
        if (_history.Count > 1) _plates.Sides(g, hour, at > 0 ? () => Slide(_at - 1) : null, at < _history.Count - 1 ? () => Slide(_at + 1) : null);
        _plates.Row(g, hour, g.W - (_history.Count > 1 ? 62 : 10), 1, new HallAct("See team", "px_ball", 130, Tapping(PadButton.A), true));
    }

    // ── Changing it ────────────────────────────────────────────────────────

    private void EditPlates(GiftCloth g, HallHour hour, IReadOnlyList<Deed> deeds)
    {
        _plates.Back(g, hour, Tapping(PadButton.B));
        const float gap = 4;
        var wide = Math.Min(260, (g.W - 20 - gap * (deeds.Count - 1)) / deeds.Count);
        var left = g.W - 10 - wide * deeds.Count - gap * (deeds.Count - 1);
        foreach (var deed in deeds)
        {
            var (icon, title, detail) = Words(deed);
            _plates.Choice(g, hour, left, left + wide, icon, title, detail, () => Ask(deed));
            left += wide + gap;
        }
    }

    /// <summary>The second tap of a double one, on the choice, is no answer to the question it opened.</summary>
    private void Agree()
    {
        if (Environment.TickCount64 - _askedAt > 400) OnPadButton(PadButton.A);
    }

    private void AskPlates(GiftCloth g, HallHour hour, string title, string detail)
    {
        var (foot, shade) = (Foot(g), HallPlates.Shade(hour));
        g.On(GiftPlane.Flat);
        if (_busy) { g.Text(14, foot + 13, "Saving…", White, 6, shade: shade); return; }
        g.Text(14, foot + 13, title + "?", White, 6, shade: shade);
        g.Text(14, foot + 34, GiftCloth.Cut(detail, g.W - 28), Ice, shade: shade);
        _plates.Back(g, hour, Tapping(PadButton.B));
        // The lit one is the one that loses nothing.
        if (_asked == Deed.Add) _plates.Foot(g, hour, new HallAct("Cancel", null, 92, Tapping(PadButton.B)), new HallAct("Add", null, 130, Agree, true));
        else _plates.Foot(g, hour, new HallAct(_asked == Deed.Remove ? "Remove" : "Empty", null, 92, Agree), new HallAct("Keep", null, 130, Tapping(PadButton.B), true));
    }

    private void NonePlates(GiftCloth g, HallHour hour)
    {
        var (foot, shade) = (Foot(g), HallPlates.Shade(hour));
        g.Text(14, foot + 13, "No victory yet", White, 6, shade: shade);
        g.Text(14, foot + 34, "The team that beats the League will stand here.", Soft, shade: shade);
        var add = Deeds().Contains(Deed.Add);
        var x = g.Text(14, foot + 62, GiftCloth.Cut(_game, 300, 6), White, 6, shade: shade);
        g.Text(x + 10, foot + 65, GiftCloth.Cut(_trainer, 120), new SKColor(214, 230, 255), shade: shade);
        if (Crowned.Length > 0 && _info.ClearCount > 0) g.Text(14, foot + 86, Crowned, Soft);
        _plates.Back(g, hour, Tapping(PadButton.B));
        if (add) _plates.Foot(g, hour, new HallAct("Add the party", "px_create", 190, Tapping(PadButton.A), true));
    }
}
