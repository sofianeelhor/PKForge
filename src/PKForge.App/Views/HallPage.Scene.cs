using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;
using static PKForge.App.Views.HallCrew;

namespace PKForge.App.Views;

/// <summary>What the horizon looks like: the team, the walk between victories, one Pokémon, and every victory at once.</summary>
internal sealed partial class HallPage
{
    private static readonly SKColor Ice = new(150, 214, 255), Pale = new(190, 214, 250), Soft = new(176, 204, 244), Quiet = new(128, 156, 206);

    /// <summary>The first victory is a dawn, the latest one full day.</summary>
    private HallHour HourAt(float at) => HallHour.At(_history.Count > 1 ? at / (_history.Count - 1) : 0);

    private string DayOf(int at) => _history.DayOf(at);
    private string Crowned => _info.ClearCount is { } count ? $"Champion {count} time{(count == 1 ? "" : "s")}" : "";

    // ── The land ───────────────────────────────────────────────────────────

    private void Land(GiftCloth g, HallHour hour, int at, bool calm = false)
    {
        // One seen close up stands on its own ground, not on the raised one.
        if (!calm) Raise(g);
        HallLand.Sky(g, hour, clouds: !calm, drift: Drift);
        if (!calm) HallLand.Sun(g, hour, _history.Count, at, up: High);
        for (var d = Math.Min(HallLand.Ridges, at); d > 0; d--) HallLand.Ridge(g, hour, TeamAt(at - d), d);
    }

    private void Standing(GiftCloth g, HallHour hour, IReadOnlyList<HallStand> team, int chosen, float gone = 0) =>
        HallCrew.Standing(g, hour, team, chosen, gone, Seen == View.Team ? member => { Finish(); OpenOne(member); } : null);

    private void Names(GiftCloth g, int at, IReadOnlyList<HallStand> team, int chosen, float alpha = 1)
    {
        if (_touch) TouchNames(g, at, team, chosen, alpha);
        else HallCrew.Names(g, _history.Teams[at].Members, team, chosen, 313 + g.H - 360, 8, alpha);
    }

    private void Heading(GiftCloth g, string title, string day, string extra, float alpha = 1)
    {
        if (alpha <= 0) return;
        g.On(GiftPlane.Flat, alpha: alpha);
        g.Text(14, 16, "HALL OF FAME", Pale);
        var end = g.Text(14, 36, title, White, 6);
        g.Text(end + 12, 40, day, new SKColor(222, 236, 255));
        g.Text(14, 56, extra, Pale);
    }

    private void HeadingOf(GiftCloth g, int at, float alpha = 1)
    {
        if (_touch) Told(g, at, alpha);
        else Heading(g, _history.TitleOf(at), DayOf(at), Crowned.Length > 0 ? $"{_who} · {Crowned}" : _who, alpha);
    }

    private void Legend(GiftCloth g, params ReadOnlySpan<Cap> keys) => HallCrew.Legend(g, button => OnPadButton(button), _says, keys);

    // ── The team ───────────────────────────────────────────────────────────

    private void PaintTeam(GiftCloth g, int at, int chosen, bool legend = true, float names = 1)
    {
        var (hour, team) = (HourAt(at), TeamAt(at));
        Land(g, hour, at);
        for (var i = 0; legend && Seen == View.Team && i < _history.Count; i++)
        {
            var (dot, to) = (HallLand.SunAt(g, _history.Count, i, High), i);
            var (half, tall) = (Math.Clamp((g.W - 52) / _history.Count / 2, 5, _touch ? 24 : 14), _touch ? 21 : 14);
            g.Hit(new SKRect(dot.X - half, dot.Y - tall, dot.X + half, dot.Y + tall), () => WalkTo(to));
        }
        Standing(g, hour, team, chosen);
        Foreground(g, hour);
        Names(g, at, team, chosen, names);
        HeadingOf(g, at);
        if (legend) TeamLegend(g, hour);
    }

