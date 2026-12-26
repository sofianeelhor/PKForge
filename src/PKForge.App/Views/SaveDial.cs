using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>A member of the party on the disc: who, its level, and how much of its HP is left (0 to 1).</summary>
internal sealed record DialMember(SlotSummary Slot, int Level, float Health);

/// <summary>A box's picture: its wallpaper and the wallpaper's average colour.</summary>
internal sealed record DialWall(SKImage Art, SKColor Average);

/// <summary>Everything the save page shows.</summary>
internal sealed record SaveScene
{
    public required int Box { get; init; }
    public required string Title { get; init; }
    public required IReadOnlyList<SlotSummary> Slots { get; init; }
    public DialWall? Wall { get; init; }
    public DialWall? Before { get; init; }
    public DialWall? After { get; init; }
    public required IReadOnlyList<DialMember?> Team { get; init; }
    /// <summary>The game whose picture is worked into the disc.</summary>
    public string? Game { get; init; }

    /// <summary>The cursor stands on the disc instead of in the box.</summary>
    public bool OnTeam { get; init; }
    public required int Cursor { get; init; }
    public bool Marking { get; init; }
    /// <summary>The selection mode itself is open: the arrow marks instead of taking.</summary>
    public bool Selecting { get; init; }
    public required IReadOnlySet<int> Marked { get; init; }
    public required IReadOnlySet<int> TeamMarked { get; init; }
    public required IReadOnlyList<SlotSummary> Held { get; init; }
    /// <summary>Where what is held came from, on this page (box slots, then party places).</summary>
    public required IReadOnlySet<int> Lifted { get; init; }
    public required IReadOnlySet<int> TeamLifted { get; init; }
    /// <summary>The slots a held group will fill.</summary>
    public required IReadOnlyList<int> Landing { get; init; }
    /// <summary>Who makes room for what is held, and where each one goes.</summary>
    public IReadOnlyList<DialTrade> Trades { get; init; } = [];
    public required IReadOnlySet<int> Locked { get; init; }
    public bool Bdsp { get; init; }

    public MonSummary? Shown { get; init; }
    /// <summary>The same before its verdict, which the head does not show: one object for as long as the Pokémon is the same.</summary>
    public MonSummary? Built { get; init; }
    public bool Pending { get; init; }
    public string? Exp { get; init; }
    public int Tab { get; init; }
    public bool HasCry { get; init; }
    /// <summary>Which of Legalize, Make mine and Edit may be used.</summary>
    public bool CanLegalize { get; init; }
    public bool CanEdit { get; init; }

    public required IReadOnlyList<(string Key, string Text)> Keys { get; init; }
    public required string Trainer { get; init; }
    public string? Time { get; init; }

    /// <summary>The panel's menu, while it is open.</summary>
    public DialMenu? Menu { get; init; }
    /// <summary>The save's or the tools' face, when the disc is turned to it.</summary>
    public DialFan? Fan { get; init; }
    public int Boxes { get; init; }
    /// <summary>How the wallpapers are shown. Read once a scene: asking the settings at every picture costs.</summary>
    public StoragePaint.WallpaperStyle Style { get; init; } = BoxBackground.Style;
}

/// <summary>A Pokémon that makes room: who, its name, and the place it goes to.</summary>
/// <param name="Slot">Its slot in the open box, or -1 when it leaves for elsewhere.</param>
internal sealed record DialTrade(SlotSummary Who, string Name, string To, int Slot);

/// <summary>What a touch lands on.</summary>
internal readonly record struct DialHit(string Kind, int Index);

/// <summary>
/// The save page: the party on a disc at the left that every edge of the page is bent around, the
/// open box between it and the Pokémon's file. The cursor is an arrow that turns; marking brings
/// the lights down on everything that is not marked.
/// </summary>
internal sealed partial class SaveDial(ISpriteService sprites, Action redraw)
{
    private ChipLayer _page = new() { Opaque = true };
    private readonly ChipLayer _disc = new(), _head = new(), _sheet = new(), _keys = new();
    private readonly List<(SKRect Where, DialHit Hit)> _pageHits = [], _headHits = [], _sheetHits = [], _keyHits = [];
    private volatile bool _arrived;
    private Dial? _at;

    private void Redraw() { _arrived = true; redraw(); }

    // ── The parts kept as pictures ─────────────────────────────────────────

    // Those painted while one of their pictures was still loading: they alone are painted again when one arrives.
    private readonly HashSet<ChipLayer> _lacking = [];
    private bool _keeping, _lacks;

    private void Keep(ChipLayer layer, SKCanvas c, SKImageInfo info, ChipPage page, SKRectI area, object key, Action<ChipArt> paint, SKPaint? ink = null) =>
        layer.Draw(c, info, page, area, key, a =>
        {
            (_keeping, _lacks) = (true, false);
            paint(a);
            _keeping = false;
            if (_lacks) _lacking.Add(layer); else _lacking.Remove(layer);
        }, ink);

    private void Arrived()
    {
        if (!_arrived) return;
        _arrived = false;
        foreach (var layer in _lacking) layer.Drop();
        _lacking.Clear();
    }

    // ── Touch and the portal ───────────────────────────────────────────────

    public DialHit? HitAt(SKPoint device, SaveScene scene) => Touched(device, scene)?.Hit;

    private (SKRect Where, DialHit Hit)? Touched(SKPoint device, SaveScene scene)
    {
        if (_at is not { } at) return null;
        var p = at.Page.ToArt(device);
        if (scene.Fan is not null) return Among(p, _keyHits, _fanHits, _hubHits);
        if (Among(p, _keyHits, _sheetHits, _headHits, _pageHits, _hubHits) is { } found) return found;
        if (p.Y < at.Foot)
        {
            if (at.SlotAt(p, scene.Slots.Count) is >= 0 and var slot) return (default, new("slot", slot));
            if (Dial.PlaceAt(p) is >= 0 and var place) return (default, new("team", place));
            if (p.X >= at.X(p.Y)) return (default, new("panel", 0));
        }
        return null;
    }

    /// <summary>The part of the page a slide of the finger is about: the open box and its bar, or the file. Null elsewhere.</summary>
    public string? Slides(SKPoint device)
    {
        if (_at is not { } at) return null;
        var p = at.Page.ToArt(device);
        if (p.Y >= at.Foot) return null;
        if (p.X >= at.X(p.Y)) return "panel";
        return p.X >= at.BoxLeft + Dial.E(p.Y) && p.Y <= Dial.BoxBottom ? "box" : null;
    }

    private static (SKRect Where, DialHit Hit)? Among(SKPoint p, params ReadOnlySpan<List<(SKRect Where, DialHit Hit)>> lists)
    {
        foreach (var list in lists)
            for (var i = list.Count - 1; i >= 0; i--)
                if (list[i].Where.Contains(p)) return list[i];
        return null;
    }

    /// <summary>The box's slots for the transfer portal, in screen pixels.</summary>
    public PortalGrid? Portal(int capacity)
    {
        if (TouchMode.On) return _touchOn is { } page ? TouchPortal(page, capacity) : null;
        if (_at is not { } at) return null;
        var u = at.Page.Unit;
        return new PortalGrid(
            new SKRect((at.BoxLeft + Dial.E(Dial.BoxBottom)) * u, (Dial.BoxTop + at.Page.Spare) * u, at.BoxRight * u, (Dial.BoxBottom + at.Page.Spare) * u),
            Step / 3f * u,
            slot =>
            {
                var p = at.Slot(slot, capacity);
                return new((p.X - 20 * Step / 3f) * u, (p.Y - 15 * Step / 3f + at.Page.Spare) * u);
            });
    }

    // ── The page ───────────────────────────────────────────────────────────

    /// <summary>Screen pixels to one pixel of a Pokémon's box icon.</summary>
    private const float Step = 5;

    private long _nightAt, _movedAt, _heldAt;
    private float _night;
    private (bool Team, int Cursor, int Box) _was = (false, -1, -1);
    private SKPoint _from, _to;
    private bool _held;

    /// <param name="cry">Seconds since the cry began, or null at rest.</param>
    /// <param name="finger">Where a finger presses, on the screen: what is under it lights.</param>
    public void Paint(SKCanvas c, SKImageInfo info, SaveScene s, float? cry, SKPoint? finger = null)
    {
        var began = Now;
        PaintSave(c, info, s, cry, finger);
        Begun(began);
    }

    private void PaintSave(SKCanvas c, SKImageInfo info, SaveScene s, float? cry, SKPoint? finger)
    {
        var page = new ChipPage(info);
        var at = _at = new Dial(page);
        Arrived();
        var full = new SKRectI(0, 0, info.Width, info.Height);
        // On the art grid: a layer that began between two art pixels would shift the pixel look.
        int Px(float art) => (int)MathF.Floor(MathF.Floor(art) * page.Unit);
        int Py(float art) => (int)MathF.Ceiling((MathF.Ceiling(art) + page.Spare) * page.Unit);

        var (battery, low) = BankChip.BatteryNow();
        void Keys() => Keep(_keys, c, info, page, new SKRectI(0, Py(at.Foot), info.Width, info.Height),
            (KeysIn(s), s.Trainer, s.Time, battery, low), a => PaintKeys(a, at, s, battery, low));
        Turned(s);
        if (s.Fan is { } fan)
        {
            c.Clear(DialTone.Current.Page);
            var banner = DialPictures.Hero(s.Game, Redraw);
            Keep(_fan, c, info, page, full, fan, a => PaintFan(a, at, fan));
            FanWheel(c, info, page, at, fan, banner);
            HubOver(c, info, page, fan.Face);
            Keys();
            Pressed();
            return;
        }

        BoxPage(_page, c, info, page, at, s);

        Night(s);
        if (!Sliding(c, info, page, at, s)) Icons(c, info, page, at, s);

        var hero = DialPictures.Hero(s.Game, Redraw);
        var teamCursor = s.OnTeam ? s.Cursor : -1;
        Wheel(c, info, page, at, "party", _wheel == "fan1" ? 1 : -1, teamCursor, (Members(s), string.Join(',', s.TeamMarked), string.Join(',', s.TeamLifted), hero),
            a => PaintDisc(a, s, hero), (a, place, pulled) => LitMember(a, s, hero, place, pulled));
        HubOver(c, info, page, 0);

        void Head(ChipArt a, Roar roar)
        {
            if (s.Menu is { Many.Count: > 0 } or { Count: 0 }) PaintMany(a, at, s, s.Menu);
            else PaintHead(a, at, s, roar);
        }
        var left = Px(at.X(at.Foot) - 4);
        var head = new SKRectI(left, 0, info.Width, Py(112));
        if (cry is null) Keep(_head, c, info, page, head, (s.Built ?? s.Shown, s.Exp, s.HasCry, s.CanEdit, s.Menu?.Many), a => Head(a, default));
        else
        {
            c.Save();
            c.ClipRect(head);
            page.Enter(c);
            Head(new ChipArt(c, page), new Roar(cry));
            c.Restore();
        }
        var origin = s.Tab == 3 ? DialPictures.Hero(s.Shown?.Met?.VersionName, Redraw) : null;
        var logo = s.Tab == 3 ? DialPictures.Logo(s.Shown?.Met?.VersionName, Redraw) : null;
        Keep(_sheet, c, info, page, new SKRectI(left, Py(88), info.Width, Py(at.Foot)),
            (s.Shown, s.Pending, s.Tab, s.CanLegalize, s.CanEdit, origin, logo, s.Slots.Count > 0, s.Menu, string.Join('|', s.Trades.Select(x => $"{x.Who.Look}{x.Who.IsEgg}{x.Name}{x.To}"))), a => PaintSheet(a, at, s, origin, logo));

        Keys();
        Pressed();

        c.Save();
        page.Enter(c);
        Cursor(new ChipArt(c, page), at, s);
        c.Restore();

        // Last of all: where things are to be touched is known once they are painted.
        void Pressed()
        {
            if (finger is not { } touch || Touched(touch, s) is not { } pressed || Shape(at, s, pressed.Where, pressed.Hit) is not { } shape) return;
            c.Save();
            page.Enter(c);
            Glow(new ChipArt(c, page), shape);
            c.Restore();
        }
    }

