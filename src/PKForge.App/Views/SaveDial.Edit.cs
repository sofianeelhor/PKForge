using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What a cell of the editor is, which says how it is drawn.</summary>
internal enum EditKind
{
    /// <summary>A small name over a value, with a picture at its end.</summary>
    Field, Level, Nature, Stat,
    /// <summary>One number of a <see cref="Stat"/>: the row draws it, this only holds its place.</summary>
    Number,
    Totals, Move, Small, Step, Game, Switch, Type, Trained, Ribbon, Form, Colours, Trainer, Bare, Memory, Bar, Mark, Fact, Egg,
    /// <summary>Words on the ground, above what they name.</summary>
    Caption,
    Words,
    /// <summary>One line: a name and its value at the other end; with a picture, a type or a switch.</summary>
    Line,
    /// <summary>How far down a list the page is.</summary>
    Rail,
    /// <summary>A picture over its name, a number under it.</summary>
    Tile,
    /// <summary>One of the page's tabs, beside its title.</summary>
    Tab,
    /// <summary>A Pokémon standing in a box, on its wallpaper.</summary>
    Slot,
    /// <summary>An attacking type against each of a team: factors in quarters, or how many of them.</summary>
    Versus,
    /// <summary>A whole box, small, on its wallpaper.</summary>
    Box,
    /// <summary>One of a ranking: its place, who, six numbers and their total.</summary>
    Ranked,
    /// <summary>A place and who was met there: the first in green, the others in red.</summary>
    Met,
}

/// <summary>
/// One cell of the editor. Left and right are given as on the disc's middle line, from 137 (the rim)
/// to 438 (the panel); the cell is bent like everything else on the page.
/// </summary>
internal sealed record EditCell(string Key, EditKind Kind, float Left, float Right, float Top, float Bottom)
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public string Note { get; init; } = "";
    public string End { get; init; } = "";
    public string? Icon { get; init; }
    public SKColor? Ink { get; init; }
    /// <summary>A bar of colour before a line's words.</summary>
    public SKColor? Swatch { get; init; }
    /// <summary>A line whose list keeps to one size of letters.</summary>
    public bool Small { get; init; }
    public string? Item { get; init; }
    public SpriteLook? Look { get; init; }
    public string? Picture { get; init; }
    /// <summary>A Gym badge's art key: in colour when <see cref="On"/>.</summary>
    public string? Badge { get; init; }
    public int Type { get; init; } = -1;
    public MoveChoice? Facts { get; init; }
    public IReadOnlyList<int> Numbers { get; init; } = [];
    public int Mood { get; init; }
    public bool On { get; init; }
    public bool Dark { get; init; }
    public bool Wrong { get; init; }
    /// <summary>How much of a line's bar is full.</summary>
    public float? Share { get; init; }
    /// <summary>A box's wallpaper and who is in it.</summary>
    public DialWall? Wall { get; init; }
    public IReadOnlyList<SlotSummary?> Mons { get; init; } = [];
    /// <summary>Shown, never under the cursor.</summary>
    public bool Still { get; init; }
}

/// <summary>A thing the page can do, on the right panel; <paramref name="Pad"/> is the button that does it from anywhere.</summary>
internal sealed record EditAction(string Name, string Icon, string? Pad = null, bool Off = false);

/// <summary>A row of the panel: who or what, what it is and what it would be.</summary>
internal sealed record EditChange(SpriteLook? Look, string Name, string Before, string After);

/// <summary>A box as the panel shows it, and what is said after its name.</summary>
internal sealed record DialPreview(DialWall? Wall, IReadOnlyList<SlotSummary?> Mons, string Count);

/// <summary>The editor as it shows.</summary>
internal sealed record EditScene
{
    /// <summary>What the key bar tells is why something can't be.</summary>
    public bool Refused { get; init; }
    public required int Page { get; init; }
    public required IReadOnlyList<(string Name, string Icon)> Pages { get; init; }
    /// <summary>Who stands in each of the disc's places, for those that hold a Pokémon.</summary>
    public IReadOnlyList<(SpriteLook Look, int Level)?> Faces { get; init; } = [];
    /// <summary>The page's title, when it isn't the disc's word; and what stands beside it.</summary>
    public string? Title { get; init; }
    public string Aside { get; init; } = "";
    /// <summary>Who or what stands at the right: a Pokémon, an item's picture, or an icon.</summary>
    public SpriteLook? Look { get; init; }
    public string? Item { get; init; }
    public string? Emblem { get; init; }
    public SKColor? EmblemInk { get; init; }
    /// <summary>Words under its name, then facts, a name and a value each.</summary>
    public string Note { get; init; } = "";
    public IReadOnlyList<(string Name, string Value)> Facts { get; init; } = [];
    public IReadOnlyList<EditChange> Changes { get; init; } = [];
    /// <summary>Types under a word each.</summary>
    public IReadOnlyList<(string Name, IReadOnlyList<int> Types)> Groups { get; init; } = [];
    /// <summary>The wallpaper the cells stand on.</summary>
    public DialWall? Wall { get; init; }
    /// <summary>A box shown whole at the right, in place of a Pokémon; its name goes under it.</summary>
    public DialPreview? Preview { get; init; }
    public bool IsEgg { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<int> Types { get; init; }
    public bool? Legal { get; init; }
    public bool Pending { get; init; }
    public required IReadOnlyList<EditCell> Cells { get; init; }
    public required IReadOnlyList<EditAction> Actions { get; init; }
    /// <summary>The key of the cell under the cursor, or "act0", "act1"... on the panel.</summary>
    public required string Cursor { get; init; }
    /// <summary>The number under the cursor is being turned.</summary>
    public bool Turning { get; init; }
    public required IReadOnlyList<(string Key, string Text)> Keys { get; init; }
    public required string Told { get; init; }
    public string More { get; init; } = "";
    public string? Game { get; init; }
    /// <summary>Hidden Power's type and the potential's stars, on the page of the stats.</summary>
    public (int Type, int Stars)? Power { get; init; }
    /// <summary>A treat's five flavours, from spicy round to sour, in place of a picture.</summary>
    public IReadOnlyList<int>? Flavors { get; init; }
    /// <summary>Why there is nothing on the page.</summary>
    public string? Empty { get; init; }
}

/// <summary>The Pokémon editor: the disc cut in ten pages, the open one's fields beside it, what can be done at the right.</summary>
internal sealed partial class SaveDial
{
    public static readonly (string Name, string Icon)[] EditPages =
    [
        ("Info", "art_info"), ("Stats", "art_stats"), ("Moves", "art_moves"), ("Met", "art_origin"), ("Potential", "px_train"),
        ("Awards", "art_achievements"), ("Form", "px_palette"), ("Trainers", "art_card"), ("Looks", "px_fashion"), ("Egg", "art_egg"),
    ];

    public const float EditLeft = 137, EditRight = 438, EditFoot = 329;
    /// <summary>The disc is cut in as many places as there are pages, never fewer than the six of the page itself.</summary>
    private static float StepOf(int pages) => 6 * Dial.Step / MathF.Max(6, pages);

    /// <summary>Where what can be done begins on the panel, under what it says; and how tall each is.</summary>
    public static float ActionsTop(EditScene s) => 116 + PreviewTall(s) + (s.Power is null ? 0 : 42) + (s.Facts.Count == 0 ? 0 : s.Facts.Count * 18 + 5) + (s.Note.Length == 0 ? 0 : NoteLines(s.Note).Count * 15 + 6)
        + (s.Changes.Count == 0 ? 0 : s.Changes.Count * ChangeTall + 4) + s.Groups.Sum(GroupTall);

    private const float ChangeTall = 21;
    private static float PreviewTall(EditScene s) => s.Preview is null ? 0 : 25;
    private static float GroupTall((string Name, IReadOnlyList<int> Types) g) => 19 + (g.Types.Count + 2) / 3 * 17;

    /// <summary>Where a title's plate ends, for what stands beside it.</summary>
    public static float TitleEnd(string title)
    {
        var size = 24f;
        while (size > 12 && ChipArt.Measure(title, size) > EditRight - EditLeft - Dial.E(4) - 60) size -= 4;
        return EditLeft + Dial.E(4) + ChipArt.Measure(title, size) + 40;
    }

    public static float ActionPitch(float top, int count) => MathF.Min(34.5f, (EditFoot - top) / Math.Max(1, count));

    private const float NoteRoom = 172;
    private static (string Text, List<string> Lines) _noted = ("", []);
    private static List<string> NoteLines(string note)
    {
        if (_noted.Text != note) _noted = (note, [.. note.Split('\n').SelectMany(l => Wrap(l, NoteRoom)).Take(6)]);
        return _noted.Lines;
    }

    private static readonly string[] Arrowhead = ["#...", "##..", "###.", "####", "###.", "##..", "#..."];
    private static readonly string[] ArrowTail = ["...#", "..##", ".###", "####", ".###", "..##", "...#"];
    public static readonly SKColor[] StatInks =
        [new(120, 220, 120), new(240, 90, 80), new(240, 170, 80), new(110, 150, 250), new(120, 210, 220), new(240, 130, 200)];

    private readonly ChipLayer _cells = new(), _actions = new();
    private int _editPages;
    private readonly List<(SKRect Where, DialHit Hit)> _editHits = [], _actionHits = [];

