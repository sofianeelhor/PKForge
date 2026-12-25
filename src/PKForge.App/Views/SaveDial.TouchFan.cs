using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The disc's two other faces for two thumbs: the save's own things, and the tools. Every tile is in sight and one
/// touch opens it; a group's name stands in the dark of the disc beside its rows. What is done with the save file
/// itself is on the wheel under the right thumb.
/// </summary>
internal sealed partial class SaveDial
{
    private TouchWheel? _fileWheel;

    /// <summary>A tile with its place in the fan, and how much of its row it asks for.</summary>
    private readonly record struct FanTile(DialTile Tile, int Group, int Index, float Share)
    {
        // The disc has short words for its narrow places; there is room here.
        public string Word => Tile.Short is "Boxes" or "Close" ? Tile.Title : Tile.Short;
    }

    /// <summary>One line of tiles: a piece for each group on it, as wide as its share.</summary>
    private sealed record FanLine(IReadOnlyList<IReadOnlyList<FanTile>> Pieces, float Weight);

    /// <param name="open">What a touch on a tile does: its group, its place in it.</param>
    /// <param name="turn">Another side of the disc: 0 the boxes, 1 the trainer, 2 the tools.</param>
    /// <param name="back">The way back to the boxes.</param>
    /// <param name="aimed">A pad moves the cursor: the tile it is on is lit.</param>
    internal void TouchFan(TouchArt a, DialFan fan, Action<int, int> open, Action<int> turn, Action back, bool aimed = false)
    {
        var p = a.P;
        a.Ground();
        var file = fan.Face != 1 ? [] : Enumerable.Range(0, fan.Groups.Count).Where(i => fan.Groups[i].Name is "File" or "Advanced").ToList();
        var shown = Enumerable.Range(0, fan.Groups.Count).Except(file).ToList();
        var lines = fan.Face == 1 ? TrainerLines(fan, shown) : ToolLines(fan, shown);
        var on = aimed ? (fan.Group, fan.Tile) : (-1, -1);
        a.Layer("fan", (fan.Face, fan.Groups, fan.Facts, fan.Name, fan.Time, fan.Money, on), b => PaintLines(b, fan, lines, on, open));
        a.Hub(fan.Face, turn);
        a.Back(back);
        if (file.Count == 0) return;
        List<(DialTile Tile, int Group, int Index)> deeds = [.. file.SelectMany(g => fan.Groups[g].Tiles.Select((tile, i) => (tile, g, i))).OrderBy(d => d.tile.Short == "Close" ? 1 : 0)];
        (_fileWheel ??= new("file", true)).Paint(a, [.. deeds.Select(d => new TouchSlice(
            d.Tile.Short == "Close" ? d.Tile.Title : d.Tile.Value.Length > 0 ? $"{d.Tile.Short} {d.Tile.Value}" : d.Tile.Short,
            d.Tile.Icon, () => open(d.Group, d.Index), on == (d.Group, d.Index) ? TouchLook.Lit : TouchLook.Cold))], "file");
    }

    // The card and the Pokédex first, larger; what else the trainer has under them. The bag and the world share a line while they are few.
    private static List<FanLine> TrainerLines(DialFan fan, IReadOnlyList<int> shown)
    {
        var lines = new List<FanLine>();
        for (var at = 0; at < shown.Count; at++)
        {
            var g = shown[at];
            List<FanTile> tiles = [.. fan.Groups[g].Tiles.Select((tile, i) => new FanTile(tile, g, i, 1))];
            if (fan.Groups[g].Name == "Trainer")
            {
                List<FanTile> first = [.. tiles.Where(t => t.Tile.Short is "Card" or "Pokédex").Select(t => t with { Share = t.Tile.Short == "Card" ? 61 : 39 })];
                List<FanTile> rest = [.. tiles.Except(first.Select(t => t with { Share = 1 }))];
                if (first.Count > 0) lines.Add(new([first], 116));
                Split(lines, rest, 4, 84);
            }
            else if (at + 1 < shown.Count && fan.Groups[g].Name == "Items" && tiles.Count + fan.Groups[shown[at + 1]].Tiles.Count <= 4)
            {
                var next = shown[++at];
                lines.Add(new([tiles, [.. fan.Groups[next].Tiles.Select((tile, i) => new FanTile(tile, next, i, 1))]], 110));
            }
            else Split(lines, tiles, 4, 100);
        }
        return lines;
    }

    // Each tool as wide as its word.
    private static List<FanLine> ToolLines(DialFan fan, IReadOnlyList<int> shown)
    {
        var lines = new List<FanLine>();
        foreach (var g in shown)
        {
            var name = fan.Groups[g].Name;
            List<FanTile> tiles = [.. fan.Groups[g].Tiles.Select((tile, i) => new FanTile(tile, g, i, 1))];
            lines.Add(new([[.. tiles.Count > 4 ? tiles : tiles.Select(t => t with { Share = ChipArt.Measure(t.Word, 24) + 60 })]], name switch { "Organize" => 62, "Add" => 64, "Check" => 53, _ => 46 }));
        }
        return lines;
    }