    /// <summary>A box's page without its Pokémon, kept in a layer.</summary>
    private void BoxPage(ChipLayer layer, SKCanvas c, SKImageInfo info, ChipPage page, Dial at, SaveScene s)
    {
        var count = s.Slots.Count(x => x.Species is not null);
        Keep(layer, c, info, page, new SKRectI(0, 0, info.Width, info.Height), (s.Box, s.Title, count, s.Slots.Count, s.Wall, s.Before, s.After, s.Style), a => PaintPage(a, at, s, count));
    }

    // ── What the finger presses ────────────────────────────────────────────

    /// <summary>Lights a plate the moment a finger is on it.</summary>
    private static void Glow(ChipArt a, DialPoint[] shape)
    {
        var t = DialTone.Current;
        var light = (t.Light ? t.GlossTop : SKColors.White).WithAlpha(0x46);
        a.Plate(shape, new(light, light, t.Rim, 1.5f));
    }

    /// <summary>The plate, slot or place a touch is on, as it is drawn; null where nothing answers.</summary>
    private static DialPoint[]? Shape(Dial at, SaveScene s, SKRect r, DialHit hit)
    {
        var (left, right) = (at.BoxLeft, at.BoxRight);
        switch (hit.Kind)
        {
            case "slot":
            {
                var p = at.Slot(hit.Index, s.Slots.Count);
                var (x, half) = (p.X - Dial.E(p.Y), Dial.ColumnsOf(s.Slots.Count) == 6 ? 22.5f : 26);
                return Dial.Arc(x - half, x + half, MathF.Max(Dial.BoxTop + 2, p.Y - 27), MathF.Min(Dial.BoxBottom - 2, p.Y + 27), 4, 4, 4, 4);
            }
            case "team": return Dial.Wedge(hit.Index, s.OnTeam && s.Cursor == hit.Index ? 9 : 0, 3);
            case "key:L": return Dial.Arc(left + 4, left + 37, 10, 36, tl: 5, bl: 5);
            case "key:R": return Dial.Arc(right - 35, right - 1, 10, 36, tr: 5, br: 5);
            case "boxes": return Dial.Arc(left + 38, right - 36, 8, 38);
            case "tab": return DialArt.Lean(r.Left - 2, r.Left + 30, 98, 120, 6, 2.5f);
            case "add": return DialArt.Lean(r.Left + 4, r.Left + 124, 130, 152, 4);
            case "legalize" or "mine" or "edit":
                return [new(r.Left + 1, 303, 3), new(r.Right - 5, 303, 3), new(r.Right - 1, 323, 3), new(r.Left + 1, 323, 3)];
            case "name": return [new(at.X(6, 4), 8, 4), new(r.Right, 8, 4), new(r.Right + 9, 36, 4), new(at.X(36, 4), 36, 4)];
            case "cry": return DialArt.Lean(r.Left + 4, r.Left + 28, 38, 58, 2);
            case "row": return s.Menu is { } menu && hit.Index < menu.Sheet.Rows.Count && menu.Sheet.Rows[hit.Index].Off ? null : DialArt.Bent(at, 6, at.R(635), r.Top + 1, r.Bottom - 1, 4);
            case "half": return DialArt.Lean(r.Left, r.Right - 2, 108, 131, 5);
            case "tile":
            {
                var bend = Dial.E(r.MidY);
                return Dial.Arc(r.Left - bend, r.Right - bend - 3.5f, r.Top, r.Bottom, 4, 4, 4, 4);
            }
            case "group": return Dial.Wedge(hit.Index, s.Fan?.Group == hit.Index ? 9 : 0, 3);
            // The save and the tools wait while the hand or the marks are busy.
            case "face:0" or "face:1" or "face:2":
                return s.Fan is null && (hit.Index == 0 || s.Marking || s.Held.Count > 0) || s.Fan?.Face == hit.Index ? null
                    : [new(-6, r.MidY - 14), new(25, r.MidY - 14, 3), new(25, r.MidY + 14, 3), new(-6, r.MidY + 14)];
            default: return KeyShape(at, r, hit);
        }
    }

    private static DialPoint[]? KeyShape(Dial at, SKRect r, DialHit hit) =>
        hit.Kind.StartsWith("key:", StringComparison.Ordinal) ? DialArt.Lean(r.Left + 1, r.Right - 1, at.Foot + 3, at.Foot + 27, 0) : null;

    // Asked for at every picture, and the same lists for many of them.
    private (IReadOnlyList<DialMember?>? Of, string Text) _members;
    private (IReadOnlyList<(string Key, string Text)>? Of, string Text) _keysIn;

    private string Members(SaveScene s)
    {
        if (!ReferenceEquals(_members.Of, s.Team))
            _members = (s.Team, string.Join('|', s.Team.Select(m => m is null ? "-" : $"{m.Slot.Look}{m.Slot.IsEgg}{m.Level}:{m.Health:0.00}")));
        return _members.Text;
    }

    private string KeysIn(SaveScene s)
    {
        if (!ReferenceEquals(_keysIn.Of, s.Keys)) _keysIn = (s.Keys, string.Join('|', s.Keys.Select(k => k.Key + k.Text)));
        return _keysIn.Text;
    }

    private void PaintPage(ChipArt a, Dial at, SaveScene s, int count)
    {
        Ground(a, at.Page);
        PaintBox(a, at, s, count);
    }

    /// <summary>The page's colour and its grid.</summary>
    internal static void Ground(ChipArt a, ChipPage page)
    {
        var t = DialTone.Current;
        var top = -MathF.Ceiling(page.Spare / 11) * 11 + 4;
        ScreenEdge.Grid(page.Unit, 4, 11, t.Page, t.Grid);
        a.Rect(0, -page.Spare - 1, page.Width + 1, 361 + page.Spare, t.Page);
        for (var x = 4f; x < page.Width; x += 11) a.Rect(x, -page.Spare - 1, x + 1, 361 + page.Spare, t.Grid);
        for (var y = top; y < 360 + page.Spare; y += 11) a.Rect(0, y, page.Width + 1, y + 1, t.Grid);
    }

    /// <summary>A box without its Pokémon, and the bar over it.</summary>
    /// <param name="tag">The game's icon, in the bar's left end: the box is another game's, passing by.</param>
    private void PaintBox(ChipArt a, Dial at, SaveScene s, int count, SKImage? tag = null)
    {
        var t = DialTone.Current;
        var hits = _pageHits;
        hits.Clear();
        // The bar: its ends are the boxes next door, its middle this one's name.
        var (l, r) = (at.BoxLeft, at.BoxRight);
        const float mid = 23;
        var bar = Dial.Arc(l + 3, r, Dial.BarTop, Dial.BarBottom, 6, 6, 6, 6);
        a.Plate(bar, new(t.Page, t.Page, t.Line, 1), shadow: true);
        Neighbour(a, s.Before, Dial.Arc(l + 4, l + 46, 10, 36, tl: 5, bl: 5), l + 25 + Dial.E(mid));
        Neighbour(a, s.After, Dial.Arc(r - 44, r - 1, 10, 36, tr: 5, br: 5), r - 22 + Dial.E(mid));
        using (var rim = DialArt.Path(bar)) a.Outline(rim, t.Line, 1.2f);
        a.Plate(Dial.Arc(l + 38, r - 36, 8, 38), DialPlate.Gloss, shadow: true);
        if (tag is not null) GameIcon(a, tag, l + 22 + Dial.E(mid), mid, 22);
        else Chevrons(a, l + 21 + Dial.E(mid), mid, -1);
        // A game only passed through has a ground and a name, no box.
        var passing = s.Slots.Count == 0 && tag is not null;
        if (!passing) Chevrons(a, r - 18 + Dial.E(mid), mid, 1);
        var tally = passing ? "" : $"{count}/{s.Slots.Count}";
        var (from, to) = (l + 44 + Dial.E(mid), r - 50 - ChipArt.Measure(tally) + Dial.E(mid));
        Fitted(a, s.Title, (l + r) / 2 - 8 + Dial.E(mid), mid, MathF.Min(to - from, 150), t.Ink, SKTextAlign.Center, from, to);
        if (!passing) a.Say(tally, r - 46 + Dial.E(mid), mid + 1, PksmPaint.Mix(t.Ink, t.GlossBottom, 0.18f), SKTextAlign.Right, shade: Under);
        // The bar stands on the bend: so do the places to tap.
        var bend = Dial.E(mid);
        hits.Add((new(l - 4 + bend, 0, l + 43 + bend, 42), new("key:L", 0)));
        hits.Add((new(r - 40 + bend, 0, r + 8 + bend, 42), new("key:R", 0)));
        hits.Add((new(l + 43 + bend, 0, r - 40 + bend, 42), new("boxes", 0)));

        // The box itself, in the game's own wallpaper.
        using var body = DialArt.Path(Dial.Arc(l + 3, r, Dial.BoxTop, Dial.BoxBottom, 6, 6, 6, 6));
        a.Plate(body, DialPlate.Flat(t.Panel), shadow: true);
        Wallpaper(a, s.Wall, body);
        Edge(a, body);
    }

    /// <summary>The shade under words that stand on an iced plate.</summary>
    internal static SKColor Under => DialTone.Current.Light ? SKColors.White.WithAlpha(0x70) : PksmPaint.Mix(DialTone.Current.GlossBottom, SKColors.Black, 0.35f);

    private static void Neighbour(ChipArt a, DialWall? wall, DialPoint[] shape, float cx)
    {
        using var path = DialArt.Path(shape);
        a.Plate(path, DialPlate.Flat(DialTone.Current.Panel));
        if (wall is null) return;
        var c = a.Canvas;
        c.Save();
        c.ClipPath(path, SKClipOperation.Intersect, !PixelArt.On);
        // One screen pixel in three to its own, whatever its size: only its pattern shows.
        var k = wall.Art.Width < 200 ? 1f : 150f / wall.Art.Width;
        var (w, h) = (wall.Art.Width * k, wall.Art.Height * k);
        c.DrawImage(wall.Art, SKRect.Create(ChipArt.Round(cx - w / 2), ChipArt.Round(23 - h / 2), w, h), k == 1 ? ChipArt.Nearest : ChipArt.Soft);
        using var dark = new SKPaint { Color = new SKColor(8, 24, 60, 84) };
        c.DrawRect(path.Bounds, dark);
        c.Restore();
    }