    public DialHit? EditHitAt(SKPoint device)
    {
        if (_at is not { } at) return null;
        var p = at.Page.ToArt(device);
        if (Among(p, _keyHits, _headHits, _actionHits, _editHits) is { } found) return found.Hit;
        return p.Y < at.Foot && Dial.PlaceAt(p, Math.Max(6, _editPages)) is >= 0 and var place && place < _editPages ? new("page", place) : null;
    }

    /// <summary>The plate a touch is on, as it is drawn; null where nothing answers.</summary>
    private DialPoint[]? EditShape(Dial at, EditScene s, SKPoint device)
    {
        if (EditHitAt(device) is not { } hit) return null;
        var r = Among(at.Page.ToArt(device), _keyHits, _headHits, _actionHits, _editHits)?.Where ?? default;
        switch (hit.Kind)
        {
            case "page": return Dial.Wedge(hit.Index, hit.Index == s.Page ? 9 : 0, 3, StepOf(s.Pages.Count));
            case "act": return hit.Index < s.Actions.Count && s.Actions[hit.Index].Off ? null : DialArt.Bent(at, 32, at.R(635), r.Top + 1.5f, r.Bottom - 1.5f, 3.5f);
            case "cell":
                if (hit.Index >= s.Cells.Count) return null;
                var cell = s.Cells[hit.Index];
                return Dial.Arc(K(at, cell.Left), K(at, cell.Right), cell.Top, cell.Bottom, 3.5f, 3.5f, 3.5f, 3.5f);
            case "legal": return DialArt.Lean(r.Left + 6, r.Left + 54, 9, 26, 4);
            default: return KeyShape(at, r, hit);
        }
    }

    /// <summary>Which half of a cell a touch is on: below 0 its left, above 0 its right.</summary>
    public float EditSide(SKPoint device, EditCell cell)
    {
        if (_at is not { } at) return 0;
        var p = at.Page.ToArt(device);
        return p.X - ((K(at, cell.Left) + K(at, cell.Right)) / 2 + Dial.E((cell.Top + cell.Bottom) / 2));
    }

    /// <param name="finger">Where a finger presses, on the screen: what is under it lights.</param>
    public void PaintEdit(SKCanvas c, SKImageInfo info, EditScene s, SKPoint? finger = null)
    {
        var began = Now;
        var page = new ChipPage(info);
        var at = _at = new Dial(page);
        Arrived();
        _editPages = s.Pages.Count;
        c.Clear(DialTone.Current.Page);
        var full = new SKRectI(0, 0, info.Width, info.Height);
        var hero = DialPictures.Hero(s.Game, Redraw);
        Keep(_page, c, info, page, full, (s.Title ?? s.Pages[s.Page].Name, s.Aside), a => EditGround(a, at, s));
        EditWheel(c, info, page, at, s, hero);
        Keep(_head, c, info, page, full, (s.Look, s.IsEgg, s.Name, string.Join(',', s.Types), s.Legal, s.Pending, (s.Item, s.Emblem, s.EmblemInk, s.Preview, s.Flavors is { } tastes ? string.Join(',', tastes) : "")), a => EditHead(a, at, s));
        var (down, ink) = Coming(s.Page, s.Pages.Count);
        c.Save();
        c.Translate(0, MathF.Round(down * page.Unit));
        Keep(_cells, c, info, page, full, (s.Cells, s.Cursor, s.Turning, s.Empty, s.Wall), a => Cells(a, at, s), ink);
        c.Restore();
        ink?.Dispose();
        Keep(_actions, c, info, page, full, (s.Actions, s.Cursor, (s.Power, s.Preview, s.Name), string.Join('|', s.Facts), s.Note, string.Join('|', s.Changes), string.Join('|', s.Groups.Select(x => x.Name + string.Join(',', x.Types)))), a => Actions(a, at, s));
        var (battery, low) = BankChip.BatteryNow();
        Keep(_keys, c, info, page, full, (string.Join('|', s.Keys.Select(k => k.Key + k.Text)), s.Told, s.More, s.Refused, battery, low),
            a => PaintKeys(a, at, s.Keys, s.Told, s.More, true, battery, low, s.Refused));
        if (finger is { } touch && EditShape(at, s, touch) is { } shape)
        {
            c.Save();
            page.Enter(c);
            Glow(new ChipArt(c, page), shape);
            c.Restore();
        }
        Begun(began);
    }

    /// <summary>Where a cell's side stands on this screen: a wider one spreads them.</summary>
    internal static float K(Dial at, float k) => at.CellsLeft + (k - EditLeft) * (at.CellsRight - at.CellsLeft) / (EditRight - EditLeft);

    private static float PanelAt(Dial at, float y, float more = 0) => at.X(y, 26 + more);

    // ── The disc and the title ─────────────────────────────────────────────

    private static void EditGround(ChipArt a, Dial at, EditScene s)
    {
        var t = DialTone.Current;
        var page = at.Page;
        ScreenEdge.Grid(page.Unit, 4, 11, t.Page, t.Grid);
        a.Rect(0, -page.Spare - 1, page.Width + 1, 361 + page.Spare, t.Page);
        for (var x = 4f; x < page.Width; x += 11) a.Rect(x, -page.Spare - 1, x + 1, 361 + page.Spare, t.Grid);
        for (var y = -MathF.Ceiling(page.Spare / 11) * 11 + 4; y < 360 + page.Spare; y += 11) a.Rect(0, y, page.Width + 1, y + 1, t.Grid);

        var title = s.Title ?? s.Pages[s.Page].Name;
        var left = EditLeft + Dial.E(4);
        var size = 24f;
        var room = K(at, EditRight) - left - 60;
        while (size > 12 && ChipArt.Measure(title, size) > room) size -= 4;
        title = ChipArt.Fit(title, room, size);
        var end = left + ChipArt.Measure(title, size) + 27;
        if (s.Aside.Length > 0) a.Text(ChipArt.Fit(s.Aside, K(at, EditRight) - end - 26), end + 20, 20, PksmPaint.Mix(t.Label, t.Value, 0.35f), shade: t.Shade);
        a.Plate([new(left, 4, 4), new(end, 4, 4), new(end + 11, 37, 4), new(EditLeft + Dial.E(37), 37, 4)], DialPlate.Gloss, shadow: true);
        a.Text(title, EditLeft + Dial.E(20) + 11, 20, t.Ink, size, shade: Under);
    }

    private void EditWheel(SKCanvas c, SKImageInfo info, ChipPage page, Dial at, EditScene s, SKImage? hero)
    {
        var t = DialTone.Current;
        var step = StepOf(s.Pages.Count);
        void Name(ChipArt a, int i, float pulled)
        {
            var on = pulled > 0.5f;
            var (name, icon) = s.Pages[i];
            if (i < s.Faces.Count && s.Faces[i] is { } face)
            {
                var degrees = Dial.First + step * (i + 0.5f);
                var (body, level) = (Dial.At(262 + 6 * pulled, degrees), Dial.At(224 + 6 * pulled, degrees));
                Mon(a, new SlotSummary(0, 0, face.Look.Species, null, face.Look.Shiny, true, face.Look.Form, Traits: face.Look.Traits), body.X, body.Y, 3, false);
                a.Say(face.Level.ToString(CultureInfo.InvariantCulture), level.X, level.Y + 1, on ? t.Rim : t.Value, SKTextAlign.Center);
                return;
            }
            a.Along(228 + 5 * pulled, Dial.First + step * (i + 0.5f), () =>
            {
                if (Asset($"ui/pksm/{icon}.png") is { } image)
                {
                    a.Trace(image, 1, 1, 16, on ? Under : t.Shade);
                    a.Trace(image, 0, 0, 16, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f));
                }
                a.Text(ChipArt.Fit(name, icon.Length == 0 ? 70 : 56), icon.Length == 0 ? 0 : 13, 0, on ? t.Ink : t.Value, shade: on ? Under : t.Shade);
            });
        }
        Wheel(c, info, page, at, "pages", 1, s.Page, (hero, string.Join('|', s.Pages), string.Join('|', s.Faces)), a =>
        {
            Ring(a);
            for (var i = -10; i < 24; i++) Place(a, Dial.Wedge(i, step: step), new(t.PlaceTop, t.Panel, t.Line, 1), hero);
            for (var i = 0; i < s.Pages.Count; i++) Name(a, i, 0);
        }, (a, place, pulled) =>
        {
            a.Plate(Dial.Wedge(place, 9 * pulled, 3, step), DialPlate.Gloss, shadow: true);
            for (var i = 0; i < s.Pages.Count; i++)
                if (MathF.Abs(i - place) is < 0.6f and var off) Name(a, i, pulled * (1 - off));
        });
    }

    // ── The Pokémon ────────────────────────────────────────────────────────

    /// <summary>Where a window's Pokémon stands in its corner.</summary>
    public (float X, float Foot, float Step)? Measured(SKImageInfo info, SpriteLook look, string name)
    {
        var page = new ChipPage(info);
        var at = new Dial(page);
        using var nowhere = new SKPictureRecorder();
        var a = new ChipArt(nowhere.BeginRecording(new SKRect(0, 0, 1, 1)), page);
        Front(a, at, look, false, default, 112, (76, 98, PanelAt(at, 96, 12) + ChipArt.Measure(name, 16) + 6), draw: false);
        return _frontAt;
    }

