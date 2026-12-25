using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>One editable fact: its stop key, its caption, what it holds; the nature's raised and lowered stats after it.</summary>
internal sealed record LabField(string Key, string Label, string Value, string? Up = null, string? Down = null, bool Gold = false);

/// <summary>What one page of the editor shows.</summary>
internal abstract record LabPage;

internal sealed record LabInfo(IReadOnlyList<LabField> Fields) : LabPage;

internal sealed record LabStats(IReadOnlyList<int> Base, IReadOnlyList<int> Iv, IReadOnlyList<int> Ev, IReadOnlyList<int>? Stat,
    int IvMax, int EvMax, int? Up, int? Down, string IvHead, string EvHead) : LabPage
{
    /// <summary>Its Hidden Power's type; null where there is none.</summary>
    public string? Hidden { get; init; }
}

internal sealed record LabMove(string Key, string Name, MoveChoice? Facts);

internal sealed record LabMoves(IReadOnlyList<LabMove> Moves) : LabPage;

internal sealed record LabMet(string Game, string Language, bool Fateful, bool? WasEgg, IReadOnlyList<LabField> Rows, int MetLevel, int Level) : LabPage;

internal sealed record LabPotential(IReadOnlyList<bool>? Trained, IReadOnlyList<LabField> Rows) : LabPage;

internal sealed record LabRibbon(string Name, int Value, int Max, bool ReadOnly, string? Art);

internal sealed record LabAwards(IReadOnlyList<LabRibbon> Ribbons, int FirstRow, IReadOnlyList<LabField> Rows, (int Have, int Of)? Medals) : LabPage;

internal sealed record LabForm(SpriteLook Normal, SpriteLook Shiny, bool IsShiny, string ShinyName, IReadOnlyList<LabField> Rows) : LabPage;

internal sealed record LabTrainers(string Ot, int? OtGender, IReadOnlyList<LabField> OtRows, bool HasHandler, string Handler,
    IReadOnlyList<LabField> HandlerRows, int NowWith, int Friendship) : LabPage;

/// <summary>Everything the editor shows at one moment.</summary>
internal sealed record LabScene(
    int Page,
    IReadOnlyList<(string Icon, string Name)> Pages,
    int Species,
    string Name,
    IReadOnlyList<int> Types,
    int Level,
    bool? Legal,
    string? Game,
    bool CryShown,
    bool CryPlaying,
    SpriteLook Look,
    LabPage Content,
    string Cursor,
    bool Dirty,
    IReadOnlyList<(string Key, string Icon, string Label)> Tools,
    (string Title, IReadOnlyList<string> Lines)? Note,
    string? Empty,
    IReadOnlyList<(string Key, string Label)> Keys);

/// <summary>Where everything landed, in canvas pixels.</summary>
internal sealed record LabHits(Dictionary<string, SKRect> Stops, IReadOnlyList<SKRect> Tabs, SKRect PageBack, SKRect PageNext,
    SKRect Cry, IReadOnlyList<(string Key, SKRect Rect)> Keys, SKRect Ribbons, float RibbonStep);

/// <summary>
/// The Pokémon editor as a lab's projection: one big holographic screen in perspective, covered in
/// scanlines, the Pokémon's ghost projected on it and the Pokémon itself on a lit hexagon in front.
/// Its facts are written straight on the screen; the row under the cursor is a brighter strip with
/// the games' red arrow. Save and the page's tools are tags running off the right edge; the pages
/// hang at the top between L and R.
/// </summary>
internal static partial class EditorLab
{
    public const int RibbonColumns = 8, RibbonRows = 3;
    private const float RibbonStep = 80;
    private const float Pitch = 6;
    private static float W => UiScale.DesignWidth;
    private static ColorTheme T => ColorTheme.Current;
    private static readonly Dictionary<string, SKBitmap?> Arts = new(StringComparer.Ordinal);

    // The theme's own hue, pushed to a projector's saturation.
    private static SKColor Tone(float shift, float saturation, float value, byte alpha = 0xFF)
    {
        T.Rim.ToHsv(out var h, out _, out _);
        return SKColor.FromHsv((h + shift + 360) % 360, saturation, value).WithAlpha(alpha);
    }

    private static SKColor RoomTop => Tone(4, 94, 52);
    private static SKColor RoomDeep => Tone(8, 96, 30);
    private static SKColor Sheet => Tone(-2, 86, 84);
    private static SKColor Lit => Tone(-16, 46, 100);
    private static SKColor Dark => Tone(10, 92, 26);
    private static SKColor Soft => Tone(-8, 30, 98);
    private static SKColor Ink => SKColors.White;
    private static SKColor Yel => new(0xFF, 0xE2, 0x4A);
    private static SKColor ShadowInk => Tone(10, 96, 22);
    private static readonly SKColor Up = new(0xFF, 0x96, 0x96), Down = new(0x8C, 0xBE, 0xFF);

    public static LabHits Paint(SKCanvas c, SKImageInfo info, LabScene scene, ISpriteService sprites, Action redraw)
    {
        var unit = info.Width / W;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);
        var stops = new Dictionary<string, SKRect>();
        // Laid out for 980 of height; a taller or shorter screen keeps the scene centred.
        var oy = (height - 980) / 2;

        Room(c, height);
        using var sheet = MenuPaint.Quad(new(0, oy + 68), new(W, oy + 150), new(W, oy + 750), new(0, oy + 868));
        Screen(c, sheet, oy, scene.Look, sprites, redraw);
        Platform(c, 1270, oy + 815);
        Pokemon(c, 1270, oy + 752, scene.Look, sprites, redraw);

        var cry = Identity(c, oy, scene, redraw);
        var (tabs, back, next) = Tabs(c, oy, scene);

        c.Save();
        c.Translate(0, oy);
        if (scene.Empty is { } empty) Text(c, empty, 110, 330, 36, Soft);
        switch (scene.Content)
        {
            case LabInfo page: InfoPage(c, page, scene.Cursor, stops); break;
            case LabStats page: StatsPage(c, page, scene.Cursor, stops); break;
            case LabMoves page: MovesPage(c, page, scene.Cursor, stops); break;
            case LabMet page: MetPage(c, page, scene.Cursor, stops, redraw); break;
            case LabPotential page: PotentialPage(c, page, scene.Cursor, stops); break;
            case LabAwards page: AwardsPage(c, page, scene.Cursor, stops); break;
            case LabForm page: FormPage(c, page, scene.Cursor, stops, sprites, redraw); break;
            case LabTrainers page: TrainersPage(c, page, scene.Cursor, stops); break;
        }
        Note(c, scene.Note);
        Actions(c, scene, stops);
        c.Restore();