    private static void Split(List<FanLine> lines, IReadOnlyList<FanTile> tiles, int most, float weight)
    {
        if (tiles.Count == 0) return;
        var rows = (tiles.Count + most - 1) / most;
        // Even lines: five are three and two, not four and one.
        for (var (row, at) = (0, 0); row < rows; row++)
        {
            var count = (tiles.Count - at + rows - row - 1) / (rows - row);
            lines.Add(new([[.. tiles.Skip(at).Take(count)]], rows > 1 ? weight * 0.72f : weight));
            at += count;
        }
    }

    private static void PaintLines(TouchArt a, DialFan fan, IReadOnlyList<FanLine> lines, (int, int) on, Action<int, int> open)
    {
        const float gap = TouchPage.Gap, beside = 17;
        var (p, t) = (a.P, DialTone.Current);
        float Left(float y) => p.Rim - 16 + p.E(y);
        float Right(float y) => fan.Face == 1 ? p.Before(y, 10) : p.Width - 4 + p.E(y);
        a.A.Plate(TouchPage.Band(_ => -4, y => Left(y) - 4, -4, p.Height + 4, 0), DialPlate.Flat(t.Dark));
        // No line less than a finger, and the page's height shared by what each asks.
        var room = p.Height - 7 - gap * (lines.Count - 1);
        var ask = lines.Sum(l => l.Weight);
        var tall = lines.Select(l => MathF.Max(TouchPage.Finger, l.Weight * room / ask)).ToList();
        var over = tall.Sum() - room;
        var slack = tall.Sum(h => h - TouchPage.Finger);
        if (over > 0.5f && slack > 0) tall = [.. tall.Select(h => h - (h - TouchPage.Finger) * MathF.Min(1, over / slack))];
        var y0 = 3f;
        var heads = new Dictionary<int, List<float>>();
        for (var i = 0; i < lines.Count; i++)
        {
            var (top, bottom) = (y0, y0 + tall[i]);
            var pieces = lines[i].Pieces;
            var between = pieces.Count - 1;
            // A second group on the line begins after its name, written upwards.
            var share = pieces.Select(x => x.Sum(q => q.Share)).ToList();
            var from = 0f;
            for (var j = 0; j < pieces.Count; j++)
            {
                var (u0, u1, k) = (from / share.Sum(), (from + share[j]) / share.Sum(), j);
                from += share[j];
                float PieceLeft(float y) => Left(y) + (Right(y) - Left(y) - between * beside) * u0 + k * beside;
                float PieceRight(float y) => Left(y) + (Right(y) - Left(y) - between * beside) * u1 + k * beside;
                var g = pieces[j][0].Group;
                if (j == 0) (heads.TryGetValue(g, out var rows) ? rows : heads[g] = []).Add((top + bottom) / 2);
                else Upwards(a.A, fan.Groups[g].Name, PieceLeft((top + bottom) / 2) - beside / 2 + 0.5f, (top + bottom) / 2);
                Tiles(a, fan, pieces[j], PieceLeft, PieceRight, top, bottom, on, open);
            }
            y0 = bottom + gap;
        }
        // Beside its rows, where neither the way back nor the disc's own plates stand.
        var hub = p.Height < 420 ? (Top: 76f, Bottom: 284f) : (Top: p.Cy - 111, Bottom: p.Cy + 109);
        foreach (var (g, rows) in heads)
        {
            var name = fan.Groups[g].Name;
            float End(float y) => MathF.Min(Left(y - 6), Left(y + 6)) - 9;
            bool Free(float y) => End(y) - ChipArt.Measure(name) >= 50 || y > 52 && y < hub.Top - 8 || y > hub.Bottom + 8;
            var middle = (rows[0] + rows[^1]) / 2;
            float[] places = [middle, .. rows, middle - 14, middle + 14, 60];
            var at = places.FirstOrDefault(Free, middle);
            a.A.Text(name, End(at), at, TouchArt.Soft, align: SKTextAlign.Right);
        }
    }

    private static void Upwards(ChipArt a, string text, float x, float y)
    {
        a.Canvas.Save();
        a.Canvas.RotateDegrees(-90, x, y);
        a.Text(text, x, y, TouchArt.Soft, align: SKTextAlign.Center, shade: DialTone.Current.Shade);
        a.Canvas.Restore();
    }

