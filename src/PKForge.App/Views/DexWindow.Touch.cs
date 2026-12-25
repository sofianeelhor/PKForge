using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The Pokédex for two thumbs: the regions under the left one, the species between, and under the right one what the
/// chosen species is. Undo and Done stand at the foot: nothing is in the save before Done.
/// </summary>
internal sealed partial class DexWindow
{
    private readonly TouchWheel _marks = new("marks", true);
    private TouchList? _grid;
    // Counts what was changed: the rows are painted again with it.
    private int _stamp;
    private (List<int>? Of, int At) _revealed;

    private const int Across = 6;
    private const float GridTop = 47, GridPitch = 51;

    protected override void PaintTouch(TouchArt a, EditScene s)
    {
        // The species in no box are a list to pick from: it has the page made by itself.
        if (_gaps) { base.PaintTouch(a, s); return; }
        a.Ground();
        PaintPage(a, s, PaintFilters(a));
        PaintGrid(a, s);
        PaintMarks(a);
        TouchLeft(a, s);
        a.Back(GoesBack);
    }

    private float GridRight(TouchPage p) => p.Card + 6;

    private void Select(int i) => Safely(() =>
    {
        if (i >= _shown.Count) return;
        (_cursor, _spot) = ($"d{i}", $"d{i}");
        Aimed();
        Build();
    });

    private void PaintGrid(TouchArt a, EditScene s)
    {
        var p = a.P;
        var left = Parts.Left + 1;
        if (_shown.Count == 0)
        {
            a.A.Text(s.Empty ?? "", left + 20, p.Cy, DialTone.Current.Value, shade: DialTone.Current.Shade);
            return;
        }
        var on = Chosen is not null ? At("d") ?? 0 : -1;
        var rows = new TouchRows(left, GridRight(p), GridTop, p.Height, (_shown.Count + Across - 1) / Across, GridPitch,
            row => (_shown, _stamp, on >= 0 && on / Across == row ? on : -1), (b, row, y) =>
            {
                for (var i = row * Across; i < Math.Min(_shown.Count, (row + 1) * Across); i++) PaintSpecies(b, i, y, i == on);
            });
        _grid ??= new(_host.Dispatcher);
        // A search, a region or the pad took the cursor elsewhere: it comes in sight.
        if (!ReferenceEquals(_revealed.Of, _shown)) _grid.Set(0);
        if ((_shown, on) != _revealed && on >= 0) _grid.Reveal(rows, on / Across);
        _revealed = (_shown, on);
        _grid.Paint(a, rows);
    }

    private void PaintSpecies(TouchArt a, int i, float y, bool on)
    {
        var (p, t) = (a.P, DialTone.Current);
        var id = _shown[i];
        var (seen, caught) = StateOf(id);
        var shape = ToolPieces.Column(v => Parts.Left + 1 + p.E(v), v => GridRight(p) - TouchList.ThumbRoom + p.E(v), i % Across, Across, y, y + GridPitch - TouchPage.Gap);
        a.A.Plate(shape, on ? DialPlate.Gloss : caught ? DialPlate.Cold : seen ? DialPlate.Rest : new(t.Dark, t.Dark, t.Line, 1), shadow: on);
        // Never seen, only its outline; seen, it is still pale.
        using var night = seen || on && caught ? null : new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(PksmPaint.Mix(t.Dark, on ? t.Rim : t.Line, 0.35f), SKBlendMode.SrcIn) };
        using var pale = seen && !caught ? new SKPaint { Color = SKColors.White.WithAlpha(0x8c) } : null;
        _dial.Small(a, new SpriteLook(id, 0, false), ToolPieces.MiddleAt(shape, y + 18), y + 18, night ?? pale);
        a.A.Text($"{id:000}", ToolPieces.MiddleAt(shape, y + 39), y + 39, on ? t.Ink : caught ? t.ColdInk : seen ? TouchArt.Soft : t.Faint, align: SKTextAlign.Center, shade: on ? SaveDial.Under : null);
        a.Hit(shape, () => Select(i));
    }

    private float PaintFilters(TouchArt a)
    {
        var end = a.P.Card - 14;
        if (_query.Length > 0)
        {
            // What was searched stands in place of the four, and beside it what ends the search.
            a.Search(107, end - 92, _query, () => Safely(() => Run(SearchAsync)));
            a.Button(ToolPieces.Strip(end - 89, end - 3), "Show all", "px_clear", () => Safely(() => { var on = Chosen; _query = ""; Find(on); Build(); }));
            return end + 11;
        }
        a.Button(ToolPieces.Strip(107, 157), "", "art_search", () => Safely(() => Run(SearchAsync)), scale: 1.3333f);
        var region = _regions.Count == 0 ? null : _regions[_page];
        var here = region is null ? _species : [.. _species.Where(id => id >= region.First && id <= region.Last)];
        int[] counts = [here.Count, here.Count(id => StateOf(id).Seen), here.Count(id => StateOf(id).Caught), here.Count(id => !StateOf(id).Caught)];
        return a.Tabs(160, end, FilterNames, _filter, to => Safely(() => { _filter = to; Find(Chosen); Build(); Aimed(); }), [.. counts.Select(c => $"{c}")]);
    }

    private void PaintMarks(TouchArt a)
    {
        var on = Chosen;
        var now = on is not { } id ? -1 : StateOf(id) is var state && state.Caught ? 2 : state.Seen ? 1 : 0;
        TouchSlice Mark(string word, string icon, int mark) => new(word, icon, on is not { } who ? null : now == mark ? static () => { } : () => Safely(() =>
        {
            // The one that was on the page as the finger came down.
            if (Chosen != who) return;
            Stage(who, mark switch { 0 => (false, false), 1 => (true, false), _ => (true, true) });
            _status = "";
            Build();
        }), on is null ? TouchLook.Off : now == mark ? TouchLook.Lit : TouchLook.Cold);
        _marks.Paint(a, [Mark("Not seen", "px_hide", 0), Mark("Seen", "px_show", 1), Mark("Caught", "px_ball", 2)], "marks");
    }

    private void PaintPage(TouchArt a, EditScene s, float after)
    {
        var p = a.P;
        var card = p.Card + 14;
        List<(string Name, string Icon)> acts = [("How to get it", "art_howtoget"), ("Research tasks", "art_records"), ("More", "px_all")];
        acts = [.. acts.Where(x => DeedNamed(x.Name) is not null)];
        var foot = p.Height - 54;
        var tall = acts.Count > 2 || p.Height > 420 ? 42f : 48f;
        var top = foot - acts.Count * (tall + TouchPage.Gap);
        var scene = s with { Name = s.Look is null ? "" : s.Name, Emblem = null };
        a.Layer("card", (s, card, top, _status, after), b => _dial.TouchCard(b, scene, new(card, true, top, After: after), _status, DialTone.Current.Best, null));
        for (var i = 0; i < acts.Count; i++)
        {
            var y = top + i * (tall + TouchPage.Gap);
            a.Button(TouchPage.Band(v => card + 12 + p.E(v), v => p.Before(v, 20), y, y + tall), acts[i].Name == "How to get it" ? "How to get" : acts[i].Name, acts[i].Icon, DeedNamed(acts[i].Name), scale: 1.6667f);
        }
        var changed = _staged.Count > 0;
        a.Ends("Undo", changed ? () => Safely(() => { _staged.Clear(); _stamp++; _status = ""; Build(); }) : null, "Done", () => Safely(() => Run(async () =>
        {
            // Not written: the page stays, with the changes and why.
            if (await WriteAsync()) Close(Changed);
        })), left: card);
    }
}