    private void EditHead(ChipArt a, Dial at, EditScene s)
    {
        var t = DialTone.Current;
        _headHits.Clear();
        const float top = 112;
        IReadOnlyList<SKColor> types = s.IsEgg ? NoTypes : [.. s.Types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor())];
        a.HeadBeamsOf(y => PanelAt(at, y), at.Top - 14, top, types, 0);
        var stop = at.Width - 8;
        var x = PanelAt(at, 96, 12);
        // Painted again once the item's picture is there.
        _lacks |= s.Item is { } waited && ChipItems.Of(waited, Redraw) is null;
        if (s.Preview is { } preview) Previewed(a, at, preview);
        else if (s.Flavors is { } flavors) Tastes(a, (PanelAt(at, 46) + at.Width) / 2 + 4, 50, 29, flavors);
        else if (s.Look is { } look0) stop = Front(a, at, look0, s.IsEgg, default, top, (76, 98, x + ChipArt.Measure(s.Name, 16) + 6));
        else if (s.Item is { } item && ChipItems.Of(item, Redraw) is { } art)
        {
            var most = MathF.Floor(78f * 3 / Math.Max(art.Drawn.Width, art.Drawn.Height));
            a.Picture(art.Image, art.Drawn, (PanelAt(at, 46) + at.Width) / 2 + 4, 44, Math.Clamp(most, 1, 8), standing: false);
        }
        else if (s.Emblem is { } emblem) Icon(a, emblem, (PanelAt(at, 46) + at.Width) / 2 + 4, 44, s.EmblemInk ?? t.Rim, 4);