        var keys = Legend(c, scene.Keys, height);
        c.Restore();

        SKRect Out(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        SKRect Lifted(SKRect r) => Out(new SKRect(r.Left, r.Top + oy, r.Right, r.Bottom + oy));
        return new LabHits(stops.ToDictionary(s => s.Key, s => Lifted(s.Value)), [.. tabs.Select(Out)], Out(back), Out(next), Out(cry),
            [.. keys.Select(k => (k.Item1, Out(k.Item2)))],
            scene.Content is LabAwards ? Lifted(SKRect.Create(96, 300, RibbonColumns * RibbonStep, RibbonRows * RibbonStep)) : default, RibbonStep * unit);
    }

    // ---------- The room and its screen ----------

    private static void Room(SKCanvas c, float height)
    {
        using var fill = new SKPaint
        {
            Shader = PixelArt.LinearGradient(new SKPoint(0, 0), new SKPoint(0, height), [RoomTop, RoomDeep], SKShaderTileMode.Clamp, steps: 32),
        };
        c.DrawRect(new SKRect(0, 0, W, height), fill);
    }

    private static void Screen(SKCanvas c, SKPath sheet, float oy, SpriteLook look, ISpriteService sprites, Action redraw)
    {
        // The projection: brighter where it leaves the projector, on the left.
        using (var light = new SKPaint
        {
            Shader = PixelArt.LinearGradient(new SKPoint(0, 0), new SKPoint(W, 0),
                [Sheet.WithAlpha(0xD2), Sheet.WithAlpha(0x8C), Sheet.WithAlpha(0x5A)], [0, 0.55f, 1], SKShaderTileMode.Clamp, steps: 64),
        })
            c.DrawPath(sheet, light);

        c.Save();
        c.ClipPath(sheet);
        // The Pokémon's ghost, projected large on the right of the screen.
        if (Sprite(look, sprites, redraw) is { } sprite)
        {
            var k = MathF.Floor(MathF.Min(13, 760f / Math.Max(sprite.Width, sprite.Height)));
            var (w, h) = (sprite.Width * k, sprite.Height * k);
            using var ghost = new SKPaint
            {
                ColorFilter = SKColorFilter.CreateBlendMode(Lit, SKBlendMode.SrcIn),
                Color = SKColors.White.WithAlpha(0x34),
            };
            c.DrawImage(SpriteImages.Of(sprite), SKRect.Create(1440 - w / 2, oy + 440 - h / 2, w, h),
                new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), ghost);
        }
        // Scanlines over all of it: a lit line, then a darker gap.
        using (var line = new SKPaint { Color = Lit.WithAlpha(0x16) })
        using (var gap = new SKPaint { Color = ShadowInk.WithAlpha(0x30) })
            for (var y = oy + 66; y < oy + 870; y += Pitch)
            {
                c.DrawRectPx(new SKRect(0, y, W, y + 2), line);
                c.DrawRectPx(new SKRect(0, y + 3, W, y + Pitch), gap);
            }
        c.Restore();

