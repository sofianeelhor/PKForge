using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;
using static PKForge.App.Views.HallCrew;

namespace PKForge.App.Views;

/// <summary>The journey for fingers: the same lands and mountains, with plates where the pad has its keys.</summary>
internal sealed partial class HallTour
{
    // Units between two mountains, and between two saves on the road.
    private const float Pitch = 50, Mile = 45;

    private readonly HallPlates _plates = new();
    private bool _touch;
    private HallHour _light;

    /// <summary>Under it, a touch is on the save's numbers and no longer on its mountain.</summary>
    private float PeaksEnd => _cloth.H - 360 + 246;

    private void OnStyleChanged() => Repaint();

    /// <summary>The pad's look or the fingers'; asked once per paint.</summary>
    private void Dress()
    {
        if (_touch == TouchMode.On) return;
        _touch = TouchMode.On;
        _size = default;
        Drop();
        if (!_touch) (_figure.Head, _held) = (null, Hold.None);
        // The team's own view is only for the cursor of a pad.
        else if (Seen == View.Team) (Seen, _member) = (View.Land, -1);
    }

    private void Drop()
    {
        _finger.Drop();
        _plates.Press(null);
    }

    private void Pressing()
    {
        if (_plates.Press(_finger.Pressed)) _canvas.InvalidateSurface();
    }

    private void Trophies() => _ = AchievementsScreen.ShowAsync(_host);

    private Action Tapping(PadButton button) => () => OnPadButton(button);

    // ── A land ─────────────────────────────────────────────────────────────

    private void LandPlates(GiftCloth g, HallHour hour)
    {
        _plates.Back(g, hour, Tapping(PadButton.B));
        if (Seen == View.Team)
        {
            // A pad plugged in went through the team: the plates follow its cursor.
            _plates.Foot(g, hour, new HallAct("See", null, 116, Tapping(PadButton.A), true));
            return;
        }
        if (_stops.Count > 1) _plates.Sides(g, hour, _at > 0 ? () => TravelTo(_at - 1) : null, _at < _stops.Count - 1 ? () => TravelTo(_at + 1) : null);
        if (Here.History.Count > 1)
            _plates.Steps(g, hour, 8, Foot(g) + 1, Here.Won > 0 ? () => WalkTo(Here.Won - 1) : null, Here.Won < Here.History.Count - 1 ? () => WalkTo(Here.Won + 1) : null);
        _plates.Foot(g, hour, [.. LandActs()]);
    }

    private List<HallAct> LandActs()
    {
        List<HallAct> acts = [new("All saves", null, 72, Tapping(PadButton.Select)), new("Achievements", "art_achievements", 96, Trophies)];
        if (Team.Members.Count > 0) acts.Add(new("Team", "px_ball", 62, () => OpenOne(Beside(1))));
        acts.Add(new("Open", "px_game", 116, Tapping(PadButton.A), true));
        return acts;
    }

    private float ActsStart(GiftCloth g) => g.W - 10 - LandActs().Sum(a => a.Wide + 4);

    /// <summary>The victory, the names under the team, then the save and its numbers beside the plates.</summary>
    private void Told(GiftCloth g, Stop stop, int at, int won, int chosen, float alpha, float names = 1)
    {
        var (foot, shade) = (Foot(g), HallPlates.Shade(stop.Country.Hour));
        var (title, detail) = Which(stop, won);
        var left = stop.History.Count > 1 ? 110f : 14;
        var said = Math.Max(GiftCloth.Wide(title, 6), GiftCloth.Wide(detail));
        Names(g, stop.History.Teams[won].Members, TeamAt(at, won), chosen, foot + 11, left + said + 10, alpha * names);
        g.On(GiftPlane.Flat, alpha: alpha);
        g.Text(left, foot + 13, title, White, 6, shade: shade);
        g.Text(left, foot + 34, detail, Ice, shade: shade);

        var (hall, reading) = (stop.Hall, stop.Hall.Reading);
        var end = ActsStart(g) - 12;
        var x = g.Text(14, foot + 62, GiftCloth.Cut(stop.Game, 190, 6), White, 6, shade: shade);
        x = g.Text(x + 10, foot + 65, GiftCloth.Cut(hall.Trainer, 90), Light, shade: shade);
        Sex(g, hall, x + 12, foot + 65);
        x += 26;
        var badges = reading.Badges;
        var step = badges.Count == 0 ? 0 : Math.Min(18, (end - x) / badges.Count);
        // Too many to tell apart in what is left: they are counted instead.
        var shown = badges.Count > 0 && step >= 13;
        for (var k = 0; k < badges.Count && shown; k++)
            Badge(g, badges[k], x + step / 2 + k * step, foot + 63, 1, Mix(stop.Country.Hour.Front, White, 0.2f), alpha);
        if (badges.Count == 0 && hall.Region == "Alola" && GiftCloth.Wide("No badges in this game") <= end - x) g.Text(x, foot + 65, "No badges in this game", Label);

        var facts = Facts(stop, false).Where(f => !shown || f.What != "Badges").ToList();
        static float Wide((string What, string Value) f) => GiftCloth.Wide(f.What) + 5 + GiftCloth.Wide(f.Value);
        while (facts.Count > 1 && facts.Sum(Wide) + (facts.Count - 1) * 8 > end - 14) facts.RemoveAt(facts.Count - 1);
        var gap = Math.Min(12, facts.Count > 1 ? (end - 14 - facts.Sum(Wide)) / (facts.Count - 1) : 0);
        x = 14;
        foreach (var (what, value) in facts)
        {
            x = g.Text(x, foot + 86, what, Label);
            x = g.Text(x + 5, foot + 86, value, White) + gap;
        }
    }

