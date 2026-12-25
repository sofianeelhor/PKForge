using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// How many of an item: the number prompt as a little counter: a cut-corner case over the app's grid, what is counted as a
/// sticker on the left, its name on a strip of tape across the top edge, and the number on an LCD
/// whose unlit segments show behind the lit ones. ▲ and ▼ are tabs on the screen's frame, like the
/// shops' quantity box. Flat fills and dark edges only; every colour but the tape's comes from the theme.
/// </summary>
internal static class CounterCard
{
    private const float Width = 1060, WidthBare = 720, Height = 576, Corner = 34, Shadow = 14, GridStep = 40;
    private const float ArtBox = 300, LcdWidth = 450, LcdHeight = 228, LcdTop = 136, TabWidth = 140, TabHeight = 64;
    private const float TapeWidth = 500, TapeHeight = 108, TapeSize = 70, Foot = 124;

    private static ColorTheme T => ColorTheme.Current;

    /// <summary>Only a count of items (a "×" number) takes the counter; other numbers keep their own window.</summary>
    public static bool Counts(PromptScene s) => s.Kind == PromptKind.Number && s.Unit == "×";

    private static SKColor Lcd => PksmPaint.Mix(SKColors.White, T.Rim, T.Light ? 0.14f : 0.35f);
    private static SKColor Ink => T.Light ? Pksm.Ink : PksmPaint.Mix(MenuPaint.Outline, T.Rim, 0.15f);
    private static SKColor Ghost => PksmPaint.Mix(Lcd, Ink, 0.12f);

    /// <summary>The case and its screen in design units, centred on a canvas this tall.</summary>
    public static (SKRect Card, SKRect Screen) Layout(PromptScene s, float height)
    {
        var width = s.Art is null ? WidthBare : Width;
        var card = SKRect.Create((UiScale.DesignWidth - width) / 2, MathF.Max(70, (height - Height) / 2 + 20), width, Height);
        var left = s.Art is null ? card.MidX - LcdWidth / 2 : card.Left + 520;
        return (card, SKRect.Create(left, card.Top + LcdTop, LcdWidth, LcdHeight));
    }

    public static PromptHits Paint(SKCanvas c, SKImageInfo info, PromptScene s)
    {
        var unit = info.Width / UiScale.DesignWidth;
        c.Save();
        c.Scale(unit);
        var (card, screen) = Layout(s, info.Height / unit);

        Case(c, card);
        if (s.Art is { } art) Sticker(c, art, SKRect.Create(card.Left + 230 - ArtBox / 2, card.Top + 264 - ArtBox / 2, ArtBox, ArtBox));
        var tape = Tape(c, s.Title, s.Art is null ? card.MidX - TapeWidth / 2 : card.Left + 50, card.Top - 54);
        var (up, down) = Tabs(c, screen);
        Screen(c, s, screen);

        var keys = PromptCard.Legend(c, s.Keys, card.MidX, card.Bottom - 62);

        c.Restore();
        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new PromptHits(Px(SKRect.Union(card, tape)), Px(screen), Px(up), Px(down), [],
            [.. keys.Select(k => (k.Item1, Px(k.Item2)))]);
    }

    /// <summary>The case: corners cut, a hard shadow, the rim, and the grid running under all of it.</summary>
    private static void Case(SKCanvas c, SKRect r)
    {
        SKPath Shape(SKRect b, float corner)
        {
            var p = new SKPath();
            p.MoveTo(b.Left + corner, b.Top); p.LineTo(b.Right, b.Top); p.LineTo(b.Right, b.Bottom - corner);
            p.LineTo(b.Right - corner, b.Bottom); p.LineTo(b.Left, b.Bottom); p.LineTo(b.Left, b.Top + corner); p.Close();
            return p;
        }
        using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = !PixelArt.On };
        using (var shadow = Shape(SKRect.Create(r.Left + Shadow, r.Top + Shadow, r.Width, r.Height), Corner)) c.DrawPathPx(shadow, edge);
        using (var outer = Shape(r, Corner)) c.DrawPathPx(outer, edge);
        using (var rim = Shape(SKRect.Inflate(r, -5, -5), Corner - 5))
        using (var paint = new SKPaint { Color = T.Rim, IsAntialias = !PixelArt.On })
            c.DrawPathPx(rim, paint);
        using var inner = Shape(SKRect.Inflate(r, -10, -10), Corner - 10);
        using (var fill = new SKPaint { Color = T.Well, IsAntialias = !PixelArt.On }) c.DrawPathPx(inner, fill);

