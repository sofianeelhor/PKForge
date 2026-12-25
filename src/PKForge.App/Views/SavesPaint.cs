using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The Saves section in the menus' language. At the left, a plate per save: its game's icon in the
/// dark cap, its name, who plays it, and its tags (hidden, snapshots, other versions). At the right,
/// the card: the game's name over its edge, the party as a roster of slanted portraits on their
/// type's colour, as a fighting game's character select, what the save holds at a glance, and where
/// the file lives. Drawn through the pixel grid, so it follows the Pixel / Smooth setting.
/// </summary>
internal static class SavesPaint
{
    public sealed record Row(string Name, string Sub, string Tag, DetectedSave Save);

    /// <summary>A party member; <paramref name="Type"/> its first type (0-based), null when unknown or an egg.</summary>
    public sealed record Member(SpriteLook Look, string Name, bool Egg, int? Type);

    public sealed record Fact(string Label, string Value);

    /// <param name="Party">Null while the save is read, or when it could not be: six empty seats.</param>
    /// <param name="Note">Said under the facts: that the save is being read, or could not be.</param>
    /// <param name="Lines">Where the file comes from and lives, at the card's foot.</param>
    public sealed record Card(string Title, IReadOnlyList<Member>? Party, IReadOnlyList<Fact> Facts, string? Note, IReadOnlyList<string> Lines);

    public const float RowDesign = 100f, ListDesignWidth = 1060f, CardDesignWidth = 760f;

    private const float Cap = 116f;
    private const float Slant = 30f, Gap = 8f, BandHeight = 34f;

    private static ColorTheme T => ColorTheme.Current;

    // ── The list ───────────────────────────────────────────────────────────

    /// <summary>One save in a 100-high design row.</summary>
    public static void PaintRow(SKCanvas c, SKRect r, Row row, bool selected, Action redraw)
    {
        var plate = MenuPaint.Plate(c, r, selected, cap: Cap);
        var cy = plate.MidY;
        var center = new SKPoint(plate.CapMidX, cy);
        if (AutopilotArt.Save(row.Save, redraw) is { } art) MenuPaint.CapArt(c, art, center, muted: false);
        else SummaryInk.Draw(c, HowToGetPaint.Roman(row.Save.Generation), center.X, SummaryInk.Center(cy, 40), 40,
            selected ? Pksm.Ink : T.Cyan, align: SKTextAlign.Center);

        var x = plate.TextLeft;
        var right = plate.TextRight;
        var subRight = right;
        if (row.Tag.Length > 0)
        {
            var tag = SummaryInk.Fit(row.Tag, 27, (right - x) * 0.55f);
            SummaryInk.Draw(c, tag, right, SummaryInk.Center(cy + 22, 27), 27, selected ? Pksm.Ink : T.Cyan, align: SKTextAlign.Right);
            subRight -= SummaryInk.Width(tag, 27) + 24;
        }

        // A long name gets smaller before it gets cut.
        var size = selected ? 40f : 38f;
        while (size > 30 && SummaryInk.Width(row.Name, size) > right - 8 - x) size -= 2;
        MenuPaint.Shadowed(c, SummaryInk.Fit(row.Name, size, right - 8 - x), x, SummaryInk.Center(cy - 18, size), size, Pksm.Ink);
        SummaryInk.Draw(c, SummaryInk.Fit(row.Sub, 27, subRight - 8 - x), x, SummaryInk.Center(cy + 22, 27), 27,
            selected ? Pksm.Ink : Pksm.InkSoft);
    }

    // ── The card ───────────────────────────────────────────────────────────

    /// <summary>The card beside the list; nothing when there is no save to show.</summary>
    public static void PaintCard(SKCanvas c, SKImageInfo info, Card? card, ISpriteService sprites, Action redraw)
    {
        c.Clear(SKColors.Transparent);
        if (card is null || info.Width <= 0) return;
        var unit = info.Width / CardDesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);
        var frame = new SKRect(14, 34, CardDesignWidth - 4, height - 4);
        MenuPaint.CardFill(c, frame);

        // The file at the card's foot, measured first: the portraits take the room the facts and
        // the file leave, the same on every save (room for two rows of facts and four lines).
        var lines = new List<(string Text, float Size, SKColor Color)>();
        for (var i = 0; i < card.Lines.Count; i++)
        {
            var size = i == 0 ? 30f : 27f;
            foreach (var line in SummaryInk.Wrap(card.Lines[i], size, frame.Width - 48).Take(2))
                lines.Add((line, size, i == 0 ? Pksm.Ink : Pksm.InkSoft));
        }
        const float Pitch = 52, CellHeight = 44, ColumnGap = 10;
        const int Columns = 3, FactRows = 2;
        var below = 16 + FactRows * Pitch + 6 + (30 + 8 + 3 * (27 + 8)) + 14;

