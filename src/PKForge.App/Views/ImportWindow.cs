using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Showdown sets on their way in, for two thumbs: where they go under the left one, the sets in the middle, and the box they
/// land in as it will be. The window only chooses; whoever opened it writes.
/// </summary>
internal sealed class ImportWindow : DialWindow
{
    internal sealed record Choice(IReadOnlyList<ShowdownSetPreview> Sets, IReadOnlyList<SlotRef> Targets);

    private readonly ISaveEngineSession _session;
    private readonly string _title;
    private readonly Func<int, DialWall?> _wall;
    private readonly Func<Task<IReadOnlyList<ShowdownSetPreview>?>>? _paste;
    private readonly bool _stock, _party;
    private readonly int _boxes;
    private readonly IReadOnlyList<SlotSummary> _slots;
    private IReadOnlyList<ShowdownSetPreview> _sets = [];
    private bool[] _on = [];
    private int _box;
    private bool _onward;
    private Choice? _choice;

    private TouchWheel? _where;
    private TouchList? _rows;
    private object? _painted;
    private string _aimed = "";

    /// <summary>The sets to place and the empty slots they go to, one each; null when the player backed out.</summary>
    /// <param name="box">The box that is open; -1 the party.</param>
    /// <param name="paste">Asks for other sets; null where they were made for one thing.</param>
    public static async Task<Choice?> ShowAsync(Grid host, ISaveEngineSession session, string title, IReadOnlyList<ShowdownSetPreview> sets, int box, int boxes, Func<int, DialWall?> wall,
        Func<Task<IReadOnlyList<ShowdownSetPreview>?>>? paste)
    {
        var window = new ImportWindow(host, session, title, sets, box, boxes, wall, paste);
        await window.Completion;
        return window._choice;
    }

    private ImportWindow(Grid host, ISaveEngineSession session, string title, IReadOnlyList<ShowdownSetPreview> sets, int box, int boxes, Func<int, DialWall?> wall, Func<Task<IReadOnlyList<ShowdownSetPreview>?>>? paste)
        : base(host, IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>())
    {
        (_session, _title, _wall, _paste, _stock, _party, _box, _boxes) = (session, title, wall, paste, session is SaveEngineSession, box < 0, box, boxes);
        _slots = session.Snapshot.Slots;
        Take(sets);
        Open();
    }

    private void Take(IReadOnlyList<ShowdownSetPreview> sets) => (_sets, _on) = (sets, [.. sets.Select(Can)]);

    // A hack builds its sets in place: they are only judged once there.
    private bool Can(ShowdownSetPreview set) => set.Generated || !_stock;

    private IReadOnlyList<SlotRef> Free(int box, bool onward) => ShowdownTeamService.EmptySlots(_session, box, !onward || box < 0);

    private List<ShowdownSetPreview> Picked => [.. _sets.Where((_, i) => _on[i])];

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [(_title, "px_report")];

    protected override bool ShowsWalls => true;