        c.Save();
        c.ClipPath(inner);
        using var grid = new SKPaint { Color = PksmPaint.Mix(T.Well, T.Grid, 0.4f) };
        for (var x = r.Left + 30; x < r.Right; x += GridStep) c.DrawRectPx(new SKRect(x, r.Top, x + 2, r.Bottom), grid);
        for (var y = r.Top + 30; y < r.Bottom; y += GridStep) c.DrawRectPx(new SKRect(r.Left, y, r.Right, y + 2), grid);
        using (var foot = new SKPaint { Color = MenuPaint.FootFill(T.Well) })
            c.DrawRectPx(new SKRect(r.Left, r.Bottom - Foot, r.Right, r.Bottom), foot);
        c.Restore();
    }

    /// <summary>The name on a strip of white tape, a little askew, with its torn top edge.</summary>
    private static SKRect Tape(SKCanvas c, string title, float left, float top)
    {
        var text = SummaryInk.Fit(title, TapeSize, TapeWidth - 80);
        var r = SKRect.Create(left, top, TapeWidth, TapeHeight);
        c.Save();
        c.RotateDegrees(-3, r.MidX, r.MidY);
        using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = !PixelArt.On })
        using (var path = Slant(r, 16)) c.DrawPathPx(path, edge);
        using (var white = new SKPaint { Color = SKColors.White, IsAntialias = !PixelArt.On })
        using (var path = Slant(new SKRect(r.Left + 8, r.Top + 7, r.Right - 8, r.Bottom - 7), 14)) c.DrawPathPx(path, white);
        using (var tear = new SKPaint { Color = new SKColor(0xC8, 0xC8, 0xD2) })
            for (var x = r.Left + 28; x < r.Right - 24; x += 40) c.DrawRectPx(new SKRect(x, r.Top + 7, x + 3, r.Top + 12), tear);
        SummaryInk.Draw(c, text, r.Left + 44, SummaryInk.Center(r.MidY + 4, TapeSize), TapeSize, new SKColor(0x12, 0x16, 0x28));
        c.Restore();
        return SKRect.Inflate(r, 6, 14);
    }

    private static SKPath Slant(SKRect r, float lean)
    {
        var p = new SKPath();
        p.MoveTo(r.Left + lean, r.Top); p.LineTo(r.Right, r.Top); p.LineTo(r.Right - lean, r.Bottom); p.LineTo(r.Left, r.Bottom); p.Close();
        return p;
    }

    /// <summary>▲ above the screen and ▼ below it, on tabs of the screen's own frame.</summary>
    private static (SKRect Up, SKRect Down) Tabs(SKCanvas c, SKRect screen)
    {
        var mid = screen.MidX;
        SKRect Tab(bool up)
        {
            var top = up ? screen.Top - 8 - TabHeight : screen.Bottom + 8;
            var r = SKRect.Create(mid - TabWidth / 2, top, TabWidth, TabHeight);
            SKPath Trapezoid(float inset)
            {
                var p = new SKPath();
                var (near, far) = up ? (r.Bottom - inset * 0.3f, r.Top + inset) : (r.Top + inset * 0.3f, r.Bottom - inset);
                p.MoveTo(r.Left + inset, near); p.LineTo(r.Left + 24 + inset * 0.5f, far);
                p.LineTo(r.Right - 24 - inset * 0.5f, far); p.LineTo(r.Right - inset, near); p.Close();
                return p;
            }
            using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = !PixelArt.On })
            using (var outer = Trapezoid(0)) c.DrawPathPx(outer, edge);
            using (var face = new SKPaint { Color = Lcd, IsAntialias = !PixelArt.On })
            using (var inner = Trapezoid(10)) c.DrawPathPx(inner, face);
            Arrow(c, mid, r.MidY + (up ? 4 : -4), up);
            return r;
        }
        return (Tab(up: true), Tab(up: false));
    }

    /// <summary>A stepped pixel arrow in the screen's ink.</summary>
    private static void Arrow(SKCanvas c, float cx, float cy, bool up)
    {
        const float step = 6;
        using var ink = new SKPaint { Color = Ink };
        for (var i = 0; i < 4; i++)
        {
            var half = (i + 1) * step;
            var y = up ? cy - 2 * step + i * step : cy + 2 * step - (i + 1) * step;
            c.DrawRectPx(new SKRect(cx - half, y, cx + half, y + step), ink);
        }
    }

    /// <summary>The LCD: its range or hint at the top, the unit, and the digits over their unlit eights.</summary>
    private static void Screen(SKCanvas c, PromptScene s, SKRect r)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 8, 8), edge);
        using (var lcd = new SKPaint { Color = Lcd }) c.DrawRectPx(r, lcd);
        using (var band = new SKPaint { Color = Ghost }) c.DrawRectPx(new SKRect(r.Left, r.Top, r.Right, r.Top + 6), band);

        if (Hint(s.Hint) is { Length: > 0 } hint)
            SummaryInk.Draw(c, SummaryInk.Fit(hint, 30, r.Width - 44), r.Left + 22, SummaryInk.Center(r.Top + 34, 30), 30, Ink);

        var cells = Math.Clamp(s.MaxLength ?? Math.Max(1, s.Text.Length), 1, 10);
        var digitsLeft = r.Left + 150;
        var cell = MathF.Min(96, (r.Right - 24 - digitsLeft) / cells);
        var w = cell * 0.8f;
        var h = MathF.Min(150, w * 1.95f);
        var top = r.Top + 52 + (150 - h) / 2;
        var thick = MathF.Max(6, MathF.Round(w * 0.18f));
        float CellLeft(int i) => r.Right - 24 - (cells - i) * cell + (cell - w);

        if (s.Unit is { Length: > 0 } unitText)
        {
            var size = unitText == "×" ? 60f : 40f;
            SummaryInk.Draw(c, unitText, r.Left + (unitText == "×" ? 68 : 36), SummaryInk.Center(top + h - 26, size), size, Ink);
        }

        for (var i = 0; i < cells; i++) Digit(c, CellLeft(i), top, w, h, thick, '8', Ghost);

        var text = s.Text.Length > cells ? s.Text[^cells..] : s.Text;
        if (text.Length == 0)
        {
            if (s.EmptyLabel is { Length: > 0 } empty)
                MenuPaint.Shadowed(c, empty, r.Right - 30, SummaryInk.Center(top + h / 2, 56), 56, Ink, SKTextAlign.Right);
            return;
        }

        // The number shows plain even while it is selected: typing replaces it, and a lit block would hide the digits.
        var first = cells - text.Length;
        for (var i = 0; i < text.Length; i++) Digit(c, CellLeft(first + i), top, w, h, thick, text[i], Ink);
    }

    /// <summary>"1 to 999" reads "1-999" on the screen; any other hint is shown as written.</summary>
    private static string? Hint(string? hint) =>
        hint is null ? null : System.Text.RegularExpressions.Regex.Replace(hint.Trim(), @"^([\d,]+) to ([\d,]+)$", "$1-$2");

    private static readonly Dictionary<char, string> Segments = new()
    {
        ['0'] = "abcdef", ['1'] = "bc", ['2'] = "abged", ['3'] = "abgcd", ['4'] = "fgbc",
        ['5'] = "afgcd", ['6'] = "afgedc", ['7'] = "abc", ['8'] = "abcdefg", ['9'] = "abcfgd",
    };

    /// <summary>A seven-segment digit, square-ended like a cheap LCD.</summary>
    private static void Digit(SKCanvas c, float x, float y, float w, float h, float t, char ch, SKColor color)
    {
        if (!Segments.TryGetValue(ch, out var on)) return;
        using var paint = new SKPaint { Color = color };
        var mid = y + h / 2;
        foreach (var seg in on)
        {
            var r = seg switch
            {
                'a' => new SKRect(x + t, y, x + w - t, y + t),
                'g' => new SKRect(x + t, mid - t / 2, x + w - t, mid + t / 2),
                'd' => new SKRect(x + t, y + h - t, x + w - t, y + h),
                'f' => new SKRect(x, y + t, x + t, mid - t / 2),
                'b' => new SKRect(x + w - t, y + t, x + w, mid - t / 2),
                'e' => new SKRect(x, mid + t / 2, x + t, y + h - t),
                _ => new SKRect(x + w - t, mid + t / 2, x + w, y + h - t),
            };
            c.DrawRectPx(r, paint);
        }
    }

    /// <summary>
    /// What is counted, as a sticker: cut out with a thick white edge and a dark one, a hard shadow,
    /// tilted, with two sparkles unless told otherwise.
    /// </summary>
    internal static void Sticker(SKCanvas c, SKImage art, SKRect r, float tilt = -10, bool sparkles = true, float grow = 1)
    {
        var (cx, cy) = (r.MidX, r.MidY);
        var scale = MathF.Min(r.Width * 0.72f / art.Width, r.Height * 0.72f / art.Height);
        var (w, h) = (art.Width * scale, art.Height * scale);
        var place = SKRect.Create(cx - w / 2, cy - h / 2, w, h);
        var sampling = new SKSamplingOptions(scale >= 1 ? SKFilterMode.Nearest : SKFilterMode.Linear, SKMipmapMode.None);

        void Silhouette(SKColor color, float grow, float dx, float dy)
        {
            using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
            for (var a = 0; a < 16; a++)
            {
                var t = a * MathF.PI / 8;
                c.DrawImage(art, SKRect.Create(place.Left + dx + grow * MathF.Cos(t), place.Top + dy + grow * MathF.Sin(t), w, h), sampling, tint);
            }
        }

        c.Save();
        c.RotateDegrees(tilt, cx, cy);
        Silhouette(MenuPaint.Outline, 16 * grow, 12 * grow, 14 * grow);   // the hard shadow
        Silhouette(MenuPaint.Outline, 16 * grow, 0, 0);     // the dark edge
        Silhouette(SKColors.White, 11 * grow, 0, 0);        // the sticker's white
        c.DrawImage(art, place, sampling);
        c.Restore();

        if (!sparkles) return;
        Sparkle(c, r.Left + 10, r.Top + 30, 18, MenuPaint.Gold);
        Sparkle(c, r.Right - 20, r.Bottom - 30, 22, MenuPaint.Gold);
    }

    /// <summary>A four-pointed pixel sparkle.</summary>
    private static void Sparkle(SKCanvas c, float x, float y, float s, SKColor color)
    {
        using var p = new SKPaint { Color = color };
        c.DrawRectPx(new SKRect(x - s, y - 3, x + s, y + 3), p);
        c.DrawRectPx(new SKRect(x - 3, y - s, x + 3, y + s), p);
        c.DrawRectPx(new SKRect(x - 6, y - 6, x + 6, y + 6), p);
    }
}
