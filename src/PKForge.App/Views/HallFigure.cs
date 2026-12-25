using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// One Pokémon of a team, close up at evening: what the game wrote down of it, and the ground climbing with its
/// levels from victory to victory. Its moves and card go on the lower screen.
/// </summary>
internal sealed class HallFigure(Func<HallHistory> history, HallArt sprites, Func<int, IReadOnlyList<int>> typesOf, Func<int, string> itemOf,
    Func<float, HallHour> light, Action<GiftCloth, int> land, Action<int> jump)
{
    private static readonly SKColor Ice = new(150, 214, 255), Pale = new(190, 214, 250), Soft = new(176, 204, 244);

    private HallHistory History => history();

    /// <summary>In touch mode, where what is written at the top starts, past the plates; null with a pad.</summary>
    public float? Head { get; set; }

    public void Paint(GiftCloth g, int at, int member, bool live)
    {
        var runner = History.RunnerOf(at, member);
        land(g, at);
        var climb = Climb(g, runner);
        Body(g, at, member, Feet(g, climb));
        Ground(g, at, climb, at, runner, live: live);
        Words(g, at, member);
    }

    /// <summary>Evening, so that what is written reads on it.</summary>
    public HallHour EveningAt(int at) => light(at).To(HallHour.Night, 0.8f).Toned(new SKColor(26, 58, 150), 0.16f);

    /// <summary>A Pokémon's climb: the ground's height at each victory, by its level there.</summary>
    public SKPoint[] Climb(GiftCloth g, HallRunner runner)
    {
        var n = History.Count;
        var levels = Enumerable.Range(0, n).Select(k => History.LevelOf(runner, k)).ToArray();
        var (least, most) = (levels.Min() ?? 0, levels.Max() ?? 0);
        var down = g.H - 360;
        return [.. Enumerable.Range(0, n).Select(k => new SKPoint(n > 1 ? 26 + (g.W - 52) * k / (n - 1) : g.W - 154,
            down + (!History.Took(runner, k) ? 322 : levels[k] is { } lv && most > least ? 310 - 40f * (lv - least) / (most - least) : 290)))];
    }

    /// <summary>Where its feet are: on the ground of its own climb.</summary>
    public static float Feet(GiftCloth g, SKPoint[] climb) => new[] { -30f, 0, 30 }.Max(x => HallLand.Along(climb, g.W - 154 + x)) + 3;

    private void Body(GiftCloth g, int at, int member, float feet, float dx = 0, float alpha = 1)
    {
        if (alpha <= 0 || sprites.ArtOf(HallArt.LookOf(History.Teams[at].Members[member])) is not { } known) return;
        g.On(GiftPlane.Flat);
        var art = known.Art;
        g.Picture(art.Image, art.Drawn, g.W - 154 + dx, feet, ScaleOf(art), feet: true, alpha: alpha);
    }

    public static float ScaleOf(GiftPicture art) => (art.Drawn.Height * (art.Large ? 0.5f : 1) <= 82 ? 3 : 2) * (art.Large ? 0.5f : 1);

    public void Ground(GiftCloth g, int at, SKPoint[] climb, float marker, HallRunner runner, float alpha = 1, bool live = false)
    {
        HallLand.Hill(g, EveningAt(at), x => HallLand.Along(climb, x));
        g.On(GiftPlane.Flat, alpha: alpha);
        var spot = new SKPoint(climb.Length > 1 ? climb[0].X + (climb[^1].X - climb[0].X) * marker / (climb.Length - 1) : climb[0].X, 0);
        spot.Y = HallLand.Along(climb, spot.X);
        for (var k = 0; k < climb.Length; k++)
        {
            if (!History.Took(runner, k) || MathF.Abs(climb[k].X - spot.X) < 6) continue;
            g.Rect(climb[k].X - 1.5f, climb[k].Y + 5, climb[k].X + 1.5f, climb[k].Y + 8, Ice.WithAlpha(220));
        }
        g.Disc(spot.X, spot.Y + 7, 5, White);
        void Level(int k, float x, float y, SKColor c) => g.Text(x, y, History.LevelOf(runner, k)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", c, align: SKTextAlign.Center);
        if (MathF.Abs(marker - at) < 0.01f) Level(at, Math.Max(spot.X, 24), spot.Y + 21, White);
        foreach (var k in new[] { History.FirstOf(runner), History.LastOf(runner) }.Distinct())
            if (k >= 0 && k != at && MathF.Abs(climb[k].X - spot.X) > 16) Level(k, climb[k].X, climb[k].Y + 18, Ice);
        for (var k = 0; k < climb.Length && live; k++)
        {
            if (!History.Took(runner, k)) continue;
            var (to, half) = (k, Math.Clamp((g.W - 52) / climb.Length / 2, 5, Head is null ? 16 : 26));
            g.Hit(new SKRect(climb[k].X - half, climb[k].Y - 10, climb[k].X + half, Head is null ? g.H - 27 : g.H), () => jump(to));
        }
    }

    public void Words(GiftCloth g, int at, int member, float alpha = 1)
    {
        if (alpha <= 0) return;
        g.On(GiftPlane.Flat, alpha: alpha);
        var m = History.Teams[at].Members[member];
        var runner = History.RunnerOf(at, member);
        var day = History.DayOf(at);
        if (Head is { } head) g.Text(g.Text(head, 21, History.TitleOf(at), White, 6) + 12, 24, day, Pale);
        else
        {
            g.Text(14, 16, "HALL OF FAME", Pale);
            g.Text(14, 30, day.Length > 0 ? $"{History.TitleOf(at)} · {day}" : History.TitleOf(at), White);
        }

        var name = HallArt.NameOf(m);
        var size = GiftCloth.Wide(name, 9) <= 250 ? 9 : 6;
        var x = g.Text(14, 62, GiftCloth.Cut(name, 270, size), White, size) + 8;
        if (m.Gender is 0 or 1)
        {
            g.Icon(m.Gender == 0 ? "art_male" : "art_female", x + 8, 62, m.Gender == 0 ? new SKColor(120, 180, 255) : new SKColor(255, 150, 180));
            x += 20;
        }
        if (m.IsShiny == true) Star(g, x, 57);
        // Its species only when the name does not say it already.
        x = 14;
        var form = m.Form is > 0 and var worn ? PokemonForms.Name(m.Species, worn) : "";
        if (!string.Equals(name, m.SpeciesName, StringComparison.OrdinalIgnoreCase)) x = g.Text(x, 98, PokemonForms.Called(m.SpeciesName, m.Species, m.Form ?? 0), Soft, 6) + 12;
        else if (form.Length > 0) x = g.Text(x, 98, form, Soft, 6) + 12;
        if (m.Level is { } level) x = g.Text(x, 98, $"Lv. {level}", Ice, 6);
        var y = x > 14 ? 124f : 98f;
        var types = typesOf(m.Species);
        for (var k = 0; k < types.Count; k++)
        {
            var left = 14 + k * 58;
            g.Rect(left, y - 8, left + 54, y + 8, Mix(Type(types[k]), Dark, 0.45f));
            g.Rect(left + 1, y - 7, left + 53, y + 7, Mix(Type(types[k]), Dark, 0.12f));
            g.Rect(left + 1, y - 7, left + 53, y - 6, Mix(Type(types[k]), White, 0.4f));
            g.Text(left + 27, y + 0.5f, TypeFacts.Name(types[k]), White, align: SKTextAlign.Center);
        }
        y += 26;
        var facts = new List<(string Icon, string Text)>();
        if (m.HeldItem is > 0 && itemOf(m.HeldItem.Value) is { Length: > 0 } item) facts.Add(("px_item", item));
        if (TrainerOf(m) is { Length: > 0 } trainer) facts.Add(("art_card", trainer));
        x = 14;
        foreach (var (icon, text) in facts)
        {
            g.Icon(icon, x + 8, y, Ice);
            x = Math.Max(x + 114, g.Text(x + 21, y, GiftCloth.Cut(text, 150), White) + 10);
        }
        if (facts.Count > 0) y += 25;
        var moves = MovesOf(m);
        for (var k = 0; k < moves.Count; k++)
        {
            var (left, line) = (14 + k % 2 * 114, y + k / 2 * 19);
            var colour = Type(moves[k].Type);
            g.Rect(left, line - 4, left + 8, line + 4, Mix(colour, White, 0.2f));
            g.Rect(left, line + 3, left + 8, line + 4, Mix(colour, Dark, 0.4f));
            g.Text(left + 13, line, GiftCloth.Cut(moves[k].Name, 98), White);
        }
        if (moves.Count > 0) y += (moves.Count + 1) / 2 * 19 + 8;
        if (History.Count < 2) return;
        var times = History.TimesOf(runner);
        g.Text(14, y, $"In {times} of {History.Count} teams" + (times > 1 ? $", since {History.TitleOf(History.FirstOf(runner))}" : ""), Soft);
    }

    /// <summary>The small gold star of a shiny one.</summary>
    private static void Star(GiftCloth g, float x, float y)
    {
        string[] rows = ["....#....", "...###...", "...###...", "#########", ".#######.", "..#####..", "..#####..", ".###.###.", ".#.....#."];
        for (var j = 0; j < rows.Length; j++)
        {
            var from = rows[j].IndexOf('#');
            while (from >= 0)
            {
                var to = from;
                while (to < rows[j].Length && rows[j][to] == '#') to++;
                g.Rect(x + from, y + j, x + to, y + j + 1, Gold);
                from = to < rows[j].Length ? rows[j].IndexOf('#', to) : -1;
            }
        }
    }

    private static string TrainerOf(HallOfFameMember m) => m.TrainerId is not { } id ? m.OriginalTrainer ?? ""
        : m.OriginalTrainer is { Length: > 0 } name ? $"{name} · {id:00000}" : $"ID {id:00000}";

    public static IReadOnlyList<(string Name, int Type)> MovesOf(HallOfFameMember m)
    {
        var names = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.MoveNames ?? [];
        return [.. m.Moves.Where(id => id > 0 && id < names.Count).Select(id => (names[id], DexFacts.Move(id)?.Type ?? 0))];
    }

    /// <summary>From one Pokémon to the next, or from one of its victories to another: the ground takes the new climb.</summary>
    public void Between(GiftCloth g, int at, int member, int to, int next, int way, float u)
    {
        var e = Ease(u);
        var (before, after) = (History.RunnerOf(at, member), History.RunnerOf(to, next));
        land(g, to);
        var (a, b) = (Climb(g, before), Climb(g, after));
        var (left, now) = (Feet(g, a), Feet(g, b));
        var feet = left + (now - left) * e;
        if (way == 0) Body(g, to, next, feet);
        else
        {
            Body(g, at, member, feet, -way * 70 * e, 1 - e * 1.6f);
            Body(g, to, next, feet, way * 70 * (1 - e), e * 1.6f - 0.6f);
        }
        for (var k = 0; k < b.Length; k++) b[k].Y = a[k].Y + (b[k].Y - a[k].Y) * e;
        Ground(g, to, b, at + (to - at) * e, after, way == 0 ? 1 : e);
        Words(g, to, next, way == 0 ? 1 : e);
    }

    /// <summary>What the game wrote down of one Pokémon: its moves as layers in their types' colours, then its card.</summary>
    public void Card(GiftCloth g, int at, int member)
    {
        var m = History.Teams[at].Members[member];
        var hour = light(at);
        HallCrew.Backdrop(g, g.H, Mix(hour.Front, hour.Near, 0.5f), hour.Front, 7);
        g.On(GiftPlane.Flat);
        var level = m.Level is { } lv ? $"Lv. {lv}" : "";
        g.Text(g.W - 14, 22, level, Ice, 6, SKTextAlign.Right);
        g.Text(14, 22, GiftCloth.Cut(HallArt.NameOf(m), g.W - 44 - GiftCloth.Wide(level, 6), 6), White, 6);

        var moves = MovesOf(m);
        for (var k = 0; k < moves.Count; k++)
        {
            var top = 46 + k * 41;
            var colour = HallStrata.Earth(Type(moves[k].Type), hour.Front);
            HallCrew.Rock(g, top, top + 41, colour, hour.Front, k);
            g.Text(20, top + 21, moves[k].Name, White, 6, shade: hour.Front);
            g.Text(g.W - 14, top + 21, TypeFacts.Name(moves[k].Type), White, align: SKTextAlign.Right, shade: hour.Front);
        }

        var facts = new List<(string Icon, string What, string Value)>();
        if (m.HeldItem is > 0 && itemOf(m.HeldItem.Value) is { Length: > 0 } item) facts.Add(("px_item", "Held item", item));
        if (m.OriginalTrainer is { Length: > 0 } trainer) facts.Add(("art_card", "Trainer", trainer));
        if (m.TrainerId is { } id) facts.Add(("px_code", "ID", $"{id:00000}"));
        var line = 58f + moves.Count * 41 + 18;
        foreach (var (icon, what, value) in facts)
        {
            g.Icon(icon, 24, line, Ice);
            g.Text(42, line, what, Soft);
            g.Text(g.W - 14, line, value, White, align: SKTextAlign.Right);
            line += 24;
        }
        if (History.Count < 2) return;
        g.Text(14, g.H - 30, "Took part in", Soft);
        var runner = History.RunnerOf(at, member);
        for (var k = 0; k < History.Count; k++)
        {
            var x = 104 + k * (g.W - 118) / (History.Count - 1);
            if (k == at) g.Disc(x, g.H - 30, 5, White);
            else g.Rect(x - 2, g.H - 32, x + 2, g.H - 28, History.Took(runner, k) ? Ice : Mix(hour.Front, White, 0.22f));
        }
    }
}
