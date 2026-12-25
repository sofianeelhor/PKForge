using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// A random team for two thumbs: what it is drawn from under the left one, who came out at the right. Another choice draws
/// again; nobody is made before one of the two plates at the foot says where they go.
/// </summary>
internal sealed class RandomTeamWindow : DialWindow
{
    internal sealed record Choice(IReadOnlyList<(int Species, int Level)> Team, bool Party);

    private static readonly (string Name, int Low, int High)[] Bands = [("Lv 5", 5, 5), ("Lv 50", 50, 50), ("Lv 100", 100, 100), ("Lv 5 to 70", 5, 70)];

    private readonly ISaveEngineSession _session;
    private readonly IReadOnlyList<string> _names;
    private readonly IReadOnlyList<int> _pool;
    private IReadOnlyList<(int Species, int Level)> _team = [];
    // The level typed, when none of the plates is it.
    private int _count = 6, _band = 1, _level;
    private bool _noLegends, _noTwins;
    private Choice? _choice;

    /// <param name="pool">Every species this game holds.</param>
    public static async Task<Choice?> ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, IReadOnlyList<string> names, IReadOnlyList<int> pool)
    {
        var window = new RandomTeamWindow(host, sprites, session, names, pool);
        await window.Completion;
        return window._choice;
    }

    private RandomTeamWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, IReadOnlyList<string> names, IReadOnlyList<int> pool) : base(host, sprites)
    {
        (_session, _names, _pool) = (session, names, pool);
        Roll();
        Open();
    }

    private void Roll()
    {
        var (low, high) = _band < 0 ? (_level, _level) : (Bands[_band].Low, Bands[_band].High);
        _team = RandomTeamPlanner.Plan(_pool, new HashSet<int>(), new RandomTeamOptions(_count, low, high, _noLegends, _noTwins, AllowNfe: true), Random.Shared);
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Random team", "art_random")];

    protected override void Lay()
    {
        void Line(string key, string name, string value, Action take, float top) =>
            Add(Cell(key, EditKind.Line) with { Left = Left, Right = Right, Top = top, Bottom = top + 34, Value = name, End = value }, new Stop(() => { take(); return Task.CompletedTask; }, name));
        Line("size", "Team size", $"{_count}", () => Size(_count % 6 + 1), 50);
        Line("band", "Level", _band < 0 ? $"Lv {_level}" : Bands[_band].Name, () => Band((_band + 1) % Bands.Length), 88);
        Add(Cell("level", EditKind.Line) with { Left = Left, Right = Right, Top = 126, Bottom = 160, Value = "Pick a level" }, new Stop(LevelAsync, "Pick a level"));
        Line("legends", "No legendaries", _noLegends ? "On" : "Off", Legends, 164);
        Line("twins", "No duplicates", _noTwins ? "On" : "Off", Twins, 202);
        Do("Roll again", "art_random", () => { Roll(); Build(); }, "Y");
        Do("Into the party", "px_all", () => Into(true), "X", off: _team.Count == 0);
        Do("Into the boxes", "art_boxes", () => Into(false), "+", off: _team.Count == 0);
    }

    protected override IReadOnlyList<TouchSlice> Slices() => [];

    protected override EditScene Dress(EditScene scene) => scene with { Changes = [.. _team.Select(m => new EditChange(new(m.Species, 0, false), _names[m.Species], $"Lv {m.Level}", ""))] };

    private void Again()
    {
        Roll();
        Build();
    }

    private void Size(int to) { _count = to; Again(); }
    private void Band(int to) { _band = to; Again(); }
    private void Legends() { _noLegends = !_noLegends; Again(); }
    private void Twins() { _noTwins = !_noTwins; Again(); }

    private async Task LevelAsync()
    {
        var typed = await TextPopup.ShowLineAsync(_host, "Team level", "", _level > 0 ? $"{_level}" : "50", confirm: "OK", numeric: true, min: 1, max: 100, unit: "Lv.");
        if (!int.TryParse(typed, out var level) || level is < 1 or > 100) return;
        (_band, _level) = (-1, level);
        Roll();
    }

    private void Into(bool party)
    {
        _choice = new(_team, party);
        Close(true);
    }

    // ── For two thumbs ─────────────────────────────────────────────────────

    protected override TouchPlan PlanTouch(TouchPage p) => new(false, false, 8, 306, 317, p.Top, p.Foot);

    protected override void PaintTouch(TouchArt a, EditScene s)
    {
        a.Ground();
        PaintChoices(a);
        PaintTeam(a);
        a.Back(GoesBack);
    }

    private void PaintChoices(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        float Side(float y) => 306 + p.E(y);
        // What a taller screen has over goes to the plates.
        var more = MathF.Min(1.5f, (p.Height - 104) / 256);
        float Y(float y) => 44 + (y - 44) * more;
        var tall = 44 * MathF.Min(1.25f, more);
        a.Layer("side", p.Height, b =>
        {
            b.A.Plate(TouchPage.Band(_ => -4, y => Side(y) + 4, -2, p.Height + 2, 0), DialPlate.Flat(t.Dark));
            foreach (var (y, word) in new[] { (52f, "Team size"), (120f, "Level"), (235f, "Filters") }) b.A.Text(word, 12, Y(y), TouchArt.Soft);
        }, new(-6, -4, 312, p.Height + 4));
        var aim = ByPad ? _cursor : "";
        void Plates(float top, IReadOnlyList<(string Word, bool On, float Size, Action Take)> items, bool aimed)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var (word, on, size, take) = items[i];
                a.Button(ToolPieces.Column(_ => 8, Side, i, items.Count, Y(top), Y(top) + tall), word, null, () => Safely(take), on || aimed && i == 0 && items.All(x => !x.On) ? TouchLook.Lit : TouchLook.Cold, size);
            }
        }
        Plates(62, [.. Enumerable.Range(1, 6).Select(i => ($"{i}", i == _count, 24f, (Action)(() => Size(i))))], false);
        Plates(130, [.. Enumerable.Range(0, 3).Select(i => (Bands[i].Name, i == _band, 24f, (Action)(() => Band(i))))], false);
        Plates(177, [(Bands[3].Name, _band == 3, 24, () => Band(3)), (_band < 0 ? $"Lv {_level}" : "Pick a level", _band < 0, 24, () => Run(LevelAsync))], false);
        Flip(245, "No legendaries", _noLegends, Legends, aim == "legends");
        Flip(292, "No duplicates", _noTwins, Twins, aim == "twins");
        a.Title("Random team", 62, 190);

        void Flip(float top, string word, bool on, Action take, bool aimed)
        {
            var shape = TouchPage.Band(_ => 8, Side, Y(top), Y(top) + tall);
            a.A.Plate(shape, aimed ? DialPlate.Gloss : DialPlate.Cold);
            var m = Y(top) + tall / 2;
            a.A.Text(word, 20, m, aimed ? t.Ink : t.Rim, 24, shade: t.Shade);
            a.Chip(TouchArt.Across(shape, m).Right - 10, m, on);
            a.Hit(shape, () => Safely(take));
        }
    }

    private void PaintTeam(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        float From(float y) => 317 + p.E(y);
        var foot = p.Height - 60;
        // Up to three stand in a row; two rows share the height.
        var columns = _team.Count <= 3 ? Math.Max(1, _team.Count) : (_team.Count + 1) / 2;
        var rows = _team.Count <= 3 ? 1 : 2;
        var high = (foot - 4 - (rows - 1) * TouchPage.Gap) / rows;
        a.Layer("team", _team, b =>
        {
            for (var i = 0; i < _team.Count; i++)
            {
                var (row, column) = (i / columns, i % columns);
                var across = row == 0 ? columns : _team.Count - columns;
                var (y0, y1) = (4 + row * (high + TouchPage.Gap), 4 + row * (high + TouchPage.Gap) + high);
                var shape = ToolPieces.Column(From, _ => p.Width + 3, column, across, y0, y1);
                PaintOne(b, _team[i], shape, y0, y1);
            }
        }, new(230, 0, p.Width + 1, foot + 2));
        if (_team.Count == 0) a.A.Text("Nobody fits these filters.", From(p.Cy) + 30, p.Cy, t.Value, shade: t.Shade);

        var (top, bottom) = (p.Height - 54, p.Height - 8);
        float Cut(float y, float part) => From(y) - 4 + (p.Width - 8 - From(y) + 4) * part;
        void Foot(float from, float to, string word, string? icon, Action? act, TouchLook look, float size) =>
            a.Button(TouchPage.Band(y => Cut(y, from) + (from > 0 ? 1.5f : 0), y => Cut(y, to) - (to < 1 ? 1.5f : 0), top, bottom), word, icon, act, act is null ? TouchLook.Off : ByPad && _cursor == $"act{(from > 0.5f ? 2 : from > 0 ? 1 : 0)}" ? TouchLook.Lit : look, size, stacked: size < 20);
        Foot(0, 0.2f, "Roll again", "art_random", () => Safely(Again), TouchLook.Cold, 12);
        Foot(0.2f, 0.58f, "Into the party", null, DeedNamed("Into the party"), TouchLook.Cold, 24);
        Foot(0.58f, 1, "Into the boxes", null, DeedNamed("Into the boxes"), TouchLook.Lit, 24);
    }

    private void PaintOne(TouchArt a, (int Species, int Level) mon, DialPoint[] shape, float y0, float y1)
    {
        var type = _session.GetSpeciesTypes(mon.Species).FirstOrDefault(-1);
        var fill = PksmPaint.Mix(TypeFacts.IsValid(type) ? InfoKit.TypeColor(type).ToSKColor() : new(60, 80, 130), new(10, 24, 96), 0.5f);
        var lite = PksmPaint.Mix(fill, SKColors.White, 0.16f);
        using var body = DialArt.Path(shape);
        var c = a.A.Canvas;
        c.Save();
        c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
        a.A.Rect(body.Bounds.Left, y0, body.Bounds.Right, y1, fill);
        for (var gy = y0 + 3; gy < y1 - 6; gy += 7)
        {
            var right = TouchArt.Across(shape, gy).Right;
            for (var gx = MathF.Ceiling(body.Bounds.Left) + 3; gx < right; gx += 7)
            {
                var r = MathF.Floor((1 - MathF.Min(1, (right - gx + (gy - y0) * 0.9f) / 120)) * 4);
                if (r > 0) a.A.Rect(gx + 3 - MathF.Ceiling(r / 2), gy + 3 - MathF.Ceiling(r / 2), gx + 3 + MathF.Floor(r / 2), gy + 3 + MathF.Floor(r / 2), lite);
            }
        }
        a.A.Rect(body.Bounds.Left, y1 - 42, body.Bounds.Right, y1 + 1, new(8, 10, 24));
        c.Restore();
        var m = (y0 + y1 - 42) / 2;
        var (left, end) = TouchArt.Across(shape, m);
        _dial.Stand(a, new(mon.Species, 0, false), (left + end) / 2, y1 - 45, end - left - 16, y1 - y0 - 52);
        var x = TouchArt.Across(shape, y1 - 28).Left + 9;
        var (name, size) = TouchArt.Sized(_names[mon.Species], TouchArt.Across(shape, y1 - 28).Right - x - 6);
        a.A.Text(name, x, y1 - 28, SKColors.White, size);
        a.A.Text($"Lv {mon.Level}", TouchArt.Across(shape, y1 - 7).Left + 9, y1 - 7, new(168, 192, 236));
    }
}