    // ── The road ───────────────────────────────────────────────────────────

    private static float MileHeight(GiftCloth g, float x) => 25 - 6 * MathF.Sin(MathF.PI * Math.Clamp((x - 110) / (g.W - 168), 0, 1));

    private (float X, float Y, float Size) OnTouchRoad(GiftCloth g, int i, float pos)
    {
        var x = g.W / 2 + 26 + (i - pos) * Mile;
        return (x, MileHeight(g, x) + 1 - Near(i, pos), 24 + 10 * Near(i, pos));
    }

    /// <summary>The saves near this one, far enough apart for a finger; the others come as it travels.</summary>
    private void TouchRoad(GiftCloth g, float pos, HallHour hour)
    {
        g.On(GiftPlane.Flat);
        var (from, to) = (112f, g.W - 58);
        for (var x = from; _stops.Count > 1 && x < to; x += 6)
        {
            var y = MileHeight(g, x);
            g.Rect(x, y, x + 2, y + 1, Mix(hour.Middle, White, 0.5f));
        }
        for (var i = 0; i < _stops.Count; i++)
        {
            var (x, y, size) = OnTouchRoad(g, i, pos);
            // One going under a chevron fades before it touches it.
            var seen = Math.Clamp(Math.Min(x - size / 2 - from, to - x - size / 2) / 8, 0, 1);
            if (seen <= 0) continue;
            g.On(GiftPlane.Flat, alpha: seen);
            GameIcon(g, _stops[i], x, y, size, Near(i, pos));
            var stop = i;
            if (i != _at && Seen == View.Land) g.Hit(new SKRect(x - Mile / 2, 0, x + Mile / 2, 47), () => TravelTo(stop));
        }
        g.On(GiftPlane.Flat);
    }

    // ── One Pokémon ────────────────────────────────────────────────────────

    private void SeePlates(GiftCloth g)
    {
        var hour = _figure.EveningAt(Here.Won);
        _plates.Back(g, hour, Tapping(PadButton.B));
        var (many, times) = (Team.Members.Count > 1, Here.History.Count > 1);
        if (many) _plates.Sides(g, hour, () => Another(-1), () => Another(1));
        if (!times) return;
        var runner = Here.History.RunnerOf(Here.Won, _member);
        Action? To(int way) => Here.History.Another(runner, Here.Won, way) is var to && to != Here.Won ? () => Jump(to) : null;
        _plates.Steps(g, hour, many ? HallPlates.After - 8 : HallPlates.Beside, 1, To(-1), To(1));
    }

    private float HeadOf() => (Team.Members.Count > 1 ? HallPlates.After : HallPlates.Beside) + (Here.History.Count > 1 ? 94 : 0);

    // ── Every save ─────────────────────────────────────────────────────────

    private void AllPlates(GiftCloth g)
    {
        _plates.Back(g, _light, Tapping(PadButton.B));
        if (_stops.Count > 1) _plates.Sides(g, _light, _at > 0 ? () => Slide(_at - 1) : null, _at < _stops.Count - 1 ? () => Slide(_at + 1) : null);
        _plates.Foot(g, _light, new HallAct("Achievements", "art_achievements", 94, Trophies), new HallAct("Go there", "art_origin", 148, Tapping(PadButton.A), true));
    }