    private string BoxName(int box)
    {
        if (box < 0) return "Party";
        try { return _session.GetBoxName(box) is { Length: > 0 } name ? name : $"Box {box + 1}"; }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException) { return $"Box {box + 1}"; }
    }

    protected override void Lay()
    {
        Many("s", _sets.Count, 1, 44, Foot, 40, i => (Cell("", EditKind.Line) with { Value = _sets[i].Title, On = _on[i] },
            new Stop(Can(_sets[i]) ? () => { _on[i] = !_on[i]; return Task.CompletedTask; } : null, _sets[i].Title, Verb: _on[i] ? "Leave it out" : "Put it in")));
        var fits = Math.Min(Picked.Count, Free(_box, _onward).Count);
        Do(fits == 1 ? "Import 1 set" : $"Import {fits} sets", "px_import", Import, "+", "Import", off: fits == 0);
        Do("Which box", "art_boxes", PickAsync, "X", "Box");
        if (_paste is not null) Do("Paste", "px_report", PasteAsync, "Y");
    }

    protected override int MainDeed => 0;

    protected override IReadOnlyList<TouchSlice> Slices() => [];

    protected override EditScene Dress(EditScene scene) => scene;

    private void Import()
    {
        var (picked, free) = (Picked, Free(_box, _onward));
        if (picked.Count == 0 || free.Count == 0) return;
        _choice = new(picked, free);
        Close(true);
    }

    private async Task PasteAsync()
    {
        if (_paste is null || await _paste() is not { Count: > 0 } sets) return;
        Take(sets);
        _row = 0;
    }

    private async Task PickAsync()
    {
        var first = _party ? -1 : 0;
        var names = Enumerable.Range(first, _boxes - first).Select(b => new PadOption($"{(b < 0 ? "" : $"{b + 1}. ")}{BoxName(b)}", Detail: $"{Free(b, false).Count} empty")).ToArray();
        if (await PadMenu.ShowAsync(_host, "Which box?", null, names) is not { } said) return;
        var to = Array.FindIndex(names, n => n.Label == said);
        if (to >= 0) Go(to + first);
    }

    private void Go(int box)
    {
        _box = box;
        if (box < 0) _onward = false;
    }

    private void Beside(int way)
    {
        var first = _party ? -1 : 0;
        Go((_box - first + way + _boxes - first) % (_boxes - first) + first);
        Build();
    }

    protected override void Closing() => _rows?.Free();

    // ── For two thumbs ─────────────────────────────────────────────────────

    protected override TouchPlan PlanTouch(TouchPage p) => new(true, false, p.Left + 2, p.Right + 8, p.Card + 9, p.Top, p.Foot);

    protected override void TouchLeft(TouchArt a, EditScene s)
    {
        List<TouchSlice> slices = [new(_box < 0 ? "The party" : "This box", "px_box", () => Safely(() => { _onward = false; Build(); }), _onward ? TouchLook.Cold : TouchLook.Lit)];
        if (_box >= 0) slices.Add(new("This and the next ones", "px_next", () => Safely(() => { _onward = true; Build(); }), _onward ? TouchLook.Lit : TouchLook.Cold));
        slices.Add(new("Choose a box", "art_boxes", () => Safely(() => Run(PickAsync))));
        (_where ??= new("where", false)).Paint(a, slices, "where");
    }

    protected override void TouchTop(TouchArt a, EditScene s)
    {
        var right = Parts.Card + a.P.E(22) - 2;
        if (_paste is not null)
        {
            a.Button(ToolPieces.Strip(right - 117, right - 4), "Paste", "px_report", () => Safely(() => Run(PasteAsync)), TouchLook.Cold, 24, scale: 4 / 3f);
            right -= 117;
        }
        a.Title(_title, 112, right - 112, _sets.Count == 1 ? "1 set" : $"{_sets.Count} sets");
    }

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        const float pitch = 51;
        var scrolls = _sets.Count * pitch > a.P.Height - Parts.Top + 4;
        var on = ByPad ? At("s") ?? -1 : -1;
        var rows = new TouchRows(Parts.Left, Parts.Right, Parts.Top, a.P.Height, _sets.Count, pitch, i => (_sets, _on[i], i == on), (b, i, y) => PaintSet(b, i, y, y + pitch - TouchPage.Gap, i == on, scrolls)) { Tail = scrolls ? 6 : 0 };
        _rows ??= new(_host.Dispatcher);
        if (!ReferenceEquals(_painted, _sets)) _rows.Set(0);
        if (on >= 0 && _aimed != _cursor) _rows.Reveal(rows, on);
        (_painted, _aimed) = (_sets, _cursor);
        _rows.Paint(a, rows);
    }

    // What was written, without the reader's word for what is wrong with it.
    private static string Line(ShowdownSetPreview set) => set.ParseProblems[0][(set.ParseProblems[0].IndexOf(": ", StringComparison.Ordinal) is > 0 and var colon ? colon + 2 : 0)..];

    private static SpriteLook LookOf(ShowdownSetPreview set) => new(set.Species, set.Form, set.Shiny);

    private void PaintSet(TouchArt a, int i, float y, float bottom, bool lit, bool scrolls)
    {
        var (t, set, m) = (DialTone.Current, _sets[i], (y + bottom) / 2);
        var can = Can(set);
        var shape = a.P.Bent(Parts.Left, Parts.Right - (scrolls ? TouchList.ThumbRoom : 0), y, bottom);
        a.A.Plate(shape, lit ? DialPlate.Gloss : can ? DialPlate.Cold : ToolPieces.Hurt, shadow: lit);
        var (x0, x1) = TouchArt.Across(shape, m);
        if (set.Species > 0) _dial.Small(a, LookOf(set), x0 + 32, m);
        var room = x1 - x0 - (can ? 118 : 74);
        var (ink, soft) = (can ? lit ? t.Ink : t.Rim : TouchArt.DangerInk, can ? lit ? t.Ink : TouchArt.Soft : TouchArt.DangerInk);
        // The mark that a title writes as a letter is the app's own here.
        var (name, size) = TouchArt.Sized(set.Title.Replace(" \u2605", "", StringComparison.Ordinal), room - (set.Shiny ? 18 : 0));
        var from = TouchArt.Across(shape, y + 16).Left + 62;
        a.A.Text(name, from, y + 16, ink, size, shade: lit ? SaveDial.Under : t.Shade);
        var end = from + ChipArt.Measure(name, size) + 8;
        if (set.Shiny)
        {
            a.A.Glyph(DialArt.Star, end + 4, y + 16, Pksm.ShinyGold);
            end += 20;
        }
        var under = TouchArt.Across(shape, y + 37).Left + 62;
        var unread = set.ParseProblems.Count;
        if (unread == 0) a.A.Text(ChipArt.Fit(set.Verdict, room), under, y + 37, soft);
        else
        {
            // What nobody could read has the line under the name to itself.
            a.A.Text(ChipArt.Fit(set.Verdict, from + room - end), end, y + 19, soft);
            a.A.Text(ChipArt.Fit($"{(unread == 1 ? "Not read" : $"{unread} lines not read")}: {Line(set)}", room), under, y + 37, lit ? t.Ink : TouchArt.DangerInk);
        }
        if (!can) return;
        a.Chip(x1 - 10, m, _on[i]);
        a.Hit(shape, () => Safely(() =>
        {
            if (i >= _sets.Count || !ReferenceEquals(_sets[i], set)) return;
            _on[i] = !_on[i];
            Build();
        }));
    }

    /// <summary>The box they land in, with those that fit already in their places.</summary>
    protected override void TouchCard(TouchArt a, EditScene s)
    {
        var p = a.P;
        var left = Parts.Card + 6;
        a.Turner(Parts.Card + 25, p.Width + 6 - p.E(22), BoxName(_box), way => Safely(() => Beside(way)), () => Safely(() => Run(PickAsync)), Count());
        var picked = Picked;
        var free = Free(_box, _onward);
        var bottom = p.Height - 60;
        var wall = _wall(_box);
        a.Layer("box", (_box, _onward, _sets, string.Concat(_on.Select(o => o ? '1' : '0')), wall?.Art, left), b =>
        {
            var t = DialTone.Current;
            var shape = TouchPage.Band(y => left + p.E(y), _ => p.Width + 4, 48, bottom, 0);
            using var body = DialArt.Path(shape);
            b.A.Plate(body, DialPlate.Flat(t.Panel));
            SaveDial.Wallpaper(b.A, wall, body);
            b.A.Outline(body, t.Rim, 1.5f);
            var here = _slots.Where(x => x.Box == _box).OrderBy(x => x.Slot).ToList();
            var places = _box < 0 ? 6 : Math.Max(1, here.Count);
            var columns = _box < 0 ? 2 : places is 20 or 25 ? 5 : 6;
            var lines = (places + columns - 1) / columns;
            var tall = (bottom - 48 - 6) / lines;
            for (var i = 0; i < places; i++)
            {
                var y = 48 + 3 + (i / columns + 0.5f) * tall;
                var from = left + p.E(y) + 6;
                var wide = (p.Width - 4 - from) / columns;
                var x = from + (i % columns + 0.5f) * wide;
                if (_box < 0 ? here.Find(q => q.Slot == i) is { Species: > 0 } : here[i].Species is > 0)
                {
                    using var dim = new SKPaint { Color = new(0, 0, 0, 120) };
                    b.A.Canvas.SaveLayer(dim);
                    _dial.Small(b, (_box < 0 ? here.Find(q => q.Slot == i)! : here[i]).Look, x, y);
                    b.A.Canvas.Restore();
                    continue;
                }
                var slot = _box < 0 ? i : here[i].Slot;
                var at = Index(free, new(_box, slot));
                if (at < 0 || at >= picked.Count) continue;
                if (picked[at].Species <= 0) continue;
                // Outlined in white, on the place it takes.
                using var white = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };
                foreach (var (dx, dy) in new[] { (-1f, 0f), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1) }) _dial.Small(b, LookOf(picked[at]) with { Shiny = false }, x + dx, y + dy, white);
                _dial.Small(b, LookOf(picked[at]), x, y);
            }
        }, new(left - 90, 40, p.Width + 1, bottom + 4));
        var fits = Math.Min(picked.Count, free.Count);
        var beyond = free.Take(fits).Count(f => f.Box != _box);
        var small = picked.Count > fits ? $"{picked.Count - fits} without an empty slot" : beyond > 0 ? $"{beyond} in the next boxes" : "";
        a.Button(TouchPage.Band(y => left + 6 + p.E(y), _ => p.Width - 8, p.Height - 54, p.Height - 8), s.Actions[0].Name, small.Length > 0 ? null : "px_import", DeedNamed(s.Actions[0].Name), s.Actions[0].Off ? TouchLook.Off : TouchLook.Lit, 24, scale: 5 / 3f, small: small);

        static int Index(IReadOnlyList<SlotRef> free, SlotRef slot)
        {
            for (var i = 0; i < free.Count; i++) if (free[i] == slot) return i;
            return -1;
        }
    }

    private string Count()
    {
        var here = _slots.Where(x => x.Box == _box).ToList();
        return $"{here.Count(x => x.Species is > 0)}/{(_box < 0 ? 6 : here.Count)}";
    }
}