    private static void Tiles(TouchArt a, DialFan fan, IReadOnlyList<FanTile> tiles, Func<float, float> left, Func<float, float> right, float top, float bottom, (int, int) on, Action<int, int> open)
    {
        const float gap = TouchPage.Gap;
        var all = tiles.Sum(x => x.Share);
        var at = 0f;
        var (tall, m) = (bottom - top, (top + bottom) / 2);
        foreach (var x in tiles)
        {
            var (u0, u1) = (at / all, (at + x.Share) / all);
            at += x.Share;
            float L(float y) => left(y) + (right(y) - left(y) + gap) * u0;
            float R(float y) => left(y) + (right(y) - left(y) + gap) * u1 - gap;
            var shape = TouchPage.Band(L, R, top, bottom);
            var look = on == (x.Group, x.Index) ? TouchLook.Lit : TouchLook.Cold;
            a.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
            a.Hit(shape, () => open(x.Group, x.Index));
            var (ink, shade) = (TouchArt.InkOf(look), look == TouchLook.Lit ? Under : DialTone.Current.Shade);
            var (l, r) = (L(m), R(m));
            if (x.Tile.Short == "Card" && r - l > 200 && tall > 74) { Card(a, fan, x.Tile, L, R, top, bottom, ink, shade); continue; }
            var count = x.Tile.Short == "Boxes" ? Slashed(fan) : x.Tile.Value;
            var more = count.Length > 0 ? ChipArt.Measure(count) + 8 : 0;
            // Beside its icon when the word fits there large; else under it.
            var scale = tall >= 58 ? 3f : 5 / 3f;
            var side = 16 * scale + (scale > 2 ? 10 : 8);
            var wide = ChipArt.Measure(x.Word, 24);
            if (tall < 78 && side + wide + more + 10 > r - l && scale > 2) { scale = 5 / 3f; side = 16 * scale + 8; }
            if (tall < 78 && side + wide + more + 10 <= r - l && tiles.Count <= 4)
            {
                var from = (l + r - side - wide - more) / 2;
                Icon(a.A, x.Tile.Icon, from + 8 * scale, m, ink, scale);
                a.A.Text(x.Word, from + side, m, DialTone.Current.Rim, 24, shade: shade);
                if (more > 0) a.A.Text(count, from + side + wide + 8, m + 4, DialTone.Current.Best);
                continue;
            }
            var (word, size) = TouchArt.Sized(x.Word, r - l - 12, tall >= 78 ? 24 : 12);
            scale = tall >= 104 ? 3 : tall >= 78 ? 2.3333f : tall >= 56 ? 2 : 1.3333f;
            var pad = size > 12 ? 7 : 4;
            var stack = 16 * scale + pad + size * 0.75f;
            var y = m - stack / 2;
            float X(float v) => (L(v) + R(v)) / 2;
            Icon(a.A, x.Tile.Icon, X(m), y + 8 * scale, ink, scale);
            if (more > 0) a.A.Text(count, X(m) + 8 * scale + 7, y + 6, DialTone.Current.Best);
            a.A.Text(word, X(m), y + 16 * scale + pad + size * 0.375f, DialTone.Current.Rim, size, SKTextAlign.Center, shade);
        }
    }

    // "44 of 720" as a count beside a word.
    private static string Slashed(DialFan fan) => (fan.Facts ?? []).FirstOrDefault(f => f.Item1 == "All boxes").Item2?.Replace(" of ", "/", StringComparison.Ordinal) ?? "";

    /// <summary>The trainer's card, which tells on its own tile whose save it is.</summary>
    private static void Card(TouchArt a, DialFan fan, DialTile tile, Func<float, float> left, Func<float, float> right, float top, float bottom, SKColor ink, SKColor shade)
    {
        var (t, m) = (DialTone.Current, (top + bottom) / 2);
        var x = left(m) + 54;
        Icon(a.A, tile.Icon, x, m - 12, ink, 3);
        a.A.Text(tile.Short, x, m + 30, t.Rim, 24, SKTextAlign.Center, shade);
        var (from, until) = (x + 48, MathF.Min(right(top + 8), right(bottom - 8)) - 16);
        var time = fan.Time ?? "";
        var (name, size) = TouchArt.Sized(fan.Name, until - from - (time.Length > 0 ? ChipArt.Measure(time, 24) + 12 : 0));
        var y = top + 21;
        a.A.Text(name, from, y, t.Rim, size, shade: shade);
        if (time.Length > 0) a.A.Text(time, until, y, t.Rim, 24, SKTextAlign.Right, shade);
        List<(string Name, string Value)> facts = [];
        if (fan.Id is { } id) facts.Add(("ID", id));
        if (fan.Money is { } money) facts.Add(("Money", money));
        // What tells this save from another first.
        facts.AddRange((fan.Facts ?? []).OrderBy(f => f.Item1 switch { "Badges" => 0, "Last saved" => 1, _ => 2 }));
        y += 23;
        const float pitch = 17;
        foreach (var (what, value) in facts)
        {
            if (y > bottom - 9) break;
            a.A.Text(what, from, y, TouchArt.Soft);
            a.A.Text(ChipArt.Fit(value, until - from - ChipArt.Measure(what) - 10), until, y, t.Rim, align: SKTextAlign.Right);
            y += pitch;
        }
    }
}