        // The roster: two rows of three slanted portraits, the second row set back by the slant
        // so the six read as one block.
        var tileWidth = (frame.Width - 40 + Slant - 2 * Gap) / 3;
        var left = frame.Left + 20;
        var top = frame.Top + 54;
        var tileHeight = Math.Clamp((frame.Bottom - top - below - Gap) / 2 * 0.9f, 110f, tileWidth * 0.76f);
        for (var i = 0; i < 6; i++)
        {
            var (row, column) = Math.DivRem(i, 3);
            var x = left + column * (tileWidth - Slant + Gap) + (row == 0 ? Slant : 0);
            var y = top + row * (tileHeight + Gap);
            var quad = new[]
            {
                new SKPoint(x + Slant, y), new SKPoint(x + tileWidth, y),
                new SKPoint(x + tileWidth - Slant, y + tileHeight), new SKPoint(x, y + tileHeight),
            };
            var member = card.Party is { } party && i < party.Count ? party[i] : null;
            PaintTile(c, quad, bandOnTop: row == 0, member, sprites, redraw);
        }

        // What the save holds, three facts a line.
        var cy = top + 2 * tileHeight + Gap + 16;
        var columnWidth = (frame.Width - 48 - (Columns - 1) * ColumnGap) / Columns;
        var shownRows = 0;
        for (var i = 0; i < card.Facts.Count; i++)
        {
            var cell = SKRect.Create(frame.Left + 24 + i % Columns * (columnWidth + ColumnGap), cy + i / Columns * Pitch, columnWidth, CellHeight);
            if (cell.Bottom > frame.Bottom - 10) break;
            shownRows = i / Columns + 1;
            MenuPaint.Cell(c, cell, i / Columns);
            var fact = card.Facts[i];
            // The words get smaller before they get cut.
            var size = 28f;
            while (size > 22 && SummaryInk.Width(fact.Label, size) + SummaryInk.Width(fact.Value, size) + 38 > cell.Width) size -= 2;
            var value = SummaryInk.Fit(fact.Value, size, columnWidth * 0.55f);
            var room = cell.Width - 28 - SummaryInk.Width(value, size) - 10;
            SummaryInk.Draw(c, SummaryInk.Fit(fact.Label, size, room), cell.Left + 14, SummaryInk.Center(cell.MidY, size), size, Pksm.Ink);
            SummaryInk.Draw(c, value, cell.Right - 14, SummaryInk.Center(cell.MidY, size), size, Pksm.Ink, align: SKTextAlign.Right);
        }
        var y2 = cy + shownRows * Pitch + 6;
        if (card.Note is { Length: > 0 } note && y2 + 40 < frame.Bottom - 10)
        {
            SummaryInk.Draw(c, SummaryInk.Fit(note, 28, frame.Width - 60), frame.MidX, SummaryInk.Center(y2 + 18, 28), 28, Pksm.InkSoft,
                align: SKTextAlign.Center);
            y2 += 44;
        }

        var linesHeight = lines.Sum(line => line.Size + 8);
        var ly = Math.Max(y2 + 6, frame.Bottom - 14 - linesHeight);
        foreach (var (text, size, color) in lines)
        {
            if (ly + size > frame.Bottom - 8) break;
            SummaryInk.Draw(c, text, frame.Left + 24, SummaryInk.Center(ly + size / 2, size), size, color);
            ly += size + 8;
        }

