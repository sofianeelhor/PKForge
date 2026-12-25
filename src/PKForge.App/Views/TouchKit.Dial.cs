using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What the save page's painter does for the pages made for two thumbs: the same cells and the same pictures, on their bends.</summary>
internal sealed partial class SaveDial
{
    /// <summary>Paints with this painter on a page of the kit: what still loads is painted again there once it is in.</summary>
    internal void On(TouchArt a, Action paint)
    {
        var was = (_keeping, _lacks);
        (_keeping, _lacks) = (true, false);
        try { paint(); }
        finally
        {
            if (_lacks) a.Board.Waits();
            (_keeping, _lacks) = was;
        }
    }

    /// <summary>A picture this painter waited for is in since it was last asked.</summary>
    internal bool HasArrived()
    {
        var was = _arrived;
        _arrived = false;
        return was;
    }

    /// <summary>Where the cells of a page for the fingers stand.</summary>
    internal static Dial Touching(TouchPage p, float left, float right, float card, float top, float bottom) =>
        new(p.Chip) { CellsLeft = left, CellsRight = right, PanelX = card - 26, WallTop = top, WallBottom = bottom, Touch = true };

    internal void TouchCells(TouchArt a, Dial at, EditScene s) => On(a, () => Cells(a.A, at, s));

    internal void TouchCell(TouchArt a, Dial at, EditScene s, EditCell x, bool on) => On(a, () => Cell(a.A, at, s, x, on));

    /// <summary>A Pokémon's large picture, whole pixels to its own, as large as a room takes it: its feet at a height.</summary>
    /// <returns>Where its middle is, where its feet are and how large it is, as <see cref="ChipArt.Picture"/> takes them; null while it loads.</returns>
    internal (float X, float Foot, float Step)? Stand(TouchArt a, SpriteLook look, float cx, float foot, float wide, float tall, bool egg = false, bool draw = true, SKPaint? shade = null)
    {
        if (egg)
        {
            var side = MathF.Min(wide, tall * 66 / 77);
            if (draw) EggSprite.Draw(a.A.Canvas, SKRect.Create(cx - side / 2, foot - side * 77 / 66, side, side * 77 / 66));
            return null;
        }
        (float, float, float)? stood = null;
        On(a, () =>
        {
            if (!sprites.TryGetShowdownFront(look, Redraw, out var sprite)) { _lacks = true; return; }
            sprite ??= sprites.GetSprite(look);
            if (sprite is null) { _lacks = true; sprites.Warm(look, Redraw); return; }
            var from = ChipArt.Bounds(sprite);
            var u = a.P.Unit;
            // Whole screen pixels to one of its own, on any screen.
            var most = MathF.Min(wide / from.Width, tall / from.Height) * u;
            var step = MathF.Min(most >= 1 ? MathF.Floor(most) : most, MathF.Round(6 * u / 3)) * 3 / u;
            if (draw) a.A.Picture(SpriteImages.Of(sprite), from, cx, foot, step, standing: true, shade);
            stood = (cx, foot, step);
        });
        return stood;
    }

    /// <summary>A Pokémon as the boxes show it, its middle on a point.</summary>
    internal void Small(TouchArt a, SpriteLook look, float x, float y, SKPaint? shade = null) => On(a, () => TileMon(a.A, look, x, y, shade));

    /// <summary>An item's picture, <paramref name="most"/> units wide at most.</summary>
    internal void Thing(TouchArt a, string item, float x, float y, float most) => On(a, () =>
    {
        if (ChipItems.Of(item, Redraw) is not { } art) { _lacks = true; return; }
        var u = a.P.Unit;
        var step = MathF.Max(1, MathF.Floor(most * u / Math.Max(art.Drawn.Width, art.Drawn.Height))) * 3 / u;
        a.A.Picture(art.Image, art.Drawn, x, y, MathF.Min(step, 8), standing: false);
    });

    // ── The card of a window ───────────────────────────────────────────────

    /// <summary>Where a card's content may go.</summary>
    /// <param name="Left">Its left side on the wheels' middle line.</param>
    /// <param name="Wheel">A wheel stands at its right.</param>
    /// <param name="Foot">What is under this height is taken by plates.</param>
    /// <param name="After">Where the tabs over the middle end.</param>
    /// <param name="Named">The name and the verdict stand over the middle already.</param>
    internal readonly record struct CardRoom(float Left, bool Wheel, float Foot, bool Named = false, float After = 0);