    private static void Chevrons(ChipArt a, float x, float y, int way)
    {
        foreach (var (shift, color) in new[] { (1, new SKColor(8, 24, 60)), (0, SKColors.White) })
            for (var pair = -4; pair <= 4; pair += 8)
                for (var q = -6; q <= 6; q++)
                {
                    var at = ChipArt.Round(x + way * (6 - Math.Abs(q)) + pair);
                    a.Rect(at + shift, y + q + shift, at + 3 + shift, y + q + 1 + shift, color);
                }
    }

    internal static void Wallpaper(ChipArt a, DialWall? wall, SKPath body)
    {
        if (wall is null) return;
        var c = a.Canvas;
        var room = body.Bounds;
        c.Save();
        c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
        // The small wallpapers at a whole number of screen pixels, their own frame left out.
        var small = wall.Art.Width < 200;
        var frame = small ? 4 : 0;
        var (w, h) = (wall.Art.Width - frame * 2, wall.Art.Height - frame * 2);
        var u = a.Page.Unit;
        var k = MathF.Max(room.Width * u / w, room.Height * u / h);
        if (small) k = MathF.Ceiling(k - 0.02f);
        var area = SKRect.Create(MathF.Round((room.MidX - w * k / u / 2) * u) / u, MathF.Round((room.MidY - h * k / u / 2) * u) / u, w * k / u, h * k / u);
        StoragePaint.Wallpaper(c, area, wall.Art, wall.Average, BoxBackground.Style, 1 / 3f, rounded: false);
        c.Restore();
    }

    /// <summary>Words at the largest whole pixel size their room takes, their shade under them.</summary>
    private static float Fitted(ChipArt a, string text, float x, float y, float room, SKColor ink, SKTextAlign align = SKTextAlign.Left, float? least = null, float? most = null)
    {
        var size = 24f;
        while (size > 16 && ChipArt.Measure(text, size) > room) size -= 4;
        if (size == 16 && ChipArt.Measure(text, 16) > room) size = 12;
        text = ChipArt.Fit(text, room, size);
        var w = ChipArt.Measure(text, size);
        if (align == SKTextAlign.Center)
        {
            x -= w / 2;
            if (most is { } r && x + w > r) x = r - w;
            if (least is { } l && x < l) x = l;
        }
        a.Text(text, x, y, ink, size, shade: Under);
        return w;
    }

    // ── The disc: the party, and the page's three faces ────────────────────

    private void PaintDisc(ChipArt a, SaveScene s, SKImage? hero)
    {
        var t = DialTone.Current;
        Ring(a);
        for (var i = -7; i < 14; i++)
        {
            var marked = i is >= 0 and < 6 && s.TeamMarked.Contains(i);
            Place(a, Dial.Wedge(i), marked ? DialPlate.Cold : new(t.PlaceTop, t.Panel, t.Line, 1), hero);
        }
        for (var i = 0; i < 6; i++) Member(a, s, i, 0);
    }

    /// <summary>The place under the cursor, on its way from one member to the next: whom it passes stays in sight.</summary>
    private void LitMember(ChipArt a, SaveScene s, SKImage? hero, float place, float pulled)
    {
        var t = DialTone.Current;
        a.Plate(Dial.Wedge(place), DialPlate.Flat(t.Dark));
        Place(a, Dial.Wedge(place, 9 * pulled, 3), new(t.ColdTop, t.ColdBottom, t.Rim, 1.6f), hero, shadow: true);
        for (var i = 0; i < 6; i++)
            if (MathF.Abs(i - place) is < 0.9f and var off) Member(a, s, i, pulled * (1 - off));
    }