        // Its two lit edges, each with a soft halo.
        foreach (var (a, b) in new[] { (new SKPoint(0, oy + 68), new SKPoint(W, oy + 150)), (new SKPoint(0, oy + 868), new SKPoint(W, oy + 750)) })
        {
            using var halo = new SKPaint { Color = Lit.WithAlpha(0x30), StrokeWidth = 12, Style = SKPaintStyle.Stroke, IsAntialias = !PixelArt.On };
            using var edge = new SKPaint { Color = Lit.WithAlpha(0xE6), StrokeWidth = 3, Style = SKPaintStyle.Stroke, IsAntialias = !PixelArt.On };
            c.DrawLinePx(a, b, halo);
            c.DrawLinePx(a, b, edge);
        }
    }

    /// <summary>Two flat hexagons of light on the floor, scanlines in the middle, the Pokémon's shadow on them.</summary>
    private static void Platform(SKCanvas c, float x, float y)
    {
        SKPath Hexagon(float rx, float ry)
        {
            var path = new SKPath();
            for (var i = 0; i < 6; i++)
            {
                var a = MathF.PI / 3 * i;
                var p = new SKPoint(x + rx * MathF.Cos(a), y + ry * MathF.Sin(a));
                if (i == 0) path.MoveTo(p); else path.LineTo(p);
            }
            path.Close();
            return path;
        }
        using var outer = Hexagon(240, 58);
        using var inner = Hexagon(170, 40);
        using (var wash = new SKPaint { Color = Lit.WithAlpha(0x22) }) c.DrawPath(outer, wash);
        c.Save();
        c.ClipPath(inner);
        using (var line = new SKPaint { Color = Lit.WithAlpha(0x38) })
            for (var ly = y - 42; ly < y + 42; ly += Pitch) c.DrawRectPx(new SKRect(x - 180, ly, x + 180, ly + 3), line);
        c.Restore();
        using (var rim = new SKPaint { Color = Lit.WithAlpha(0xB4), StrokeWidth = 3, Style = SKPaintStyle.Stroke, IsAntialias = !PixelArt.On })
        using (var thin = new SKPaint { Color = Lit.WithAlpha(0x78), StrokeWidth = 2, Style = SKPaintStyle.Stroke, IsAntialias = !PixelArt.On })
        {
            c.DrawPathPx(outer, rim);
            c.DrawPathPx(inner, thin);
        }
        using var shade = new SKPaint { Color = ShadowInk.WithAlpha(0x78), IsAntialias = !PixelArt.On };
        c.DrawOvalPx(x, y, 96, 16, shade);
    }

    private static SKBitmap? Sprite(SpriteLook look, ISpriteService sprites, Action redraw)
    {
        if (sprites.TryGetShowdownFront(look, redraw, out var front) && front is not null) return front;
        if (sprites.GetSprite(look) is { } icon) return icon;
        sprites.Warm(look, redraw);
        return null;
    }

    private static void Pokemon(SKCanvas c, float x, float feet, SpriteLook look, ISpriteService sprites, Action redraw)
    {
        if (Sprite(look, sprites, redraw) is not { } sprite) return;
        var k = Math.Clamp(MathF.Floor(MathF.Min(440f / sprite.Width, 430f / sprite.Height)), 1, 6);
        var (w, h) = (sprite.Width * k, sprite.Height * k);
        c.DrawImage(SpriteImages.Of(sprite), SKRect.Create(MathF.Round(x - w / 2), MathF.Round(feet - h), w, h),
            new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    // ---------- Shared pieces ----------

    private static float Text(SKCanvas c, string text, float x, float mid, float size, SKColor color, SKTextAlign align = SKTextAlign.Left)
    {
        var baseline = SummaryInk.Center(mid, size);
        SummaryInk.Draw(c, text, x + 3, baseline + 3, size, ShadowInk, align: align);
        return SummaryInk.Draw(c, text, x, baseline, size, color, align: align);
    }

    /// <summary>A strip of the screen: brighter than the rest when lit, its own scanlines on it.</summary>
    private static void Strip(SKCanvas c, SKRect r, bool lit, SKColor? tint = null)
    {
        using var path = new SKPath();
        path.AddRect(r);
        Strip(c, path, r, lit, tint);
    }

    private static void Strip(SKCanvas c, SKPath shape, SKRect bounds, bool lit, SKColor? tint = null)
    {
        var body = tint ?? Sheet;
        using (var fill = new SKPaint { Color = lit ? PksmPaint.Mix(body, Lit, 0.35f).WithAlpha(0xC8) : body.WithAlpha((byte)(tint is null ? 0x30 : 0x96)) })
            c.DrawPath(shape, fill);
        c.Save();
        c.ClipPath(shape);
        using (var line = new SKPaint { Color = Lit.WithAlpha((byte)(lit ? 0x40 : 0x18)) })
            for (var y = MathF.Floor(bounds.Top / Pitch) * Pitch; y < bounds.Bottom; y += Pitch)
                c.DrawRectPx(new SKRect(bounds.Left, y, bounds.Right, y + 2), line);
        c.Restore();
    }

    /// <summary>The games' red arrow, edged in white, in front of the row it points at.</summary>
    private static void Arrow(SKCanvas c, float x, float mid)
    {
        using var edge = MenuPaint.Quad(new(x - 4, mid - 20), new(x + 26, mid), new(x - 4, mid + 20), new(x - 4, mid + 20));
        using var body = MenuPaint.Quad(new(x, mid - 13), new(x + 20, mid), new(x, mid + 13), new(x, mid + 13));
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = !PixelArt.On };
        using var red = new SKPaint { Color = new SKColor(0xF0, 0x3C, 0x50), IsAntialias = !PixelArt.On };
        c.DrawPathPx(edge, white);
        c.DrawPathPx(body, red);
    }

    /// <summary>A dark tag with a point on one side: the number's, the tools'.</summary>
    private static void Tag(SKCanvas c, SKRect r, bool pointLeft, SKColor? color = null)
    {
        var d = r.Height / 2.6f;
        using var path = pointLeft
            ? Path(new(r.Left, r.MidY), new(r.Left + d, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left + d, r.Bottom))
            : Path(new(r.Left, r.Top), new(r.Right - d, r.Top), new(r.Right, r.MidY), new(r.Right - d, r.Bottom), new(r.Left, r.Bottom));
        using var fill = new SKPaint { Color = color ?? Dark.WithAlpha(0xE6), IsAntialias = !PixelArt.On };
        c.DrawPathPx(path, fill);
    }

    private static SKPath Path(params SKPoint[] points)
    {
        var path = new SKPath();
        path.MoveTo(points[0]);
        foreach (var p in points.Skip(1)) path.LineTo(p);
        path.Close();
        return path;
    }

    // Drawn here on the 16-pixel grid of the others.
    private static readonly Dictionary<string, string[]> Drawn = new()
    {
        ["star"] = [".......##.......", ".......##.......", "......####......", "......####......", ".....######.....", "################",
            "################", ".##############.", "...##########...", "....########....", "....########....", "...##########...",
            "...####..####...", "..####....####..", "..###......###..", "..#..........#.."],
    };

    private static void Icon(SKCanvas c, string name, float x, float mid, float size = 32, byte alpha = 0xFF)
    {
        if (!Drawn.TryGetValue(name, out var rows))
        {
            AutopilotArt.DrawIcon(c, name, SKRect.Create(x, mid - size / 2, size, size), alpha: alpha);
            return;
        }
        var step = MathF.Max(1, MathF.Floor(size / 16));
        var left = MathF.Round(x + (size - rows[0].Length * step) / 2);
        var top = MathF.Round(mid - rows.Length * step / 2);
        using var ink = new SKPaint { Color = SKColors.White.WithAlpha(alpha) };
        for (var row = 0; row < rows.Length; row++)
            for (var col = 0; col < rows[row].Length; col++)
            {
                if (rows[row][col] != '#') continue;
                var run = col;
                while (run + 1 < rows[row].Length && rows[row][run + 1] == '#') run++;
                c.DrawRect(new SKRect(left + col * step, top + row * step, left + (run + 1) * step, top + (row + 1) * step), ink);
                col = run;
            }
    }

    private static void Gauge(SKCanvas c, SKRect bar, float share, SKColor? color = null)
    {
        using var well = new SKPaint { Color = Dark.WithAlpha(0xCC) };
        using var fill = new SKPaint { Color = color ?? Lit };
        c.DrawRectPx(bar, well);
        if (share > 0) c.DrawRectPx(new SKRect(bar.Left, bar.Top, bar.Left + bar.Width * Math.Clamp(share, 0, 1), bar.Bottom), fill);
    }

    /// <summary>Caption on the left, value on the right, one row each; the cursor's row is lit.</summary>
    private static void Rows(SKCanvas c, IReadOnlyList<LabField> rows, float left, float right, float top, float pitch, string cursor,
        Dictionary<string, SKRect> stops)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var field = rows[i];
            var mid = top + i * pitch + pitch / 2;
            var row = new SKRect(left - 20, mid - pitch / 2 + 3, right + 16, mid + pitch / 2 - 3);
            var on = field.Key == cursor;
            if (on) { Strip(c, row, true); Arrow(c, row.Left - 30, mid); }
            if (field.Key.Length > 0) stops[field.Key] = row;
            var label = Text(c, field.Label, left, mid + 2, 24, Soft);
            var room = right - left - label - 24;
            var x = right;
            if (field.Down is { } down) { x -= Text(c, "▼" + down, x, mid + 2, 24, Down, SKTextAlign.Right) + 12; room -= SummaryInk.Width("▼" + down, 24) + 12; }
            if (field.Up is { } up) { x -= Text(c, "▲" + up, x, mid + 2, 24, Up, SKTextAlign.Right) + 14; room -= SummaryInk.Width("▲" + up, 24) + 14; }
            var ink = on || field.Gold ? Yel : Ink;
            if (SymbolArt.Split(field.Value) is { } sign)
            {
                x -= Text(c, SummaryInk.Fit(sign.Text, 36, room - SymbolArt.Advance(36)), x, mid, 36, ink, SKTextAlign.Right);
                SymbolArt.Draw(c, sign.Sign, x - 24, mid, SymbolArt.Side(36), ink);
            }
            else Text(c, SummaryInk.Fit(field.Value, 36, room), x, mid, 36, ink, SKTextAlign.Right);
        }
    }

    // ---------- Who it is ----------

    private static SKRect Identity(SKCanvas c, float oy, LabScene scene, Action redraw)
    {
        var number = $"No. {scene.Species:000}";
        var tag = new SKRect(74, oy + 146, 74 + SummaryInk.Width(number, 36) + 54, oy + 196);
        Tag(c, tag, pointLeft: false);
        Text(c, number, tag.Left + 16, tag.MidY, 36, Ink);
        var x = tag.Right + 22;
        x += Text(c, SummaryInk.Fit(scene.Name, 48, 520), x, tag.MidY, 48, Ink) + 26;
        if (AutopilotArt.Game(scene.Game, redraw) is { } art)
        {
            var image = SpriteImages.Of(art);
            var r = PixelFit.Rect(image, SKRect.Create(x, tag.MidY - 26, 52, 52));
            c.DrawImage(image, r, PixelFit.Sampling(image, r));
            x += 72;
        }
        var cry = SKRect.Empty;
        if (scene.CryShown)
        {
            cry = SKRect.Create(x - 10, tag.MidY - 30, 60, 60);
            AutopilotArt.DrawIcon(c, "cry", SKRect.Create(x, tag.MidY - 18, 36, 36), scene.CryPlaying ? PksmIcons.Cyan : PksmIcons.White); // lit while it plays
        }

        var tx = 74f;
        foreach (var type in scene.Types.Distinct())
        {
            var name = TypeFacts.Name(type).ToUpperInvariant();
            var w = SummaryInk.Width(name, 24) + 62;
            var color = InfoKit.TypeColor(type).ToSKColor();
            using (var light = new SKPaint { Color = PksmPaint.Mix(color, SKColors.White, 0.25f) })
            using (var body = new SKPaint { Color = PksmPaint.Mix(color, SKColors.Black, 0.12f) })
            {
                c.DrawRectPx(new SKRect(tx, oy + 216, tx + 36, oy + 252), light);
                c.DrawRectPx(new SKRect(tx + 36, oy + 216, tx + w, oy + 252), body);
            }
            SummaryInk.Draw(c, name, tx + 48, SummaryInk.Center(oy + 235, 24), 24, Ink);
            tx += w + 10;
        }
        tx += 12;
        tx += Text(c, $"Lv. {scene.Level}", tx, oy + 234, 36, Ink) + 26;
        if (scene.Legal == false) Text(c, "Illegal", tx, oy + 236, 24, new SKColor(0xFF, 0x82, 0x96));
        return cry;
    }

    private static (List<SKRect> Tabs, SKRect Back, SKRect Next) Tabs(SKCanvas c, float oy, LabScene scene)
    {
        const float mid = 38, step = 64;
        var name = scene.Pages[scene.Page].Name;
        var open = 44 + SummaryInk.Width(name, 36) + 20;
        var total = 60 + (scene.Pages.Count - 1) * step + open + 60;
        var x = MathF.Max(700, 1880 - total);
        var y = oy + mid;
        var back = SKRect.Create(x - 10, y - 34, 68, 68);
        Kit.PaintKey(c, "L", SKRect.Create(x, y - 18, 36, 36), Lit);
        x += 60;
        var tabs = new List<SKRect>();
        for (var i = 0; i < scene.Pages.Count; i++)
        {
            var (icon, label) = scene.Pages[i];
            if (i == scene.Page)
            {
                Icon(c, icon, x, y);
                var w = Text(c, label, x + 40, y + 2, 36, Ink);
                using var under = new SKPaint { Color = Lit };
                c.DrawRectPx(new SKRect(x, y + 22, x + 40 + w, y + 26), under);
                tabs.Add(new SKRect(x - 12, y - 34, x + open - 8, y + 34));
                x += open;
            }
            else
            {
                Icon(c, icon, x, y, 32, 0xA0);
                tabs.Add(new SKRect(x - 16, y - 34, x + step - 16, y + 34));
                x += step;
            }
        }
        Kit.PaintKey(c, "R", SKRect.Create(x, y - 18, 36, 36), Lit);
        return (tabs, back, SKRect.Create(x - 10, y - 34, 68, 68));
    }

    /// <summary>What the cursor is on, said on the screen behind a lit bar.</summary>
    private static void Note(SKCanvas c, (string Title, IReadOnlyList<string> Lines)? note)
    {
        if (note is not { } n) return;
        using (var bar = new SKPaint { Color = Lit }) c.DrawRectPx(new SKRect(74, 682, 80, 682 + 44 + 43 * n.Lines.Count), bar);
        Text(c, n.Title, 94, 704, 36, Yel);
        for (var i = 0; i < n.Lines.Count; i++) Text(c, n.Lines[i], 94, 749 + i * 43, 36, Ink);
    }

    /// <summary>Save on a lit strip, then the page's tools on dark tags, all running off the right edge.</summary>
    private static void Actions(SKCanvas c, LabScene scene, Dictionary<string, SKRect> stops)
    {
        var save = new SKRect(1522, 218, W, 278);
        var d = save.Height / 2.6f;
        using (var shape = Path(new(save.Left, save.MidY), new(save.Left + d, save.Top), new(W, save.Top), new(W, save.Bottom), new(save.Left + d, save.Bottom)))
        {
            if (scene.Dirty || scene.Cursor == "save") Strip(c, shape, save, true);
            else
            {
                using var idle = new SKPaint { Color = Dark.WithAlpha(0xE6), IsAntialias = !PixelArt.On };
                c.DrawPathPx(shape, idle);
            }
        }
        if (scene.Cursor == "save") Arrow(c, save.Left - 34, save.MidY);
        Kit.PaintKey(c, "+", SKRect.Create(save.Left + 44, save.MidY - 18, 36, 36), Lit);
        Text(c, "Save", save.Left + 98, save.MidY + 1, 36, scene.Dirty ? Yel : Soft);
        stops["save"] = save;

        for (var i = 0; i < scene.Tools.Count; i++)
        {
            var (key, icon, label) = scene.Tools[i];
            var tag = new SKRect(1534, 302 + i * 84, W, 362 + i * 84);
            var on = scene.Cursor == key;
            Tag(c, tag, pointLeft: true, on ? PksmPaint.Mix(Dark, Lit, 0.38f) : null);
            if (on) Arrow(c, tag.Left - 34, tag.MidY);
            Icon(c, icon, tag.Left + 44, tag.MidY);
            Text(c, SummaryInk.Fit(label, 36, 276), tag.Left + 90, tag.MidY + 1, 36, on ? Yel : Ink);
            stops[key] = tag;
        }
    }

    private static List<(string, SKRect)> Legend(SKCanvas c, IReadOnlyList<(string Key, string Label)> keys, float height)
    {
        // The room is dark in every theme, so the bar and its keys take the room's tones, not the theme's own.
        using (var bar = new SKPaint { Color = PksmPaint.Mix(RoomDeep, SKColors.Black, 0.55f) }) c.DrawRect(new SKRect(0, height - 54, W, height), bar);
        const float key = 48, size = 34, gap = 12, between = 46;
        var total = keys.Sum(k => key + gap + SummaryInk.Width(k.Label, size)) + between * (keys.Count - 1);
        var x = W - 40 - total;
        var mid = height - 27;
        var hits = new List<(string, SKRect)>();
        foreach (var (glyph, label) in keys)
        {
            Kit.PaintKey(c, glyph, SKRect.Create(x, mid - key / 2, key, key), Lit);
            Text(c, label, x + key + gap, mid, size, Ink);
            var width = key + gap + SummaryInk.Width(label, size);
            // L and R share a key: its left half goes back.
            if (glyph == "LR") hits.Add(("L", new SKRect(x - 16, mid - 36, x + key / 2, mid + 36)));
            hits.Add((glyph, new SKRect(x - 16, mid - 36, x + width + 16, mid + 36)));
            x += width + between;
        }
        return hits;
    }

    // ---------- Info ----------

    private static void InfoPage(SKCanvas c, LabInfo page, string cursor, Dictionary<string, SKRect> stops)
    {
        var half = (page.Fields.Count + 1) / 2;
        Rows(c, [.. page.Fields.Take(half)], 110, 560, 290, 64, cursor, stops);
        Rows(c, [.. page.Fields.Skip(half)], 650, 1040, 290, 64, cursor, stops);
    }

    // ---------- Stats ----------

    private static readonly string[] StatNames = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];
    private static readonly string[] StatShort = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];

    private static void StatsPage(SKCanvas c, LabStats page, string cursor, Dictionary<string, SKRect> stops)
    {
        // The stats as a shape of light: HP on top, then clockwise Attack, Defense, Speed, Sp. Def, Sp. Atk.
        int[] order = [0, 1, 2, 5, 4, 3];
        var centre = new SKPoint(270, 490);
        const float reach = 138;
        SKPoint At(int corner, float r)
        {
            var a = MathF.PI / 180 * (-90 + 60 * corner);
            return new SKPoint(centre.X + r * MathF.Cos(a), centre.Y + r * MathF.Sin(a));
        }
        using (var web = new SKPaint { Color = Lit.WithAlpha(0x5A), Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = !PixelArt.On })
        {
            foreach (var r in new[] { reach, reach * 2 / 3, reach / 3 })
            {
                using var ring = Path([.. Enumerable.Range(0, 6).Select(i => At(i, r))]);
                c.DrawPathPx(ring, web);
            }
            for (var i = 0; i < 6; i++) c.DrawLinePx(centre, At(i, reach), web);
        }
        var top = Math.Max(1, page.Stat is { Count: 6 } s ? s.Max() : page.Base.Max());
        var scale = MathF.Max(top, 160);
        var values = page.Stat is { Count: 6 } have ? have : page.Base;
        using (var shape = Path([.. order.Select((stat, corner) => At(corner, reach * Math.Clamp(values[stat] / scale, 0.08f, 1)))]))
        {
            Strip(c, shape, SKRect.Create(centre.X - reach, centre.Y - reach, reach * 2, reach * 2), true);
            using var halo = new SKPaint { Color = Lit.WithAlpha(0x46), Style = SKPaintStyle.Stroke, StrokeWidth = 12, IsAntialias = !PixelArt.On };
            using var rim = new SKPaint { Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = !PixelArt.On };
            c.DrawPathPx(shape, halo);
            c.DrawPathPx(shape, rim);
        }
        for (var corner = 0; corner < 6; corner++)
        {
            var stat = order[corner];
            var p = At(corner, reach + 16);
            var color = page.Up == stat ? Up : page.Down == stat ? Down : Soft;
            var align = corner is 0 or 3 ? SKTextAlign.Center : corner < 3 ? SKTextAlign.Left : SKTextAlign.Right;
            Text(c, StatShort[stat], p.X, p.Y + (corner == 0 ? -12 : corner == 3 ? 14 : 0), 24, color, align);
        }

        // The table: one row a stat, then the totals under a line.
        float[] columns = [760, 890, 1024];
        string[] heads = [page.IvHead, page.EvHead, "Stat"];
        for (var k = 0; k < 3; k++) Text(c, heads[k], columns[k], 298, 24, Soft, SKTextAlign.Right);
        for (var i = 0; i < 6; i++)
        {
            var mid = 344 + i * 50f;
            var row = new SKRect(520, mid - 23, 1040, mid + 23);
            var onIv = cursor == $"iv{i}";
            var onEv = cursor == $"ev{i}";
            if (onIv || onEv) { Strip(c, row, true); Arrow(c, row.Left - 30, mid); }
            stops[$"iv{i}"] = new SKRect(520, row.Top, 790, row.Bottom);
            stops[$"ev{i}"] = new SKRect(790, row.Top, 1040, row.Bottom);
            Text(c, StatNames[i], 540, mid, 36, page.Up == i ? Up : page.Down == i ? Down : Ink);
            Text(c, page.Iv[i].ToString(), columns[0], mid, 36, onIv || (!onEv && page.Iv[i] >= page.IvMax) ? Yel : Ink, SKTextAlign.Right);
            Text(c, page.Ev[i].ToString(), columns[1], mid, 36, onEv ? Yel : Ink, SKTextAlign.Right);
            Text(c, page.Stat is { Count: 6 } stat ? stat[i].ToString() : "-", columns[2], mid, 36, Ink, SKTextAlign.Right);
        }
        using (var rule = new SKPaint { Color = Lit.WithAlpha(0x96) }) c.DrawRectPx(new SKRect(520, 622, 1040, 625), rule);
        Text(c, "Total", 540, 652, 36, Soft);
        Text(c, page.Iv.Sum().ToString(), columns[0], 652, 36, Ink, SKTextAlign.Right);
        Text(c, page.Ev.Sum().ToString(), columns[1], 652, 36, Ink, SKTextAlign.Right);
        Text(c, page.Stat is { Count: 6 } all ? all.Sum().ToString() : "-", columns[2], 652, 36, Ink, SKTextAlign.Right);
    }

    // ---------- Moves ----------

    private static void MovesPage(SKCanvas c, LabMoves page, string cursor, Dictionary<string, SKRect> stops)
    {
        for (var i = 0; i < page.Moves.Count; i++)
        {
            var move = page.Moves[i];
            var row = new SKRect(74, 292 + i * 92, 1040, 372 + i * 92);
            var on = cursor == move.Key;
            var facts = move.Facts;
            var color = facts is null ? Dark : InfoKit.TypeColor(facts.Type).ToSKColor();
            Strip(c, row, on, facts is null ? null : PksmPaint.Mix(Sheet, color, 0.42f));
            if (on) Arrow(c, row.Left - 32, row.MidY);
            stops[move.Key] = row;
            using (var block = Path(new(row.Left, row.Top), new(row.Left + 126, row.Top), new(row.Left + 106, row.Bottom), new(row.Left, row.Bottom)))
            using (var fill = new SKPaint { Color = color, IsAntialias = !PixelArt.On })
                c.DrawPathPx(block, fill);
            if (facts is not null)
                SummaryInk.Draw(c, TypeFacts.Name(facts.Type).ToUpperInvariant(), row.Left + 58, SummaryInk.Center(row.MidY, 24), 24, Ink, align: SKTextAlign.Center);
            Text(c, SummaryInk.Fit(move.Name, 36, 520), row.Left + 150, row.Top + 26, 36, on ? Yel : facts is null ? Soft : Ink);
            if (facts is null) continue;
            var x = row.Left + 150;
            x += Text(c, facts.Category.ToString(), x, row.Top + 60, 24, Ink) + 40;
            x += Text(c, "Power", x, row.Top + 60, 24, Soft) + 10;
            x += Text(c, facts.Power > 0 ? facts.Power.ToString() : "-", x, row.Top + 60, 24, Ink) + 40;
            x += Text(c, "Acc.", x, row.Top + 60, 24, Soft) + 10;
            Text(c, facts.Accuracy > 0 ? facts.Accuracy.ToString() : "-", x, row.Top + 60, 24, Ink);
            var pp = facts.PP.ToString();
            Text(c, pp, row.Right - 20, row.Top + 28, 36, Ink, SKTextAlign.Right);
            Text(c, "PP", row.Right - 34 - SummaryInk.Width(pp, 36), row.Top + 30, 24, Soft, SKTextAlign.Right);
            Gauge(c, new SKRect(row.Right - 220, row.Top + 54, row.Right - 20, row.Top + 64), 1);
        }
    }

    // ---------- Met ----------

    private static void MetPage(SKCanvas c, LabMet page, string cursor, Dictionary<string, SKRect> stops, Action redraw)
    {
        // The game it comes from, with its art; its language and its two marks under the name.
        var game = new SKRect(74, 296, 540, 424);
        if (cursor == "game") { Strip(c, game, true); Arrow(c, game.Left - 32, game.MidY); }
        stops["game"] = game;
        if (AutopilotArt.Game(page.Game, redraw) is { } art)
        {
            var image = SpriteImages.Of(art);
            var r = PixelFit.Rect(image, SKRect.Create(86, 302, 116, 116));
            c.DrawImage(image, r, PixelFit.Sampling(image, r));
        }
        Text(c, "Origin game", 222, 328, 24, Soft);
        Text(c, SummaryInk.Fit(page.Game, 36, 310), 222, 372, 36, cursor == "game" ? Yel : Ink);

        void Chip(string key, string label, bool lit, float left, float top, float width)
        {
            var r = new SKRect(left, top, left + width, top + 44);
            var on = cursor == key;
            Tag(c, r, pointLeft: false, lit || on ? PksmPaint.Mix(Dark, Lit, on ? 0.5f : 0.3f) : null);
            if (on) Arrow(c, r.Left - 32, r.MidY);
            Text(c, label, r.Left + 16, r.MidY + 1, 24, on ? Yel : lit ? Ink : Soft);
            stops[key] = r;
        }
        Chip("language", page.Language, true, 86, 440, SummaryInk.Width(page.Language, 24) + 54);
        Chip("fateful", page.Fateful ? "★ Fateful encounter" : "No fateful encounter", page.Fateful, 86, 496, 330);
        if (page.WasEgg is { } hatched) Chip("wasegg", hatched ? "Hatched from an egg" : "Not from an egg", hatched, 86, 552, 330);

        Rows(c, page.Rows, 600, 1024, 290, MathF.Min(52, 312f / Math.Max(1, page.Rows.Count)), cursor, stops);

        // Its road: from level 1, the level it was met at, the level it has now.
        const float left = 110, right = 1010, y = 648;
        var track = new SKRect(left - 20, 612, right + 30, 676);
        if (cursor == "metlevel") { Strip(c, track, true); Arrow(c, track.Left - 30, track.MidY); }
        stops["metlevel"] = track;
        float At(int level) => left + (right - left) * Math.Clamp(level - 1, 0, 99) / 99f;
        Gauge(c, new SKRect(left, y - 4, right, y + 4), 0);
        var (from, to) = (At(Math.Min(page.MetLevel, page.Level)), At(page.Level));
        using (var lit = new SKPaint { Color = Lit }) c.DrawRectPx(new SKRect(from, y - 4, to, y + 4), lit);
        using (var dot = new SKPaint { Color = Ink, IsAntialias = !PixelArt.On })
        using (var halo = new SKPaint { Color = Lit.WithAlpha(0x60), IsAntialias = !PixelArt.On })
            foreach (var x in new[] { At(page.MetLevel), to })
            {
                c.DrawCirclePx(x, y, 19, halo);
                c.DrawCirclePx(x, y, 12, dot);
            }
        var met = $"Met at Lv. {page.MetLevel}";
        var metX = Math.Clamp(At(page.MetLevel), left + SummaryInk.Width(met, 24) / 2, right - 330);
        Text(c, met, metX, y - 30, 24, cursor == "metlevel" ? Yel : Ink, SKTextAlign.Center);
        Text(c, $"Now Lv. {page.Level}", right + 14, y - 30, 24, Soft, SKTextAlign.Right);
    }

    // ---------- Potential ----------

    private static void PotentialPage(SKCanvas c, LabPotential page, string cursor, Dictionary<string, SKRect> stops)
    {
        var rowsLeft = 110f;
        if (page.Trained is { } trained)
        {
            SKPoint[] centres = [new(180, 380), new(396, 380), new(612, 380), new(180, 546), new(396, 546), new(612, 546)];
            for (var i = 0; i < 6; i++)
            {
                var centre = centres[i];
                var on = cursor == $"hyper{i}";
                using var cell = Path([.. Enumerable.Range(0, 6).Select(k =>
                    new SKPoint(centre.X + 104 * MathF.Cos(MathF.PI / 3 * k), centre.Y + 78 * MathF.Sin(MathF.PI / 3 * k)))]);
                var bounds = SKRect.Create(centre.X - 104, centre.Y - 78, 208, 156);
                if (trained[i]) Strip(c, cell, bounds, true);
                else
                {
                    using var off = new SKPaint { Color = Dark.WithAlpha(0x8C), IsAntialias = !PixelArt.On };
                    c.DrawPathPx(cell, off);
                }
                using (var rim = new SKPaint { Color = on ? Ink : Lit.WithAlpha(0x82), Style = SKPaintStyle.Stroke, StrokeWidth = on ? 4 : 2, IsAntialias = !PixelArt.On })
                    c.DrawPathPx(cell, rim);
                if (on) Arrow(c, bounds.Left - 22, centre.Y);
                stops[$"hyper{i}"] = bounds;
                Text(c, StatNames[i], centre.X, centre.Y - 14, 36, trained[i] ? Ink : Soft, SKTextAlign.Center);
                Text(c, trained[i] ? "Trained" : "Not trained", centre.X, centre.Y + 26, 24, trained[i] ? Yel : Soft, SKTextAlign.Center);
            }
            rowsLeft = 762;
        }
        Cells(c, page.Rows, rowsLeft, 1040, 296, 96, cursor, stops);
    }

    /// <summary>Facts in a column, caption over its value.</summary>
    private static void Cells(SKCanvas c, IReadOnlyList<LabField> rows, float left, float right, float top, float pitch, string cursor,
        Dictionary<string, SKRect> stops)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var field = rows[i];
            var y = top + i * pitch;
            var cell = new SKRect(left - 20, y, right + 16, y + pitch - 10);
            var on = cursor == field.Key;
            if (on) { Strip(c, cell, true); Arrow(c, cell.Left - 30, cell.MidY); }
            if (field.Key.Length > 0) stops[field.Key] = cell;
            Text(c, field.Label, left, y + 22, 24, Soft);
            var size = SummaryInk.Width(field.Value, 36) <= right - left ? 36 : 24;
            Text(c, SummaryInk.Fit(field.Value, size, right - left), left, y + 56, size, on || field.Gold ? Yel : Ink);
        }
    }

    // ---------- Awards ----------

    private static SKBitmap? Art(string? path)
    {
        if (path is null) return null;
        lock (Arts)
        {
            if (Arts.TryGetValue(path, out var known)) return known;
            SKBitmap? loaded = null;
            try { loaded = SKBitmap.Decode(path); } catch (Exception) { loaded = null; }
            return Arts[path] = loaded;
        }
    }

    private static void AwardsPage(SKCanvas c, LabAwards page, string cursor, Dictionary<string, SKRect> stops)
    {
        const float cell = 70, step = RibbonStep;
        var first = page.FirstRow * RibbonColumns;
        for (var slot = 0; slot < RibbonColumns * RibbonRows; slot++)
        {
            var index = first + slot;
            var r = SKRect.Create(96 + slot % RibbonColumns * step, 300 + slot / RibbonColumns * step, cell, cell);
            if (index >= page.Ribbons.Count)
            {
                using var none = new SKPaint { Color = Dark.WithAlpha(0x3C) };
                c.DrawRectPx(r, none);
                continue;
            }
            var ribbon = page.Ribbons[index];
            var on = cursor == $"ribbon{index}";
            var has = ribbon.Value != 0;
            if (has) Strip(c, r, true);
            else
            {
                using var off = new SKPaint { Color = Dark.WithAlpha(0x8C) };
                c.DrawRectPx(r, off);
            }
            if (Art(ribbon.Art) is { } art)
            {
                var image = SpriteImages.Of(art);
                var at = PixelFit.Rect(image, SKRect.Inflate(r, -5, -5));
                using var faded = new SKPaint { Color = SKColors.White.WithAlpha((byte)(has ? 0xFF : 0x46)) };
                c.DrawImage(image, at, PixelFit.Sampling(image, at), faded);
            }
            if (ribbon.Max > 1 && has) Text(c, ribbon.Value.ToString(), r.Right - 6, r.Bottom - 14, 24, Yel, SKTextAlign.Right);
            if (on)
            {
                using var rim = new SKPaint { Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
                c.DrawRectPx(SKRect.Inflate(r, 3, 3), rim);
                Arrow(c, 60, r.MidY);
            }
            stops[$"ribbon{index}"] = r;
        }
        // More rows above or below: a small arrow at the grid's side.
        var rows = (page.Ribbons.Count + RibbonColumns - 1) / RibbonColumns;
        var gridRight = 96 + RibbonColumns * step - 10 + 20;
        if (page.FirstRow > 0) Text(c, "▲", gridRight, 312, 24, Lit, SKTextAlign.Center);
        if (page.FirstRow + RibbonRows < rows) Text(c, "▼", gridRight, 300 + RibbonRows * step - 24, 24, Lit, SKTextAlign.Center);
        if (page.Ribbons.Count > 0)
            Text(c, $"{page.Ribbons.Count(r => !r.ReadOnly && r.Value != 0)} of {page.Ribbons.Count(r => !r.ReadOnly)}", 96, 566, 24, Soft);

        Rows(c, page.Rows, 790, 1024, 290, 64, cursor, stops);
        if (page.Medals is { } medals)
            Gauge(c, new SKRect(790, 290 + page.Rows.Count * 64 + 2, 1024, 290 + page.Rows.Count * 64 + 12), medals.Of == 0 ? 0 : (float)medals.Have / medals.Of);
    }

    // ---------- Form and shiny ----------

    private static void FormPage(SKCanvas c, LabForm page, string cursor, Dictionary<string, SKRect> stops, ISpriteService sprites, Action redraw)
    {
        (string Key, string Label, SpriteLook Look, bool Active)[] cards =
        [
            ("normal", "Normal", page.Normal, !page.IsShiny),
            ("shiny", page.ShinyName, page.Shiny, page.IsShiny),
        ];
        for (var i = 0; i < cards.Length; i++)
        {
            var (key, label, look, active) = cards[i];
            var r = new SKRect(96 + i * 320, 296, 396 + i * 320, 640);
            var on = cursor == key;
            if (active) Strip(c, r, true);
            else
            {
                using var off = new SKPaint { Color = Dark.WithAlpha(0x8C) };
                c.DrawRectPx(r, off);
            }
            using (var rim = new SKPaint { Color = on ? Ink : Lit.WithAlpha((byte)(active ? 0xC8 : 0x50)), Style = SKPaintStyle.Stroke, StrokeWidth = on ? 4 : 2 })
                c.DrawRectPx(r, rim);
            if (on) Arrow(c, r.Left - 30, r.MidY);
            stops[key] = r;
            if (Sprite(look, sprites, redraw) is { } sprite)
            {
                var k = Math.Clamp(MathF.Floor(MathF.Min(260f / sprite.Width, 240f / sprite.Height)), 1, 4);
                var (w, h) = (sprite.Width * k, sprite.Height * k);
                c.DrawImage(SpriteImages.Of(sprite), SKRect.Create(MathF.Round(r.MidX - w / 2), MathF.Round(r.Top + 140 - h / 2), w, h),
                    new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
            }
            Text(c, i == 1 ? "★ " + label : label, r.MidX, r.Bottom - 40, 36, active ? Yel : Soft, SKTextAlign.Center);
        }
        Cells(c, page.Rows, 770, 1024, 296, 82, cursor, stops);
    }

    // ---------- Trainers ----------

    private static void TrainersPage(SKCanvas c, LabTrainers page, string cursor, Dictionary<string, SKRect> stops)
    {
        void Panel(int who, float left, string title, string name, string nameKey, int? gender, IReadOnlyList<LabField> rows, bool present)
        {
            var r = new SKRect(left, 296, left + 452, 646);
            var with = page.NowWith == who && present;
            if (with) Strip(c, r, false, Lit);
            else
            {
                using var off = new SKPaint { Color = Dark.WithAlpha(0x78) };
                c.DrawRectPx(r, off);
            }
            using (var rim = new SKPaint { Color = Lit.WithAlpha((byte)(with ? 0xDC : 0x50)), Style = SKPaintStyle.Stroke, StrokeWidth = with ? 3 : 2 })
                c.DrawRectPx(r, rim);
            Text(c, title, left + 22, 322, 24, Soft);
            if (with && page.HasHandler)
            {
                var tag = new SKRect(r.Right - 150, r.Top, r.Right, r.Top + 40);
                Tag(c, tag, pointLeft: true);
                Text(c, "Now with", tag.Right - 12, tag.MidY + 1, 24, Ink, SKTextAlign.Right);
            }
            var head = new SKRect(left + 6, 344, r.Right - 6, 404);
            var on = cursor == nameKey;
            if (on) { Strip(c, head, true); Arrow(c, head.Left - 36, head.MidY); }
            stops[nameKey] = head;
            var shown = name.Length > 0 ? name : "None";
            var w = Text(c, SummaryInk.Fit(shown, 48, 360), left + 22, 374, 48, on ? Yel : name.Length > 0 ? Ink : Soft);
            if (gender is { } g && name.Length > 0) SymbolArt.Draw(c, g == 1 ? '♀' : '♂', left + 56 + w, 374, 32, g == 1 ? Up : Down);
            Rows(c, rows, left + 22, r.Right - 22, 410, 46, cursor, stops);
        }
        Panel(0, 96, "Original trainer", page.Ot, "ot", page.OtGender, page.OtRows, true);
        if (page.HasHandler) Panel(1, 580, "Handling trainer", page.Handler, "handler", null, page.HandlerRows, page.Handler.Length > 0);
    }
}
