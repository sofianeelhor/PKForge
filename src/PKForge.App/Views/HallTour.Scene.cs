using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;
using static PKForge.App.Views.HallCrew;

namespace PKForge.App.Views;

/// <summary>What the journey looks like: a land and its champions, the way to the next, and all of them as mountains.</summary>
internal sealed partial class HallTour
{
    private static readonly SKColor Ice = new(150, 214, 255), Label = new(150, 180, 226), Light = new(214, 230, 255);

    // The team stands this much higher than in a save's own hall: the ground has more to say here.
    private const float Up = 47;
    // Older victories seen behind the one shown: the landmark needs the rest of the horizon.
    private const int Far = 3;

    private static float Foot(GiftCloth g) => g.H - 360 + 255;

    // ── A land ─────────────────────────────────────────────────────────────

    private static void Country(GiftCloth g, Stop stop, HallHour hour, float drift, bool clouds = true, float aside = 0)
    {
        HallLand.Sky(g, hour, clouds: clouds, drift: drift);
        if (stop.Country.Wet) stop.Country.Ground(g, hour);
        stop.Country.Landmark(g, hour, aside);
        if (!stop.Country.Wet) stop.Country.Ground(g, hour);
    }

    private void Ridges(GiftCloth g, HallHour hour, int stop, int won, float down = 0)
    {
        if (down >= 90) return;
        for (var d = Math.Min(Far, won); d > 0; d--) HallLand.Ridge(g, hour, TeamAt(stop, won - d), d, down);
    }

    /// <summary>Under the hill the team stands on, the earth its story is written in.</summary>
    internal static void Earth(GiftCloth g, HallHour hour, float from = 28)
    {
        g.On(GiftPlane.Flat);
        var top = Foot(g) + from;
        var colour = Mix(hour.Front, new SKColor(0, 0, 8), 0.34f);
        using var path = HallLand.Ground(g, x => top + 2.4f * MathF.Sin(x / 41 + 1) + 1.4f * MathF.Sin(x / 17));
        g.Path(path, colour);
        for (var k = 0; k < 54; k++)
        {
            var (x, y) = (HallLand.NoiseOf(k * 3 + 1) * g.W, top + 6 + HallLand.NoiseOf(k * 7 + 2) * 40);
            g.Rect(x, y, x + 3 + HallLand.NoiseOf(k * 5 + 4) * 8, y + 1, Mix(colour, White, k % 2 == 0 ? 0.08f : 0.045f));
        }
    }

    private static readonly SKPoint Raised = new(0, -Up);

    private void PaintLand(GiftCloth g)
    {
        var (stop, hour, team) = (Here, Here.Country.Hour, TeamAt(_at, Here.Won));
        g.Moved = Raised;
        Country(g, stop, hour, Drift);
        Ridges(g, hour, _at, stop.Won);
        Standing(g, hour, team, _member, tap: member => { Finish(); OpenOne(member); });
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        Earth(g, hour);
        Words(g, _at, stop.Won, _member);
        Road(g, _at, hour);
        LandLegend(g, hour);
    }