    private static void Ring(ChipArt a)
    {
        var t = DialTone.Current;
        var rim = new List<DialPoint>();
        for (var d = -88; d <= 88; d += 2) { var p = Dial.At(Dial.Radius + 3, d); rim.Add(new(p.X, p.Y)); }
        a.Plate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rim), new(t.Dark, t.Dark, t.Edge, 1));
    }

    private static void Hub(ChipArt a, int shown, List<(SKRect Where, DialHit Hit)> hits)
    {
        var t = DialTone.Current;
        // The hub: what the page is about. The save, its boxes, its tools.
        foreach (var (y, art, key, face) in new[] { (Dial.CY - 46, "card", "face:1", 1), (Dial.CY, "boxes", "face:0", 0), (Dial.CY + 46, "batch", "face:2", 2) })
        {
            var on = face == shown;
            a.Plate([new(-6, y - 14), new(25, y - 14, 3), new(25, y + 14, 3), new(-6, y + 14)], on ? DialPlate.Gloss : DialPlate.Cold);
            if (Art(art) is { } icon)
            {
                using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(on ? t.Rim : PksmPaint.Mix(t.ColdInk, t.ColdTop, 0.2f), SKBlendMode.SrcIn) };
                a.Canvas.DrawImage(icon, SKRect.Create(4, y - 8, 16, 16), ChipArt.Nearest, tint);
            }
            hits.Add((new(0, y - 20, 34, y + 20), new(key, face)));
        }
    }

    private static void Place(ChipArt a, DialPoint[] shape, DialPlate look, SKImage? hero, bool shadow = false)
    {
        using var path = DialArt.Path(shape);
        a.Plate(path, look with { Line = null }, shadow);
        if (hero is not null) Hero(a, path, hero);
        if (look.Line is { } line) a.Outline(path, line, look.Width);
    }

    /// <summary>The game's own picture, in the plate's two tones, faint.</summary>
    /// <param name="middle">Where its middle stands.</param>
    /// <param name="foot">How far down it goes.</param>
    internal static void Hero(ChipArt a, SKPath path, SKImage hero, float middle = 62, float foot = 331)
    {
        var t = DialTone.Current;
        var light = t.Light ? SKColors.White : new SKColor(120, 176, 240);
        if (!t.Light && !ReferenceEquals(ColorTheme.Current, ColorThemes.Default)) light = PksmPaint.Mix(t.Edge, SKColors.White, 0.3f);
        using var paint = new SKPaint { ColorFilter = Duotone(t.Dark, light, 0.3f) };
        a.Canvas.Save();
        a.Canvas.ClipPath(path, SKClipOperation.Intersect, !PixelArt.On);
        var h = foot + a.Page.Spare * 2;
        var w = hero.Width * h / hero.Height;
        a.Canvas.DrawImage(hero, SKRect.Create(middle - w * 0.5f, -a.Page.Spare, w, h), ChipArt.Soft, paint);
        a.Canvas.Restore();
    }

    private static SKColorFilter Duotone(SKColor low, SKColor high, float alpha)
    {
        static float[] Row(byte from, byte to) { var d = (to - from) / 255f; return [0.299f * d, 0.587f * d, 0.114f * d, 0, from / 255f]; }
        return SKColorFilter.CreateColorMatrix([.. Row(low.Red, high.Red), .. Row(low.Green, high.Green), .. Row(low.Blue, high.Blue), 0, 0, 0, alpha, 0]);
    }

    /// <param name="pulled">How far its place is pulled out, 0 to 1.</param>
    /// <param name="turned">Degrees the disc has turned while the member stays upright on it.</param>
    private void Member(ChipArt a, SaveScene s, int i, float pulled, float turned = 0)
    {
        var t = DialTone.Current;
        var degrees = Dial.First + Dial.Step * (i + 0.5f) + turned;
        var on = pulled > 0.5f;
        var up = 6 * pulled;
        var member = i < s.Team.Count ? s.Team[i] : null;
        if (member is null)
        {
            var spot = Dial.At(258 + up, degrees);
            a.Text((i + 1).ToString(CultureInfo.InvariantCulture), spot.X, spot.Y, PksmPaint.Mix(t.Label, t.Panel, 0.35f), 24, SKTextAlign.Center);
            return;
        }
        if (!member.Slot.IsEgg)
        {
            var edge = Dial.Radius + 9 * pulled - 4;
            var (from, to) = (degrees - Dial.Step / 2 + 1.3f, degrees + Dial.Step / 2 - 1.3f);
            void Bar(float share, SKColor color)
            {
                var points = new DialPoint[18];
                for (var j = 0; j < 9; j++)
                {
                    var p = Dial.At(edge, from + (to - from) * share * j / 8);
                    points[j] = new(p.X, p.Y);
                    p = Dial.At(edge - 3, from + (to - from) * share * (8 - j) / 8);
                    points[9 + j] = new(p.X, p.Y);
                }
                a.Plate(points, DialPlate.Flat(color));
            }
            Bar(1, t.Dark);
            if (member.Health > 0)
                Bar(Math.Clamp(member.Health, 0.06f, 1), member.Health > 0.5f ? Pksm.Signal(new(40, 214, 104), new(0x1E, 0x9E, 0x50))
                    : member.Health > 0.2f ? Pksm.Signal(new(244, 196, 66), new(0xC8, 0x8E, 0x10)) : Pksm.Signal(new(248, 88, 80), new(0xC8, 0x36, 0x30)));
            var level = Dial.At(224 + up, degrees);
            a.Say(member.Level.ToString(CultureInfo.InvariantCulture), level.X, level.Y + 1, on ? t.Rim : t.Value, SKTextAlign.Center);
        }
        var at = Dial.At(262 + up, degrees);
        using var ghost = s.TeamLifted.Contains(i) ? new SKPaint { Color = SKColors.White.WithAlpha(70) } : null;
        Mon(a, member.Slot, at.X, at.Y, Step, s.Bdsp, ghost);
        if (member.Slot.IsShiny) a.Glyph(DialArt.Star, at.X + 14, at.Y - 18, Pksm.ShinyGold);
    }

    // ── The Pokémon in the box ─────────────────────────────────────────────

    /// <summary>A Pokémon's own icon in a window's tile.</summary>
    private float TileMon(ChipArt a, SpriteLook look, float x, float y, SKPaint? shade = null) =>
        Mon(a, new SlotSummary(0, 0, look.Species, null, look.Shiny, true, look.Form, Traits: look.Traits), x, y, 3, false, shade);

    /// <summary>A Pokémon's box icon with its visible middle on a point; returns how tall it stands.</summary>
    private float Mon(ChipArt a, SlotSummary slot, float x, float y, float step, bool bdsp, SKPaint? shade = null)
    {
        var look = slot.Look;
        var k = step / 3f;
        if (bdsp)
        {
            if (!sprites.TryGetBdspIcon(look, Redraw, out var icon)) { _lacks = true; return 30; }
            // Not on the device yet: its pixel icon stands in until it is.
            _lacks |= icon is null;
            if (icon is not null)
            {
                var fit = 30 * k / Math.Max(icon.Width, icon.Height);
                a.Canvas.DrawImage(SpriteImages.Of(icon), SKRect.Create(x - icon.Width * fit / 2, y - icon.Height * fit / 2, icon.Width * fit, icon.Height * fit), ChipArt.Soft, shade);
                return icon.Height * fit;
            }
        }
        var (tall, dx, foot) = (24f * k, 0f, y + 14 * k);
        if (slot.IsEgg) (tall, foot) = (EggSprite.Height * k, y + EggSprite.Height * k / 2);
        else if (!sprites.TryGetShowdownIcon(look, Redraw, out var sheet, out var cell)) _lacks = true;
        else if (sheet is null) _lacks |= sprites.GetSprite(look) is null;
        else
        {
            _lacks |= _keeping && look.Shiny && !sprites.TryGetShinySprite(look, Redraw, out _);
            var drawn = BoxGridRenderer.FootprintOf(sheet, cell);
            if (!drawn.IsEmpty)
            {
                tall = drawn.Height * k;
                dx = (cell.MidX - drawn.MidX) * k;
                foot = y + tall / 2 + (cell.Bottom - drawn.Bottom) * k;
            }
        }
        BankChip.Icon(a, look, slot.Nickname, slot.IsEgg, x + dx, foot, step, sprites, Redraw, shade);
        return tall;
    }

    private void Night(SaveScene s)
    {
        var dark = s.Marking || s.Held.Count > 0 || s.Menu is not null;
        // The lights go down, and up, in a fifth of a second.
        var now = Environment.TickCount64;
        var goal = dark ? 1f : 0f;
        if (_night != goal)
        {
            var passed = _nightAt == 0 || !MotionSetting.Decorative ? 1 : (now - _nightAt) / 200f;
            _night = goal > _night ? MathF.Min(goal, _night + passed) : MathF.Max(goal, _night - passed);
            _nightAt = _night == goal ? 0 : now;
            if (_night != goal) redraw();
        }
        else _nightAt = now;
        if (_night > 0) return;
        _dark.Free();
        _darkBefore.Free();
    }

    private void Icons(SKCanvas c, SKImageInfo info, ChipPage page, Dial at, SaveScene s)
    {
        var pixels = c.TotalMatrix;
        c.Save();
        page.Enter(c);
        Standing(c, new ChipArt(c, page), at, s, Hop(s), new(info, _page, _dark, pixels, null));
        c.Restore();
    }

    // The box once the lights are down, everyone in it who isn't lit: painted once, laid down at every picture.
    private ChipLayer _dark = new(), _darkBefore = new();

    /// <summary>What the dimmed box is made with: the page under it, the layer it is kept in, and where the page's pixels go.</summary>
    /// <param name="Still">Where the page stands while its box slides, or null at rest.</param>
    private readonly record struct Dimmer(SKImageInfo Info, ChipLayer Under, ChipLayer Kept, SKMatrix Pixels, SKMatrix? Still);

    /// <summary>A list by what is in it: read again, the same Pokémon are the same picture.</summary>
    private sealed class Contents(IReadOnlyList<SlotSummary> slots) : IEquatable<Contents>
    {
        private readonly IReadOnlyList<SlotSummary> _slots = slots;
        public bool Equals(Contents? other) => other is not null && (ReferenceEquals(_slots, other._slots) || _slots.SequenceEqual(other._slots));
        public override bool Equals(object? other) => Equals(other as Contents);
        public override int GetHashCode() => _slots.Count;
    }

    private void Dim(SKCanvas c, ChipPage page, Dial at, SaveScene s, Dimmer d, bool[] lit, float hop)
    {
        // Heads stand over the box's edge, and its sides are bent.
        var u = page.Unit;
        int Px(float art) => (int)MathF.Floor(MathF.Floor(art) * u);
        int Py(float art) => (int)MathF.Ceiling((MathF.Ceiling(art) + page.Spare) * u);
        var area = new SKRectI(Px(at.BoxLeft - 62), Py(Dial.BoxTop - 26), Px(at.BoxRight + 12), Py(Dial.BoxBottom + 6));
        // Someone who stays in the dark still jumps as the arrow comes.
        var jump = hop != 0 && s.Held.Count == 0 && !s.OnTeam && s.Cursor < lit.Length && !lit[s.Cursor] && s.Slots[s.Cursor].Species is not null ? (s.Cursor, hop) : (-1, 0);
        var key = (s.Box, s.Wall, s.Style, s.Bdsp, new Contents(s.Slots), string.Concat(lit.Select(x => x ? '1' : '0')), string.Join(',', s.Lifted.Order()), string.Join(',', s.Locked.Order()), jump);
        void Lay()
        {
            using var ink = _night < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * _night)) } : null;
            c.SetMatrix(d.Pixels);
            Keep(d.Kept, c, d.Info, page, area, key, a =>
            {
                var canvas = a.Canvas;
                using var body = DialArt.Path(Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BoxTop, Dial.BoxBottom, 6, 6, 6, 6));
                canvas.Save();
                canvas.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
                canvas.SetMatrix(SKMatrix.CreateTranslation(-area.Left, -area.Top));
                d.Under.Again(canvas);
                canvas.Restore();
                for (var i = 0; i < s.Slots.Count; i++)
                    if (!lit[i]) One(canvas, a, at, s, i, hop);
                // The first row's heads stand over the edge: the dark takes them too.
                using var over = DialArt.Path(Dial.Arc(at.BoxLeft + 4, at.BoxRight - 1, Dial.BoxTop, Dial.BoxBottom, 5, 5, 5, 5));
                using var grey = new SKPaint { Color = new SKColor(128, 128, 128, 128), BlendMode = SKBlendMode.Saturation, IsAntialias = true };
                canvas.DrawPath(over, grey);
                using var night = new SKPaint { Color = new SKColor(88, 104, 172), BlendMode = SKBlendMode.Multiply, IsAntialias = true };
                canvas.DrawPath(over, night);
            }, ink);
        }
        if (d.Still is not { } still)
        {
            c.Save();
            Lay();
            c.Restore();
            return;
        }
        // On the move, what slides stays inside the box that stands; only the heads go over its top.
        using var room = DialArt.Path(Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BoxTop, Dial.BoxBottom, 6, 6, 6, 6));
        c.Save();
        c.SetMatrix(still);
        c.ClipPath(room, SKClipOperation.Intersect, !PixelArt.On);
        Lay();
        c.Restore();
        c.Save();
        c.SetMatrix(still);
        c.ClipRect(new SKRect(-60, -page.Spare, at.Width, Dial.BoxTop));
        Lay();
        c.Restore();
    }

    private static readonly (int X, int Y)[] Around = [(-1, 0), (1, 0), (0, -1), (0, 1)];
    private static readonly SKPaint MarkEdge = new() { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };

    /// <summary>One of a box, with its star, its lock and its item.</summary>
    private void One(SKCanvas c, ChipArt a, Dial at, SaveScene s, int i, float hop)
    {
        var slot = s.Slots[i];
        if (slot.Species is null) return;
        var p = at.Slot(i, s.Slots.Count);
        using var ghost = s.Lifted.Contains(i) ? new SKPaint { Color = SKColors.White.WithAlpha(64) } : null;
        var lift = !s.OnTeam && i == s.Cursor && s.Held.Count == 0 ? hop : 0;
        // Marked: a white edge as wide as one of its own pixels, whatever the mode.
        if (ghost is null && s.Marked.Contains(i))
            foreach (var (dx, dy) in Around) Mon(a, slot, p.X + dx * Step / 3, p.Y - lift + dy * Step / 3, Step, s.Bdsp, MarkEdge);
        var tall = Mon(a, slot, p.X, p.Y - lift, Step, s.Bdsp, ghost);
        if (ghost is not null) return;
        if (slot.IsShiny) a.Glyph(DialArt.Star, p.X + 14, p.Y - lift - MathF.Min(24, tall / 2 + 4), Pksm.ShinyGold);
        var tile = SKRect.Create(p.X - 22, p.Y - 22 - lift, 44, 44);
        if (s.Locked.Contains(i)) BoxGridRenderer.DrawPadlock(c, SKRect.Create(ChipArt.Round(p.X + 11), ChipArt.Round(p.Y + 10 - lift), 8, 8));
        if (slot.HasItem) BoxGridRenderer.DrawHeldItemBadge(c, tile, s.Locked.Contains(i));
    }

    /// <summary>Everyone in a box, and the dark over those a mode leaves out.</summary>
    /// <param name="dimmer">The page's own; a box shown elsewhere has no dark.</param>
    private void Standing(SKCanvas c, ChipArt a, Dial at, SaveScene s, float hop, Dimmer? dimmer = null)
    {
        bool Lit(int i) => s.Marked.Contains(i) || s.Trades.Any(x => x.Who.Slot == i && x.Who.Box == s.Box) || (s.Menu is { Many.Count: 0, Count: > 0 } && !s.OnTeam && i == s.Cursor) || (s.Held.Count == 0 && s.Marking && !s.OnTeam && i == s.Cursor && s.Marked.Count == 0);
        var lit = _night > 0 && dimmer is not null ? new bool[s.Slots.Count] : null;
        for (var i = 0; i < s.Slots.Count; i++)
        {
            if (lit is not null) lit[i] = Lit(i);
            // Once the lights are down, the dimmed box holds everyone else.
            if (lit is null || _night < 1 && !lit[i]) One(c, a, at, s, i, hop);
        }
        if (lit is not null && dimmer is { } d)
        {
            Dim(c, a.Page, at, s, d, lit, hop);
            for (var i = 0; i < s.Slots.Count; i++)
                if (lit[i]) One(c, a, at, s, i, hop);
        }
        // Where a held group will land.
        if (s.Held.Count > 0 && !s.OnTeam)
        {
            using var faint = new SKPaint { Color = SKColors.White.WithAlpha(150) };
            // Whoever makes room, where the hand left a place for it.
            foreach (var trade in s.Trades)
                if (trade.Slot >= 0 && at.Slot(trade.Slot, s.Slots.Count) is var place) Mon(a, trade.Who, place.X, place.Y, Step, s.Bdsp, faint);
            for (var j = 0; j < Math.Min(s.Landing.Count, s.Held.Count); j++)
            {
                if (s.Landing[j] == s.Cursor) continue;
                var p = at.Slot(s.Landing[j], s.Slots.Count);
                // Over someone, it hangs above them: both are seen.
                Mon(a, s.Held[j], p.X, p.Y - (s.Slots[s.Landing[j]].Species is null || s.Lifted.Contains(s.Landing[j]) ? 0 : 16), Step, s.Bdsp, faint);
            }
        }
    }

    // ── The arrow ──────────────────────────────────────────────────────────

    private static readonly float[] Bob = [0, 1, 2, 2, 1, 0];

    /// <summary>The small jump a Pokémon gives when the arrow comes to it.</summary>
    private float Hop(SaveScene s)
    {
        var now = (s.OnTeam, s.Cursor, s.Box);
        if (now != _was)
        {
            // From slot to slot it glides; to another box or the disc it is simply there.
            if (_at is { } at && _was.Box == s.Box && _was.Cursor >= 0 && MotionSetting.Decorative)
            {
                _from = Spot(at, s, _was.Team, _was.Cursor);
                _movedAt = Environment.TickCount64;
            }
            else _movedAt = 0;
            _was = now;
        }
        if (!MotionSetting.Decorative) return 0;
        var t = (Environment.TickCount64 - _movedAt - 70) / 160f;
        if (t >= 1) return 0;
        redraw();
        return t <= 0 ? 0 : MathF.Round(MathF.Sin(MathF.PI * t) * 3);
    }

    private static SKPoint Spot(Dial at, SaveScene s, bool team, int cursor) =>
        team ? Dial.At(268, Dial.First + Dial.Step * (cursor + 0.5f)) : at.Slot(Math.Min(cursor, Math.Max(0, s.Slots.Count - 1)), Math.Max(1, s.Slots.Count));

    private void Cursor(ChipArt a, Dial at, SaveScene s)
    {
        if (s.Cursor < 0 || (!s.OnTeam && s.Slots.Count == 0)) return;
        var now = Environment.TickCount64;
        var moving = MotionSetting.Decorative;
        _to = Spot(at, s, s.OnTeam, s.Cursor);
        var here = _to;
        var glide = moving ? Math.Clamp((now - _movedAt) / 90f, 0, 1) : 1;
        if (glide < 1)
        {
            glide = 1 - (1 - glide) * (1 - glide);
            here = new(_from.X + (_to.X - _from.X) * glide, _from.Y + (_to.Y - _from.Y) * glide);
            redraw();
        }
        var holding = s.Held.Count > 0;
        if (holding != _held) (_held, _heldAt) = (holding, now);
        float top;
        if (holding)
        {
            // Picked up: they dip, spring over their height and settle.
            var since = moving ? (now - _heldAt) / 240f : 1;
            var up = since >= 1 ? 0 : since < 0.6f ? -14 + 30 * since : 4 * (1 - (since - 0.6f) / 0.4f);
            var spread = Math.Clamp(since, 0, 1);
            if (since < 1) redraw();
            var way = s.OnTeam || s.Cursor % Dial.ColumnsOf(s.Slots.Count) <= 2 ? 1 : -1;
            var y = here.Y - 20 - up;
            var tall = 0f;
            for (var j = Math.Min(s.Held.Count, 6) - 1; j >= 0; j--)
            {
                var h = Mon(a, s.Held[j], here.X + way * (j * 23 + (j > 0 ? 6 : 0)) * spread, y - j % 2 * 4 + (j > 0 ? 2 : 0), Step, s.Bdsp);
                if (j == 0) tall = h;
            }
            top = y - tall / 2;
        }
        else
        {
            var mon = s.OnTeam ? (s.Cursor < s.Team.Count ? s.Team[s.Cursor]?.Slot : null) : s.Cursor < s.Slots.Count ? s.Slots[s.Cursor] : null;
            top = here.Y - (mon?.Species is null ? 10 : Tall(mon, s.Bdsp) / 2);
        }
        // It turns for a pad's player; a finger needs no arrow in sight, and under a menu it rests.
        var beat = moving && !TouchMode.On && s.Menu is null ? now / 80 : 0;
        var bob = moving && !holding ? Bob[beat % 6] : 0;
        // Carrying, it faces the player and holds still.
        var image = DialArt.Arrow(holding ? 0 : (int)(beat % 16), holding || s.Selecting);
        var (w, height) = (17 * Step / 3, 19 * Step / 3);
        var u = a.Page.Unit;
        var x0 = MathF.Round((here.X - w / 2) * u) / u;
        var y0 = MathF.Round((MathF.Max(at.Top + height, top - bob + 4) - height) * u) / u;
        a.Canvas.DrawImage(image, SKRect.Create(x0, y0, w, height), ChipArt.Nearest);
    }

    private float Tall(SlotSummary slot, bool bdsp)
    {
        if (!bdsp && slot.IsEgg) return EggSprite.Height * Step / 3;
        if (!bdsp && sprites.TryGetShowdownIcon(slot.Look, Redraw, out var sheet, out var cell) && sheet is not null
            && BoxGridRenderer.FootprintOf(sheet, cell) is { IsEmpty: false } drawn) return drawn.Height * Step / 3;
        return 40;
    }

    // ── The Pokémon's file: its head ───────────────────────────────────────

    private static readonly SKColor[] NoTypes = [];

    /// <summary>Where the last picture painted stands: its middle, its feet, and its step.</summary>
    private (float X, float Foot, float Step)? _frontAt;

    /// <param name="picture">False leaves the Pokémon's own drawing out: it is on its way.</param>
    private void PaintHead(ChipArt a, Dial at, SaveScene s, Roar roar, bool picture = true)
    {
        var t = DialTone.Current;
        _headHits.Clear();
        float X(float y, float more = 0) => at.X(y, more);
        if (s.Shown is not { } mon)
        {
            var empty = "Empty slot";
            a.Plate([new(X(6, 4), 8, 4), new(X(34, 10) + ChipArt.Measure(empty, 24) + 6, 8, 4), new(X(34, 10) + ChipArt.Measure(empty, 24) + 15, 36, 4), new(X(36, 4), 36, 4)], DialPlate.Gloss, shadow: true);
            a.Text(empty, X(34, 10), 22, t.Ink, 24, shade: Under);
            return;
        }
        var types = mon.IsEgg ? NoTypes : [.. mon.Types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor())];
        a.HeadBeamsOf(y => X(y), at.Top - 14, 112, types, MathF.Max(DialArt.AtRest, roar.Volume));

        var edge = picture ? Front(a, at, mon, roar) : at.Width - 90;
        var end = NamePlate(a, at, mon.IsEgg ? "Egg" : mon.DisplayName, edge);
        if (s.CanEdit && !mon.IsEgg) _headHits.Add((new(X(22, 0), 4, end + 6, 37), new("name", 0)));

        if (!mon.IsEgg) LevelPlate(a, at, mon.Level, mon.Gender);
        var beside = X(37, 6) + 96;
        if (s.HasCry && ChipArt.IconImage("cry") is { } cry)
        {
            // The artist's sound mark; while it cries its strokes come out one after the other.
            var grid = cry.Width / 16;
            var strokes = roar.Quiet ? 3 : roar.Frame / 2 % 4;
            var shown = strokes switch { 0 => 0, 1 => 4, 2 => 8, _ => 13 };
            var x = ChipArt.Round(beside);
            if (shown > 0)
                foreach (var (o, color) in new[] { (1f, t.Shade), (0f, t.Rim) })
                {
                    using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
                    a.Canvas.DrawImage(cry, SKRect.Create(2 * grid, 0, shown * grid, 16 * grid), SKRect.Create(x + o, 40 + o, shown, 16), ChipArt.Nearest, tint);
                }
            _headHits.Add((new(x - 10, 34, x + 26, 64), new("cry", 0)));
            beside += 22;
        }
        if (mon.IsShiny) a.Glyph(DialArt.Star, beside, 44, Pksm.ShinyGold);
        var tx = X(70, 8);
        if (!mon.IsEgg)
            foreach (var type in mon.Types.Where(TypeFacts.IsValid).Take(2)) tx = a.TypeTag(type, tx, 63) + 4;
        if (s.Exp is { } exp && !mon.IsEgg) a.Say(exp, X(88, 8), 87, PksmPaint.Mix(t.Value, t.Page, 0.15f));
    }

    /// <summary>Its name, as large as its room lets it; returns where it ends.</summary>
    private static float NamePlate(ChipArt a, Dial at, string name, float edge)
    {
        var nx = at.X(34, 10);
        var room = MathF.Max(70, edge - nx - 8);
        var size = 24f;
        while (size > 16 && ChipArt.Measure(name, size) > room) size -= 4;
        if (size == 16 && ChipArt.Measure(name, 16) > room) size = 12;
        name = ChipArt.Fit(name, room, size);
        var end = nx + ChipArt.Measure(name, size) + 6;
        a.Plate([new(at.X(6, 4), 8, 4), new(end, 8, 4), new(end + 9, 36, 4), new(at.X(36, 4), 36, 4)], DialPlate.Gloss, shadow: true);
        a.Text(name, nx, 22, DialTone.Current.Ink, size, shade: Under);
        return end;
    }

    private static void LevelPlate(ChipArt a, Dial at, int level, int gender)
    {
        var t = DialTone.Current;
        var px = at.X(37, 6);
        a.Plate([new(px, 38, 3), new(px + 82, 38, 3), new(px + 88, 58, 3), new(at.X(58, 6), 58, 3)], DialPlate.Cold);
        var sx = at.X(48, 14);
        a.Say($"Lv. {level}", sx, 48, PksmPaint.Mix(t.ColdInk, t.Edge, 0.35f));
        if (gender is 0 or 1) SymbolArt.Draw(a.Canvas, gender == 1 ? '♀' : '♂', sx + 55, 48, 11, gender == 1 ? Pksm.Female : Pksm.SignalBlue);
    }

    /// <summary>The Pokémon itself, its feet behind the panel; returns where the name must stop.</summary>
    private float Front(ChipArt a, Dial at, MonSummary mon, Roar roar) => Front(a, at, mon.Look, mon.IsEgg, roar);

    /// <param name="name">Where the name stands beside the picture (its top and foot), and how far right it reaches:
    /// a picture too wide for it is drawn a size smaller.</param>
    /// <returns>Where the picture starts, beside the name.</returns>
    /// <param name="draw">False only measures it.</param>
    private float Front(ChipArt a, Dial at, SpriteLook look, bool egg, Roar roar, float feet = 94.7f, (float Top, float Foot, float Right)? name = null, bool draw = true)
    {
        _frontAt = null;
        var right = at.Width - 5;
        if (egg)
        {
            EggSprite.Draw(a.Canvas, SKRect.Create(right - 74, 14, 66, 77));
            return right - 74;
        }
        if (!sprites.TryGetShowdownFront(look, Redraw, out var sprite)) { _lacks = true; return right - 90; }
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) { _lacks = true; sprites.Warm(look, Redraw); return right - 90; }
        var from = ChipArt.Bounds(sprite);
        float step = 5;
        if (from.Width > 160 || from.Height > 160) step = MathF.Min(330f / from.Width, 280f / from.Height);
        else if (from.Height * 5 > 280 || from.Width * 5 > 330) step = 4;
        if (name is { } beside0)
            while (step > 3 && Beside(step, beside0.Top, beside0.Foot) < beside0.Right) step = MathF.Max(3, step - 1);
        var (w, h) = (from.Width * step / 3, from.Height * step / 3);
        var foot = MathF.Max(feet, at.Top + 2 + h);
        // Its height at rest; it comes nearer to cry, about its middle.
        var near = step * (1 + 0.28f * roar.Near);
        _frontAt = (right - w / 2, foot, step);
        if (draw) a.Picture(SpriteImages.Of(sprite), from, right - w / 2 + roar.Shake * 1.3f - 4 * roar.Near, foot + 10 * roar.Near, near, standing: true);
        // Only what stands beside the name holds it back.
        return name is { } at0 ? Beside(step, at0.Top, at0.Foot) : Beside(step, 0, 40);

        float Beside(float size, float top, float low)
        {
            var tall = from.Height * size / 3;
            var head = MathF.Max(feet, at.Top + 2 + tall) - tall;
            var (first, last) = ((int)Math.Clamp((top - head) * 3 / size, 0, from.Height), (int)Math.Clamp((low - head) * 3 / size, 0, from.Height));
            if (last <= first) return right;
            var solid = StoragePaint.OpaqueBounds(sprite, SKRectI.Create(from.Left, from.Top + first, from.Width, last - first), 8);
            return solid.IsEmpty ? right : right + (solid.Left - from.Left - from.Width) * size / 3;
        }
    }

    // ── The Pokémon's file: five pages ─────────────────────────────────────

    private static readonly string[] TabArt = ["tab_info", "tab_stats", "tab_moves", "tab_origin", "tab_legality"];
    private static readonly string[] Caps = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
    private static SKColor Raised => Pksm.Signal(new(255, 128, 124), new(0xB0, 0x2E, 0x3C));
    private static SKColor Lowered => Pksm.Signal(new(110, 176, 255), new(0x1E, 0x5A, 0xAA));

    private void PaintSheet(ChipArt a, Dial at, SaveScene s, SKImage? origin, SKImage? logo)
    {
        var t = DialTone.Current;
        _sheetHits.Clear();
        if (s.Menu is { } menu)
        {
            PaintMenu(a, at, menu);
            return;
        }
        const float top = 112;
        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > top; y -= 8) edge.Add(new(at.X(y), y));
        edge.Add(new(at.X(top), top));
        edge.Add(new(at.Width + 20, top));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        using var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
        a.Plate(panel, DialPlate.Flat(t.Panel));
        a.Canvas.Save();
        a.Canvas.ClipPath(panel, SKClipOperation.Intersect, true);
        if (s.Trades.Count > 0) Trades(a, at, s);
        else if (s.Shown is { } mon)
            switch (s.Tab)
            {
                case 0: Info(a, at, mon); break;
                case 1: Stats(a, at, mon); break;
                case 2: Moves(a, at, mon); break;
                case 3: Origin(a, at, mon, origin, logo); break;
                default: Legality(a, at, mon, s.Pending); break;
            }
        a.Canvas.Restore();
        a.Outline(panel, t.Edge, 1.2f);
        if (s.Trades.Count > 0) return;
        if (s.Shown is null)
        {
            if (!s.CanEdit) return;
            var x = at.X(140, 14);
            a.Plate(DialArt.Lean(x, x + 120, 130, 152, 4), DialPlate.Cold);
            a.Say("Add a Pokémon", x + 62, 141, t.ColdInk, SKTextAlign.Center);
            _sheetHits.Add((new(x - 4, 124, x + 130, 158), new("add", 0)));
            return;
        }
        Buttons(a, at, s);
        Tabs(a, at, s);
        Verdict(a, at, s);
    }

    /// <summary>Who makes room for what is held, one to a row, and where each one goes.</summary>
    private void Trades(ChipArt a, Dial at, SaveScene s)
    {
        var t = DialTone.Current;
        a.Text("Swaps with", at.X(130, 14), 130, t.Ink, 24);
        const int most = 4;
        var rows = s.Trades.Count <= most ? s.Trades.Count : most - 1;
        for (var i = 0; i < rows; i++)
        {
            var y = 172 + i * 44f;
            var trade = s.Trades[i];
            var x = at.X(y, 14);
            Mon(a, trade.Who, x + 22, y, Step, s.Bdsp);
            a.Say(ChipArt.Fit(trade.Name, at.Width - x - 60), x + 52, y - 8, t.Ink);
            a.Say(ChipArt.Fit(trade.To, at.Width - x - 60), x + 52, y + 8, t.Faint);
        }
        if (rows == s.Trades.Count) return;
        a.Say($"And {s.Trades.Count - rows} more", at.X(172 + rows * 44, 14) + 52, 172 + rows * 44, t.Faint);
    }

    private void Tabs(ChipArt a, Dial at, SaveScene s)
    {
        var t = DialTone.Current;
        var x0 = at.X(104, 2);
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < 5; i++)
            {
                var on = i == s.Tab;
                if (on != (pass == 1)) continue;
                var x = x0 + i * 32;
                a.Plate(DialArt.Lean(x, x + 32, 98, 120, 6, 2.5f), on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            }
        for (var i = 0; i < 5; i++)
        {
            var x = x0 + i * 32;
            if (Tab(TabArt[i]) is { } icon)
            {
                var ink = i == 4 && s.Shown?.Legal is { } legal && !s.Pending ? legal ? Pksm.Legal : Pksm.Illegal : i == s.Tab ? t.Rim : t.ColdInk;
                using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink, SKBlendMode.SrcIn) };
                a.Canvas.DrawImage(icon, SKRect.Create(ChipArt.Round(x + 19) - 8, 101, 16, 16), ChipArt.Nearest, tint);
            }
            _sheetHits.Add((new(x + 2, 92, x + 34, 124), new("tab", i)));
        }
    }

    private static void Verdict(ChipArt a, Dial at, SaveScene s)
    {
        if (s.Shown is not { } mon) return;
        var t = DialTone.Current;
        var (text, ink, line, high, low) = mon.Legal switch
        {
            true => ("Legal", new SKColor(190, 255, 214), new SKColor(40, 214, 104), new SKColor(10, 92, 74), new SKColor(6, 58, 60)),
            false => ("Illegal", new SKColor(255, 214, 214), new SKColor(255, 104, 112), new SKColor(124, 34, 58), new SKColor(82, 20, 48)),
            _ when s.Pending => ("...", t.ColdInk, t.Line, t.ColdTop, t.ColdBottom),
            _ => ("", default, default, default, default),
        };
        if (text.Length == 0) return;
        var x = at.R(630) - ChipArt.Measure(text) - 12;
        a.Plate([new(x, 96, 3), new(at.Width + 10, 96), new(at.Width + 10, 112), new(x + 6, 112)], new(high, low, line, 1));
        a.Say(text, at.R(634), 104, ink, SKTextAlign.Right, shade: PksmPaint.Mix(low, SKColors.Black, 0.6f));
    }

    private void Buttons(ChipArt a, Dial at, SaveScene s)
    {
        var t = DialTone.Current;
        var x0 = at.X(312, 8);
        var w = (at.R(634) - x0 - 6) / 3;
        foreach (var (i, text, key) in new[] { (0, "Legalize", "legalize"), (1, "Make mine", "mine"), (2, "Edit", "edit") })
        {
            var able = i == 0 ? s.CanLegalize : s.CanEdit;
            var bad = i == 0 && s.Shown?.Legal == false && able;
            var x = x0 + i * (w + 3);
            var look = bad ? new(new SKColor(124, 34, 58), new SKColor(82, 20, 48), new SKColor(255, 104, 112), 1) : able ? DialPlate.Cold : DialPlate.Rest;
            a.Plate([new(x, 303, 3), new(x + w - 4, 303, 3), new(x + w, 323, 3), new(x, 323, 3)], look);
            a.Say(text, x + w / 2 - 1, 313, bad ? new SKColor(255, 226, 226) : able ? t.ColdInk : t.Faint, SKTextAlign.Center);
            if (able) _sheetHits.Add((new(x - 1, 298, x + w + 1, 330), new(key, 0)));
        }
    }

    /// <summary>A dark band from the panel's edge to a right end.</summary>
    private static void Strip(ChipArt a, Dial at, float y, float height, SKColor color, float? right = null)
    {
        var r = right ?? at.Width + 1;
        a.Plate([new(at.X(y + height) + 1, y + height), new(at.X(y + height / 2) + 1, y + height / 2), new(at.X(y) + 1, y), new(r, y), new(r, y + height)], DialPlate.Flat(color));
    }

    private static void Band(ChipArt a, Dial at, float y, string title)
    {
        var t = DialTone.Current;
        Strip(a, at, y - 8, 16, t.Page);
        a.Say($"-- {title} --", (at.X(y) + at.Width) / 2, y, t.Rim, SKTextAlign.Center);
    }

    private static void Row(ChipArt a, Dial at, float y, string label, string value, bool dark, SKColor? ink = null, float room = 0)
    {
        var t = DialTone.Current;
        if (dark) Strip(a, at, y - 9, 18, t.Dark);
        a.Say(label, at.X(y, 10), y, t.Label);
        var x = MathF.Max(at.PanelX + 72, at.X(y, 10) + ChipArt.Measure(label) + 8);
        a.Say(ChipArt.Fit(value, at.R(634) - x - room), x, y, ink ?? t.Value);
    }

    private void Info(ChipArt a, Dial at, MonSummary mon)
    {
        var t = DialTone.Current;
        var rows = new List<(string Label, string Value, Action<float>? More, float Room)>();
        var follows = mon.Fields?.StatNature ?? mon.Nature;
        var (up, down) = (follows is { } n1 ? NatureFacts.Raised(n1) : null, follows is { } n2 ? NatureFacts.Lowered(n2) : null);
        if (mon.NatureName is { } nature)
            rows.Add(("Nature", nature, y =>
            {
                if (up is not { } u || down is not { } d) return;
                var x = ChipArt.Round(at.PanelX + 72 + ChipArt.Measure(nature) + 12);
                a.Glyph(DialArt.Up, x, y - 1, Raised);
                a.Say(Caps[u], x + 8, y, Raised);
                x = ChipArt.Round(x + ChipArt.Measure(Caps[u]) + 18);
                a.Glyph(DialArt.Down, x, y - 1, Lowered);
                a.Say(Caps[d], x + 8, y, Lowered);
            }, 0));
        if (mon.AbilityName is { } ability) rows.Add(("Ability", ability, null, 0));
        // Gen 1 has no held item and no friendship.
        if (mon.Generation >= 2) rows.Add(("Item", mon.HeldItemName is { Length: > 0 } item ? item : "None", y =>
        {
            if (mon.HeldItemName is not { Length: > 0 } held) return;
            if (ChipItems.Of(held, Redraw) is not { } picture) { _lacks = true; return; }
            var k = MathF.Max(1, MathF.Floor(54f / picture.Drawn.Height));
            a.Picture(picture.Image, picture.Drawn, at.R(633) - picture.Drawn.Width * k / 6, y, k, standing: false);
        }, 24));
        if (rows.Count < 3) rows.Add(("Trainer", mon.OriginalTrainer.Length > 0 ? mon.OriginalTrainer : "-", null, 0));
        if (rows.Count < 3 && mon.Generation >= 2) rows.Add(("Friendship", $"{mon.Friendship}/255", null, 0));
        for (var i = 0; i < Math.Min(3, rows.Count); i++)
        {
            var y = 131 + 18 * i;
            Row(a, at, y, rows[i].Label, rows[i].Value, i != 1, rows[i].Label == "Item" && mon.HeldItem == 0 ? t.Faint : null, rows[i].Room);
            rows[i].More?.Invoke(y);
        }

        Band(a, at, 185, "Moves");
        var verdicts = VerdictsOf(mon);
        for (var r = 0; r < 2; r++)
        {
            var y = 204 + r * 18f;
            var left = at.X(y, 4);
            var all = at.R(639) - left;
            // Two to a row: a long name takes from its neighbour.
            float Need(int i) => i < mon.Moves.Count ? ChipArt.Measure(mon.Moves[i].Name) + 13 : 0;
            var (one, two) = (Need(r * 2), Need(r * 2 + 1));
            var first = one + two <= all ? Math.Clamp(all / 2, one, MathF.Max(one, all - two)) : all * one / (one + two);
            for (var k = 0; k < 2; k++)
                if (r * 2 + k < mon.Moves.Count)
                    MoveChip(a, mon.Moves[r * 2 + k], k == 0 ? left : left + first, y, k == 0 ? first : all - first, verdicts[r * 2 + k]);
        }
        if (mon.Moves.Count == 0) a.Say(mon.IsEgg ? "Once it hatches" : "None", (at.X(213) + at.Width) / 2, 213, t.Faint, SKTextAlign.Center);

        Strip(a, at, 234, 16, t.Page);
        if (mon.Stats.Count == 6)
        {
            a.Say("Total", at.X(242, 8), 242, t.Label);
            a.Say(mon.Stats.Sum().ToString(CultureInfo.InvariantCulture), at.X(242, 14) + ChipArt.Measure("Total"), 242, t.Rim);
        }
        a.Say("-- Stats --", (at.X(242) + at.Width) / 2, 242, t.Rim, SKTextAlign.Center);
        if (!mon.ClassicTraining && mon.IVs.Count == 6) a.Stars(at.R(588), 237, IvRank.Stars(mon.IVs));
        if (mon.Stats.Count != 6)
        {
            a.Say(mon.IsEgg ? "Once it hatches" : "Not recorded", (at.X(276) + at.Width) / 2, 276, t.Faint, SKTextAlign.Center);
            return;
        }
        var x0 = at.X(270, 6);
        var step = (at.R(638) - x0) / 6;
        for (var i = 0; i < 6; i++)
        {
            var x = x0 + (i + 0.5f) * step;
            a.Say(Caps[i], x, 261, up == i ? Raised : down == i ? Lowered : t.Label, SKTextAlign.Center);
            a.Say(mon.Stats[i].ToString(CultureInfo.InvariantCulture), x, 276, t.Rim, SKTextAlign.Center);
            if (i < mon.IVs.Count) a.Say(mon.IVs[i].ToString(CultureInfo.InvariantCulture), x, 291, mon.IVs[i] >= mon.Caps.IvMax ? t.Best : PksmPaint.Mix(t.Label, t.Value, 0.3f), SKTextAlign.Center);
        }
    }

    private static List<MoveVerdict?> VerdictsOf(MonSummary mon)
    {
        var verdicts = mon.MoveVerdicts?.Moves.Where(v => v.Move > 0).ToList() ?? [];
        return [.. mon.Moves.Select((m, i) => i < verdicts.Count && verdicts[i].Move == m.Id ? verdicts[i] : null)];
    }

    private static readonly SKColor Wrong = new(255, 104, 112);
    private static bool IsWrong(MoveVerdict? v) => v is { Valid: false, LegalIfHatched: false };

    private static void MoveChip(ChipArt a, SummaryMove move, float x, float y, float w, MoveVerdict? verdict)
    {
        var t = DialTone.Current;
        var c = InfoKit.TypeColor(move.Type).ToSKColor();
        DialPoint[] shape = [new(x, y - 8, 2), new(x + w - 4, y - 8, 2), new(x + w - 1, y + 8, 2), new(x + 3, y + 8, 2)];
        a.Plate(shape, new(PksmPaint.Mix(c, t.Panel, 0.5f), PksmPaint.Mix(c, t.Panel, 0.72f), null, 0));
        a.Plate([new(x, y - 8), new(x + 4, y - 8), new(x + 7, y + 8), new(x + 3, y + 8)], DialPlate.Flat(c));
        if (IsWrong(verdict))
        {
            using var path = DialArt.Path(shape);
            a.Outline(path, Wrong, 1.3f);
        }
        var shade = t.Light ? SKColors.White.WithAlpha(0x60) : PksmPaint.Mix(c, SKColors.Black, 0.7f);
        var pp = move.PP.ToString(CultureInfo.InvariantCulture);
        var name = ChipArt.Fit(move.Name, w - 12);
        a.Say(name, x + 9, y, t.Rim, shade: shade);
        if (ChipArt.Measure(name) + ChipArt.Measure(pp) + 21 < w)
            a.Say(pp, x + w - 6, y, t.Light ? t.Ink : PksmPaint.Mix(c, SKColors.White, 0.6f), SKTextAlign.Right, shade: shade);
    }

    private static void Stats(ChipArt a, Dial at, MonSummary mon)
    {
        var t = DialTone.Current;
        if (mon.Stats.Count != 6)
        {
            a.Say(mon.IsEgg ? "Once it hatches" : "Not recorded", (at.X(200) + at.Width) / 2, 200, t.Faint, SKTextAlign.Center);
            return;
        }
        float[] column = [at.R(516), at.R(554), at.R(594), at.R(632)];
        string[] heads = ["Base", mon.ClassicTraining ? "DV" : "IV", mon.ClassicTraining ? "Exp" : "EV", "Stat"];
        for (var i = 0; i < 4; i++) a.Say(heads[i], column[i], 130, t.Label, SKTextAlign.Right);
        var follows = mon.Fields?.StatNature ?? mon.Nature;
        var (up, down) = (follows is { } n1 ? NatureFacts.Raised(n1) : null, follows is { } n2 ? NatureFacts.Lowered(n2) : null);
        int Of(IReadOnlyList<int> list, int i) => i < list.Count ? list[i] : 0;
        static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < 6; i++)
        {
            var y = 147 + i * 18f;
            if (i % 2 == 0) Strip(a, at, y - 9, 18, t.Dark);
            // Its base, as a length behind its name.
            var left = at.X(y, 1);
            var most = column[0] - ChipArt.Measure("000") - 6;
            var end = left + 26 + (most - left - 26) * MathF.Min(1, Of(mon.BaseStats, i) / 160f);
            a.Plate([new(at.X(y + 8) + 1, y + 8), new(at.X(y) + 1, y), new(at.X(y - 8) + 1, y - 8), new(end - 5, y - 8), new(end, y + 8)], new(t.ColdTop, t.ColdBottom, null, 0));
            var tone = up == i ? Raised : down == i ? Lowered : PksmPaint.Mix(t.ColdInk, t.ColdTop, 0.15f);
            a.Say(Caps[i], at.X(y, 10), y, tone);
            if (up == i || down == i) a.Glyph(up == i ? DialArt.Up : DialArt.Down, at.X(y, 14) + ChipArt.Measure(Caps[i]), y - 1, tone);
            var (iv, ev) = (Of(mon.IVs, i), Of(mon.EVs, i));
            a.Say(N(Of(mon.BaseStats, i)), column[0], y, PksmPaint.Mix(t.Value, t.Label, 0.2f), SKTextAlign.Right);
            a.Say(N(iv), column[1], y, iv >= mon.Caps.IvMax ? t.Best : t.Value, SKTextAlign.Right);
            a.Say(N(ev), column[2], y, ev == 0 ? t.Faint : t.Value, SKTextAlign.Right);
            a.Say(N(mon.Stats[i]), column[3], y, t.Rim, SKTextAlign.Right);
        }
        a.Plate(DialArt.Bent(at, 5, at.R(637), 247, 267), DialPlate.Cold);
        a.Say("Total", at.X(257, 12), 257, t.ColdInk);
        foreach (var (x, v) in new[] { (column[0], mon.BaseTotal), (column[1], mon.IvTotal), (column[2], mon.EvTotal), (column[3], mon.Stats.Sum()) })
            if (v <= 9999 || x != column[2]) a.Say(N(v), x, 257, t.ColdInk, SKTextAlign.Right);
        if (mon.HiddenPowerType is { } hidden)
        {
            a.Say("Hidden Power", at.X(283, 10), 283, t.Label);
            a.TypeTag(hidden, at.X(283, 18) + ChipArt.Measure("Hidden Power"), 276);
        }
        else if (mon.TeraType is { } tera && TypeFacts.IsValid(tera))
        {
            a.Say("Tera", at.X(283, 10), 283, t.Label);
            a.TypeTag(tera, at.X(283, 18) + ChipArt.Measure("Tera"), 276);
        }
        if (mon.ClassicTraining || mon.IVs.Count != 6) return;
        a.Say("IVs", at.R(580), 283, t.Label, SKTextAlign.Right);
        a.Stars(at.R(588), 278, IvRank.Stars(mon.IVs));
    }

    private static void Moves(ChipArt a, Dial at, MonSummary mon)
    {
        var t = DialTone.Current;
        if (mon.Moves.Count == 0)
        {
            a.Say(mon.IsEgg ? "Once it hatches" : "None", (at.X(200) + at.Width) / 2, 200, t.Faint, SKTextAlign.Center);
            return;
        }
        float[] column = [at.R(572), at.R(604), at.R(632)];
        foreach (var (x, text) in new[] { (column[0], "Power"), (column[1], "Acc"), (column[2], "PP") }) a.Say(text, x, 130, t.Label, SKTextAlign.Right);
        var verdicts = VerdictsOf(mon);
        for (var i = 0; i < Math.Min(4, mon.Moves.Count); i++)
        {
            var move = mon.Moves[i];
            var c = InfoKit.TypeColor(move.Type).ToSKColor();
            var y = 139 + i * 40f;
            using var shape = DialArt.Path(DialArt.Bent(at, 6, at.R(636), y, y + 37, 4));
            a.Plate(shape, DialPlate.Flat(t.Dark));
            a.Canvas.Save();
            a.Canvas.ClipPath(shape, SKClipOperation.Intersect, !PixelArt.On);
            var left = at.X(y + 19, 6);
            a.MoveBeamsOf(yy => left + (yy - y - 19) * 0.33f, y - 14, y + 38, c);
            a.Canvas.Restore();
            a.Outline(shape, IsWrong(verdicts[i]) ? Wrong : PksmPaint.Mix(c, t.Panel, 0.2f), IsWrong(verdicts[i]) ? 1.6f : 1);
            a.Say(ChipArt.Fit(move.Name, column[0] - 26 - at.X(y + 11, 14)), at.X(y + 11, 14), y + 11, t.Rim);
            var end = a.TypeTag(move.Type, at.X(y + 26, 14), y + 19);
            a.Say(move.Category.ToString(), end + 6, y + 27, t.Value);
            foreach (var (x, text) in new[] { (column[0], InfoKit.Power(move.Power)), (column[1], InfoKit.Accuracy(move.Accuracy)), (column[2], move.PP.ToString(CultureInfo.InvariantCulture)) })
                a.Say(text, x, y + 11, t.Rim, SKTextAlign.Right);
            if (move.PP != move.MaxPP) a.Say($"of {move.MaxPP}", column[2], y + 27, t.Value, SKTextAlign.Right);
        }
    }

    private static void Origin(ChipArt a, Dial at, MonSummary mon, SKImage? hero, SKImage? logo)
    {
        var t = DialTone.Current;
        const float bottom = 186;
        if (hero is not null)
        {
            using var frame = DialArt.Path([.. Edge(at, bottom, 112), new DialPoint(at.Width + 2, 112), new DialPoint(at.Width + 2, bottom)]);
            a.Canvas.Save();
            a.Canvas.ClipPath(frame, SKClipOperation.Intersect, !PixelArt.On);
            var w = MathF.Max(at.Width - at.X(166) + 6, 74f * hero.Width / hero.Height);
            var h = w * hero.Height / hero.Width;
            a.Canvas.DrawImage(hero, SKRect.Create(at.Width - w, 112 + (74 - h) * 0.3f, w, h), ChipArt.Soft);
            a.Canvas.Restore();
        }
        if (logo is not null)
        {
            var k = MathF.Min(50f / logo.Height, 96f / logo.Width);
            a.Canvas.DrawImage(logo, SKRect.Create(at.R(632) - logo.Width * k, 156 - logo.Height * k / 2, logo.Width * k, logo.Height * k), ChipArt.Soft);
        }
        if (hero is not null || logo is not null) Strip(a, at, bottom, 1, t.Edge);

        var rows = new List<(string Label, string Value)>();
        if (mon.Met is { } met)
        {
            rows.Add((met.WasEgg ? "Hatched" : "Met", met.MetLocationName.Length > 0 ? met.MetLocationName : "-"));
            var day = Day(met.MetDate);
            if (!met.WasEgg && met.MetLevel > 0) rows.Add(("Level", day is null ? $"{met.MetLevel}" : $"{met.MetLevel}, on {day}"));
            else if (day is not null) rows.Add(("Date", day));
            if (met.WasEgg && met.EggLocationName.Length > 0) rows.Add(("Egg from", met.EggLocationName));
            if (hero is null && logo is null && met.VersionName.Length > 0) rows.Add(("Game", met.VersionName));
        }
        rows.Add(("Ball", mon.BallName.Length > 0 ? mon.BallName : "-"));
        rows.Add(("Trainer", mon.OriginalTrainer.Length > 0 ? mon.OriginalTrainer : "-"));
        if (mon.TrainerId is not null && mon.Met?.Ids is { } ids) rows.Add(("ID", mon.SecretId is null ? ids.TidText : $"{ids.TidText} / {ids.SidText}"));
        if (mon.Met is { LanguageName.Length: > 0 } spoken) rows.Add(("Language", spoken.LanguageName));
        if (mon.RibbonCount + mon.MarkCount is > 0 and var awards) rows.Add(("Ribbons", awards.ToString(CultureInfo.InvariantCulture)));
        var from = hero is null && logo is null ? 134f : 198f;
        for (var i = 0; i < rows.Count && from + i * 17 < 297; i++)
        {
            var y = from + i * 17;
            Row(a, at, y, rows[i].Label, rows[i].Value, dark: false);
            if (i < rows.Count - 1 && y + 17 < 297) a.Fade(at.X(y, 6), at.R(636), y + 8);
        }
    }

    private static IEnumerable<DialPoint> Edge(Dial at, float from, float to)
    {
        for (var y = from; y > to; y -= 6) yield return new(at.X(y) + 1, y);
        yield return new(at.X(to) + 1, to);
    }

    private static string? Day(string date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString(day.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture) : null;

    private static void Legality(ChipArt a, Dial at, MonSummary mon, bool pending)
    {
        var t = DialTone.Current;
        var middle = (at.X(200) + at.Width) / 2;
        if (mon.Legal is null)
        {
            a.Say(pending ? "Checking..." : "Can't be checked on a ROM hack", middle, 200, t.Faint, SKTextAlign.Center);
            return;
        }
        var checks = mon.LegalityChecks ?? [];
        var y = 134f;
        var column = at.PanelX + 84;
        // What is wrong comes first, with its reason; what is fine only needs its tick.
        foreach (var check in checks.Where(c => c.Judgement != LegalityJudgement.Valid))
        {
            var wrong = check.Judgement == LegalityJudgement.Invalid;
            var lines = Wrap(string.Join(" ", check.Reasons), at.R(634) - at.X(y + 17, 26)).Take(2).ToList();
            var h = 18 + 15 * lines.Count;
            if (y - 12 + h > 296) break;
            if (wrong) Strip(a, at, y - 11, h, t.Light ? new SKColor(0xF4, 0xCE, 0xD2) : new SKColor(74, 18, 46));
            var ink = wrong ? Pksm.Signal(new(255, 190, 190), new(0x96, 0x20, 0x30)) : Pksm.Signal(new(255, 170, 104), new(0xA8, 0x48, 0x0C));
            a.Glyph(wrong ? DialArt.Cross : DialArt.Mind, at.X(y, wrong ? 12 : 14), y - (wrong ? 3 : 4), ink);
            a.Say(check.Name, at.X(y, 26), y, t.Rim);
            for (var i = 0; i < lines.Count; i++) a.Say(lines[i], at.X(y + 16 + 15 * i, 26), y + 16 + 15 * i, ink);
            y += h + 2;
        }
        if (checks.Count == 0 && mon.Legal == false)
        {
            foreach (var line in mon.LegalityLines.SelectMany(l => Wrap(l, at.R(634) - at.X(y, 12))).Take(9))
            {
                a.Say(line, at.X(y, 12), y, t.Value);
                y += 17;
            }
            return;
        }
        var good = checks.Where(c => c.Judgement == LegalityJudgement.Valid).ToList();
        // Spread over the page while there is room for it.
        var single = good.Count * 17 <= 296 - y;
        var rows = single ? good.Count : (good.Count + 1) / 2;
        var pitch = rows == 0 ? 17 : Math.Clamp((298 - y) / rows, 17, 31);
        for (var i = 0; i < good.Count; i++)
        {
            var (row, second) = single ? (i, false) : (i / 2, i % 2 == 1);
            var line = y + row * pitch;
            if (line > 298) break;
            var x = second ? at.R(556) : at.X(line, 12);
            a.Glyph(DialArt.Tick, x, line - 3, Pksm.Legal);
            a.Say(good[i].Name, x + 14, line, t.Label);
            if (single && good[i].Reasons.Count > 0) a.Say(ChipArt.Fit(good[i].Reasons[0], at.R(634) - column), column, line, t.Value);
            if (!second && row < rows - 1) a.Fade(at.X(line + pitch / 2, 6), at.R(636), line + pitch / 2);
        }
    }

    internal static IEnumerable<string> Wrap(string text, float room)
    {
        var line = "";
        foreach (var word in text.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && ChipArt.Measure(longer) > room) { yield return line; line = word; }
            else line = longer;
        }
        if (line.Length > 0) yield return line;
    }

    // ── The key bar ────────────────────────────────────────────────────────

    private void PaintKeys(ChipArt a, Dial at, SaveScene s, double battery, bool low) =>
        PaintKeys(a, at, s.Keys, s.Trainer, s.Time, s.Menu is not null || s.Fan is not null, battery, low);

    /// <param name="told">What stands after the name says what the cursor is on, rather than the time played.</param>
    private void PaintKeys(ChipArt a, Dial at, IReadOnlyList<(string Key, string Text)> keys, string who, string? after, bool told, double battery, bool low, bool bad = false)
    {
        _keyHits.Clear();
        KeyBar(a, at, keys, who, after, told, battery, low, _keyHits, bad);
    }

    /// <param name="bad">What is told is why something can't be.</param>
    /// <param name="hits">Gets each key's place. One that goes two ways has two, its first half told by an index of -1.</param>
    internal static void KeyBar(ChipArt a, Dial at, IReadOnlyList<(string Key, string Text)> keys, string who, string? after, bool told, double battery, bool low,
        List<(SKRect Where, DialHit Hit)> hits, bool bad = false)
    {
        var t = DialTone.Current;
        var y = at.Foot;
        a.Rect(0, y, at.Width + 1, y + 40, t.Foot);
        a.Rect(0, y, at.Width + 1, y + 1, t.FootLine);
        var x = at.Width - 10;
        for (var i = keys.Count - 1; i >= 0; i--)
        {
            var (key, text) = keys[i];
            var right = x;
            x -= ChipArt.Measure(text);
            a.Text(text, x, y + 15, t.Value);
            x -= 14;
            var middle = x;
            if (key is "◀▶" or "▲▼")
            {
                a.Key(key[1..], x, y + 14, t.Key);
                middle -= 11.5f;
                x -= 23;
                a.Key(key[..1], x, y + 14, t.Key);
            }
            else a.Key(key, x, y + 14, t.Key);
            var both = key is "LR" or "◀▶" or "▲▼";
            if (both) hits.Add((new(x - 13, y - 2, middle, y + 40), new("key:" + key, -1)));
            hits.Add((new(both ? middle : x - 13, y - 2, right + 8, y + 40), new("key:" + key, 0)));
            x -= 18;
        }
        var (bx, by) = (11f, y + 10);
        a.Rect(bx + 1, by, bx + 15, by + 1, t.Label);
        a.Rect(bx + 1, by + 8, bx + 15, by + 9, t.Label);
        a.Rect(bx, by + 1, bx + 1, by + 8, t.Label);
        a.Rect(bx + 15, by + 1, bx + 16, by + 8, t.Label);
        a.Rect(bx + 16, by + 3, bx + 17, by + 6, t.Label);
        a.Rect(bx + 2, by + 2, bx + 2 + MathF.Max(1, ChipArt.Round(12 * (float)battery)), by + 7, low ? new SKColor(0xF0, 0x68, 0x68) : new SKColor(0x5A, 0xD8, 0x8C));
        var name = ChipArt.Fit(who, MathF.Max(30, x - 60));
        a.Text(name, 38, y + 15, t.Rim);
        var next = 46 + ChipArt.Measure(name);
        if (after is { Length: > 0 } time)
        {
            if (told) time = ChipArt.Fit(time, MathF.Max(0, x - 8 - next));
            if (next + ChipArt.Measure(time) < x - 7) a.Text(time, next, y + 15, bad ? Pksm.Signal(new(255, 138, 142), new(0xB0, 0x20, 0x34)) : told ? PksmPaint.Mix(t.Label, t.Value, 0.45f) : t.Label);
        }
    }

    // ── The artist's small art ─────────────────────────────────────────────

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKImage?> Assets = new(StringComparer.Ordinal);
    private static SKImage? Art(string name) => Asset($"ui/art/{name}.png");
    private static SKImage? Tab(string name) => Asset($"ui/design/{name}.png");

    /// <summary>Loads the small art of the page's first drawing ahead of it. Any thread.</summary>
    internal static void WarmArt()
    {
        foreach (var name in TabArt) Tab(name);
        foreach (var name in new[] { "card", "boxes", "batch" }) Art(name);
        ChipArt.IconImage("cry");
        Kit.WarmKeys("-", "+", "LR", "A", "B", "X", "Y");
    }

    /// <summary>An icon by the name the menus give it.</summary>
    internal static SKImage? Picture(string icon) => icon.Contains('_') ? Asset($"ui/pksm/{icon}.png") : Art(icon);

    private static SKImage? Asset(string path)
    {
        if (Assets.TryGetValue(path, out var known)) return known;
        SKImage? image = null;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync(path).GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or Java.IO.IOException) { }
        return Assets.GetOrAdd(path, image);
    }
}