    /// <summary>
    /// Who or what the page is about, at the right: its name, its picture as large as there is room for, and under it
    /// all that is said of it. Returns where a Pokémon stands, for whoever moves it on.
    /// </summary>
    /// <param name="told">What there is to say of what is chosen, or what was just done.</param>
    internal (float X, float Foot, float Step)? TouchCard(TouchArt a, EditScene s, CardRoom room, string told, SKColor ink, Action? check, bool bare = false)
    {
        var t = DialTone.Current;
        var (p, d) = (a.P, a.A);
        float L(float y, float k = 0) => room.Left + p.E(y) + k;
        float R(float y, float k = 0) => (room.Wheel ? p.Before(y, 8) : p.Width - 8) - k;
        var narrow = R(p.Cy, 12) - L(p.Cy, 14);

        // What is said, line by line, from its foot up: that says how high it begins.
        var notes = s.Note.Length == 0 ? [] : s.Note.Split('\n').SelectMany(l => Wrap(l, narrow)).Take(9).ToList();
        var said = told.Length == 0 ? [] : Wrap(told, narrow).Take(4).ToList();
        var groups = s.Groups.Sum(g => 17 + (g.Types.Count + 2) / 3 * 17f);
        var tall = (notes.Count > 0 ? notes.Count * 15 + 6 : 0) + (said.Count > 0 ? said.Count * 15 + 6 : 0) + s.Facts.Count * 18 + (s.Changes.Count > 0 ? s.Changes.Count * 21 + 4 : 0) + groups
            + (s.Power is null ? 0 : 42) + (s.Preview is null ? 0 : 20);
        var someone = s.Look is { Species: > 0 } || s.IsEgg;
        var shows = someone || s.Item is not null || Drawn(s) || s.Preview is not null || s.Flavors is not null;
        var top = MathF.Round(Math.Clamp(room.Foot - tall - 14, shows ? 112 : 46, tall == 0 ? p.Height : shows ? p.Height * (s.Preview is not null ? 0.86f : 0.68f) : 46));
        IReadOnlyList<SKColor> types = s.IsEgg ? NoTypes : [.. s.Types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor())];
        if (types.Count > 0)
        {
            d.Canvas.Save();
            using var sight = DialArt.Path(TouchPage.Band(y => L(y), y => room.Wheel ? p.Before(y, 0) : p.Width + 2, -2, top, 0));
            d.Canvas.ClipPath(sight);
            d.HeadBeamsOf(y => L(y), -14, top, types, 0);
            d.Canvas.Restore();
        }
        (float, float, float)? stood = null;
        var middle = (L((40 + top) / 2) + R((40 + top) / 2)) / 2;
        var (wide, high) = (R(top - 20) - L(top - 20) - 16, top - 46);
        if (s.Preview is { } preview) On(a, () => Previews(d, preview, y => L(y, 10), y => R(y, 8), 44, top - 8));
        else if (s.Flavors is { } flavors) Tastes(d, middle, (52 + top) / 2 + 2, MathF.Min(56, (top - 90) / 2), flavors);
        else if (someone) stood = Stand(a, s.Look ?? default, middle + (types.Count > 0 ? 18 : 0), tall == 0 ? MathF.Min(top - 3, p.Height * 0.78f) : top - 3, wide - (types.Count > 0 ? 40 : 0), high, s.IsEgg, draw: !bare);
        else if (s.Item is { } item) Thing(a, item, middle, (44 + top) / 2, MathF.Min(84, high));
        else if (Drawn(s)) Icon(d, s.Emblem!, middle, (44 + top) / 2, s.EmblemInk!.Value, high > 90 ? 4 : 2.6667f);
        if (tall > 0) a.Panel(top, room.Wheel, room.Left);
        if (s.Name.Length > 0 && !room.Named) a.NamePlate(s.Name, MathF.Max(room.Left + 10, room.After + 10 - p.E(36)), R(20) - MathF.Max(L(20, 10), room.After) - 4);
        var row = room.Named ? 9 : 42;
        var x = L(row + 7, room.Named ? 14 : 22);
        if (!s.IsEgg) foreach (var type in s.Types.Where(TypeFacts.IsValid).Take(2)) x = d.TypeTag(type, x, row) + 4;
        if (!room.Named && (s.Legal is not null || s.Pending)) a.Verdict(L(76, 18), 62, s.Legal, s.Legal is null ? null : check);
        if (tall == 0) return stood;