    private void LandLegend(GiftCloth g, HallHour hour)
    {
        if (_touch) { LandPlates(g, hour); return; }
        var keys = new List<Cap>();
        if (Seen == View.Team)
        {
            if (Team.Members.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Pokémon", PadButton.Right)]);
            keys.AddRange([new("A", "See", PadButton.A), new("B", "Back", PadButton.B)]);
        }
        else
        {
            if (_stops.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Save", PadButton.Right)]);
            if (Here.History.Count > 1) keys.AddRange([new("▲", "", PadButton.Up), new("▼", "Victory", PadButton.Down)]);
            keys.Add(new("A", "Open save", PadButton.A));
            if (Team.Members.Count > 0) keys.Add(new("X", "Team", PadButton.X));
            keys.AddRange([new("−", "All saves", PadButton.Select), new("Y", "Achievements", PadButton.Y), new("B", "Back", PadButton.B)]);
        }
        Legend(g, button => OnPadButton(button), "", [.. keys]);
    }

    // ── What is written ────────────────────────────────────────────────────

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Which team stands there, and when it won.</summary>
    private static (string Title, string Detail) Which(Stop stop, int won)
    {
        var (history, reading) = (stop.History, stop.Hall.Reading);
        if (!stop.Parted)
        {
            var parts = new[] { history.DayOf(won), history.Count > 1 ? $"{won + 1} of {history.Count}" : "" };
            return (history.TitleOf(won), string.Join(" · ", parts.Where(p => p.Length > 0)));
        }
        if (reading.Unknown) return (stop.Hall.Party.Count > 0 ? "Party today" : "", "");
        var party = stop.Hall.Party.Count > 0 ? "party today" : "";
        if (!stop.Hall.IsChampion) return ("No victory yet", party.Length > 0 ? "Party today" : "");
        var detail = string.Join(" · ", new[] { reading.FirstClearDate is { } day ? Day(day) : "", party }.Where(p => p.Length > 0));
        return ("Champion", detail == party && party.Length > 0 ? "Party today" : detail);
    }

    private static string FirstClear(MuseumReading reading) => reading.FirstClearDate is { } day ? Day(day) : reading.FirstClearPlayTime is { } time ? $"{time} played" : "";

    private void Words(GiftCloth g, int at, int won, int chosen, float alpha = 1)
    {
        if (alpha <= 0) return;
        if (_touch) { Told(g, _stops[at], at, won, chosen, alpha); return; }
        var (stop, foot) = (_stops[at], Foot(g));
        var (title, detail) = Which(stop, won);
        // The names never run into the victory written at their left.
        Names(g, stop.History.Teams[won].Members, TeamAt(at, won), chosen, foot + 11, 24 + Math.Max(GiftCloth.Wide(title, 6), GiftCloth.Wide(detail)), alpha);
        g.On(GiftPlane.Flat, alpha: alpha);
        g.Text(14, foot + 8, title, White, 6);
        g.Text(14, foot + 27, detail, Ice);
        Story(g, stop, foot + 50, false, alpha);
    }

    /// <summary>The game, who played it, its badges and its numbers; with <paramref name="records"/>, the game's own records too.</summary>
    private static void Story(GiftCloth g, Stop stop, float y, bool records, float alpha = 1)
    {
        var (hall, reading, hour) = (stop.Hall, stop.Hall.Reading, stop.Country.Hour);
        g.On(GiftPlane.Flat, alpha: alpha);
        var badges = reading.Badges;
        var step = badges.Count > 8 ? 17 : 18;
        var end = g.W - 14 - (badges.Count > 0 ? step * badges.Count : hall.Region == "Alola" ? GiftCloth.Wide("No badges in this game") : 0);
        var who = GiftCloth.Cut(hall.Trainer, 120);
        var x = g.Text(14, y, GiftCloth.Cut(stop.Game, end - 14 - GiftCloth.Wide(who) - 40, 6), White, 6);
        x = g.Text(x + 10, y + 3, who, Light);
        Sex(g, hall, x + 10, y + 3);
        for (var k = 0; k < badges.Count; k++)
            Badge(g, badges[k], g.W - 14 - step * badges.Count + step / 2f + k * step, y, 1, Mix(hour.Front, White, 0.2f), alpha);
        if (badges.Count == 0 && hall.Region == "Alola") g.Text(g.W - 14, y + 2, "No badges in this game", new SKColor(150, 176, 220), align: SKTextAlign.Right);

        x = 14;
        y += 20;
        foreach (var (what, value) in Facts(stop, records))
        {
            x = g.Text(x, y, what, Label);
            x = g.Text(x + 6, y, value, White) + 20;
        }
        if (!records) return;
        var list = reading.Records;
        if (list.Count == 0 && reading.Unknown) return;
        if (list.Count == 0) { g.Text(14, y + 17, "No facility records.", Label); return; }
        const int most = 12;
        var columns = list.Count < 7 ? 2 : 3;
        var wide = (g.W - 12) / columns;
        for (var k = 0; k < Math.Min(list.Count, most); k++)
        {
            var (left, line) = (14 + k % columns * wide, y + 16 + k / columns * 12.5f);
            if (k == most - 1 && list.Count > most) { g.Text(left, line, $"and {list.Count - most + 1} more", Label); break; }
            var value = Museum.Count(list[k].Value);
            g.Text(left, line, GiftCloth.Cut($"{list[k].Facility} · {list[k].Label}", wide - 26 - GiftCloth.Wide(value)), Label);
            g.Text(left + wide - 16, line, value, White, align: SKTextAlign.Right);
        }
    }

    private static List<(string What, string Value)> Facts(Stop stop, bool every)
    {
        var hall = stop.Hall;
        var facts = new List<(string, string)>();
        if (!hall.Reading.Unknown && (every || hall.Champions > 1)) facts.Add(("Champion", Crowned(hall)));
        if (stop.Time.Length > 0) facts.Add(("Played", stop.Time));
        if (hall.BadgeCount is { } badges) facts.Add(("Badges", $"{badges.Earned}/{badges.Total}"));
        if (hall.DexTotal > 0) facts.Add(("Pokédex", $"{Museum.Count(hall.DexCaught)}/{Museum.Count(hall.DexTotal)}"));
        facts.Add(("Pokémon", Museum.Count(hall.Pokemon)));
        if (FirstClear(hall.Reading) is { Length: > 0 } first) facts.Add(("First clear", first));
        return facts;
    }

    private static string Crowned(MuseumHall hall) => hall.Champions > 1 ? $"{Museum.Count(hall.Champions)} times" : hall.IsChampion ? "Yes" : "Not yet";

    private static void Sex(GiftCloth g, MuseumHall hall, float x, float y)
    {
        if (hall.Gender is 0 or 1 && hall.Generation > 1)
            g.Icon(hall.Gender == 0 ? "art_male" : "art_female", x, y, hall.Gender == 0 ? new SKColor(120, 190, 255) : new SKColor(255, 150, 180));
    }

    private static void Badge(GiftCloth g, TrainerBadge badge, float x, float y, float scale, SKColor missing, float alpha = 1)
    {
        if (BadgeArt.Image(BadgeArt.KeyOf(badge.Region, badge.Name)) is { } image)
            g.Picture(image, SKRect.Create(16, 16), x, y, scale, alpha: alpha, tint: badge.Obtained ? null : missing);
        else g.Disc(x, y, 5 * scale, badge.Obtained ? Gold : missing);
    }

    // ── The road ───────────────────────────────────────────────────────────

    /// <summary>One stop per save across the sky, the one at <paramref name="pos"/> large; a game nobody has won yet is dim.</summary>
    private void Road(GiftCloth g, float pos, HallHour hour)
    {
        if (_touch) { TouchRoad(g, pos, hour); return; }
        g.On(GiftPlane.Flat);
        var (left, span, gap, _) = RoadOf(g);
        for (var x = left - 30; _stops.Count > 1 && x <= left + span + 30; x += 6)
        {
            var y = RoadHeight(x, left, span);
            g.Rect(x, y, x + 2, y + 1, Mix(hour.Middle, White, 0.5f));
        }
        for (var i = 0; i < _stops.Count; i++)
        {
            var (x, y, size) = OnRoad(g, i, pos);
            GameIcon(g, _stops[i], x, y, size, Near(i, pos));
            var (to, half) = (i, Math.Clamp(gap / 2, 7, 16));
            if (i != _at) g.Hit(new SKRect(x - half, 0, x + half, 40), () => TravelTo(to));
        }
    }

    private static float Near(int i, float pos) => Math.Clamp(1 - MathF.Abs(i - pos), 0, 1);

    private const float Large = 32;

    private (float Left, float Span, float Gap, float Small) RoadOf(GiftCloth g)
    {
        var n = _stops.Count;
        var gap = n > 1 ? Math.Min(30, (g.W - 40 - Large) / (n - 1)) : 0;
        var span = gap * (n - 1) + Large - 16;
        return (g.W / 2 - span / 2, span, gap, gap > 19 || n == 1 ? 16 : 14);
    }

    private static float RoadHeight(float x, float left, float span) => 25 - 9 * MathF.Sin(MathF.PI * Math.Clamp((x - left) / span, 0, 1));

    private (float X, float Y, float Size) OnRoad(GiftCloth g, int i, float pos)
    {
        if (_touch) return OnTouchRoad(g, i, pos);
        var (left, span, gap, small) = RoadOf(g);
        var x = left + i * gap + (Large - 16) * Math.Clamp(i - pos + 0.5f, 0, 1);
        return (x, RoadHeight(x, left, span) + 3 * Near(i, pos), small + (Large - small) * Near(i, pos));
    }

    /// <summary>The game's own icon; one without any has its first Pokémon.</summary>
    private void GameIcon(GiftCloth g, Stop stop, float x, float y, float size, float near)
    {
        var alpha = !stop.Unwon ? 1 : 0.4f + 0.6f * Math.Clamp(near * 2, 0, 1);
        if (stop.Icon is { } icon)
        {
            g.Detailed(icon, x, y, size * icon.Width / Math.Max(icon.Width, icon.Height), alpha, smooth: true);
            return;
        }
        if (stop.History.Teams[^1].Members is not [var first, ..]) return;
        if (!_sprites.TryGetShowdownIcon(HallArt.LookOf(first), () => { _published = ""; Repaint(); }, out var sheet, out var cell) || sheet is null) return;
        g.Clip(new SKRect(x - 20, y - 15, x + 20, y + 15), () => g.Picture(SpriteImages.Of(sheet), new SKRect(cell.Left, cell.Top, cell.Right, cell.Bottom), x, y, 1, alpha: alpha));
    }

    // ── Passages ───────────────────────────────────────────────────────────

    private void PaintArrival(GiftCloth g, float u)
    {
        var (stop, team) = (Here, TeamAt(_at, Here.Won));
        var hour = HallHour.Night.To(stop.Country.Hour, Span(u, 0, 0.6f));
        g.Moved = Raised;
        HallLand.Sky(g, hour, drift: Drift);
        if (stop.Country.Wet) stop.Country.Ground(g, hour);
        g.Moved = new(0, -Up + 90 * (1 - Span(u, 0, 0.45f)));
        stop.Country.Landmark(g, hour);
        g.Moved = Raised;
        if (!stop.Country.Wet) stop.Country.Ground(g, hour);
        var far = Math.Min(Far, stop.Won);
        for (var d = far; d > 0; d--) HallLand.Ridge(g, hour, TeamAt(_at, stop.Won - d), d, (1 - Span(u, 0.12f + 0.08f * (far - d), 0.42f + 0.08f * (far - d))) * 90);
        Rising(g, hour, team, u, 0.36f);
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        Earth(g, hour);
        var said = Math.Clamp((u - 0.8f) / 0.2f, 0, 1);
        Words(g, _at, stop.Won, -1, said);
        g.Layer(Span(u, 0.55f, 0.85f), () => Road(g, _at, hour));
        g.Layer(said, () => LandLegend(g, hour));
    }

    private static void Rising(GiftCloth g, HallHour hour, IReadOnlyList<HallStand> team, float u, float from)
    {
        var order = team.OrderBy(s => s.X).ToList();
        var each = (1 - from) * 0.05f;
        Body Pose(HallStand s)
        {
            var i = order.IndexOf(s);
            var start = from + each * i;
            return new(s, s.X, s.Y + 230 * (1 - Spring((u - start) / ((1 - from) * 0.45f))), team.Count == 1 ? AloneScale(s) : 1, 1 - Span(u, start + (1 - from) * 0.25f, start + (1 - from) * 0.55f));
        }
        var risen = Span(u, from - 0.05f, from + (1 - from) * 0.4f);
        Group(g, hour, team, Pose, 110 * (1 - risen), risen > 0);
    }

    /// <summary>The team was still being read when its land came up: it steps in.</summary>
    private void PaintRise(GiftCloth g, float u)
    {
        var (stop, hour) = (Here, Here.Country.Hour);
        g.Moved = Raised;
        Country(g, stop, hour, Drift);
        Ridges(g, hour, _at, stop.Won);
        Rising(g, hour, TeamAt(_at, stop.Won), u, 0);
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        Earth(g, hour);
        Words(g, _at, stop.Won, -1);
        Road(g, _at, hour);
        LandLegend(g, hour);
    }

    /// <summary>
    /// Between two saves: the light turns into the next region's, its landmark slides in slowly on the horizon and the
    /// teams pass quickly in front.
    /// </summary>
    private void PaintTravel(GiftCloth g, float pos)
    {
        var a = Math.Clamp((int)MathF.Floor(pos), 0, _stops.Count - 1);
        var b = Math.Min(a + 1, _stops.Count - 1);
        var e = a == b ? 0 : pos - a;
        var (from, to) = (_stops[a], _stops[b]);
        var hour = from.Country.Hour.To(to.Country.Hour, e);
        g.Moved = Raised;
        HallLand.Sky(g, hour, drift: Drift - pos * 1.6f);
        void Sea(Stop stop, float alpha) { if (stop.Country.Wet) g.Layer(alpha, () => stop.Country.Ground(g, hour)); }
        void Land(Stop stop, float alpha) { if (!stop.Country.Wet) g.Layer(alpha, () => stop.Country.Ground(g, hour)); }
        // The one leaving stays whole under the one coming.
        Sea(from, to.Country.Wet ? 1 : 1 - e);
        if (!from.Country.Wet) Sea(to, e);
        g.Layer(1 - e, () => from.Country.Landmark(g, hour, -420 * e));
        g.Layer(e, () => to.Country.Landmark(g, hour, 420 * (1 - e)));
        Land(from, to.Country.Wet ? 1 - e : 1);
        if (from.Country.Wet) Land(to, e);
        Ridges(g, hour, a, from.Won, 90 * Math.Min(1, 3 * e));
        if (b != a) Ridges(g, hour, b, to.Won, 90 * Math.Min(1, 3 * (1 - e)));
        void Crew(int stop, float dx)
        {
            if (MathF.Abs(dx) >= 720) return;
            g.Moved = new(MathF.Round(dx), -Up);
            var team = TeamAt(stop, _stops[stop].Won);
            Standing(g, hour, team, -1);
        }
        Crew(a, -720 * e);
        if (b != a) Crew(b, 720 * (1 - e));
        g.Moved = Raised;
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        Earth(g, hour);
        // Passing by, nothing is read; only what is left and where it ends.
        var near = (int)MathF.Round(pos);
        if (near == _at || near == _start) Words(g, near, _stops[near].Won, -1, Math.Clamp(1 - 3 * MathF.Abs(pos - near), 0, 1));
        Road(g, pos, hour);
        LandLegend(g, hour);
    }

    /// <summary>Between two victories: the older team steps out of its ridge as the newer one sinks into the hill.</summary>
    private void PaintWalk(GiftCloth g, float pos)
    {
        var (stop, hour) = (Here, Here.Country.Hour);
        var newer = Math.Clamp((int)MathF.Ceiling(pos - 0.002f), 0, stop.History.Count - 1);
        var older = Math.Max(0, newer - 1);
        var u = older == newer ? 0 : newer - pos;
        var e = Ease(u);
        g.Moved = Raised;
        Country(g, stop, hour, Drift);
        for (var k = Math.Min(Far, older); k > 0; k--) HallLand.Ridge(g, hour, TeamAt(_at, older - k), k + 1 - e);
        if (older != newer)
        {
            HallLand.Ridge(g, hour, [], 1, 100 * e);
            var low = HallLand.RidgeAt(g, 1);
            var team = TeamAt(_at, older);
            var spread = HallLand.Spread(team).ToDictionary(s => s.Stand.Member, s => s.X);
            Group(g, hour, team, s => new Body(s,
                (low.X + spread[s.Member]) * (1 - e) + s.X * e,
                (low.Y - s.Lift * 0.3f) * (1 - e) + s.Y * e,
                0.5f + 0.5f * e, 1 - Span(e, 0.35f, 1)), 90 * (1 - e));
        }
        Group(g, hour, TeamAt(_at, newer), s => new Body(s, s.X, s.Y + 300 * MathF.Pow(e, 1.5f), 1, e * 0.8f), 170 * e, e < 0.8f);
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        Earth(g, hour);
        var at = u < 0.5f ? newer : older;
        var (title, detail) = Which(stop, at);
        if (_touch) Told(g, stop, _at, at, -1, 1, at == stop.Won ? MathF.Abs(1 - 2 * u) : 0);
        else
        {
            if (at == stop.Won) Names(g, stop.History.Teams[at].Members, TeamAt(_at, at), -1, Foot(g) + 11, 24 + Math.Max(GiftCloth.Wide(title, 6), GiftCloth.Wide(detail)), MathF.Abs(1 - 2 * u));
            g.On(GiftPlane.Flat);
            g.Text(14, Foot(g) + 8, title, White, 6);
            g.Text(14, Foot(g) + 27, detail, Ice);
            Story(g, stop, Foot(g) + 50, false);
        }
        Road(g, _at, hour);
        LandLegend(g, hour);
    }

    // ── One Pokémon ────────────────────────────────────────────────────────

    private void SeeLand(GiftCloth g, int won)
    {
        var hour = _figure.EveningAt(won);
        if (_touch) _figure.Head = HeadOf();
        // The landmark steps aside from what is written about the Pokémon.
        Country(g, Here, hour, 0, clouds: false, aside: 170);
        Ridges(g, hour, _at, won);
    }

    private void PaintSee(GiftCloth g)
    {
        _figure.Paint(g, Here.Won, _member, true);
        SeeLegend(g);
    }

    private void SeeLegend(GiftCloth g)
    {
        if (_touch) { SeePlates(g); return; }
        var keys = new List<Cap>();
        if (Team.Members.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Pokémon", PadButton.Right)]);
        if (Here.History.Count > 1) keys.AddRange([new("▲", "", PadButton.Up), new("▼", "Victory", PadButton.Down)]);
        keys.Add(new("B", "Team", PadButton.B));
        Legend(g, button => OnPadButton(button), "", [.. keys]);
    }

    private void PaintBetween(GiftCloth g, int won, int member, int to, int next, int way, float u)
    {
        _figure.Between(g, won, member, to, next, way, u);
        SeeLegend(g);
    }

    /// <summary>The chosen one steps forward while evening falls on the rest.</summary>
    private void PaintCloser(GiftCloth g, float u)
    {
        var (e, stop, hour) = (Ease(u), Here, Here.Country.Hour);
        var (team, runner) = (TeamAt(_at, stop.Won), stop.History.RunnerOf(stop.Won, _member));
        g.Moved = Raised;
        Country(g, stop, hour, Drift);
        Ridges(g, hour, _at, stop.Won);
        Group(g, hour, [.. team.Where(s => s.Member != _member)], s => new Body(s, s.X, s.Y, 1, 0.5f + 0.5f * e));
        HallLand.Hill(g, hour);
        g.Moved = SKPoint.Empty;
        Earth(g, hour);
        Words(g, _at, stop.Won, _member, 1 - 2 * e);
        if (e < 0.5f) g.Layer(1 - 2 * e, () => Road(g, _at, hour));
        g.Layer(e, () => SeeLand(g, stop.Won));
        var climb = _figure.Climb(g, runner);
        if (team.FirstOrDefault(s => s.Member == _member) is { Art: { } art } stand)
        {
            g.On(GiftPlane.Flat);
            var from = HallArt.ScaleOf(art) * (team.Count == 1 ? AloneScale(stand) : 1);
            var y = stand.Y - Up;
            g.Picture(art.Image, art.Drawn, stand.X + (g.W - 154 - stand.X) * e, y + (HallFigure.Feet(g, climb) - y) * e, from + (HallFigure.ScaleOf(art) - from) * e, feet: true);
        }
        g.Layer(e, () => { _figure.Ground(g, stop.Won, climb, stop.Won, runner); _figure.Words(g, stop.Won, _member); });
    }

    // ── Every save ─────────────────────────────────────────────────────────

    private float PeakAt(GiftCloth g, int i, float pos)
    {
        // Wide enough apart for a finger, they move past the middle of the screen.
        if (_touch) return g.W / 2 + (i - pos) * Pitch;
        var gap = PeakGap(g.W);
        return g.W / 2 - gap * (_stops.Count - 1) / 2 + i * gap;
    }

    private float PeakGap(float wide) => _touch ? Pitch : Math.Min(38, (wide - 44) / Math.Max(1, _stops.Count - 1));

    private int NearestPeak(float x)
    {
        if (_touch) return Math.Clamp((int)MathF.Round((x - _size.W / 2) / Pitch + _at), 0, _stops.Count - 1);
        var gap = PeakGap(_size.W);
        return Math.Clamp((int)MathF.Round((x - _size.W / 2 + gap * (_stops.Count - 1) / 2) / gap), 0, _stops.Count - 1);
    }

    /// <summary>A mountain per save, as high as the time spent there; the summits of the won ones catch the light.</summary>
    private void PaintAll(GiftCloth g, float pos)
    {
        Mountains(g, pos);
        foreach (var i in Ordered(pos))
        {
            var (x, y, size) = AtFoot(g, i, pos);
            if (x > -size && x < g.W + size) GameIcon(g, _stops[i], x, y, size, Near(i, pos));
        }
        AllWords(g, pos);
        AllLegend(g);
    }

    /// <summary>The one shown is drawn last, over its neighbours.</summary>
    private IEnumerable<int> Ordered(float pos) => Enumerable.Range(0, _stops.Count).OrderBy(i => Near(i, pos));

    private (float X, float Y, float Size) AtFoot(GiftCloth g, int i, float pos) => _touch
        ? (PeakAt(g, i, pos), g.H - 360 + 218, 24 + 10 * Near(i, pos)) : (PeakAt(g, i, pos), g.H - 360 + 217, 16 + 14 * Near(i, pos));

    /// <summary>How high a save's mountain is.</summary>
    private float HighOf(int i) => 16 + 110 * MathF.Pow(_stops[i].Minutes / Math.Max(1f, _stops.Max(s => s.Minutes)), 0.62f);

    private void Mountains(GiftCloth g, float pos, float risen = 1)
    {
        var a = Math.Clamp((int)MathF.Floor(pos), 0, _stops.Count - 1);
        var b = Math.Min(a + 1, _stops.Count - 1);
        var hour = _light = _stops[a].Country.Hour.To(_stops[b].Country.Hour, pos - a);
        var foot = g.H - 360 + 204;
        HallLand.Sky(g, hour, 206, clouds: false);
        float High(int i) => HighOf(i) * risen;

        void Peak(int i, SKColor colour, SKColor? snow)
        {
            var (middle, high) = (PeakAt(g, i, pos), High(i));
            var wide = MathF.Max(PeakGap(g.W) * 0.8f, high * 0.5f + 10);
            if (middle + wide < 0 || middle - wide > g.W) return;
            float Top(float x)
            {
                var u = MathF.Max(0, 1 - MathF.Abs(x - middle) / wide);
                return foot + 6 - (high + 6) * MathF.Pow(u, 1.12f) + (2.4f * MathF.Sin(x * 0.55f + i) + 2 * MathF.Sin(x * 0.23f + i * 2)) * MathF.Min(1, u * 3) * (1 - u);
            }
            float Whole(float y) => g.Pixel ? MathF.Round(y) : y;
            var (from, to) = (MathF.Floor(middle - wide), MathF.Ceiling(middle + wide));
            using var shape = new SKPath();
            shape.MoveTo(from, foot + 8);
            for (var x = from; x <= to; x += 2) shape.LineTo(x, Whole(Top(x)));
            shape.LineTo(to, foot + 8);
            shape.Close();
            g.On(GiftPlane.Flat);
            using (var haze = HallLand.Steps(g.Pixel, foot - 52, foot + 2, colour, Mix(hour.Far, hour.Horizon, 0.3f), 7)) g.Shaded(shape, haze);
            if (snow is not { } lit) return;
            // A small mountain has a small, even cap.
            var rough = Math.Clamp(high / 70, 0.2f, 1);
            using var cap = new SKPath();
            for (var x = from; x < to; x++)
            {
                var top = Whole(MathF.Max(Top(from + MathF.Floor((x - from) / 2) * 2), Top(x + 1)));
                var edge = Whole(foot - high + Math.Min(9, high * 0.22f) + high * 0.16f + rough * (2.4f * MathF.Sin(x * 0.9f + i) + 2.6f * MathF.Sin(x * 0.4f)) - MathF.Abs(x - middle) * 0.3f);
                if (edge > top) cap.AddRect(new SKRect(x, top, x + 1, edge));
            }
            g.Path(cap, lit);
        }

        SKColor Own(int i, float near)
        {
            var stop = _stops[i];
            var away = !stop.Unwon ? Mix(stop.Country.Hour.Near, hour.Far, 0.5f) : Mix(hour.Near, hour.Far, 0.22f);
            return Mix(away, !stop.Unwon ? Mix(stop.Country.Hour.Near, White, 0.06f) : Mix(hour.Near, White, 0.1f), near);
        }
        foreach (var i in Enumerable.Range(0, _stops.Count).OrderBy(i => Near(i, pos)).ThenByDescending(High))
        {
            var (near, own) = (Near(i, pos), Own(i, Near(i, pos)));
            Peak(i, own, _stops[i].Hall.IsChampion ? Mix(Mix(own, White, 0.62f), White, near) : null);
        }
        g.On(GiftPlane.Flat);
        using (var ground = HallLand.Ground(g, x => foot - 1.6f * MathF.Sin(x / 60))) g.Path(ground, hour.Front);
        Earth(g, hour, 204 + 38 - 255);
    }

    private void AllWords(GiftCloth g, float pos, float alpha = 1)
    {
        if (alpha <= 0) return;
        if (_touch) { AllTold(g, pos, alpha); return; }
        var foot = g.H - 360 + 204;
        g.On(GiftPlane.Flat, alpha: alpha);
        var last = 0;
        var room = -100f;
        for (var i = 0; i < _stops.Count; i++)
        {
            var x = PeakAt(g, i, pos);
            if (_stops[i].Year is not { } year || year == last) continue;
            last = year;
            // Years too close to each other: the first of them is enough.
            var at = Math.Clamp(x, 20, g.W - 20);
            if (at - room < 28) continue;
            room = at;
            g.Text(at, foot + 31, year.ToString(CultureInfo.InvariantCulture), Label, align: SKTextAlign.Center);
        }
        var chosen = (int)MathF.Round(pos);
        var stopNow = _stops[chosen];
        g.Text(Math.Clamp(PeakAt(g, chosen, pos), 26, g.W - 26), foot - HighOf(chosen) - 11, stopNow.Time, White, align: SKTextAlign.Center, shade: stopNow.Country.Hour.Top);
        var end = g.Text(14, 17, _stops.Count == 1 ? "1 save" : $"{_stops.Count} saves", White, 6);
        var totals = _totals;
        var gap = Math.Min(60, (g.W - 14 - end - totals.Sum(t => GiftCloth.Wide(t.What) + 6 + GiftCloth.Wide(t.Value))) / totals.Count);
        for (var k = totals.Count - 1; k >= 0; k--)
        {
            var right = k == totals.Count - 1 ? g.W - 14 : end;
            g.Text(right, 20, totals[k].Value, White, align: SKTextAlign.Right);
            right -= GiftCloth.Wide(totals[k].Value) + 6;
            g.Text(right, 20, totals[k].What, new SKColor(196, 214, 246), align: SKTextAlign.Right);
            end = right - GiftCloth.Wide(totals[k].What) - gap;
        }
        Story(g, stopNow, foot + 53, true, alpha);
    }

    private void AllLegend(GiftCloth g)
    {
        if (_touch) { AllPlates(g); return; }
        var keys = new List<Cap>();
        if (_stops.Count > 1) keys.AddRange([new("◀", "", PadButton.Left), new("▶", "Save", PadButton.Right)]);
        keys.AddRange([new("A", "Go there", PadButton.A), new("Y", "Achievements", PadButton.Y), new("B", "Back", PadButton.B)]);
        Legend(g, button => OnPadButton(button), "", [.. keys]);
    }

    private static List<(string What, string Value)> Totals(IReadOnlyList<Stop> stops)
    {
        var sum = Museum.Totals(stops.Select(s => s.Hall));
        var minutes = stops.Sum(s => (long)s.Minutes);
        var totals = new List<(string, string)> { ("Champions", Museum.Count(sum.Champions)) };
        if (sum.BadgesTotal > 0) totals.Add(("Badges", $"{Museum.Count(sum.Badges)}/{Museum.Count(sum.BadgesTotal)}"));
        totals.AddRange([("Pokémon", Museum.Count(sum.Pokemon)), ("Played", $"{Museum.Count((int)(minutes / 60))}:{minutes % 60:00}"), ("Teams", Museum.Count(sum.Teams))]);
        return totals;
    }

    /// <summary>
    /// Stepping back from a land to all of them: it sinks away while the mountains come up, and each game's icon
    /// leaves the road for the foot of its own.
    /// </summary>
    private void PaintAway(GiftCloth g, float u, int at)
    {
        var (stop, hour) = (_stops[at], _stops[at].Country.Hour);
        var over = Span(u, 0.2f, 0.65f);
        if (over < 1)
        {
            g.Moved = Raised;
            Country(g, stop, hour, Drift);
            Ridges(g, hour, at, stop.Won, 90 * Math.Min(1, 2 * u));
            g.Moved = new(0, -Up + 260 * Ease(u * 1.4f));
            Standing(g, hour, TeamAt(at, stop.Won), -1);
            g.Moved = Raised;
            HallLand.Hill(g, hour);
            g.Moved = SKPoint.Empty;
            Earth(g, hour);
        }
        g.Layer(over, () => Mountains(g, at, Math.Max(0.02f, Ease((u - 0.2f) / 0.8f))));
        Words(g, at, stop.Won, -1, 1 - 5 * u);
        AllWords(g, at, 5 * u - 4);
        var e = Ease(u);
        g.On(GiftPlane.Flat);
        foreach (var i in Ordered(at))
        {
            var (a, b) = (OnRoad(g, i, at), AtFoot(g, i, at));
            GameIcon(g, _stops[i], a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, a.Size + (b.Size - a.Size) * e, Near(i, at));
        }
        if (u < 0.5f) LandLegend(g, hour);
        else AllLegend(g);
    }

    private void PaintNone(GiftCloth g)
    {
        var land = HallCountry.Of("", false);
        HallLand.Sky(g, land.Hour, drift: Drift);
        land.Landmark(g, land.Hour);
        land.Ground(g, land.Hour);
        HallLand.Hill(g, land.Hour);
        g.On(GiftPlane.Flat);
        if (_touch) { NonePlates(g, land.Hour); return; }
        g.Text(14, 36, "No save on the Home shelf yet.", White, 6);
        Legend(g, button => OnPadButton(button), "", new Cap("Y", "Achievements", PadButton.Y), new Cap("B", "Back", PadButton.B));
    }
}