    private void AllTold(GiftCloth g, float pos, float alpha)
    {
        var foot = g.H - 360 + 204;
        g.On(GiftPlane.Flat, alpha: alpha);
        var (last, room) = (0, -100f);
        for (var i = 0; i < _stops.Count; i++)
        {
            var x = PeakAt(g, i, pos);
            if (x < -30 || _stops[i].Year is not { } year || year == last) continue;
            last = year;
            var at = Math.Max(x, 20);
            if (at - room < 28 || at > g.W + 20) continue;
            room = at;
            // Under the large cover of the one shown, a little lower.
            g.Text(at, foot + 33 + 3 * Near(i, pos), year.ToString(System.Globalization.CultureInfo.InvariantCulture), Label, align: SKTextAlign.Center);
        }
        var chosen = Math.Clamp((int)MathF.Round(pos), 0, _stops.Count - 1);
        var stop = _stops[chosen];
        g.Text(PeakAt(g, chosen, pos), foot - HighOf(chosen) - 11, stop.Time, White, align: SKTextAlign.Center, shade: stop.Country.Hour.Top);

        var alone = _stops.Count == 1;
        var end = g.Text(alone ? HallPlates.Beside : HallPlates.After, 21, alone ? "1 save" : $"{_stops.Count} saves", White, 6, shade: _light.Top);
        var totals = _totals.ToList();
        static float Wide((string What, string Value) t) => GiftCloth.Wide(t.What) + 6 + GiftCloth.Wide(t.Value);
        var left = g.W - (alone ? 14 : 62) - end;
        while (totals.Count > 1 && left - totals.Sum(Wide) < totals.Count * 9) totals.RemoveAt(totals.Count - 1);
        var gap = Math.Min(60, (left - totals.Sum(Wide)) / totals.Count);
        var at0 = g.W - (alone ? 14 : 62) - totals.Sum(Wide) - gap * (totals.Count - 1);
        foreach (var (what, value) in totals)
        {
            at0 = g.Text(at0, 23, what, new SKColor(196, 214, 246));
            at0 = g.Text(at0 + 6, 23, value, White) + gap;
        }

        // The save under the highest name: what it is, then what it did.
        var (hall, reading, shade) = (stop.Hall, stop.Hall.Reading, HallPlates.Shade(stop.Country.Hour));
        var badges = reading.Badges;
        var step = badges.Count > 8 ? 17 : 18;
        var y = foot + 53;
        var stops = g.W - 10 - (badges.Count > 0 ? step * badges.Count : hall.Region == "Alola" ? GiftCloth.Wide("No badges in this game") : 0);
        var who = GiftCloth.Cut(hall.Trainer, 120);
        var next = g.Text(14, y - 1, GiftCloth.Cut(stop.Game, stops - 14 - GiftCloth.Wide(who) - 40, 6), White, 6, shade: shade);
        next = g.Text(next + 10, y + 3, who, Light, shade: shade);
        Sex(g, hall, next + 13, y + 3);
        for (var k = 0; k < badges.Count; k++)
            Badge(g, badges[k], g.W - 10 - step * badges.Count + step / 2f + k * step, y, 1, Mix(stop.Country.Hour.Front, White, 0.2f), alpha);
        if (badges.Count == 0 && hall.Region == "Alola") g.Text(g.W - 10, y + 2, "No badges in this game", new SKColor(150, 176, 220), align: SKTextAlign.Right);
        next = 14;
        foreach (var (what, value) in Facts(stop, true).Where(f => f.What != "Badges" || badges.Count == 0))
        {
            next = g.Text(next, y + 21, what, Label);
            next = g.Text(next + 6, y + 21, value, White) + 20;
        }
        var list = reading.Records;
        if (list.Count == 0 && reading.Unknown) return;
        if (list.Count == 0) { g.Text(14, y + 41, "No facility records.", Label); return; }
        const int most = 8;
        const float wide = 246;
        for (var k = 0; k < Math.Min(list.Count, most); k++)
        {
            var (x, line) = (14 + k % 2 * wide, y + 41 + k / 2 * 14);
            if (k == most - 1 && list.Count > most) { g.Text(x, line, $"and {list.Count - most + 1} more", Label); break; }
            var value = Museum.Count(list[k].Value);
            g.Text(x, line, GiftCloth.Cut($"{list[k].Facility} · {list[k].Label}", wide - 36 - GiftCloth.Wide(value)), Label);
            g.Text(x + wide - 26, line, value, White, align: SKTextAlign.Right);
        }
    }

    /// <summary>The mountains follow the finger.</summary>
    private void PullPeaks(float right)
    {
        if (_stops.Count < 2) return;
        if (_held == Hold.None)
        {
            if (_finger.Start.Y > PeaksEnd * _cloth.Unit) return;
            if (!_going) { Finish(); _pos = _at; }
            (_motion, _held, _going) = (null, Hold.Peaks, true);
        }
        _pos = Math.Clamp(_pos - right / Pitch, 0, _stops.Count - 1);
        _at = (int)MathF.Round(_pos);
        _canvas.InvalidateSurface();
    }

    /// <summary>Let go, they run on by their speed and stop with one in the middle.</summary>
    private void SettlePeaks(Domain.FingerResult result)
    {
        var speed = result == FingerResult.Cancelled ? 0 : _finger.Speed.X / _cloth.Unit;
        var (from, to) = (_pos, Math.Clamp((int)MathF.Round(_pos - speed / Pitch * 320), 0, _stops.Count - 1));
        _at = to;
        if (from == to) { _going = false; _canvas.InvalidateSurface(); return; }
        Play((int)Math.Min(1100, 160 + 70 * MathF.Abs(to - from)), (g, u) => PaintAll(g, _pos = from + (to - from) * (1 - MathF.Pow(1 - u, 2.4f))), () => _going = false);
    }

    private void NonePlates(GiftCloth g, HallHour hour)
    {
        _plates.Back(g, hour, Tapping(PadButton.B));
        g.Text(HallPlates.Beside, 21, "No save on the Home shelf yet.", White, 6, shade: hour.Top);
        _plates.Foot(g, hour, new HallAct("Achievements", "art_achievements", 96, Trophies));
    }
}