        var y0 = top + 16f;
        if (s.Preview is { } box)
        {
            d.Text(box.Count, R(y0, 10), y0, t.Label, align: SKTextAlign.Right);
            y0 += 20;
        }
        foreach (var line in said) { d.Text(line, L(y0, 14), y0, ink, shade: t.Shade); y0 += 15; }
        if (said.Count > 0) y0 += 6;
        foreach (var line in notes) { d.Text(line, L(y0, 14), y0, t.Value); y0 += 15; }
        if (notes.Count > 0) y0 += 6;
        if (s.Facts.Count > 0) y0 = a.Facts(s.Facts, y0 - 9, 18, room.Wheel, room.Left) + 9;
        foreach (var (who, name, before, after) in s.Changes)
        {
            var from = L(y0, 12);
            if (who is { } face) { Small(a, face, from + 12, y0); from += 29; }
            var end = R(y0, 10);
            var same = before == after;
            d.Text(ChipArt.Fit(after, 70), end, y0, same ? t.Label : t.Best, align: SKTextAlign.Right);
            end -= MathF.Min(70, ChipArt.Measure(after)) + 6;
            if (!same)
            {
                d.Glyph(Arrowhead, end - 4, y0 - 3, t.Label);
                end -= 9;
                d.Text(ChipArt.Fit(before, 60), end, y0, t.Value, align: SKTextAlign.Right);
                end -= MathF.Min(60, ChipArt.Measure(before)) + 6;
            }
            d.Text(ChipArt.Fit(name, end - from), from, y0, who is null ? t.Label : t.Rim);
            y0 += 21;
        }
        if (s.Changes.Count > 0) y0 += 4;
        foreach (var group in s.Groups)
        {
            d.Text(group.Name, L(y0, 14), y0, t.Label);
            y0 += 11;
            for (var i = 0; i < group.Types.Count; i++) d.TypeTag(group.Types[i], L(y0 + i / 3 * 17 + 7, 14) + i % 3 * 57, y0 + i / 3 * 17);
            y0 += 6 + (group.Types.Count + 2) / 3 * 17;
        }
        if (s.Power is not { } power) return stood;
        d.Text("Hidden Power", L(y0, 14), y0, t.Label);
        if (TypeFacts.IsValid(power.Type)) d.TypeTag(power.Type, L(y0, 100), y0 - 7);
        else d.Text("-", L(y0, 100), y0, t.Faint);
        if (power.Stars < 0) return stood;
        d.Text("Potential", L(y0 + 20, 14), y0 + 20, t.Label);
        d.Stars(L(y0 + 20, 100), y0 + 16, power.Stars);
        return stood;
    }

    // The window's own icon says nothing here that its title doesn't: only a thing's own picture, in its colour, is worth the room.
    private static bool Drawn(EditScene s) => s is { Emblem: not null, EmblemInk: not null };

    private void Previews(ChipArt a, DialPreview preview, Func<float, float> left, Func<float, float> right, float top, float bottom)
    {
        // A box keeps its own shape: six across, five down.
        var middle = (top + bottom) / 2;
        var tall = MathF.Min(bottom - top, (right(middle) - left(middle)) / 1.35f);
        (top, bottom) = (middle - tall / 2, middle + tall / 2);
        var wide = MathF.Min(right(middle) - left(middle), (bottom - top) * 1.45f);
        var aside = (right(middle) - left(middle) - wide) / 2;
        using var body = DialArt.Path(TouchPage.Band(y => left(y) + aside, y => left(y) + aside + wide, top, bottom, 3));
        a.Plate(body, DialPlate.Flat(DialTone.Current.Panel), shadow: true);
        Wallpaper(a, preview.Wall, body);
        Inside(a, preview.Mons, y => left(y) + aside + 6, y => left(y) + aside + wide - 4, top + 5, bottom - 3, bottom - top > 150 ? 3 : 2);
        a.Outline(body, DialTone.Current.Edge, 1.2f);
    }

    /// <summary>Which numbers a cell being turned holds: what it is, and between what.</summary>
    internal static (int Now, int Least, int Most)? NumberIn(IReadOnlyList<EditCell> cells, EditCell cell)
    {
        if (cell.Kind == EditKind.Number && int.TryParse(cell.Key.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var stat) && cells.FirstOrDefault(c => c.Kind == EditKind.Stat && c.Numbers[0] == stat) is { } row)
            return cell.Key.StartsWith("iv", StringComparison.Ordinal) ? (row.Numbers[1], 0, row.Numbers[2]) : (row.Numbers[3], 0, row.Numbers[4]);
        if (cell.Numbers.Count == 0) return null;
        return cell.Kind == EditKind.Bar ? (cell.Numbers[0], 0, 255) : (cell.Numbers[0], 1, Math.Max(999, cell.Numbers[0]));
    }
}