        MenuPaint.CardRim(c, frame);
        // A long name gets smaller before it gets cut.
        var titleSize = 44f;
        while (titleSize > 34 && SummaryInk.Width(card.Title, titleSize) > 620) titleSize -= 2;
        var title = SummaryInk.Fit(card.Title, titleSize, 620);
        var plate = new SKRect(0, 2, Math.Clamp(SummaryInk.Width(title, titleSize) + 90, 320, 700), 66);
        MenuPaint.NamePlate(c, plate);
        SummaryInk.Draw(c, title, 40, SummaryInk.Center(plate.MidY, titleSize), titleSize, Pksm.Ink);
        c.Restore();
    }

    /// <summary>
    /// One portrait: the tile on its type's colour with diagonal stripes, the Pokémon close up and
    /// cut by the tile, its name on a dark band (on top for the first row, under for the second),
    /// a gold star when it is shiny. An egg gets a plain plate and the egg; an empty seat stays dark.
    /// </summary>
    private static void PaintTile(SKCanvas c, SKPoint[] q, bool bandOnTop, Member? member, ISpriteService sprites, Action redraw)
    {
        using var shape = MenuPaint.Quad(q[0], q[1], q[2], q[3]);
        var top = q[0].Y;
        var bottom = q[3].Y;
        var height = bottom - top;
        var midX = (q[0].X + q[1].X + q[2].X + q[3].X) / 4;
        var bounds = shape.Bounds;

        // Everything inside the tile is drawn over its own fill, so the tile's edge cuts it on the pixel grid.
        c.SaveLayer(SKRect.Inflate(bounds, 4, 4), null);
        if (member is null)
        {
            using var fill = new SKPaint { Color = PksmPaint.Mix(T.Well, T.Shadow, 0.3f), IsAntialias = true };
            c.DrawPathPx(shape, fill);
        }
        else
        {
            SKColor light, dark;
            if (member.Type is { } type && !member.Egg)
            {
                var color = InfoKit.TypeColor(type).ToSKColor();
                var shade = new SKColor(20, 20, 40);
                light = PksmPaint.Mix(color, shade, 0.15f);
                dark = PksmPaint.Mix(color, shade, 0.35f);
            }
            else
            {
                light = PksmPaint.Mix(T.CardRow, SKColors.White, 0.07f);
                dark = T.CardRow;
            }
            var f = 0.45f;
            using (var upper = MenuPaint.Quad(q[0], q[1], Lerp(q[1], q[2], f), Lerp(q[0], q[3], f)))
                MenuPaint.TwoTone(c, shape, upper, top, bottom, light, dark);

            if (!member.Egg)
            {
                // Thin stripes slanted like the tile, a shade darker.
                using var stripe = new SKPaint { Color = PksmPaint.Mix(dark, SKColors.Black, 0.12f), IsAntialias = true, BlendMode = SKBlendMode.SrcATop };
                for (var k = bounds.Left - height; k < bounds.Right; k += 22)
                {
                    using var band = MenuPaint.Quad(new(k + height, top), new(k + height + 6, top), new(k + 6, bottom), new(k, bottom));
                    c.DrawPathPx(band, stripe);
                }
                PaintPortrait(c, member, midX, bandOnTop ? top + BandHeight : top, height - BandHeight, sprites, redraw);
            }
            else if (HowToGetPaint.KindIcon("Egg") is { } egg)
            {
                var size = Math.Min(64, height - BandHeight - 16);
                var cy = bandOnTop ? top + BandHeight + (height - BandHeight) / 2 : top + (height - BandHeight) / 2;
                using var paint = new SKPaint { BlendMode = SKBlendMode.SrcATop };
                c.DrawImage(egg, SKRect.Create(midX - size / 2, cy - size / 2, size, size), new SKSamplingOptions(SKFilterMode.Nearest), paint);
            }

            // The name's band, dark on every theme, as the fighting games' nameplates.
            using (var fill = new SKPaint { Color = PksmPaint.Mix(T.Shadow, SKColors.Black, 0.55f), BlendMode = SKBlendMode.SrcATop })
                c.DrawRectPx(bandOnTop ? new SKRect(bounds.Left, top, bounds.Right, top + BandHeight) : new SKRect(bounds.Left, bottom - BandHeight, bounds.Right, bottom), fill);
        }
        c.Restore();

        using (var outline = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 })
            c.DrawPathPx(shape, outline);
        using (var shine = new SKPaint { Color = PksmPaint.Mix(T.Rim, SKColors.White, 0.3f), IsAntialias = true, StrokeWidth = 2, Style = SKPaintStyle.Stroke })
            c.DrawLinePx(q[0].X + 3, top + 2, q[1].X - 3, top + 2, shine);

        if (member is not null)
        {
            var bandMid = bandOnTop ? top + BandHeight / 2 : bottom - BandHeight / 2;
            var name = SummaryInk.Fit(member.Name, 26, q[1].X - q[0].X - 12);
            SummaryInk.Draw(c, name, midX, SummaryInk.Center(bandMid + 1, 26), 26, new SKColor(0xF0, 0xF0, 0xFA), align: SKTextAlign.Center);
            if (member.Look.Shiny && !member.Egg)
            {
                var sy = bandOnTop ? top + BandHeight + 22 : top + 22;
                var edge = q[1].X - Slant * ((sy - top) / height);
                var star = new SKPoint(edge - 30, sy);
                SearchListPaint.PaintStar(c, star, 20, MenuPaint.Outline);
                SearchListPaint.PaintStar(c, star, 16, MenuPaint.Gold);
            }
        }
    }

    /// <summary>
    /// The battle sprite close up, ×3 at most (×4 shows only the back of the wide ones), in the part of
    /// the tile the band leaves: centred when it fits whole, its top a little over the edge when it does not.
    /// </summary>
    private static void PaintPortrait(SKCanvas c, Member member, float midX, float areaTop, float areaHeight, ISpriteService sprites, Action redraw)
    {
        if (!sprites.TryGetShowdownFront(member.Look, redraw, out var sprite)) return;
        sprite ??= sprites.GetSprite(member.Look);
        if (sprite is null)
        {
            sprites.Warm(member.Look, redraw);
            return;
        }
        var bounds = StoragePaint.OpaqueBounds(sprite, new SKRectI(0, 0, sprite.Width, sprite.Height));
        if (bounds.Width <= 0 || bounds.Height <= 0) bounds = new SKRectI(0, 0, sprite.Width, sprite.Height);
        var k = Math.Clamp(MathF.Floor((areaHeight + BandHeight) * 2 / Math.Max(bounds.Height, bounds.Width * 0.75f)), 2, 3);
        var w = bounds.Width * k;
        var h = bounds.Height * k;
        var spriteTop = h <= areaHeight ? areaTop + (areaHeight - h) / 2 : areaTop - 10;
        using var paint = new SKPaint { BlendMode = SKBlendMode.SrcATop };
        c.DrawImage(SpriteImages.Of(sprite), new SKRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
            SKRect.Create(midX - w / 2, spriteTop, w, h), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), paint);
    }

    private static SKPoint Lerp(SKPoint a, SKPoint b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}