        var room = MathF.Max(60, stop - x - 6);
        var size = 20f;
        while (size > 12 && ChipArt.Measure(s.Name, size) > room) size -= 4;
        if (s.Preview is null) a.Text(ChipArt.Fit(s.Name, room, size), x, 95, t.Rim, size, shade: t.Shade);

        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > top; y -= 8) edge.Add(new(PanelAt(at, y), y));
        edge.Add(new(PanelAt(at, top), top));
        edge.Add(new(at.Width + 20, top));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        using (var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge))) a.Plate(panel, new(t.Panel, t.Panel, t.Edge, 1.2f));

        var word = s.Legal switch { true => "Legal", false => "Illegal", _ => s.Pending ? "..." : "" };
        if (word.Length == 0) return;
        var look = s.Legal switch { true => Good, false => Bad, _ => DialPlate.Rest };
        var tx = PanelAt(at, 18, 12);
        a.Plate(DialArt.Lean(tx, tx + 48, 9, 26, 4), look);
        a.Text(word, tx + 26, 17, s.Legal is null ? t.ColdInk : MoodInk(s.Legal == true ? 1 : -1), align: SKTextAlign.Center, shade: PksmPaint.Mix(look.Bottom ?? t.Panel, SKColors.Black, 0.5f));
        _headHits.Add((new(tx - 6, 0, tx + 58, 34), new("legal", 0)));
    }

    /// <summary>A treat's flavours on their five spokes, each named in its colour.</summary>
    private static void Tastes(ChipArt a, float cx, float cy, float radius, IReadOnlyList<int> flavors)
    {
        var t = DialTone.Current;
        var most = Math.Max(1, flavors.Max());
        SKPoint On(int i, float share)
        {
            var angle = (i * 72 - 90) * MathF.PI / 180;
            return new(cx + MathF.Cos(angle) * radius * share, cy + MathF.Sin(angle) * radius * share);
        }
        DialPoint[] Ring(Func<int, float> share) => [.. Enumerable.Range(0, 5).Select(i => On(i, share(i))).Select(p => new DialPoint(p.X, p.Y))];
        a.Plate(Ring(_ => 1), new(t.Dark, t.Dark, t.Edge, 1));
        a.Plate(Ring(_ => 0.5f), new(t.Dark, t.Dark, t.Line, 1));
        a.Plate(Ring(i => 0.08f + 0.92f * flavors[i] / most), new(PksmPaint.Mix(t.Edge, t.Dark, 0.35f), PksmPaint.Mix(t.Edge, t.Dark, 0.6f), t.Rim, 1));
        for (var i = 0; i < 5; i++)
        {
            var p = On(i, 1);
            var (dx, align) = i switch { 0 => (0f, SKTextAlign.Center), 1 or 2 => (6f, SKTextAlign.Left), _ => (-6f, SKTextAlign.Right) };
            a.Text(ContestTreatsEditor.Flavors[i], p.X + dx, p.Y + (i == 0 ? -8 : 1), Pksm.Signal(ContestTreatsEditor.FlavorInks[i], PksmPaint.Mix(ContestTreatsEditor.FlavorInks[i], SKColors.Black, 0.35f)), align: align);
        }
    }

    /// <summary>Who stands in a box, each in its place, at the icons' own size or twice it.</summary>
    private void Inside(ChipArt a, IReadOnlyList<SlotSummary?> mons, Func<float, float> left, Func<float, float> right, float top, float bottom, float step)
    {
        var columns = mons.Count is 20 or 25 ? 5 : 6;
        var rows = Math.Max(1, (mons.Count + columns - 1) / columns);
        for (var i = 0; i < mons.Count; i++)
        {
            if (mons[i] is not { } mon) continue;
            var y = top + (i / columns + 0.5f) * (bottom - top) / rows;
            var (l, r) = (left(y), right(y));
            Mon(a, mon, l + (i % columns + 0.5f) * (r - l) / columns, y, step, false);
        }
    }

    private void Previewed(ChipArt a, Dial at, DialPreview preview)
    {
        var t = DialTone.Current;
        const float top = 8, bottom = 108;
        var edge = new List<DialPoint>();
        for (var y = bottom; y > top; y -= 10) edge.Add(new(PanelAt(at, y, 8), y));
        edge.Add(new(PanelAt(at, top, 8), top));
        edge.Add(new(at.Width - 6, top, 3));
        edge.Add(new(at.Width - 6, bottom, 3));
        using var body = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
        a.Plate(body, DialPlate.Flat(t.Panel), shadow: true);
        Wallpaper(a, preview.Wall, body);
        Inside(a, preview.Mons, y => PanelAt(at, y, 14), _ => at.Width - 10, top + 5, bottom - 3, 2);
        a.Outline(body, t.Edge, 1.2f);
    }

    internal static DialPlate Good => DialTone.Current.Light
        ? new(new(0xCF, 0xF2, 0xDA), new(0xB4, 0xE6, 0xC4), new(0x22, 0x9A, 0x52), 1) : new(new(10, 92, 74), new(6, 58, 60), new(40, 214, 104), 1);
    internal static DialPlate Bad => DialTone.Current.Light
        ? new(new(0xFA, 0xD8, 0xDC), new(0xF2, 0xC0, 0xC8), new(0xC8, 0x34, 0x44), 1) : new(new(124, 34, 58), new(82, 20, 48), new(255, 104, 112), 1);
    private static DialPlate Deep => new(DialTone.Current.Dark, DialTone.Current.Dark, DialTone.Current.Line, 1);
    internal static SKColor MoodInk(int mood) => mood > 0 ? Pksm.Signal(new(196, 255, 220), new(0x0E, 0x5C, 0x30)) : Pksm.Signal(new(255, 214, 214), new(0x8A, 0x1C, 0x2C));

    // ── What can be done ───────────────────────────────────────────────────

    private void Actions(ChipArt a, Dial at, EditScene s)
    {
        var t = DialTone.Current;
        _actionHits.Clear();
        var y0 = ActionsTop(s);
        var told = 126f + PreviewTall(s);
        if (s.Preview is { } shown)
        {
            var (x, end) = (PanelAt(at, 128, 12), at.Width - 9);
            a.Text(shown.Count, end, 128, t.Label, align: SKTextAlign.Right);
            var (size, room) = (20f, end - x - ChipArt.Measure(shown.Count) - 8);
            while (size > 12 && ChipArt.Measure(s.Name, size) > room) size -= 4;
            a.Text(ChipArt.Fit(s.Name, room, size), x, 128, t.Rim, size, shade: t.Shade);
        }
        if (s.Note.Length > 0)
        {
            foreach (var line in NoteLines(s.Note))
            {
                a.Text(line, PanelAt(at, told, 12), told, t.Value);
                told += 15;
            }
            told += 6;
        }
        for (var i = 0; i < s.Facts.Count; i++)
        {
            var (name, value) = s.Facts[i];
            var x = PanelAt(at, told, 12);
            a.Text(name, x, told, t.Label);
            var end = at.Width - 9;
            a.Text(ChipArt.Fit(value, end - x - ChipArt.Measure(name) - 10), end, told, t.Rim, align: SKTextAlign.Right);
            told += 18;
        }
        foreach (var (look, name, before, after) in s.Changes)
        {
            var x = PanelAt(at, told, 10);
            if (look is { } face) { TileMon(a, face, x + 9, told); x += 22; }
            var end = at.Width - 9;
            var same = before == after;
            a.Text(ChipArt.Fit(after, 70), end, told, same ? t.Label : t.Best, align: SKTextAlign.Right);
            end -= MathF.Min(70, ChipArt.Measure(after)) + 6;
            if (!same)
            {
                a.Glyph(Arrowhead, end - 4, told - 3, t.Label);
                end -= 9;
                a.Text(ChipArt.Fit(before, 60), end, told, t.Value, align: SKTextAlign.Right);
                end -= MathF.Min(60, ChipArt.Measure(before)) + 6;
            }
            a.Text(ChipArt.Fit(name, end - x), x, told, look is null ? t.Label : t.Rim);
            told += ChangeTall;
        }
        if (s.Changes.Count > 0) told += 4;
        foreach (var group in s.Groups)
        {
            a.Text(group.Name, PanelAt(at, told, 12), told, t.Label);
            told += 12;
            for (var i = 0; i < group.Types.Count; i++) a.TypeTag(group.Types[i], PanelAt(at, told + i / 3 * 17 + 7, 12) + i % 3 * 57, told + i / 3 * 17);
            told += 7 + (group.Types.Count + 2) / 3 * 17;
        }
        if (s.Power is { } power)
        {
            var room = PanelAt(at, 126, 94);
            a.Text("Hidden Power", PanelAt(at, 126, 12), 126, t.Label);
            if (TypeFacts.IsValid(power.Type)) a.TypeTag(power.Type, room, 119);
            else a.Text("-", room, 126, t.Faint);
            if (power.Stars >= 0) a.Text("Potential", PanelAt(at, 146, 12), 146, t.Label);
            if (power.Stars >= 0) a.Stars(PanelAt(at, 146, 94), 142, power.Stars);
        }
        var pitch = ActionPitch(y0, s.Actions.Count);
        var right = at.R(635);
        for (var i = 0; i < s.Actions.Count; i++)
        {
            var act = s.Actions[i];
            var y = y0 + pitch * (i + 0.5f);
            var on = s.Cursor == $"act{i}";
            var ink = act.Off ? on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.35f) : t.Faint : on ? t.Ink : t.Light ? t.ColdInk : t.Rim;
            a.Plate(DialArt.Bent(at, 32, right, y - pitch / 2 + 1.5f, y + pitch / 2 - 1.5f, 3.5f), on ? DialPlate.Gloss : act.Off ? DialPlate.Rest : DialPlate.Cold, shadow: on);
            Icon(a, act.Icon, PanelAt(at, y, 24), y, ink, pitch > 31 ? 1.6667f : pitch > 24 ? 1.3333f : 1);
            a.Text(ChipArt.Fit(act.Name, right - 28 - PanelAt(at, y, 42)), PanelAt(at, y, 42), y, ink, shade: on ? Under : t.Shade);
            if (act.Pad is { } pad) a.Key(pad, right - 13, y, act.Off ? t.Faint : on ? t.Ink : t.Key);
            _actionHits.Add((new(PanelAt(at, y), y - pitch / 2, at.Width + 10, y + pitch / 2), new("act", i)));
        }
    }

    // ── The cells ──────────────────────────────────────────────────────────

    private void Cells(ChipArt a, Dial at, EditScene s)
    {
        _editHits.Clear();
        var t = DialTone.Current;
        if (s.Empty is { } empty)
        {
            var y = 150f;
            foreach (var line in Wrap(empty, (K(at, EditRight) - at.CellsLeft - 56) * 0.75f))
            {
                a.Say(line, (at.CellsLeft + K(at, EditRight)) / 2 + Dial.E(y), y, t.Value, SKTextAlign.Center, 16);
                y += 21;
            }
        }
        if (s.Wall is { } wall)
        {
            using var body = DialArt.Path(Dial.Arc(at.CellsLeft + 2, K(at, EditRight) + 3, at.WallTop, at.WallBottom, 3, 3, 3, 3));
            a.Plate(body, DialPlate.Flat(t.Panel), shadow: true);
            Wallpaper(a, wall, body);
            a.Outline(body, t.Light ? t.Rim : new SKColor(20, 48, 100), 2.2f);
            a.Outline(body, new SKColor(214, 228, 250), 1);
        }
        // What came first leads to what came next.
        var steps = s.Cells.Where(x => x.Kind == EditKind.Step).ToList();
        for (var i = 1; i < steps.Count; i++)
        {
            var (from, to) = (steps[i - 1].Bottom - 12, steps[i].Top + 12);
            a.Plate([new(at.CellsLeft + Dial.E(from) + 24, from), new(at.CellsLeft + Dial.E(from) + 30, from), new(at.CellsLeft + Dial.E(to) + 30, to), new(at.CellsLeft + Dial.E(to) + 24, to)], DialPlate.Flat(t.Edge));
        }
        // The one under the cursor over its neighbours, for its shadow.
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < s.Cells.Count; i++)
            {
                var x = s.Cells[i];
                var on = x.Kind == EditKind.Stat ? s.Cursor == $"iv{x.Numbers[0]}" || s.Cursor == $"ev{x.Numbers[0]}" : !x.Still && x.Key == s.Cursor;
                if (on != (pass == 1)) continue;
                Cell(a, at, s, x, on);
                if (x.Still) continue;
                var m = (x.Top + x.Bottom) / 2;
                _editHits.Add((new(K(at, x.Left) + Dial.E(m), x.Top, K(at, x.Right) + Dial.E(m), x.Bottom), new("cell", i)));
            }
    }

    private void Cell(ChipArt a, Dial at, EditScene s, EditCell x, bool on)
    {
        var t = DialTone.Current;
        var (k0, k1, top, bottom) = (K(at, x.Left), K(at, x.Right), x.Top, x.Bottom);
        var m = (top + bottom) / 2;
        var label = on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.15f) : at.Touch && !x.Still ? PksmPaint.Mix(t.Label, t.Value, 0.5f) : t.Label;
        var ink = on ? t.Ink : x.Dark && x.Value.Length == 0 ? t.Faint : t.Value;
        var under = on ? Under : t.Shade;
        float L(float y, float more = 0) => k0 + Dial.E(y) + more;
        float R(float y, float less = 0) => k1 + Dial.E(y) - less;
        void Plate(DialPlate look) => a.Plate(Dial.Arc(k0, k1, top, bottom, 3.5f, 3.5f, 3.5f, 3.5f), on ? DialPlate.Gloss : at.Touch ? Touchable(x, look) : look, shadow: on);
        // The largest whole size the words fit in, from one asked for.
        void Big(string text, float left, float y, float room, float size, SKColor color, SKTextAlign align = SKTextAlign.Left)
        {
            while (size > 12 && ChipArt.Measure(text, size) > room) size -= 4;
            a.Text(ChipArt.Fit(text, room, size), left, y, color, size, align, under);
        }

        switch (x.Kind)
        {
            case EditKind.Caption:
                a.Text(x.Label, L(m, 14), m, t.Label, shade: t.Shade);
                if (x.Value.Length > 0) a.Text(x.Value, R(m, 8), m, PksmPaint.Mix(t.Label, t.Value, 0.5f), align: SKTextAlign.Right, shade: t.Shade);
                break;

            case EditKind.Words:
            {
                Plate(Deep);
                var y = top + 16;
                foreach (var line in Wrap(x.Value, k1 - k0 - 32))
                {
                    if (y > bottom - 8) break;
                    a.Text(line, L(y, 14), y, t.Value);
                    y += 16;
                }
                break;
            }

            case EditKind.Rail:
                Rail(a, y => k0 + Dial.E(y), top, bottom, x.Numbers[0] / (float)x.Numbers[2], x.Numbers[1] / (float)x.Numbers[2]);
                break;

            case EditKind.Tab:
            {
                Plate(x.On ? DialPlate.Cold with { Line = t.Rim, Width = 1.5f } : DialPlate.Rest);
                a.Text(x.Value, (L(m) + R(m)) / 2, m, on ? t.Ink : x.On ? t.ColdInk : t.Value, align: SKTextAlign.Center, shade: under);
                if (x.Mood == 0) break;
                a.Glyph(ArrowTail, L(m, 6), m - 3, on ? t.Ink : t.ColdInk);
                a.Glyph(Arrowhead, R(m, 10), m - 3, on ? t.Ink : t.ColdInk);
                break;
            }

            case EditKind.Slot:
                if (on) Plate(DialPlate.Gloss);
                if (x.Look is { } standing)
                {
                    using var back = x.Dark && !on ? new SKPaint { Color = SKColors.White.WithAlpha(90) } : null;
                    TileMon(a, standing, (L(m) + R(m)) / 2, m, back);
                }
                break;

            case EditKind.Ranked:
            {
                // Its numbers in the same columns all the way down; no Pokémon: the columns' names.
                var end = R(m, 10);
                const float each = 23, last = 42;
                for (var i = 0; i < 6; i++)
                {
                    var cx = end - last - each * (5.5f - i);
                    if (x.Look is null) { a.Text(Caps[i], cx, m, t.Label, align: SKTextAlign.Center); continue; }
                }
                if (x.Look is not { } ranked) { a.Text("Total", end, m, t.Label, align: SKTextAlign.Right); break; }
                Plate(DialPlate.Rest);
                a.Text(x.Label, L(m, 9), m, on ? t.Ink : t.Label);
                var from = L(m, 13) + ChipArt.Measure("00");
                TileMon(a, ranked, from + 13, m);
                from += 29;
                for (var i = 0; i < 6; i++)
                {
                    var cx = end - last - each * (5.5f - i);
                    var full = x.Numbers[i] >= x.Numbers[6];
                    a.Text(x.Numbers[i].ToString(CultureInfo.InvariantCulture), cx, m - 3, on ? t.Ink : full ? t.Best : t.Value, align: SKTextAlign.Center);
                    Meter(a, cx - 8, cx + 8, m + 6, 3, x.Numbers[i] / (float)Math.Max(1, x.Numbers[6]), on ? t.Ink : full ? t.Best : t.Edge);
                }
                a.Text(x.End, end, m - (x.Numbers[7] < 0 ? 0 : 8), on ? t.Ink : t.Rim, 16, SKTextAlign.Right, under);
                if (x.Numbers[7] >= 0) a.Stars(end - 41, m + 5, x.Numbers[7]);
                var room = end - last - each * 6 - 3 - from;
                a.Text(ChipArt.Fit(x.Value, room), from, m - 6, on ? t.Ink : t.Value, shade: under);
                a.Text(ChipArt.Fit(x.Note, room), from, m + 8, on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.15f) : PksmPaint.Mix(t.Label, t.Value, 0.35f));
                break;
            }

            case EditKind.Met:
            {
                Plate(DialPlate.Rest);
                const float wide = 30;
                var most = 4;
                var shown = Math.Min(x.Mons.Count, x.Mons.Count > most ? most - 1 : most);
                var from = R(m, 8) - Math.Min(most, x.Mons.Count) * (wide + 2);
                a.Text(ChipArt.Fit(x.Value, from - L(m, 11) - 6), L(m, 11), m, on ? t.Ink : t.Value, shade: under);
                for (var i = 0; i < shown; i++)
                {
                    var x0 = from + i * (wide + 2);
                    a.Plate(DialArt.Lean(x0, x0 + wide, top + 3, bottom - 3, 2, 2.5f), i == 0 ? Good : Bad);
                    if (x.Mons[i] is { } met) TileMon(a, met.Look, x0 + wide / 2, m);
                }
                if (x.Mons.Count > shown) a.Text($"+{x.Mons.Count - shown}", from + shown * (wide + 2) + wide / 2, m, on ? t.Ink : MoodInk(-1), align: SKTextAlign.Center, shade: under);
                break;
            }

            case EditKind.Box:
            {
                var shape = Dial.Arc(k0, k1, top, bottom, 3.5f, 3.5f, 3.5f, 3.5f);
                using var body = DialArt.Path(shape);
                a.Plate(body, DialPlate.Flat(t.Panel), shadow: on);
                Wallpaper(a, x.Wall, body);
                var name = bottom - 15;
                Inside(a, x.Mons, y => L(y, 5), y => R(y, 5), top + 6, name - 1, 1);
                // One that holds nothing, or is on its way elsewhere, steps back.
                if (x.Dark || x.Mood != 0) a.Plate(body, DialPlate.Flat(t.Dark.WithAlpha(x.Mood != 0 ? (byte)190 : (byte)130)));
                a.Plate(Dial.Arc(k0 + 2, k1 - 2, name, bottom - 2, 2.5f, 2.5f, 2.5f, 2.5f), on ? DialPlate.Gloss : new(t.Dark, t.Dark, t.Line, 1));
                if (x.Label.Length > 0)
                    a.Text(ChipArt.Fit(x.Label, k1 - k0 - 12), (L(name + 6.5f) + R(name + 6.5f)) / 2, name + 6, on ? t.Ink : x.Dark ? t.Label : t.Value, align: SKTextAlign.Center, shade: under);
                if (x.Share is > 0 and var full)
                {
                    void Bar(float to, SKColor color)
                    {
                        var (l, r) = (L(top + 3, 6), L(top + 3, 6) + (k1 - k0 - 12) * to);
                        a.Plate([new(l, top + 2), new(r, top + 2), new(r, top + 4), new(l, top + 4)], DialPlate.Flat(color));
                    }
                    Bar(1, t.Dark);
                    Bar(MathF.Min(1, full), on ? t.Ink : t.Key);
                }
                if (x.Icon is { } sign) Icon(a, sign, R(top + 15, 13), top + 15, SKColors.White, 1);
                if (x.Mood != 0) Icon(a, "px_move", (L(m - 6) + R(m - 6)) / 2, m - 6, SKColors.White, 1.3333f);
                if (x.On) Icon(a, "art_selected", L(top + 15, 13), top + 15, SKColors.White, 1);
                a.Outline(body, on ? t.Rim : x.On ? t.Best : t.Line, on || x.On ? 1.8f : 1);
                break;
            }

            case EditKind.Versus:
            {
                a.TypeTag(x.Type, L(m, 6), top + 0.5f, bottom - top - 1);
                var from = L(m, 64);
                var each = (R(m, 6) - from) / x.Numbers.Count;
                for (var i = 0; i < x.Numbers.Count; i++)
                {
                    var v = x.Numbers[i];
                    // Counts: weak, resist, not hit at all. Factors: quarters, 4 being nothing to say.
                    var mood = x.Mood != 0 ? v == 0 ? 0 : i == 0 ? -1 : 1 : v > 4 ? -1 : v < 4 ? 1 : 0;
                    a.Plate(DialArt.Lean(from + i * each + 1, from + (i + 1) * each - 1, top + 0.5f, bottom - 1, 0, 1.5f), mood < 0 ? Bad : mood > 0 ? Good : Deep);
                    if (mood == 0) continue;
                    var word = x.Mood != 0 ? v.ToString(CultureInfo.InvariantCulture) : v switch { 0 => "0", 1 => "1/4", 2 => "1/2", 8 => "x2", 16 => "x4", _ => $"x{v / 4f:0.#}" };
                    a.Text(word, from + (i + 0.5f) * each, m, MoodInk(mood), align: SKTextAlign.Center);
                }
                break;
            }

            case EditKind.Line:
            {
                Plate(x.Wrong ? Bad : x.Dark ? Deep : x.On && x.Mood == 0 ? DialPlate.Cold : DialPlate.Rest);
                var from = L(m, 11);
                var until = R(m, 10);
                if (x.Swatch is { } swatch)
                {
                    a.Plate(DialArt.Lean(from, from + 5, top + 6, bottom - 6, 2, 1), DialPlate.Flat(swatch));
                    from += 12;
                }
                if (x.Look is not null || x.Item is not null || x.Icon is not null)
                {
                    // A Pokémon's own icon is wider than the others.
                    Ending(a, x, from + (x.Look is null ? 9 : 12), m, on);
                    from += x.Look is null ? 24 : 32;
                }
                if (x.Mood > 0)
                {
                    Toggle(a, until - 42, m, x.On, on);
                    until -= 50;
                }
                if (x.End.Length > 0 && x.Mood < 0)
                {
                    // The one that can't be, on a dark plate of its own.
                    var wide = ChipArt.Measure(x.End) + 14;
                    a.Plate(DialArt.Lean(until - wide + 3, until + 3, m - 10, m + 10, 3, 2.5f), new(t.Dark, t.Dark, Wrong, 1.2f));
                    a.Text(x.End, until - wide / 2 + 4, m, Wrong, align: SKTextAlign.Center, shade: t.Shade);
                    until -= wide + 8;
                }
                else if (x.End.Length > 0)
                {
                    a.Text(x.End, until, m, on ? t.Ink : x.Ink ?? t.Best, align: SKTextAlign.Right, shade: under);
                    until -= ChipArt.Measure(x.End) + 10;
                }
                if (x.Share is { } share)
                {
                    Meter(a, R(m, 90), R(m, 42), m - 2, 4, share, on ? t.Ink : t.Edge);
                    until = MathF.Min(until, R(m, 98));
                }
                if (on && s.Turning && x.Numbers.Count > 0) until -= 52;
                var two = x.Note.Length > 0 && bottom - top > 27;
                var big = !x.Small && bottom - top >= 24 && ChipArt.Measure(x.Value, 16) <= until - from;
                a.Text(ChipArt.Fit(x.Value, until - from, big ? 16 : 12), from, m - (two ? 7 : 0), x.Dark && !on ? t.Faint : on ? t.Ink : t.Value, big ? 16 : 12, shade: under);
                if (on && s.Turning && x.Numbers.Count > 0)
                {
                    // The number being turned, on its own dark ground at the end.
                    var (x0, x1) = (R(m, 58), R(m, 10));
                    a.Plate(DialArt.Lean(x0, x1, top + 6, bottom - 6, 0, 2.5f), new(t.Dark, t.Dark, t.Edge, 1));
                    a.Text(x.Numbers[0].ToString(CultureInfo.InvariantCulture), (x0 + x1) / 2, m, t.Best, 16, SKTextAlign.Center);
                    a.Glyph(ArrowTail, x0 + 3, m - 3, t.Best);
                    a.Glyph(Arrowhead, x1 - 7, m - 3, t.Best);
                }
                if (two) a.Text(ChipArt.Fit(x.Note, until - from), from + 1, m + 9, on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.15f) : PksmPaint.Mix(t.Label, t.Value, 0.35f));
                break;
            }

            case EditKind.Tile:
            {
                Plate(x.On && x.Badge is null ? DialPlate.Cold : x.Dark ? Deep : DialPlate.Rest);
                var low = x.Value.Length > 0;
                var y = low ? (top + bottom - 13) / 2 : m;
                if (x.Look is { } look)
                {
                    using var night = x.Dark ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(PksmPaint.Mix(t.Dark, t.Line, 0.35f), SKBlendMode.SrcIn) } : null;
                    TileMon(a, look, (L(y) + R(y)) / 2, y, night);
                }
                else Ending(a, x, (L(y) + R(y)) / 2, y, on);
                if (low) a.Text(ChipArt.Fit(x.Value, k1 - k0 - 6), (L(bottom - 8) + R(bottom - 8)) / 2, bottom - 8, on ? t.Ink : x.Dark ? t.Faint : t.Value, align: SKTextAlign.Center, shade: on ? Under : null);
                if (x.End.Length > 0) a.Text(x.End, R(top + 9, 5), top + 9, on ? t.Ink : t.Best, align: SKTextAlign.Right, shade: under);
                break;
            }

            case EditKind.Field:
            {
                Plate(x.On ? DialPlate.Cold with { Line = t.Rim } : x.Dark ? Deep : DialPlate.Rest);
                var small = bottom - top < 40;
                var noted = x.Note.Length > 0;
                var (ly, vy) = small ? (m - 8, m + 8) : (top + 12, noted ? m + 1 : bottom - top > 56 ? m + 7 : bottom - 14);
                if (noted) a.Text(ChipArt.Fit(x.Note, k1 - k0 - 18), L(bottom - 12, 12), bottom - 12, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.35f));
                a.Text(x.Label, L(ly, 12), ly, x.On && !on ? t.ColdInk : label);
                var end = Ending(a, x, R(m, 20), m, on) ? 34 : 8;
                Big(x.Value.Length == 0 ? "-" : x.Value, L(vy, 12), vy, R(vy, end) - L(vy, 12), small ? 12 : 16, ink);
                break;
            }

            case EditKind.Level:
            {
                Plate(DialPlate.Rest);
                a.Text(x.Label, L(m, 14), m, label);
                a.Text(x.Value, L(m, 52), m, on ? t.Ink : t.Rim, 36, shade: under);
                var (x0, x1) = (L(m, 52) + ChipArt.Measure("100", 36) + 6, R(m, 13));
                a.Text(x.Note, x0, m - 8, ink);
                a.Text(x.End, x1, m - 8, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.5f), align: SKTextAlign.Right);
                Meter(a, x0, x1, m + 5, 6, x.Numbers[0] / 100f, on ? t.Ink : t.Edge);
                break;
            }

            case EditKind.Nature:
            {
                Plate(DialPlate.Rest);
                a.Text(x.Label, L(top + 12, 14), top + 12, label);
                const float wide = 28, pitch = 31;
                var from = R(m, 20) - pitch * 5;
                Big(x.Value, L(m + 9, 14), m + 9, from - 16 - L(m + 9, 14), 28, on ? t.Ink : t.Rim);
                for (var i = 0; i < x.Numbers.Count; i++)
                {
                    var up = x.Numbers[i];
                    var cx = from + i * pitch;
                    a.Plate(DialArt.Lean(cx, cx + wide - 2, m - 14, m + 15, 2, 2.5f), up > 0 ? Good : up < 0 ? Bad : Deep);
                    var c = up == 0 ? PksmPaint.Mix(t.Label, t.Value, 0.35f) : MoodInk(up);
                    a.Text(Caps[i + 1], cx + wide / 2, m - 6, c, align: SKTextAlign.Center);
                    a.Text(up > 0 ? "+10" : up < 0 ? "-10" : "0", cx + wide / 2, m + 7, c, align: SKTextAlign.Center);
                }
                if (on)
                {
                    a.Glyph(ArrowTail, from - 11, m - 3, t.Ink);
                    a.Glyph(Arrowhead, from + pitch * 5 + 4, m - 3, t.Ink);
                }
                break;
            }

            case EditKind.Stat:
            {
                // Numbers: which stat, its IV, the most, its EV, the most, the stat, and what its nature does to it.
                var stat = x.Numbers[0];
                var held = s.Cursor == $"iv{stat}" ? 0 : s.Cursor == $"ev{stat}" ? 1 : -1;
                on = held >= 0;
                under = on ? Under : t.Shade;
                Plate(DialPlate.Rest);
                a.Plate(DialArt.Lean(L(m, 9), L(m, 15), top + 7, bottom - 7, 0, 1.5f), DialPlate.Flat(StatInks[stat]));
                a.Text(x.Label, L(m, 25), m, on ? t.Ink : t.Value, 16, shade: under);
                if (x.Numbers[6] != 0) a.Glyph(x.Numbers[6] > 0 ? DialArt.Up : DialArt.Down, L(m, 27) + ChipArt.Measure(x.Label, 16), m - 1, x.Numbers[6] > 0 ? Pksm.Legal : Pksm.Illegal);
                for (var i = 0; i < 2; i++)
                {
                    var (k, w) = i == 0 ? (NumberLeft, 40f) : (NumberMid, 76f);
                    var (x0, x1) = (K(at, k) + Dial.E(m) + 5, K(at, k) + Dial.E(m) + 5 + w);
                    var (v, most) = (x.Numbers[1 + i * 2], x.Numbers[2 + i * 2]);
                    if (at.Touch && held != i && v >= 0) a.Plate(DialArt.Lean(x0 - 6, x1 + 6, top + 3, bottom - 3, 0, 2.5f), DialPlate.Cold);
                    if (held == i) a.Plate(DialArt.Lean(x0 - 6, x1 + 6, top + 3, bottom - 3, 0, 2.5f), new(t.Dark, t.Dark, s.Turning ? t.Edge : t.Rim, 1));
                    var c = held == i ? s.Turning ? t.Best : t.Light ? t.Ink : SKColors.White : v == 0 ? t.Faint : on ? t.Ink : t.Value;
                    a.Text(v < 0 ? "?" : v.ToString(CultureInfo.InvariantCulture), (x0 + x1) / 2, m - 4, c, v > 9999 ? 16 : 20, SKTextAlign.Center, held == i ? null : under);
                    Meter(a, x0, x1, m + 8, 4, Math.Max(0, v) / (float)Math.Max(1, most), StatInks[stat]);
                    if (held == i && s.Turning)
                    {
                        a.Glyph(ArrowTail, x0 - 2, m - 7, t.Best);
                        a.Glyph(Arrowhead, x1 - 2, m - 7, t.Best);
                    }
                }
                a.Text(x.Numbers[5] < 0 ? "?" : x.Numbers[5].ToString(CultureInfo.InvariantCulture), R(m, 11), m, on ? t.Ink : t.Best, 24, SKTextAlign.Right, under);
                break;
            }

            case EditKind.Number:
                break; // its row drew it

            case EditKind.Totals:
            {
                Plate(Deep);
                var words = x.Label.Split('|');
                var (from, till) = at.Touch ? (8, 10) : (11, 13);
                for (var i = 0; i < words.Length; i++)
                {
                    var share = (k1 - k0 - 16) * i / words.Length + 14;
                    a.Text(words[i], L(top + from, share), top + from, t.Label);
                    a.Text(x.Numbers[i] < 0 ? "?" : x.Numbers[i].ToString("N0", CultureInfo.InvariantCulture), L(bottom - till, share), bottom - till, t.Rim, x.Numbers[i] > 99999 ? 16 : 20);
                }
                break;
            }

            case EditKind.Move:
            {
                var c = x.Type >= 0 ? InfoKit.TypeColor(x.Type).ToSKColor() : t.Line;
                Plate(x.Type < 0 ? Deep : Tinted(c));
                if (x.Value.Length == 0)
                {
                    a.Text(x.Note.Length > 0 ? x.Note : "Empty", L(m, 12), m, on ? t.Ink : t.Faint, 16, shade: on ? Under : null);
                    break;
                }
                var white = on || !t.Light ? on ? t.Ink : SKColors.White : t.Ink;
                var shade = on ? Under : t.Shade;
                var numbers = R(m, 150);
                var y = m - 9;
                var size = 20f;
                var room = numbers + 6 - L(y, 12) - (x.Wrong ? 14 : 0);
                while (size > 12 && ChipArt.Measure(x.Value, size) > room) size -= 4;
                var name = ChipArt.Fit(x.Value, room, size);
                a.Text(name, L(y, 12), y, white, size, shade: shade);
                if (x.Wrong) a.Glyph(DialArt.Cross, L(y, 18) + ChipArt.Measure(name, size), y - 2, Wrong);
                if (x.Type >= 0) a.TypeTag(x.Type, L(m + 11, 12), m + 5);
                var soft = PksmPaint.Mix(white, on ? t.GlossBottom : t.Panel, 0.18f);
                string[] shown =
                [
                    x.Facts is { Power: > 1 } f ? $"{f.Power}" : "-", x.Facts is { Accuracy: > 0 and <= 100 } g ? $"{g.Accuracy}%" : "-", $"{x.Numbers[0]}",
                ];
                for (var i = 0; i < 3; i++)
                {
                    var cx = numbers + 24 + i * 48;
                    a.Text(i switch { 0 => "Power", 1 => "Hits", _ => "PP" }, cx, m - 15, soft, align: SKTextAlign.Center, shade: shade);
                    a.Text(shown[i], cx, m + 4, white, 20, SKTextAlign.Center, shade);
                }
                for (var i = 0; i < 3; i++)
                    a.Rect(numbers + 105 + i * 10, m + 18, numbers + 113 + i * 10, m + 20, i < x.Numbers[1] ? white : PksmPaint.Mix(t.Dark, on ? t.GlossBottom : c, 0.25f));
                break;
            }

            case EditKind.Small:
            {
                Plate(x.Type >= 0 ? Tinted(InfoKit.TypeColor(x.Type).ToSKColor()) : Deep);
                var bare = x.Value.Length == 0;
                var color = on ? t.Ink : bare ? t.Faint : x.Type >= 0 && !t.Light ? SKColors.White : t.Value;
                var lines = Wrap(bare ? "Empty" : x.Value, k1 - k0 - 10).Take(2).ToList();
                for (var i = 0; i < lines.Count; i++)
                {
                    var y = m + (i - (lines.Count - 1) / 2f) * 14;
                    a.Text(lines[i], (L(y) + R(y)) / 2, y, color, align: SKTextAlign.Center, shade: on ? Under : null);
                }
                break;
            }

            case EditKind.Step:
                Plate(DialPlate.Rest);
                Icon(a, x.Icon ?? "", L(m, 27), m, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f), 1.6667f);
                a.Text(x.Label, L(m - 20, 52), m - 20, label);
                Big(x.Value.Length == 0 ? "-" : x.Value, L(m + 2, 52), m + 2, R(m + 2, x.End.Length > 0 ? 66 : 12) - L(m + 2, 52), 20, on ? t.Ink : t.Value);
                a.Text(x.Note, L(m + 21, 52), m + 21, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.35f));
                if (x.End.Length > 0) a.Text(x.End, R(m + 2, 12), m + 2, on ? t.Ink : t.Value, 20, SKTextAlign.Right, under);
                break;

            case EditKind.Game:
            {
                Plate(DialPlate.Rest);
                var after = 12f;
                if (DialPictures.Icon(x.Picture, Redraw) is not { } art) _lacks = true;
                else
                {
                    var side = MathF.Min(32, bottom - top - 8);
                    a.Canvas.DrawImage(art, SKRect.Create(ChipArt.Round(L(m, 11)), ChipArt.Round(m - side / 2), side, side), ChipArt.Soft);
                    after = side + 19;
                }
                a.Text(x.Label, L(m - 10, after), m - 10, label);
                Big(x.Value.Length == 0 ? "-" : x.Value, L(m + 8, after), m + 8, R(m + 8, 8) - L(m + 8, after), 20, ink);
                break;
            }

            case EditKind.Switch:
                Plate(x.Dark ? Deep : DialPlate.Rest);
                a.Text(x.Label, L(top + 13, 12), top + 13, label);
                Toggle(a, L(bottom - 17, 14), bottom - 17, x.On, on);
                break;

            case EditKind.Type:
            {
                var c = InfoKit.TypeColor(x.Type).ToSKColor();
                Plate(new(PksmPaint.Mix(c, t.Dark, x.On ? 0 : 0.2f), PksmPaint.Mix(c, t.Dark, x.On ? 0.2f : 0.5f), x.On ? t.Rim : PksmPaint.Mix(c, SKColors.White, 0.2f), x.On ? 1.5f : 1));
                a.Text(x.Value, (L(m) + R(m)) / 2, m, on ? t.Ink : SKColors.White, align: SKTextAlign.Center, shade: on ? Under : PksmPaint.Mix(c, SKColors.Black, 0.6f));
                break;
            }

            case EditKind.Trained:
            {
                Plate(x.On ? Good : Deep);
                var c = on ? t.Ink : x.On ? MoodInk(1) : t.Value;
                a.Text(x.Label, (L(m - 10) + R(m - 10)) / 2, m - 10, on ? t.Ink : x.On ? c : t.Label, align: SKTextAlign.Center);
                a.Text(x.Value, (L(m + 9) + R(m + 9)) / 2, m + 9, c, align: SKTextAlign.Center);
                break;
            }

            case EditKind.Ribbon:
            {
                Plate(x.On ? DialPlate.Rest : Deep);
                if (SmallPicture(x.Picture) is { } art)
                {
                    var from = art.Drawn;
                    var step = MathF.Max(1, MathF.Floor(100f / Math.Max(from.Width, from.Height)));
                    // One not earned is there in the dark, less so when it can have it.
                    using var night = x.On ? null : new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(t.Dark.WithAlpha((byte)(x.Mood > 0 ? 90 : 190)), SKBlendMode.SrcATop) };
                    a.Picture(art.Image, from, (L(m) + R(m)) / 2, m, step, standing: false, night);
                }
                else a.Glyph(DialArt.Star, (L(m) + R(m)) / 2 - 4, m - 4, x.On ? t.Value : t.Faint);
                if (x.Value.Length > 0) a.Text(x.Value, R(bottom - 9, 5), bottom - 9, t.Rim, align: SKTextAlign.Right, shade: t.Shade);
                break;
            }

            case EditKind.Form or EditKind.Colours:
            {
                var gold = x.Kind == EditKind.Colours && x.Look?.Shiny == true;
                Plate(x.On ? DialPlate.Cold with { Line = gold ? Pksm.ShinyGold : t.Rim } : x.Kind == EditKind.Form ? DialPlate.Rest : Deep);
                if (x.Look is { } look) Portrait(a, look, (L(m - 7) + R(m - 7)) / 2, (top + bottom - 15) / 2 + 1, k1 - k0 - 10, bottom - top - 23, x.Dark);
                var y = bottom - 11;
                a.Text(ChipArt.Fit(x.Value, k1 - k0 - 10), (L(y) + R(y)) / 2, y, on ? t.Ink : gold ? Pksm.ShinyGold : x.Dark ? t.Faint : t.Value, align: SKTextAlign.Center, shade: on ? Under : t.Shade);
                break;
            }

            case EditKind.Trainer:
                a.Plate(Dial.Arc(k0, k1, top, bottom, 4, 4, 4, 4), x.On ? DialPlate.Rest with { Line = t.Edge } : DialPlate.Rest);
                a.Text(x.Label, L(top + 14, 14), top + 14, t.Label);
                if (x.On) a.Text(x.End, R(top + 14, 12), top + 14, t.Best, align: SKTextAlign.Right);
                break;

            case EditKind.Bare:
            {
                if (on) Plate(DialPlate.Gloss);
                if (x.Label.Length == 0)
                {
                    // Its name, as large as it goes; or a picture alone.
                    if (x.Value.Length > 0) Big(x.Value, L(m, 10), m, k1 - k0 - 16, 28, on ? t.Ink : t.Rim);
                    else Ending(a, x, (L(m) + R(m)) / 2, m, on);
                    break;
                }
                var heart = x.Numbers.Count > 0;
                a.Text(x.Label, L(m - 8, 10), m - 8, label);
                a.Text(ChipArt.Fit(x.Value, k1 - k0 - 14 - (heart ? 18 : 0)), L(m + 7, 10 + (heart ? 17 : 0)), m + 7, x.Value.Length == 0 ? t.Faint : on ? t.Ink : t.Value);
                if (heart)
                {
                    Icon(a, "art_friendship", L(m + 7, 17), m + 7, on ? t.Ink : Pksm.Signal(new(255, 128, 150), new(0xC8, 0x30, 0x58)), 1);
                    Meter(a, L(m + 7, 30) + ChipArt.Measure("255"), R(m + 7, 6), m + 6, 3, x.Numbers[0] / 255f, on ? t.Ink : Pksm.Signal(new(255, 128, 150), new(0xC8, 0x30, 0x58)));
                }
                break;
            }

            case EditKind.Memory:
            {
                Plate(Deep);
                Icon(a, "art_showdown", L(m, 18), m, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f), 1.3333f);
                var lines = Wrap(x.Value, k1 - k0 - 48).Take(2).ToList();
                for (var i = 0; i < lines.Count; i++)
                {
                    var y = m + (i - (lines.Count - 1) / 2f) * 14;
                    a.Text(lines[i], L(y, 38), y, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f));
                }
                break;
            }

            case EditKind.Bar:
            {
                Plate(Deep);
                var (from, to) = (top + 7, bottom - 37);
                var v = x.Numbers[0] / 255f;
                var c = x.Ink ?? t.Edge;
                a.Plate(Dial.Arc(k0 + 9, k1 - 9, from, to, 2, 2, 2, 2), DialPlate.Flat(PksmPaint.Mix(t.Dark, t.Panel, 0.5f)));
                if (v > 0.02f) a.Plate(Dial.Arc(k0 + 9, k1 - 9, to - (to - from) * v, to, 2, 2, 2, 2), new(PksmPaint.Mix(c, SKColors.White, 0.2f), PksmPaint.Mix(c, SKColors.Black, 0.25f), null, 0));
                a.Text(x.Value, (L(bottom - 25) + R(bottom - 25)) / 2, bottom - 25, on ? s.Turning ? t.Best : t.Ink : t.Rim, align: SKTextAlign.Center, shade: under);
                a.Text(x.Label, (L(bottom - 10) + R(bottom - 10)) / 2, bottom - 10, label, align: SKTextAlign.Center);
                if (on && s.Turning)
                {
                    a.Glyph(ArrowTail, L(bottom - 25, 4), bottom - 28, t.Best);
                    a.Glyph(Arrowhead, R(bottom - 25, 8), bottom - 28, t.Best);
                }
                break;
            }

            case EditKind.Mark:
            {
                Plate(x.Mood != 0 ? DialPlate.Rest : Deep);
                var rows = MarkOf(x.Label);
                a.Glyph(rows, (L(m) + R(m)) / 2 - rows[0].Length / 2f, m - rows.Length / 2f, x.Mood switch
                {
                    1 => Pksm.Signal(new(110, 176, 255), new(0x1E, 0x5A, 0xAA)),
                    2 => Pksm.Signal(new(255, 128, 124), new(0xB0, 0x2E, 0x3C)),
                    _ => on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.4f) : t.Faint,
                });
                break;
            }

            case EditKind.Fact:
            {
                Plate(DialPlate.Rest);
                var beside = 12f;
                if (x.Icon is { } icon && k1 - k0 > 120)
                {
                    Icon(a, icon, L(m, 18), m, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f), 1.6667f);
                    beside = 38;
                }
                a.Text(ChipArt.Fit(x.Label, k1 - k0 - beside - 6), L(m - 9, beside), m - 9, label);
                if (x.Mood != 0) Toggle(a, L(m + 9, beside), m + 9, x.On, on);
                else a.Text(ChipArt.Fit(x.Value, k1 - k0 - beside - 6), L(m + 8, beside), m + 8, ink);
                break;
            }

            case EditKind.Egg:
            {
                Plate(Deep);
                var mid = (k0 + k1) / 2;
                EggSprite.Draw(a.Canvas, SKRect.Create(ChipArt.Round(mid + Dial.E(top + 80)) - 45, top + 22, 90, 105));
                if (x.Value.Length > 0)
                {
                    a.Text(x.Value, mid + Dial.E(top + 160), top + 160, on ? t.Ink : t.Rim, 48, SKTextAlign.Center, under);
                    Meter(a, mid - 43 + Dial.E(top + 232), mid + 43 + Dial.E(top + 232), top + 230, 5, x.Numbers[0] / (float)Math.Max(1, x.Numbers[1]), Pksm.Legal);
                }
                var y = x.Value.Length > 0 ? top + 192 : top + 156;
                foreach (var line in x.Note.Split('\n').SelectMany(l => Wrap(l, k1 - k0 - 16)))
                {
                    a.Text(line, mid + Dial.E(y), y, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.5f), align: SKTextAlign.Center);
                    y += 17;
                }
                break;
            }
        }
    }

    /// <summary>For the fingers: what can be touched is on a lighter plate with a bright rim, what only stands there on a dark one without.</summary>
    private static DialPlate Touchable(EditCell x, DialPlate look)
    {
        if (look != DialPlate.Rest && look != Deep) return look;
        if (x.Still) return DialPlate.Flat(DialTone.Current.Dark);
        // Not earned, not seen, not here: dark all the same.
        return x.Dark || (look == Deep && x.Kind is EditKind.Ribbon or EditKind.Trained) ? Deep : DialPlate.Cold;
    }

    /// <summary>Where a stat's two numbers stand, on the cells' own measure.</summary>
    public const float NumberLeft = 234, NumberMid = 290;

    private static DialPlate Tinted(SKColor c)
    {
        var t = DialTone.Current;
        return new(PksmPaint.Mix(c, t.Light ? SKColors.White : t.Dark, t.Light ? 0.55f : 0.42f), PksmPaint.Mix(c, t.Light ? SKColors.White : t.Dark, 0.72f), c, 1);
    }

    /// <summary>The picture at a field's end: an item, an icon or a Pokémon. False when it has none.</summary>
    private bool Ending(ChipArt a, EditCell x, float cx, float y, bool on)
    {
        if (x.Item is { } item)
        {
            if (ChipItems.Of(item, Redraw) is not { } art) { _lacks = true; return false; }
            a.Picture(art.Image, art.Drawn, cx, y, Math.Max(art.Drawn.Width, art.Drawn.Height) > 36 ? 2 : 3, standing: false);
            return true;
        }
        if (x.Look is { } look)
        {
            Mon(a, new SlotSummary(0, 0, look.Species, null, look.Shiny, true, look.Form, Traits: look.Traits), cx, y, 3, false);
            return true;
        }
        if (x.Badge is { } badge)
        {
            BadgeArt.Draw(a.Canvas, badge, SKRect.Create(cx - 16, y - 16, 32, 32), x.On, on ? DialTone.Current.Edge : DialTone.Current.Faint.WithAlpha(150));
            return true;
        }
        if (x.Icon is not { } icon) return false;
        if (icon == "star") a.Glyph(DialArt.Star, cx - 4, y - 4, Pksm.ShinyGold);
        else Icon(a, icon, cx, y, x.Ink ?? (on ? DialTone.Current.Ink : DialTone.Current.Value), 1);
        return true;
    }

    /// <summary>Its front, in the middle of a place of its own on a page for the fingers: larger than on a card.</summary>
    internal void Front(TouchArt a, SpriteLook look, float cx, float cy, float wide, float tall) => On(a, () =>
    {
        if (!sprites.TryGetShowdownFront(look, Redraw, out var sprite)) { _lacks = true; return; }
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) { _lacks = true; sprites.Warm(look, Redraw); return; }
        var (from, u) = (ChipArt.Bounds(sprite), a.P.Unit);
        var most = MathF.Min(wide / from.Width, tall / from.Height) * u;
        var step = MathF.Min(most >= 1 ? MathF.Floor(most) : most, MathF.Round(8 * u / 3));
        a.A.Picture(SpriteImages.Of(sprite), from, cx, cy, step * 3 / u, standing: false);
    });

    /// <summary>A Pokémon standing whole in a room, at a whole number of screen pixels to its own.</summary>
    private void Portrait(ChipArt a, SpriteLook look, float cx, float y, float wide, float tall, bool dim)
    {
        if (!sprites.TryGetShowdownFront(look, Redraw, out var sprite)) { _lacks = true; return; }
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) { _lacks = true; sprites.Warm(look, Redraw); return; }
        var from = ChipArt.Bounds(sprite);
        var most = MathF.Min(wide / from.Width, tall / from.Height) * 3;
        var step = most >= 1 ? MathF.Min(4, MathF.Floor(most)) : most;
        using var night = dim ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(DialTone.Current.Panel.WithAlpha(150), SKBlendMode.SrcATop) } : null;
        a.Picture(SpriteImages.Of(sprite), from, cx, y, step, standing: false, night);
    }

    internal static void Meter(ChipArt a, float left, float right, float y, float tall, float share, SKColor color)
    {
        var t = DialTone.Current;
        a.Rect(left, y, right, y + tall, t.Light ? PksmPaint.Mix(t.Line, t.Panel, 0.5f) : PksmPaint.Mix(t.Dark, SKColors.Black, 0.25f));
        share = Math.Clamp(share, 0, 1);
        if (share > 0) a.Rect(left, y, MathF.Max(left + 1, left + (right - left) * share), y + tall, color);
    }

    internal static void Toggle(ChipArt a, float x, float y, bool lit, bool chosen)
    {
        var t = DialTone.Current;
        a.Plate(DialArt.Lean(x, x + 38, y - 7, y + 7, 5), lit ? Good : Deep);
        a.Text(lit ? "On" : "Off", x + 21.5f, y, lit ? MoodInk(1) : chosen ? t.Value : PksmPaint.Mix(t.Label, t.Value, 0.35f), align: SKTextAlign.Center);
    }

    internal static string[] MarkOf(string name) => Marks.FirstOrDefault(m => name.Contains(m.Name, StringComparison.OrdinalIgnoreCase)).Rows ?? Marks[0].Rows;

    private static readonly (string Name, string[] Rows)[] Marks =
    [
        ("Circle", ["..###..", ".#####.", "#######", "#######", "#######", ".#####.", "..###.."]),
        ("Triangle", ["...#...", "...#...", "..###..", "..###..", ".#####.", ".#####.", "#######"]),
        ("Square", ["#######", "#######", "#######", "#######", "#######", "#######", "#######"]),
        ("Heart", [".##.##.", "#######", "#######", "#######", ".#####.", "..###..", "...#..."]),
        ("Star", ["...#...", "...#...", "#######", ".#####.", "..###..", ".##.##.", "##...##"]),
        ("Diamond", ["...#...", "..###..", ".#####.", "#######", ".#####.", "..###..", "...#..."]),
    ];

    private static readonly Dictionary<string, (SKImage Image, SKRectI Drawn)?> SmallPictures = new(StringComparer.Ordinal);

    internal static (SKImage Image, SKRectI Drawn)? SmallPicture(string? path)
    {
        if (path is null) return null;
        if (SmallPictures.TryGetValue(path, out var known)) return known;
        using var bitmap = SKBitmap.Decode(path);
        return SmallPictures[path] = bitmap is null ? null : (SKImage.FromBitmap(bitmap), ChipArt.Bounds(bitmap));
    }
}
