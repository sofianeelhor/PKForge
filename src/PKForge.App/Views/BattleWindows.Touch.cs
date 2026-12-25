using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Domain.Strategy;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The team check for two thumbs: its four pages across the top, the boxes on a plate under the right thumb.</summary>
internal sealed partial class TeamWindow
{
    protected override TouchPlan PlanTouch(TouchPage p) => new(true, false, p.Left + 4, p.Right + 20, p.Card + 26, p.Top, p.Foot);

    protected override void TouchTop(TouchArt a, EditScene s)
    {
        var x = a.Title("Team", 108, 90) + 6;
        // Alone on the disc, its pages are on the wheel.
        if (Pages.Count > 1) a.Tabs(x, a.P.Width + 8, TabNames, _tab, to => Safely(() =>
        {
            if (to == _tab) return;
            (_tab, _row) = (to, 0);
            Build();
        }));
    }

    protected override void TouchCard(TouchArt a, EditScene s)
    {
        var p = a.P;
        var left = Parts.Card;
        a.Layer("side", (s, _report, _tab, left), b =>
        {
            b.Panel(48, false, left);
            if (_report is not { Members.Count: > 0 }) return;
            switch (_tab)
            {
                case 0: Sides(b, _report, left); break;
                case 1 or 2: Someone(b, s, left); break;
                default:
                    var y = 68f;
                    foreach (var line in TouchArt.Words(s.Note, p.Width - left - 40, 14)) { b.A.Text(line, left + 16 + p.E(y), y, DialTone.Current.Value); y += 16; }
                    break;
            }
        }, new(left - 100, 0, p.Width + 1, p.Height + 1));
        a.FootTurner(y => left + 10 + p.E(y), _ => p.Width - 8, Where(_box), way => Safely(() => { Walk(way); Build(); }), () => Safely(() => Run(PickAsync)));
    }

    private async Task PickAsync()
    {
        var names = Enumerable.Range(-1, _boxes + 1).Select(Where).ToList();
        var to = names.IndexOf(await PadMenu.ShowAsync(_host, "Which team?", "", [.. names.Select(n => new PadOption(n))]) ?? "");
        if (to >= 0) Walk(to - 1 - _box);
    }

    /// <summary>What nothing resists, with who it hurts; what the team's moves do.</summary>
    private void Sides(TouchArt a, TeamReport report, float left)
    {
        var (p, t) = (a.P, DialTone.Current);
        var holes = report.Rows.Where(r => report.Holes.Any(h => h.Type == r.Type)).ToList();
        int[] walls = report.Coverage.HasAttacks ? [.. report.Coverage.Resisted, .. report.Coverage.Immune] : [];
        var hits = report.Coverage.HasAttacks ? report.Coverage.SuperEffective : [];
        const int across = 5;
        static float Tags(int n) => n == 0 ? 0 : 26 + (n + across - 1) / across * 26;
        var room = p.Height - 58 - 60;
        // With who is weak to it while there is room, else its name only.
        var faces = report.Members.Count <= 6 && holes.Count * 47 + 26 + Tags(walls.Length) + Tags(hits.Count) <= room;
        var y = 64f;
        void Head(string name) { a.A.Text(name, left + 14 + p.E(y), y, t.Label); y += 13; }
        void Row(string name, IReadOnlyList<int> types)
        {
            if (types.Count == 0) return;
            Head(name);
            for (var i = 0; i < types.Count; i++)
            {
                var (row, column) = (i / across, i % across);
                var m = y + row * 26 + 11;
                var wide = (p.Width - 8 - left - 12 - p.E(m)) / across;
                a.A.Plate(DialArt.Lean(left + 12 + p.E(m) + column * wide, left + 12 + p.E(m) + (column + 1) * wide - 4, m - 11, m + 11, 0, 1.5f), DialPlate.Flat(InfoKit.TypeColor(types[i]).ToSKColor()));
                a.A.Text(ChipArt.Fit(TypeFacts.Name(types[i]).ToUpperInvariant(), wide - 8), left + 10 + p.E(m) + (column + 0.5f) * wide, m + 1, SKColors.White, align: SKTextAlign.Center, shade: new(0, 0, 0, 0x90));
            }
            y += (types.Count + across - 1) / across * 26 + 13;
        }
        if (faces && holes.Count > 0)
        {
            Head("Nothing resists");
            foreach (var hole in holes)
            {
                var m = y + 22;
                var color = InfoKit.TypeColor(hole.Type).ToSKColor();
                a.A.Plate(TouchPage.Band(v => left + 12 + p.E(v), _ => p.Width - 10, y, y + 44, 1), DialPlate.Flat(PksmPaint.Mix(t.Panel, color, 0.45f)));
                a.A.Plate(TouchPage.Band(v => left + 12 + p.E(v), v => left + 17 + p.E(v), y, y + 44, 0), DialPlate.Flat(color));
                var weak = Enumerable.Range(0, hole.Factors.Count).Where(i => hole.Factors[i] > 1).ToList();
                var each = MathF.Min(52, 176f / Math.Max(1, weak.Count));
                for (var i = 0; i < weak.Count; i++) _dial.Small(a, report.Members[weak[i]].Look, p.Width - 14 - (weak.Count - i - 0.5f) * each, m);
                var x = left + 32 + p.E(m);
                var (word, size) = TouchArt.Sized(TypeFacts.Name(hole.Type), p.Width - 18 - weak.Count * each - x);
                a.A.Text(word, x, m + 1, t.Rim, size, shade: t.Shade);
                y += 47;
            }
            y += 13;
        }
        else Row("Nothing resists", [.. holes.Select(h => h.Type)]);
        Row("Walls your moves", walls);
        Row("Your moves hit hard", hits);
        if (!report.Coverage.HasAttacks) a.A.Text("No attacking move here.", left + 14 + p.E(y), y, t.Value);
    }

    /// <summary>One of the list: who it is, how it stands and its numbers.</summary>
    private void Someone(TouchArt a, EditScene s, float left)
    {
        if (s.Look is not { } look) return;
        var (p, t) = (a.P, DialTone.Current);
        var x = left + 16 + p.E(70);
        var (name, size) = TouchArt.Sized(s.Name, p.Width - 12 - x);
        a.A.Text(name, x, 70, t.Rim, size, shade: t.Shade);
        foreach (var type in s.Types.Where(TypeFacts.IsValid).Take(2)) x = a.A.TypeTag(type, x, 87) + 4;
        var words = s.Note.Split('\n').SelectMany(l => TouchArt.Words(l, p.Width - left - 40, 4)).ToList();
        var types = s.Groups.SelectMany(g => g.Types).ToList();
        var foot = p.Height - 62;
        var y = foot - words.Count * 15 - s.Facts.Count * 18 - (types.Count == 0 ? 0 : 20 + (types.Count + 3) / 4 * 17);
        _dial.Stand(a, look, (left + p.E(y) + p.Width) / 2, y - 8, 160, y - 104, false, true);
        if (s.Facts.Count > 0) y = a.Facts(s.Facts, y, 18, false, left) + 12;
        foreach (var line in words) { a.A.Text(line, left + 14 + p.E(y), y, t.Value); y += 15; }
        if (types.Count == 0) return;
        for (var i = 0; i < types.Count; i++) a.A.TypeTag(types[i], left + 14 + p.E(y + i / 4 * 17 + 7) + i % 4 * 57, y + i / 4 * 17);
    }
}