    private void TeamLegend(GiftCloth g, HallHour hour)
    {
        if (_touch) { TeamPlates(g, hour); return; }
        var keys = new List<Cap>();
        if (_history.Count > 1) keys.AddRange([new("▲", "", PadButton.Up), new("▼", "Victory", PadButton.Down)]);
        if (_history.Teams[_at].Members.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Pokémon", PadButton.Right)]);
        keys.Add(new("A", "See", PadButton.A));
        keys.Add(new("−", "All", PadButton.Select));
        keys.Add(new("+", _readOnly ? "Share" : "Edit", PadButton.Start));
        keys.Add(new("B", "Back", PadButton.B));
        Legend(g, [.. keys]);
    }

    /// <summary>The light comes up on the oldest ridge first, each one rises in turn, then the team, then its colours.</summary>
    private void PaintArrival(GiftCloth g, float u)
    {
        var (n, at) = (_history.Count, _at);
        var hour = HallHour.Night.To(HourAt(at), Span(u, 0, 0.62f));
        Raise(g);
        HallLand.Sky(g, hour, drift: Drift);
        var climb = Span(u, 0, 0.6f);
        HallLand.Sun(g, hour, n, at * climb, n == 1 ? 90 * (1 - climb) : 0, High);
        var far = Math.Min(HallLand.Ridges, at);
        // Alone, the first sun comes out from behind the ground.
        if (n == 1) g.Rect(0, 262 + g.H - 360, g.W, g.H, hour.Horizon);
        for (var d = far; d > 0; d--) HallLand.Ridge(g, hour, TeamAt(at - d), d, (1 - Span(u, 0.05f + 0.07f * (far - d), 0.27f + 0.07f * (far - d))) * 90);
        var team = TeamAt(at);
        var order = team.OrderBy(s => s.X).ToList();
        Body Pose(HallStand s)
        {
            var i = order.IndexOf(s);
            return new(s, s.X, s.Y + 230 * (1 - Spring((u - 0.42f - 0.025f * i) / 0.2f)), team.Count == 1 ? 1.5f : 1, 1 - Span(u, 0.66f + 0.035f * i, 0.76f + 0.035f * i));
        }
        var risen = Span(u, 0.34f, 0.54f);
        Group(g, hour, team, Pose, 110 * (1 - risen), risen > 0);
        Foreground(g, hour);
        var said = Math.Clamp((u - 0.84f) / 0.16f, 0, 1);
        Names(g, at, team, -1, said);
        HeadingOf(g, at, said);
        if (_touch) g.Layer(said, () => TeamLegend(g, hour));
    }

    /// <summary>
    /// Between two victories. Going back, the older team leaves its ridge, grows and takes its colours while the newer
    /// one sinks at our feet; going on, the same the other way.
    /// </summary>
    private void PaintWalk(GiftCloth g, float pos)
    {
        var newer = (int)MathF.Ceiling(pos - 0.002f);
        var older = newer - 1;
        var u = newer - pos;
        if (u < 0.003f || older < 0) { PaintTeam(g, Math.Max(0, newer), -1); return; }
        var (hour, e) = (HourAt(pos), Ease(u));
        Raise(g);
        HallLand.Sky(g, hour, drift: Drift);
        HallLand.Sun(g, hour, _history.Count, pos, up: High);
        for (var k = Math.Min(HallLand.Ridges, older); k > 0; k--) HallLand.Ridge(g, hour, TeamAt(older - k), k + 1 - e);
        // Its ridge gives way under it.
        HallLand.Ridge(g, hour, [], 1, 100 * e);

        var low = HallLand.RidgeAt(g, 1);
        var team = TeamAt(older);
        var spread = HallLand.Spread(team).ToDictionary(s => s.Stand.Member, s => s.X);
        Group(g, hour, team, s => new Body(s,
            (low.X + spread[s.Member]) * (1 - e) + s.X * e,
            (low.Y - s.Lift * 0.3f) * (1 - e) + s.Y * e,
            0.5f + 0.5f * e, 1 - Span(e, 0.35f, 1)), 90 * (1 - e));

        var gone = TeamAt(newer);
        Group(g, hour, gone, s => new Body(s, s.X, s.Y + 300 * MathF.Pow(e, 1.5f), 1, e * 0.8f), 170 * e, e < 0.8f);
        Foreground(g, hour);
        var at = u < 0.5f ? newer : older;
        // Passing by, only the title is read.
        if (_goal == at) Names(g, at, TeamAt(at), -1, MathF.Abs(1 - 2 * u));
        HeadingOf(g, at);
        TeamLegend(g, hour);
    }

    // ── One Pokémon ────────────────────────────────────────────────────────

    private void SeeLand(GiftCloth g, int at)
    {
        if (_touch) _figure.Head = HeadOf();
        Land(g, _figure.EveningAt(at), at, calm: true);
    }

    private string ItemOf(int item)
    {
        var names = _session.GetHeldItemNames();
        return item < names.Count ? names[item] : "";
    }

    private void PaintSee(GiftCloth g, int at, int member)
    {
        _figure.Paint(g, at, member, Seen == View.See);
        SeeLegend(g);
    }

    private void SeeLegend(GiftCloth g)
    {
        if (_touch) { SeePlates(g); return; }
        var keys = new List<Cap>();
        if (_history.Teams[_at].Members.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Pokémon", PadButton.Right)]);
        if (_history.Count > 1) keys.AddRange([new("▲", "", PadButton.Up), new("▼", "Victory", PadButton.Down)]);
        keys.Add(new("B", "Team", PadButton.B));
        Legend(g, [.. keys]);
    }

    /// <summary>The chosen one steps forward while evening falls on the rest.</summary>
    private void PaintCloser(GiftCloth g, float u)
    {
        var e = Ease(u);
        var (hour, team, runner) = (HourAt(_at), TeamAt(_at), _history.RunnerOf(_at, _member));
        Land(g, hour, _at);
        Group(g, hour, [.. team.Where(s => s.Member != _member)], s => new Body(s, s.X, s.Y, 1, 0.5f + 0.5f * e));
        Foreground(g, hour);
        g.Layer(e, () => SeeLand(g, _at));
        if (team.FirstOrDefault(s => s.Member == _member) is { Art: { } art } stand)
        {
            g.On(GiftPlane.Flat);
            var from = HallArt.ScaleOf(art) * (team.Count == 1 ? 1.5f : 1);
            g.Picture(art.Image, art.Drawn, stand.X + (g.W - 154 - stand.X) * e, stand.Y - High + (HallFigure.Feet(g, _figure.Climb(g, runner)) - stand.Y + High) * e, from + (HallFigure.ScaleOf(art) - from) * e, feet: true);
        }
        g.Layer(e, () => { _figure.Ground(g, _at, _figure.Climb(g, runner), _at, runner); _figure.Words(g, _at, _member); });
        HeadingOf(g, _at, 1 - 2 * e);
        Names(g, _at, team, _member, 1 - 2 * e);
    }

    private void PaintBetween(GiftCloth g, int at, int member, int to, int next, int way, float u)
    {
        _figure.Between(g, at, member, to, next, way, u);
        SeeLegend(g);
    }

    // ── Every victory ──────────────────────────────────────────────────────

    private HallHour EarthHour(float at) => HallHour.At(MathF.Round((_history.Count > 1 ? at / (_history.Count - 1) : 0) * 4) / 4);

    private void MakeStrata(GiftCloth g, HallStrata strata, float at, float foot, float top) =>
        strata.Make(_history, g.Pixel, g.W, foot, top, EarthHour(at), EarthOf);

    private void AllSky(GiftCloth g, float at)
    {
        var hour = EarthHour(at);
        HallLand.Sky(g, hour with { Top = Mix(hour.Top, hour.Front, 0.3f), Middle = Mix(hour.Middle, hour.Front, 0.3f), Horizon = Mix(hour.Horizon, hour.Front, 0.3f) }, 250, clouds: false);
    }

    private void AllWords(GiftCloth g, int at, float alpha = 1)
    {
        if (_touch) AllTold(g, at, alpha);
        else Heading(g, _history.TitleOf(at), DayOf(at), $"{at + 1} of {_history.Count}" + (Crowned.Length > 0 ? $" · {Crowned}" : ""), alpha);
    }

    private void PaintAll(GiftCloth g, float at)
    {
        AllSky(g, at);
        MakeStrata(g, _strata, at, g.H - 22, 126 + (g.H - 360) / 2 + (_history.Count > 1 ? 0 : 50));
        _strata.Paint(g);
        _strata.Mark(g, at, false, IconOf);
        AllWords(g, (int)MathF.Round(at));
        if (_touch) { AllPlates(g, (int)MathF.Round(at)); return; }
        var keys = new List<Cap>();
        if (_history.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Victory", PadButton.Right), new("L", "First", PadButton.L), new("R", "Latest", PadButton.R)]);
        keys.Add(new("B", "Team", PadButton.B));
        Legend(g, [.. keys]);
    }

    /// <summary>The view sinks into the hill: the layers come up from under the team.</summary>
    private void PaintDown(GiftCloth g, float u)
    {
        var e = Ease(u);
        PaintTeam(g, _at, _member, legend: false, names: 1 - e * 3);
        var over = Span(u, 0.55f, 1);
        g.Layer(over, () => { AllSky(g, _at); AllWords(g, _at); });
        MakeStrata(g, _strata, _at, g.H - 22, 126 + (g.H - 360) / 2 + (_history.Count > 1 ? 0 : 50));
        _strata.Paint(g, 240 * (1 - e));
        if (e > 0.97f) _strata.Mark(g, _at, false, IconOf);
    }

    // ── Changing it ────────────────────────────────────────────────────────

    private (string Icon, string Title, string Detail) Words(Deed deed)
    {
        var (title, how) = HallHistory.Entering(_info);
        var many = _history.Count == 1 ? "The only team leaves." : $"All {_history.Count} teams leave.";
        return deed switch
        {
            Deed.Add => ("px_create", "Add the party", $"Your party enters as {title}{(how.Length > 0 ? ", " + how : "")}."),
            Deed.Remove => ("px_clear", $"Remove {_history.TitleOf(_at)}", "Only this team leaves. Restore points can undo it."),
            Deed.Empty => ("px_delete", "Empty it all", $"{many} Restore points can undo it."),
            _ => ("art_export", "Share picture", _readOnly ? $"This view, without the {Around}. In Hardcore mode the teams can't be changed." : $"This view, without the {Around}."),
        };
    }

    private void PaintEdit(GiftCloth g)
    {
        var hour = HourAt(_at);
        Land(g, hour, _at);
        Standing(g, hour, TeamAt(_at), -1);
        Foreground(g, hour);
        var deeds = Deeds();
        _deed = Math.Clamp(_deed, 0, Math.Max(0, deeds.Count - 1));
        if (_touch) { EditPlates(g, hour, deeds); return; }
        HeadingOf(g, _at);
        var (x, y) = (14f, 308 + g.H - 360);
        for (var k = 0; k < deeds.Count; k++)
        {
            var (icon, title, _) = Words(deeds[k]);
            var on = k == _deed;
            g.Icon(icon, x + 8, y, on ? Ice : Quiet);
            var end = g.Text(x + (on ? 25 : 21), y - 1, title, on ? White : Quiet, on ? 6 : 3);
            var (index, left) = (k, x);
            g.Hit(new SKRect(left - 6, y - 14, end + 12, y + 12), () =>
            {
                if (_deed == index) OnPadButton(PadButton.A);
                else _deed = index;
            });
            x = end + 28;
        }
        g.Text(14, y + 20, Words(deeds[_deed]).Detail, Soft);
        var keys = new List<Cap>();
        if (deeds.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Choose", PadButton.Right)]);
        keys.AddRange([new("A", "OK", PadButton.A), new("B", "Back", PadButton.B)]);
        Legend(g, [.. keys]);
    }

    private void PaintBefore(GiftCloth g)
    {
        if (_history.Count == 0) PaintNone(g);
        else PaintEdit(g);
        g.Hits.Clear();
    }

    /// <summary>The change as it will be: the team already in the shade, or the party already standing there.</summary>
    private void PaintAsk(GiftCloth g)
    {
        var adding = _asked == Deed.Add;
        var hour = adding ? HallHour.At(_history.Count == 0 ? 0 : 1) : HourAt(_at);
        var (_, title, detail) = Words(_asked);
        if (adding)
        {
            Raise(g);
            HallLand.Sky(g, hour, drift: Drift);
            HallLand.Sun(g, hour, _history.Count + 1, _history.Count, up: High);
            for (var d = Math.Min(HallLand.Ridges, _history.Count); d > 0; d--) HallLand.Ridge(g, hour, TeamAt(_history.Count - d), d);
            Standing(g, hour, _partyStands, -1);
            Foreground(g, hour);
            if (!_touch) Heading(g, HallHistory.Entering(_info).Title, "", _who);
        }
        else
        {
            Land(g, hour, _at);
            Standing(g, hour, TeamAt(_at), -1, 1);
            Foreground(g, hour);
            if (!_touch) HeadingOf(g, _at);
        }
        g.On(GiftPlane.Flat);
        if (_touch) { AskPlates(g, hour, title, detail); return; }
        var y = 311 + g.H - 360;
        if (_busy) { g.Text(14, y, "Saving…", White, 6); return; }
        var end = g.Text(14, y, title + "?", White, 6);
        var room = g.W - end - 24;
        if (GiftCloth.Wide(detail) <= room) g.Text(end + 12, y + 4, detail, Soft);
        else g.Text(14, y + 19, GiftCloth.Cut(detail, g.W - 170), Soft);
        Legend(g, new Cap("A", adding ? "Add" : _asked == Deed.Remove ? "Remove" : "Empty", PadButton.A), new Cap("B", adding ? "Cancel" : "Keep", PadButton.B));
    }

    /// <summary>The way still to go.</summary>
    private static void Mountain(GiftCloth g, HallHour hour, float peak)
    {
        var low = g.H - 360;
        static float Bump(float x, float wide, float power) => MathF.Exp(-MathF.Pow(MathF.Abs(x / wide), power));
        using var mountain = HallLand.Ground(g, x => low + 214 - 86 * Bump(x - peak, 74, 1.35f) - 26 * Bump(x - peak + 120, 60, 2) - 18 * Bump(x - peak - 110, 50, 2) + 3 * MathF.Sin(x / 17));
        using var haze = HallLand.Steps(g.Pixel, 172 + low, 236 + low, hour.Far, Mix(hour.Far, hour.Horizon, 0.5f), 5);
        g.On(GiftPlane.Flat);
        g.Shaded(mountain, haze);
    }

    /// <summary>No victory yet: before dawn, the party on its way, and an empty place where the first sun will rise.</summary>
    private void PaintNone(GiftCloth g)
    {
        var (hour, low) = (HallHour.Night, g.H - 360);
        Raise(g);
        HallLand.Sky(g, hour, drift: Drift);
        Mountain(g, hour, g.W - 170);
        Group(g, hour, _partyFar, s => new Body(s, s.X, s.Y, 0.5f, 0.3f));
        Foreground(g, hour);
        g.On(GiftPlane.Flat);
        var sun = HallLand.SunAt(g, 1, 0);
        if (_touch) sun.Y -= 30;
        for (var k = 0; k < 12; k++)
        {
            var (x, y) = (sun.X + 11 * MathF.Cos(k * MathF.PI / 6), sun.Y + 11 * MathF.Sin(k * MathF.PI / 6));
            g.Rect(x - 1, y - 1, x + 1, y + 1, White.WithAlpha(170));
        }
        if (_touch) { NonePlates(g, hour); return; }
        Heading(g, "No victory yet", "", Crowned.Length > 0 && _info.ClearCount > 0 ? $"{_who} · {Crowned}" : _who);
        g.Text(14, 311 + low, "The team that beats the League will stand here.", Soft);
        if (Deeds().Contains(Deed.Add)) Legend(g, new Cap("A", "Add the party", PadButton.A), new Cap("B", "Back", PadButton.B));
        else Legend(g, new Cap("B", "Back", PadButton.B));
    }
}
